using UmbracoCommunity.Web.Features.Profiles;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileActivityGraphTests
{
    // A Thursday.
    private static readonly DateOnly Today = new(2026, 11, 12);

    private static DateTimeOffset On(int year, int month, int day) => new(year, month, day, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_graph_covers_twelve_months_in_weeks_starting_on_monday()
    {
        var graph = ProfileActivityGraph.Build([], Today);

        Assert.NotEmpty(graph.Weeks);
        Assert.All(graph.Weeks, w => Assert.True(w.Start.DayOfWeek == DayOfWeek.Monday));
        Assert.Equal(new DateOnly(2025, 11, 10), graph.Weeks[0].Start);
        Assert.Equal(new DateOnly(2026, 11, 9), graph.Weeks[^1].Start);
        Assert.Equal(53, graph.Weeks.Count());
    }

    [Fact]
    public void Activity_is_counted_in_the_week_it_happened()
    {
        var graph = ProfileActivityGraph.Build(
            [On(2026, 11, 9), On(2026, 11, 12), On(2026, 11, 2), On(2026, 11, 8)],
            Today);

        Assert.Equal(2, graph.Weeks[^1].Count);
        Assert.Equal(2, graph.Weeks[^2].Count);
        Assert.Equal(4, graph.Weeks.Sum(w => w.Count));
    }

    [Fact]
    public void Activity_outside_the_last_twelve_months_is_ignored()
    {
        var graph = ProfileActivityGraph.Build([On(2025, 11, 12), On(2026, 11, 13), On(2024, 1, 1)], Today);

        Assert.True(graph.IsEmpty);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 3)]
    [InlineData(5, 4)]
    [InlineData(40, 4)]
    public void A_week_is_shaded_in_fixed_steps(int count, int level)
    {
        Assert.Equal(level, ProfileActivityGraph.Level(count));
    }

    [Fact]
    public void The_text_alternative_lists_each_month_with_how_much_happened()
    {
        var graph = ProfileActivityGraph.Build([On(2026, 3, 2), On(2026, 3, 20), On(2026, 11, 1)], Today);

        Assert.Equal("Nov 2025", graph.Months.First().Label);
        Assert.Equal("Nov 2026", graph.Months.Last().Label);
        Assert.Equal(2, graph.Months.Single(m => m.Label == "Mar 2026").Count);
        Assert.Equal(1, graph.Months.Single(m => m.Label == "Nov 2026").Count);
        Assert.Equal(0, graph.Months.Single(m => m.Label == "Apr 2026").Count);
    }

    [Fact]
    public void The_week_a_month_starts_in_carries_its_three_letter_name()
    {
        var graph = ProfileActivityGraph.Build([], Today);

        // 1 June 2026 is a Monday; 1 March 2026 is a Sunday, so it falls in the week starting 23 February.
        Assert.Equal("Jun", graph.Weeks.Single(w => w.Start == new DateOnly(2026, 6, 1)).MonthStart);
        Assert.Equal("Mar", graph.Weeks.Single(w => w.Start == new DateOnly(2026, 2, 23)).MonthStart);
        Assert.Null(graph.Weeks.Single(w => w.Start == new DateOnly(2026, 3, 2)).MonthStart);
        Assert.Equal(12, graph.Weeks.Count(w => w.MonthStart != null));
    }

    [Fact]
    public void Without_activity_the_graph_is_empty()
    {
        Assert.True(ProfileActivityGraph.Build([], Today).IsEmpty);
        Assert.False(ProfileActivityGraph.Build([On(2026, 10, 1)], Today).IsEmpty);
    }

    private static ProfileTimelineEntry Entry(string group, DateTimeOffset date, string? url = null) =>
        new(group, null, "x", url, null, date, null, null);

    [Fact]
    public void The_summary_counts_each_type_in_the_window_and_skips_the_rest()
    {
        var summary = ProfileActivityGraph.Summarise(
            [
                // Four releases of two packages: the summary counts the releases.
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Packages, On(2026, 11, 1), "https://www.nuget.org/packages/Cultiv.Hangfire/5.5.2"),
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Packages, On(2026, 9, 1), "https://www.nuget.org/packages/Cultiv.Hangfire/5.5.1"),
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Packages, On(2026, 7, 1), "https://www.nuget.org/packages/cultiv.hangfire/5.4.0"),
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Packages, On(2026, 7, 2), "https://www.nuget.org/packages/Umbraco.Community.ManifestPeek/19.0.0"),
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Blog, On(2026, 10, 1)),
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Videos, On(2024, 1, 1)),
            ],
            Today);

        Assert.Equal(new[] { new ProfileActivitySummaryItem(1, "blog post", "blog"), new ProfileActivitySummaryItem(4, "package releases", "package") }, summary);
    }

    [Fact]
    public void Forum_figures_come_from_the_counts_and_solutions_do_not_count_as_posts()
    {
        var forum = Web.Features.Profiles.Models.PlatformActivityGroups.Forum;
        var summary = ProfileActivityGraph.Summarise(
            [
                Entry(forum, On(2026, 11, 1)),
                Entry(forum, On(2026, 10, 1)) with { IsSolution = true },
            ],
            Today,
            new Web.Features.Profiles.Models.PlatformForumStats(13, 31, 2));

        Assert.Equal(new[] { (13, "forum posts"), (31, "forum replies"), (2, "solved answers") }, summary.Select(i => (i.Count, i.Label)));
    }

    [Fact]
    public void Solved_answers_are_counted_over_the_same_rolling_window_not_the_forum_counts_calendar_months()
    {
        var forum = Web.Features.Profiles.Models.PlatformActivityGroups.Forum;
        var summary = ProfileActivityGraph.Summarise(
            [],
            Today,
            // The forum counts (whole calendar months) miss the answers of the window's first weeks; the listed ones don't.
            new Web.Features.Profiles.Models.PlatformForumStats(9, 17, 0),
            new Dictionary<string, int> { [forum] = 10, [ProfileActivityGraph.SolvedKey] = 2 });

        Assert.Equal(new[] { (10, "forum posts"), (17, "forum replies"), (2, "solved answers") }, summary.Select(i => (i.Count, i.Label)));
    }

    [Fact]
    public void Exact_counts_replace_what_the_timeline_holds()
    {
        var groups = Web.Features.Profiles.Models.PlatformActivityGroups.Packages;
        var summary = ProfileActivityGraph.Summarise(
            [Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Social, On(2026, 11, 1))],
            Today,
            windowCounts: new Dictionary<string, int> { [Web.Features.Profiles.Models.PlatformActivityGroups.Social] = 214, [groups] = 7 });

        Assert.Equal(new[] { (7, "package releases"), (214, "social posts") }, summary.Select(i => (i.Count, i.Label)));
    }

    [Fact]
    public void Reviews_follow_the_pull_requests_and_issue_comments_the_issues_opened()
    {
        var summary = ProfileActivityGraph.Summarise(
            [],
            Today,
            windowCounts: new Dictionary<string, int>
            {
                [Web.Features.Profiles.Models.PlatformActivityGroups.PullRequests] = 3,
                [Web.Features.Profiles.Models.PlatformActivityGroups.Issues] = 1,
                [ProfileActivityGraph.IssueCommentsKey] = 12,
                [ProfileActivityGraph.ReviewsKey] = 1,
            });

        Assert.Equal(new[]
        {
            new ProfileActivitySummaryItem(3, "merged pull requests", "pullrequest"),
            new ProfileActivitySummaryItem(1, "pull request review", "review"),
            new ProfileActivitySummaryItem(1, "issue opened", "issue"),
            new ProfileActivitySummaryItem(12, "issue comments", "comment"),
        }, summary);
    }

    [Fact]
    public void Codegardens_attended_count_as_events()
    {
        var summary = ProfileActivityGraph.Summarise(
            [
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Meetups, On(2026, 6, 10)) with { IsCodegarden = true },
                Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Meetups, On(2026, 5, 1)),
            ],
            Today);

        Assert.Equal(new[] { new ProfileActivitySummaryItem(2, "events", "meetup") }, summary);
    }

    [Fact]
    public void A_uProfile_is_not_counted_as_a_blog_post()
    {
        var uProfile = new ProfileTimelineEntry(
            Web.Features.Profiles.Models.PlatformActivityGroups.Blog,
            Web.Features.Profiles.Models.ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-x/"),
            "uProfile", "https://umbraco.com/blog/uprofile-x/", null, On(2026, 9, 3), null, null);

        Assert.Empty(ProfileActivityGraph.Summarise([uProfile], Today));
        Assert.Equal(
            new[] { new ProfileActivitySummaryItem(1, "blog post", "blog") },
            ProfileActivityGraph.Summarise([uProfile, Entry(Web.Features.Profiles.Models.PlatformActivityGroups.Blog, On(2026, 9, 1))], Today));
    }
}
