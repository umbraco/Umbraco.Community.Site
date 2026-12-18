using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Blocking;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Blocking;

/// <summary>
/// Blocking an account: what a moderator can type, how the block is stored (GitHub id when the member's login is known,
/// else the handle), what it hides, how it is matched (id, handle without case, member key) and that the profile
/// disappears from the data provider and the visible profiles list, for its owner too.
/// </summary>
public class BlockedAccountServiceTests : IDisposable
{
    private const string GitHubUserId = "583231";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _profiles;
    private readonly BlockedAccountStore _store;
    private readonly BlockedAccounts _blockedAccounts;
    private readonly Mock<IExternalLoginWithKeyService> _externalLogins = new();
    private readonly Mock<IMemberManager> _memberManager = new();

    public BlockedAccountServiceTests()
    {
        _profiles = new MemberProfileStore(_database);
        _store = new BlockedAccountStore(_database);
        _blockedAccounts = new BlockedAccounts(_database, TimeProvider.System, NullLogger<BlockedAccounts>.Instance);
        _externalLogins.Setup(s => s.GetExternalLogins(It.IsAny<Guid>())).Returns([]);
    }

    public void Dispose() => _database.Dispose();

    private BlockedAccountService CreateService() => new(
        _store,
        _profiles,
        _externalLogins.Object,
        _memberManager.Object,
        _blockedAccounts,
        AppCaches.NoCache,
        TimeProvider.System,
        NullLogger<BlockedAccountService>.Instance);

    private async Task MigrateAsync()
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
    }

    private async Task<Guid> AddShownProfileAsync(string handle, bool withGitHubLogin = true)
    {
        await MigrateAsync();
        var memberKey = Guid.NewGuid();
        await _profiles.GetOrStartOnboardingAsync(memberKey, handle, "Spam Account");
        await _profiles.CompleteOnboardingAsync(memberKey);
        await _profiles.SetProfileVisibleAsync(memberKey, true);
        if (withGitHubLogin)
        {
            var login = new Mock<IIdentityUserLogin>();
            login.SetupGet(l => l.LoginProvider).Returns(GitHubExternalLoginProviderOptions.SchemeName);
            login.SetupGet(l => l.ProviderKey).Returns(GitHubUserId);
            _externalLogins.Setup(s => s.GetExternalLogins(memberKey)).Returns([login.Object]);
        }

        return memberKey;
    }

    private MemberProfileDataProvider CreateProvider() => new(
        _profiles,
        new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<IImageUrlGenerator>()),
        TestImageProxy.Create(),
        blockedAccounts: _blockedAccounts);

    [Theory]
    [InlineData("cloudlifttech", "cloudlifttech")]
    [InlineData("  @cloudlifttech ", "cloudlifttech")]
    [InlineData("https://community.umbraco.com/p/cloudlifttech/", "cloudlifttech")]
    [InlineData("https://community.umbraco.com/p/cloudlifttech?tab=x#top", "cloudlifttech")]
    [InlineData("https://github.com/CloudLiftTech", "CloudLiftTech")]
    [InlineData("/p/cloudlifttech/", "cloudlifttech")]
    [InlineData("cloud-lift-2", "cloud-lift-2")]
    public void Finds_the_handle_in_what_a_moderator_typed(string input, string expected) =>
        Assert.Equal(expected, BlockedAccountService.ParseHandle(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://community.umbraco.com/")]
    [InlineData("not a handle")]
    [InlineData("-leading-hyphen")]
    [InlineData("javascript:alert(1)")]
    public void Refuses_input_without_a_valid_handle(string? input) =>
        Assert.Null(BlockedAccountService.ParseHandle(input));

    [Fact]
    public async Task Blocking_a_profile_stores_the_github_id_and_hides_the_profile_everywhere()
    {
        var memberKey = await AddShownProfileAsync("cloudlifttech");
        await _profiles.SetListedInDirectoryAsync(memberKey, true);

        var result = await CreateService().BlockAsync("https://community.umbraco.com/p/cloudlifttech/", "Spam links", "Moderator");

        Assert.Equal(BlockAccountStatus.Blocked, result.Status);
        Assert.True(result.FoundProfile);
        var block = Assert.Single(await _store.ListAsync());
        Assert.Equal(GitHubUserId, block.GitHubUserId);
        Assert.Equal("cloudlifttech", block.GitHubHandle);
        Assert.Equal(memberKey, block.MemberKey);
        Assert.Equal("Spam links", block.Reason);
        Assert.Equal("Moderator", block.BlockedBy);

        var profile = await _profiles.GetByMemberKeyAsync(memberKey);
        Assert.False(profile!.IsProfileVisible);
        Assert.False(profile.IsListedInDirectory);
        Assert.NotNull(profile); // Nothing is deleted.
    }

    [Fact]
    public async Task Blocking_without_a_profile_or_member_blocks_the_handle_only()
    {
        await MigrateAsync();

        var result = await CreateService().BlockAsync("@gone-spammer", null, "Moderator");

        Assert.Equal(BlockAccountStatus.Blocked, result.Status);
        Assert.False(result.FoundProfile);
        var block = Assert.Single(await _store.ListAsync());
        Assert.Null(block.GitHubUserId);
        Assert.Null(block.MemberKey);
        Assert.Equal("gone-spammer", block.GitHubHandle);
        Assert.True(await _blockedAccounts.IsBlockedAsync(gitHubUserId: null, handle: "Gone-Spammer"));
    }

    [Fact]
    public async Task Blocking_twice_keeps_one_block()
    {
        await AddShownProfileAsync("cloudlifttech");
        var service = CreateService();

        await service.BlockAsync("cloudlifttech", null, null);
        var again = await service.BlockAsync("CLOUDLIFTTECH", "again", null);

        Assert.Equal(BlockAccountStatus.AlreadyBlocked, again.Status);
        Assert.Single(await _store.ListAsync());
    }

    [Fact]
    public async Task Invalid_input_blocks_nothing()
    {
        await MigrateAsync();

        var result = await CreateService().BlockAsync("https://community.umbraco.com/", null, null);

        Assert.Equal(BlockAccountStatus.InvalidHandle, result.Status);
        Assert.Empty(await _store.ListAsync());
    }

    [Fact]
    public async Task A_block_matches_the_github_id_after_a_rename_and_the_handle_without_case()
    {
        var memberKey = await AddShownProfileAsync("cloudlifttech");
        await CreateService().BlockAsync("cloudlifttech", null, null);

        Assert.True(await _blockedAccounts.IsBlockedAsync(GitHubUserId, "a-new-handle"));
        Assert.True(await _blockedAccounts.IsBlockedAsync(null, "CloudLiftTech"));
        Assert.True(await _blockedAccounts.IsBlockedMemberAsync(memberKey));
        Assert.False(await _blockedAccounts.IsBlockedAsync("1", "someone-else"));
        Assert.False(await _blockedAccounts.IsBlockedMemberAsync(Guid.NewGuid(), "someone-else"));
    }

    [Fact]
    public async Task A_handle_only_block_matches_a_member_by_the_handle_on_their_profile()
    {
        await MigrateAsync();
        await _store.AddAsync(new BlockedAccountEntity { GitHubHandle = "cloudlifttech", BlockedUtc = DateTime.UtcNow });
        var memberKey = await AddShownProfileAsync("CloudLiftTech", withGitHubLogin: false);

        Assert.True(await _blockedAccounts.IsBlockedMemberAsync(memberKey));
    }

    [Fact]
    public async Task A_handle_only_block_learns_the_github_id()
    {
        await MigrateAsync();
        await _store.AddAsync(new BlockedAccountEntity { GitHubHandle = "cloudlifttech", BlockedUtc = DateTime.UtcNow });

        Assert.Equal(1, await _store.AttachGitHubUserIdAsync("CloudLiftTech", GitHubUserId));
        _blockedAccounts.Changed();

        Assert.True(await _blockedAccounts.IsBlockedAsync(GitHubUserId, "renamed"));
        Assert.Equal(0, await _store.AttachGitHubUserIdAsync("cloudlifttech", GitHubUserId));
    }

    [Fact]
    public async Task A_blocked_profile_is_gone_for_its_owner_too_even_if_shown_again()
    {
        var memberKey = await AddShownProfileAsync("cloudlifttech");
        await CreateService().BlockAsync("cloudlifttech", null, null);

        // Even if the row were switched back to shown, the block list decides.
        await _profiles.SetProfileVisibleAsync(memberKey, true);

        Assert.Null(await CreateProvider().GetProfileAsync("cloudlifttech"));
        Assert.Null(await CreateProvider().GetProfileAsync("cloudlifttech", includeHidden: true));
    }

    [Fact]
    public async Task Visible_profiles_leave_blocked_accounts_out()
    {
        var blocked = await AddShownProfileAsync("cloudlifttech");
        var other = await AddShownProfileAsync("octocat", withGitHubLogin: false);
        await CreateService().BlockAsync("cloudlifttech", null, null);
        await _profiles.SetProfileVisibleAsync(blocked, true);

        var contentQuery = new Mock<IPublishedContentQuery>();
        contentQuery.Setup(q => q.ContentAtRoot()).Returns([]);
        var visible = new VisibleProfilesService(
            _profiles,
            new MemberAreaAccess(_memberManager.Object, contentQuery.Object, NullLogger<MemberAreaAccess>.Instance),
            _blockedAccounts);
        var tenant = new ProfileTenant(ShowsEnrichedSections: true, ProfilePageUrl: "/profiles/", SignInEnabled: true);

        var listed = await visible.ListAsync(tenant);
        var byKey = await visible.ListByMemberKeysAsync(tenant, [blocked, other]);

        Assert.Equal(["octocat"], listed.Select(p => p.Handle));
        Assert.Equal([other], byKey.Select(p => p.MemberKey));
    }

    [Fact]
    public async Task Unblocking_removes_the_block_but_leaves_the_profile_hidden()
    {
        var memberKey = await AddShownProfileAsync("cloudlifttech");
        var service = CreateService();
        var result = await service.BlockAsync("cloudlifttech", null, null);

        Assert.True(await service.UnblockAsync(result.Block!.Id));

        Assert.Empty(await _store.ListAsync());
        Assert.False(await _blockedAccounts.IsBlockedMemberAsync(memberKey, "cloudlifttech"));
        Assert.False((await _profiles.GetByMemberKeyAsync(memberKey))!.IsProfileVisible);
        Assert.False(await service.UnblockAsync(result.Block.Id));
    }

    [Fact]
    public async Task An_unreadable_block_list_fails_open()
    {
        // No migrations run: the table doesn't exist, so the read fails.
        var blockedAccounts = new BlockedAccounts(_database, TimeProvider.System, NullLogger<BlockedAccounts>.Instance);

        Assert.False(await blockedAccounts.IsBlockedAsync(GitHubUserId, "cloudlifttech"));
        Assert.True((await blockedAccounts.GetAsync()).IsEmpty);
    }
}
