using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Search;
using UmbracoCommunity.Web.Features.Profiles.Slugs;

namespace UmbracoCommunity.Web.Features.Profiles.Blocking;

/// <summary>
/// Blocks and unblocks accounts for moderators (the <em>Blocked accounts</em> tab of the Profile match review
/// dashboard). Blocking stores a <see cref="BlockedAccountEntity"/> (GitHub user id when it can be resolved, else the
/// handle only), hides the profile and takes it out of the directory, drops it from the people search index and clears
/// its activity caches. It deletes nothing: the member and their profile stay, as evidence, until a moderator deletes
/// them separately. Unblocking removes the row only; the profile stays hidden until the member shows it again.
/// </summary>
public sealed class BlockedAccountService
{
    private readonly BlockedAccountStore _store;
    private readonly MemberProfileStore _profiles;
    private readonly IExternalLoginWithKeyService _externalLogins;
    private readonly IMemberManager _memberManager;
    private readonly IBlockedAccounts _blockedAccounts;
    private readonly AppCaches _appCaches;
    private readonly TimeProvider _time;
    private readonly ILogger<BlockedAccountService> _logger;
    private readonly CommunityProfilesIndexer? _profilesIndexer;

    public BlockedAccountService(
        BlockedAccountStore store,
        MemberProfileStore profiles,
        IExternalLoginWithKeyService externalLogins,
        IMemberManager memberManager,
        IBlockedAccounts blockedAccounts,
        AppCaches appCaches,
        TimeProvider time,
        ILogger<BlockedAccountService> logger,
        CommunityProfilesIndexer? profilesIndexer = null)
    {
        _store = store;
        _profiles = profiles;
        _externalLogins = externalLogins;
        _memberManager = memberManager;
        _blockedAccounts = blockedAccounts;
        _appCaches = appCaches;
        _time = time;
        _logger = logger;
        _profilesIndexer = profilesIndexer;
    }

    /// <summary>Every block, newest first.</summary>
    public Task<IReadOnlyList<BlockedAccountEntity>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);

    /// <summary>
    /// The handle or profile address in what a moderator typed: a GitHub handle (a leading <c>@</c> allowed), a profile
    /// address, or a URL whose last path segment is one (a profile URL such as <c>https://community.umbraco.com/p/name/</c>,
    /// or <c>https://github.com/name</c>). Null when there's no valid handle in it.
    /// </summary>
    public static string? ParseHandle(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var value = input.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            value = uri.AbsolutePath;
        }
        else
        {
            var end = value.IndexOfAny(['?', '#']);
            if (end >= 0) value = value[..end];
        }

        var segment = value.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        segment = segment?.TrimStart('@');
        return ProfileSlug.IsValid(segment) ? segment : null;
    }

    /// <summary>
    /// Blocks the account behind <paramref name="handleOrUrl"/> (see <see cref="ParseHandle"/>). The profile is found by
    /// its address or GitHub handle; without one, the member by handle; without either, the handle alone is blocked (for
    /// an account whose member was already deleted). An account that is already blocked is hidden again but not blocked
    /// twice.
    /// </summary>
    public async Task<BlockAccountResult> BlockAsync(string? handleOrUrl, string? reason, string? blockedBy, CancellationToken ct = default)
    {
        var parsed = ParseHandle(handleOrUrl);
        if (parsed == null)
        {
            return new BlockAccountResult(BlockAccountStatus.InvalidHandle, null, FoundProfile: false);
        }

        var handle = parsed;
        Guid? memberKey = null;
        var match = await _profiles.ResolveSlugAsync(parsed, ct);
        var profile = match != null ? await _profiles.GetByHandleAsync(match.Handle, ct) : null;
        if (profile != null)
        {
            handle = profile.GitHubHandle;
            memberKey = profile.MemberKey;
        }
        else
        {
            memberKey = await FindMemberKeyAsync(parsed);
        }

        var gitHubUserId = memberKey is { } key ? FindGitHubUserId(key) : null;

        var block = await _store.FindAsync(gitHubUserId, memberKey, handle, ct);
        var status = BlockAccountStatus.AlreadyBlocked;
        if (block == null)
        {
            block = await _store.AddAsync(new BlockedAccountEntity
            {
                GitHubUserId = gitHubUserId,
                GitHubHandle = Truncate(handle, BlockedAccountEntity.MaxGitHubHandleLength)!,
                MemberKey = memberKey,
                Reason = Truncate(reason, BlockedAccountEntity.MaxReasonLength),
                BlockedUtc = _time.GetUtcNow().UtcDateTime,
                BlockedBy = Truncate(blockedBy, BlockedAccountEntity.MaxBlockedByLength),
            }, ct);
            status = BlockAccountStatus.Blocked;
            _logger.LogInformation(
                "Blocked account {BlockId} ({Match})", block.Id, gitHubUserId != null ? "GitHub id and handle" : "handle only");
        }
        else if (block.GitHubUserId == null && gitHubUserId != null)
        {
            // A handle-only block from before the member's GitHub login could be resolved: make it hold through a rename.
            if (await _store.AttachGitHubUserIdAsync(block.GitHubHandle, gitHubUserId, ct) > 0)
            {
                block.GitHubUserId = gitHubUserId;
            }
        }

        _blockedAccounts.Changed();

        if (memberKey is { } blockedKey)
        {
            await HideAsync(blockedKey, handle, ct);
        }

        return new BlockAccountResult(status, block, FoundProfile: profile != null);
    }

    /// <summary>
    /// Removes a block. The account can sign in again, but its profile stays hidden until the member shows it. Returns
    /// false when there is no such block.
    /// </summary>
    public async Task<bool> UnblockAsync(int id, CancellationToken ct = default)
    {
        var removed = await _store.RemoveAsync(id, ct);
        if (removed == null)
        {
            return false;
        }

        _blockedAccounts.Changed();
        _logger.LogInformation("Unblocked account {BlockId}", id);
        return true;
    }

    private async Task HideAsync(Guid memberKey, string handle, CancellationToken ct)
    {
        await _profiles.SetProfileVisibleAsync(memberKey, false, ct);
        await _profiles.SetListedInDirectoryAsync(memberKey, false, ct);
        _profilesIndexer?.Remove(memberKey);
        ProfileActivityService.ClearCaches(_appCaches.RuntimeCache, handle);
    }

    private async Task<Guid?> FindMemberKeyAsync(string handle)
    {
        try
        {
            return await _memberManager.FindByNameAsync(handle) is { } member ? member.Key : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't look up the member to block by handle; blocking the handle only");
            return null;
        }
    }

    // The GitHub login's provider key is GitHub's numeric user id (ClaimTypes.NameIdentifier from the GitHub handler).
    private string? FindGitHubUserId(Guid memberKey)
    {
        try
        {
            return _externalLogins.GetExternalLogins(memberKey)
                .FirstOrDefault(l => string.Equals(l.LoginProvider, GitHubExternalLoginProviderOptions.SchemeName, StringComparison.Ordinal))
                ?.ProviderKey;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read the GitHub login of the member to block; blocking by handle");
            return null;
        }
    }

    private static string? Truncate(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}

public enum BlockAccountStatus
{
    /// <summary>A new block was stored.</summary>
    Blocked,

    /// <summary>The account was already blocked; the profile was hidden again.</summary>
    AlreadyBlocked,

    /// <summary>No valid GitHub handle or profile address in the input.</summary>
    InvalidHandle,
}

/// <summary>What <see cref="BlockedAccountService.BlockAsync"/> did.</summary>
public sealed record BlockAccountResult(BlockAccountStatus Status, BlockedAccountEntity? Block, bool FoundProfile);
