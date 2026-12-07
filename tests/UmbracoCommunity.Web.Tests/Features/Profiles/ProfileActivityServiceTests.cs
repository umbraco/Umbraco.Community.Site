using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Mvp.Models;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Moq;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileActivityServiceTests
{
    private const string Handle = "octocat";

    private static readonly CommunityProfile Profile = new(
        Handle: Handle,
        PlatformId: null,
        Identity: new ProfileIdentity("The Octocat", null, null, null, null, null, false, [], Handle, null, [], false),
        BlogPosts: [], Videos: [], ForumPosts: [], Packages: [], Talks: [], Badges: [], SocialPosts: [], Meetups: []);

    private static ProfileActivityService CreateService(
        FakeSyncClient client,
        ProfileActivityOptions? options = null,
        IMvpDataService? mvp = null,
        ProfileActivityEntryService? activityEntryService = null,
        MemberProfilesTestDatabase? database = null,
        IPackageVersionLookup? packageVersions = null)
    {
        database ??= CreateDatabase();
        return new(
            client,
            activityEntryService ?? CreateActivityEntryService(client, database),
            new ProfileMatchStore(database),
            mvp ?? Listed(),
            new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            new TestOptionsMonitor(options ?? new ProfileActivityOptions()),
            NullLogger<ProfileActivityService>.Instance,
            packageVersions);
    }

    private sealed class FakePackageVersions(Dictionary<string, string[]> versions) : IPackageVersionLookup
    {
        public Task<IReadOnlyList<string>?> GetVersionsAsync(string packageId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>?>(versions.GetValueOrDefault(packageId));
    }

    [Fact]
    public async Task A_packages_first_release_is_marked_new_and_later_releases_are_not()
    {
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Packages] =
                [
                    Activity("Released New Thing v1.0.0", "https://www.nuget.org/packages/New.Thing/1.0.0", DateTimeOffset.UtcNow, "umbraco-marketplace:package:version_released"),
                    Activity("Released Old Thing v5.5.2", "https://www.nuget.org/packages/Old.Thing/5.5.2", DateTimeOffset.UtcNow.AddDays(-1), "umbraco-marketplace:package:version_released"),
                    Activity("Released Old Thing v5.5.1", "https://www.nuget.org/packages/Old.Thing/5.5.1", DateTimeOffset.UtcNow.AddDays(-2), "umbraco-marketplace:package:version_released"),
                ],
            },
        };
        var packageVersions = new FakePackageVersions(new()
        {
            ["new.thing"] = ["1.0.0"],
            ["old.thing"] = ["2.0.0", "5.0.0", "5.5.1", "5.5.2"],
        });

        var result = await CreateService(client, packageVersions: packageVersions).EnrichAsync(Profile);

        result.Packages.Select(p => p.IsNew).Should().Equal(true, false, false);
        result.Packages.Select(p => p.IsMajor).Should().Equal(false, false, false);
    }

    [Fact]
    public async Task A_packages_major_release_is_marked_major_and_others_are_not()
    {
        // As the platform sends them: one activity per release, the version only in the NuGet address.
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Packages] =
                [
                    Activity("Released Thing v5.0.0", "https://www.nuget.org/packages/Thing/5.0.0", DateTimeOffset.UtcNow, "umbraco-marketplace:package:version_released"),
                    Activity("Released Thing v5.0.0-beta", "https://www.nuget.org/packages/Thing/5.0.0-beta", DateTimeOffset.UtcNow.AddDays(-1), "umbraco-marketplace:package:version_released"),
                    Activity("Released Thing v4.2.1", "https://www.nuget.org/packages/Thing/4.2.1", DateTimeOffset.UtcNow.AddDays(-2), "umbraco-marketplace:package:version_released"),
                    Activity("Released Unknown v2.0.0", "https://www.nuget.org/packages/Unknown/2.0.0", DateTimeOffset.UtcNow.AddDays(-3), "umbraco-marketplace:package:version_released"),
                ],
            },
        };
        var packageVersions = new FakePackageVersions(new() { ["thing"] = ["1.0.0", "4.2.0", "4.2.1", "5.0.0-beta", "5.0.0"] });

        var result = await CreateService(client, packageVersions: packageVersions).EnrichAsync(Profile);

        // A package NuGet doesn't know (here "unknown") stays a routine release.
        result.Packages.Select(p => p.IsMajor).Should().Equal(true, false, false, false);
        result.Packages.Should().OnlyContain(p => !p.IsNew);
    }

    [Fact]
    public async Task The_whole_window_is_held_and_counted_not_just_the_newest_items()
    {
        // Ten items are shown (the limit); twenty-five exist in the window.
        var now = DateTimeOffset.UtcNow;
        var everything = Enumerable.Range(0, 25)
            .Select(i => Activity("Post " + i, "https://blog.example/" + i, now.AddDays(-i), "blog"))
            .ToList();
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] = everything.Take(10).ToList();
        client.Since[PlatformActivityGroups.Blog] = everything;

        var result = await CreateService(client).EnrichAsync(Profile);

        // Everything in the window is held for the timeline, not just the ten newest.
        result.BlogPosts.Should().HaveCount(25);
        result.ActivityCounts![PlatformActivityGroups.Blog].Should().Be(25);
    }

    [Fact]
    public async Task LinkedIn_posts_join_the_social_posts()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities["linkedin"] =
        [
            new("li1", "linkedin:post", "linkedin", null, "https://www.linkedin.com/posts/x-1", "Excited to share Content Lock", null, DateTimeOffset.UtcNow),
        ];

        var result = await CreateService(client).EnrichAsync(Profile);

        var post = result.SocialPosts.Should().ContainSingle().Which;
        (post.Platform, post.Text, post.Url).Should().Be(("linkedin", "Excited to share Content Lock", "https://www.linkedin.com/posts/x-1"));
        result.ActivityCounts![PlatformActivityGroups.Social].Should().Be(1);
    }

    [Fact]
    public async Task A_quiet_section_keeps_its_newest_items_even_when_they_are_older_than_the_window()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("Recent", "https://blog.example/1", now.AddDays(-5), "blog"), Activity("Old", "https://blog.example/2", now.AddYears(-3), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        result.BlogPosts.Select(p => p.Title).Should().Equal("Recent", "Old");
        result.ActivityCounts![PlatformActivityGroups.Blog].Should().Be(1);
    }

    [Fact]
    public async Task A_section_that_was_not_cut_off_is_counted_from_what_was_fetched()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("One", "https://blog.example/1", now, "blog"), Activity("Old", "https://blog.example/2", now.AddYears(-3), "blog")];
        client.Since[PlatformActivityGroups.Blog] = Enumerable.Range(0, 99).Select(i => Activity("x" + i, "https://x.example/" + i, now, "blog")).ToList();

        var result = await CreateService(client).EnrichAsync(Profile);

        // Fewer than the limit came back, so that is everything; the older item is outside the window.
        result.ActivityCounts![PlatformActivityGroups.Blog].Should().Be(1);
    }

    internal static MemberProfilesTestDatabase CreateDatabase()
    {
        var database = new MemberProfilesTestDatabase();
        using (var context = database.CreateDbContext())
        {
            context.Database.Migrate();
        }

        return database;
    }

    private static ProfileActivityEntryService CreateActivityEntryService(IProfileSyncClient client, MemberProfilesTestDatabase database)
    {
        return new ProfileActivityEntryService(
            new MemberActivityEntryStore(database),
            client,
            new ProfileActivityImageStore(new InMemoryMediaFileSystem().FileSystem, NullLogger<ProfileActivityImageStore>.Instance),
            new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            NullLogger<ProfileActivityEntryService>.Instance);
    }

    private static PlatformActivity Activity(string title, string url, DateTimeOffset at, string type = "x:y") =>
        new(Guid.NewGuid().ToString(), type, "web", title, url, null, null, at);

    [Fact]
    public async Task Fills_the_sections_newest_first()
    {
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Blog] =
                [
                    Activity("Older", "https://example.dev/a", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
                    Activity("Newer", "https://example.dev/b", new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero)),
                ],
                [PlatformActivityGroups.Forum] = [Activity("A thread", "https://forum.example/t/1", DateTimeOffset.UtcNow)],
                [PlatformActivityGroups.Social] = [Activity("A post", "https://social.example/1", DateTimeOffset.UtcNow)],
            },
        };

        var result = await CreateService(client).EnrichAsync(Profile);

        result.BlogPosts.Select(p => p.Title).Should().Equal("Newer", "Older");
        result.ForumPosts.Should().ContainSingle().Which.Title.Should().Be("A thread");
        result.SocialPosts.Should().ContainSingle().Which.Text.Should().Be("A post");
        result.Identity.Should().Be(Profile.Identity);
    }

    [Fact]
    public async Task Rsvps_and_attendances_both_show_as_signed_up()
    {
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Meetups] =
                [
                    Activity("UmbLeeds", "https://meetup.example/1", DateTimeOffset.UtcNow, "meetup:attended"),
                    Activity("UmbYork", "https://meetup.example/2", DateTimeOffset.UtcNow.AddDays(-1), "meetup:rsvp"),
                    Activity("UmbLeeds", "https://meetup.example/1", DateTimeOffset.UtcNow.AddDays(-2), "meetup:rsvp"),
                ],
            },
        };

        var result = await CreateService(client).EnrichAsync(Profile);

        result.Meetups.Select(m => m.Action).Should().Equal("Signed up", "Signed up");
    }

    [Fact]
    public async Task Forum_counts_and_solved_answers_are_added_and_solutions_are_flagged()
    {
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            ForumStats = new PlatformForumStats(13, 31, 2),
            Activities =
            {
                [PlatformActivityGroups.Forum] =
                [
                    Activity("A topic", "https://forum.example/t/1", DateTimeOffset.UtcNow, "discourse:topic:created"),
                    Activity("Accepted answer in: Other", "https://forum.example/t/2/2", DateTimeOffset.UtcNow.AddDays(-1), "discourse:solution:accepted"),
                ],
            },
        };

        var result = await CreateService(client).EnrichAsync(Profile);

        result.ForumStats.Should().Be(new PlatformForumStats(13, 31, 2));
        result.ForumPosts.Select(p => p.IsSolution).Should().Equal(false, true);
        // Topics and accepted answers in the window are counted from the listed items.
        result.ActivityCounts![PlatformActivityGroups.Forum].Should().Be(1);
        result.ActivityCounts[ProfileActivityGraph.SolvedKey].Should().Be(1);
    }

    [Fact]
    public async Task Speaking_and_hosting_win_over_signing_up_for_the_same_event()
    {
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Meetups] =
                [
                    Activity("Talk night", "https://meetup.example/1", DateTimeOffset.UtcNow, "meetup:event:rsvped"),
                    Activity("Talk night", "https://meetup.example/1", DateTimeOffset.UtcNow.AddDays(-1), "meetup:event:spoke"),
                    Activity("Hack night", "https://meetup.example/2", DateTimeOffset.UtcNow.AddDays(-2), "meetup:event:hosted"),
                    Activity("Hack night", "https://meetup.example/2", DateTimeOffset.UtcNow.AddDays(-2), "meetup:event:attended"),
                ],
            },
        };

        var result = await CreateService(client).EnrichAsync(Profile);

        result.Meetups.Select(m => (m.EventName, m.Action)).Should().Equal(("Talk night", "Spoke at"), ("Hack night", "Hosted"));
    }

    [Fact]
    public async Task Items_without_a_title_or_a_web_address_are_dropped()
    {
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Blog] =
                [
                    Activity("Good", "https://example.dev/a", DateTimeOffset.UtcNow),
                    Activity("Script", "javascript:alert(1)", DateTimeOffset.UtcNow),
                    Activity(" ", "https://example.dev/c", DateTimeOffset.UtcNow),
                ],
            },
        };

        var result = await CreateService(client).EnrichAsync(Profile);

        result.BlogPosts.Should().ContainSingle().Which.Title.Should().Be("Good");
    }

    [Fact]
    public async Task Every_item_carries_its_platform_activity_id()
    {
        PlatformActivity At(string id, string title) =>
            new(id, "x:y", "web", title, $"https://example.dev/{id}", null, null, DateTimeOffset.UtcNow);
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Blog] = [At("b1", "Post")],
                [PlatformActivityGroups.Videos] = [At("v1", "Video")],
                [PlatformActivityGroups.Forum] = [At("f1", "Thread")],
                [PlatformActivityGroups.Packages] = [At("p1", "Package")],
                [PlatformActivityGroups.Social] = [At("s1", "Social post")],
                [PlatformActivityGroups.Meetups] = [At("m1", "Meet-up")],
            },
        };

        var result = await CreateService(client).EnrichAsync(Profile);

        result.BlogPosts.Single().ActivityId.Should().Be("b1");
        result.Videos.Single().ActivityId.Should().Be("v1");
        result.ForumPosts.Single().ActivityId.Should().Be("f1");
        result.Packages.Single().ActivityId.Should().Be("p1");
        result.SocialPosts.Single().ActivityId.Should().Be("s1");
        result.Meetups.Single().ActivityId.Should().Be("m1");
    }

    [Fact]
    public async Task Mvp_years_come_from_the_platform_when_it_reports_them()
    {
        var listed = Listed(new MvpYear(2026, [Member(Handle)]));
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", [2023, 2027]) };

        var result = await CreateService(client, mvp: listed).EnrichAsync(Profile);

        result.Identity.MvpYears.Should().Equal(2027, 2023);
        result.Identity.IsCurrentMvp.Should().BeTrue();
    }

    [Fact]
    public async Task Mvp_years_fall_back_to_the_list_when_the_platform_has_none_or_is_down()
    {
        var listed = Listed(new MvpYear(2025, [Member(Handle)]), new MvpYear(2026, [Member(Handle)]));

        var noYears = await CreateService(new FakeSyncClient { Profile = new PlatformProfile("p1", []) }, mvp: listed).EnrichAsync(Profile);
        var down = await CreateService(new FakeSyncClient { Throws = true }, mvp: listed).EnrichAsync(Profile);

        noYears.Identity.MvpYears.Should().Equal(2026, 2025);
        down.Identity.MvpYears.Should().Equal(2026, 2025);
        down.Identity.IsMvp.Should().BeTrue();
    }

    [Fact]
    public async Task Activity_from_a_rejected_source_stops_showing_at_once_but_hand_added_activity_stays()
    {
        var database = CreateDatabase();
        var profile = await new MemberProfileStore(database).GetOrStartOnboardingAsync(Guid.NewGuid(), Handle, "The Octocat");
        var entries = new MemberActivityEntryStore(database);
        // On the profile as soon as it is added.
        (await entries.AddAsync(profile.Id, new AddActivityEntryRequest("blog", "My own post", "https://not-mine.example/my-own-post", new DateOnly(2026, 1, 1), null)))
            .Saved.Should().BeTrue();

        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Blog] =
                [
                    Activity("Mine", "https://octo.example/mine", DateTimeOffset.UtcNow),
                    Activity("Not mine", "https://not-mine.example/a-post", DateTimeOffset.UtcNow),
                ],
                [PlatformActivityGroups.Social] = [Activity("Not my toot", "https://social.example/@someone/1", DateTimeOffset.UtcNow)],
                [PlatformActivityGroups.Meetups] = [Activity("Not my meetup", "https://www.not-mine.example/events/1", DateTimeOffset.UtcNow)],
            },
        };
        var service = CreateService(client, database: database);
        (await service.EnrichAsync(Profile)).BlogPosts.Should().HaveCount(3);

        var matches = new ProfileMatchStore(database);
        await matches.RecordMemberRejectionAsync(profile.Id, "https://not-mine.example", []);
        await matches.RecordMemberRejectionAsync(profile.Id, "https://social.example/@someone", []);

        var result = await service.EnrichAsync(Profile);

        result.BlogPosts.Select(p => p.Title).Should().BeEquivalentTo("Mine", "My own post");
        result.SocialPosts.Should().BeEmpty();
        result.Meetups.Should().BeEmpty();
        client.LookupCount.Should().Be(1);
    }

    [Fact]
    public async Task Held_and_confirmed_sources_do_not_hide_activity()
    {
        var database = CreateDatabase();
        var profile = await new MemberProfileStore(database).GetOrStartOnboardingAsync(Guid.NewGuid(), Handle, "The Octocat");
        var matches = new ProfileMatchStore(database);
        await matches.RecordAutomaticAsync(profile.Id, "https://octo.example", ProfileMatchState.Held, 0.3, []);
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities = { [PlatformActivityGroups.Blog] = [Activity("Mine", "https://octo.example/mine", DateTimeOffset.UtcNow)] },
        };

        var result = await CreateService(client, database: database).EnrichAsync(Profile);

        result.BlogPosts.Should().ContainSingle();
    }

    [Fact]
    public void Rejected_sources_filter_every_platform_section()
    {
        var at = DateTimeOffset.UtcNow;
        var profile = Profile with
        {
            BlogPosts = [new ProfileBlogPost("b", "https://x.example/b", at, null)],
            Videos = [new ProfileVideo("v", "https://x.example/v", null, at)],
            ForumPosts = [new ProfileForumPost("f", "https://x.example/f", at, null)],
            Packages = [new ProfilePackage("p", "https://x.example/p", [])],
            SocialPosts = [new ProfileSocialPost("s", "https://x.example/s", "s", at)],
            Meetups = [new ProfileMeetup("Attended", "m", null, at, "https://x.example/m"), new ProfileMeetup("Attended", "no link", null, at)],
        };

        var result = ProfileActivityService.WithoutRejectedSources(profile, ["https://x.example"]);

        result.BlogPosts.Should().BeEmpty();
        result.Videos.Should().BeEmpty();
        result.ForumPosts.Should().BeEmpty();
        result.Packages.Should().BeEmpty();
        result.SocialPosts.Should().BeEmpty();
        result.Meetups.Should().ContainSingle().Which.EventName.Should().Be("no link");
    }

    private static IMvpDataService Listed(params MvpYear[] years)
    {
        var mvp = new Mock<IMvpDataService>();
        mvp.Setup(m => m.GetAll()).Returns(years);
        return mvp.Object;
    }

    private static MvpMember Member(string handle) => new(handle, false, "https://example.dev/a.png", null, handle);

    [Fact]
    public async Task A_member_the_platform_does_not_know_gets_the_profile_unchanged()
    {
        var result = await CreateService(new FakeSyncClient { Profile = null }).EnrichAsync(Profile);

        result.Should().BeSameAs(Profile);
    }

    [Fact]
    public async Task A_platform_failure_gets_the_profile_unchanged()
    {
        var result = await CreateService(new FakeSyncClient { Throws = true }).EnrichAsync(Profile);

        result.Should().BeSameAs(Profile);
    }

    [Fact]
    public async Task A_platform_timeout_gets_the_profile_unchanged()
    {
        var result = await CreateService(new FakeSyncClient { TimesOut = true }).EnrichAsync(Profile);

        result.Should().BeSameAs(Profile);
    }

    [Fact]
    public async Task A_cancelled_request_is_not_swallowed()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var enrich = () => CreateService(new FakeSyncClient { TimesOut = true }).EnrichAsync(Profile, cancelled.Token);

        await enrich.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task The_answer_is_cached_per_handle_ignoring_case()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        var service = CreateService(client);

        await service.EnrichAsync(Profile);
        await service.EnrichAsync(Profile with { Handle = "OctoCat" });

        client.LookupCount.Should().Be(1);
    }

    [Fact]
    public async Task A_failure_is_cached_too_so_the_platform_is_not_hit_on_every_view()
    {
        var client = new FakeSyncClient { Throws = true };
        var service = CreateService(client);

        await service.EnrichAsync(Profile);
        await service.EnrichAsync(Profile);

        client.LookupCount.Should().Be(1);
    }

    [Fact]
    public async Task Asks_for_no_more_items_than_the_section_limit()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };

        await CreateService(client, new ProfileActivityOptions { ItemsPerSection = 3 }).EnrichAsync(Profile);

        client.RequestedLimits.Should().OnlyContain(l => l == 3);
        client.RequestedGroups.Should().BeEquivalentTo([.. PlatformActivityGroups.FromPlatform, "linkedin", ProfileActivityService.CodegardenGroup]);
    }

    [Fact]
    public async Task Merged_pull_requests_and_opened_issues_get_their_repository_and_are_counted_from_the_GitHub_counts()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []), GitHubStats = new PlatformGitHubStats(40, 7, 120, 15) };
        client.Activities[PlatformActivityGroups.PullRequests] =
            [Activity("Fix the thing", "https://github.com/umbraco/Umbraco-CMS/pull/123", now.AddDays(-3), "github:pull_request:merged")];
        client.Activities[PlatformActivityGroups.Issues] =
            [Activity("It broke", "https://github.com/umbraco/UmbracoDocs/issues/9", now.AddDays(-4), "github:issue:opened")];

        var result = await CreateService(client).EnrichAsync(Profile);

        result.PullRequests.Should().ContainSingle().Which.Repository.Should().Be("umbraco/Umbraco-CMS");
        result.Issues.Should().ContainSingle().Which.Repository.Should().Be("umbraco/UmbracoDocs");
        result.ActivityCounts![PlatformActivityGroups.PullRequests].Should().Be(40);
        result.ActivityCounts[PlatformActivityGroups.Issues].Should().Be(7);
        result.ActivityCounts[ProfileActivityGraph.IssueCommentsKey].Should().Be(120);
        result.ActivityCounts[ProfileActivityGraph.ReviewsKey].Should().Be(15);

        // The counts cover the same 12 months as the other sections, both dates included.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        client.GitHubStatsWindow.Should().Be((today.AddMonths(-12).AddDays(1), today));
    }

    [Fact]
    public async Task Without_the_GitHub_counts_pull_requests_and_issues_are_counted_from_the_listed_items()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []), GitHubStatsThrow = true };
        client.Activities[PlatformActivityGroups.PullRequests] =
        [
            Activity("One", "https://github.com/umbraco/Umbraco-CMS/pull/1", now.AddDays(-3), "github:pull_request:merged"),
            Activity("Two", "https://github.com/umbraco/Umbraco-CMS/pull/2", now.AddDays(-5), "github:pull_request:merged"),
        ];

        var result = await CreateService(client).EnrichAsync(Profile);

        result.ActivityCounts![PlatformActivityGroups.PullRequests].Should().Be(2);
        result.ActivityCounts.Should().NotContainKey(ProfileActivityGraph.IssueCommentsKey)
            .And.NotContainKey(ProfileActivityGraph.ReviewsKey);
    }

    [Fact]
    public async Task A_failing_GitHub_group_does_not_lose_the_rest_of_the_activity()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []), FailingGroups = [PlatformActivityGroups.PullRequests, PlatformActivityGroups.Issues] };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("A post", "https://blog.example/1", now.AddDays(-1), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        result.BlogPosts.Should().ContainSingle();
        result.PullRequests.Should().BeEmpty();
        result.ActivityCounts![PlatformActivityGroups.PullRequests].Should().Be(0);
    }

    [Fact]
    public async Task Codegardens_attended_need_no_link_and_say_how_the_member_took_part()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[ProfileActivityService.CodegardenGroup] =
        [
            Codegarden("Codegarden 2025", now.AddMonths(-6), "event:attended:online", "Online"),
            Codegarden("Codegarden 2024", now.AddMonths(-18), "event:attended:in_person", "In person"),
            // Should the platform ever send the same event twice, being there in person wins.
            Codegarden("Codegarden 2024", now.AddMonths(-18), "event:attended:online", "Online"),
        ];

        var result = await CreateService(client).EnrichAsync(Profile);

        result.Codegarden.Select(c => (c.Title, c.Attendance)).Should().Equal(
            ("Attended Codegarden 2025", "Online"),
            ("Attended Codegarden 2024", "In person"));
        // Counted with the events: only 2025 is in the last 12 months.
        result.ActivityCounts![PlatformActivityGroups.Meetups].Should().Be(1);
        result.ActivityCounts.Should().NotContainKey(ProfileActivityService.CodegardenGroup);
    }

    [Fact]
    public async Task A_failing_Codegarden_group_does_not_lose_the_rest_of_the_activity()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []), FailingGroups = [ProfileActivityService.CodegardenGroup] };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("A post", "https://blog.example/1", now.AddDays(-1), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        result.BlogPosts.Should().ContainSingle();
        result.Codegarden.Should().BeEmpty();
        result.ActivityCounts![PlatformActivityGroups.Meetups].Should().Be(0);
    }

    [Fact]
    public async Task Other_sections_still_need_a_link()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] =
            [new PlatformActivity("b1", "blog", "web", "No link", null, null, null, DateTimeOffset.UtcNow.AddDays(-1))];

        var result = await CreateService(client).EnrichAsync(Profile);

        result.BlogPosts.Should().BeEmpty();
    }

    [Theory]
    [InlineData("event:attended:in_person", "Online", "In person")]
    [InlineData("event:attended:online", null, "Online")]
    [InlineData("event:attended", " Online ", "Online")]
    [InlineData("event:attended", null, null)]
    public void How_the_member_took_part_in_a_Codegarden_comes_from_the_type_else_the_summary(string type, string? summary, string? expected) =>
        ProfileActivityService.CodegardenAttendance(
            new PlatformActivity("c1", type, "codegarden", "Codegarden 2025", null, summary, null, DateTimeOffset.UtcNow))
            .Should().Be(expected);

    private static PlatformActivity Codegarden(string title, DateTimeOffset at, string type, string summary) =>
        new(Guid.NewGuid().ToString(), type, "codegarden", title, null, summary, null, at);

    [Theory]
    [InlineData("https://github.com/umbraco/Umbraco-CMS/pull/123", "umbraco/Umbraco-CMS")]
    [InlineData("https://GitHub.com/umbraco-community/repo/issues/1", "umbraco-community/repo")]
    [InlineData("https://github.com/umbraco", null)]
    [InlineData("https://example.com/umbraco/Umbraco-CMS/pull/1", null)]
    [InlineData(null, null)]
    public void The_repository_comes_from_the_GitHub_address(string? url, string? expected) =>
        ProfileActivityService.GitHubRepository(url).Should().Be(expected);

    private sealed class FakeSyncClient : IProfileSyncClient
    {
        public PlatformProfile? Profile { get; init; }
        public bool Throws { get; init; }
        public bool TimesOut { get; init; }
        public IReadOnlyList<string> FailingGroups { get; init; } = [];
        public Dictionary<string, IReadOnlyList<PlatformActivity>> Activities { get; } = new();
        public PlatformForumStats? ForumStats { get; init; }
        public PlatformGitHubStats? GitHubStats { get; init; }
        public bool GitHubStatsThrow { get; init; }
        public (DateOnly From, DateOnly To)? GitHubStatsWindow { get; private set; }
        public int LookupCount { get; private set; }
        public List<int> RequestedLimits { get; } = [];
        public List<string> RequestedGroups { get; } = [];

        public Task<PlatformProfile?> FindProfileAsync(string handle, CancellationToken cancellationToken = default)
        {
            LookupCount++;
            if (TimesOut)
            {
                // What HttpClient throws when its own Timeout passes: a cancellation the caller did not ask for.
                throw new TaskCanceledException("simulated timeout", new TimeoutException());
            }

            return Throws ? throw new HttpRequestException("simulated") : Task.FromResult(Profile);
        }

        public Task<IReadOnlyList<PlatformActivity>> GetActivitiesAsync(string platformProfileId, string group, int limit, CancellationToken cancellationToken = default)
        {
            lock (RequestedGroups)
            {
                RequestedGroups.Add(group);
                RequestedLimits.Add(limit);
            }

            if (FailingGroups.Contains(group))
            {
                throw new HttpRequestException("simulated: unknown group");
            }

            return Task.FromResult(Activities.TryGetValue(group, out var items) ? items : []);
        }

        /// <summary>What the paged "everything since" fetch returns, by group; the newest items when not set.</summary>
        public Dictionary<string, IReadOnlyList<PlatformActivity>> Since { get; } = new();

        public Task<IReadOnlyList<PlatformActivity>> GetActivitiesSinceAsync(string platformProfileId, string group, DateOnly from, int maxItems, CancellationToken cancellationToken = default) =>
            Task.FromResult(Since.TryGetValue(group, out var items) ? items : Activities.TryGetValue(group, out var all) ? all : []);

        public Task<PlatformForumStats?> GetForumStatsAsync(string platformProfileId, int months, CancellationToken cancellationToken = default) =>
            Task.FromResult(ForumStats);

        public Task<PlatformGitHubStats?> GetGitHubStatsAsync(string platformProfileId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
        {
            GitHubStatsWindow = (from, to);
            return GitHubStatsThrow ? throw new HttpRequestException("simulated") : Task.FromResult(GitHubStats);
        }

        public Task<IReadOnlyList<PlatformLinkCheck>> VerifyLinksAsync(string handle, IReadOnlyList<string> urls, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PlatformLinkCheck>>([]);
        public Task NotifyFeedAddedAsync(string handle, string platform, string url, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyFeedHiddenAsync(string handle, string url, bool isHidden, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyFeedRemovedAsync(string handle, string url, string? reason, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyActivityVerifiedAsync(string handle, ActivityEntryRecord entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyActivityRemovedAsync(string handle, string url, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<DateTimeOffset?> GetLastSyncedAtAsync(string handle, CancellationToken cancellationToken = default) => Task.FromResult<DateTimeOffset?>(null);
    }

    private sealed class TestOptionsMonitor(ProfileActivityOptions value) : IOptionsMonitor<ProfileActivityOptions>
    {
        public ProfileActivityOptions CurrentValue => value;
        public ProfileActivityOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<ProfileActivityOptions, string?> listener) => null;
    }
}
