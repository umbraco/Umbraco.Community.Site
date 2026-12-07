using FluentAssertions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileHighlightsTests
{
    private static readonly DateTimeOffset Date = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static ProfileTimelineEntry Entry(string group, string id) => new(group, id, id, null, null, Date, null, null);

    private static readonly ProfileTimelineEntry Blog = Entry(PlatformActivityGroups.Blog, "blog");
    private static readonly ProfileTimelineEntry PullRequest = Entry(PlatformActivityGroups.PullRequests, "pr");
    private static readonly ProfileTimelineEntry Issue = Entry(PlatformActivityGroups.Issues, "issue");
    private static readonly ProfileTimelineEntry Video = Entry(PlatformActivityGroups.Videos, "video");
    private static readonly ProfileTimelineEntry Routine = Entry(PlatformActivityGroups.Packages, "routine");
    private static readonly ProfileTimelineEntry Major = Entry(PlatformActivityGroups.Packages, "major") with { IsMajorRelease = true };
    private static readonly ProfileTimelineEntry NewPackage = Entry(PlatformActivityGroups.Packages, "new") with { IsNewPackage = true };

    private static readonly ProfileTimelineEntry[] All = [Blog, PullRequest, Issue, Video, Routine, Major, NewPackage];

    private static IEnumerable<string?> Highlights(ProfileHighlightChoices? choices, bool hasTypeFilter = true) =>
        All.Where(e => ProfileTimeline.IsShown(e, null, hasTypeFilter, choices)).Select(e => e.ActivityId);

    [Fact]
    public void By_default_the_highlights_leave_out_routine_releases_and_issues()
    {
        Highlights(null).Should().Equal("blog", "pr", "video", "major", "new");
        Highlights(ProfileHighlightChoices.Default).Should().Equal("blog", "pr", "video", "major", "new");
    }

    [Fact]
    public void The_default_sections_give_the_same_highlights_as_the_default_rule()
    {
        Highlights(new ProfileHighlightChoices(ProfileHighlights.DefaultSections, [])).Should().Equal(Highlights(null));
    }

    [Fact]
    public void A_chosen_list_shows_only_its_sections()
    {
        Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Blog, PlatformActivityGroups.PullRequests], []))
            .Should().Equal("blog", "pr");
    }

    [Fact]
    public void Issues_can_be_chosen()
    {
        Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Issues], [])).Should().Equal("issue");
    }

    [Fact]
    public void Ticking_new_and_major_releases_leaves_routine_releases_out()
    {
        Highlights(new ProfileHighlightChoices([ProfileHighlights.PackageHighlightReleases], [])).Should().Equal("major", "new");
    }

    [Fact]
    public void Ticking_packages_brings_in_every_release()
    {
        Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Packages], [])).Should().Equal("routine", "major", "new");
    }

    [Fact]
    public void An_empty_list_shows_only_the_items_added_one_by_one()
    {
        Highlights(new ProfileHighlightChoices([], [])).Should().BeEmpty();
        Highlights(new ProfileHighlightChoices([], ["issue"])).Should().Equal("issue");
    }

    [Fact]
    public void A_single_item_is_added_to_the_default_highlights()
    {
        Highlights(new ProfileHighlightChoices(null, ["routine"])).Should().Equal("blog", "pr", "video", "routine", "major", "new");
    }

    [Fact]
    public void A_single_item_is_added_to_a_chosen_list()
    {
        Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Blog], ["routine", "gone"])).Should().Equal("blog", "routine");
    }

    [Fact]
    public void With_no_type_filter_everything_shows_whatever_was_chosen()
    {
        Highlights(new ProfileHighlightChoices([], []), hasTypeFilter: false).Should().HaveCount(All.Length);
    }

    [Fact]
    public void A_picked_type_ignores_the_highlight_choices()
    {
        var choices = new ProfileHighlightChoices([PlatformActivityGroups.Blog], []);

        All.Where(e => ProfileTimeline.IsShown(e, PlatformActivityGroups.Packages, true, choices))
            .Select(e => e.ActivityId)
            .Should().Equal("routine", "major", "new");
    }

    [Fact]
    public void A_highlighted_item_that_is_also_hidden_stays_hidden()
    {
        var profile = new CommunityProfile(
            "octocat",
            null,
            new ProfileIdentity("Octo", null, null, null, null, null, false, [], "octocat", null, [], false),
            [new ProfileBlogPost("Kept", "https://example.com/kept", Date, null, ActivityId: "kept")],
            [],
            [],
            [
                new ProfilePackage("Routine", "https://example.com/routine", [], ActivityId: "routine", Date: Date),
                new ProfilePackage("Hidden", "https://example.com/hidden", [], ActivityId: "hidden", Date: Date),
            ],
            [],
            [],
            [],
            [])
        {
            DisplayChoices = new ProfileDisplayChoices([], ["hidden"], []),
            HighlightChoices = new ProfileHighlightChoices(null, ["routine", "hidden"]),
        };

        var shown = ProfileDisplay.Apply(profile);
        var entries = ProfileTimeline.Entries(shown);

        ProfileTimeline.Paginate(entries, null, true, null, shown.HighlightChoices).Entries
            .Select(e => e.ActivityId).Should().BeEquivalentTo(["kept", "routine"]);
    }

    [Fact]
    public void Choices_are_normalized_to_canonical_keys_in_order_without_repeats()
    {
        ProfileHighlights.TryNormalize(
                new UpdateProfileHighlightsRequest([" Videos ", "packages-highlights", "BLOG", "videos"], ["a", " a ", "b"]),
                out var choices,
                out _)
            .Should().BeTrue();

        choices!.Sections.Should().Equal(PlatformActivityGroups.Blog, PlatformActivityGroups.Videos, ProfileHighlights.PackageHighlightReleases);
        choices.ActivityIds.Should().Equal("a", "b");
    }

    [Fact]
    public void No_section_list_means_the_default_and_an_empty_one_is_kept()
    {
        ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest(null, null), out var defaults, out _).Should().BeTrue();
        defaults!.Sections.Should().BeNull();
        defaults.ActivityIds.Should().BeEmpty();

        ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest([], []), out var empty, out _).Should().BeTrue();
        empty!.Sections.Should().BeEmpty();
    }

    [Theory]
    [InlineData("talks")]
    [InlineData("")]
    public void An_unknown_section_is_rejected(string section)
    {
        ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest([section], []), out _, out var error).Should().BeFalse();
        error.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Too_many_items_or_an_overlong_id_are_rejected()
    {
        var tooMany = Enumerable.Range(0, ProfileHighlights.MaxHighlightedItems + 1).Select(i => $"id-{i}").ToList();
        ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest(null, tooMany), out _, out _).Should().BeFalse();

        var longId = new string('x', ProfileDisplay.MaxActivityIdLength + 1);
        ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest(null, [longId]), out _, out _).Should().BeFalse();
    }

    [Fact]
    public void Stored_choices_leave_out_section_keys_that_no_longer_exist()
    {
        var entity = new MemberProfileEntity
        {
            GitHubHandle = "octocat",
            DisplayName = "Octo",
            HighlightSections = [PlatformActivityGroups.Blog, "codegarden"],
            HighlightedActivityIds = ["a"],
        };

        var choices = ProfileHighlights.StoredChoices(entity);

        choices.Sections.Should().Equal(PlatformActivityGroups.Blog);
        choices.ActivityIds.Should().Equal("a");
        ProfileHighlights.StoredChoices(new MemberProfileEntity { GitHubHandle = "a", DisplayName = "A" }).Sections.Should().BeNull();
    }
}
