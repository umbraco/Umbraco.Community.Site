using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// Activity added by hand, end to end: added and edited through the member API into the real store (on the profile at
/// once), removed or restored through the activity entry service as a moderator would, and read back through the profile
/// provider and activity service as the profile page does.
/// </summary>
public class ProfileActivityEntryTests : IDisposable
{
    private const string Handle = "octocat";
    private const string Link = "https://example.dev/my-post";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly MemberProfileDataProvider _provider;
    private readonly Mock<IProfileSyncClient> _syncClient = new();
    private readonly ProfileActivityEntryService _activityEntryService;
    private readonly Guid _memberKey = Guid.NewGuid();
    private readonly InMemoryMediaFileSystem _media = new();
    private readonly ProfileActivityImageStore _images;

    public ProfileActivityEntryTests()
    {
        _images = new ProfileActivityImageStore(_media.FileSystem, NullLogger<ProfileActivityImageStore>.Instance);
        _store = new MemberProfileStore(_database);
        _provider = new MemberProfileDataProvider(
            _store,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<Umbraco.Cms.Core.Media.IImageUrlGenerator>()),
            TestImageProxy.Create());
        _activityEntryService = new ProfileActivityEntryService(
            new MemberActivityEntryStore(_database),
            _syncClient.Object,
            _images,
            Caches(),
            NullLogger<ProfileActivityEntryService>.Instance);

        using var context = _database.CreateDbContext();
        context.Database.Migrate();
    }

    public void Dispose() => _database.Dispose();

    private static AppCaches Caches() => new(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));

    private async Task CreateProfileAsync()
    {
        await _store.GetOrStartOnboardingAsync(_memberKey, Handle, "The Octocat");
        await _store.CompleteOnboardingAsync(_memberKey);
    }

    private ProfileActivityEntryApiController CreateController(bool inEarlyAccess = true)
    {
        var member = new MemberIdentityUser { Key = _memberKey, UserName = Handle };
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(true);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        memberManager
            .Setup(m => m.GetRolesAsync(member))
            .ReturnsAsync(new List<string> { inEarlyAccess ? ProfileAccessService.EarlyAccessGroupName : "Community Members" });

        var access = new ProfileAccessService(memberManager.Object, _provider, NullLogger<ProfileAccessService>.Instance);
        return new ProfileActivityEntryApiController(
            memberManager.Object, _store, access, _activityEntryService, _images, ProfileActivityLinkLookupTests.Create(_database, _media), TestImageResizer.Unchanged());
    }

    private ProfileActivityService CreateActivityService() =>
        new(
            _syncClient.Object,
            _activityEntryService,
            new ProfileMatchStore(_database),
            Mock.Of<IMvpDataService>(m => m.GetAll() == Array.Empty<MvpYear>()),
            Caches(),
            Mock.Of<IOptionsMonitor<ProfileActivityOptions>>(o => o.CurrentValue == new ProfileActivityOptions()),
            NullLogger<ProfileActivityService>.Instance);

    private async Task<CommunityProfile> ProfileAsync()
    {
        var profile = await _provider.GetProfileAsync(Handle, includeHidden: true);
        return await CreateActivityService().EnrichAsync(profile!);
    }

    private static AddActivityEntryRequest Entry(string url = Link, string kind = "blog") =>
        new(kind, "My post", url, new DateOnly(2026, 10, 1), "About a thing.");

    /// <summary>The entry as the account page posts it, with an optional picture.</summary>
    private static AddActivityEntryForm Form(AddActivityEntryRequest request, IFormFile? image = null) =>
        new()
        {
            Kind = request.Kind,
            Title = request.Title,
            Url = request.Url,
            Date = request.Date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Description = request.Description,
            Image = image,
        };

    private static MemberActivityEntryResponse Added(IActionResult result) =>
        Assert.IsType<MemberActivityEntryResponse>(Assert.IsType<OkObjectResult>(result).Value);

    private static string? Error(IActionResult result) =>
        ((ObjectResult)result).Value!.GetType().GetProperty("error")!.GetValue(((ObjectResult)result).Value) as string;

    private async Task<IReadOnlyList<MemberActivityEntryResponse>> MineAsync(ProfileActivityEntryApiController controller) =>
        Assert.IsAssignableFrom<IReadOnlyList<MemberActivityEntryResponse>>(Assert.IsType<OkObjectResult>(await controller.Get()).Value);

    /// <summary>An entry added while entries were still checked first, and never decided: stored as waiting.</summary>
    private async Task<int> AddLegacyWaitingEntryAsync(string url = Link)
    {
        var profile = await _store.GetByMemberKeyAsync(_memberKey);
        await using var context = _database.CreateDbContext();
        var entity = new MemberActivityEntryEntity
        {
            MemberProfileId = profile!.Id,
            Kind = "blog",
            Title = "Old post",
            Url = url,
            DateUtc = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            State = ActivityEntryState.Pending,
            CreatedUtc = DateTime.UtcNow.AddDays(-30),
        };
        context.MemberActivityEntries.Add(entity);
        await context.SaveChangesAsync();
        return entity.Id;
    }

    private static UpdateActivityEntryForm EditForm(AddActivityEntryRequest request, bool removeImage = false) =>
        new()
        {
            Kind = request.Kind,
            Title = request.Title,
            Url = request.Url,
            Date = request.Date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Description = request.Description,
            RemoveImage = removeImage,
        };

    // ---- rules ----

    [Fact]
    public void A_complete_entry_is_normalised()
    {
        var request = new AddActivityEntryRequest(" BLOG ", "  My post ", " https://example.dev/a ", new DateOnly(2026, 10, 1), "  ");

        Assert.True(ProfileActivityEntry.TryNormalize(request, new DateOnly(2026, 11, 9), out var normalized, out _));

        Assert.Equal(new AddActivityEntryRequest("blog", "My post", "https://example.dev/a", new DateOnly(2026, 10, 1), null), normalized);
    }

    [Theory]
    [InlineData("poem", "T", "https://example.dev/a", "2026-10-01")]
    [InlineData("blog", " ", "https://example.dev/a", "2026-10-01")]
    [InlineData("blog", "T", "http://example.dev/a", "2026-10-01")]
    [InlineData("blog", "T", "https://user:pw@example.dev/a", "2026-10-01")]
    [InlineData("blog", "T", "javascript:alert(1)", "2026-10-01")]
    [InlineData("blog", "T", "https://example.dev/a", "2026-11-10")]
    [InlineData("blog", "T", "https://example.dev/a", "1980-01-01")]
    [InlineData("blog", "T", "https://example.dev/a", null)]
    public void Invalid_entries_are_refused_with_a_message(string kind, string title, string url, string? date)
    {
        var request = new AddActivityEntryRequest(kind, title, url, date == null ? null : DateOnly.Parse(date), null);

        Assert.False(ProfileActivityEntry.TryNormalize(request, new DateOnly(2026, 11, 9), out _, out var error));

        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void An_over_long_title_or_description_is_refused()
    {
        var today = new DateOnly(2026, 11, 9);

        Assert.False(ProfileActivityEntry.TryNormalize(Entry() with { Title = new string('a', ProfileActivityEntry.MaxTitleLength + 1) }, today, out _, out _));
        Assert.False(ProfileActivityEntry.TryNormalize(Entry() with { Description = new string('a', ProfileActivityEntry.MaxDescriptionLength + 1) }, today, out _, out _));
    }

    // ---- add ----

    [Fact]
    public async Task An_added_entry_is_on_the_profile_at_once_and_the_platform_is_told()
    {
        await CreateProfileAsync();
        // Loaded once, so a stale cached copy would show if adding didn't clear it.
        Assert.Empty((await ProfileAsync()).BlogPosts);

        var added = Added(await CreateController().Add(Form(Entry())));

        Assert.Equal("Verified", added.State);
        Assert.Equal("Blog post", added.KindLabel);
        var post = Assert.Single((await ProfileAsync()).BlogPosts);
        Assert.Equal("My post", post.Title);
        Assert.Equal(Link, post.Url);
        Assert.Equal(ProfileActivityEntry.ActivityId(added.Id), post.ActivityId);
        _syncClient.Verify(c => c.NotifyActivityVerifiedAsync(Handle, It.Is<ActivityEntryRecord>(e => e.Url == Link && e.Id == added.Id), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Members_outside_early_access_can_add_and_see_activity_too()
    {
        await CreateProfileAsync();
        var controller = CreateController(inEarlyAccess: false);

        Assert.False(await controller.Add(Form(Entry())) is ObjectResult { StatusCode: StatusCodes.Status403Forbidden });
        Assert.False(await controller.Get() is ObjectResult { StatusCode: StatusCodes.Status403Forbidden });
    }

    [Fact]
    public async Task A_bad_entry_is_a_400_and_stores_nothing()
    {
        await CreateProfileAsync();
        var controller = CreateController();

        Assert.IsType<BadRequestObjectResult>(await controller.Add(Form(Entry("http://example.dev/a"))));

        Assert.Empty(await MineAsync(controller));
    }

    [Fact]
    public async Task The_same_link_cannot_be_added_twice_but_there_is_no_cap_on_how_many_entries()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        Added(await controller.Add(Form(Entry())));

        var again = await controller.Add(Form(Entry(Link.ToUpperInvariant().Replace("HTTPS", "https"))));
        Assert.IsType<ConflictObjectResult>(again);
        Assert.Equal("You've already added that link.", Error(again));

        for (var i = 1; i <= 25; i++)
        {
            Added(await controller.Add(Form(Entry($"https://example.dev/post-{i}"))));
        }

        Assert.Equal(26, (await MineAsync(controller)).Count);
    }

    [Fact]
    public async Task A_platform_failure_does_not_undo_an_add()
    {
        _syncClient
            .Setup(c => c.NotifyActivityVerifiedAsync(It.IsAny<string>(), It.IsAny<ActivityEntryRecord>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("simulated"));
        await CreateProfileAsync();

        Added(await CreateController().Add(Form(Entry())));

        Assert.Single((await ProfileAsync()).BlogPosts);
    }

    // ---- withdraw ----

    [Fact]
    public async Task Another_entry_id_or_an_unknown_one_cannot_be_withdrawn()
    {
        await CreateProfileAsync();

        Assert.IsType<NotFoundObjectResult>(await CreateController().Withdraw(9999));
    }

    [Fact]
    public async Task Withdrawing_an_entry_takes_it_off_the_profile_at_once_and_it_cannot_be_restored()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        Assert.Single((await ProfileAsync()).BlogPosts);

        Assert.IsType<NoContentResult>(await controller.Withdraw(added.Id));

        Assert.Empty((await ProfileAsync()).BlogPosts);
        Assert.Empty(await MineAsync(controller));
        _syncClient.Verify(c => c.NotifyActivityRemovedAsync(Handle, Link, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Null(await _activityEntryService.VerifyAsync(added.Id, null, "Moderator"));
        // A link the member withdrew themselves can be added again.
        Added(await controller.Add(Form(Entry())));
    }

    // ---- where each kind shows ----

    [Fact]
    public async Task Entries_land_in_their_own_section_and_can_be_hidden_like_any_item()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var video = Added(await controller.Add(Form(Entry("https://example.dev/v", "videos"))));
        var package = Added(await controller.Add(Form(Entry("https://example.dev/p", "packages"))));

        var profile = await ProfileAsync();

        Assert.Equal("https://example.dev/v", Assert.Single(profile.Videos).Url);
        Assert.Equal("https://example.dev/p", Assert.Single(profile.Packages).Url);
        Assert.Equivalent(
            new[] { ProfileActivityEntry.ActivityId(video.Id), ProfileActivityEntry.ActivityId(package.Id) },
            ProfileDisplay.ActivityItems(profile).Select(i => i.ActivityId),
            strict: true);
    }

    [Fact]
    public async Task An_event_appears_under_meet_ups()
    {
        await CreateProfileAsync();
        var added = Added(await CreateController().Add(Form(Entry("https://example.dev/e", "event"))));

        var meetup = Assert.Single((await ProfileAsync()).Meetups);

        Assert.Equal("My post", meetup.EventName);
        Assert.Equal("https://example.dev/e", meetup.Url);
        Assert.Equal(ProfileActivityEntry.ActivityId(added.Id), meetup.ActivityId);
    }

    [Fact]
    public async Task An_events_own_description_is_shown_instead_of_the_pages()
    {
        // #434: the member's description of an event was dropped, so the card showed the page's meta description.
        await CreateProfileAsync();
        Added(await CreateController().Add(Form(Entry("https://example.dev/e", "event"))));

        var entry = Assert.Single(ProfileTimeline.Entries(await ProfileAsync()));

        Assert.Equal("About a thing.", entry.Description);
        Assert.Equal(
            "About a thing.",
            ProfileTimelinePreviewService.Card(entry, "/media/card.png", "The page's own description.")!.Description);
    }

    [Theory]
    [InlineData("talk", "Talk")]
    [InlineData("contribution", "Open-source contribution")]
    [InlineData("podcast", "Podcast or interview")]
    [InlineData("other", "Other")]
    public async Task Other_kinds_appear_under_other_activity_and_can_be_hidden_like_any_item(string kind, string label)
    {
        await CreateProfileAsync();
        Added(await CreateController().Add(Form(Entry("https://example.dev/o", kind))));

        var profile = await ProfileAsync();

        var activity = Assert.Single(profile.OtherActivities);
        Assert.Equal(label, activity.Kind);
        Assert.Equal(label, Assert.Single(ProfileDisplay.ActivityItems(profile), i => i.Group == PlatformActivityGroups.Other).Source);
        Assert.Empty(ProfileDisplay.Apply(profile with
        {
            DisplayChoices = new ProfileDisplayChoices([PlatformActivityGroups.Other], [], []),
        }).OtherActivities);
    }

    [Theory]
    [InlineData("blog")]
    [InlineData("videos")]
    [InlineData("packages")]
    [InlineData("event")]
    [InlineData("talk")]
    public async Task The_featured_copy_of_an_entry_matches_the_item_on_the_profile(string kind)
    {
        await CreateProfileAsync();
        var added = Added(await CreateController().Add(Form(Entry("https://example.dev/f", kind))));
        var record = (await _activityEntryService.ListForMemberAsync((await _store.GetByMemberKeyAsync(_memberKey))!.Id)).Single();

        Assert.Equal(
            ProfileDisplay.ActivityItems(await ProfileAsync()).Single(i => i.ActivityId == ProfileActivityEntry.ActivityId(added.Id)),
            ProfileActivityEntry.FeaturedItem(record));
    }

    [Fact]
    public async Task A_link_the_platform_already_reports_is_not_shown_twice()
    {
        await CreateProfileAsync();
        Added(await CreateController().Add(Form(Entry())));
        _syncClient
            .Setup(c => c.FindProfileAsync(Handle, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformProfile("platform-1", []));
        _syncClient
            .Setup(c => c.GetActivitiesAsync("platform-1", PlatformActivityGroups.Blog, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PlatformActivity("b1", "x:y", "web", "My post", Link, null, null, new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero))]);
        _syncClient
            .Setup(c => c.GetActivitiesAsync("platform-1", It.Is<string>(g => g != PlatformActivityGroups.Blog), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        Assert.Equal("b1", Assert.Single((await ProfileAsync()).BlogPosts).ActivityId);
    }

    // ---- moderators remove and restore ----

    [Fact]
    public async Task A_moderator_removes_an_entry_with_a_note_and_it_stops_showing_at_once()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        Assert.Single((await ProfileAsync()).BlogPosts);

        var removed = await _activityEntryService.RejectAsync(added.Id, "That page isn't yours.", Guid.NewGuid(), "Moderator");

        Assert.Equal(ActivityEntryState.Rejected, removed!.State);
        Assert.Empty((await ProfileAsync()).BlogPosts);
        _syncClient.Verify(c => c.NotifyActivityRemovedAsync(Handle, Link, It.IsAny<CancellationToken>()), Times.Once);
        var mine = (await MineAsync(controller)).Single();
        Assert.Equal("Rejected", mine.State);
        Assert.Equal("That page isn't yours.", mine.RejectionReason);
    }

    [Fact]
    public async Task An_entry_cannot_get_the_decision_it_already_has_or_be_decided_once_withdrawn()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        Assert.Null(await _activityEntryService.VerifyAsync(added.Id, null, "Moderator"));

        await _activityEntryService.RejectAsync(added.Id, "No.", null, "Moderator");
        Assert.Null(await _activityEntryService.RejectAsync(added.Id, "Again.", null, "Moderator"));

        await _activityEntryService.VerifyAsync(added.Id, null, "Moderator");
        Assert.Null(await _activityEntryService.VerifyAsync(added.Id, null, "Moderator"));

        await controller.Withdraw(added.Id);
        Assert.Null(await _activityEntryService.VerifyAsync(added.Id, null, "Moderator"));
        Assert.Null(await _activityEntryService.RejectAsync(added.Id, "Too late.", null, "Moderator"));
    }

    [Fact]
    public async Task A_removed_entry_can_be_restored_and_then_shows_without_its_note()
    {
        await CreateProfileAsync();
        var added = Added(await CreateController().Add(Form(Entry())));
        await _activityEntryService.RejectAsync(added.Id, "Not sure.", null, "Moderator");

        var restored = await _activityEntryService.VerifyAsync(added.Id, Guid.NewGuid(), "Other moderator");

        Assert.Equal(ActivityEntryState.Verified, restored!.State);
        Assert.Null(restored.RejectionReason);
        Assert.Equal("Other moderator", restored.DecidedByUserName);
        Assert.Single((await ProfileAsync()).BlogPosts);
        // Once when added, once when restored.
        _syncClient.Verify(c => c.NotifyActivityVerifiedAsync(Handle, It.IsAny<ActivityEntryRecord>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task A_member_can_withdraw_a_removed_entry_but_cannot_add_its_link_again()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        await _activityEntryService.RejectAsync(added.Id, "Spam.", null, "Moderator");

        var readded = await controller.Add(Form(Entry()));
        Assert.IsType<ConflictObjectResult>(readded);
        Assert.Contains("moderator removed that link", Error(readded));

        Assert.IsType<NoContentResult>(await controller.Withdraw(added.Id));
        Assert.Empty(await MineAsync(controller));
        // No "removed" call: it had already stopped showing.
        _syncClient.Verify(c => c.NotifyActivityRemovedAsync(Handle, Link, It.IsAny<CancellationToken>()), Times.Once);

        Assert.IsType<ConflictObjectResult>(await controller.Add(Form(Entry())));
        Assert.Empty((await ProfileAsync()).BlogPosts);
    }

    [Fact]
    public async Task A_pinned_entry_a_moderator_removed_is_no_longer_featured()
    {
        await CreateProfileAsync();
        var added = Added(await CreateController().Add(Form(Entry())));
        var activityId = ProfileActivityEntry.ActivityId(added.Id);
        var item = ProfileDisplay.ActivityItems(await ProfileAsync()).Single(i => i.ActivityId == activityId);
        await _store.SetDisplayChoicesAsync(_memberKey, new ProfileDisplayChoices([], [], [new ProfilePin(activityId, "Proud", item)]));
        Assert.Single(ProfileDisplay.Apply(await ProfileAsync()).FeaturedItems);

        await _activityEntryService.RejectAsync(added.Id, "Spam.", null, "Moderator");

        Assert.Empty(ProfileDisplay.Apply(await ProfileAsync()).FeaturedItems);
    }

    // ---- legacy entries still waiting ----

    [Fact]
    public async Task A_legacy_waiting_entry_stays_off_the_profile_and_is_listed_for_the_member_and_moderators()
    {
        await CreateProfileAsync();
        var id = await AddLegacyWaitingEntryAsync();

        Assert.Equal("Pending", Assert.Single(await MineAsync(CreateController())).State);
        Assert.Empty((await ProfileAsync()).BlogPosts);
        Assert.Single((await _activityEntryService.ListAsync(ActivityEntryState.Pending, 0, 10)).Items, e => e.Id == id);

        var shown = await _activityEntryService.VerifyAsync(id, null, "Moderator");

        Assert.Equal(ActivityEntryState.Verified, shown!.State);
        Assert.Single((await ProfileAsync()).BlogPosts);
        _syncClient.Verify(c => c.NotifyActivityVerifiedAsync(Handle, It.Is<ActivityEntryRecord>(e => e.Id == id), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_legacy_waiting_entry_can_be_removed_withdrawn_or_edited_and_keeps_waiting()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var edited = await AddLegacyWaitingEntryAsync("https://example.dev/a");
        var withdrawn = await AddLegacyWaitingEntryAsync("https://example.dev/b");
        var removed = await AddLegacyWaitingEntryAsync("https://example.dev/c");

        var after = Added(await controller.Update(edited, EditForm(Entry("https://example.dev/a") with { Title = "Better title" })));
        Assert.IsType<NoContentResult>(await controller.Withdraw(withdrawn));
        Assert.NotNull(await _activityEntryService.RejectAsync(removed, "No.", null, "Moderator"));

        Assert.Equal("Pending", after.State);
        Assert.Equal("Better title", after.Title);
        Assert.Empty((await ProfileAsync()).BlogPosts);
        _syncClient.Verify(c => c.NotifyActivityVerifiedAsync(It.IsAny<string>(), It.IsAny<ActivityEntryRecord>(), It.IsAny<CancellationToken>()), Times.Never);
        _syncClient.Verify(c => c.NotifyActivityRemovedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- edit ----

    [Fact]
    public async Task Editing_an_entry_keeps_its_id_and_state_updates_the_profile_and_announces_it_again()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        Assert.Equal("My post", (await ProfileAsync()).BlogPosts.Single().Title);

        var edited = Added(await controller.Update(added.Id, EditForm(Entry() with { Title = "My better post", Description = "Now with words." })));

        Assert.Equal(added.Id, edited.Id);
        Assert.Equal("Verified", edited.State);
        Assert.Equal("My better post", edited.Title);
        var post = Assert.Single((await ProfileAsync()).BlogPosts);
        Assert.Equal("My better post", post.Title);
        Assert.Equal(ProfileActivityEntry.ActivityId(added.Id), post.ActivityId);
        _syncClient.Verify(c => c.NotifyActivityVerifiedAsync(Handle, It.Is<ActivityEntryRecord>(e => e.Title == "My better post"), It.IsAny<CancellationToken>()), Times.Once);
        _syncClient.Verify(c => c.NotifyActivityRemovedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Changing_the_link_removes_the_old_one_and_announces_the_new_one()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));

        Added(await controller.Update(added.Id, EditForm(Entry("https://example.dev/moved"))));

        _syncClient.Verify(c => c.NotifyActivityRemovedAsync(Handle, Link, It.IsAny<CancellationToken>()), Times.Once);
        _syncClient.Verify(c => c.NotifyActivityVerifiedAsync(Handle, It.Is<ActivityEntryRecord>(e => e.Url == "https://example.dev/moved"), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal("https://example.dev/moved", (await ProfileAsync()).BlogPosts.Single().Url);
    }

    [Fact]
    public async Task Changing_the_kind_moves_the_entry_to_its_new_section()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));

        Added(await controller.Update(added.Id, EditForm(Entry(kind: "videos"))));

        var profile = await ProfileAsync();
        Assert.Empty(profile.BlogPosts);
        Assert.Equal(ProfileActivityEntry.ActivityId(added.Id), Assert.Single(profile.Videos).ActivityId);
    }

    [Fact]
    public async Task An_edit_cannot_take_the_link_of_another_entry_but_may_keep_its_own()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var first = Added(await controller.Add(Form(Entry())));
        var second = Added(await controller.Add(Form(Entry("https://example.dev/second"))));

        var taken = await controller.Update(second.Id, EditForm(Entry(Link)));
        Assert.IsType<ConflictObjectResult>(taken);
        Assert.Equal("You've already added that link.", Error(taken));

        Added(await controller.Update(first.Id, EditForm(Entry(Link.Replace("my-post", "MY-POST")))));
        Added(await controller.Update(second.Id, EditForm(Entry("https://example.dev/second"))));
    }

    [Fact]
    public async Task An_edit_cannot_take_a_link_a_moderator_removed()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var spam = Added(await controller.Add(Form(Entry("https://example.dev/spam"))));
        var other = Added(await controller.Add(Form(Entry())));
        await _activityEntryService.RejectAsync(spam.Id, "Spam.", null, "Moderator");
        await controller.Withdraw(spam.Id);

        Assert.IsType<ConflictObjectResult>(await controller.Update(other.Id, EditForm(Entry("https://example.dev/spam"))));
    }

    [Fact]
    public async Task An_entry_a_moderator_removed_cannot_be_edited_back_onto_the_profile()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        await _activityEntryService.RejectAsync(added.Id, "Spam.", null, "Moderator");

        var result = await controller.Update(added.Id, EditForm(Entry() with { Title = "Totally different" }));

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Contains("A moderator removed this entry", Error(result));
        var mine = (await MineAsync(controller)).Single();
        Assert.Equal("Rejected", mine.State);
        Assert.Equal("My post", mine.Title);
        Assert.Empty((await ProfileAsync()).BlogPosts);
    }

    [Fact]
    public async Task Unknown_withdrawn_or_other_members_entries_cannot_be_edited()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        await controller.Withdraw(added.Id);

        Assert.IsType<NotFoundObjectResult>(await controller.Update(added.Id, EditForm(Entry())));
        Assert.IsType<NotFoundObjectResult>(await controller.Update(9999, EditForm(Entry())));
    }

    [Fact]
    public async Task An_edit_with_bad_values_is_a_400_and_changes_nothing()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));

        Assert.IsType<BadRequestObjectResult>(await controller.Update(added.Id, EditForm(Entry("http://example.dev/a"))));
        Assert.IsType<BadRequestObjectResult>(await controller.Update(added.Id, EditForm(Entry() with { Date = new DateOnly(2999, 1, 1) })));

        Assert.Equal(Link, (await MineAsync(controller)).Single().Url);
    }

    [Fact]
    public async Task Editing_a_pinned_entry_refreshes_the_pins_stored_copy()
    {
        await CreateProfileAsync();
        var controller = CreateController();
        var added = Added(await controller.Add(Form(Entry())));
        var activityId = ProfileActivityEntry.ActivityId(added.Id);
        var item = ProfileDisplay.ActivityItems(await ProfileAsync()).Single(i => i.ActivityId == activityId);
        await _store.SetDisplayChoicesAsync(_memberKey, new ProfileDisplayChoices([], [], [new ProfilePin(activityId, "Proud", item)]));

        Added(await controller.Update(added.Id, EditForm(Entry("https://example.dev/talk", "talk") with { Title = "Renamed" })));

        var pin = (await _provider.GetProfileAsync(Handle, includeHidden: true))!.DisplayChoices.Pins.Single();
        Assert.Equal(activityId, pin.ActivityId);
        Assert.Equal("Proud", pin.Reason);
        Assert.Equal("Renamed", pin.Snapshot!.Title);
        Assert.Equal("https://example.dev/talk", pin.Snapshot.Url);
        Assert.Equal(PlatformActivityGroups.Other, pin.Snapshot.Group);
        Assert.Equal("Talk", pin.Snapshot.Source);
        Assert.Equal("Renamed", ProfileDisplay.Apply(await ProfileAsync()).FeaturedItems.Single().Title);
    }
}
