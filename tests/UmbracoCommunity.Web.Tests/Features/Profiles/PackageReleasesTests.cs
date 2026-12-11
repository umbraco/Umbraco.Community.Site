using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class PackageReleasesTests
{
    [Theory]
    [InlineData("https://www.nuget.org/packages/Cultiv.Hangfire/5.5.2", "cultiv.hangfire", "5.5.2")]
    [InlineData("https://www.nuget.org/packages/Cultiv.Hangfire", "cultiv.hangfire", null)]
    public void A_nuget_address_names_the_package_and_version(string url, string id, string? version)
    {
        Assert.Equal(id, PackageReleases.IdOf(url));
        Assert.Equal(version, PackageReleases.VersionOf(url));
    }

    [Theory]
    [InlineData("https://example.com/packages/Cultiv.Hangfire/5.5.2")]
    [InlineData("https://www.nuget.org/profiles/warrenbuckley")]
    [InlineData("not a url")]
    public void Anything_else_names_no_package(string url) => Assert.Null(PackageReleases.IdOf(url));

    [Fact]
    public void Versions_match_ignoring_case_and_build_metadata()
    {
        Assert.True(PackageReleases.SameVersion("1.0.0-Alpha+abc", "1.0.0-alpha"));
        Assert.False(PackageReleases.SameVersion("1.0.1", "1.0.0"));
    }

    [Fact]
    public void A_timeline_entry_is_a_routine_release_unless_it_is_a_new_package()
    {
        var release = new ProfileTimelineEntry(PlatformActivityGroups.Packages, "a", "Released X v1.0.1", null, null, DateTimeOffset.UtcNow, null, null);

        Assert.True(release.IsRoutineRelease);
        Assert.False(ProfileTimeline.IsShown(release, null));
        Assert.True(ProfileTimeline.IsShown(release with { IsNewPackage = true }, null));
        Assert.True(ProfileTimeline.IsShown(release, PlatformActivityGroups.Packages));
    }

    [Theory]
    [InlineData("https://marketplace.umbraco.com/package/umbraco.community.goatcounter", true)]
    [InlineData("https://Marketplace.Umbraco.com/Package/umbraco.community.goatcounter/", true)]
    [InlineData("https://marketplace.umbraco.com/package/", false)]
    [InlineData("https://marketplace.umbraco.com/", false)]
    [InlineData("https://marketplace.umbraco.com/search?q=goat", false)]
    [InlineData("https://example.com/package/umbraco.community.goatcounter", false)]
    [InlineData("https://www.nuget.org/packages/Umbraco.Community.GoatCounter/0.0.3", false)]
    [InlineData("not a url", false)]
    [InlineData(null, false)]
    public void A_marketplace_package_page_is_a_listing(string? url, bool expected) =>
        Assert.Equal(expected, PackageReleases.IsMarketplaceListing(url));

    [Fact]
    public void A_marketplace_listing_is_a_highlight_but_only_in_the_packages_section()
    {
        const string url = "https://marketplace.umbraco.com/package/umbraco.community.supersecretloginbutton";
        var listing = new ProfileTimelineEntry(
            PlatformActivityGroups.Packages, "a", "Listed Super Secret Login Button on Umbraco Marketplace", url, null, DateTimeOffset.UtcNow, null, null);

        Assert.True(listing.IsMarketplaceListing);
        Assert.True(listing.IsHighlightRelease);
        Assert.False(listing.IsRoutineRelease);
        Assert.True(ProfileTimeline.IsShown(listing, null));

        var blogPost = listing with { Group = PlatformActivityGroups.Blog };
        Assert.False(blogPost.IsMarketplaceListing);
        Assert.False(blogPost.IsHighlightRelease);
    }

    private static readonly string[] Released = ["0.9.0", "1.0.0", "1.1.0", "2.0.0-beta.1", "2.0.0-rc", "2.0.0", "2.0.1", "2.1.0", "3.0.0", "2.1.1", "4.0.0.1"];

    [Theory]
    [InlineData("1.0.0", true)] // 0.x to 1.0.0
    [InlineData("2.0.0", true)] // its pre-releases don't count as earlier versions
    [InlineData("3.0.0", true)]
    [InlineData("4.0.0.1", true)] // four-part versions of older packages
    [InlineData("3.0.0+build.5", true)] // build metadata is ignored
    [InlineData("2.1.0", false)] // minor
    [InlineData("2.0.1", false)] // patch
    [InlineData("2.1.1", false)] // a fix to an older line, released after 3.0.0
    [InlineData("1.1.0", false)]
    [InlineData("2.0.0-beta.1", false)] // a pre-release is never a major release
    [InlineData("2.0.0-rc", false)]
    [InlineData("0.9.0", false)] // the first release: nothing before it
    [InlineData("not.a.version", false)]
    [InlineData("v2.0.0", false)]
    [InlineData("2.0.0-", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_major_release_has_a_higher_major_than_every_stable_release_below_it(string? version, bool expected) =>
        Assert.Equal(expected, PackageReleases.IsMajorRelease(version, Released));

    [Fact]
    public void The_first_stable_release_after_pre_releases_is_not_a_major_release() =>
        Assert.False(PackageReleases.IsMajorRelease("1.0.0", ["1.0.0-alpha", "1.0.0-beta", "1.0.0"]));

    [Fact]
    public void Unreadable_earlier_versions_are_ignored()
    {
        Assert.True(PackageReleases.IsMajorRelease("2.0.0", ["garbage", "1.5.0", "2.0.0"]));
        Assert.False(PackageReleases.IsMajorRelease("2.0.0", ["garbage", "2.0.0"]));
    }

    [Fact]
    public void A_major_release_is_a_highlight_with_its_version_as_the_label()
    {
        var package = new ProfilePackage("Thing", "https://www.nuget.org/packages/Thing/5.0.0", [], ActivityId: "a", Date: DateTimeOffset.UtcNow, IsMajor: true);
        var profile = new CommunityProfile(
            "octocat", null, new ProfileIdentity("The Octocat", null, null, null, null, null, false, [], "octocat", null, [], false),
            BlogPosts: [], Videos: [], ForumPosts: [], Packages: [package], Talks: [], Badges: [], SocialPosts: [], Meetups: []);

        var entry = ProfileTimeline.Entries(profile).Single();

        Assert.True(entry.IsMajorRelease);
        Assert.False(entry.IsRoutineRelease);
        Assert.False(entry.IsOutsideHighlights);
        Assert.Equal("v5.0.0, major release", entry.Meta);
        Assert.True(ProfileTimeline.IsShown(entry, null));
        Assert.True(ProfileTimeline.IsShown(entry, PlatformActivityGroups.Packages));

        // The account page's Timeline panel draws it the same way.
        var item = ProfileDisplay.DisplayItems(ProfileDisplay.ActivityItems(profile), ProfileTimeline.Entries(profile)).Single();
        Assert.Equal("v5.0.0, major release", item.Meta);
        Assert.False(item.IsRoutineRelease);
        Assert.False(item.IsOutsideHighlights);
    }

    [Fact]
    public void Release_labels_tell_new_major_and_routine_releases_apart()
    {
        const string url = "https://www.nuget.org/packages/Thing/5.0.0";
        Assert.Equal("New package", ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", url, [], IsNew: true, IsMajor: true)));
        Assert.Equal("v5.0.0, major release", ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", url, [], IsMajor: true)));
        Assert.Equal("Major release", ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", "https://example.com/thing", [], IsMajor: true)));
        Assert.Null(ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", url, [])));
    }
}
