using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Mvp.Models;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Controllers;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// Runs the display choices end to end: saved through the API into the real store, then read back
/// through the profile provider and applied to the member's activity as the profile page does.
/// </summary>
public class ProfileDisplayApiControllerTests : IDisposable
{
    private const string Handle = "octocat";

    // Address literals need no DNS lookup, so reading the display (which looks for preview cards) never touches the network.
    private const string Host = "https://93.184.216.34";

    private static readonly DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly MemberProfileDataProvider _provider;
    private readonly Guid _memberKey = Guid.NewGuid();
    private readonly InMemoryMediaFileSystem _media = new();

    // What the members' pages answer when their preview card is looked for: nothing, unless a test says otherwise.
    private Func<HttpRequestMessage, HttpResponseMessage> _respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    // The member's latest activity as the external content platform returns it, per section.
    private readonly Dictionary<string, IReadOnlyList<PlatformActivity>> _activity = new()
    {
        [PlatformActivityGroups.Blog] = [At("b1", "First post"), At("b2", "Second post")],
        [PlatformActivityGroups.Videos] = [At("v1", "A video")],
        [PlatformActivityGroups.Packages] = [At("p1", "A package")],
    };

    // Everything the platform has of a group for the paged history, newest first, per group.
    private readonly Dictionary<string, IReadOnlyList<PlatformActivity>> _older = new();

    // The activity caches, shared by the activity services a test makes once it fetched a full history, as on a server.
    private AppCaches? _sharedActivityCaches;

    public ProfileDisplayApiControllerTests()
    {
        _store = new MemberProfileStore(_database);
        _provider = new MemberProfileDataProvider(
            _store,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<Umbraco.Cms.Core.Media.IImageUrlGenerator>()),
            TestImageProxy.Create());
    }

    public void Dispose() => _database.Dispose();

    private async Task CreateProfileAsync(bool completeOnboarding = true)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        await _store.GetOrStartOnboardingAsync(_memberKey, Handle, "The Octocat");
        if (completeOnboarding)
        {
            await _store.CompleteOnboardingAsync(_memberKey);
        }
    }

    private ProfileDisplayApiController CreateController(bool signedIn = true, bool inEarlyAccess = true)
    {
        var member = signedIn ? new MemberIdentityUser { Key = _memberKey, UserName = Handle } : null;
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(signedIn);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        if (member != null)
        {
            memberManager
                .Setup(m => m.GetRolesAsync(member))
                .ReturnsAsync(new List<string> { inEarlyAccess ? ProfileAccessService.EarlyAccessGroupName : "Community Members" });
        }

        var accessService = new ProfileAccessService(memberManager.Object, _provider, NullLogger<ProfileAccessService>.Instance);
        return new ProfileDisplayApiController(memberManager.Object, _store, accessService, _provider, CreateActivityService(), CreatePreviewService(), TestImageResizer.Unchanged());
    }

    private ProfileTimelinePreviewService CreatePreviewService()
    {
        var client = new LinkPreviewHttpClient(new HttpClient(new ProfileTimelineImageStoreTests.StubHandler(request => _respond(request))));
        var caches = new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));
        return new ProfileTimelinePreviewService(
            new LinkPreviewService(client, NullLogger<LinkPreviewService>.Instance),
            new ProfileTimelinePreviewStore(_database),
            new ProfileTimelineImageStore(_media.FileSystem, client, caches, NullLogger<ProfileTimelineImageStore>.Instance),
            caches,
            NullLogger<ProfileTimelinePreviewService>.Instance);
    }

    private static PlatformActivity At(string id, string title) => new(id, "x:y", "web", title, $"{Host}/{id}", null, null, Now);

    private ProfileActivityService CreateActivityService()
    {
        IReadOnlyList<PlatformActivity> Items(string group) => _activity.GetValueOrDefault(group) ?? [];

        var syncClient = new Mock<IProfileSyncClient>();
        syncClient
            .Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformProfile("platform-1", []));
        syncClient
            .Setup(c => c.GetActivitiesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string group, int _, CancellationToken _) => Items(group));
        syncClient
            .Setup(c => c.GetActivitiesPageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string group, DateOnly to, int _, string? _, CancellationToken _) => new PlatformActivityPage(
                (_older.GetValueOrDefault(group) ?? []).Where(a => DateOnly.FromDateTime(a.OccurredAt.UtcDateTime) <= to).ToList(), null, false));

        return new ProfileActivityService(
            syncClient.Object,
            new ProfileActivityEntryService(
                new MemberActivityEntryStore(_database),
                syncClient.Object,
                new ProfileActivityImageStore(new InMemoryMediaFileSystem().FileSystem, NullLogger<ProfileActivityImageStore>.Instance),
                new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
                NullLogger<ProfileActivityEntryService>.Instance),
            new ProfileMatchStore(_database),
            Mock.Of<IMvpDataService>(m => m.GetAll() == Array.Empty<MvpYear>()),
            _sharedActivityCaches ?? new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            Mock.Of<IOptionsMonitor<ProfileActivityOptions>>(o => o.CurrentValue == new ProfileActivityOptions()),
            NullLogger<ProfileActivityService>.Instance);
    }

    /// <summary>The member's profile as a visitor sees it once the choices are applied.</summary>
    private async Task<CommunityProfile> PublicProfileAsync()
    {
        var profile = await _provider.GetProfileAsync(Handle, includeHidden: true);
        return ProfileDisplay.Apply(await CreateActivityService().EnrichAsync(profile!));
    }

    private static UpdateProfileDisplayRequest Choices(
        IReadOnlyList<string>? hiddenSections = null,
        IReadOnlyList<string>? hiddenItemIds = null,
        IReadOnlyList<UpdateProfilePinRequest>? pins = null) =>
        new(hiddenSections ?? [], hiddenItemIds ?? [], pins ?? []);

    private static ProfileDisplayChoicesResponse Saved(IActionResult result) =>
        Assert.IsType<ProfileDisplayChoicesResponse>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task A_new_profile_shows_everything()
    {
        await CreateProfileAsync();

        var profile = await PublicProfileAsync();

        Assert.Equal(2, profile.BlogPosts.Count());
        Assert.Single(profile.Videos);
        Assert.Single(profile.Packages);
        Assert.Empty(profile.FeaturedItems);
    }

    [Fact]
    public async Task A_hidden_item_is_left_out_of_the_profile()
    {
        await CreateProfileAsync();

        var saved = Saved(await CreateController().Update(Choices(hiddenItemIds: ["b1"]), default));

        Assert.Equal(new[] { "b1" }, saved.HiddenItemIds);
        Assert.Equal(new[] { "Second post" }, (await PublicProfileAsync()).BlogPosts.Select(p => p.Title));
    }

    [Fact]
    public async Task A_hidden_item_shows_again_once_it_is_no_longer_hidden()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        await controller.Update(Choices(hiddenItemIds: ["b1", "v1"]), default);

        var saved = Saved(await controller.Update(Choices(hiddenItemIds: ["v1"]), default));

        Assert.Equal(new[] { "v1" }, saved.HiddenItemIds);
        var profile = await PublicProfileAsync();
        Assert.Equal(new[] { "First post", "Second post" }, profile.BlogPosts.Select(p => p.Title));
        Assert.Empty(profile.Videos);
    }

    [Fact]
    public async Task A_switched_off_section_is_left_out_and_shows_again_when_switched_on()
    {
        await CreateProfileAsync();
        var controller = CreateController();

        await controller.Update(Choices(hiddenSections: [PlatformActivityGroups.Blog]), default);
        Assert.Empty((await PublicProfileAsync()).BlogPosts);

        await controller.Update(Choices(), default);
        Assert.Equal(2, (await PublicProfileAsync()).BlogPosts.Count());
    }

    [Fact]
    public async Task Pinned_items_are_featured_with_their_reason()
    {
        await CreateProfileAsync();

        var saved = Saved(await CreateController().Update(
            Choices(pins: [new UpdateProfilePinRequest("v1", "My first talk recording"), new UpdateProfilePinRequest("b2", null)]),
            default));

        Assert.Equal(new[] { new ProfilePinResponse("v1", "My first talk recording", "A video"), new ProfilePinResponse("b2", null, "Second post") }, saved.Pins);
        var featured = (await PublicProfileAsync()).FeaturedItems;
        Assert.Equal(new[] { ("v1", "A video", "My first talk recording"), ("b2", "Second post", null) }, featured.Select(i => (i.ActivityId, i.Title, i.Reason)));
    }

    [Fact]
    public async Task Pinned_items_can_be_reordered()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        await controller.Update(Choices(pins:
        [
            new UpdateProfilePinRequest("b1", "One"),
            new UpdateProfilePinRequest("v1", "Two"),
            new UpdateProfilePinRequest("p1", "Three"),
        ]), default);

        var saved = Saved(await controller.Update(Choices(pins:
        [
            new UpdateProfilePinRequest("p1", "Three"),
            new UpdateProfilePinRequest("b1", "One"),
            new UpdateProfilePinRequest("v1", "Two"),
        ]), default));

        Assert.Equal(new[] { "p1", "b1", "v1" }, saved.Pins.Select(p => p.Id));
        Assert.Equal(new[] { "p1", "b1", "v1" }, (await PublicProfileAsync()).FeaturedItems.Select(i => i.ActivityId));
    }

    [Fact]
    public async Task An_item_is_unpinned_by_leaving_it_out()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        await controller.Update(Choices(pins: [new UpdateProfilePinRequest("b1", null), new UpdateProfilePinRequest("v1", null)]), default);

        await controller.Update(Choices(pins: [new UpdateProfilePinRequest("v1", null)]), default);

        Assert.Equal(new[] { "v1" }, (await PublicProfileAsync()).FeaturedItems.Select(i => i.ActivityId));
    }

    [Fact]
    public async Task A_copy_of_a_pinned_item_is_kept_with_its_pin()
    {
        await CreateProfileAsync();

        await CreateController().Update(Choices(pins: [new UpdateProfilePinRequest("b2", "Proud")]), default);

        var pin = Assert.Single((await _store.GetByMemberKeyAsync(_memberKey))!.PinnedItems);
        Assert.Equivalent(new
        {
            ActivityId = "b2",
            Reason = "Proud",
            Group = PlatformActivityGroups.Blog,
            Title = "Second post",
            Url = $"{Host}/b2",
            DateUtc = Now.UtcDateTime,
            Source = "web",
        }, pin);
    }

    [Fact]
    public async Task A_pinned_item_stays_featured_once_it_is_no_longer_in_the_latest_activity()
    {
        await CreateProfileAsync();
        await CreateController().Update(Choices(pins: [new UpdateProfilePinRequest("b1", "Proud"), new UpdateProfilePinRequest("v1", null)]), default);

        _activity[PlatformActivityGroups.Blog] = [At("b3", "Newer post"), At("b2", "Second post")];

        var profile = await PublicProfileAsync();
        Assert.Equal(new[] { "Newer post", "Second post" }, profile.BlogPosts.Select(p => p.Title));
        Assert.Equal(new (string, string, string?, string?)[]
        {
            ("b1", "First post", $"{Host}/b1", "Proud"),
            ("v1", "A video", $"{Host}/v1", null),
        }, profile.FeaturedItems.Select(i => (i.ActivityId, i.Title, i.Url, i.Reason)));
    }

    [Fact]
    public async Task A_pinned_item_no_longer_in_the_latest_activity_keeps_its_copy_when_the_choices_are_saved_again()
    {
        await CreateProfileAsync();
        await CreateController().Update(Choices(pins: [new UpdateProfilePinRequest("b1", null), new UpdateProfilePinRequest("v1", null)]), default);
        _activity[PlatformActivityGroups.Blog] = [At("b2", "Second post")];

        var saved = Saved(await CreateController().Update(
            Choices(pins: [new UpdateProfilePinRequest("v1", null), new UpdateProfilePinRequest("b1", "Still proud")]),
            default));

        Assert.Equal(new[] { new ProfilePinResponse("v1", null, "A video"), new ProfilePinResponse("b1", "Still proud", "First post") }, saved.Pins);
        Assert.Equal(new[] { ("A video", null), ("First post", "Still proud") }, (await PublicProfileAsync()).FeaturedItems.Select(i => (i.Title, i.Reason)));
    }

    [Fact]
    public async Task The_latest_activity_is_preferred_over_the_copy_kept_with_the_pin()
    {
        await CreateProfileAsync();
        await CreateController().Update(Choices(pins: [new UpdateProfilePinRequest("b1", null)]), default);

        _activity[PlatformActivityGroups.Blog] = [At("b1", "First post, renamed")];

        Assert.Equal("First post, renamed", Assert.Single((await PublicProfileAsync()).FeaturedItems).Title);
    }

    [Fact]
    public async Task Pinning_an_item_that_is_not_in_the_activity_is_rejected()
    {
        await CreateProfileAsync();

        var result = await CreateController().Update(Choices(pins: [new UpdateProfilePinRequest("unknown", null)]), default);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty((await _store.GetByMemberKeyAsync(_memberKey))!.PinnedItems);
    }

    [Fact]
    public async Task Reading_includes_pinned_items_that_are_no_longer_in_the_latest_activity()
    {
        await CreateProfileAsync();
        await CreateController().Update(Choices(pins: [new UpdateProfilePinRequest("b1", "Proud")]), default);
        _activity[PlatformActivityGroups.Blog] = [At("b2", "Second post")];

        var response = Assert.IsType<ProfileDisplayResponse>(Assert.IsType<OkObjectResult>(await CreateController().Get(default)).Value);

        Assert.Equal(new[] { "b2" }, response.Sections.Single(s => s.Key == PlatformActivityGroups.Blog).Items.Select(i => i.Id));
        Assert.Equal(new[] { new ProfilePinResponse("b1", "Proud", "First post") }, response.Choices.Pins);
    }

    [Fact]
    public async Task A_fourth_pin_is_rejected_and_nothing_is_saved()
    {
        await CreateProfileAsync();
        var pins = Enumerable.Range(1, ProfileDisplay.MaxPinnedItems + 1).Select(i => new UpdateProfilePinRequest($"a{i}", null)).ToList();

        var result = await CreateController().Update(Choices(pins: pins), default);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty((await _store.GetByMemberKeyAsync(_memberKey))!.PinnedItems);
    }

    [Fact]
    public async Task A_reason_over_the_limit_is_rejected()
    {
        await CreateProfileAsync();

        var result = await CreateController().Update(
            Choices(pins: [new UpdateProfilePinRequest("b1", new string('a', ProfileDisplay.MaxPinReasonLength + 1))]),
            default);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Saving_when_signed_out_is_unauthorized()
    {
        await CreateProfileAsync();

        var result = await CreateController(signedIn: false).Update(Choices(hiddenItemIds: ["b1"]), default);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Members_outside_early_access_cannot_save_choices()
    {
        await CreateProfileAsync();

        var result = await CreateController(inEarlyAccess: false).Update(Choices(hiddenItemIds: ["b1"]), default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Empty((await _store.GetByMemberKeyAsync(_memberKey))!.HiddenActivityIds);
    }

    [Fact]
    public async Task Members_outside_early_access_cannot_read_choices()
    {
        await CreateProfileAsync();

        var result = await CreateController(inEarlyAccess: false).Get(default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Saving_without_a_profile_is_rejected()
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var result = await CreateController().Update(Choices(hiddenItemIds: ["b1"]), default);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Reading_lists_every_section_with_hidden_items_included_and_the_stored_choices()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        await controller.Update(Choices(hiddenSections: [PlatformActivityGroups.Videos], hiddenItemIds: ["b1"], pins: [new UpdateProfilePinRequest("p1", "Proud")]), default);

        var response = Assert.IsType<ProfileDisplayResponse>(Assert.IsType<OkObjectResult>(await controller.Get(default)).Value);

        Assert.Equal(PlatformActivityGroups.All, response.Sections.Select(s => s.Key));
        Assert.Equal(new[] { "b1", "b2" }, response.Sections.Single(s => s.Key == PlatformActivityGroups.Blog).Items.Select(i => i.Id));
        Assert.Single(response.Sections.Single(s => s.Key == PlatformActivityGroups.Videos).Items);
        Assert.Equal(new[] { PlatformActivityGroups.Videos }, response.Choices.HiddenSections);
        Assert.Equal(new[] { "b1" }, response.Choices.HiddenItemIds);
        Assert.Equal(new[] { new ProfilePinResponse("p1", "Proud", "A package") }, response.Choices.Pins);
    }

    /// <summary>
    /// Ten videos (as many as the profile asks for, so it may not hold them all), long before the 12-month window, and
    /// three older ones on the platform, already fetched into the full history.
    /// </summary>
    private async Task VideosWithOlderOnesAsync()
    {
        var newest = new DateTimeOffset(2024, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var videos = Enumerable.Range(0, 10).Select(i => At($"v{i}", $"Video {i}") with { OccurredAt = newest.AddDays(-i) }).ToList();
        _activity[PlatformActivityGroups.Videos] = videos;
        _older[PlatformActivityGroups.Videos] =
        [
            .. videos,
            At("o1", "Old video 1") with { OccurredAt = newest.AddYears(-2) },
            At("o2", "Old video 2") with { OccurredAt = newest.AddYears(-3) },
        ];
        _sharedActivityCaches = new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));
        await CreateActivityService().FillHistoryAsync(Handle, new HashSet<string> { PlatformActivityGroups.Videos }, CancellationToken.None);
    }

    [Fact]
    public async Task Older_items_from_the_full_history_are_listed_and_can_be_hidden_and_pinned()
    {
        await CreateProfileAsync();
        await VideosWithOlderOnesAsync();
        var controller = CreateController();

        var read = Assert.IsType<ProfileDisplayResponse>(Assert.IsType<OkObjectResult>(await controller.Get(default)).Value);
        var videos = read.Sections.Single(s => s.Key == PlatformActivityGroups.Videos).Items;
        Assert.Equal(12, videos.Count);
        Assert.Equal(new[] { "o1", "o2" }, videos.TakeLast(2).Select(i => i.Id));
        Assert.False(read.IsLoadingOlderActivity);

        var saved = Saved(await controller.Update(Choices(hiddenItemIds: ["o1"], pins: [new UpdateProfilePinRequest("o2", "My first talk")]), default));

        Assert.Equal(new[] { "o1" }, saved.HiddenItemIds);
        Assert.Equal(new[] { new ProfilePinResponse("o2", "My first talk", "Old video 2") }, saved.Pins);
    }

    [Fact]
    public async Task Pinning_an_item_that_is_in_no_part_of_the_history_is_rejected()
    {
        await CreateProfileAsync();
        await VideosWithOlderOnesAsync();

        var result = await CreateController().Update(Choices(pins: [new UpdateProfilePinRequest("not-mine", null)]), default);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Reading_before_onboarding_is_complete_is_rejected()
    {
        await CreateProfileAsync(completeOnboarding: false);

        var result = await CreateController().Get(default);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task The_migration_keeps_existing_profiles_choices()
    {
        await using (var context = _database.CreateDbContext())
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync("20261109131255_AddMemberActivityEntries");

            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO MemberProfiles (MemberKey, GitHubHandle, DisplayName, OnboardingStatus, IsProfileVisible, HiddenSections, HiddenActivityIds, CreatedUtc, UpdatedUtc) " +
                "VALUES ({0}, {1}, {2}, {3}, 1, '[]', '[\"b1\"]', {4}, {5})",
                _memberKey, Handle, "The Octocat", (int)OnboardingStatus.Completed, DateTime.UtcNow, DateTime.UtcNow);

            await context.Database.MigrateAsync();
        }

        var entity = await _store.GetByMemberKeyAsync(_memberKey);
        Assert.Equal(new[] { "b1" }, entity!.HiddenActivityIds);
        Assert.Equal(new[] { "b1" }, ProfileDisplay.StoredChoices(entity).HiddenActivityIds);
    }

    private async Task<ProfileDisplayResponse> ReadAsync() =>
        Assert.IsType<ProfileDisplayResponse>(Assert.IsType<OkObjectResult>(await CreateController().Get(default)).Value);

    // Pages offer a share picture at /share-{page}.png.
    private static HttpResponseMessage SiteWithPictures(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        return path.EndsWith(".png", StringComparison.Ordinal)
            ? ProfileTimelineImageStoreTests.Image(ProfileTimelineImageStoreTests.Png)
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $"""<html><head><meta property="og:image" content="/share-{path.Trim('/')}.png"><meta property="og:description" content="What the page says"></head></html>""",
                    Encoding.UTF8,
                    "text/html"),
            };
    }

    [Fact]
    public async Task Reading_gives_each_item_what_the_timeline_draws_for_it_in_timeline_order()
    {
        await CreateProfileAsync();

        var response = await ReadAsync();

        var blog = response.Sections.Single(s => s.Key == PlatformActivityGroups.Blog).Items;
        Assert.Equal(new[] { "b1", "b2" }, blog.Select(i => i.Id));
        Assert.Equivalent(new
        {
            Title = "First post",
            Group = PlatformActivityGroups.Blog,
            IconKey = "blog",
            Url = $"{Host}/b1",
            Meta = "web",
            IsRoutineRelease = false,
            MonthKey = "2026-11",
            MonthLabel = "Nov 2026",
        }, blog[0]);

        var video = response.Sections.Single(s => s.Key == PlatformActivityGroups.Videos).Items.Single();
        Assert.Equal("video", video.IconKey);

        // One timeline across the sections: same date, so in the timeline's section order.
        var all = response.Sections.SelectMany(s => s.Items).OrderBy(i => i.Order).Select(i => i.Id).ToList();
        Assert.Equal(4, all.Count());
        Assert.Equal(new[] { "b1", "b2", "v1" }, all.Take(3));
        var orders = response.Sections.SelectMany(s => s.Items).Select(i => i.Order).ToList();
        Assert.Equal(orders.Count, orders.Distinct().Count());
    }

    [Fact]
    public async Task Reading_gives_hidden_items_their_timeline_details_too()
    {
        await CreateProfileAsync();
        await CreateController().Update(Choices(hiddenSections: [PlatformActivityGroups.Videos], hiddenItemIds: ["b1"]), default);

        var response = await ReadAsync();

        Assert.Equal("blog", response.Sections.Single(s => s.Key == PlatformActivityGroups.Blog).Items.First(i => i.Id == "b1").IconKey);
        Assert.Equal("Nov 2026", response.Sections.Single(s => s.Key == PlatformActivityGroups.Videos).Items.Single().MonthLabel);
    }

    [Fact]
    public async Task Reading_gives_items_their_preview_card()
    {
        await CreateProfileAsync();
        _respond = SiteWithPictures;

        var response = await ReadAsync();

        var blog = response.Sections.Single(s => s.Key == PlatformActivityGroups.Blog).Items;
        Assert.NotEmpty(blog);
        Assert.All(blog, i => Assert.NotNull(i.Card));
        Assert.Equal("First post", blog[0].Card!.Title);
        Assert.Equal("What the page says", blog[0].Card!.Description);
        var imageUrl = blog[0].Card!.ImageUrl;
        Assert.NotNull(imageUrl);
        Assert.False(imageUrl.StartsWith(Host, StringComparison.Ordinal), "only our stored copy of a picture is ever shown");
    }

    [Fact]
    public async Task Reading_does_outside_work_for_no_more_entries_than_a_profile_render_may()
    {
        await CreateProfileAsync();
        // More entries than one render may fetch for, yet fewer than a section holds (ProfileActivityOptions.ItemsPerSection).
        const int count = ProfileTimelinePreviewService.MaxFetchesPerRender + 3;
        _activity[PlatformActivityGroups.Blog] = Enumerable.Range(1, count)
            .Select(i => At($"b{i}", $"Post {i}"))
            .ToList();
        var pages = 0;
        _respond = request =>
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith(".png", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref pages);
            }

            return SiteWithPictures(request);
        };

        var response = await ReadAsync();

        Assert.True(pages <= ProfileTimelinePreviewService.MaxFetchesPerRender, $"Expected at most {ProfileTimelinePreviewService.MaxFetchesPerRender} pages, but fetched {pages}.");
        Assert.Equal(count, response.Sections.Single(s => s.Key == PlatformActivityGroups.Blog).Items.Count());
    }

    private ProfileHighlightsApiController CreateHighlightsController(bool inEarlyAccess = true)
    {
        var member = new MemberIdentityUser { Key = _memberKey, UserName = Handle };
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(true);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        memberManager
            .Setup(m => m.GetRolesAsync(member))
            .ReturnsAsync(new List<string> { inEarlyAccess ? ProfileAccessService.EarlyAccessGroupName : "Community Members" });

        var accessService = new ProfileAccessService(memberManager.Object, _provider, NullLogger<ProfileAccessService>.Instance);
        return new ProfileHighlightsApiController(memberManager.Object, _store, accessService);
    }

    /// <summary>The activity ids the profile's timeline shows with no type picked (its highlights), as the profile page builds it.</summary>
    private async Task<IEnumerable<string?>> PublicHighlightsAsync()
    {
        var profile = await PublicProfileAsync();
        var entries = ProfileTimeline.Entries(profile);
        var types = ProfileTimeline.Types(entries);
        return ProfileTimeline.Paginate(entries, null, types.Count > 1, null, profile.HighlightChoices).Entries.Select(e => e.ActivityId);
    }

    private static ProfileHighlightsResponse SavedHighlights(IActionResult result) =>
        Assert.IsType<ProfileHighlightsResponse>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task The_highlights_follow_the_default_rule_until_the_member_chooses()
    {
        await CreateProfileAsync();

        // The package here is a routine release, which the default highlights leave out.
        Assert.Equal(new[] { "b1", "b2", "v1" }.Order(), (await PublicHighlightsAsync()).Order());
    }

    [Fact]
    public async Task Chosen_sections_make_up_the_highlights()
    {
        await CreateProfileAsync();

        var saved = SavedHighlights(await CreateHighlightsController().Update(
            new UpdateProfileHighlightsRequest([PlatformActivityGroups.Packages, "BLOG"], []), default));

        Assert.Equal(new[] { PlatformActivityGroups.Blog, PlatformActivityGroups.Packages }, saved.Sections);
        Assert.Equal(ProfileHighlights.DefaultSections, saved.DefaultSections);
        // Ticking Packages brings in every release, routine ones too.
        Assert.Equal(new[] { "b1", "b2", "p1" }.Order(), (await PublicHighlightsAsync()).Order());
    }

    [Fact]
    public async Task A_single_item_can_be_added_to_the_default_highlights_and_reset_takes_the_sections_back_to_the_default()
    {
        await CreateProfileAsync();
        var controller = CreateHighlightsController();
        await controller.Update(new UpdateProfileHighlightsRequest([PlatformActivityGroups.Videos], []), default);

        var saved = SavedHighlights(await controller.Update(new UpdateProfileHighlightsRequest(null, ["p1"]), default));

        Assert.Null(saved.Sections);
        Assert.Equal(new[] { "p1" }, saved.ItemIds);
        Assert.Equal(new[] { "b1", "b2", "v1", "p1" }.Order(), (await PublicHighlightsAsync()).Order());
    }

    [Fact]
    public async Task A_highlighted_item_that_is_hidden_stays_hidden()
    {
        await CreateProfileAsync();
        await CreateHighlightsController().Update(new UpdateProfileHighlightsRequest(null, ["p1", "b1"]), default);

        await CreateController().Update(Choices(hiddenItemIds: ["p1"]), default);

        Assert.Equal(new[] { "b1", "b2", "v1" }.Order(), (await PublicHighlightsAsync()).Order());
    }

    [Fact]
    public async Task Saving_the_display_choices_keeps_the_highlight_choices()
    {
        await CreateProfileAsync();
        await CreateHighlightsController().Update(new UpdateProfileHighlightsRequest([PlatformActivityGroups.Blog], ["v1"]), default);

        await CreateController().Update(Choices(hiddenItemIds: ["b2"]), default);

        var response = Assert.IsType<ProfileDisplayResponse>(Assert.IsType<OkObjectResult>(await CreateController().Get(default)).Value);
        Assert.Equal(new[] { PlatformActivityGroups.Blog }, response.Highlights!.Sections);
        Assert.Equal(new[] { "v1" }, response.Highlights.ItemIds);
        Assert.False(response.Sections.Single(s => s.Key == PlatformActivityGroups.Packages).Items.Single().IsHighlightRelease);
        Assert.Equal(new[] { "b1", "v1" }.Order(), (await PublicHighlightsAsync()).Order());
    }

    [Fact]
    public async Task An_unknown_highlight_section_is_rejected_and_nothing_is_saved()
    {
        await CreateProfileAsync();

        var result = await CreateHighlightsController().Update(new UpdateProfileHighlightsRequest(["talks"], []), default);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null((await _store.GetByMemberKeyAsync(_memberKey))!.HighlightSections);
    }

    [Fact]
    public async Task Members_outside_early_access_cannot_choose_their_highlights()
    {
        await CreateProfileAsync();

        var result = await CreateHighlightsController(inEarlyAccess: false).Update(new UpdateProfileHighlightsRequest([], []), default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Choosing_highlights_before_onboarding_is_complete_is_rejected()
    {
        await CreateProfileAsync(completeOnboarding: false);

        var result = await CreateHighlightsController().Update(new UpdateProfileHighlightsRequest([], []), default);

        Assert.IsType<BadRequestObjectResult>(result);
    }
}
