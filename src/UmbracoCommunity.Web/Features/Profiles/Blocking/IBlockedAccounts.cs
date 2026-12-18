using System.Collections.Immutable;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;

namespace UmbracoCommunity.Web.Features.Profiles.Blocking;

/// <summary>
/// Whether an account is blocked (see <see cref="BlockedAccountEntity"/>). Every place that lets someone in or shows a
/// profile asks this, rather than trusting the profile's own visibility: GitHub sign-in (<c>SignUpGate</c>), the
/// signed-in member's page requests and profile APIs, <see cref="MemberProfileDataProvider"/> and
/// <see cref="VisibleProfilesService"/>.
/// </summary>
/// <remarks>
/// The list is small and cached for <see cref="BlockedAccounts.RefreshInterval"/>; a block or unblock updates it straight
/// away on the server it happened on (<see cref="Changed"/>), other servers within the interval. <b>Fails open</b>: when
/// the list can't be read it is logged and treated as the last list read (empty after a cold start), the same as the
/// rest of sign-in does when a lookup fails, so a database hiccup never locks every member out. A blocked profile is
/// also hidden on its row (<see cref="MemberProfileEntity.IsProfileVisible"/>), so it stays out of sight meanwhile.
/// </remarks>
public interface IBlockedAccounts
{
    /// <summary>The current list (cached).</summary>
    Task<BlockedAccountSet> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>The list as last read, without reading it again; null before the first read. For synchronous callbacks.</summary>
    BlockedAccountSet? Cached { get; }

    /// <summary>True when the GitHub account with this user id or handle (without case) is blocked.</summary>
    Task<bool> IsBlockedAsync(string? gitHubUserId, string? handle, CancellationToken cancellationToken = default);

    /// <summary>
    /// True when the member is blocked: by their member key, or by their GitHub handle (<paramref name="handle"/>, else
    /// the handle on their profile row).
    /// </summary>
    Task<bool> IsBlockedMemberAsync(Guid memberKey, string? handle = null, CancellationToken cancellationToken = default);

    /// <summary>Forgets the cached list on this server, after a block or unblock was saved.</summary>
    void Changed();
}

/// <summary>A snapshot of the blocked accounts: their GitHub user ids, handles (without case) and member keys.</summary>
public sealed record BlockedAccountSet(
    ImmutableHashSet<string> GitHubUserIds,
    ImmutableHashSet<string> Handles,
    ImmutableHashSet<Guid> MemberKeys)
{
    public static readonly BlockedAccountSet Empty = new(
        ImmutableHashSet<string>.Empty,
        ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase),
        ImmutableHashSet<Guid>.Empty);

    public bool IsEmpty => GitHubUserIds.IsEmpty && Handles.IsEmpty && MemberKeys.IsEmpty;

    public static BlockedAccountSet From(IEnumerable<BlockedAccountEntity> blocks)
    {
        var list = blocks.ToList();
        return new BlockedAccountSet(
            list.Where(b => !string.IsNullOrWhiteSpace(b.GitHubUserId)).Select(b => b.GitHubUserId!.Trim()).ToImmutableHashSet(),
            list.Where(b => !string.IsNullOrWhiteSpace(b.GitHubHandle)).Select(b => b.GitHubHandle.Trim()).ToImmutableHashSet(StringComparer.OrdinalIgnoreCase),
            list.Where(b => b.MemberKey.HasValue).Select(b => b.MemberKey!.Value).ToImmutableHashSet());
    }

    /// <summary>True when any of the given identifiers is blocked. Null or empty ones are ignored.</summary>
    public bool Matches(string? gitHubUserId = null, string? handle = null, Guid? memberKey = null) =>
        (!string.IsNullOrWhiteSpace(gitHubUserId) && GitHubUserIds.Contains(gitHubUserId.Trim()))
        || (!string.IsNullOrWhiteSpace(handle) && Handles.Contains(handle.Trim().TrimStart('@')))
        || (memberKey is { } key && key != Guid.Empty && MemberKeys.Contains(key));
}
