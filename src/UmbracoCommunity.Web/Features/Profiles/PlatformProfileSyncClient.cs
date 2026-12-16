using Microsoft.Extensions.Logging;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// <see cref="IProfileSyncClient"/> backed by the external content platform's API (the same address and key
/// as <see cref="CommunityBlogsApiClient"/>). Reads and link checks are real; the platform has no endpoints yet for
/// feed and activity notifications, so those calls just log what they would have sent.
/// </summary>
public sealed class PlatformProfileSyncClient : IProfileSyncClient
{
    /// <summary>The most links the platform checks in one request.</summary>
    private const int MaxLinksPerCheck = 20;

    private readonly CommunityBlogsApiClient _apiClient;
    private readonly ILogger<PlatformProfileSyncClient> _logger;

    public PlatformProfileSyncClient(CommunityBlogsApiClient apiClient, ILogger<PlatformProfileSyncClient> logger)
    {
        _apiClient = apiClient;
        _logger = logger;
    }

    public async Task<PlatformProfile?> FindProfileAsync(string handle, CancellationToken cancellationToken = default)
    {
        if (!_apiClient.IsConfigured)
        {
            return null;
        }

        var profile = await _apiClient.LookupProfileAsync(handle, cancellationToken);
        if (profile == null)
        {
            return null;
        }

        return new PlatformProfile(profile.Id, profile.MvpYears ?? [])
        {
            IsTeammate = profile.IsTeammate,
            Identities = (profile.Identities ?? [])
                .Where(i => !string.IsNullOrWhiteSpace(i.ProfileUrl))
                .Select(i => new PlatformIdentity(i.Platform, i.Username, i.ProfileUrl!.Trim()))
                .ToList(),
            Feeds = (profile.Feeds ?? [])
                .Where(f => !string.IsNullOrWhiteSpace(f.Url))
                .Select(f => new PlatformFeed(f.Url!.Trim(), f.Name))
                .ToList(),
            UProfiles = (profile.UProfiles ?? [])
                .Where(u => !string.IsNullOrWhiteSpace(u.Title) && !string.IsNullOrWhiteSpace(u.Url) && u.PublishedAt != null)
                .Select(u => new PlatformUProfile(u.Title!.Trim(), u.Url!.Trim(), u.PublishedAt!.Value))
                .ToList(),
        };
    }

    public async Task<IReadOnlyList<PlatformLinkCheck>> VerifyLinksAsync(
        string handle, IReadOnlyList<string> urls, CancellationToken cancellationToken = default)
    {
        if (!_apiClient.IsConfigured)
        {
            return [];
        }

        var links = urls
            .Select(u => u.Trim())
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var checks = new List<PlatformLinkCheck>();
        foreach (var chunk in links.Chunk(MaxLinksPerCheck))
        {
            var results = await _apiClient.VerifyLinksAsync(handle, chunk, cancellationToken);
            checks.AddRange(results
                .Where(r => !string.IsNullOrWhiteSpace(r.Url) && !string.IsNullOrWhiteSpace(r.Status))
                .Select(r => new PlatformLinkCheck(r.Url!, r.Status!.Trim().ToLowerInvariant(), r.Platform)));
        }

        return checks;
    }

    public async Task<IReadOnlyList<PlatformActivity>> GetActivitiesAsync(
        string platformProfileId, string group, int limit, CancellationToken cancellationToken = default)
    {
        if (!_apiClient.IsConfigured)
        {
            return [];
        }

        var activities = await _apiClient.GetProfileActivitiesAsync(platformProfileId, group, limit, cancellationToken);
        return activities
            .Select(a => new PlatformActivity(a.Id, a.Type, a.Platform, a.Title, a.Url, a.Summary, a.ImageUrl, a.OccurredAt))
            .ToList();
    }

    public async Task<IReadOnlyList<PlatformActivity>> GetActivitiesSinceAsync(
        string platformProfileId, string group, DateOnly from, int maxItems, CancellationToken cancellationToken = default)
    {
        const int PageSize = 100;
        var items = new List<PlatformActivity>();
        if (!_apiClient.IsConfigured)
        {
            return items;
        }

        string? cursor = null;
        while (items.Count < maxItems)
        {
            var page = await _apiClient.GetProfileActivitiesPageAsync(platformProfileId, group, from, PageSize, cursor, cancellationToken);
            items.AddRange(page.Data.Select(a => new PlatformActivity(a.Id, a.Type, a.Platform, a.Title, a.Url, a.Summary, a.ImageUrl, a.OccurredAt)));
            if (!page.Pagination.HasMore || string.IsNullOrEmpty(page.Pagination.NextCursor) || page.Data.Count == 0)
            {
                break;
            }

            cursor = page.Pagination.NextCursor;
        }

        return items;
    }

    public async Task<PlatformActivityPage> GetActivitiesPageAsync(
        string platformProfileId, string group, DateOnly to, int limit, string? cursor, CancellationToken cancellationToken = default)
    {
        if (!_apiClient.IsConfigured)
        {
            return new PlatformActivityPage([], null, false);
        }

        var page = await _apiClient.GetProfileActivitiesBeforeAsync(platformProfileId, group, to, limit, cursor, cancellationToken);
        return new PlatformActivityPage(
            page.Data.Select(a => new PlatformActivity(a.Id, a.Type, a.Platform, a.Title, a.Url, a.Summary, a.ImageUrl, a.OccurredAt)).ToList(),
            page.Pagination.NextCursor,
            page.Pagination.HasMore && !string.IsNullOrEmpty(page.Pagination.NextCursor));
    }

    public async Task<PlatformForumStats?> GetForumStatsAsync(
        string platformProfileId, int months, CancellationToken cancellationToken = default)
    {
        if (!_apiClient.IsConfigured)
        {
            return null;
        }

        var stats = await _apiClient.GetProfileForumStatsAsync(platformProfileId, months, cancellationToken);
        return stats == null ? null : new PlatformForumStats(stats.TopicsCreated, stats.Replies, stats.Solutions);
    }

    public async Task<PlatformGitHubStats?> GetGitHubStatsAsync(
        string platformProfileId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (!_apiClient.IsConfigured)
        {
            return null;
        }

        var stats = await _apiClient.GetProfileGitHubStatsAsync(platformProfileId, from, to, cancellationToken);
        return stats == null
            ? null
            : new PlatformGitHubStats(stats.PullRequestsMerged, stats.IssuesOpened, stats.IssueComments, stats.Reviews);
    }

    public Task NotifyFeedAddedAsync(string handle, string platform, string url, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Profile sync: would notify feed added for {Handle} ({Platform}: {Url})",
            handle, platform, url);
        return Task.CompletedTask;
    }

    public Task NotifyFeedHiddenAsync(string handle, string url, bool isHidden, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Profile sync: would notify feed {State} for {Handle} ({Url})",
            isHidden ? "hidden" : "unhidden", handle, url);
        return Task.CompletedTask;
    }

    public Task NotifyFeedRemovedAsync(string handle, string url, string? reason, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Profile sync: would notify feed removed for {Handle} ({Url}), reason: {Reason}",
            handle, url, reason ?? "(none given)");
        return Task.CompletedTask;
    }

    public Task NotifyActivityVerifiedAsync(string handle, ActivityEntryRecord entry, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Profile sync: would notify activity verified for {Handle} ({Kind}: {Url})",
            handle, entry.Kind, entry.Url);
        return Task.CompletedTask;
    }

    public Task NotifyActivityRemovedAsync(string handle, string url, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Profile sync: would notify activity removed for {Handle} ({Url})",
            handle, url);
        return Task.CompletedTask;
    }

    /// <summary>The platform has no sync-status endpoint, so there is no timestamp to report.</summary>
    public Task<DateTimeOffset?> GetLastSyncedAtAsync(string handle, CancellationToken cancellationToken = default) =>
        Task.FromResult<DateTimeOffset?>(null);
}
