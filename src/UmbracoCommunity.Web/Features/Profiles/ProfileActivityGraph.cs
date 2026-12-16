using System.Globalization;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// The profile's activity graph: the last 12 months, one cell per week (weeks start on Monday, UTC), shaded by how
/// much was going on that week. Built from the timeline's dates. The levels are fixed steps, not relative to
/// anyone else, and the graph carries a per-month text alternative so it never relies on colour alone.
/// </summary>
/// <param name="Weeks">The weeks, oldest first. The first starts on the Monday on or before the window's start.</param>
/// <param name="Months">The months in the window, oldest first, with how many items each had.</param>
public sealed record ProfileActivityGraph(
    IReadOnlyList<ProfileActivityGraphWeek> Weeks,
    IReadOnlyList<ProfileActivityGraphMonth> Months)
{
    public const int MaxLevel = 4;

    /// <summary>The key of the solved-answers count among the window counts (it isn't a section of its own).</summary>
    public const string SolvedKey = "solved";

    /// <summary>The key of the GitHub issue comments count among the window counts (they are counted, never listed).</summary>
    public const string IssueCommentsKey = "issuecomments";

    /// <summary>The key of the GitHub pull request reviews count among the window counts (they are counted, never listed).</summary>
    public const string ReviewsKey = "reviews";

    /// <summary>The section a window count belongs to, so it goes when the member switches that section off.</summary>
    public static string SectionOf(string countKey) => countKey switch
    {
        SolvedKey => Models.PlatformActivityGroups.Forum,
        IssueCommentsKey => Models.PlatformActivityGroups.Issues,
        ReviewsKey => Models.PlatformActivityGroups.PullRequests,
        _ => countKey,
    };

    /// <summary>The icon key of the forum replies figure.</summary>
    public const string ReplyIconKey = "reply";

    /// <summary>The icon key of the pull request reviews figure.</summary>
    public const string ReviewIconKey = "review";

    /// <summary>The icon key of the issue comments figure.</summary>
    public const string IssueCommentIconKey = "comment";

    /// <summary>True when nothing happened in the window; the graph is not shown then.</summary>
    public bool IsEmpty => Weeks.All(w => w.Count == 0);

    /// <summary>What happened in the window, by type, e.g. "3 package releases"; empty when the graph has none. See <see cref="Summarise"/>.</summary>
    public IReadOnlyList<ProfileActivitySummaryItem> Summary { get; init; } = [];

    /// <summary>
    /// One figure per type for the 12 months up to and including <paramref name="today"/>, in the order of
    /// <see cref="Models.PlatformActivityGroups.All"/>. Types with nothing in the window are left out. Each timeline
    /// entry counts once; a package release is an entry of its own, so "package releases" counts releases.
    /// <paramref name="windowCounts"/> (exact, by section) replace what the timeline holds, and forum topics, replies and
    /// solved answers use <paramref name="forumStats"/> (the platform's exact counts; replies are never listed) when there
    /// are any, else the timeline.
    /// </summary>
    public static IReadOnlyList<ProfileActivitySummaryItem> Summarise(
        IEnumerable<ProfileTimelineEntry> entries, DateOnly today, Models.PlatformForumStats? forumStats = null,
        IReadOnlyDictionary<string, int>? windowCounts = null)
    {
        var windowStart = today.AddMonths(-12).AddDays(1);
        var inWindow = entries
            .Where(e => DateOnly.FromDateTime(e.Date.UtcDateTime) is var d && d >= windowStart && d <= today)
            .ToList();
        // A uProfile is in the Blog posts section but isn't a post the member wrote, so it is never counted.
        var counts = inWindow
            .Where(e => !e.IsSolution && !e.IsUProfile)
            .GroupBy(e => e.Group)
            .ToDictionary(g => g.Key, g => g.Count());
        // The timeline only holds the newest few items of a section; the exact counts cover the whole window.
        foreach (var (group, count) in windowCounts ?? new Dictionary<string, int>())
        {
            if (group is not (SolvedKey or IssueCommentsKey or ReviewsKey))
            {
                counts[group] = count;
            }
        }

        // Topics and solved answers are listed, so they are counted over the same rolling window as everything else (they
        // are in windowCounts). Replies are never listed, so they come from the forum counts, which cover whole calendar
        // months and so can start a little after the window does. Without the window's counts, the forum counts stand in
        // for topics and solved answers too.
        if (forumStats != null && windowCounts?.ContainsKey(Models.PlatformActivityGroups.Forum) != true)
        {
            counts[Models.PlatformActivityGroups.Forum] = forumStats.TopicsCreated;
        }

        var solved = windowCounts != null && windowCounts.TryGetValue(SolvedKey, out var listedSolved)
            ? listedSolved
            : forumStats?.Solutions ?? inWindow.Count(e => e.IsSolution);
        var replies = forumStats?.Replies ?? 0;
        var issueComments = windowCounts?.GetValueOrDefault(IssueCommentsKey) ?? 0;
        var reviews = windowCounts?.GetValueOrDefault(ReviewsKey) ?? 0;

        var items = new List<ProfileActivitySummaryItem>();
        foreach (var group in Models.PlatformActivityGroups.All)
        {
            if (counts.TryGetValue(group, out var count) && count > 0)
            {
                items.Add(new ProfileActivitySummaryItem(count, Label(group, count), ProfileTimeline.IconKey(group)));
            }

            if (group == Models.PlatformActivityGroups.Forum)
            {
                if (replies > 0)
                {
                    items.Add(new ProfileActivitySummaryItem(replies, replies == 1 ? "forum reply" : "forum replies", ReplyIconKey));
                }

                if (solved > 0)
                {
                    items.Add(new ProfileActivitySummaryItem(solved, solved == 1 ? "solved answer" : "solved answers", "solved"));
                }
            }

            if (group == Models.PlatformActivityGroups.PullRequests && reviews > 0)
            {
                items.Add(new ProfileActivitySummaryItem(
                    reviews, reviews == 1 ? "pull request review" : "pull request reviews", ReviewIconKey));
            }

            if (group == Models.PlatformActivityGroups.Issues && issueComments > 0)
            {
                items.Add(new ProfileActivitySummaryItem(
                    issueComments, issueComments == 1 ? "issue comment" : "issue comments", IssueCommentIconKey));
            }
        }

        return items;
    }

    /// <summary>
    /// Buckets <paramref name="dates"/> into the weeks of the 12 months up to and including <paramref name="today"/>.
    /// Dates outside the window are ignored.
    /// </summary>
    public static ProfileActivityGraph Build(IEnumerable<DateTimeOffset> dates, DateOnly today)
    {
        var windowStart = today.AddMonths(-12).AddDays(1);
        var firstWeek = windowStart.AddDays(-DaysSinceMonday(windowStart));

        var days = dates
            .Select(d => DateOnly.FromDateTime(d.UtcDateTime))
            .Where(d => d >= windowStart && d <= today)
            .ToList();

        var weeks = new List<ProfileActivityGraphWeek>();
        for (var start = firstWeek; start <= today; start = start.AddDays(7))
        {
            var end = start.AddDays(6);
            var count = days.Count(d => d >= start && d <= end);
            var monthStart = start.Day == 1 || end.Day < start.Day ? new DateOnly(end.Year, end.Month, 1) : (DateOnly?)null;
            weeks.Add(new ProfileActivityGraphWeek(start, count, Level(count))
            {
                MonthStart = monthStart?.ToString("MMM", CultureInfo.InvariantCulture),
            });
        }

        var months = new List<ProfileActivityGraphMonth>();
        for (var month = new DateOnly(windowStart.Year, windowStart.Month, 1); month <= today; month = month.AddMonths(1))
        {
            var count = days.Count(d => d.Year == month.Year && d.Month == month.Month);
            months.Add(new ProfileActivityGraphMonth(ProfileTimeline.MonthLabel(month.Year, month.Month), count));
        }

        return new ProfileActivityGraph(weeks, months);
    }

    /// <summary>The words that go with a count, e.g. "blog posts" (singular for 1).</summary>
    private static string Label(string group, int count)
    {
        var one = count == 1;
        return group switch
        {
            Models.PlatformActivityGroups.Blog => one ? "blog post" : "blog posts",
            Models.PlatformActivityGroups.Videos => one ? "video" : "videos",
            Models.PlatformActivityGroups.Packages => one ? "package release" : "package releases",
            Models.PlatformActivityGroups.Meetups => one ? "event" : "events",
            Models.PlatformActivityGroups.Forum => one ? "forum post" : "forum posts",
            Models.PlatformActivityGroups.Social => one ? "social post" : "social posts",
            Models.PlatformActivityGroups.PullRequests => one ? "merged pull request" : "merged pull requests",
            Models.PlatformActivityGroups.Issues => one ? "issue opened" : "issues opened",
            _ => one ? "other activity" : "other activities",
        };
    }

    /// <summary>How a week is shaded: 0 for nothing, then 1, 2, 3–4, and 5 or more items.</summary>
    public static int Level(int count) => count switch
    {
        <= 0 => 0,
        1 => 1,
        2 => 2,
        <= 4 => 3,
        _ => MaxLevel,
    };

    private static int DaysSinceMonday(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;
}

/// <summary>A week of the activity graph, starting on <paramref name="Start"/> (a Monday).</summary>
public sealed record ProfileActivityGraphWeek(DateOnly Start, int Count, int Level)
{
    /// <summary>The three-letter name of the month whose first day falls in this week, e.g. "Mar"; otherwise null.</summary>
    public string? MonthStart { get; init; }
}

/// <summary>A month of the activity graph's text alternative, e.g. "Mar 2026".</summary>
public sealed record ProfileActivityGraphMonth(string Label, int Count);

/// <summary>One figure of the activity summary, e.g. 3 and "package releases".</summary>
public sealed record ProfileActivitySummaryItem(int Count, string Label, string IconKey);
