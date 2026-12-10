using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// What a member did in the year their Umbraco Wrapped covers (the card's season year, 1 January to 31 December), as
/// the share page shows it: one figure per kind of activity, with the profile page's own labels and icons
/// (<see cref="ProfileActivityGraph.Summarise"/>), kinds with nothing left out.
/// </summary>
/// <remarks>
/// Counted from the dates of the timeline entries a visitor sees on the profile page. That activity reaches back 12
/// months (<see cref="ProfileActivityService"/>), so the count runs from the later of 1 January and the start of those 12
/// months, to the earlier of 31 December and today. Forum replies, GitHub issue comments and pull request reviews have
/// no dates (they are only ever counted, never listed): they are the profile's 12-month totals, the same figures as its
/// activity summary, so their figures say "in the last 12 months".
/// <para>
/// After the events figure come two that are part of it: the events the member hosted and the talks they gave (speaking
/// at an event, plus talks added by hand, which are in the "other" section). An event they hosted and spoke at counts in
/// both.
/// </para>
/// </remarks>
/// <param name="Items">The figures, in the profile page's order; never empty.</param>
public sealed record SeasonCardYearStats(IReadOnlyList<ProfileActivitySummaryItem> Items)
{
    // A section's place in the profile page's order (see Rank).
    // Sections are three apart, leaving room for the figures that follow one: forum replies, then solved answers.
    private static int SectionRank(string group) => PlatformActivityGroups.All.ToList().IndexOf(group) * 3;

    /// <summary>
    /// How many columns the share page lays the figures out in beside the card: up to three in one row, two for four to
    /// six, three for seven or more, so the rows fill the height of the card.
    /// </summary>
    public int Columns => Items.Count switch
    {
        <= 3 => Items.Count,
        <= 6 => 2,
        _ => 3,
    };

    /// <summary>How many columns the last figure spans, so the last row is full rather than leaving a gap.</summary>
    public int LastSpan => Items.Count % Columns is var rest && rest == 0 ? 1 : Columns - rest + 1;

    /// <summary>True when the figures fill rows to the card's height (four or more), rather than one row of squares.</summary>
    public bool FillsCardHeight => Items.Count > 3;

    /// <summary>The words under the forum replies figure, which is a 12-month total rather than the year's.</summary>
    public static string ForumRepliesLabel(int count) =>
        count == 1 ? "forum reply in the last 12 months" : "forum replies in the last 12 months";

    /// <summary>The icon key of the events hosted figure.</summary>
    public const string HostedIconKey = "hosted";

    /// <summary>The icon key of the talks given figure.</summary>
    public const string TalkIconKey = "talk";

    /// <summary>The words under the issue comments figure, which is a 12-month total rather than the year's.</summary>
    public static string IssueCommentsLabel(int count) =>
        count == 1 ? "issue comment in the last 12 months" : "issue comments in the last 12 months";

    /// <summary>The words under the pull request reviews figure, which is a 12-month total rather than the year's.</summary>
    public static string ReviewsLabel(int count) =>
        count == 1 ? "pull request review in the last 12 months" : "pull request reviews in the last 12 months";

    /// <summary>
    /// The figures for <paramref name="year"/> from <paramref name="entries"/> as of <paramref name="today"/>, plus
    /// <paramref name="forumReplies"/>, <paramref name="issueComments"/> and <paramref name="reviews"/> (12-month totals)
    /// when above 0, or null when there is nothing to show.
    /// </summary>
    public static SeasonCardYearStats? For(
        IEnumerable<ProfileTimelineEntry> entries, int year, DateOnly today, int forumReplies = 0, int issueComments = 0, int reviews = 0)
    {
        var activityStart = today.AddMonths(-12).AddDays(1);
        var from = Max(new DateOnly(year, 1, 1), activityStart);
        var to = Min(new DateOnly(year, 12, 31), today);

        var items = new List<ProfileActivitySummaryItem>();
        if (from <= to)
        {
            var inYear = entries.Where(e => DateOnly.FromDateTime(e.Date.UtcDateTime) is var day && day >= from && day <= to);

            // At most a year, ending on `to`, so Summarise's own 12-month window holds every day in it.
            var counted = inYear.ToList();
            items.AddRange(ProfileActivityGraph.Summarise(counted, to));

            var hosted = counted.Count(e => e.IsHosting);
            var talks = counted.Count(e => e.IsTalk);
            Insert(items, hosted, n => n == 1 ? "event hosted" : "events hosted", HostedIconKey);
            Insert(items, talks, n => n == 1 ? "talk given" : "talks given", TalkIconKey);
        }

        // Each where the profile page puts it: replies after forum posts and before solved answers, reviews after merged
        // pull requests, issue comments after issues opened, all before the sections that follow.
        Insert(items, forumReplies, ForumRepliesLabel, ProfileActivityGraph.ReplyIconKey);
        Insert(items, reviews, ReviewsLabel, ProfileActivityGraph.ReviewIconKey);
        Insert(items, issueComments, IssueCommentsLabel, ProfileActivityGraph.IssueCommentIconKey);

        return items.Count == 0 ? null : new SeasonCardYearStats(items);
    }

    // Adds a 12-month total, when above 0, in front of the first figure that comes after it in the profile page's order.
    private static void Insert(List<ProfileActivitySummaryItem> items, int count, Func<int, string> label, string iconKey)
    {
        if (count <= 0)
        {
            return;
        }

        var item = new ProfileActivitySummaryItem(count, label(count), iconKey);
        var index = items.FindIndex(i => Rank(i) > Rank(item));
        items.Insert(index < 0 ? items.Count : index, item);
    }

    // A figure's place in the profile page's order: each section by its place in PlatformActivityGroups.All, and the
    // figures that belong to a section just after it (forum replies, then solved answers, after forum posts; events
    // hosted, then talks given, after events).
    private static int Rank(ProfileActivitySummaryItem item)
    {
        if (item.IconKey == ProfileActivityGraph.ReplyIconKey)
        {
            return SectionRank(PlatformActivityGroups.Forum) + 1;
        }

        if (item.IconKey == ProfileActivityGraph.SolvedKey)
        {
            return SectionRank(PlatformActivityGroups.Forum) + 2;
        }

        if (item.IconKey == ProfileActivityGraph.ReviewIconKey)
        {
            return SectionRank(PlatformActivityGroups.PullRequests) + 1;
        }

        if (item.IconKey == ProfileActivityGraph.IssueCommentIconKey)
        {
            return SectionRank(PlatformActivityGroups.Issues) + 1;
        }

        if (item.IconKey == HostedIconKey)
        {
            return SectionRank(PlatformActivityGroups.Meetups) + 1;
        }

        if (item.IconKey == TalkIconKey)
        {
            return SectionRank(PlatformActivityGroups.Meetups) + 2;
        }

        var group = PlatformActivityGroups.All.FirstOrDefault(g => ProfileTimeline.IconKey(g) == item.IconKey);
        return group == null ? int.MaxValue : SectionRank(group);
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
