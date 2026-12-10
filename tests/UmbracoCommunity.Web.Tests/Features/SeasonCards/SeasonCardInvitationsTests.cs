using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Web.Common.Security;
using UmbracoCommunity.Web.Controllers;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Members.SignUp;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Data;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardInvitationsTests : IDisposable
{
    private const string AccountUrl = "/account/";
    private const string OnboardingUrl = "/onboarding/";

    private readonly SeasonCardTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Theory]
    [InlineData("/account/", "/account/#season-card")]
    [InlineData("/account/#profile", "/account/#season-card")]
    [InlineData("https://community.umbraco.com/account/", "https://community.umbraco.com/account/#season-card")]
    public void WrappedUrl_points_at_the_account_page_panel(string accountUrl, string expected) =>
        Assert.Equal(expected, SeasonCardInvitations.WrappedUrl(accountUrl));

    [Fact]
    public void A_member_gets_make_my_card_to_their_account_panel()
    {
        var cta = SeasonCardInvitations.ForMember(seasonOpen: true, memberAreaOpen: true, hasCard: false, AccountUrl);

        Assert.NotNull(cta);
        Assert.True(cta.IsSignedIn);
        Assert.Equal("/account/#season-card", cta.PrimaryUrl);
        Assert.Null(cta.SecondaryUrl);
    }

    [Theory]
    [InlineData(false, true, false, AccountUrl)]
    [InlineData(true, false, false, AccountUrl)]
    [InlineData(true, true, true, AccountUrl)]
    [InlineData(true, true, false, null)]
    [InlineData(true, true, false, "")]
    public void A_member_gets_nothing_outside_the_season_with_the_member_area_closed_once_they_have_a_card_or_without_an_account_page(
        bool seasonOpen, bool memberAreaOpen, bool hasCard, string? accountUrl) =>
        Assert.Null(SeasonCardInvitations.ForMember(seasonOpen, memberAreaOpen, hasCard, accountUrl));

    [Fact]
    public void A_visitor_gets_sign_up_and_sign_in_links_that_come_back_to_the_wrapped_panel()
    {
        var cta = SeasonCardInvitations.ForVisitor(seasonOpen: true, signInEnabled: true, OnboardingUrl, AccountUrl);

        Assert.NotNull(cta);
        Assert.False(cta.IsSignedIn);
        Assert.Equal("/onboarding/?returnUrl=%2Faccount%2F%23season-card#create-profile", cta.PrimaryUrl);
        Assert.Equal("/onboarding/?returnUrl=%2Faccount%2F%23season-card", cta.SecondaryUrl);
    }

    [Fact]
    public void A_visitor_on_a_tenant_with_a_domain_still_gets_a_local_return_url()
    {
        var cta = SeasonCardInvitations.ForVisitor(true, true, "https://codegarden.umbraco.com/onboarding/", "https://codegarden.umbraco.com/account/");

        Assert.Equal("https://codegarden.umbraco.com/onboarding/?returnUrl=%2Faccount%2F%23season-card", cta!.SecondaryUrl);
    }

    [Theory]
    [InlineData(false, true, OnboardingUrl, AccountUrl)]
    [InlineData(true, false, OnboardingUrl, AccountUrl)]
    [InlineData(true, true, null, AccountUrl)]
    [InlineData(true, true, OnboardingUrl, null)]
    public void A_visitor_gets_nothing_outside_the_season_with_sign_in_off_or_without_the_pages(
        bool seasonOpen, bool signInEnabled, string? onboardingUrl, string? accountUrl) =>
        Assert.Null(SeasonCardInvitations.ForVisitor(seasonOpen, signInEnabled, onboardingUrl, accountUrl));

    [Fact]
    public void The_return_url_keeps_its_fragment_through_the_onboarding_page_query()
    {
        var link = SeasonCardInvitations.ForVisitor(true, true, OnboardingUrl, AccountUrl)!.PrimaryUrl;

        // What OnboardingPageController reads back from the query string (the browser drops the #create-profile part).
        var query = QueryHelpers.ParseQuery(new Uri("https://example.com" + link).Query);

        Assert.Equal("/account/#season-card", SignInLinks.LocalReturnUrl(query[SignInLinks.ReturnUrlParameter]));
    }

    [Fact]
    public void The_return_url_keeps_its_fragment_through_the_external_login_callback()
    {
        var dataProtection = new EphemeralDataProtectionProvider();
        var controller = new GitHubSignInController(null!, null!, null!, null!, dataProtection, null!, null!, TimeProvider.System, NullLogger<GitHubSignInController>.Instance);

        var callback = controller.CallbackUrl(OnboardingUrl, "/account/#season-card");

        // The URL must not end at the fragment: the whole return URL is inside the encrypted ufprt value.
        Assert.DoesNotContain('#', callback);
        var ufprt = QueryHelpers.ParseQuery(new Uri("https://example.com" + callback).Query)["ufprt"].ToString();
        var routeValues = QueryHelpers.ParseQuery("?" + EncryptionHelper.Decrypt(ufprt, dataProtection));
        Assert.Equal("/account/#season-card", routeValues["returnUrl"].ToString());
    }

    [Fact]
    public async Task The_menu_link_is_new_until_the_member_has_made_a_card()
    {
        await MigrateAsync();
        var memberKey = Guid.NewGuid();
        var invitations = Invitations(new SeasonCardStore(_database));

        var before = await invitations.MenuLinkAsync(memberKey, 2026, AccountUrl);
        Assert.Equal(new SeasonCardMenuLink("/account/#season-card", IsNew: true), before);

        await new SeasonCardStore(_database).AddOrGetExistingAsync(new SeasonCardEntity
        {
            MemberKey = memberKey,
            SeasonYear = 2026,
            Number = 1,
            AnimalName = "Otter",
            Reason = "Playful and helpful.",
            Svg = "<svg/>",
            ShareId = SeasonCardService.NewShareId(),
            CreatedUtc = DateTime.UtcNow,
        });

        // Uncached (no runtime cache in this test), so the new card is seen at once.
        Assert.False((await invitations.MenuLinkAsync(memberKey, 2026, AccountUrl)).IsNew);
    }

    [Fact]
    public async Task The_menu_link_is_not_marked_new_when_the_cards_cannot_be_read()
    {
        var failingFactory = new Mock<IDbContextFactory<MemberProfilesDbContext>>();
        failingFactory
            .Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database unavailable"));
        var invitations = Invitations(new SeasonCardStore(failingFactory.Object));

        var link = await invitations.MenuLinkAsync(Guid.NewGuid(), 2026, AccountUrl);

        Assert.Equal(new SeasonCardMenuLink("/account/#season-card", IsNew: false), link);
    }

    [Theory]
    [InlineData(2026, 12, 20, true, 2026)]
    [InlineData(2027, 1, 31, true, 2026)]
    [InlineData(2026, 11, 30, true, null)]
    [InlineData(2026, 12, 20, false, null)]
    public void CurrentSeasonYear_has_no_late_access(int year, int month, int day, bool enabled, int? expected)
    {
        var access = new SeasonCardAccessService(
            new TestOptionsMonitor<SeasonCardOptions>(new SeasonCardOptions { Enabled = enabled }),
            new FixedTimeProvider(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero)),
            Mock.Of<IMemberManager>(),
            NullLogger<SeasonCardAccessService>.Instance);

        Assert.Equal(expected, access.CurrentSeasonYear());
    }

    private async Task MigrateAsync()
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
    }

    private SeasonCardInvitations Invitations(SeasonCardStore store)
    {
        var options = new TestOptionsMonitor<SeasonCardOptions>(new SeasonCardOptions());
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        var memberManager = Mock.Of<IMemberManager>();
        var seasonCards = new SeasonCardService(
            store,
            new MemberProfileStore(_database),
            Mock.Of<ISeasonCardProfileSource>(),
            Mock.Of<ISeasonCardGenerator>(),
            Mock.Of<ISeasonCardAnimalGroupPicker>(),
            AppCaches.NoCache,
            options,
            clock,
            NullLogger<SeasonCardService>.Instance);

        return new SeasonCardInvitations(
            memberManager,
            new MemberAreaAccess(memberManager, Mock.Of<IPublishedContentQuery>(), NullLogger<MemberAreaAccess>.Instance),
            new SeasonCardAccessService(options, clock, memberManager, NullLogger<SeasonCardAccessService>.Instance),
            seasonCards,
            Mock.Of<IPublishedUrlProvider>(),
            NullLogger<SeasonCardInvitations>.Instance);
    }
}
