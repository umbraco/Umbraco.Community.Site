using System.Globalization;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Matching;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// The rules of the community activity feed: which timeline entries are stored (<see cref="IsStored"/>) and which of
/// those go in the feed (<see cref="IsIncluded"/>), which stored items
/// may be shown (<see cref="IsShown"/>) and how they are put together into entries (<see cref="Group"/>). No I/O, so
/// they can be tested on their own; <see cref="ProfileFeedJob"/> and <see cref="ProfileFeedService"/> do the rest.
/// </summary>
public static class ProfileFeed
{
    /// <summary>
    /// The query string parameter for "load more": the day (<c>yyyy-MM-dd</c>, UTC) the next page starts before. Prefixed,
    /// as the block shares the page's query string with other blocks.
    /// </summary>
    public const string BeforeQueryKey = "activity-before";

    /// <summary>How many entries a page shows when the block doesn't say; a page always ends with a whole day, so it can have more.</summary>
    public const int DefaultPageSize = 10;

    /// <summary>The most entries a page asks for, whatever the block or the API request says.</summary>
    public const int MaxPageSize = 40;

    /// <summary>The page size to use for a requested one: <see cref="DefaultPageSize"/> when none (or 0), at most <see cref="MaxPageSize"/>.</summary>
    public static int PageSizeFor(int? requested) =>
        requested is > 0 ? Math.Min(requested.Value, MaxPageSize) : DefaultPageSize;

    /// <summary>Social platforms whose activity never goes in the feed.</summary>
    private static readonly string[] ExcludedPlatforms = ["linkedin", "discord"];

    /// <summary>The "load more" day from the query string, or null for the first page.</summary>
    public static DateOnly? ParseBefore(string? requested) =>
        DateOnly.TryParseExact(requested?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>
    /// The items to store from a member's activity (not hidden by their choices: those are checked when the feed is read, so
    /// changing them takes effect at once): everything <see cref="IsStored"/> lets through, each marked
    /// <see cref="ProfileFeedItem.InFeed"/> when <see cref="IsIncluded"/> puts it in the feed. The rest (issues, routine package
    /// releases) only count for when the member was last active (<see cref="ProfileRecencyService"/>). LinkedIn and Discord
    /// posts are never stored.
    /// </summary>
    public static IReadOnlyList<ProfileFeedItem> ItemsFrom(Guid memberKey, CommunityProfile profile)
    {
        var withoutExcluded = profile with
        {
            SocialPosts = profile.SocialPosts.Where(p => !IsExcludedPlatform(p.Platform)).ToList(),
        };

        return ProfileTimeline.Entries(withoutExcluded)
            .Where(IsStored)
            .DistinctBy(e => e.ActivityId, StringComparer.Ordinal)
            .Select(e => new ProfileFeedItem(
                memberKey,
                e.ActivityId!,
                e.Group,
                e.IconKey,
                Truncate(e.Title, ProfileFeedItemEntity.MaxTitleLength)!,
                e.Url is { Length: <= ProfileFeedItemEntity.MaxUrlLength } url ? url : null,
                Truncate(e.Meta, ProfileFeedItemEntity.MaxMetaLength),
                e.OwnImageUrl is { Length: <= ProfileFeedItemEntity.MaxUrlLength } image ? image : null,
                e.Date.UtcDateTime,
                InFeed: IsIncluded(e)))
            .ToList();
    }

    /// <summary>
    /// True when a timeline entry goes in the feed: what the profile's highlights show (so no routine package releases and no
    /// issues, see <see cref="ProfileTimelineEntry.IsOutsideHighlights"/>), with an activity id to keep it by, and not from
    /// LinkedIn or Discord. A member's own highlight choices don't apply.
    /// </summary>
    public static bool IsIncluded(ProfileTimelineEntry entry) =>
        !entry.IsOutsideHighlights && IsStored(entry);

    /// <summary>
    /// True when a timeline entry is stored at all: any activity with an activity id to keep it by and a title, not from
    /// LinkedIn or Discord. Issues and routine package releases are stored too, outside the feed, so the profile directory
    /// can order members by any activity (<see cref="ProfileRecencyService"/>).
    /// </summary>
    public static bool IsStored(ProfileTimelineEntry entry) =>
        entry.ActivityId is { Length: > 0 and <= ProfileFeedItemEntity.MaxActivityIdLength }
        && !string.IsNullOrWhiteSpace(entry.Title)
        && !(entry.Group == PlatformActivityGroups.Social && MentionsExcludedPlatform(entry.Meta));

    /// <summary>
    /// True when a stored item may be shown now, given the member's current choices: its section isn't switched off, the
    /// item isn't hidden, its link isn't from a source rejected for them, a blog post isn't suppressed, and activity they
    /// added by hand is still shown on their profile. Whether the profile itself may be shown is checked by the caller.
    /// </summary>
    public static bool IsShown(
        ProfileFeedItem item,
        ProfileFeedMemberChoices choices,
        IReadOnlySet<Guid> suppressedBlogPosts,
        IReadOnlySet<string> shownAddedActivityIds) =>
        IsShown(item.ActivityId, item.Group, item.Url, choices, suppressedBlogPosts, shownAddedActivityIds);

    /// <inheritdoc cref="IsShown(ProfileFeedItem, ProfileFeedMemberChoices, IReadOnlySet{Guid}, IReadOnlySet{string})"/>
    public static bool IsShown(
        ProfileFeedActivityDate item,
        ProfileFeedMemberChoices choices,
        IReadOnlySet<Guid> suppressedBlogPosts,
        IReadOnlySet<string> shownAddedActivityIds) =>
        IsShown(item.ActivityId, item.Group, item.Url, choices, suppressedBlogPosts, shownAddedActivityIds);

    private static bool IsShown(
        string activityId,
        string group,
        string? url,
        ProfileFeedMemberChoices choices,
        IReadOnlySet<Guid> suppressedBlogPosts,
        IReadOnlySet<string> shownAddedActivityIds)
    {
        if (choices.HiddenSections.Contains(group) || choices.HiddenActivityIds.Contains(activityId))
        {
            return false;
        }

        if (url != null && choices.RejectedSources.Any(source => ProfileLinkMatchingService.SourceCovers(source, url)))
        {
            return false;
        }

        if (group == PlatformActivityGroups.Blog
            && Guid.TryParse(activityId, out var postId)
            && suppressedBlogPosts.Contains(postId))
        {
            return false;
        }

        return !ProfileActivityEntry.IsActivityId(activityId) || shownAddedActivityIds.Contains(activityId);
    }

    /// <summary>
    /// The stored items to delete after a member's activity was read again: those no longer in it. Only where the
    /// activity still reaches back that far: an item older than the oldest one now listed in its section has just
    /// dropped out of the profile's window and stays, and a section with nothing listed (perhaps it couldn't be loaded)
    /// is left alone.
    /// </summary>
    public static IReadOnlyList<ProfileFeedItem> Removed(IReadOnlyCollection<ProfileFeedItem> stored, IReadOnlyCollection<ProfileFeedItem> current)
    {
        var currentIds = current.Select(i => i.ActivityId).ToHashSet(StringComparer.Ordinal);
        var oldestPerSection = current
            .GroupBy(i => i.Group, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Min(i => i.DateUtc), StringComparer.Ordinal);

        return stored
            .Where(s => !currentIds.Contains(s.ActivityId)
                && oldestPerSection.TryGetValue(s.Group, out var oldest)
                && s.DateUtc >= oldest)
            .ToList();
    }

    /// <summary>
    /// Puts shown items together into feed entries: one per person, section and day (UTC), so four pull requests merged
    /// on one day read as one entry. Entries are newest first; items within an entry too. Nothing is counted across
    /// people or days: an entry says what one person did, never how they rank.
    /// </summary>
    public static IReadOnlyList<ProfileFeedEntry> Group(IEnumerable<(ProfileFeedPerson Person, ProfileFeedItem Item)> shown) =>
        shown
            // A uProfile is kept apart from the member's own blog posts of the same day: it says something else.
            .GroupBy(s => (s.Item.MemberKey, s.Item.Group, UProfile: ProfileUProfile.IsActivityId(s.Item.ActivityId), Day: DateOnly.FromDateTime(s.Item.DateUtc)))
            .Select(g =>
            {
                var items = g.Select(s => s.Item).OrderByDescending(i => i.DateUtc).ThenBy(i => i.ActivityId, StringComparer.Ordinal).ToList();
                var icons = items.Select(i => i.IconKey).Distinct(StringComparer.Ordinal).ToList();
                return new ProfileFeedEntry(
                    g.First().Person,
                    g.Key.Group,
                    icons.Count == 1 ? icons[0] : ProfileTimeline.IconKey(g.Key.Group),
                    Summary(g.Key.Group, items),
                    g.Key.Day,
                    items);
            })
            .OrderByDescending(e => e.Items[0].DateUtc)
            .ThenBy(e => e.Person.Name, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(e => e.Group, StringComparer.Ordinal)
            .ToList();

    /// <summary>The entries by day, newest day first, keeping their order within a day.</summary>
    public static IReadOnlyList<(DateOnly Day, IReadOnlyList<ProfileFeedEntry> Entries)> ByDay(IEnumerable<ProfileFeedEntry> entries) =>
        entries
            .GroupBy(e => e.Day)
            .OrderByDescending(g => g.Key)
            .Select(g => (g.Key, (IReadOnlyList<ProfileFeedEntry>)g.ToList()))
            .ToList();

    /// <summary>A day's heading: "Today", "Yesterday", otherwise DD-MM-YYYY.</summary>
    public static string DayLabel(DateOnly day, DateOnly today) =>
        day == today ? "Today"
        : day == today.AddDays(-1) ? "Yesterday"
        : day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    /// <summary>What the person did, after their name: "published a blog post", "merged 4 pull requests".</summary>
    public static string Summary(string group, IReadOnlyList<ProfileFeedItem> items)
    {
        var n = items.Count;
        return group switch
        {
            PlatformActivityGroups.Blog when items.All(i => ProfileUProfile.IsActivityId(i.ActivityId)) =>
                n == 1 ? "was featured in uProfile" : $"was featured in {n} uProfiles",
            PlatformActivityGroups.Blog => n == 1 ? "published a blog post" : $"published {n} blog posts",
            PlatformActivityGroups.Videos => n == 1 ? "published a video" : $"published {n} videos",
            PlatformActivityGroups.Packages => n == 1 ? "released a new package" : $"released {n} new packages",
            PlatformActivityGroups.PullRequests => n == 1 ? "merged a pull request" : $"merged {n} pull requests",
            PlatformActivityGroups.Meetups when items.All(i => i.IconKey == ProfileTimelineEntry.TalkIconKey) =>
                n == 1 ? "gave a talk" : $"gave {n} talks",
            PlatformActivityGroups.Meetups => n == 1 ? "took part in an event" : $"took part in {n} events",
            PlatformActivityGroups.Forum when items.All(i => i.IconKey == "solved") =>
                n == 1 ? "had an answer accepted on the forum" : $"had {n} answers accepted on the forum",
            PlatformActivityGroups.Forum => n == 1 ? "posted on the forum" : $"posted {n} times on the forum",
            PlatformActivityGroups.Social => n == 1 ? "posted on social media" : $"posted {n} times on social media",
            _ => n == 1 ? "shared some activity" : $"shared {n} activities",
        };
    }

    private static bool IsExcludedPlatform(string? platform) =>
        platform != null && ExcludedPlatforms.Contains(platform.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>A social entry's meta lists its platforms ("bluesky, mastodon") once copies of one post were merged.</summary>
    private static bool MentionsExcludedPlatform(string? meta) =>
        meta != null && meta.Split(',', StringSplitOptions.TrimEntries).Any(IsExcludedPlatform);

    private static string? Truncate(string? text, int max)
    {
        var trimmed = text?.Trim();
        return trimmed is { Length: > 0 } t ? (t.Length <= max ? t : t[..(max - 1)] + "…") : null;
    }
}

/// <summary>An item of someone's activity, as stored (see <see cref="ProfileFeedItemEntity"/>).</summary>
/// <param name="InFeed">
/// True when the community activity feed shows it (<see cref="ProfileFeed.IsIncluded"/>); false for activity only kept for
/// the profile directory's order, such as issues and routine package releases.
/// </param>
public sealed record ProfileFeedItem(
    Guid MemberKey,
    string ActivityId,
    string Group,
    string IconKey,
    string Title,
    string? Url,
    string? Meta,
    string? ImageUrl,
    DateTime DateUtc,
    bool InFeed = true);

/// <summary>
/// Just enough of a stored feed item to tell whether it may be shown (<see cref="ProfileFeed.IsShown(ProfileFeedActivityDate, ProfileFeedMemberChoices, IReadOnlySet{Guid}, IReadOnlySet{string})"/>)
/// and when it happened: what <see cref="ProfileRecencyService"/> reads and caches.
/// </summary>
public sealed record ProfileFeedActivityDate(
    Guid MemberKey,
    string ActivityId,
    string Group,
    string? Url,
    DateTime DateUtc);

/// <summary>What a member chose to keep off their profile, which keeps it out of the feed too.</summary>
/// <param name="RejectedSources">Sources (link addresses) said not to be theirs; activity from them isn't shown.</param>
public sealed record ProfileFeedMemberChoices(
    IReadOnlySet<string> HiddenSections,
    IReadOnlySet<string> HiddenActivityIds,
    IReadOnlyList<string> RejectedSources)
{
    public static ProfileFeedMemberChoices None { get; } = new(
        new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.Ordinal), []);
}

/// <summary>The person an entry is about, with what's needed to link to and show them.</summary>
public sealed record ProfileFeedPerson(Guid MemberKey, string Name, string ProfileUrl, string AvatarUrl);

/// <summary>
/// One entry of the feed: what one person did in one section on one day (UTC), e.g. "merged 4 pull requests", with the
/// items themselves, newest first.
/// </summary>
public sealed record ProfileFeedEntry(
    ProfileFeedPerson Person,
    string Group,
    string IconKey,
    string Summary,
    DateOnly Day,
    IReadOnlyList<ProfileFeedItem> Items)
{
    /// <summary>A stable id for the entry: one person, section and day.</summary>
    public string Key => $"{Person.MemberKey:N}-{Group}-{Day:yyyyMMdd}";
}

/// <summary>A page of the feed, and the day the next page starts before (null when there's nothing older).</summary>
public sealed record ProfileFeedPage(IReadOnlyList<ProfileFeedEntry> Entries, DateOnly? NextBefore)
{
    public static ProfileFeedPage Empty { get; } = new([], null);
}
