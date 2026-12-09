using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Profiles.Feed;

namespace UmbracoCommunity.Web.Features.Profiles.ProfileDirectory;

/// <summary>
/// One page of the profile directory: the profiles <see cref="VisibleProfilesService"/> lists for the tenant, except
/// those whose members chose to stay out of the directory (<see cref="VisibleProfile.IsListedInDirectory"/>), searched,
/// most recently active first (<see cref="ProfileRecencyService.GetLastActiveAsync"/>: the newest activity of theirs the
/// community activity feed would show), then those with none, by name. Only recency orders it: nothing is counted.
/// </summary>
/// <remarks>
/// MVP years come from <see cref="ProfileMvp.Resolve"/> with the MVP list in the repo only. Asking the external content
/// platform for every listed profile would cost a request per profile, so a member the platform knows as an MVP but the
/// list doesn't shows as one on their profile and not here.
/// </remarks>
public sealed class ProfileDirectoryService(
    VisibleProfilesService visibleProfiles,
    ProfileRecencyService recency,
    ProfileAvatarUrlResolver avatarUrlResolver,
    IMvpDataService mvpDataService)
{
    public const int PageSize = 24;

    public const int AvatarSize = ProfileAvatarUrlResolver.SmallSize;

    public async Task<ProfileDirectoryPage> GetPageAsync(
        ProfileTenant tenant,
        ProfileDirectoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var profiles = await visibleProfiles.ListAsync(tenant, query.Search, cancellationToken);
        var listedYears = mvpDataService.GetAll();

        var listed = profiles.Where(p => p.IsListedInDirectory).ToList();
        var lastActive = await recency.GetLastActiveAsync([.. listed.Select(p => p.MemberKey)], cancellationToken);

        // Profiles come by name and OrderByDescending is stable, so equally recent ones (and those never active) stay by name.
        var entries = listed
            .OrderByDescending(p => lastActive.TryGetValue(p.MemberKey, out var date) ? date : DateTime.MinValue)
            .Select(p => (Profile: p, Mvp: ProfileMvp.Resolve(p.Handle, null, listedYears)))
            .ToList();

        var pageCount = Math.Max(1, (int)Math.Ceiling(entries.Count / (double)PageSize));
        var page = Math.Clamp(query.Page, 1, pageCount);

        var cards = entries
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .Select(e => new ProfileDirectoryCard(
                e.Profile.Name,
                e.Profile.Headline,
                avatarUrlResolver.Resolve(e.Profile.AvatarMediaKey, e.Profile.Handle, AvatarSize),
                tenant.ProfileUrl(e.Profile.Slug) ?? string.Empty,
                e.Mvp.Years,
                e.Mvp.IsCurrent))
            .ToList();

        return new ProfileDirectoryPage(cards, entries.Count, page, pageCount);
    }
}

/// <summary>What the visitor asked for: a search (<c>?q=</c>) and a page (<c>?page=</c>).</summary>
public sealed record ProfileDirectoryQuery(string Search, int Page)
{
    public const string SearchKey = "q";
    public const string PageKey = "page";

    public const int MaxSearchLength = 100;

    public bool HasSearch => Search.Length > 0;

    public static ProfileDirectoryQuery Parse(string? search, string? page)
    {
        var trimmed = (search ?? string.Empty).Trim();
        if (trimmed.Length > MaxSearchLength)
        {
            trimmed = trimmed[..MaxSearchLength];
        }

        var pageNumber = int.TryParse(page, out var p) && p > 0 ? p : 1;
        return new ProfileDirectoryQuery(trimmed, pageNumber);
    }

    /// <summary>The query string for <paramref name="page"/> of these results, without the leading <c>?</c>; empty for the plain first page.</summary>
    public string QueryString(int page)
    {
        var parts = new List<string>();
        if (HasSearch)
        {
            parts.Add($"{SearchKey}={Uri.EscapeDataString(Search)}");
        }

        if (page > 1)
        {
            parts.Add($"{PageKey}={page}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>One profile on a directory page.</summary>
/// <param name="MvpYears">Newest first; empty when never an MVP.</param>
public sealed record ProfileDirectoryCard(
    string Name,
    string? Headline,
    string AvatarUrl,
    string ProfileUrl,
    IReadOnlyList<int> MvpYears,
    bool IsCurrentMvp)
{
    public bool IsMvp => MvpYears.Count > 0;
}

/// <param name="Total">How many profiles match, over all pages.</param>
public sealed record ProfileDirectoryPage(
    IReadOnlyList<ProfileDirectoryCard> Cards,
    int Total,
    int Page,
    int PageCount)
{
    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => Page < PageCount;
}
