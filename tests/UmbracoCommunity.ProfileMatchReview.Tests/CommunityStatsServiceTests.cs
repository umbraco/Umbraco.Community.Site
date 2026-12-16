using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.ProfileMatchReview.CommunityStats;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Mvp.Models;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Data;
using Xunit;

namespace UmbracoCommunity.ProfileMatchReview.Tests;

public class CommunityStatsServiceTests : IDisposable
{
    private readonly ProfileMatchReviewTestDatabase _database = new();
    private readonly MemoryCache _memoryCache = new(new MemoryCacheOptions());
    private readonly Mock<ITeammateLookup> _lookup = new();
    private readonly HashSet<Guid> _hqGroup = [];
    private int _shareId;

    public CommunityStatsServiceTests()
    {
        _lookup.Setup(l => l.IsTeammateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
    }

    public void Dispose()
    {
        _memoryCache.Dispose();
        _database.Dispose();
    }

    /// <summary>The service on 11-12-2026 (Copenhagen), in the 2026 Wrapped season.</summary>
    private CommunityStatsService CreateService(DateTimeOffset? now = null)
    {
        var mvp = new Mock<IMvpDataService>();
        IReadOnlyList<MvpYear> years =
        [
            new(2025, [new MvpMember("Past", false, "", null, "past-mvp")]),
            new(2026, [new MvpMember("Current", false, "", null, "current-mvp")]),
        ];
        mvp.Setup(m => m.GetAll()).Returns(years);
        mvp.Setup(m => m.GetLatest()).Returns(years[^1]);

        var hqGroup = new Mock<IHqMemberGroupReader>();
        hqGroup.Setup(r => r.GetMembersInGroupAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> keys, CancellationToken _) => keys.Where(_hqGroup.Contains).ToHashSet());

        var teammates = new TeammateStatusCache(
            _memoryCache,
            _lookup.Object,
            Mock.Of<IHostApplicationLifetime>(l => l.ApplicationStopping == CancellationToken.None),
            NullLogger<TeammateStatusCache>.Instance,
            new TeammateStatusCacheOptions { RequestBudget = TimeSpan.FromMilliseconds(200) });

        var options = new Mock<IOptionsMonitor<SeasonCardOptions>>();
        options.SetupGet(o => o.CurrentValue).Returns(new SeasonCardOptions());
        var access = new SeasonCardAccessService(
            options.Object,
            new FixedTime(now ?? new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero)),
            Mock.Of<IMemberManager>(),
            NullLogger<SeasonCardAccessService>.Instance);

        return new CommunityStatsService(
            new CommunityStatsStore(_database),
            mvp.Object,
            hqGroup.Object,
            teammates,
            Mock.Of<ICommunityProfilePageUrl>(u =>
                u.Get() == "https://community.example/p/" && u.GetWrappedUrl() == "https://community.example/wrapped/"),
            access,
            options.Object);
    }

    private async Task<Guid> AddProfileAsync(string handle, DateTime createdUtc, bool completed = true, bool visible = true, string? ownName = null)
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
        var key = Guid.NewGuid();
        context.MemberProfiles.Add(new MemberProfileEntity
        {
            MemberKey = key,
            GitHubHandle = handle,
            Slug = handle.ToLowerInvariant(),
            DisplayName = handle,
            DisplayNameOverride = ownName,
            OnboardingStatus = completed ? OnboardingStatus.Completed : OnboardingStatus.InProgress,
            OnboardingCompletedUtc = completed ? createdUtc.AddMinutes(1) : null,
            IsProfileVisible = visible,
            CreatedUtc = createdUtc,
            UpdatedUtc = createdUtc,
        });
        await context.SaveChangesAsync();
        return key;
    }

    private async Task<string> AddCardAsync(Guid memberKey, int seasonYear, int number, DateTime createdUtc, string animal = "Otter", string? kind = null)
    {
        await using var context = _database.CreateDbContext();
        var shareId = $"share{++_shareId}";
        context.SeasonCards.Add(new SeasonCardEntity
        {
            MemberKey = memberKey,
            SeasonYear = seasonYear,
            Number = number,
            AnimalName = animal,
            AnimalKind = kind,
            Reason = "Reason",
            Svg = "<svg/>",
            ShareId = shareId,
            CreatedUtc = createdUtc,
        });
        await context.SaveChangesAsync();
        return shareId;
    }

    [Fact]
    public async Task Counts_the_cards_of_the_latest_season_only()
    {
        var maker = await AddProfileAsync("maker", new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc));
        await AddProfileAsync("no-cards", new DateTime(2026, 11, 21, 9, 0, 0, DateTimeKind.Utc));
        await AddCardAsync(maker, 2025, 1, new DateTime(2025, 12, 3, 8, 0, 0, DateTimeKind.Utc));
        var second = await AddCardAsync(maker, 2026, 2, new DateTime(2026, 12, 10, 14, 30, 0, DateTimeKind.Utc), "Heron", "Bird");
        var first = await AddCardAsync(maker, 2026, 1, new DateTime(2026, 12, 10, 10, 15, 0, DateTimeKind.Utc), "Otter");

        var stats = await CreateService().GetAsync();

        Assert.Equal(2026, stats.SeasonYear);
        var makerRow = Assert.Single(stats.Members, m => m.Handle == "maker");
        Assert.Equal(2, makerRow.WrappedCards);
        Assert.Equal(new DateTime(2026, 12, 10, 10, 15, 0), makerRow.FirstWrappedCardUtc);
        Assert.Equal([(1, "Otter", (string?)null, first), (2, "Heron", "Bird", second)], makerRow.Cards.Select(c => (c.Number, c.AnimalName, c.AnimalKind, c.ShareId)));
        Assert.Equal("https://community.example/wrapped/", stats.WrappedUrl);
        var other = Assert.Single(stats.Members, m => m.Handle == "no-cards");
        Assert.Equal(0, other.WrappedCards);
        Assert.Null(other.FirstWrappedCardUtc);
        Assert.Empty(other.Cards);
    }

    [Fact]
    public async Task Shows_the_profile_name_the_member_chose_else_the_GitHub_name()
    {
        await AddProfileAsync("renamed", new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc), ownName: "  Ada Lovelace ");
        await AddProfileAsync("as-github", new DateTime(2026, 11, 21, 9, 0, 0, DateTimeKind.Utc), ownName: " ");

        var stats = await CreateService().GetAsync();

        Assert.Equal("Ada Lovelace", Assert.Single(stats.Members, m => m.Handle == "renamed").Name);
        Assert.Equal("as-github", Assert.Single(stats.Members, m => m.Handle == "as-github").Name);
    }

    [Fact]
    public async Task Keeps_the_season_that_ended_until_the_next_one_starts()
    {
        var maker = await AddProfileAsync("maker", new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc));
        await AddCardAsync(maker, 2026, 1, new DateTime(2026, 12, 10, 10, 15, 0, DateTimeKind.Utc));

        var stats = await CreateService(new DateTimeOffset(2027, 6, 1, 12, 0, 0, TimeSpan.Zero)).GetAsync();

        Assert.Equal(2026, stats.SeasonYear);
        Assert.Equal(1, Assert.Single(stats.Members).WrappedCards);
    }

    [Fact]
    public async Task Lists_members_newest_first_with_their_groups()
    {
        await AddProfileAsync("current-mvp", new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        await AddProfileAsync("Past-MVP", new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc));
        var grouped = await AddProfileAsync("hq-by-group", new DateTime(2026, 11, 3, 0, 0, 0, DateTimeKind.Utc));
        await AddProfileAsync("hq-by-platform", new DateTime(2026, 11, 4, 0, 0, 0, DateTimeKind.Utc), completed: false, visible: false);
        _hqGroup.Add(grouped);
        _lookup.Setup(l => l.IsTeammateAsync("hq-by-platform", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var stats = await CreateService().GetAsync();

        Assert.Equal(["hq-by-platform", "hq-by-group", "Past-MVP", "current-mvp"], stats.Members.Select(m => m.Handle));
        Assert.Equal(HqStatus.Yes, stats.Members[0].Hq);
        Assert.Null(stats.Members[0].OnboardingCompletedUtc);
        Assert.Equal(HqStatus.Yes, stats.Members[1].Hq);
        Assert.Equal(MvpStatus.Past, stats.Members[2].Mvp);
        Assert.Equal(HqStatus.No, stats.Members[2].Hq);
        Assert.Equal(MvpStatus.Current, stats.Members[3].Mvp);
        Assert.Equal(2026, stats.CurrentMvpYear);
        Assert.Equal("https://community.example/p/", stats.ProfilePageUrl);
        Assert.Equal(0, stats.HqPending);
        Assert.Equal(0, stats.HqFailed);
    }

    [Fact]
    public async Task Hq_is_unknown_when_the_platform_does_not_answer()
    {
        await AddProfileAsync("failing", new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        await AddProfileAsync("slow", new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc));
        var never = new TaskCompletionSource<bool>();
        _lookup.Setup(l => l.IsTeammateAsync("failing", It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException());
        _lookup.Setup(l => l.IsTeammateAsync("slow", It.IsAny<CancellationToken>())).Returns(never.Task);

        var stats = await CreateService().GetAsync();

        Assert.All(stats.Members, m => Assert.Equal(HqStatus.Unknown, m.Hq));
        Assert.Equal(1, stats.HqPending);
        Assert.Equal(1, stats.HqFailed);
        never.SetResult(false);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
