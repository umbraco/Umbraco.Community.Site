using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;
using Umbraco.Cms.Web.Common.Security;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Controllers;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Data;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// A member deleting their own account: everything stored about them goes (profile, links, pins, added activity and its
/// pictures, link matches, avatar, the Umbraco member and its GitHub login), a note is left for administrators, shared
/// per-address caches stay, and the handle is free again. Also the API's confirmation check and sign-out.
/// </summary>
public class AccountDeletionServiceTests : IDisposable
{
    private const string Handle = "octocat";
    private const string PlatformProfileId = "platform-42";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly InMemoryMediaFileSystem _files = new();
    private readonly MemberProfileStore _profiles;
    private readonly DeletedAccountStore _deletedAccounts;
    private readonly Mock<IExternalMemberService> _externalMembers = new();
    private readonly Mock<IMemberService> _members = new();
    private readonly Mock<IExternalLoginWithKeyService> _logins = new();
    private readonly Mock<IMediaService> _media = new();
    private readonly Mock<IOutputCacheStore> _outputCache = new();
    private readonly AppCaches _caches = new(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));
    private readonly Guid _memberKey = Guid.NewGuid();
    private readonly Guid _avatarKey = Guid.NewGuid();
    private readonly List<string> _remainingLogins = ["UmbracoMembers.GitHub"];

    public AccountDeletionServiceTests()
    {
        _profiles = new MemberProfileStore(_database);
        _deletedAccounts = new DeletedAccountStore(_database);

        _logins.Setup(l => l.DeleteUserLogins(_memberKey)).Callback(() => _remainingLogins.Clear());
        _logins.Setup(l => l.GetExternalLogins(_memberKey))
            .Returns(() => _remainingLogins.Select(p => (IIdentityUserLogin)Mock.Of<IIdentityUserLogin>(l => l.LoginProvider == p)).ToList());
    }

    public void Dispose() => _database.Dispose();

    private async Task MigrateAsync()
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
    }

    private AccountDeletionService CreateService(MemberProfilesTestDatabase? database = null) =>
        new(
            database == null ? _profiles : new MemberProfileStore(database),
            database == null ? _deletedAccounts : new DeletedAccountStore(database),
            _externalMembers.Object,
            _members.Object,
            _logins.Object,
            _media.Object,
            new ProfileActivityImageStore(_files.FileSystem, NullLogger<ProfileActivityImageStore>.Instance),
            _caches,
            _outputCache.Object,
            TimeProvider.System,
            NullLogger<AccountDeletionService>.Instance);

    private void SetUpExternalMember(bool deleteSucceeds = true)
    {
        var identity = new ExternalMemberIdentity { Key = _memberKey, UserName = Handle, Email = "octocat@example.com", Name = "The Octocat" };
        _externalMembers.Setup(m => m.GetByKeyAsync(_memberKey)).ReturnsAsync(identity);
        _externalMembers.Setup(m => m.DeleteAsync(_memberKey)).ReturnsAsync(deleteSucceeds
            ? Attempt.SucceedWithStatus<ExternalMemberIdentity?, ExternalMemberOperationStatus>(ExternalMemberOperationStatus.Success, identity)
            : Attempt.FailWithStatus<ExternalMemberIdentity?, ExternalMemberOperationStatus>(ExternalMemberOperationStatus.CancelledByNotification, identity));
    }

    private void SetUpAvatar()
    {
        var avatar = Mock.Of<IMedia>(m => m.Key == _avatarKey);
        _media.Setup(m => m.GetById(_avatarKey)).Returns(avatar);
        _media.Setup(m => m.Delete(avatar, It.IsAny<int>()))
            .Returns(Attempt<OperationResult?>.Succeed(new OperationResult(OperationResultType.Success, new EventMessages())));
    }

    /// <summary>A completed, visible profile with a link, a pin, an added activity with a picture, a link match and an avatar.</summary>
    private async Task<int> CreateFullProfileAsync()
    {
        await MigrateAsync();
        await _profiles.GetOrStartOnboardingAsync(_memberKey, Handle, "The Octocat");
        await _profiles.CompleteOnboardingAsync(_memberKey);
        await _profiles.SetProfileVisibleAsync(_memberKey, true);
        await _profiles.UpdateAvatarAsync(_memberKey, _avatarKey);
        await _profiles.AddFeedAsync(_memberKey, "Blog", "https://octocat.dev/feed");

        _files.Files["profile-activity/abc.png"] = [1, 2, 3];

        await using var context = _database.CreateDbContext();
        var profile = await context.MemberProfiles.SingleAsync(p => p.MemberKey == _memberKey);
        profile.PlatformProfileId = PlatformProfileId;
        context.MemberPinnedItems.Add(new MemberPinnedItemEntity { MemberProfileId = profile.Id, ActivityId = "blog:1", SortOrder = 1 });
        context.MemberActivityEntries.Add(new MemberActivityEntryEntity
        {
            MemberProfileId = profile.Id,
            Kind = "blog",
            Title = "My post",
            Url = "https://octocat.dev/post",
            DateUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            ImagePath = "profile-activity/abc.png",
            State = ActivityEntryState.Verified,
            CreatedUtc = DateTime.UtcNow,
        });
        context.ProfileMatches.Add(new ProfileMatchEntity
        {
            MemberProfileId = profile.Id,
            SourceUrl = "https://octocat.dev",
            DecidedUtc = DateTime.UtcNow,
            CreatedUtc = DateTime.UtcNow,
        });
        // Shared per address, not the member's: must stay.
        context.SocialPostJudgments.Add(new SocialPostJudgmentEntity { PairKey = "a|b", Probability = 0.5, JudgedUtc = DateTime.UtcNow });
        await context.SaveChangesAsync();
        return profile.Id;
    }

    [Theory]
    [InlineData("octocat", true)]
    [InlineData("OctoCat", true)]
    [InlineData("  @octocat ", true)]
    [InlineData("octocat2", false)]
    [InlineData("octo", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_confirmation_must_be_the_handle(string? typed, bool matches)
    {
        Assert.Equal(matches, AccountDeletionService.ConfirmationMatches(typed, Handle));
    }

    [Fact]
    public async Task Deleting_removes_everything_stored_about_the_member()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        SetUpAvatar();
        _caches.RuntimeCache.Insert(ProfileActivityService.CacheKey(Handle), () => "cached activity");
        _caches.RuntimeCache.Insert(ProfileActivityEntryService.CacheKey(Handle), () => "cached entries");

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.Deleted, status);
        await using (var context = _database.CreateDbContext())
        {
            Assert.Equal(0, await context.MemberProfiles.CountAsync());
            Assert.Equal(0, await context.MemberFeeds.CountAsync());
            Assert.Equal(0, await context.MemberPinnedItems.CountAsync());
            Assert.Equal(0, await context.MemberActivityEntries.CountAsync());
            Assert.Equal(0, await context.ProfileMatches.CountAsync());
            Assert.Equal(1, await context.SocialPostJudgments.CountAsync());
        }

        _externalMembers.Verify(m => m.DeleteAsync(_memberKey), Times.Once);
        Assert.Empty(_remainingLogins);
        _media.Verify(m => m.Delete(It.Is<IMedia>(x => x.Key == _avatarKey), It.IsAny<int>()), Times.Once);
        Assert.DoesNotContain("profile-activity/abc.png", _files.Files);
        Assert.Null(_caches.RuntimeCache.Get(ProfileActivityService.CacheKey(Handle)));
        Assert.Null(_caches.RuntimeCache.Get(ProfileActivityEntryService.CacheKey(Handle)));
    }

    [Fact]
    public async Task Deleting_removes_the_members_season_cards_and_forgets_their_share_images()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        SetUpAvatar();
        var otherMember = Guid.NewGuid();
        await using (var context = _database.CreateDbContext())
        {
            context.SeasonCards.AddRange(
                SeasonCard(_memberKey, 1, "AAAAAAAAAAAAAAAAAAAAAA"),
                SeasonCard(_memberKey, 2, "BBBBBBBBBBBBBBBBBBBBBB"),
                SeasonCard(otherMember, 1, "CCCCCCCCCCCCCCCCCCCCCC"));
            await context.SaveChangesAsync();
        }

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.Deleted, status);
        await using (var context = _database.CreateDbContext())
        {
            Assert.Equal(new[] { otherMember }, await context.SeasonCards.Select(c => c.MemberKey).ToListAsync());
        }

        _outputCache.Verify(c => c.EvictByTagAsync(SeasonCardRoutes.ImageCacheTag("AAAAAAAAAAAAAAAAAAAAAA"), It.IsAny<CancellationToken>()), Times.Once);
        _outputCache.Verify(c => c.EvictByTagAsync(SeasonCardRoutes.ImageCacheTag("BBBBBBBBBBBBBBBBBBBBBB"), It.IsAny<CancellationToken>()), Times.Once);
        _outputCache.Verify(c => c.EvictByTagAsync(SeasonCardRoutes.ImageCacheTag("CCCCCCCCCCCCCCCCCCCCCC"), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Season_cards_stored_while_the_account_was_being_deleted_are_deleted_too()
    {
        await CreateFullProfileAsync();
        SetUpAvatar();
        SetUpExternalMember();
        // A card that was being drawn when the deletion started is stored after the profile is gone.
        _externalMembers.Setup(m => m.DeleteAsync(_memberKey))
            .Returns(async () =>
            {
                await using var context = _database.CreateDbContext();
                context.SeasonCards.Add(SeasonCard(_memberKey, 1, "DDDDDDDDDDDDDDDDDDDDDD"));
                await context.SaveChangesAsync();
                return Attempt.SucceedWithStatus<ExternalMemberIdentity?, ExternalMemberOperationStatus>(ExternalMemberOperationStatus.Success, null);
            });

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.Deleted, status);
        await using (var check = _database.CreateDbContext())
        {
            Assert.Equal(0, await check.SeasonCards.CountAsync());
        }

        _outputCache.Verify(c => c.EvictByTagAsync(SeasonCardRoutes.ImageCacheTag("DDDDDDDDDDDDDDDDDDDDDD"), It.IsAny<CancellationToken>()), Times.Once);
    }

    private static SeasonCardEntity SeasonCard(Guid memberKey, int number, string shareId) => new()
    {
        MemberKey = memberKey,
        SeasonYear = 2026,
        Number = number,
        AnimalName = "Red fox",
        Reason = "You are kind.",
        Story = "You keep the den warm for everyone who drops by.",
        Svg = "<svg viewBox=\"0 0 400 400\" xmlns=\"http://www.w3.org/2000/svg\"></svg>",
        ShareId = shareId,
        CreatedUtc = DateTime.UtcNow,
    };

    [Fact]
    public async Task Deleting_leaves_a_note_for_administrators_with_only_the_handle_platform_id_and_date()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        SetUpAvatar();
        var before = DateTime.UtcNow.AddSeconds(-1);

        await CreateService().DeleteAsync(_memberKey, Handle);

        var note = Assert.Single(await _deletedAccounts.ListAsync());
        Assert.Equal(Handle, note.GitHubHandle);
        Assert.Equal(PlatformProfileId, note.PlatformProfileId);
        Assert.True(note.DeletedUtc >= before, $"Expected {note.DeletedUtc:O} to be on or after {before:O}.");
    }

    [Fact]
    public async Task The_handle_is_free_again_and_signing_in_later_starts_an_empty_profile()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        SetUpAvatar();

        await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Null(await _profiles.GetByHandleAsync(Handle));

        var newMemberKey = Guid.NewGuid();
        var fresh = await _profiles.GetOrStartOnboardingAsync(newMemberKey, Handle, "The Octocat");
        Assert.Empty(fresh.Feeds);
        Assert.Null(fresh.AvatarMediaKey);
        Assert.False(fresh.IsProfileVisible);
    }

    [Fact]
    public async Task A_member_not_converted_to_an_external_member_yet_is_deleted_too()
    {
        await CreateFullProfileAsync();
        SetUpAvatar();
        var contentMember = Mock.Of<IMember>(m => m.Key == _memberKey);
        _members.Setup(m => m.GetById(_memberKey)).Returns(contentMember);
        _members.Setup(m => m.Delete(contentMember, It.IsAny<int>()))
            .Returns(Attempt<OperationResult?>.Succeed(new OperationResult(OperationResultType.Success, new EventMessages())));

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.Deleted, status);
        _members.Verify(m => m.Delete(contentMember, It.IsAny<int>()), Times.Once);
        _externalMembers.Verify(m => m.DeleteAsync(It.IsAny<Guid>()), Times.Never);
        Assert.Empty(_remainingLogins);
    }

    [Fact]
    public async Task When_the_member_cannot_be_deleted_the_profile_still_goes_and_it_is_reported()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember(deleteSucceeds: false);
        SetUpAvatar();

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.DeletedWithProblems, status);
        Assert.Null(await _profiles.GetByMemberKeyAsync(_memberKey));
        Assert.Single(await _deletedAccounts.ListAsync());
        _media.Verify(m => m.Delete(It.IsAny<IMedia>(), It.IsAny<int>()), Times.Once);
    }

    [Fact]
    public async Task A_GitHub_login_left_behind_is_reported()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        SetUpAvatar();
        _logins.Setup(l => l.DeleteUserLogins(_memberKey)).Throws(new InvalidOperationException("database is locked"));

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.DeletedWithProblems, status);
        Assert.Null(await _profiles.GetByMemberKeyAsync(_memberKey));
    }

    [Fact]
    public async Task A_profile_set_up_again_while_the_member_was_being_deleted_is_deleted_too()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        SetUpAvatar();
        // A page request under way at the same time onboards the member again just before the member is gone.
        _externalMembers.Setup(m => m.DeleteAsync(_memberKey))
            .Returns(async () =>
            {
                await _profiles.GetOrStartOnboardingAsync(_memberKey, Handle, "The Octocat");
                return Attempt.SucceedWithStatus<ExternalMemberIdentity?, ExternalMemberOperationStatus>(ExternalMemberOperationStatus.Success, null);
            });

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.Deleted, status);
        Assert.Null(await _profiles.GetByMemberKeyAsync(_memberKey));
    }

    [Fact]
    public async Task When_nothing_can_be_written_nothing_is_deleted()
    {
        // No migrations: neither the note nor the profile can be read or written.
        using var broken = new MemberProfilesTestDatabase();
        SetUpExternalMember();

        var status = await CreateService(broken).DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.Failed, status);
        _externalMembers.Verify(m => m.DeleteAsync(It.IsAny<Guid>()), Times.Never);
        _logins.Verify(l => l.DeleteUserLogins(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task A_member_without_a_profile_can_still_delete_their_account()
    {
        await MigrateAsync();
        SetUpExternalMember();

        var status = await CreateService().DeleteAsync(_memberKey, Handle);

        Assert.Equal(AccountDeletionStatus.Deleted, status);
        _externalMembers.Verify(m => m.DeleteAsync(_memberKey), Times.Once);
        var note = Assert.Single(await _deletedAccounts.ListAsync());
        Assert.Null(note.PlatformProfileId);
    }

    [Fact]
    public async Task A_retried_deletion_leaves_one_note_and_a_removed_note_is_gone()
    {
        await MigrateAsync();
        await _deletedAccounts.RecordAsync("OctoCat", PlatformProfileId, DateTime.UtcNow.AddMinutes(-5));
        await _deletedAccounts.RecordAsync(Handle, null, DateTime.UtcNow);

        var note = Assert.Single(await _deletedAccounts.ListAsync());
        Assert.Equal(PlatformProfileId, note.PlatformProfileId);

        Assert.True(await _deletedAccounts.RemoveAsync(note.Id));
        Assert.Empty(await _deletedAccounts.ListAsync());
        Assert.False(await _deletedAccounts.RemoveAsync(note.Id));
    }

    private (AccountDeletionApiController Controller, Mock<IMemberSignInManager> SignIn) CreateController(MemberProfilesTestDatabase? database = null)
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(new MemberIdentityUser { Key = _memberKey, UserName = Handle });
        var signIn = new Mock<IMemberSignInManager>();
        var controller = new AccountDeletionApiController(
            memberManager.Object,
            signIn.Object,
            CreateService(database),
            NullLogger<AccountDeletionApiController>.Instance);
        return (controller, signIn);
    }

    [Fact]
    public async Task The_api_refuses_a_confirmation_that_is_not_the_members_handle()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        var (controller, signIn) = CreateController();

        var result = await controller.Delete(new DeleteAccountRequest("someone-else"), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.NotNull(await _profiles.GetByMemberKeyAsync(_memberKey));
        Assert.Empty(await _deletedAccounts.ListAsync());
        signIn.Verify(s => s.SignOutAsync(), Times.Never);
    }

    [Fact]
    public async Task The_api_deletes_the_account_and_signs_the_member_out()
    {
        await CreateFullProfileAsync();
        SetUpExternalMember();
        SetUpAvatar();
        var (controller, signIn) = CreateController();

        var result = await controller.Delete(new DeleteAccountRequest("OCTOCAT"), CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.Null(await _profiles.GetByMemberKeyAsync(_memberKey));
        signIn.Verify(s => s.SignOutAsync(), Times.Once);
    }

    [Fact]
    public async Task When_nothing_was_deleted_the_api_reports_it_and_keeps_the_member_signed_in()
    {
        using var broken = new MemberProfilesTestDatabase();
        var (controller, signIn) = CreateController(broken);

        var result = await controller.Delete(new DeleteAccountRequest(Handle), CancellationToken.None);

        Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsType<ObjectResult>(result).StatusCode);
        signIn.Verify(s => s.SignOutAsync(), Times.Never);
    }
}
