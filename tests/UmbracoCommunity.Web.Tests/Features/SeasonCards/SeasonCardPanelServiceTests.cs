using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Web;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Data;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardPanelServiceTests : IDisposable
{
    private const string Owner = "octocat";
    private static readonly Uri BaseUri = new("https://community.example/");

    private readonly SeasonCardTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private async Task<SeasonCardPanelService> ServiceAsync(string? signedInHandle, bool enabled = true)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var member = signedInHandle != null ? new MemberIdentityUser { Id = Guid.NewGuid().ToString(), UserName = signedInHandle } : null;
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(member != null);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        memberManager.Setup(m => m.GetRolesAsync(It.IsAny<MemberIdentityUser>())).ReturnsAsync([]);

        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        var options = new TestOptionsMonitor<SeasonCardOptions>(new SeasonCardOptions { Enabled = enabled });
        var access = new SeasonCardAccessService(
            options,
            clock,
            memberManager.Object,
            NullLogger<SeasonCardAccessService>.Instance);
        var seasonCards = new SeasonCardService(
            new SeasonCardStore(_database),
            new MemberProfileStore(_database),
            Mock.Of<ISeasonCardProfileSource>(),
            Mock.Of<ISeasonCardGenerator>(),
            new RandomSeasonCardAnimalGroupPicker(),
            new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            options,
            clock,
            NullLogger<SeasonCardService>.Instance);
        var tenant = new SeasonCardTenant(Mock.Of<IUmbracoContextFactory>(), Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>());

        return new SeasonCardPanelService(memberManager.Object, access, seasonCards, tenant);
    }

    [Fact]
    public async Task A_signed_in_member_gets_their_section_on_the_account_page()
    {
        var service = await ServiceAsync(Owner);

        var panel = await service.ForCurrentMemberAsync(Mock.Of<IPublishedContent>(), BaseUri, CancellationToken.None);

        Assert.NotNull(panel);
        Assert.Empty(panel!.Cards);
        Assert.Equal(3, panel.CardsLeft);
        Assert.Equal(3, panel.MaxCards);
    }

    [Fact]
    public async Task A_visitor_gets_nothing()
    {
        var service = await ServiceAsync(null);

        Assert.Null(await service.ForCurrentMemberAsync(Mock.Of<IPublishedContent>(), BaseUri, CancellationToken.None));
    }

    [Fact]
    public async Task Nobody_gets_it_while_the_feature_is_off()
    {
        var service = await ServiceAsync(Owner, enabled: false);

        Assert.Null(await service.ForCurrentMemberAsync(Mock.Of<IPublishedContent>(), BaseUri, CancellationToken.None));
    }

    [Fact]
    public void The_section_lists_the_cards_as_given_each_with_its_own_share_link_and_counts_what_is_left()
    {
        SeasonCardEntity Card(int number, string animal) => new()
        {
            Number = number,
            AnimalName = animal,
            Reason = "You are kind.",
            Svg = "<svg viewBox=\"0 0 400 400\" xmlns=\"http://www.w3.org/2000/svg\"><circle cx=\"1\" cy=\"1\" r=\"1\" fill=\"#f79c37\" /></svg>",
            ShareId = $"share-{number}",
        };

        var panel = SeasonCardPanelService.Panel([Card(2, "Owl"), Card(1, "Fox")], 3, shareId => $"https://community.example/wrapped/{shareId}");

        Assert.Equal(new[] { "Owl", "Fox" }, panel.Cards.Select(c => c.AnimalName));
        Assert.Equal(new[] { "https://community.example/wrapped/share-2", "https://community.example/wrapped/share-1" }, panel.Cards.Select(c => c.ShareUrl));
        Assert.Equal(1, panel.CardsLeft);
        Assert.Equal(0, SeasonCardPanelService.Panel([Card(3, "Hare"), Card(2, "Owl"), Card(1, "Fox")], 3, _ => null).CardsLeft);
    }

    [Fact]
    public void While_a_card_is_drawn_the_section_says_so()
    {
        Assert.True(SeasonCardPanelService.Panel([], 3, _ => null, isDrawing: true).IsDrawing);
        Assert.False(SeasonCardPanelService.Panel([], 3, _ => null).IsDrawing);
    }
}
