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

public partial class ProfileActivityServiceTests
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
        IPackageVersionLookup? packageVersions = null,
        ProfileHistoryFillQueue? historyQueue = null,
        AppCaches? appCaches = null)
    {
        database ??= CreateDatabase();
        return new(
            client,
            activityEntryService ?? CreateActivityEntryService(client, database),
            new ProfileMatchStore(database),
            mvp ?? Listed(),
            appCaches ?? new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            new TestOptionsMonitor(options ?? new ProfileActivityOptions()),
            NullLogger<ProfileActivityService>.Instance,
            packageVersions,
            historyQueue: historyQueue);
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

        Assert.Equal(new[] { true, false, false }, result.Packages.Select(p => p.IsNew));
        Assert.Equal(new[] { false, false, false }, result.Packages.Select(p => p.IsMajor));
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
        Assert.Equal(new[] { true, false, false, false }, result.Packages.Select(p => p.IsMajor));
        Assert.NotEmpty(result.Packages);
        Assert.All(result.Packages, p => Assert.True(!p.IsNew));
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
        Assert.Equal(25, result.BlogPosts.Count());
        Assert.Equal(25, result.ActivityCounts![PlatformActivityGroups.Blog]);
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

        var post = Assert.Single(result.SocialPosts);
        Assert.Equal(("linkedin", "Excited to share Content Lock", "https://www.linkedin.com/posts/x-1"), (post.Platform, post.Text, post.Url));
        Assert.Equal(1, result.ActivityCounts![PlatformActivityGroups.Social]);
    }

    [Fact]
    public async Task A_quiet_section_keeps_its_newest_items_even_when_they_are_older_than_the_window()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("Recent", "https://blog.example/1", now.AddDays(-5), "blog"), Activity("Old", "https://blog.example/2", now.AddYears(-3), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Equal(new[] { "Recent", "Old" }, result.BlogPosts.Select(p => p.Title));
        Assert.Equal(1, result.ActivityCounts![PlatformActivityGroups.Blog]);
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
        Assert.Equal(1, result.ActivityCounts![PlatformActivityGroups.Blog]);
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

        Assert.Equal(new[] { "Newer", "Older" }, result.BlogPosts.Select(p => p.Title));
        Assert.Equal("A thread", Assert.Single(result.ForumPosts).Title);
        Assert.Equal("A post", Assert.Single(result.SocialPosts).Text);
        Assert.Equal(Profile.Identity, result.Identity);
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

        Assert.Equal(new[] { "Signed up", "Signed up" }, result.Meetups.Select(m => m.Action));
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

        Assert.Equal(new PlatformForumStats(13, 31, 2), result.ForumStats);
        Assert.Equal(new[] { false, true }, result.ForumPosts.Select(p => p.IsSolution));
        // Topics and accepted answers in the window are counted from the listed items.
        Assert.Equal(1, result.ActivityCounts![PlatformActivityGroups.Forum]);
        Assert.Equal(1, result.ActivityCounts[ProfileActivityGraph.SolvedKey]);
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

        Assert.Equal(new[] { ("Talk night", "Spoke at"), ("Hack night", "Hosted") }, result.Meetups.Select(m => (m.EventName, m.Action)));
    }

    [Fact]
    public async Task An_event_remembers_every_role_the_member_had_there()
    {
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", []),
            Activities =
            {
                [PlatformActivityGroups.Meetups] =
                [
                    Activity("Festival", "https://meetup.example/1", DateTimeOffset.UtcNow, "meetup:event:hosted"),
                    Activity("Festival", "https://meetup.example/1", DateTimeOffset.UtcNow, "meetup:event:spoke"),
                    Activity("Talk night", "https://meetup.example/2", DateTimeOffset.UtcNow.AddDays(-1), "meetup:event:spoke"),
                    Activity("Hack night", "https://meetup.example/3", DateTimeOffset.UtcNow.AddDays(-2), "meetup:event:hosted"),
                    Activity("Social", "https://meetup.example/4", DateTimeOffset.UtcNow.AddDays(-3), "meetup:event:attended"),
                ],
            },
        };

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Equal(new[]
        {
            ("Festival", "Spoke at", true, true),
            ("Talk night", "Spoke at", true, false),
            ("Hack night", "Hosted", false, true),
            ("Social", "Signed up", false, false),
        }, result.Meetups.Select(m => (m.EventName, m.Action, m.Spoke, m.Hosted)));
        var entries = ProfileTimeline.Entries(result).Where(e => e.Group == PlatformActivityGroups.Meetups).ToList();
        Assert.Equal(new[] { (true, true), (true, false), (false, true), (false, false) }, entries.Select(e => (e.IsTalk, e.IsHosting)));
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

        Assert.Equal("Good", Assert.Single(result.BlogPosts).Title);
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

        Assert.Equal("b1", result.BlogPosts.Single().ActivityId);
        Assert.Equal("v1", result.Videos.Single().ActivityId);
        Assert.Equal("f1", result.ForumPosts.Single().ActivityId);
        Assert.Equal("p1", result.Packages.Single().ActivityId);
        Assert.Equal("s1", result.SocialPosts.Single().ActivityId);
        Assert.Equal("m1", result.Meetups.Single().ActivityId);
    }

    [Fact]
    public async Task Mvp_years_come_from_the_platform_when_it_reports_them()
    {
        var listed = Listed(new MvpYear(2026, [Member(Handle)]));
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", [2023, 2027]) };

        var result = await CreateService(client, mvp: listed).EnrichAsync(Profile);

        Assert.Equal(new[] { 2027, 2023 }, result.Identity.MvpYears);
        Assert.True(result.Identity.IsCurrentMvp);
    }

    [Fact]
    public async Task Mvp_years_fall_back_to_the_list_when_the_platform_has_none_or_is_down()
    {
        var listed = Listed(new MvpYear(2025, [Member(Handle)]), new MvpYear(2026, [Member(Handle)]));

        var noYears = await CreateService(new FakeSyncClient { Profile = new PlatformProfile("p1", []) }, mvp: listed).EnrichAsync(Profile);
        var down = await CreateService(new FakeSyncClient { Throws = true }, mvp: listed).EnrichAsync(Profile);

        Assert.Equal(new[] { 2026, 2025 }, noYears.Identity.MvpYears);
        Assert.Equal(new[] { 2026, 2025 }, down.Identity.MvpYears);
        Assert.True(down.Identity.IsMvp);
    }

    [Fact]
    public async Task Activity_from_a_rejected_source_stops_showing_at_once_but_hand_added_activity_stays()
    {
        var database = CreateDatabase();
        var profile = await new MemberProfileStore(database).GetOrStartOnboardingAsync(Guid.NewGuid(), Handle, "The Octocat");
        var entries = new MemberActivityEntryStore(database);
        // On the profile as soon as it is added.
        Assert.True((await entries.AddAsync(profile.Id, new AddActivityEntryRequest("blog", "My own post", "https://not-mine.example/my-own-post", new DateOnly(2026, 1, 1), null)))
            .Saved);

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
        Assert.Equal(3, (await service.EnrichAsync(Profile)).BlogPosts.Count());

        var matches = new ProfileMatchStore(database);
        await matches.RecordMemberRejectionAsync(profile.Id, "https://not-mine.example", []);
        await matches.RecordMemberRejectionAsync(profile.Id, "https://social.example/@someone", []);

        var result = await service.EnrichAsync(Profile);

        Assert.Equal(new[] { "Mine", "My own post" }.Order(), result.BlogPosts.Select(p => p.Title).Order());
        Assert.Empty(result.SocialPosts);
        Assert.Empty(result.Meetups);
        Assert.Equal(1, client.LookupCount);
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

        Assert.Single(result.BlogPosts);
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

        Assert.Empty(result.BlogPosts);
        Assert.Empty(result.Videos);
        Assert.Empty(result.ForumPosts);
        Assert.Empty(result.Packages);
        Assert.Empty(result.SocialPosts);
        Assert.Equal("no link", Assert.Single(result.Meetups).EventName);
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

        Assert.Same(Profile, result);
    }

    [Fact]
    public async Task A_platform_failure_gets_the_profile_unchanged()
    {
        var result = await CreateService(new FakeSyncClient { Throws = true }).EnrichAsync(Profile);

        Assert.Same(Profile, result);
    }

    [Fact]
    public async Task A_platform_timeout_gets_the_profile_unchanged()
    {
        var result = await CreateService(new FakeSyncClient { TimesOut = true }).EnrichAsync(Profile);

        Assert.Same(Profile, result);
    }

    [Fact]
    public async Task A_cancelled_request_is_not_swallowed()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var enrich = () => CreateService(new FakeSyncClient { TimesOut = true }).EnrichAsync(Profile, cancelled.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(enrich);
    }

    [Fact]
    public async Task The_answer_is_cached_per_handle_ignoring_case()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        var service = CreateService(client);

        await service.EnrichAsync(Profile);
        await service.EnrichAsync(Profile with { Handle = "OctoCat" });

        Assert.Equal(1, client.LookupCount);
    }

    [Fact]
    public async Task A_failure_is_cached_too_so_the_platform_is_not_hit_on_every_view()
    {
        var client = new FakeSyncClient { Throws = true };
        var service = CreateService(client);

        await service.EnrichAsync(Profile);
        await service.EnrichAsync(Profile);

        Assert.Equal(1, client.LookupCount);
    }

    [Fact]
    public async Task Asks_for_no_more_items_than_the_section_limit()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };

        await CreateService(client, new ProfileActivityOptions { ItemsPerSection = 3 }).EnrichAsync(Profile);

        Assert.NotEmpty(client.RequestedLimits);
        Assert.All(client.RequestedLimits, l => Assert.True(l == 3));
        Assert.Equal(PlatformActivityGroups.FromPlatform.Append("linkedin").Append(ProfileActivityService.EventsGroup).Append(ProfileActivityService.TalksGroup).Order(), client.RequestedGroups.Order());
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

        Assert.Equal("umbraco/Umbraco-CMS", Assert.Single(result.PullRequests).Repository);
        Assert.Equal("umbraco/UmbracoDocs", Assert.Single(result.Issues).Repository);
        Assert.Equal(40, result.ActivityCounts![PlatformActivityGroups.PullRequests]);
        Assert.Equal(7, result.ActivityCounts[PlatformActivityGroups.Issues]);
        Assert.Equal(120, result.ActivityCounts[ProfileActivityGraph.IssueCommentsKey]);
        Assert.Equal(15, result.ActivityCounts[ProfileActivityGraph.ReviewsKey]);

        // The counts cover the same 12 months as the other sections, both dates included.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.Equal((today.AddMonths(-12).AddDays(1), today), client.GitHubStatsWindow);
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

        Assert.Equal(2, result.ActivityCounts![PlatformActivityGroups.PullRequests]);
        Assert.DoesNotContain(ProfileActivityGraph.IssueCommentsKey, result.ActivityCounts);
        Assert.DoesNotContain(ProfileActivityGraph.ReviewsKey, result.ActivityCounts);
    }

    [Fact]
    public async Task A_failing_GitHub_group_does_not_lose_the_rest_of_the_activity()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []), FailingGroups = [PlatformActivityGroups.PullRequests, PlatformActivityGroups.Issues] };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("A post", "https://blog.example/1", now.AddDays(-1), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Single(result.BlogPosts);
        Assert.Empty(result.PullRequests);
        Assert.Equal(0, result.ActivityCounts![PlatformActivityGroups.PullRequests]);
    }

    [Fact]
    public async Task Codegardens_attended_need_no_link_and_say_how_the_member_took_part()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[ProfileActivityService.EventsGroup] =
        [
            Codegarden("Codegarden 2025", now.AddMonths(-6), "event:attended:online", "Online"),
            Codegarden("Codegarden 2024", now.AddMonths(-18), "event:attended:in_person", "In person"),
            // Should the platform ever send the same event twice, being there in person wins.
            Codegarden("Codegarden 2024", now.AddMonths(-18), "event:attended:online", "Online"),
        ];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Equal(new (string, string?)[]
        {
            ("Attended Codegarden 2025", "Online"),
            ("Attended Codegarden 2024", "In person"),
        }, result.EventsAttended.Select(c => (c.Title, c.Attendance)));
        // Counted with the events: only 2025 is in the last 12 months.
        Assert.Equal(1, result.ActivityCounts![PlatformActivityGroups.Meetups]);
        Assert.DoesNotContain(ProfileActivityService.EventsGroup, result.ActivityCounts);
    }

    [Fact]
    public async Task Every_event_attended_comes_from_the_events_group_and_only_Codegarden_is_marked_as_one()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[ProfileActivityService.EventsGroup] =
        [
            new PlatformActivity("dk", "event:attended:in_person", "event", "Umbraco DK Festival", null, "In person", null, now.AddDays(-20)),
            Codegarden("Codegarden 2026", now.AddMonths(-6), "event:attended:in_person", "In person"),
        ];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Equal("events", ProfileActivityService.EventsGroup);
        Assert.DoesNotContain("codegarden", client.RequestedGroups);
        Assert.Equal(new (string, string?, bool)[]
        {
            ("Attended Umbraco DK Festival", "In person", false),
            ("Attended Codegarden 2026", "In person", true),
        }, result.EventsAttended.Select(e => (e.Title, e.Attendance, e.IsCodegarden)));
        Assert.Equal(2, result.ActivityCounts![PlatformActivityGroups.Meetups]);
    }

    [Fact]
    public async Task Talks_at_Umbracos_events_need_no_link_and_count_with_the_events()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[ProfileActivityService.TalksGroup] =
        [
            Talk("t1", " Engineering Agentic Loops and Graphs ", now.AddMonths(-1), "Spoke at Umbraco DK Festival 2026"),
            Talk("t2", "An older talk", now.AddMonths(-18), " "),
            Talk("t3", "  ", now.AddMonths(-2), "Spoke at Codegarden 2026"),
        ];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Equal(new (string, string?, string?)[]
        {
            ("Engineering Agentic Loops and Graphs", "Spoke at Umbraco DK Festival 2026", "t1"),
            ("An older talk", null, "t2"),
        }, result.EventTalks.Select(t => (t.Title, t.SpokeAt, t.ActivityId)));
        // Counted with the events: only t1 is in the last 12 months (t3 has no title).
        Assert.Equal(1, result.ActivityCounts![PlatformActivityGroups.Meetups]);
        Assert.DoesNotContain(ProfileActivityService.TalksGroup, result.ActivityCounts);
    }

    [Fact]
    public async Task A_failing_talks_group_does_not_lose_the_rest_of_the_activity()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []), FailingGroups = [ProfileActivityService.TalksGroup] };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("A post", "https://blog.example/1", now.AddDays(-1), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Single(result.BlogPosts);
        Assert.Empty(result.EventTalks);
    }

    [Fact]
    public async Task A_failing_Codegarden_group_does_not_lose_the_rest_of_the_activity()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []), FailingGroups = [ProfileActivityService.EventsGroup] };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("A post", "https://blog.example/1", now.AddDays(-1), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Single(result.BlogPosts);
        Assert.Empty(result.EventsAttended);
        Assert.Equal(0, result.ActivityCounts![PlatformActivityGroups.Meetups]);
    }

    [Fact]
    public async Task Other_sections_still_need_a_link()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] =
            [new PlatformActivity("b1", "blog", "web", "No link", null, null, null, DateTimeOffset.UtcNow.AddDays(-1))];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Empty(result.BlogPosts);
    }

    [Theory]
    [InlineData("event:attended:in_person", "Online", "In person")]
    [InlineData("event:attended:online", null, "Online")]
    [InlineData("event:attended", " Online ", "Online")]
    [InlineData("event:attended", null, null)]
    public void How_the_member_took_part_in_a_Codegarden_comes_from_the_type_else_the_summary(string type, string? summary, string? expected) =>
        Assert.Equal(expected, ProfileActivityService.HowAttended(
            new PlatformActivity("c1", type, "codegarden", "Codegarden 2025", null, summary, null, DateTimeOffset.UtcNow)));

    private static PlatformActivity Talk(string id, string title, DateTimeOffset at, string summary) =>
        new(id, "event:spoke", "event", title, null, summary, null, at);

    private static PlatformActivity Codegarden(string title, DateTimeOffset at, string type, string summary) =>
        new(Guid.NewGuid().ToString(), type, "codegarden", title, null, summary, null, at);

    [Theory]
    [InlineData("https://github.com/umbraco/Umbraco-CMS/pull/123", "umbraco/Umbraco-CMS")]
    [InlineData("https://GitHub.com/umbraco-community/repo/issues/1", "umbraco-community/repo")]
    [InlineData("https://github.com/umbraco", null)]
    [InlineData("https://example.com/umbraco/Umbraco-CMS/pull/1", null)]
    [InlineData(null, null)]
    public void The_repository_comes_from_the_GitHub_address(string? url, string? expected) =>
        Assert.Equal(expected, ProfileActivityService.GitHubRepository(url));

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

        /// <summary>Everything the platform has of a group for the paged history, by group; the newest items when not set.</summary>
        public Dictionary<string, IReadOnlyList<PlatformActivity>> Older { get; } = new();

        /// <summary>After this many page requests, the next ones fail; null for never.</summary>
        public int? OlderPagesFailAfter { get; set; }
        public List<(string Group, DateOnly To, int Limit, string? Cursor)> PageRequests { get; } = [];

        /// <summary>Pages through the group's items on or before <paramref name="to"/>, newest first; the cursor is the next item's index.</summary>
        public Task<PlatformActivityPage> GetActivitiesPageAsync(string platformProfileId, string group, DateOnly to, int limit, string? cursor, CancellationToken cancellationToken = default)
        {
            lock (PageRequests)
            {
                PageRequests.Add((group, to, limit, cursor));
            }

            if (PageRequests.Count > OlderPagesFailAfter)
            {
                throw new HttpRequestException("simulated");
            }

            var items = (Older.TryGetValue(group, out var older) ? older : Activities.TryGetValue(group, out var newest) ? newest : [])
                .Where(a => DateOnly.FromDateTime(a.OccurredAt.UtcDateTime) <= to)
                .OrderByDescending(a => a.OccurredAt)
                .ToList();
            var start = cursor == null ? 0 : int.Parse(cursor, System.Globalization.CultureInfo.InvariantCulture);
            var page = items.Skip(start).Take(limit).ToList();
            var next = start + page.Count;
            return Task.FromResult(new PlatformActivityPage(
                page, next < items.Count ? next.ToString(System.Globalization.CultureInfo.InvariantCulture) : null, next < items.Count));
        }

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

    [Fact]
    public async Task UProfiles_come_from_the_lookup_and_are_not_counted_as_blog_posts()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new FakeSyncClient
        {
            Profile = new PlatformProfile("p1", [])
            {
                UProfiles =
                [
                    new PlatformUProfile("uProfile March 2024 - Ada", "https://umbraco.com/blog/uprofile-march-2024-ada/", now.AddYears(-2)),
                    new PlatformUProfile("uProfile September 2025 - Ada", "https://umbraco.com/blog/uprofile-september-2025-ada/", now.AddMonths(-3)),
                    // The same article twice (another trailing slash and case) is listed once.
                    new PlatformUProfile("uProfile September 2025 - Ada", "https://Umbraco.com/blog/uprofile-september-2025-ada", now.AddMonths(-3)),
                    new PlatformUProfile("Not a web address", "mailto:someone@example.com", now),
                ],
            },
        };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("A post", "https://blog.example/1", now.AddDays(-1), "blog")];

        var result = await CreateService(client).EnrichAsync(Profile);

        Assert.Equal(new[] { "uProfile September 2025 - Ada", "uProfile March 2024 - Ada" }, result.UProfiles.Select(u => u.Title));
        Assert.Equal(ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-september-2025-ada/"), result.UProfiles[0].ActivityId);
        Assert.Single(result.BlogPosts);
        Assert.Equal(1, result.ActivityCounts![PlatformActivityGroups.Blog]);
    }
}
