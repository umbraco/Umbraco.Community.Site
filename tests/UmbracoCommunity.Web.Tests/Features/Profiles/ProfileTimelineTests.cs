using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileTimelineTests
{
    private static DateTimeOffset On(int year, int month, int day) => new(year, month, day, 12, 0, 0, TimeSpan.Zero);

    private static CommunityProfile Profile(
        IReadOnlyList<ProfileBlogPost>? blogPosts = null,
        IReadOnlyList<ProfileVideo>? videos = null,
        IReadOnlyList<ProfilePackage>? packages = null,
        IReadOnlyList<ProfileMeetup>? meetups = null,
        IReadOnlyList<ProfileForumPost>? forumPosts = null,
        IReadOnlyList<ProfileSocialPost>? socialPosts = null,
        IReadOnlyList<ProfileOtherActivity>? other = null) =>
        new(
            Handle: "octocat",
            PlatformId: null,
            Identity: new ProfileIdentity("The Octocat", null, null, null, null, null, false, [], "octocat", null, [], false),
            BlogPosts: blogPosts ?? [],
            Videos: videos ?? [],
            ForumPosts: forumPosts ?? [],
            Packages: packages ?? [],
            Talks: [new ProfileTalk("A talk", "Codegarden", On(2026, 6, 10), null)],
            Badges: [],
            SocialPosts: socialPosts ?? [],
            Meetups: meetups ?? [])
        {
            OtherActivities = other ?? [],
        };

    private static CommunityProfile Everything() => Profile(
        blogPosts: [new ProfileBlogPost("A post", "https://blog.example/1", On(2026, 3, 2), "blog.example", "About things", "b1")],
        videos: [new ProfileVideo("A video", "https://video.example/1", "https://img.example/thumb.jpg", On(2026, 3, 20), ActivityId: "v1")],
        packages: [new ProfilePackage("A package", "https://packages.example/1", ["2.0.0", "1.0.0"], "Does things", "p1", On(2026, 1, 15))],
        meetups: [new ProfileMeetup("Attended", "UmbLeeds", "Umbraco Leeds", On(2025, 12, 5), "https://meetup.example/1", "m1")],
        forumPosts: [new ProfileForumPost("A thread", "https://forum.example/t/1", On(2026, 2, 1), 4, "f1")],
        socialPosts: [new ProfileSocialPost("Mastodon", "https://social.example/1", "Hello", On(2026, 2, 1), "s1")],
        other: [new ProfileOtherActivity("Podcast or interview", "A podcast", "https://podcast.example/1", On(2025, 6, 1), null, "added:1")]);

    [Fact]
    public void Every_dated_activity_is_on_the_timeline_newest_first_and_talks_are_not()
    {
        var entries = ProfileTimeline.Entries(Everything());

        Assert.Equal(new[] { "v1", "b1", "f1", "s1", "p1", "m1", "added:1" }, entries.Select(e => e.ActivityId));
        Assert.DoesNotContain(entries, e => e.Title == "A talk");
    }

    [Fact]
    public void Entries_are_grouped_by_month_with_three_letter_month_names_newest_month_first()
    {
        var months = ProfileTimeline.ByMonth(ProfileTimeline.Entries(Everything()));

        Assert.Equal(new[] { "Mar 2026", "Feb 2026", "Jan 2026", "Dec 2025", "Jun 2025" }, months.Select(m => m.Label));
        Assert.Equal(new[] { "2026-03", "2026-02", "2026-01", "2025-12", "2025-06" }, months.Select(m => m.Key));
        Assert.Equal(new[] { "v1", "b1" }, months[0].Entries.Select(e => e.ActivityId));
        Assert.Equal(new[] { "f1", "s1" }, months[1].Entries.Select(e => e.ActivityId));
    }

    [Fact]
    public void Each_entry_has_its_sections_icon_and_a_line_of_context()
    {
        var entries = ProfileTimeline.Entries(Everything()).ToDictionary(e => e.ActivityId!);

        Assert.Equal("blog", entries["b1"].IconKey);
        Assert.Equal("blog.example", entries["b1"].Meta);
        Assert.Equal("video", entries["v1"].IconKey);
        Assert.Equal("https://img.example/thumb.jpg", entries["v1"].ImageUrl);
        Assert.Equal("package", entries["p1"].IconKey);
        Assert.Equal("v2.0.0", entries["p1"].Meta);
        Assert.Equal("meetup", entries["m1"].IconKey);
        Assert.Equal("Attended · Umbraco Leeds", entries["m1"].Meta);
        Assert.Equal("forum", entries["f1"].IconKey);
        Assert.Equal("4 replies", entries["f1"].Meta);
        Assert.Equal("social", entries["s1"].IconKey);
        Assert.Equal("other", entries["added:1"].IconKey);
        Assert.Equal("Podcast or interview", entries["added:1"].Meta);
    }

    [Fact]
    public void A_package_without_a_date_is_left_out()
    {
        var entries = ProfileTimeline.Entries(Profile(packages: [new ProfilePackage("Undated", "https://packages.example/2", [], ActivityId: "p2")]));

        Assert.Empty(entries);
    }

    [Fact]
    public void Entries_carry_their_type_for_the_filter()
    {
        var entries = ProfileTimeline.Entries(Everything()).ToDictionary(e => e.ActivityId!);

        Assert.Equal(PlatformActivityGroups.Blog, entries["b1"].Group);
        Assert.Equal(PlatformActivityGroups.Packages, entries["p1"].Group);
        Assert.Equal(PlatformActivityGroups.Other, entries["added:1"].Group);
    }

    [Theory]
    [InlineData("blog", "blog")]
    [InlineData("BLOG", "blog")]
    [InlineData(" videos ", "videos")]
    [InlineData("talks", null)]
    [InlineData("forum", null)]
    [InlineData("<script>", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_type_in_the_address_is_used_only_when_it_is_one_of_the_filters_options(string? requested, string? selected)
    {
        var types = new[]
        {
            new ProfileTimelineType(PlatformActivityGroups.Blog, "Blog posts"),
            new ProfileTimelineType(PlatformActivityGroups.Videos, "Videos"),
        };

        Assert.Equal(selected, ProfileTimeline.SelectedType(requested, types));
    }

    [Fact]
    public void Filtering_by_type_shows_only_that_types_entries_and_no_type_shows_the_highlights_without_package_releases()
    {
        var entries = ProfileTimeline.Entries(Everything());

        Assert.Equal(new[] { "b1" }, entries.Where(e => ProfileTimeline.IsShown(e, PlatformActivityGroups.Blog)).Select(e => e.ActivityId));
        var packages = entries.Where(e => ProfileTimeline.IsShown(e, PlatformActivityGroups.Packages)).ToList();
        Assert.NotEmpty(packages);
        Assert.All(packages, e => Assert.Equal(PlatformActivityGroups.Packages, e.Group));
        Assert.Equal(entries.Count(e => e.Group != PlatformActivityGroups.Packages), entries.Where(e => ProfileTimeline.IsShown(e, null)).Count());
        // With nothing but releases there is no filter to pick them with, so they show.
        Assert.Equal(entries.Count, entries.Where(e => ProfileTimeline.IsShown(e, null, hasTypeFilter: false)).Count());
    }

    [Fact]
    public void The_type_filter_offers_only_the_sections_that_have_entries_in_section_order()
    {
        var entries = ProfileTimeline.Entries(Profile(
            videos: [new ProfileVideo("A video", "https://video.example/1", null, On(2026, 3, 20), ActivityId: "v1")],
            blogPosts: [new ProfileBlogPost("A post", "https://blog.example/1", On(2026, 3, 2), null, ActivityId: "b1")]));

        Assert.Equal(new[]
        {
            new ProfileTimelineType(PlatformActivityGroups.Blog, "Blog posts"),
            new ProfileTimelineType(PlatformActivityGroups.Videos, "Videos"),
        }, ProfileTimeline.Types(entries));
    }

    [Fact]
    public void Hidden_sections_and_items_stay_off_the_timeline()
    {
        var profile = Everything() with
        {
            DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.Forum], ["b1"], []),
        };

        var entries = ProfileTimeline.Entries(ProfileDisplay.Apply(profile));

        Assert.DoesNotContain("b1", entries.Select(e => e.ActivityId));
        Assert.DoesNotContain("f1", entries.Select(e => e.ActivityId));
        Assert.Equal(5, entries.Count());
    }

    [Fact]
    public void An_empty_profile_has_an_empty_timeline()
    {
        var entries = ProfileTimeline.Entries(Profile());

        Assert.Empty(entries);
        Assert.Empty(ProfileTimeline.ByMonth(entries));
        Assert.Empty(ProfileTimeline.Types(entries));
    }

    [Fact]
    public void Merged_pull_requests_are_highlights_and_issues_only_show_under_their_own_type()
    {
        var profile = Profile(blogPosts: [new ProfileBlogPost("A post", "https://blog.example/1", On(2026, 3, 2), null)]) with
        {
            PullRequests = [new ProfileGitHubItem("Fix it", "https://github.com/umbraco/Umbraco-CMS/pull/1", "umbraco/Umbraco-CMS", On(2026, 3, 3), "pr1")],
            Issues = [new ProfileGitHubItem("It broke", "https://github.com/umbraco/Umbraco-CMS/issues/2", "umbraco/Umbraco-CMS", On(2026, 3, 4), "i1")],
        };

        var entries = ProfileTimeline.Entries(profile);
        var pullRequest = entries.Single(e => e.Group == PlatformActivityGroups.PullRequests);
        var issue = entries.Single(e => e.Group == PlatformActivityGroups.Issues);

        Assert.Equal("umbraco/Umbraco-CMS", pullRequest.Meta);
        Assert.Equal("pullrequest", pullRequest.IconKey);
        Assert.Equal("issue", issue.IconKey);
        Assert.True(ProfileTimeline.IsShown(pullRequest, null));
        Assert.False(ProfileTimeline.IsShown(issue, null));
        Assert.True(ProfileTimeline.IsShown(issue, PlatformActivityGroups.Issues));
        Assert.True(ProfileTimeline.IsShown(issue, null, hasTypeFilter: false));
        Assert.Equal(new[] { "Blog posts", "Pull requests", "Issues" }, ProfileTimeline.Types(entries).Select(t => t.Label));
    }

    [Fact]
    public void A_Codegarden_attended_is_a_highlight_without_a_link()
    {
        var profile = Profile(blogPosts: [new ProfileBlogPost("A post", "https://blog.example/1", On(2025, 6, 2), null)]) with
        {
            EventsAttended = [new ProfileEventAttendance("Codegarden 2025", "In person", On(2025, 6, 11), "cg25") { IsCodegarden = true }],
        };

        var entries = ProfileTimeline.Entries(profile);
        var codegarden = entries.Single(e => e.IsCodegarden);

        Assert.Equal(PlatformActivityGroups.Meetups, codegarden.Group);
        Assert.Equal("Attended Codegarden 2025", codegarden.Title);
        Assert.Equal("In person", codegarden.Meta);
        Assert.Null(codegarden.Url);
        Assert.Equal("codegarden", codegarden.IconKey);
        Assert.False(ProfileTimelinePreviewService.WantsCard(codegarden));
        Assert.True(ProfileTimeline.IsShown(codegarden, null));
        Assert.True(ProfileTimeline.IsShown(codegarden, PlatformActivityGroups.Meetups));
        // In the Events section: no type of its own in the filter.
        Assert.Equal(new[]
        {
            (PlatformActivityGroups.Blog, "Blog posts"),
            (PlatformActivityGroups.Meetups, "Events"),
        }, ProfileTimeline.Types(entries).Select(t => (t.Key, t.Label)));
    }

    [Fact]
    public void An_event_attended_that_is_not_a_Codegarden_gets_the_attended_icon()
    {
        var profile = Profile() with
        {
            EventsAttended =
            [
                new ProfileEventAttendance("Umbraco DK Festival", "In person", On(2026, 11, 25), "dk"),
                new ProfileEventAttendance("Codegarden 2026", "Online", On(2026, 6, 10), "cg26") { IsCodegarden = true },
            ],
        };

        var entries = ProfileTimeline.Entries(profile);

        Assert.Equal(new[]
        {
            ("Attended Umbraco DK Festival", "In person", "attended", false),
            ("Attended Codegarden 2026", "Online", "codegarden", true),
        }, entries.Select(e => (e.Title, e.Meta, e.IconKey, e.IsCodegarden)));
        Assert.All(entries, e => Assert.True(e.IsEventAttended));
        Assert.All(entries, e => Assert.Null(e.Url));
        Assert.Equal("Events", Assert.Single(ProfileTimeline.Types(entries)).Label);
    }

    [Fact]
    public void A_talk_at_one_of_Umbracos_events_is_an_event_talk_without_a_link()
    {
        var profile = Profile() with
        {
            Meetups = [new ProfileMeetup("Spoke at", "UmbLeeds", null, On(2026, 10, 2), "https://meetup.example/1", "m1") { Spoke = true }],
            EventTalks = [new ProfileEventTalk("Engineering Agentic Loops and Graphs", "Spoke at Umbraco DK Festival 2026", On(2026, 11, 20), "t1")],
        };

        var entries = ProfileTimeline.Entries(profile);
        var talk = entries.Single(e => e.IsEventTalk);

        Assert.Equal(PlatformActivityGroups.Meetups, talk.Group);
        Assert.Equal("Engineering Agentic Loops and Graphs", talk.Title);
        Assert.Equal("Spoke at Umbraco DK Festival 2026", talk.Meta);
        Assert.Null(talk.Url);
        Assert.True(talk.IsTalk);
        Assert.Equal("talk", talk.IconKey);
        Assert.False(ProfileTimelinePreviewService.WantsCard(talk));
        Assert.True(ProfileTimeline.IsShown(talk, null));
        // Beside the meet-up talks, in the Events section: no type of its own in the filter.
        Assert.Equal(new[] { "t1", "m1" }, entries.Select(e => e.ActivityId));
        Assert.Equal("Events", Assert.Single(ProfileTimeline.Types(entries)).Label);
    }

    [Fact]
    public void Talks_at_Umbracos_events_go_with_the_Events_section_and_can_be_hidden_one_at_a_time()
    {
        var profile = Profile() with
        {
            EventTalks =
            [
                new ProfileEventTalk("A talk", "Spoke at Umbraco DK Festival 2026", On(2026, 11, 20), "t1"),
                new ProfileEventTalk("Another talk", "Spoke at Codegarden 2026", On(2026, 6, 11), "t2"),
            ],
        };

        Assert.Equal(new[] { "t1" }, ProfileDisplay.Apply(profile with { DisplayChoices = new ProfileDisplayChoices([], ["t2"], []) })
            .EventTalks.Select(t => t.ActivityId));
        Assert.Empty(ProfileDisplay.Apply(profile with { DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.Meetups], [], []) }).EventTalks);
    }

    [Fact]
    public void Codegardens_and_meet_ups_share_the_Events_type_and_keep_their_own_icons()
    {
        var profile = Profile() with
        {
            Meetups = [new ProfileMeetup("Attended", "UmbLeeds", null, On(2025, 5, 2), "https://meetup.example/1", "m1")],
            EventsAttended = [new ProfileEventAttendance("Codegarden 2025", "Online", On(2025, 6, 11), "cg25") { IsCodegarden = true }],
        };

        var entries = ProfileTimeline.Entries(profile);

        Assert.Equal(new[] { (PlatformActivityGroups.Meetups, "codegarden"), (PlatformActivityGroups.Meetups, "meetup") }, entries.Select(e => (e.Group, e.IconKey)));
        Assert.Equal("Events", Assert.Single(ProfileTimeline.Types(entries)).Label);
    }

    [Fact]
    public void Codegarden_goes_with_the_Events_section_and_can_be_hidden_one_year_at_a_time()
    {
        var profile = Profile() with
        {
            EventsAttended =
            [
                new ProfileEventAttendance("Codegarden 2025", "Online", On(2025, 6, 11), "cg25") { IsCodegarden = true },
                new ProfileEventAttendance("Codegarden 2024", "In person", On(2024, 6, 12), "cg24") { IsCodegarden = true },
            ],
            ActivityCounts = new Dictionary<string, int> { [PlatformActivityGroups.Meetups] = 1 },
        };

        Assert.Equal(new[] { "cg25" }, ProfileDisplay.Apply(profile with { DisplayChoices = new ProfileDisplayChoices([], ["cg24"], []) })
            .EventsAttended.Select(c => c.ActivityId));

        // Switching the Events section off takes the Codegardens with it.
        var switchedOff = ProfileDisplay.Apply(profile with { DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.Meetups], [], []) });
        Assert.Empty(switchedOff.EventsAttended);
        Assert.Empty(switchedOff.ActivityCounts!);
    }

    [Fact]
    public void Switching_issues_off_also_drops_the_issue_comment_count()
    {
        var profile = Profile() with
        {
            Issues = [new ProfileGitHubItem("It broke", "https://github.com/umbraco/Umbraco-CMS/issues/2", null, On(2026, 3, 4), "i1")],
            ActivityCounts = new Dictionary<string, int> { [PlatformActivityGroups.Issues] = 1, [ProfileActivityGraph.IssueCommentsKey] = 7 },
            DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.Issues], [], []),
        };

        var shown = ProfileDisplay.Apply(profile);

        Assert.Empty(shown.Issues);
        Assert.Empty(shown.ActivityCounts!);
    }

    [Fact]
    public void Switching_pull_requests_off_also_drops_the_review_count()
    {
        var profile = Profile() with
        {
            ActivityCounts = new Dictionary<string, int> { [PlatformActivityGroups.PullRequests] = 4, [ProfileActivityGraph.ReviewsKey] = 9 },
            DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.PullRequests], [], []),
        };

        Assert.Empty(ProfileDisplay.Apply(profile).ActivityCounts!);
    }

    [Fact]
    public void A_uProfile_is_in_the_Blog_posts_section_with_its_own_icon_and_meta()
    {
        var id = ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-september-2025-ada/");
        var profile = Profile(blogPosts: [new ProfileBlogPost("A post", "https://blog.example/1", On(2025, 6, 2), "My blog", ActivityId: "b1")]) with
        {
            UProfiles = [new ProfileUProfile("uProfile September 2025 - Ada", "https://umbraco.com/blog/uprofile-september-2025-ada/", On(2025, 9, 3), id)],
        };

        var entries = ProfileTimeline.Entries(profile);
        var uProfile = entries.Single(e => e.IsUProfile);

        Assert.Equal(PlatformActivityGroups.Blog, uProfile.Group);
        Assert.Equal(id, uProfile.ActivityId);
        Assert.Equal("Featured in uProfile", uProfile.Meta);
        Assert.Equal("https://umbraco.com/blog/uprofile-september-2025-ada/", uProfile.Url);
        Assert.Equal("uprofile", uProfile.IconKey);
        Assert.True(ProfileTimeline.IsShown(uProfile, null));
        Assert.True(ProfileTimeline.IsShown(uProfile, PlatformActivityGroups.Blog));
        Assert.Equal("blog", entries.Single(e => e.ActivityId == "b1").IconKey);
        Assert.False(entries.Single(e => e.ActivityId == "b1").IsUProfile);
        // No type of its own in the filter.
        Assert.Equal(new[] { "Blog posts" }, ProfileTimeline.Types(entries).Select(t => t.Label));
    }
}
