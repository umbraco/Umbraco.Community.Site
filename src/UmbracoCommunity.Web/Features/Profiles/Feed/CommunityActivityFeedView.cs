using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// One page of the community activity feed as the Community activity block shows it: the days and the "Load more" link
/// (<c>Views/Partials/Profiles/_ActivityFeed.cshtml</c>). The block renders the first page;
/// <c>CommunityActivityApiController</c> renders the next ones with the same partial.
/// </summary>
/// <param name="Feed">The entries and where the next page starts.</param>
/// <param name="ListsProfiles">False until the tenant shows profiles to everyone; the feed then says there's nothing yet.</param>
/// <param name="Before">The day this page starts before, or null for the newest.</param>
/// <param name="Today">Today (UTC), for the <c>Today</c>/<c>Yesterday</c> day labels.</param>
/// <param name="Anchor">The block's id, for the day heading ids and the links' <c>#</c>.</param>
/// <param name="DayHeadingLevel">2 when the block has no title of its own, otherwise 3.</param>
/// <param name="NextPageUrl">"Load more" without JavaScript: the page itself, with the next page in its query string. Null on the last page or when the block doesn't show "Load more".</param>
/// <param name="NextApiUrl">"Load more" with JavaScript: the API address of the next page.</param>
public sealed record CommunityActivityFeedView(
    ProfileFeedPage Feed,
    bool ListsProfiles,
    DateOnly? Before,
    DateOnly Today,
    string Anchor,
    int DayHeadingLevel,
    string? NextPageUrl,
    string? NextApiUrl)
{
    public string DayId(DateOnly day) => $"{Anchor}-{day:yyyy-MM-dd}";

    /// <summary>The view of <paramref name="feed"/> on the page at <paramref name="pagePath"/> (key <paramref name="pageKey"/>).</summary>
    public static CommunityActivityFeedView Create(
        ProfileFeedPage feed,
        bool listsProfiles,
        DateOnly? before,
        DateOnly today,
        string anchor,
        int dayHeadingLevel,
        bool showLoadMore,
        Guid pageKey,
        string pagePath,
        QueryString query,
        int take)
    {
        var next = showLoadMore ? feed.NextBefore : null;
        return new CommunityActivityFeedView(
            feed,
            listsProfiles,
            before,
            today,
            anchor,
            dayHeadingLevel,
            next is { } nextDay ? CommunityActivityLinks.PageUrl(pagePath, query, nextDay, anchor) : null,
            next is { } apiDay ? CommunityActivityLinks.ApiUrl(pageKey, apiDay, take, anchor, dayHeadingLevel) : null);
    }
}

/// <summary>The addresses the Community activity block links to: its page with a later page, and the "load more" API.</summary>
public static partial class CommunityActivityLinks
{
    /// <summary>The API that renders the next pages (<c>CommunityActivityApiController</c>).</summary>
    public const string ApiPath = "/api/community-activity";

    /// <summary>
    /// The page at <paramref name="path"/> showing the feed from <paramref name="before"/>, keeping the rest of
    /// <paramref name="query"/> (other blocks' paging, say) and jumping to the block.
    /// </summary>
    public static string PageUrl(string path, QueryString query, DateOnly before, string anchor)
    {
        var items = QueryHelpers.ParseQuery(query.Value)
            .Where(kvp => !string.Equals(kvp.Key, ProfileFeed.BeforeQueryKey, StringComparison.OrdinalIgnoreCase))
            .SelectMany(kvp => kvp.Value, (kvp, v) => new KeyValuePair<string, string?>(kvp.Key, v))
            .ToList();
        items.Add(new(ProfileFeed.BeforeQueryKey, before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));

        return QueryHelpers.AddQueryString(path, items) + "#" + anchor;
    }

    /// <summary>The API address of the feed page before <paramref name="before"/> for the tenant of the page <paramref name="pageKey"/>.</summary>
    public static string ApiUrl(Guid pageKey, DateOnly before, int take, string anchor, int dayHeadingLevel) =>
        QueryHelpers.AddQueryString($"{ApiPath}/{pageKey:D}", new List<KeyValuePair<string, string?>>
        {
            new("before", before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new("take", take.ToString(CultureInfo.InvariantCulture)),
            new("anchor", anchor),
            new("level", dayHeadingLevel.ToString(CultureInfo.InvariantCulture)),
        });

    /// <summary>A block id fit to go in an id and a URL; anything else gets <paramref name="fallback"/>.</summary>
    public static string SafeAnchor(string? anchor, string fallback) =>
        !string.IsNullOrEmpty(anchor) && AnchorPattern().IsMatch(anchor) ? anchor : fallback;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex AnchorPattern();
}
