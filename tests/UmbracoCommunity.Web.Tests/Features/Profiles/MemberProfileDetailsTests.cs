using Microsoft.EntityFrameworkCore;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Routing;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using UmbracoCommunity.Web.Features.OpenBadges.Models;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class MemberProfileDetailsTests : IDisposable
{
    private const string Handle = "octocat";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly MemberProfileDataProvider _provider;

    public MemberProfileDetailsTests()
    {
        _store = new MemberProfileStore(_database);
        _provider = new MemberProfileDataProvider(
            _store,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<Umbraco.Cms.Core.Media.IImageUrlGenerator>()),
            TestImageProxy.Create());
    }

    public void Dispose() => _database.Dispose();

    private async Task<Guid> CreateVisibleProfileAsync()
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, Handle, "The Octocat");
        await _store.CompleteOnboardingAsync(memberKey);
        await _store.SetProfileVisibleAsync(memberKey, true);
        return memberKey;
    }

    [Fact]
    public async Task A_headline_is_stored_trimmed_and_shown_on_the_profile()
    {
        var memberKey = await CreateVisibleProfileAsync();

        var updated = await _store.UpdateHeadlineAsync(memberKey, "  Umbraco developer  ");

        Assert.Equal("Umbraco developer", updated!.Headline);
        Assert.Equal("Umbraco developer", (await _provider.GetProfileAsync(Handle))!.Identity.Headline);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Clearing_the_headline_stores_null(string? headline)
    {
        var memberKey = await CreateVisibleProfileAsync();
        await _store.UpdateHeadlineAsync(memberKey, "Umbraco developer");

        var updated = await _store.UpdateHeadlineAsync(memberKey, headline);

        Assert.Null(updated!.Headline);
        Assert.Null((await _store.GetByMemberKeyAsync(memberKey))!.Headline);
        Assert.Null((await _provider.GetProfileAsync(Handle))!.Identity.Headline);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n ")]
    public async Task Clearing_the_bio_stores_null(string? bio)
    {
        var memberKey = await CreateVisibleProfileAsync();
        await _store.UpdateBioAsync(memberKey, "My own words");

        var updated = await _store.UpdateBioAsync(memberKey, bio);

        Assert.Null(updated!.Bio);
        Assert.Null((await _store.GetByMemberKeyAsync(memberKey))!.Bio);
    }

    [Fact]
    public async Task Updating_an_unknown_member_returns_null()
    {
        await CreateVisibleProfileAsync();

        Assert.Null(await _store.UpdateHeadlineAsync(Guid.NewGuid(), "Hello"));
        Assert.Null(await _store.UpdateDisplayNameAsync(Guid.NewGuid(), "Hello"));
        Assert.Null(await _store.UpdateBioAsync(Guid.NewGuid(), "Hello"));
    }

    [Fact]
    public async Task The_profile_never_shows_the_GitHub_bio_or_company_when_the_member_has_none_of_their_own()
    {
        var memberKey = await CreateVisibleProfileAsync();

        await _store.SetGitHubDefaultsAsync(memberKey, "Bio from GitHub", "umbraco", DateTime.UtcNow);

        var identity = (await _provider.GetProfileAsync(Handle))!.Identity;
        Assert.Null(identity.Bio);
        Assert.Null(identity.Headline);
    }

    [Fact]
    public async Task Clearing_the_bio_and_headline_hides_them_rather_than_showing_the_GitHub_ones()
    {
        var memberKey = await CreateVisibleProfileAsync();
        await _store.SetGitHubDefaultsAsync(memberKey, "Bio from GitHub", "umbraco", DateTime.UtcNow);
        await _store.UpdateBioAsync(memberKey, "My own words");
        await _store.UpdateHeadlineAsync(memberKey, "Umbraco developer");
        Assert.Equal("My own words", (await _provider.GetProfileAsync(Handle))!.Identity.Bio);

        await _store.UpdateBioAsync(memberKey, "");
        await _store.UpdateHeadlineAsync(memberKey, " ");

        var identity = (await _provider.GetProfileAsync(Handle))!.Identity;
        Assert.Null(identity.Bio);
        Assert.Null(identity.Headline);
        Assert.Empty(ProfileSeo.Description(identity));
    }

    [Fact]
    public async Task A_profile_with_no_bio_anywhere_has_a_null_bio()
    {
        await CreateVisibleProfileAsync();

        Assert.Null((await _provider.GetProfileAsync(Handle))!.Identity.Bio);
    }

    [Fact]
    public async Task Details_do_not_make_a_hidden_profile_visible()
    {
        var memberKey = await CreateVisibleProfileAsync();
        await _store.SetProfileVisibleAsync(memberKey, false);

        await _store.UpdateHeadlineAsync(memberKey, "Umbraco developer");
        await _store.UpdateBioAsync(memberKey, "My own words");

        Assert.Null(await _provider.GetProfileAsync(Handle));
        Assert.Equal("Umbraco developer", (await _provider.GetProfileAsync(Handle, includeHidden: true))!.Identity.Headline);
    }

    [Fact]
    public async Task The_account_header_shows_no_headline_or_bio_once_they_are_cleared()
    {
        var memberKey = await CreateVisibleProfileAsync();
        await _store.SetGitHubDefaultsAsync(memberKey, "Bio from GitHub", "umbraco", DateTime.UtcNow);
        await _store.UpdateHeadlineAsync(memberKey, "Umbraco developer");
        await _store.UpdateHeadlineAsync(memberKey, null);
        var eligibility = new Mock<IMvpBadgeEligibility>();
        eligibility.Setup(e => e.GetStatusAsync(Handle, It.IsAny<CancellationToken>())).ReturnsAsync(MvpStatus.None);

        var identity = await new AccountProfileIdentityService(_provider, eligibility.Object).GetAsync(Handle);

        Assert.Null(identity!.Headline);
        Assert.Null(identity.Bio);
    }

    [Fact]
    public async Task Filling_missing_profile_text_only_fills_fields_that_are_still_empty()
    {
        var memberKey = await CreateVisibleProfileAsync();
        await _store.UpdateHeadlineAsync(memberKey, "Umbraco developer");

        var updated = await _store.FillMissingProfileTextAsync(memberKey, "Octo", "umbraco", "Bio");

        Assert.Equal("Umbraco developer", updated!.Headline);
        Assert.Equal("Bio", updated.Bio);
        Assert.Equal("Octo", updated.DisplayNameOverride);
    }

    [Fact]
    public async Task A_display_name_is_stored_trimmed_and_shown_on_the_profile()
    {
        var memberKey = await CreateVisibleProfileAsync();

        var updated = await _store.UpdateDisplayNameAsync(memberKey, "  Octo  ");

        Assert.Equal("Octo", updated!.DisplayNameOverride);
        Assert.Equal("The Octocat", updated.DisplayName);
        Assert.Equal("Octo", (await _provider.GetProfileAsync(Handle))!.Identity.DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task The_store_refuses_an_empty_display_name(string displayName)
    {
        var memberKey = await CreateVisibleProfileAsync();
        await _store.UpdateDisplayNameAsync(memberKey, "Octo");

        var act = () => _store.UpdateDisplayNameAsync(memberKey, displayName);

        await Assert.ThrowsAnyAsync<ArgumentException>(act);
        Assert.Equal("Octo", (await _provider.GetProfileAsync(Handle))!.Identity.DisplayName);
    }
}
