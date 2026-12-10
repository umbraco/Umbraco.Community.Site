using Moq;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.SeasonCards;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

/// <summary>The share page's figures for the year an Umbraco Wrapped covers, and the visitor's view they come from.</summary>
public class SeasonCardYearStatsTests
{
    private static ProfileTimelineEntry Entry(string group, int year, int month, int day, bool solution = false) =>
        new(group, $"{group}-{year}-{month}-{day}", "Title", null, null, new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero), null, null)
        {
            IsSolution = solution,
        };

    [Fact]
    public void Only_the_wrapped_year_is_counted_by_kind_in_the_profile_pages_order_and_with_its_labels()
    {
        ProfileTimelineEntry[] entries =
        [
            Entry(PlatformActivityGroups.Blog, 2026, 1, 1),
            Entry(PlatformActivityGroups.Blog, 2026, 6, 15),
            Entry(PlatformActivityGroups.Blog, 2025, 12, 31),
            Entry(PlatformActivityGroups.Blog, 2027, 1, 2),
            Entry(PlatformActivityGroups.Packages, 2026, 12, 31),
            Entry(PlatformActivityGroups.Forum, 2026, 3, 3),
            Entry(PlatformActivityGroups.Forum, 2026, 4, 4, solution: true),
        ];

        var stats = SeasonCardYearStats.For(entries, 2026, new DateOnly(2026, 12, 31))!;

        Assert.Equal(new[]
        {
            "2 blog posts",
            "1 forum post",
            "1 solved answer",
            "1 package release",
        }, stats.Items.Select(i => $"{i.Count} {i.Label}"));
    }

    [Fact]
    public void Forum_replies_are_the_12_month_total_said_as_such_and_sit_where_the_profile_page_puts_them()
    {
        ProfileTimelineEntry[] entries =
        [
            Entry(PlatformActivityGroups.Blog, 2026, 2, 1),
            Entry(PlatformActivityGroups.Forum, 2026, 3, 3),
            Entry(PlatformActivityGroups.Forum, 2026, 4, 4, solution: true),
            Entry(PlatformActivityGroups.Packages, 2026, 5, 5),
        ];

        var stats = SeasonCardYearStats.For(entries, 2026, new DateOnly(2026, 12, 31), forumReplies: 81)!;

        Assert.Equal(new[]
        {
            "1 blog post",
            "1 forum post",
            "81 forum replies in the last 12 months",
            "1 solved answer",
            "1 package release",
        }, stats.Items.Select(i => $"{i.Count} {i.Label}"));
        Assert.Equal(ProfileActivityGraph.ReplyIconKey, stats.Items[2].IconKey);
        Assert.Equal("forum reply in the last 12 months", SeasonCardYearStats.ForumRepliesLabel(1));
    }

    [Fact]
    public void Forum_replies_without_a_forum_section_in_the_year_come_before_the_sections_after_the_forum()
    {
        var stats = SeasonCardYearStats.For(
            [Entry(PlatformActivityGroups.Blog, 2026, 2, 1), Entry(PlatformActivityGroups.Packages, 2026, 5, 5)],
            2026,
            new DateOnly(2026, 12, 31),
            forumReplies: 3)!;

        Assert.Equal(new[] { "blog", ProfileActivityGraph.ReplyIconKey, "package" }, stats.Items.Select(i => i.IconKey));
    }

    [Fact]
    public void Issue_comments_and_reviews_are_12_month_totals_said_as_such_and_follow_their_sections()
    {
        ProfileTimelineEntry[] entries =
        [
            Entry(PlatformActivityGroups.Forum, 2026, 3, 3),
            Entry(PlatformActivityGroups.Forum, 2026, 4, 4, solution: true),
            Entry(PlatformActivityGroups.PullRequests, 2026, 5, 5),
            Entry(PlatformActivityGroups.Issues, 2026, 6, 6),
            Entry(PlatformActivityGroups.Meetups, 2026, 7, 7),
        ];

        var stats = SeasonCardYearStats.For(entries, 2026, new DateOnly(2026, 12, 31), forumReplies: 56, issueComments: 212, reviews: 30)!;

        Assert.Equal(new[]
        {
            "1 forum post",
            "56 forum replies in the last 12 months",
            "1 solved answer",
            "1 merged pull request",
            "30 pull request reviews in the last 12 months",
            "1 issue opened",
            "212 issue comments in the last 12 months",
            "1 event",
        }, stats.Items.Select(i => $"{i.Count} {i.Label}"));
        Assert.Equal(ProfileActivityGraph.ReviewIconKey, stats.Items[4].IconKey);
        Assert.Equal(ProfileActivityGraph.IssueCommentIconKey, stats.Items[6].IconKey);
        Assert.Equal("issue comment in the last 12 months", SeasonCardYearStats.IssueCommentsLabel(1));
        Assert.Equal("pull request review in the last 12 months", SeasonCardYearStats.ReviewsLabel(1));
    }

    [Fact]
    public void Issue_comments_and_reviews_without_their_sections_in_the_year_still_sit_in_the_profile_pages_order()
    {
        var stats = SeasonCardYearStats.For(
            [Entry(PlatformActivityGroups.Blog, 2026, 2, 1), Entry(PlatformActivityGroups.Meetups, 2026, 5, 5)],
            2026,
            new DateOnly(2026, 12, 31),
            issueComments: 4,
            reviews: 2)!;

        Assert.Equal(new[]
        {
            "blog",
            ProfileActivityGraph.ReviewIconKey,
            ProfileActivityGraph.IssueCommentIconKey,
            "meetup",
        }, stats.Items.Select(i => i.IconKey));
    }

    [Fact]
    public void Events_hosted_and_talks_given_follow_the_events_figure_and_count_only_the_wrapped_year()
    {
        ProfileTimelineEntry[] entries =
        [
            Entry(PlatformActivityGroups.Meetups, 2026, 3, 3) with { IsHosting = true, IsTalk = true },
            Entry(PlatformActivityGroups.Meetups, 2026, 4, 4) with { IsTalk = true },
            Entry(PlatformActivityGroups.Meetups, 2026, 5, 5) with { IsHosting = true },
            Entry(PlatformActivityGroups.Meetups, 2026, 6, 6),
            Entry(PlatformActivityGroups.Meetups, 2025, 6, 6) with { IsTalk = true },
            Entry(PlatformActivityGroups.Other, 2026, 7, 7) with { IsTalk = true },
            Entry(PlatformActivityGroups.Social, 2026, 8, 8),
        ];

        var stats = SeasonCardYearStats.For(entries, 2026, new DateOnly(2026, 12, 31))!;

        Assert.Equal(new[]
        {
            "4 events",
            "2 events hosted",
            "3 talks given",
            "1 social post",
            "1 other activity",
        }, stats.Items.Select(i => $"{i.Count} {i.Label}"));
        Assert.Equal(SeasonCardYearStats.HostedIconKey, stats.Items[1].IconKey);
        Assert.Equal(SeasonCardYearStats.TalkIconKey, stats.Items[2].IconKey);
    }

    [Fact]
    public void One_event_hosted_or_talk_given_is_said_in_the_singular()
    {
        var stats = SeasonCardYearStats.For(
            [Entry(PlatformActivityGroups.Meetups, 2026, 3, 3) with { IsHosting = true, IsTalk = true }],
            2026,
            new DateOnly(2026, 12, 31))!;

        Assert.Equal(new[] { "event", "event hosted", "talk given" }, stats.Items.Select(i => i.Label));
    }

    [Fact]
    public void No_issue_comments_or_reviews_means_no_figures_for_them()
    {
        Assert.Null(SeasonCardYearStats.For([], 2026, new DateOnly(2026, 12, 31), issueComments: 0, reviews: 0));
        Assert.Single(SeasonCardYearStats.For([Entry(PlatformActivityGroups.Blog, 2026, 2, 1)], 2026, new DateOnly(2026, 12, 31))!.Items);
    }

    [Fact]
    public void No_forum_replies_means_no_replies_figure_and_replies_alone_still_show()
    {
        Assert.Equal("blog post", Assert.Single(SeasonCardYearStats.For([Entry(PlatformActivityGroups.Blog, 2026, 2, 1)], 2026, new DateOnly(2026, 12, 31), forumReplies: 0)!.Items).Label);
        Assert.Null(SeasonCardYearStats.For([], 2026, new DateOnly(2026, 12, 31), forumReplies: 0));

        var repliesOnly = SeasonCardYearStats.For([], 2026, new DateOnly(2026, 12, 31), forumReplies: 5)!;
        Assert.Equal(5, Assert.Single(repliesOnly.Items).Count);
    }

    [Fact]
    public void Kinds_with_nothing_are_left_out_and_a_year_with_nothing_gives_no_figures()
    {
        var stats = SeasonCardYearStats.For([Entry(PlatformActivityGroups.Meetups, 2026, 5, 5)], 2026, new DateOnly(2026, 12, 20))!;

        Assert.Equal("event", Assert.Single(stats.Items).Label);
        Assert.Null(SeasonCardYearStats.For([Entry(PlatformActivityGroups.Meetups, 2025, 5, 5)], 2026, new DateOnly(2026, 12, 20)));
        Assert.Null(SeasonCardYearStats.For([], 2026, new DateOnly(2026, 12, 20)));
    }

    [Fact]
    public void In_December_the_year_so_far_is_counted()
    {
        var stats = SeasonCardYearStats.For(
            [Entry(PlatformActivityGroups.Videos, 2026, 1, 1), Entry(PlatformActivityGroups.Videos, 2026, 12, 19), Entry(PlatformActivityGroups.Videos, 2026, 12, 21)],
            2026,
            new DateOnly(2026, 12, 20))!;

        // An item dated after today (a scheduled meetup, say) isn't counted yet.
        Assert.Equal(2, stats.Items.Single().Count);
    }

    [Fact]
    public void In_January_only_the_part_of_the_year_the_activity_reaches_back_to_is_counted()
    {
        // The profile's activity covers the last 12 months: on 20 January 2027 that is from 21 January 2026.
        ProfileTimelineEntry[] entries =
        [
            Entry(PlatformActivityGroups.Blog, 2026, 1, 10),
            Entry(PlatformActivityGroups.Blog, 2026, 2, 10),
        ];

        var stats = SeasonCardYearStats.For(entries, 2026, new DateOnly(2027, 1, 20))!;

        Assert.Equal(1, stats.Items.Single().Count);
    }

    [Fact]
    public void A_year_the_activity_no_longer_reaches_gives_no_figures()
    {
        Assert.Null(SeasonCardYearStats.For([Entry(PlatformActivityGroups.Blog, 2026, 6, 1)], 2026, new DateOnly(2028, 1, 15)));
    }

    [Fact]
    public async Task A_visitor_sees_no_activity_when_the_tenant_keeps_the_sections_to_members_or_the_profile_is_hidden()
    {
        var provider = new Mock<IProfileDataProvider>();
        provider.Setup(p => p.GetProfileAsync("octocat", false, It.IsAny<CancellationToken>())).ReturnsAsync(SeasonCardTestProfiles.Profile());

        // The activity service is never reached behind these gates.
        var source = new SeasonCardProfileSource(provider.Object, null!);

        Assert.Null(await source.GetVisitorActivityAsync("octocat", sectionsOpenToAll: false, CancellationToken.None));
        Assert.Null(await source.GetVisitorActivityAsync("hidden", sectionsOpenToAll: true, CancellationToken.None));
    }

    [Theory]
    [InlineData(1, 1, 1, false)]
    [InlineData(2, 2, 1, false)]
    [InlineData(3, 3, 1, false)]
    [InlineData(4, 2, 1, true)]
    [InlineData(5, 2, 2, true)]
    [InlineData(6, 2, 1, true)]
    [InlineData(7, 3, 3, true)]
    [InlineData(8, 3, 2, true)]
    public void The_figures_are_laid_out_so_every_row_is_full(int count, int columns, int lastSpan, bool fillsCardHeight)
    {
        var stats = new SeasonCardYearStats([.. Enumerable.Range(1, count).Select(i => new ProfileActivitySummaryItem(i, "things", "other"))]);

        Assert.Equal(columns, stats.Columns);
        Assert.Equal(lastSpan, stats.LastSpan);
        Assert.Equal(fillsCardHeight, stats.FillsCardHeight);
        Assert.Equal(0, (count - 1 + lastSpan) % columns); // the last row is full
    }
}
