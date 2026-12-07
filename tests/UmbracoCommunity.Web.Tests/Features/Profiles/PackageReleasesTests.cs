using FluentAssertions;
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
        PackageReleases.IdOf(url).Should().Be(id);
        PackageReleases.VersionOf(url).Should().Be(version);
    }

    [Theory]
    [InlineData("https://example.com/packages/Cultiv.Hangfire/5.5.2")]
    [InlineData("https://www.nuget.org/profiles/warrenbuckley")]
    [InlineData("not a url")]
    public void Anything_else_names_no_package(string url) => PackageReleases.IdOf(url).Should().BeNull();

    [Fact]
    public void Versions_match_ignoring_case_and_build_metadata()
    {
        PackageReleases.SameVersion("1.0.0-Alpha+abc", "1.0.0-alpha").Should().BeTrue();
        PackageReleases.SameVersion("1.0.1", "1.0.0").Should().BeFalse();
    }

    [Fact]
    public void A_timeline_entry_is_a_routine_release_unless_it_is_a_new_package()
    {
        var release = new ProfileTimelineEntry(PlatformActivityGroups.Packages, "a", "Released X v1.0.1", null, null, DateTimeOffset.UtcNow, null, null);

        release.IsRoutineRelease.Should().BeTrue();
        ProfileTimeline.IsShown(release, null).Should().BeFalse();
        ProfileTimeline.IsShown(release with { IsNewPackage = true }, null).Should().BeTrue();
        ProfileTimeline.IsShown(release, PlatformActivityGroups.Packages).Should().BeTrue();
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
        PackageReleases.IsMajorRelease(version, Released).Should().Be(expected);

    [Fact]
    public void The_first_stable_release_after_pre_releases_is_not_a_major_release() =>
        PackageReleases.IsMajorRelease("1.0.0", ["1.0.0-alpha", "1.0.0-beta", "1.0.0"]).Should().BeFalse();

    [Fact]
    public void Unreadable_earlier_versions_are_ignored()
    {
        PackageReleases.IsMajorRelease("2.0.0", ["garbage", "1.5.0", "2.0.0"]).Should().BeTrue();
        PackageReleases.IsMajorRelease("2.0.0", ["garbage", "2.0.0"]).Should().BeFalse();
    }

    [Fact]
    public void A_major_release_is_a_highlight_with_its_version_as_the_label()
    {
        var package = new ProfilePackage("Thing", "https://www.nuget.org/packages/Thing/5.0.0", [], ActivityId: "a", Date: DateTimeOffset.UtcNow, IsMajor: true);
        var profile = new CommunityProfile(
            "octocat", null, new ProfileIdentity("The Octocat", null, null, null, null, null, false, [], "octocat", null, [], false),
            BlogPosts: [], Videos: [], ForumPosts: [], Packages: [package], Talks: [], Badges: [], SocialPosts: [], Meetups: []);

        var entry = ProfileTimeline.Entries(profile).Single();

        entry.IsMajorRelease.Should().BeTrue();
        entry.IsRoutineRelease.Should().BeFalse();
        entry.IsOutsideHighlights.Should().BeFalse();
        entry.Meta.Should().Be("v5.0.0, major release");
        ProfileTimeline.IsShown(entry, null).Should().BeTrue();
        ProfileTimeline.IsShown(entry, PlatformActivityGroups.Packages).Should().BeTrue();

        // The account page's Timeline panel draws it the same way.
        var item = ProfileDisplay.DisplayItems(ProfileDisplay.ActivityItems(profile), ProfileTimeline.Entries(profile)).Single();
        item.Meta.Should().Be("v5.0.0, major release");
        item.IsRoutineRelease.Should().BeFalse();
        item.IsOutsideHighlights.Should().BeFalse();
    }

    [Fact]
    public void Release_labels_tell_new_major_and_routine_releases_apart()
    {
        const string url = "https://www.nuget.org/packages/Thing/5.0.0";
        ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", url, [], IsNew: true, IsMajor: true)).Should().Be("New package");
        ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", url, [], IsMajor: true)).Should().Be("v5.0.0, major release");
        ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", "https://example.com/thing", [], IsMajor: true)).Should().Be("Major release");
        ProfileTimeline.ReleaseMeta(new ProfilePackage("Thing", url, [])).Should().BeNull();
    }
}
