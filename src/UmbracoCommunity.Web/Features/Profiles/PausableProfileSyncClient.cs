using Microsoft.Extensions.Logging;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// The <see cref="IProfileSyncClient"/> the site uses: passes every call on to the external content platform
/// (<see cref="PlatformProfileSyncClient"/>), except for a member whose platform lookups are paused
/// (<see cref="MemberProfileStore.IsPlatformLookupPausedAsync"/>: they deleted their account and signed up again, and
/// haven't added a link or activity since). For them nothing is sent and the answer is "nothing found": no platform
/// profile, no link checks, never synced. So activity, forum stats, MVP years, link suggestions and the early-access
/// teammate check all see an empty account, without errors.
/// </summary>
/// <remarks>
/// The calls that take a platform profile id are passed on as they are: that id only ever comes from
/// <see cref="FindProfileAsync"/>, which finds none while paused. When the pause can't be checked (the database fails)
/// the call throws, as a failing platform would, and callers treat it the same way.
/// </remarks>
public sealed class PausableProfileSyncClient : IProfileSyncClient
{
    private readonly IProfileSyncClient _inner;
    private readonly MemberProfileStore _store;
    private readonly ILogger<PausableProfileSyncClient> _logger;

    public PausableProfileSyncClient(IProfileSyncClient inner, MemberProfileStore store, ILogger<PausableProfileSyncClient> logger)
    {
        _inner = inner;
        _store = store;
        _logger = logger;
    }

    public async Task<PlatformProfile?> FindProfileAsync(string handle, CancellationToken cancellationToken = default) =>
        await IsPausedAsync(handle, cancellationToken) ? null : await _inner.FindProfileAsync(handle, cancellationToken);

    public Task<IReadOnlyList<PlatformActivity>> GetActivitiesAsync(string platformProfileId, string group, int limit, CancellationToken cancellationToken = default) =>
        _inner.GetActivitiesAsync(platformProfileId, group, limit, cancellationToken);

    public Task<IReadOnlyList<PlatformActivity>> GetActivitiesSinceAsync(string platformProfileId, string group, DateOnly from, int maxItems, CancellationToken cancellationToken = default) =>
        _inner.GetActivitiesSinceAsync(platformProfileId, group, from, maxItems, cancellationToken);

    public Task<PlatformActivityPage> GetActivitiesPageAsync(string platformProfileId, string group, DateOnly to, int limit, string? cursor, CancellationToken cancellationToken = default) =>
        _inner.GetActivitiesPageAsync(platformProfileId, group, to, limit, cursor, cancellationToken);

    public Task<PlatformForumStats?> GetForumStatsAsync(string platformProfileId, int months, CancellationToken cancellationToken = default) =>
        _inner.GetForumStatsAsync(platformProfileId, months, cancellationToken);

    public Task<PlatformGitHubStats?> GetGitHubStatsAsync(string platformProfileId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        _inner.GetGitHubStatsAsync(platformProfileId, from, to, cancellationToken);

    public async Task<IReadOnlyList<PlatformLinkCheck>> VerifyLinksAsync(string handle, IReadOnlyList<string> urls, CancellationToken cancellationToken = default) =>
        await IsPausedAsync(handle, cancellationToken) ? [] : await _inner.VerifyLinksAsync(handle, urls, cancellationToken);

    public async Task NotifyFeedAddedAsync(string handle, string platform, string url, CancellationToken cancellationToken = default)
    {
        if (!await IsPausedAsync(handle, cancellationToken))
        {
            await _inner.NotifyFeedAddedAsync(handle, platform, url, cancellationToken);
        }
    }

    public async Task NotifyFeedHiddenAsync(string handle, string url, bool isHidden, CancellationToken cancellationToken = default)
    {
        if (!await IsPausedAsync(handle, cancellationToken))
        {
            await _inner.NotifyFeedHiddenAsync(handle, url, isHidden, cancellationToken);
        }
    }

    public async Task NotifyFeedRemovedAsync(string handle, string url, string? reason, CancellationToken cancellationToken = default)
    {
        if (!await IsPausedAsync(handle, cancellationToken))
        {
            await _inner.NotifyFeedRemovedAsync(handle, url, reason, cancellationToken);
        }
    }

    public async Task NotifyActivityVerifiedAsync(string handle, ActivityEntryRecord entry, CancellationToken cancellationToken = default)
    {
        if (!await IsPausedAsync(handle, cancellationToken))
        {
            await _inner.NotifyActivityVerifiedAsync(handle, entry, cancellationToken);
        }
    }

    public async Task NotifyActivityRemovedAsync(string handle, string url, CancellationToken cancellationToken = default)
    {
        if (!await IsPausedAsync(handle, cancellationToken))
        {
            await _inner.NotifyActivityRemovedAsync(handle, url, cancellationToken);
        }
    }

    public async Task<DateTimeOffset?> GetLastSyncedAtAsync(string handle, CancellationToken cancellationToken = default) =>
        await IsPausedAsync(handle, cancellationToken) ? null : await _inner.GetLastSyncedAtAsync(handle, cancellationToken);

    private async Task<bool> IsPausedAsync(string handle, CancellationToken cancellationToken)
    {
        var paused = await _store.IsPlatformLookupPausedAsync(handle, cancellationToken);
        if (paused)
        {
            _logger.LogDebug("Not asking the content platform about {Handle}: they started over after deleting their account", handle);
        }

        return paused;
    }
}
