using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileDisplayTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly CommunityProfile Profile = new(
        Handle: "octocat",
        PlatformId: null,
        Identity: new ProfileIdentity("The Octocat", null, null, null, null, null, false, [], "octocat", null, [], false),
        BlogPosts:
        [
            new ProfileBlogPost("First post", "https://example.dev/1", Now, "example.dev", "About things", ActivityId: "b1"),
            new ProfileBlogPost("Second post", "https://example.dev/2", Now.AddDays(-1), null, ActivityId: "b2"),
        ],
        Videos: [new ProfileVideo("A video", "https://video.example/1", null, Now, ActivityId: "v1")],
        ForumPosts: [new ProfileForumPost("A thread", "https://forum.example/t/1", Now, null, ActivityId: "f1")],
        Packages: [new ProfilePackage("A package", "https://packages.example/1", [], ActivityId: "p1")],
        Talks: [new ProfileTalk("A talk", "Codegarden", Now, null)],
        Badges: [],
        SocialPosts: [new ProfileSocialPost("Mastodon", "https://social.example/1", "Hello", Now, ActivityId: "s1")],
        Meetups: [new ProfileMeetup("Attended", "UmbLeeds", null, Now, "https://meetup.example/1", ActivityId: "m1")]);

    private static CommunityProfile With(ProfileDisplayChoices choices) => Profile with { DisplayChoices = choices };

    private static UpdateProfileDisplayRequest Request(
        IReadOnlyList<string>? hiddenSections = null,
        IReadOnlyList<string>? hiddenItemIds = null,
        params UpdateProfilePinRequest[] pins) =>
        new(hiddenSections, hiddenItemIds, pins);

    [Fact]
    public void Without_choices_the_profile_is_returned_as_it_is()
    {
        Assert.Same(Profile, ProfileDisplay.Apply(Profile));
    }

    [Fact]
    public void A_switched_off_section_is_emptied_and_the_others_are_kept()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([PlatformActivityGroups.Blog], [], [])));

        Assert.Empty(result.BlogPosts);
        Assert.Single(result.Videos);
        Assert.Single(result.ForumPosts);
        Assert.Single(result.Packages);
        Assert.Single(result.SocialPosts);
        Assert.Single(result.Meetups);
        Assert.Single(result.Talks);
    }

    [Fact]
    public void A_hidden_item_is_removed_from_its_section()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([], ["b1", "m1"], [])));

        Assert.Equal(new[] { "Second post" }, result.BlogPosts.Select(p => p.Title));
        Assert.Empty(result.Meetups);
    }

    [Fact]
    public void Items_without_an_activity_id_are_never_hidden()
    {
        var profile = With(new ProfileDisplayChoices([], ["b1"], [])) with
        {
            BlogPosts = [new ProfileBlogPost("Curated", "https://example.dev/c", Now, null)],
        };

        Assert.Single(ProfileDisplay.Apply(profile).BlogPosts);
    }

    [Fact]
    public void Pinned_items_are_featured_in_the_members_order_with_their_reason()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([], [],
        [
            new ProfilePin("v1", "My first video"),
            new ProfilePin("b2", null),
            new ProfilePin("p1", "Downloaded a lot"),
        ])));

        Assert.Equal(new[] { "v1", "b2", "p1" }, result.FeaturedItems.Select(i => i.ActivityId));
        Assert.Equivalent(new
        {
            Group = PlatformActivityGroups.Videos,
            Title = "A video",
            Url = "https://video.example/1",
            Reason = "My first video",
        }, result.FeaturedItems[0]);
        Assert.Null(result.FeaturedItems[1].Reason);
        // A pinned item stays in its own section too.
        Assert.Equal(2, result.BlogPosts.Count());
    }

    [Fact]
    public void A_pinned_item_in_a_switched_off_section_is_not_featured()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([PlatformActivityGroups.Videos], [],
            [new ProfilePin("v1", null), new ProfilePin("s1", null)])));

        Assert.Equal(new[] { "s1" }, result.FeaturedItems.Select(i => i.ActivityId));
    }

    [Fact]
    public void A_pinned_item_without_a_copy_no_longer_in_the_activity_is_skipped()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([], [], [new ProfilePin("gone", "Old"), new ProfilePin("f1", null)])));

        Assert.Equal(new[] { "f1" }, result.FeaturedItems.Select(i => i.ActivityId));
    }

    private static ProfileFeaturedItem Copy(string group, string id, string title) =>
        new(group, id, title, $"https://example.dev/{id}", "Kept with the pin", Now.AddYears(-1), "example.dev", null);

    [Fact]
    public void A_pinned_item_no_longer_in_the_activity_is_featured_from_its_copy()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([], [],
        [
            new ProfilePin("old", "Still proud", Copy(PlatformActivityGroups.Blog, "old", "An old post")),
            new ProfilePin("f1", null),
        ])));

        Assert.Equal(new[] { ("old", "An old post", "Still proud"), ("f1", "A thread", null) }, result.FeaturedItems.Select(i => (i.ActivityId, i.Title, i.Reason)));
        Assert.Equivalent(new
        {
            Group = PlatformActivityGroups.Blog,
            Url = "https://example.dev/old",
            Description = "Kept with the pin",
            Date = (DateTimeOffset?)Now.AddYears(-1),
            Source = "example.dev",
        }, result.FeaturedItems[0]);
        // The copy is only featured, not added back to its section.
        Assert.Equal(2, result.BlogPosts.Count());
    }

    [Fact]
    public void A_pinned_item_still_in_the_activity_is_featured_as_loaded_rather_than_from_its_copy()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([], [],
            [new ProfilePin("b1", null, Copy(PlatformActivityGroups.Blog, "b1", "An older title"))])));

        Assert.Equal("First post", Assert.Single(result.FeaturedItems).Title);
    }

    [Fact]
    public void A_pinned_item_shown_from_its_copy_is_not_featured_when_its_section_is_switched_off()
    {
        var result = ProfileDisplay.Apply(With(new ProfileDisplayChoices([PlatformActivityGroups.Blog], [],
            [new ProfilePin("old", null, Copy(PlatformActivityGroups.Blog, "old", "An old post"))])));

        Assert.Empty(result.FeaturedItems);
    }

    [Fact]
    public void A_hidden_pinned_item_is_not_featured_from_its_copy()
    {
        var withCopies = With(new ProfileDisplayChoices([], ["b1", "old"],
        [
            new ProfilePin("b1", null, Copy(PlatformActivityGroups.Blog, "b1", "First post")),
            new ProfilePin("old", null, Copy(PlatformActivityGroups.Blog, "old", "An old post")),
        ]));

        Assert.Empty(ProfileDisplay.Apply(withCopies).FeaturedItems);
    }

    [Fact]
    public void Saving_pins_takes_a_copy_from_the_activity()
    {
        var choices = new ProfileDisplayChoices([], [], [new ProfilePin("b1", "Proud")]);

        Assert.True(ProfileDisplay.TryTakeSnapshots(choices, ProfileDisplay.ActivityItems(Profile), ProfileDisplayChoices.None, out var saved, out _));

        Assert.Equal(new ProfilePin("b1", "Proud",
            new ProfileFeaturedItem(PlatformActivityGroups.Blog, "b1", "First post", "https://example.dev/1", "About things", Now, "example.dev", null)),
            Assert.Single(saved!.Pins));
    }

    [Fact]
    public void Saving_pins_keeps_the_stored_copy_of_an_item_no_longer_in_the_activity()
    {
        var copy = Copy(PlatformActivityGroups.Blog, "old", "An old post");
        var stored = new ProfileDisplayChoices([], [], [new ProfilePin("old", null, copy), new ProfilePin("legacy", null)]);
        var choices = new ProfileDisplayChoices([], [], [new ProfilePin("legacy", null), new ProfilePin("old", "Now with a note")]);

        Assert.True(ProfileDisplay.TryTakeSnapshots(choices, ProfileDisplay.ActivityItems(Profile), stored, out var saved, out _));

        Assert.Equal(new[] { new ProfilePin("legacy", null), new ProfilePin("old", "Now with a note", copy) }, saved!.Pins);
    }

    [Fact]
    public void Saving_a_pin_that_is_neither_in_the_activity_nor_stored_is_rejected()
    {
        var choices = new ProfileDisplayChoices([], [], [new ProfilePin("unknown", null)]);

        Assert.False(ProfileDisplay.TryTakeSnapshots(choices, ProfileDisplay.ActivityItems(Profile), ProfileDisplayChoices.None, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void A_Codegarden_attended_is_an_event_that_can_be_pinned_and_its_copy_has_no_link()
    {
        var profile = Profile with
        {
            EventsAttended = [new ProfileEventAttendance("Codegarden 2025", "In person", Now, "cg25") { IsCodegarden = true }],
        };

        Assert.Equal(new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "cg25", "Attended Codegarden 2025", null, null, Now, "In person", null),
            Assert.Single(ProfileDisplay.ActivityItems(profile), i => i.ActivityId == "cg25"));

        Assert.True(ProfileDisplay.TryTakeSnapshots(new ProfileDisplayChoices([], [], [new ProfilePin("cg25", null)]), ProfileDisplay.ActivityItems(profile), ProfileDisplayChoices.None, out var saved, out _));
        Assert.NotNull(saved!.Pins.Single().Snapshot);

        // The copy kept with the pin survives being stored without a link.
        var entity = new MemberProfileEntity
        {
            PinnedItems =
            [
                new MemberPinnedItemEntity
                {
                    ActivityId = "cg25",
                    SortOrder = 1,
                    Group = PlatformActivityGroups.Meetups,
                    Title = "Attended Codegarden 2025",
                    Url = null,
                    Source = "In person",
                },
            ],
        };
        Assert.Equal("Attended Codegarden 2025", ProfileDisplay.StoredChoices(entity).Pins.Single().Snapshot!.Title);
    }

    [Fact]
    public void A_stored_section_that_no_longer_exists_is_left_out_of_the_choices()
    {
        // "codegarden" was briefly a section of its own; saving the choices again must not fail on it.
        var entity = new MemberProfileEntity { HiddenSections = ["codegarden", PlatformActivityGroups.Blog] };

        var choices = ProfileDisplay.StoredChoices(entity);

        Assert.Equal(new[] { PlatformActivityGroups.Blog }, choices.HiddenSections);
        Assert.True(ProfileDisplay.TryNormalize(Request([.. choices.HiddenSections]), out _, out _));
    }

    [Fact]
    public void A_copy_is_cut_to_fit_what_a_pin_stores()
    {
        var profile = Profile with
        {
            BlogPosts = [new ProfileBlogPost(new string('t', 600), "https://example.dev/long", Now, null, ActivityId: "long")],
        };

        ProfileDisplay.TryTakeSnapshots(new ProfileDisplayChoices([], [], [new ProfilePin("long", null)]), ProfileDisplay.ActivityItems(profile), ProfileDisplayChoices.None, out var saved, out _);

        var title = saved!.Pins[0].Snapshot!.Title;
        Assert.Equal(MemberPinnedItemEntity.MaxTitleLength, title.Length);
        Assert.EndsWith("…", title);
    }

    [Fact]
    public void Valid_choices_are_trimmed_and_section_keys_made_canonical()
    {
        var ok = ProfileDisplay.TryNormalize(
            Request([" Blog ", "blog", "VIDEOS"], [" b1 ", "b1", "f1"], new UpdateProfilePinRequest(" v1 ", "  Proud of it  ")),
            out var choices,
            out var error);

        Assert.True(ok, error);
        Assert.Equal(new[] { PlatformActivityGroups.Blog, PlatformActivityGroups.Videos }, choices!.HiddenSections);
        Assert.Equal(new[] { "b1", "f1" }, choices.HiddenActivityIds);
        Assert.Equal(new[] { new ProfilePin("v1", "Proud of it") }, choices.Pins);
    }

    [Fact]
    public void Missing_lists_mean_nothing_chosen()
    {
        Assert.True(ProfileDisplay.TryNormalize(new UpdateProfileDisplayRequest(null, null, null), out var choices, out _));

        Assert.Equivalent(ProfileDisplayChoices.None, choices, strict: true);
    }

    [Fact]
    public void An_unknown_section_is_rejected()
    {
        Assert.False(ProfileDisplay.TryNormalize(Request(["talks"]), out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Up_to_three_items_can_be_pinned()
    {
        var three = Enumerable.Range(1, ProfileDisplay.MaxPinnedItems).Select(i => new UpdateProfilePinRequest($"a{i}", null)).ToArray();
        var four = Enumerable.Range(1, ProfileDisplay.MaxPinnedItems + 1).Select(i => new UpdateProfilePinRequest($"a{i}", null)).ToArray();

        Assert.True(ProfileDisplay.TryNormalize(Request(pins: three), out _, out _));
        Assert.False(ProfileDisplay.TryNormalize(Request(pins: four), out _, out var error));
        Assert.Contains("3", error);
    }

    [Fact]
    public void A_reason_over_the_limit_is_rejected()
    {
        var atLimit = new string('a', ProfileDisplay.MaxPinReasonLength);
        var overLimit = new string('a', ProfileDisplay.MaxPinReasonLength + 1);

        Assert.True(ProfileDisplay.TryNormalize(Request(pins: [new UpdateProfilePinRequest("a1", atLimit)]), out _, out _));
        Assert.False(ProfileDisplay.TryNormalize(Request(pins: [new UpdateProfilePinRequest("a1", overLimit)]), out _, out _));
    }

    [Fact]
    public void An_item_id_over_the_limit_is_rejected()
    {
        var longId = new string('a', ProfileDisplay.MaxActivityIdLength + 1);

        Assert.False(ProfileDisplay.TryNormalize(Request(hiddenItemIds: [longId]), out _, out _));
        Assert.False(ProfileDisplay.TryNormalize(Request(pins: [new UpdateProfilePinRequest(longId, null)]), out _, out _));
    }

    [Fact]
    public void An_empty_item_id_is_rejected()
    {
        Assert.False(ProfileDisplay.TryNormalize(Request(hiddenItemIds: [" "]), out _, out _));
        Assert.False(ProfileDisplay.TryNormalize(Request(pins: [new UpdateProfilePinRequest(null, "Why")]), out _, out _));
    }

    [Fact]
    public void More_hidden_items_than_the_limit_are_rejected()
    {
        var ids = Enumerable.Range(0, ProfileDisplay.MaxHiddenItems + 1).Select(i => $"id{i}").ToList();

        Assert.False(ProfileDisplay.TryNormalize(Request(hiddenItemIds: ids), out _, out _));
    }

    [Fact]
    public void The_same_item_cannot_be_pinned_twice()
    {
        Assert.False(ProfileDisplay.TryNormalize(Request(pins: [new UpdateProfilePinRequest("a1", null), new UpdateProfilePinRequest("a1", "Again")]), out _, out _));
    }

    [Fact]
    public void A_hidden_item_cannot_be_pinned()
    {
        Assert.False(ProfileDisplay.TryNormalize(Request(hiddenItemIds: ["a1"], pins: [new UpdateProfilePinRequest("a1", null)]), out _, out _));
    }

    [Fact]
    public void Activity_items_list_every_section_in_order_and_skip_items_without_an_id()
    {
        var profile = Profile with
        {
            BlogPosts = [.. Profile.BlogPosts, new ProfileBlogPost("Curated", "https://example.dev/c", Now, null)],
        };

        Assert.Equal(new[]
        {
            (PlatformActivityGroups.Blog, "b1"),
            (PlatformActivityGroups.Blog, "b2"),
            (PlatformActivityGroups.Forum, "f1"),
            (PlatformActivityGroups.Packages, "p1"),
            (PlatformActivityGroups.Meetups, "m1"),
            (PlatformActivityGroups.Videos, "v1"),
            (PlatformActivityGroups.Social, "s1"),
        }, ProfileDisplay.ActivityItems(profile).Select(i => (i.Group, i.ActivityId)));
    }

    [Fact]
    public void Display_items_follow_the_timeline_and_carry_what_it_draws_for_them()
    {
        var card = new ProfileTimelineCard("/media/timeline/b1.png", "First post", "About things");
        var timeline = ProfileTimeline.Entries(Profile)
            .Select(e => e.ActivityId == "b1" ? e with { Card = card } : e)
            .ToList();

        var items = ProfileDisplay.DisplayItems(ProfileDisplay.ActivityItems(Profile), timeline);

        // The timeline's order across sections; the package without a date isn't on the timeline, so it comes last.
        Assert.Equal(timeline.Select(e => e.ActivityId!).Append("p1"), items.Select(i => i.Id));
        Assert.Equal(Enumerable.Range(0, items.Count), items.Select(i => i.Order));

        Assert.Equivalent(new
        {
            Group = PlatformActivityGroups.Blog,
            IconKey = "blog",
            Url = "https://example.dev/1",
            Meta = "example.dev",
            Card = card,
            MonthKey = "2026-11",
            MonthLabel = "Nov 2026",
        }, items.Single(i => i.Id == "b1"));

        var package = items.Single(i => i.Id == "p1");
        Assert.Equal("package", package.IconKey);
        Assert.Null(package.MonthKey);
        Assert.Null(package.Card);
    }

    [Fact]
    public void A_uProfile_goes_with_the_Blog_posts_section_and_can_be_hidden_and_pinned()
    {
        var id = ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-september-2025-ada/");
        var profile = Profile with
        {
            UProfiles = [new ProfileUProfile("uProfile September 2025 - Ada", "https://umbraco.com/blog/uprofile-september-2025-ada/", Now, id)],
        };

        Assert.Equal(new ProfileFeaturedItem(PlatformActivityGroups.Blog, id, "uProfile September 2025 - Ada", "https://umbraco.com/blog/uprofile-september-2025-ada/", null, Now, "Featured in uProfile", null),
            Assert.Single(ProfileDisplay.ActivityItems(profile), i => i.ActivityId == id));
        Assert.Empty(ProfileDisplay.Apply(profile with { DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.Blog], [], []) }).UProfiles);
        Assert.Empty(ProfileDisplay.Apply(profile with { DisplayChoices = new ProfileDisplayChoices([], [id], []) }).UProfiles);
        Assert.Single(ProfileDisplay.Apply(profile with { DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.Meetups], [], []) }).UProfiles);
    }
}
