using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class MemberProfileVisibilityTests : IDisposable
{
    private const string Handle = "octocat";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly MemberProfileDataProvider _provider;

    public MemberProfileVisibilityTests()
    {
        _store = new MemberProfileStore(_database);
        _provider = new MemberProfileDataProvider(
            _store,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<Umbraco.Cms.Core.Media.IImageUrlGenerator>()),
            TestImageProxy.Create());
    }

    public void Dispose() => _database.Dispose();

    private async Task MigrateAsync()
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
    }

    private async Task<Guid> CreateCompletedProfileAsync()
    {
        await MigrateAsync();

        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, Handle, "The Octocat");
        await _store.CompleteOnboardingAsync(memberKey);
        return memberKey;
    }

    [Fact]
    public async Task A_new_profile_starts_hidden()
    {
        var memberKey = await CreateCompletedProfileAsync();

        Assert.False((await _store.GetByMemberKeyAsync(memberKey))!.IsProfileVisible);
        Assert.Null(await _provider.GetProfileAsync(Handle));
    }

    [Fact]
    public async Task A_hidden_profile_is_returned_only_when_hidden_profiles_are_requested()
    {
        await CreateCompletedProfileAsync();

        Assert.Null(await _provider.GetProfileAsync(Handle, includeHidden: false));

        var profile = await _provider.GetProfileAsync(Handle, includeHidden: true);
        Assert.NotNull(profile);
        Assert.Equal(Handle, profile!.Handle);
    }

    [Fact]
    public async Task Showing_a_profile_makes_it_visible_to_everyone()
    {
        var memberKey = await CreateCompletedProfileAsync();

        var updated = await _store.SetProfileVisibleAsync(memberKey, true);

        Assert.True(updated);
        Assert.NotNull(await _provider.GetProfileAsync(Handle));
    }

    [Fact]
    public async Task Hiding_a_shown_profile_returns_it_as_null_again()
    {
        var memberKey = await CreateCompletedProfileAsync();
        await _store.SetProfileVisibleAsync(memberKey, true);

        await _store.SetProfileVisibleAsync(memberKey, false);

        Assert.Null(await _provider.GetProfileAsync(Handle));
        Assert.NotNull(await _provider.GetProfileAsync(Handle, includeHidden: true));
    }

    [Fact]
    public async Task An_unfinished_onboarding_is_never_returned_even_when_hidden_profiles_are_requested()
    {
        await MigrateAsync();
        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, Handle, "The Octocat");
        await _store.SetProfileVisibleAsync(memberKey, true);

        Assert.Null(await _provider.GetProfileAsync(Handle, includeHidden: true));
    }

    [Fact]
    public async Task Changing_visibility_for_an_unknown_member_reports_no_change()
    {
        await CreateCompletedProfileAsync();

        Assert.False(await _store.SetProfileVisibleAsync(Guid.NewGuid(), true));
        Assert.Null(await _provider.GetProfileAsync(Handle));
    }

    [Fact]
    public async Task The_migration_keeps_existing_profiles_visible()
    {
        await using (var context = _database.CreateDbContext())
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync("20260722100000_RenamePlatformSyncColumns");

            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO MemberProfiles (MemberKey, GitHubHandle, DisplayName, OnboardingStatus, CreatedUtc, UpdatedUtc) " +
                "VALUES ({0}, {1}, {2}, {3}, {4}, {5})",
                Guid.NewGuid(), Handle, "The Octocat", (int)OnboardingStatus.Completed, DateTime.UtcNow, DateTime.UtcNow);

            await context.Database.MigrateAsync();
        }

        await using (var context = _database.CreateDbContext())
        {
            var entity = await context.MemberProfiles.SingleAsync();
            Assert.True(entity.IsProfileVisible);
        }

        Assert.NotNull(await _provider.GetProfileAsync(Handle));

        // A profile created after the migration still starts hidden.
        var newMemberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(newMemberKey, "hubot", "Hubot");
        await _store.CompleteOnboardingAsync(newMemberKey);
        Assert.False((await _store.GetByMemberKeyAsync(newMemberKey))!.IsProfileVisible);
        Assert.Null(await _provider.GetProfileAsync("hubot"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task While_sign_in_is_off_only_an_early_access_members_profile_exists(bool inEarlyAccess, bool expectProfile)
    {
        var memberKey = await CreateCompletedProfileAsync();
        await _store.SetProfileVisibleAsync(memberKey, true);

        var member = new MemberIdentityUser { UserName = Handle };
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.FindByNameAsync(Handle)).ReturnsAsync(member);
        memberManager.Setup(m => m.GetRolesAsync(member))
            .ReturnsAsync(inEarlyAccess ? [ProfileAccessService.EarlyAccessGroupName] : ["Community Members"]);
        var contentQuery = new Mock<IPublishedContentQuery>();
        contentQuery.Setup(q => q.ContentAtRoot()).Returns([]); // no tenant has member sign-in switched on

        var provider = new MemberProfileDataProvider(
            _store,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<Umbraco.Cms.Core.Media.IImageUrlGenerator>()),
            TestImageProxy.Create(),
            memberAreaAccess: new MemberAreaAccess(memberManager.Object, contentQuery.Object, NullLogger<MemberAreaAccess>.Instance));

        Assert.Equal(expectProfile, await provider.GetProfileAsync(Handle) != null);
        Assert.Equal(expectProfile, await provider.GetProfileAsync(Handle, includeHidden: true) != null);
    }
}
