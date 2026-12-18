using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles.Blocking;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// The one rule for which profiles may be listed on a tenant: exactly the profiles an anonymous visitor could open
/// there. Used by the profile directory and the site search; anything else that lists profiles should use it too, so they never disagree.
/// </summary>
/// <remarks>
/// A profile is listed when
/// <list type="bullet">
/// <item>the tenant lists profiles (<see cref="ProfileTenant.ListsProfiles"/>: <c>showEnrichedProfileSections</c> on and a profile page),</item>
/// <item>it finished onboarding and the member chose to show it (<see cref="MemberProfileStore.ListVisibleAsync"/>; a deleted
/// account has no row, so it is never listed), and</item>
/// <item>the member area is open to the member (<see cref="MemberAreaAccess"/>): with sign-in off on the tenant, only Early
/// access members' profiles, as the others are 404s, and</item>
/// <item>a moderator hasn't blocked the account (<see cref="IBlockedAccounts"/>, by member key or handle).</item>
/// </list>
/// Results are ordered by name. Nothing here counts activity: a profile is a portfolio, not a scoreboard. (The directory
/// re-orders them by when each member was last active, never by how much.)
/// </remarks>
public sealed class VisibleProfilesService(MemberProfileStore store, MemberAreaAccess memberAreaAccess, IBlockedAccounts? blockedAccounts = null)
{
    /// <summary>
    /// The visible profiles of <paramref name="tenant"/>, by name. With <paramref name="search"/>, only those whose name,
    /// address, GitHub handle or headline contains every word of it.
    /// </summary>
    public async Task<IReadOnlyList<VisibleProfile>> ListAsync(
        ProfileTenant tenant,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        if (!tenant.ListsProfiles)
        {
            return [];
        }

        var profiles = await OpenOnlyAsync(tenant, await store.ListVisibleAsync(SearchWords(search), ct: cancellationToken));
        return [.. profiles.OrderBy(p => p.Name, StringComparer.InvariantCultureIgnoreCase).ThenBy(p => p.Slug, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Which of <paramref name="memberKeys"/> have a visible profile on <paramref name="tenant"/>, by the same rule, in no
    /// particular order. For checking candidates found elsewhere, such as hits in the site search's profile index.
    /// </summary>
    public async Task<IReadOnlyList<VisibleProfile>> ListByMemberKeysAsync(
        ProfileTenant tenant,
        IReadOnlyCollection<Guid> memberKeys,
        CancellationToken cancellationToken = default)
    {
        if (!tenant.ListsProfiles || memberKeys.Count == 0)
        {
            return [];
        }

        return await OpenOnlyAsync(tenant, await store.ListVisibleAsync(memberKeys: memberKeys, ct: cancellationToken));
    }

    private async Task<IReadOnlyList<VisibleProfile>> OpenOnlyAsync(ProfileTenant tenant, IReadOnlyList<VisibleProfile> profiles)
    {
        if (blockedAccounts != null && await blockedAccounts.GetAsync() is { IsEmpty: false } blocked)
        {
            profiles = [.. profiles.Where(p => !blocked.Matches(handle: p.Handle, memberKey: p.MemberKey))];
        }

        if (tenant.SignInEnabled)
        {
            return profiles;
        }

        var open = new List<VisibleProfile>(profiles.Count);
        foreach (var profile in profiles)
        {
            if (await memberAreaAccess.IsOpenForMemberAsync(profile.Handle))
            {
                open.Add(profile);
            }
        }

        return open;
    }

    /// <summary>The words of a search, lower-cased, at most <see cref="MaxSearchWords"/>, each at most <see cref="MaxSearchWordLength"/> long.</summary>
    internal static IReadOnlyList<string> SearchWords(string? search) =>
        string.IsNullOrWhiteSpace(search)
            ? []
            : search
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(w => w.TrimStart('@').ToLowerInvariant())
                .Where(w => w.Length > 0)
                .Select(w => w.Length > MaxSearchWordLength ? w[..MaxSearchWordLength] : w)
                .Distinct()
                .Take(MaxSearchWords)
                .ToList();

    internal const int MaxSearchWords = 5;

    internal const int MaxSearchWordLength = 60;
}
