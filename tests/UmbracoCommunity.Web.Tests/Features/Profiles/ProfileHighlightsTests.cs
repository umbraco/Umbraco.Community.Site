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
        Assert.Equal(new[] { "blog", "pr", "video", "major", "new" }, Highlights(null));
        Assert.Equal(new[] { "blog", "pr", "video", "major", "new" }, Highlights(ProfileHighlightChoices.Default));
    }

    [Fact]
    public void The_default_sections_give_the_same_highlights_as_the_default_rule()
    {
        Assert.Equal(Highlights(null), Highlights(new ProfileHighlightChoices(ProfileHighlights.DefaultSections, [])));
    }

    [Fact]
    public void A_chosen_list_shows_only_its_sections()
    {
        Assert.Equal(new[] { "blog", "pr" }, Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Blog, PlatformActivityGroups.PullRequests], [])));
    }

    [Fact]
    public void Issues_can_be_chosen()
    {
        Assert.Equal(new[] { "issue" }, Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Issues], [])));
    }

    [Fact]
    public void Ticking_new_and_major_releases_leaves_routine_releases_out()
    {
        Assert.Equal(new[] { "major", "new" }, Highlights(new ProfileHighlightChoices([ProfileHighlights.PackageHighlightReleases], [])));
    }

    [Fact]
    public void Ticking_packages_brings_in_every_release()
    {
        Assert.Equal(new[] { "routine", "major", "new" }, Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Packages], [])));
    }

    [Fact]
    public void An_empty_list_shows_only_the_items_added_one_by_one()
    {
        Assert.Empty(Highlights(new ProfileHighlightChoices([], [])));
        Assert.Equal(new[] { "issue" }, Highlights(new ProfileHighlightChoices([], ["issue"])));
    }

    [Fact]
    public void A_single_item_is_added_to_the_default_highlights()
    {
        Assert.Equal(new[] { "blog", "pr", "video", "routine", "major", "new" }, Highlights(new ProfileHighlightChoices(null, ["routine"])));
    }

    [Fact]
    public void A_single_item_is_added_to_a_chosen_list()
    {
        Assert.Equal(new[] { "blog", "routine" }, Highlights(new ProfileHighlightChoices([PlatformActivityGroups.Blog], ["routine", "gone"])));
    }

    [Fact]
    public void With_no_type_filter_everything_shows_whatever_was_chosen()
    {
        Assert.Equal(All.Length, Highlights(new ProfileHighlightChoices([], []), hasTypeFilter: false).Count());
    }

    [Fact]
    public void A_picked_type_ignores_the_highlight_choices()
    {
        var choices = new ProfileHighlightChoices([PlatformActivityGroups.Blog], []);

        Assert.Equal(new[]
        {
            "routine",
            "major",
            "new",
        }, All.Where(e => ProfileTimeline.IsShown(e, PlatformActivityGroups.Packages, true, choices)).Select(e => e.ActivityId));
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

        Assert.Equal(new[] { "kept", "routine" }.Order(), ProfileTimeline.Paginate(entries, null, true, null, shown.HighlightChoices).Entries
            .Select(e => e.ActivityId).Order());
    }

    [Fact]
    public void Choices_are_normalized_to_canonical_keys_in_order_without_repeats()
    {
        Assert.True(ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest([" Videos ", "packages-highlights", "BLOG", "videos"], ["a", " a ", "b"]), out var choices, out _));

        Assert.Equal(new[] { PlatformActivityGroups.Blog, PlatformActivityGroups.Videos, ProfileHighlights.PackageHighlightReleases }, choices!.Sections);
        Assert.Equal(new[] { "a", "b" }, choices.ActivityIds);
    }

    [Fact]
    public void No_section_list_means_the_default_and_an_empty_one_is_kept()
    {
        Assert.True(ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest(null, null), out var defaults, out _));
        Assert.Null(defaults!.Sections);
        Assert.Empty(defaults.ActivityIds);

        Assert.True(ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest([], []), out var empty, out _));
        Assert.Empty(empty!.Sections!);
    }

    [Theory]
    [InlineData("talks")]
    [InlineData("")]
    public void An_unknown_section_is_rejected(string section)
    {
        Assert.False(ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest([section], []), out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Too_many_items_or_an_overlong_id_are_rejected()
    {
        var tooMany = Enumerable.Range(0, ProfileHighlights.MaxHighlightedItems + 1).Select(i => $"id-{i}").ToList();
        Assert.False(ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest(null, tooMany), out _, out _));

        var longId = new string('x', ProfileDisplay.MaxActivityIdLength + 1);
        Assert.False(ProfileHighlights.TryNormalize(new UpdateProfileHighlightsRequest(null, [longId]), out _, out _));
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

        Assert.Equal(new[] { PlatformActivityGroups.Blog }, choices.Sections);
        Assert.Equal(new[] { "a" }, choices.ActivityIds);
        Assert.Null(ProfileHighlights.StoredChoices(new MemberProfileEntity { GitHubHandle = "a", DisplayName = "A" }).Sections);
    }
}
