using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// The full history of a member's activity, for the profile timeline and the account page's Timeline editor: what the
/// profile holds (the last 12 months and the newest items of each group, see <see cref="ProfileActivityService"/>) plus
/// everything older from the content platform.
/// </summary>
/// <remarks>
/// <para>The older part hardly changes, so it is fetched in the background (see <see cref="ProfileHistoryFillQueue"/>),
/// never inside a page request, and kept for <see cref="FreshFor"/>; after that the stale copy is still used while a new
/// one is fetched. Only the groups the profile may not hold all of (<see cref="CommunityProfile.PartialGroups"/>) are
/// fetched; most profiles have none.</para>
/// <para>The social section has none: whether two posts are the same post shared twice is for a model to say (see
/// <see cref="ICrossPostJudge"/>), and it is only asked about the posts the profile holds. The "other" section is activity
/// added by hand only, which the profile always holds all of.</para>
/// </remarks>
public static class ProfileHistory
{
    /// <summary>How many items each request to the platform asks for: the most it gives.</summary>
    public const int PageLimit = 100;

    /// <summary>The pause between two requests of one fill, so a fill is a slow trickle rather than a burst.</summary>
    public static readonly TimeSpan DelayBetweenRequests = TimeSpan.FromMilliseconds(250);

    /// <summary>How many members' histories are fetched at once, across the site.</summary>
    public const int MaxConcurrentFills = 2;

    /// <summary>How long a fetched history is used before it is fetched again (in the background, the old copy used meanwhile).</summary>
    public static readonly TimeSpan FreshFor = TimeSpan.FromHours(24);

    /// <summary>How long a fetched history is kept at all, so a stale copy can be used while a new one is fetched.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(7);

    /// <summary>The most one fill may take; a fill cut off keeps what it fetched, briefly (see <see cref="ProfileHistorySnapshot.IsComplete"/>).</summary>
    public static readonly TimeSpan FillTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How far into the profile's 12-month window the older part reaches: the window moves on every day while a fetched
    /// history is kept, so the two overlap, and what is in both is shown once (see <see cref="Merge"/>).
    /// </summary>
    public const int WindowOverlapDays = 7;

    /// <summary>The platform groups whose older items can be fetched: every activity section except social and other, events attended and talks at Umbraco's events.</summary>
    public static readonly IReadOnlyList<string> FillableGroups =
    [
        PlatformActivityGroups.Blog,
        PlatformActivityGroups.Videos,
        PlatformActivityGroups.Forum,
        PlatformActivityGroups.Packages,
        PlatformActivityGroups.Meetups,
        ProfileActivityService.EventsGroup,
        ProfileActivityService.TalksGroup,
        PlatformActivityGroups.PullRequests,
        PlatformActivityGroups.Issues,
    ];

    /// <summary>The groups of <paramref name="profile"/> whose older items are fetched: those it may not hold all of.</summary>
    public static IReadOnlySet<string> GroupsToFill(CommunityProfile profile) =>
        FillableGroups.Where(profile.PartialGroups.Contains).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The profile's items together with <paramref name="older"/>'s, in the groups it covers. An item in both is shown once,
    /// as the profile holds it: matched by activity id, by address in the sections that show one item per address (an
    /// event signed up for and spoken at is one item, shown as the most notable), and by name for events attended.
    /// </summary>
    public static CommunityProfile Merge(CommunityProfile profile, ProfileHistorySnapshot older)
    {
        bool Covers(string group) => older.Groups.Contains(group);

        return profile with
        {
            BlogPosts = Covers(PlatformActivityGroups.Blog)
                ? Union(profile.BlogPosts, older.BlogPosts, p => Keys(p.ActivityId, null, null), p => p.PublishedAt)
                : profile.BlogPosts,
            Videos = Covers(PlatformActivityGroups.Videos)
                ? Union(profile.Videos, older.Videos, v => Keys(v.ActivityId, null, null), v => v.PublishedAt ?? DateTimeOffset.MinValue)
                : profile.Videos,
            ForumPosts = Covers(PlatformActivityGroups.Forum)
                ? Union(profile.ForumPosts, older.ForumPosts, p => Keys(p.ActivityId, null, null), p => p.PostedAt)
                : profile.ForumPosts,
            Packages = Covers(PlatformActivityGroups.Packages)
                ? Union(profile.Packages, older.Packages, p => Keys(p.ActivityId, p.Url, null), p => p.Date ?? DateTimeOffset.MinValue)
                : profile.Packages,
            Meetups = Covers(PlatformActivityGroups.Meetups) ? MergeMeetups(profile.Meetups, older.Meetups) : profile.Meetups,
            EventsAttended = Covers(ProfileActivityService.EventsGroup)
                ? Union(profile.EventsAttended, older.EventsAttended, c => Keys(c.ActivityId, null, c.EventName), c => c.Date)
                : profile.EventsAttended,
            EventTalks = Covers(ProfileActivityService.TalksGroup)
                ? Union(profile.EventTalks, older.EventTalks, t => Keys(t.ActivityId, null, null), t => t.Date)
                : profile.EventTalks,
            PullRequests = Covers(PlatformActivityGroups.PullRequests)
                ? Union(profile.PullRequests, older.PullRequests, p => Keys(p.ActivityId, p.Url, null), p => p.Date)
                : profile.PullRequests,
            Issues = Covers(PlatformActivityGroups.Issues)
                ? Union(profile.Issues, older.Issues, i => Keys(i.ActivityId, i.Url, null), i => i.Date)
                : profile.Issues,
        };
    }

    /// <summary>The held items, then the older ones not among them, newest first.</summary>
    private static IReadOnlyList<T> Union<T>(
        IReadOnlyList<T> held, IReadOnlyList<T> older, Func<T, IEnumerable<string>> keys, Func<T, DateTimeOffset> date)
    {
        var seen = held.SelectMany(keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return held.Concat(older.Where(o => !keys(o).Any(seen.Contains))).OrderByDescending(date).ToList();
    }

    /// <summary>
    /// Meet-ups: one per address, as the most notable (speaking, then hosting, then signing up; the newest of equals), so an
    /// event whose activities fall either side of the window's edge is still one item. Items without an address are kept,
    /// once per activity id.
    /// </summary>
    private static IReadOnlyList<ProfileMeetup> MergeMeetups(IReadOnlyList<ProfileMeetup> held, IReadOnlyList<ProfileMeetup> older)
    {
        var heldIds = held.Select(m => m.ActivityId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return held
            .Concat(older.Where(m => m.ActivityId == null || !heldIds.Contains(m.ActivityId)))
            .GroupBy(m => m.Url ?? "\0" + (m.ActivityId ?? Guid.NewGuid().ToString()), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(m => ActionRank(m.Action)).ThenByDescending(m => m.Date).First())
            .OrderByDescending(m => m.Date)
            .ToList();
    }

    private static int ActionRank(string action) => action switch
    {
        "Spoke at" => 2,
        "Hosted" => 1,
        _ => 0,
    };

    private static IEnumerable<string> Keys(string? activityId, string? url, string? eventName)
    {
        if (!string.IsNullOrEmpty(activityId))
        {
            yield return "id:" + activityId;
        }

        if (!string.IsNullOrEmpty(url))
        {
            yield return "url:" + url;
        }

        if (!string.IsNullOrWhiteSpace(eventName))
        {
            yield return "codegarden:" + eventName.Trim();
        }
    }
}

/// <summary>
/// A member's activity older than the profile's 12-month window, in the groups fetched (see <see cref="ProfileHistory"/>),
/// as the platform gave it: rejected sources and the member's choices are applied after the cache, on every request.
/// </summary>
/// <param name="Groups">The groups fetched.</param>
/// <param name="FreshUntil">When it should be fetched again (the copy is used until a new one is there).</param>
/// <param name="IsComplete">False when the fill failed or was cut off part-way: what it got is used, and fetched again soon.</param>
public sealed record ProfileHistorySnapshot(IReadOnlySet<string> Groups, DateTimeOffset FreshUntil, bool IsComplete)
{
    public IReadOnlyList<ProfileBlogPost> BlogPosts { get; init; } = [];

    public IReadOnlyList<ProfileVideo> Videos { get; init; } = [];

    public IReadOnlyList<ProfileForumPost> ForumPosts { get; init; } = [];

    public IReadOnlyList<ProfilePackage> Packages { get; init; } = [];

    public IReadOnlyList<ProfileMeetup> Meetups { get; init; } = [];

    public IReadOnlyList<ProfileEventAttendance> EventsAttended { get; init; } = [];

    public IReadOnlyList<ProfileEventTalk> EventTalks { get; init; } = [];

    public IReadOnlyList<ProfileGitHubItem> PullRequests { get; init; } = [];

    public IReadOnlyList<ProfileGitHubItem> Issues { get; init; } = [];

    /// <summary>How many items it holds.</summary>
    public int Count =>
        BlogPosts.Count + Videos.Count + ForumPosts.Count + Packages.Count + Meetups.Count + EventsAttended.Count + EventTalks.Count + PullRequests.Count + Issues.Count;
}

/// <summary>A profile's full activity (see <see cref="ProfileHistory"/>), and whether its older part is still being fetched.</summary>
/// <param name="Profile">The profile with its older activity added when it is cached; choices not applied.</param>
/// <param name="IsFilling">True while the older part isn't cached yet but is being fetched (the profile then holds only its usual items).</param>
public sealed record ProfileFullActivity(CommunityProfile Profile, bool IsFilling);
