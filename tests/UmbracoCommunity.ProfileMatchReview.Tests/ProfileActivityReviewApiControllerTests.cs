using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Models.Membership;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.ProfileMatchReview.Api;
using UmbracoCommunity.ProfileMatchReview.Api.Models;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.ProfileMatchReview.Tests;

public class ProfileActivityReviewApiControllerTests : IDisposable
{
    private readonly ProfileMatchReviewTestDatabase _database = new();
    private readonly ProfileActivityEntryService _service;
    private int _entryId;

    public ProfileActivityReviewApiControllerTests()
    {
        _service = new ProfileActivityEntryService(
            new MemberActivityEntryStore(_database),
            Mock.Of<IProfileSyncClient>(),
            new ProfileActivityImageStore(MediaFileSystem().Object, NullLogger<ProfileActivityImageStore>.Instance),
            new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            NullLogger<ProfileActivityEntryService>.Instance);
    }

    public void Dispose() => _database.Dispose();

    /// <summary>A media file system that serves its files under <c>/media/</c>.</summary>
    private static Mock<IFileSystem> MediaFileSystem()
    {
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.Setup(f => f.GetUrl(It.IsAny<string>())).Returns((string path) => "/media/" + path);
        return fileSystem;
    }

    private ProfileActivityReviewApiController ControllerFor(string? groupAlias, string userName = "Reviewer")
    {
        var user = new Mock<IUser>();
        user.SetupGet(u => u.Key).Returns(Guid.NewGuid());
        user.SetupGet(u => u.Name).Returns(userName);
        user.SetupGet(u => u.Groups).Returns(
            groupAlias == null ? [] : [Mock.Of<IReadOnlyUserGroup>(g => g.Alias == groupAlias)]);

        var security = new Mock<IBackOfficeSecurity>();
        security.SetupGet(s => s.CurrentUser).Returns(user.Object);
        var accessor = new Mock<IBackOfficeSecurityAccessor>();
        accessor.SetupGet(a => a.BackOfficeSecurity).Returns(security.Object);
        return new ProfileActivityReviewApiController(_service, accessor.Object);
    }

    private async Task MigrateAsync()
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
    }

    /// <summary>An entry a member added: on their profile at once.</summary>
    private async Task AddEntryAsync(string? imagePath = null)
    {
        await MigrateAsync();
        var profile = await new MemberProfileStore(_database).GetOrStartOnboardingAsync(Guid.NewGuid(), "octocat", "The Octocat");
        var change = await _service.AddAsync(
            profile.Id, new AddActivityEntryRequest("blog", "My post", "https://example.dev/a", new DateOnly(2026, 10, 1), null), imagePath);
        _entryId = change.Entry!.Id;
    }

    /// <summary>An entry added while entries were still checked first, and never decided.</summary>
    private async Task AddLegacyWaitingEntryAsync()
    {
        await MigrateAsync();
        var profile = await new MemberProfileStore(_database).GetOrStartOnboardingAsync(Guid.NewGuid(), "octocat", "The Octocat");
        await using var context = _database.CreateDbContext();
        var entity = new MemberActivityEntryEntity
        {
            MemberProfileId = profile.Id,
            Kind = "blog",
            Title = "Old post",
            Url = "https://example.dev/old",
            DateUtc = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            State = ActivityEntryState.Pending,
            CreatedUtc = DateTime.UtcNow.AddDays(-30),
        };
        context.MemberActivityEntries.Add(entity);
        await context.SaveChangesAsync();
        _entryId = entity.Id;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("editor")]
    public async Task A_user_outside_the_moderator_group_gets_403_and_cannot_remove_or_restore(string? group)
    {
        await AddEntryAsync();
        var controller = ControllerFor(group);

        Assert.Equal(403, Assert.IsType<ObjectResult>((await controller.List()).Result).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>((await controller.Verify(_entryId)).Result).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>((await controller.Reject(_entryId, new RejectActivityEntryRequest("No."))).Result).StatusCode);

        Assert.Equal(1, (await _service.ListAsync(ActivityEntryState.Verified, 0, 10)).Total);
    }

    [Fact]
    public async Task A_moderator_sees_what_members_added_by_default_and_removes_it_with_a_note()
    {
        await AddEntryAsync();
        var controller = ControllerFor(ProfileMatchReviewApiConstants.ReviewerGroupAlias, "Rita");

        var list = (await controller.List()).Value!;
        Assert.Equal(1, list.Total);
        Assert.Equal("octocat", list.Items.Single().Handle);
        Assert.Equal(ActivityEntryState.Verified, list.Items.Single().State);

        var removed = (await controller.Reject(_entryId, new RejectActivityEntryRequest("Not your page."))).Value!;
        Assert.Equal(ActivityEntryState.Rejected, removed.State);
        Assert.Equal("Not your page.", removed.RejectionReason);
        Assert.Equal("Rita", removed.DecidedByUserName);
        Assert.Equal(0, (await controller.List()).Value!.Total);
        Assert.Single((await controller.List(ActivityEntryState.Rejected)).Value!.Items, e => e.Id == _entryId);
    }

    [Fact]
    public async Task Entries_are_listed_newest_first()
    {
        await MigrateAsync();
        var profile = await new MemberProfileStore(_database).GetOrStartOnboardingAsync(Guid.NewGuid(), "octocat", "The Octocat");
        var first = await _service.AddAsync(profile.Id, new AddActivityEntryRequest("blog", "First", "https://example.dev/1", new DateOnly(2026, 10, 1), null));
        var second = await _service.AddAsync(profile.Id, new AddActivityEntryRequest("blog", "Second", "https://example.dev/2", new DateOnly(2026, 9, 1), null));

        Assert.Equal(new[] { second.Entry!.Id, first.Entry!.Id },
            (await ControllerFor(ProfileMatchReviewApiConstants.ReviewerGroupAlias).List()).Value!.Items.Select(e => e.Id));
    }

    [Fact]
    public async Task A_removed_entry_can_be_restored()
    {
        await AddEntryAsync();
        var controller = ControllerFor(ProfileMatchReviewApiConstants.ReviewerGroupAlias, "Rita");
        await controller.Reject(_entryId, new RejectActivityEntryRequest("Hmm."));

        var restored = (await controller.Verify(_entryId)).Value!;

        Assert.Equal(ActivityEntryState.Verified, restored.State);
        Assert.Null(restored.RejectionReason);
        Assert.IsType<NotFoundResult>((await controller.Verify(_entryId)).Result);
        Assert.Equal(1, (await controller.List()).Value!.Total);
    }

    [Fact]
    public async Task A_legacy_waiting_entry_is_listed_on_its_own_and_can_be_shown_or_removed()
    {
        await AddLegacyWaitingEntryAsync();
        var controller = ControllerFor(ProfileMatchReviewApiConstants.ReviewerGroupAlias);

        Assert.Equal(0, (await controller.List()).Value!.Total);
        Assert.Equal(ActivityEntryState.Pending, (await controller.List(ActivityEntryState.Pending)).Value!.Items.Single().State);

        Assert.Equal(ActivityEntryState.Verified, (await controller.Verify(_entryId)).Value!.State);
        Assert.Equal(0, (await controller.List(ActivityEntryState.Pending)).Value!.Total);
        Assert.Equal(1, (await controller.List()).Value!.Total);
    }

    [Fact]
    public async Task A_moderator_sees_the_picture_the_member_attached()
    {
        await AddEntryAsync("profile-activity/0123456789abcdef0123456789abcdef.png");
        var controller = ControllerFor(ProfileMatchReviewApiConstants.ReviewerGroupAlias);

        Assert.Equal("/media/profile-activity/0123456789abcdef0123456789abcdef.png", (await controller.List()).Value!.Items.Single().ImageUrl);
        Assert.NotNull((await controller.Reject(_entryId, new RejectActivityEntryRequest("No."))).Value!.ImageUrl);
    }

    [Fact]
    public async Task An_entry_without_a_picture_has_no_picture_address()
    {
        await AddEntryAsync();

        Assert.Null((await ControllerFor(ProfileMatchReviewApiConstants.ReviewerGroupAlias).List()).Value!.Items.Single().ImageUrl);
    }

    [Fact]
    public async Task Removing_needs_a_note_and_the_note_sticks()
    {
        await AddEntryAsync();
        var controller = ControllerFor(ProfileMatchReviewApiConstants.ReviewerGroupAlias);

        Assert.Equal(400, Assert.IsType<ObjectResult>((await controller.Reject(_entryId, new RejectActivityEntryRequest("  "))).Result).StatusCode);
        Assert.Equal(1, (await _service.ListAsync(ActivityEntryState.Verified, 0, 10)).Total);

        var removed = (await controller.Reject(_entryId, new RejectActivityEntryRequest("Not your page."))).Value!;

        Assert.Equal(ActivityEntryState.Rejected, removed.State);
        Assert.Equal("Not your page.", removed.RejectionReason);
        Assert.IsType<NotFoundResult>((await controller.Reject(_entryId, new RejectActivityEntryRequest("Again."))).Result);

        var restored = (await controller.Verify(_entryId)).Value!;
        Assert.Equal(ActivityEntryState.Verified, restored.State);
        Assert.Null(restored.RejectionReason);

        var removedAgain = (await controller.Reject(_entryId, new RejectActivityEntryRequest("Changed my mind."))).Value!;
        Assert.Equal(ActivityEntryState.Rejected, removedAgain.State);
        Assert.Equal("Changed my mind.", removedAgain.RejectionReason);
    }
}
