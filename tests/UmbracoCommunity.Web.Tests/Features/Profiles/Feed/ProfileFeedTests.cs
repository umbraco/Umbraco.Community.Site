using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Feed;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

/// <summary>The community activity feed's rules: what goes in, what may be shown, and how items are put together.</summary>
public class ProfileFeedTests
{
    private static readonly Guid Ada = Guid.Parse("00000000-0000-4000-8000-00000000000a");
    private static readonly Guid Bo = Guid.Parse("00000000-0000-4000-8000-00000000000b");
    private static readonly DateTimeOffset Day = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private static CommunityProfile Profile() =>
        ProfileFeedJob.Bare(new VisibleProfile(Ada, "ada", "ada", "Ada", null, null, DateTime.UtcNow));

    private static ProfileFeedItem Item(string id, string group = PlatformActivityGroups.PullRequests, DateTime? date = null, Guid? member = null, string? url = null, string icon = "pullrequest") =>
        new(member ?? Ada, id, group, icon, "Title " + id, url ?? $"https://example.com/{id}", null, null, date ?? Day.UtcDateTime);

    private static ProfileFeedPerson Person(Guid key, string name) => new(key, name, $"/profiles/{name.ToLowerInvariant()}/", "/avatar.png");

    // Inclusion

    [Fact]
    public void Stores_all_activity_and_puts_what_the_highlights_show_in_the_feed()
    {
        var profile = Profile() with
        {
            BlogPosts = [new ProfileBlogPost("A post", "https://blog.example/post", Day, null, ActivityId: "blog-1")],
            Packages =
            [
                new ProfilePackage("New.Package", "https://www.nuget.org/packages/New.Package/1.0.0", ["1.0.0"], ActivityId: "pkg-new", Date: Day, IsNew: true),
                new ProfilePackage("Old.Package", "https://www.nuget.org/packages/Old.Package/2.3.1", ["2.3.1"], ActivityId: "pkg-routine", Date: Day),
            ],
            PullRequests = [new ProfileGitHubItem("Fix a bug", "https://github.com/umbraco/Umbraco-CMS/pull/1", "umbraco/Umbraco-CMS", Day, "pr-1")],
            Issues = [new ProfileGitHubItem("Report a bug", "https://github.com/umbraco/Umbraco-CMS/issues/2", "umbraco/Umbraco-CMS", Day, "issue-1")],
            EventsAttended = [new ProfileEventAttendance("Codegarden 2026", "In person", Day, "cg-2026") { IsCodegarden = true }],
            EventTalks = [new ProfileEventTalk("A talk", "Spoke at Codegarden 2026", Day, "talk-1")],
        };

        var items = ProfileFeed.ItemsFrom(Ada, profile);

        Assert.Equivalent(new[] { "blog-1", "pkg-new", "pkg-routine", "pr-1", "issue-1", "cg-2026", "talk-1" }, items.Select(i => i.ActivityId), strict: true);
        Assert.Equivalent(new[] { "blog-1", "pkg-new", "pr-1", "cg-2026", "talk-1" }, items.Where(i => i.InFeed).Select(i => i.ActivityId), strict: true);
        Assert.Equal("talk", items.Single(i => i.ActivityId == "talk-1").IconKey);
    }

    [Fact]
    public void Keeps_the_picture_an_activity_comes_with_apart_from_the_members_own()
    {
        var profile = Profile() with
        {
            Videos = [new ProfileVideo("A video", "https://youtube.example/watch?v=1", "https://i.ytimg.example/1.jpg", Day, null, "video-1")],
        };

        var item = Assert.Single(ProfileFeed.ItemsFrom(Ada, profile));

        Assert.Equal("https://i.ytimg.example/1.jpg", item.PreviewSourceUrl);
        Assert.Null(item.ImageUrl);
    }

    [Fact]
    public void Keeps_LinkedIn_posts_and_leaves_out_Discord_messages()
    {
        var profile = Profile() with
        {
            SocialPosts =
            [
                new ProfileSocialPost("bluesky", "https://bsky.app/post/1", "Hello from Bluesky", Day, "social-bsky"),
                new ProfileSocialPost("linkedin", "https://www.linkedin.com/posts/1", "Hello from LinkedIn", Day.AddHours(-1), "social-li"),
                new ProfileSocialPost("Discord", "https://discord.com/channels/1", "Hello from Discord", Day.AddHours(-2), "social-dc"),
            ],
        };

        Assert.Equal(new[] { "social-bsky", "social-li" }, ProfileFeed.ItemsFrom(Ada, profile).Select(i => i.ActivityId));
    }

    [Fact]
    public void Keeps_a_shared_post_that_was_also_on_LinkedIn_but_not_one_also_on_Discord()
    {
        var merged = new ProfileTimelineEntry(PlatformActivityGroups.Social, "social-1", "Hello", "https://bsky.app/post/1", null, Day, "bluesky, linkedin", null);

        Assert.True(ProfileFeed.IsIncluded(merged));
        Assert.False(ProfileFeed.IsIncluded(merged with { Meta = "bluesky, discord" }));
    }

    [Fact]
    public void Leaves_out_entries_without_an_activity_id()
    {
        var entry = new ProfileTimelineEntry(PlatformActivityGroups.Blog, null, "A post", "https://blog.example/post", null, Day, null, null);

        Assert.False(ProfileFeed.IsIncluded(entry));
    }

    // Visibility

    [Fact]
    public void A_hidden_section_or_item_is_not_shown()
    {
        var item = Item("pr-1");
        var none = ProfileFeedMemberChoices.None;

        Assert.True(ProfileFeed.IsShown(item, none, new HashSet<Guid>(), new HashSet<string>()));
        Assert.False(ProfileFeed.IsShown(item, none with { HiddenSections = new HashSet<string>(["PullRequests"], StringComparer.OrdinalIgnoreCase) }, new HashSet<Guid>(), new HashSet<string>()));
        Assert.False(ProfileFeed.IsShown(item, none with { HiddenActivityIds = new HashSet<string>(["pr-1"]) }, new HashSet<Guid>(), new HashSet<string>()));
    }

    [Fact]
    public void Activity_from_a_rejected_source_is_not_shown()
    {
        var item = Item("blog-1", PlatformActivityGroups.Blog, url: "https://someone-else.example/posts/1", icon: "blog");
        var choices = ProfileFeedMemberChoices.None with { RejectedSources = ["https://someone-else.example/"] };

        Assert.False(ProfileFeed.IsShown(item, choices, new HashSet<Guid>(), new HashSet<string>()));
    }

    [Fact]
    public void A_suppressed_blog_post_is_not_shown()
    {
        var postId = Guid.NewGuid();
        var item = Item(postId.ToString(), PlatformActivityGroups.Blog, icon: "blog");

        Assert.False(ProfileFeed.IsShown(item, ProfileFeedMemberChoices.None, new HashSet<Guid> { postId }, new HashSet<string>()));
        Assert.True(ProfileFeed.IsShown(item, ProfileFeedMemberChoices.None, new HashSet<Guid> { Guid.NewGuid() }, new HashSet<string>()));
    }

    [Fact]
    public void Activity_added_by_hand_is_shown_only_while_it_is_on_the_profile()
    {
        var item = Item(ProfileActivityEntry.ActivityId(42), PlatformActivityGroups.Other, icon: "other");

        Assert.True(ProfileFeed.IsShown(item, ProfileFeedMemberChoices.None, new HashSet<Guid>(), new HashSet<string> { "added:42" }));
        Assert.False(ProfileFeed.IsShown(item, ProfileFeedMemberChoices.None, new HashSet<Guid>(), new HashSet<string>()));
    }

    // Grouping

    [Fact]
    public void Several_items_of_one_kind_by_one_person_on_one_day_are_one_entry()
    {
        var ada = Person(Ada, "Ada");
        var shown = Enumerable.Range(1, 4).Select(i => (ada, Item($"pr-{i}", date: Day.UtcDateTime.AddHours(-i)))).ToList();

        var entries = ProfileFeed.Group(shown);

        Assert.Single(entries);
        Assert.Equal("merged 4 pull requests", entries[0].Summary);
        Assert.Equal(new[] { "pr-1", "pr-2", "pr-3", "pr-4" }, entries[0].Items.Select(i => i.ActivityId));
    }

    [Fact]
    public void Other_days_kinds_and_people_are_entries_of_their_own_newest_first()
    {
        var ada = Person(Ada, "Ada");
        var bo = Person(Bo, "Bo");
        var entries = ProfileFeed.Group(
        [
            (ada, Item("pr-1")),
            (ada, Item("pr-2", date: Day.UtcDateTime.AddDays(-1))),
            (ada, Item("blog-1", PlatformActivityGroups.Blog, Day.UtcDateTime.AddHours(1), icon: "blog")),
            (bo, Item("pr-3", member: Bo, date: Day.UtcDateTime.AddHours(-1))),
        ]);

        Assert.Equal(
            new[]
            {
                ("Ada", "published a blog post"),
                ("Ada", "merged a pull request"),
                ("Bo", "merged a pull request"),
                ("Ada", "merged a pull request"),
            },
            entries.Select(e => (e.Person.Name, e.Summary)));
        Assert.Equal(new DateOnly(2026, 12, 6), entries[^1].Day);
    }

    [Fact]
    public void An_entry_keeps_its_items_icon_or_falls_back_to_its_sections()
    {
        var ada = Person(Ada, "Ada");
        var solved = Item("forum-1", PlatformActivityGroups.Forum, icon: "solved");
        var post = Item("forum-2", PlatformActivityGroups.Forum, Day.UtcDateTime.AddHours(-1), icon: "forum");

        var solvedEntry = ProfileFeed.Group([(ada, solved)]).Single();
        Assert.Equal("solved", solvedEntry.IconKey);
        Assert.Equal("had an answer accepted on the forum", solvedEntry.Summary);
        var forumEntry = ProfileFeed.Group([(ada, solved), (ada, post)]).Single();
        Assert.Equal("forum", forumEntry.IconKey);
        Assert.Equal("posted 2 times on the forum", forumEntry.Summary);
    }

    [Fact]
    public void Talks_on_a_day_say_so_and_a_talk_with_another_event_is_taking_part()
    {
        var ada = Person(Ada, "Ada");
        var talk = Item("talk-1", PlatformActivityGroups.Meetups, icon: "talk");
        var talk2 = Item("talk-2", PlatformActivityGroups.Meetups, Day.UtcDateTime.AddHours(-1), icon: "talk");
        var meetup = Item("meetup-1", PlatformActivityGroups.Meetups, Day.UtcDateTime.AddHours(-2), icon: "meetup");

        Assert.Equal("gave a talk", ProfileFeed.Group([(ada, talk)]).Single().Summary);
        Assert.Equal("gave 2 talks", ProfileFeed.Group([(ada, talk), (ada, talk2)]).Single().Summary);
        Assert.Equal("took part in 2 events", ProfileFeed.Group([(ada, talk), (ada, meetup)]).Single().Summary);
    }

    // Keeping the table in step

    [Fact]
    public void Removes_items_no_longer_in_the_activity_only_where_it_still_reaches()
    {
        var current = new[] { Item("pr-new", date: Day.UtcDateTime), Item("pr-kept", date: Day.UtcDateTime.AddDays(-10)) };
        var stored = new[]
        {
            Item("pr-kept", date: Day.UtcDateTime.AddDays(-10)),
            Item("pr-gone", date: Day.UtcDateTime.AddDays(-5)), // inside the window, no longer there: deleted
            Item("pr-old", date: Day.UtcDateTime.AddDays(-400)), // dropped out of the window: kept
            Item("blog-1", PlatformActivityGroups.Blog, Day.UtcDateTime, icon: "blog"), // nothing listed in its section now: kept
        };

        Assert.Equal(new[] { "pr-gone" }, ProfileFeed.Removed(stored, current).Select(i => i.ActivityId));
    }

    // Day labels

    [Fact]
    public void Labels_days_for_people()
    {
        var today = new DateOnly(2026, 12, 7);

        Assert.Equal("Today", ProfileFeed.DayLabel(today, today));
        Assert.Equal("Yesterday", ProfileFeed.DayLabel(today.AddDays(-1), today));
        Assert.Equal("30-11-2026", ProfileFeed.DayLabel(new DateOnly(2026, 11, 30), today));
    }

    [Fact]
    public void A_uProfile_is_its_own_entry_saying_the_member_was_featured()
    {
        var ada = Person(Ada, "Ada");
        var id = ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-september-2025-ada/");
        var entries = ProfileFeed.Group(
        [
            (ada, Item(id, PlatformActivityGroups.Blog, icon: "uprofile")),
            (ada, Item("blog-1", PlatformActivityGroups.Blog, Day.UtcDateTime.AddHours(-1), icon: "blog")),
        ]);

        Assert.Equal(
            new[] { ("was featured in uProfile", "uprofile"), ("published a blog post", "blog") },
            entries.Select(e => (e.Summary, e.IconKey)));
    }

    [Fact]
    public void A_uProfile_is_stored_and_in_the_feed()
    {
        var id = ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-september-2025-ada/");
        var profile = Profile() with
        {
            UProfiles = [new ProfileUProfile("uProfile September 2025 - Ada", "https://umbraco.com/blog/uprofile-september-2025-ada/", Day, id)],
        };

        var item = Assert.Single(ProfileFeed.ItemsFrom(Ada, profile));
        Assert.Equal((id, PlatformActivityGroups.Blog, "uprofile", "Featured in uProfile", true), (item.ActivityId, item.Group, item.IconKey, item.Meta, item.InFeed));
    }
}
