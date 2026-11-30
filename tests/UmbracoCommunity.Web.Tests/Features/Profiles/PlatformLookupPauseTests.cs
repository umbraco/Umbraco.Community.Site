using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Mvp.Models;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Controllers;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using UmbracoCommunity.Web.Features.Profiles.Matching;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Tests.Features.Feeds.Calendar;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// A member who deleted their account and signs up again starts with an empty account: their new profile has platform
/// lookups paused, so <see cref="PausableProfileSyncClient"/> asks the content platform nothing about them until they add
/// a link or activity themselves.
/// </summary>
public class PlatformLookupPauseTests : IDisposable
{
    private const string Handle = "octocat";
    private const string Mastodon = "https://social.example/@octocat";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly DeletedAccountStore _deletedAccounts;
    private readonly Mock<IProfileSyncClient> _platform = new();
    private readonly PausableProfileSyncClient _syncClient;
    private readonly Guid _memberKey = Guid.NewGuid();

    public PlatformLookupPauseTests()
    {
        _store = new MemberProfileStore(_database);
        _deletedAccounts = new DeletedAccountStore(_database);
        _syncClient = new PausableProfileSyncClient(_platform.Object, _store, NullLogger<PausableProfileSyncClient>.Instance);

        _platform
            .Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformProfile("old-profile", [2024]) { IsTeammate = true });
        _platform
            .Setup(c => c.GetActivitiesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _platform
            .Setup(c => c.GetActivitiesSinceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _platform
            .Setup(c => c.VerifyLinksAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> urls, CancellationToken _) =>
                urls.Select(u => new PlatformLinkCheck(u, PlatformLinkStatuses.Unknown, null)).ToList());
        _platform
            .Setup(c => c.GetLastSyncedAtAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DateTimeOffset.UtcNow);

        using var context = _database.CreateDbContext();
        context.Database.Migrate();
    }

    public void Dispose() => _database.Dispose();

    private Task RecordDeletedAccountAsync(string handle = Handle) => _deletedAccounts.RecordAsync(handle, "old-profile", DateTime.UtcNow.AddDays(-1));

    private async Task<int> CreateProfileAsync(string handle = Handle)
    {
        var profile = await _store.GetOrStartOnboardingAsync(_memberKey, handle, "The Octocat");
        await _store.CompleteOnboardingAsync(_memberKey);
        return profile.Id;
    }

    private void VerifyPlatformNeverAsked()
    {
        _platform.Verify(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _platform.Verify(c => c.VerifyLinksAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        _platform.Verify(c => c.GetLastSyncedAtAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _platform.Verify(c => c.NotifyFeedAddedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _platform.Verify(c => c.NotifyActivityVerifiedAsync(It.IsAny<string>(), It.IsAny<ActivityEntryRecord>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- The flag --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_profile_created_for_a_handle_that_deleted_its_account_starts_paused_ignoring_case()
    {
        await RecordDeletedAccountAsync("OctoCat");

        var profile = await _store.GetOrStartOnboardingAsync(_memberKey, "octocat", "The Octocat");

        profile.PlatformLookupPaused.Should().BeTrue();
        (await _store.GetByMemberKeyAsync(_memberKey))!.PlatformLookupPaused.Should().BeTrue();
        (await _store.IsPlatformLookupPausedAsync("OCTOCAT")).Should().BeTrue();
    }

    [Fact]
    public async Task A_new_member_is_not_paused()
    {
        await RecordDeletedAccountAsync("someone-else");

        var profile = await _store.GetOrStartOnboardingAsync(_memberKey, Handle, "The Octocat");

        profile.PlatformLookupPaused.Should().BeFalse();
        (await _store.IsPlatformLookupPausedAsync(Handle)).Should().BeFalse();
    }

    [Fact]
    public async Task A_handle_that_deleted_its_account_is_paused_before_its_new_profile_exists()
    {
        (await _store.IsPlatformLookupPausedAsync(Handle)).Should().BeFalse();

        await RecordDeletedAccountAsync();

        (await _store.IsPlatformLookupPausedAsync(Handle)).Should().BeTrue();
    }

    [Fact]
    public async Task The_pause_outlives_the_deleted_account_record_until_the_member_adds_a_link()
    {
        await RecordDeletedAccountAsync();
        var profileId = await CreateProfileAsync();
        var record = (await _deletedAccounts.ListAsync()).Single();

        await _deletedAccounts.RemoveAsync(record.Id);

        (await _store.IsPlatformLookupPausedAsync(Handle)).Should().BeTrue();
        (await _store.ResumePlatformLookupAsync(profileId)).Should().BeTrue();
        (await _store.IsPlatformLookupPausedAsync(Handle)).Should().BeFalse();
        (await _store.ResumePlatformLookupAsync(profileId)).Should().BeFalse();
    }

    // --- Skipped platform calls ------------------------------------------------------------------------------------

    [Fact]
    public async Task While_paused_the_platform_is_asked_nothing_and_everything_is_empty()
    {
        await RecordDeletedAccountAsync();
        await CreateProfileAsync();

        (await _syncClient.FindProfileAsync(Handle)).Should().BeNull();
        (await _syncClient.VerifyLinksAsync(Handle, [Mastodon])).Should().BeEmpty();
        (await _syncClient.GetLastSyncedAtAsync(Handle)).Should().BeNull();
        await _syncClient.NotifyFeedAddedAsync(Handle, "Mastodon", Mastodon);
        await _syncClient.NotifyFeedHiddenAsync(Handle, Mastodon, true);
        await _syncClient.NotifyFeedRemovedAsync(Handle, Mastodon, null);
        await _syncClient.NotifyActivityRemovedAsync(Handle, Mastodon);

        VerifyPlatformNeverAsked();
        _platform.Verify(c => c.NotifyFeedHiddenAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _platform.Verify(c => c.NotifyFeedRemovedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _platform.Verify(c => c.NotifyActivityRemovedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Other_members_are_passed_on_to_the_platform()
    {
        await CreateProfileAsync();

        (await _syncClient.FindProfileAsync(Handle))!.Id.Should().Be("old-profile");
        (await _syncClient.VerifyLinksAsync(Handle, [Mastodon])).Should().HaveCount(1);
        (await _syncClient.GetLastSyncedAtAsync(Handle)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_paused_profile_shows_no_platform_activity_and_the_mvp_list_still_applies()
    {
        await RecordDeletedAccountAsync();
        await CreateProfileAsync();
        var mvps = Mock.Of<IMvpDataService>(m => m.GetAll() == Array.Empty<MvpYear>());
        var activityService = new ProfileActivityService(
            _syncClient,
            new ProfileActivityEntryService(new MemberActivityEntryStore(_database), _syncClient, new ProfileActivityImageStore(new InMemoryMediaFileSystem().FileSystem, NullLogger<ProfileActivityImageStore>.Instance), AppCaches.NoCache, NullLogger<ProfileActivityEntryService>.Instance),
            new ProfileMatchStore(_database),
            mvps,
            AppCaches.NoCache,
            Mock.Of<IOptionsMonitor<ProfileActivityOptions>>(o => o.CurrentValue == new ProfileActivityOptions()),
            NullLogger<ProfileActivityService>.Instance);

        (await activityService.GetPlatformMvpYearsAsync(Handle)).Should().BeNull();

        VerifyPlatformNeverAsked();
    }

    [Fact]
    public async Task While_paused_there_are_no_link_suggestions()
    {
        await RecordDeletedAccountAsync();
        await CreateProfileAsync();
        var matching = new ProfileLinkMatchingService(
            _syncClient,
            new ProfileMatchStore(_database),
            Mock.Of<IOptionsMonitor<ProfileMatchingOptions>>(o => o.CurrentValue == new ProfileMatchingOptions()),
            NullLogger<ProfileLinkMatchingService>.Instance);

        (await matching.GetSuggestionsAsync(Handle, [])).Should().BeEmpty();

        VerifyPlatformNeverAsked();
    }

    [Fact]
    public async Task A_member_signing_up_again_is_not_checked_as_a_teammate()
    {
        // Sign-in handlers run before onboarding creates the new profile row: the deleted account record pauses it.
        await RecordDeletedAccountAsync();
        var externalMembers = new Mock<IExternalMemberService>();
        externalMembers.Setup(s => s.GetByKeyAsync(_memberKey)).ReturnsAsync(new ExternalMemberIdentity { Key = _memberKey, UserName = Handle });
        externalMembers.Setup(s => s.GetRolesAsync(_memberKey)).ReturnsAsync([]);
        externalMembers
            .Setup(s => s.AssignRolesAsync(_memberKey, It.IsAny<string[]>()))
            .ReturnsAsync(Attempt.SucceedWithStatus<ExternalMemberIdentity?, ExternalMemberOperationStatus>(ExternalMemberOperationStatus.Success, null));
        var mvps = Mock.Of<IMvpDataService>(m => m.GetLatest() == new MvpYear(2026, new List<MvpMember>()));

        await new EarlyAccessLoginHandler(externalMembers.Object, mvps, _syncClient, NullLogger<EarlyAccessLoginHandler>.Instance)
            .HandleAsync(new MemberLoginSuccessNotification("127.0.0.1", _memberKey), CancellationToken.None);

        externalMembers.Verify(s => s.AssignRolesAsync(It.IsAny<Guid>(), It.IsAny<string[]>()), Times.Never);
        VerifyPlatformNeverAsked();
    }

    // --- Unpausing ---------------------------------------------------------------------------------------------------

    private MemberFeedsApiController CreateFeedsController()
    {
        var member = new MemberIdentityUser { Key = _memberKey, UserName = Handle };
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(true);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        memberManager.Setup(m => m.GetRolesAsync(member)).ReturnsAsync(new List<string> { ProfileAccessService.EarlyAccessGroupName });

        var access = new ProfileAccessService(memberManager.Object, Mock.Of<IProfileDataProvider>(), NullLogger<ProfileAccessService>.Instance);
        var matching = new ProfileLinkMatchingService(
            _syncClient,
            new ProfileMatchStore(_database),
            Mock.Of<IOptionsMonitor<ProfileMatchingOptions>>(o => o.CurrentValue == new ProfileMatchingOptions()),
            NullLogger<ProfileLinkMatchingService>.Instance);
        var linkPreviews = new LinkPreviewService(
            new LinkPreviewHttpClient(new HttpClient(StubHandler.Status(HttpStatusCode.NotFound))),
            NullLogger<LinkPreviewService>.Instance);

        return new MemberFeedsApiController(
            memberManager.Object, _store, _syncClient, linkPreviews, TestImageProxy.Create(), access, matching, AppCaches.NoCache);
    }

    [Fact]
    public async Task Adding_a_link_ends_the_pause_and_the_platform_hears_about_it()
    {
        await RecordDeletedAccountAsync();
        await CreateProfileAsync();

        var result = await CreateFeedsController().Add(new AddFeedRequest("Mastodon", Mastodon), default);

        result.Should().BeOfType<OkObjectResult>();
        (await _store.GetByMemberKeyAsync(_memberKey))!.PlatformLookupPaused.Should().BeFalse();
        _platform.Verify(c => c.NotifyFeedAddedAsync(Handle, "Mastodon", Mastodon, It.IsAny<CancellationToken>()), Times.Once);
        _platform.Verify(c => c.VerifyLinksAsync(Handle, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
        (await _syncClient.FindProfileAsync(Handle)).Should().NotBeNull();
    }

    [Fact]
    public async Task Adding_activity_by_hand_ends_the_pause()
    {
        await RecordDeletedAccountAsync();
        var profileId = await CreateProfileAsync();
        var service = new ProfileActivityEntryService(
            new MemberActivityEntryStore(_database),
            _syncClient,
            new ProfileActivityImageStore(new InMemoryMediaFileSystem().FileSystem, NullLogger<ProfileActivityImageStore>.Instance),
            AppCaches.NoCache,
            NullLogger<ProfileActivityEntryService>.Instance);

        var change = await service.AddAsync(profileId, new AddActivityEntryRequest("blog", "My post", "https://example.dev/my-post", new DateOnly(2026, 10, 1), null));

        change.Saved.Should().BeTrue();
        change.ResumedPlatformLookup.Should().BeTrue();
        (await _store.GetByMemberKeyAsync(_memberKey))!.PlatformLookupPaused.Should().BeFalse();
        _platform.Verify(c => c.NotifyActivityVerifiedAsync(Handle, It.IsAny<ActivityEntryRecord>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Adding_activity_for_a_member_who_was_never_paused_reports_no_resume()
    {
        var profileId = await CreateProfileAsync();

        var change = await new MemberActivityEntryStore(_database)
            .AddAsync(profileId, new AddActivityEntryRequest("blog", "My post", "https://example.dev/my-post", new DateOnly(2026, 10, 1), null));

        change.Saved.Should().BeTrue();
        change.ResumedPlatformLookup.Should().BeFalse();
    }
}
