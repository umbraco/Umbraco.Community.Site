using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.SeasonCards;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardSeasonTests
{
    private static readonly SeasonCardOptions Defaults = new();

    [Theory]
    [InlineData("2026-11-30", null)]
    [InlineData("2026-12-01", 2026)]
    [InlineData("2026-12-14", 2026)]
    [InlineData("2026-12-31", 2026)]
    [InlineData("2027-01-01", 2026)]
    [InlineData("2027-01-20", 2026)]
    [InlineData("2027-01-31", 2026)]
    [InlineData("2027-02-01", null)]
    [InlineData("2027-06-15", null)]
    [InlineData("2026-01-15", 2025)]
    public void The_default_season_runs_from_1_December_to_31_January_and_is_named_after_its_December(string date, int? expected)
    {
        Assert.Equal(expected, SeasonCardSeason.SeasonYearFor(DateOnly.Parse(date), Defaults));
    }

    [Theory]
    [InlineData("2026-03-31", null)]
    [InlineData("2026-04-01", 2026)]
    [InlineData("2026-04-30", 2026)]
    [InlineData("2026-05-01", null)]
    public void A_season_inside_one_year_is_named_after_that_year(string date, int? expected)
    {
        var april = new SeasonCardOptions { StartMonth = 4, StartDay = 1, EndMonth = 4, EndDay = 30 };

        Assert.Equal(expected, SeasonCardSeason.SeasonYearFor(DateOnly.Parse(date), april));
    }

    [Theory]
    [InlineData("2026-11-17", 2025)]
    [InlineData("2027-03-01", 2026)]
    [InlineData("2026-12-15", 2026)]
    public void The_latest_season_is_the_last_one_that_has_started(string date, int expected)
    {
        Assert.Equal(expected, SeasonCardSeason.LatestSeasonYear(DateOnly.Parse(date), Defaults));
    }

    [Fact]
    public void Nothing_is_available_while_the_feature_is_off()
    {
        var off = new SeasonCardOptions { Enabled = false };

        Assert.Null(SeasonCardSeason.AvailableSeasonYear(off, new DateOnly(2026, 12, 20), isInLateAccessGroup: true));
    }

    [Fact]
    public void Outside_the_season_only_the_late_access_group_gets_the_latest_season()
    {
        var november = new DateOnly(2026, 11, 17);

        Assert.Null(SeasonCardSeason.AvailableSeasonYear(Defaults, november, isInLateAccessGroup: false));
        Assert.Equal(2025, SeasonCardSeason.AvailableSeasonYear(Defaults, november, isInLateAccessGroup: true));
    }

    [Fact]
    public void In_season_everyone_gets_the_current_season()
    {
        Assert.Equal(2026, SeasonCardSeason.AvailableSeasonYear(Defaults, new DateOnly(2027, 1, 10), isInLateAccessGroup: false));
    }

    [Fact]
    public void The_switch_is_on_by_default()
    {
        Assert.True(new SeasonCardOptions().Enabled);
        Assert.Equal("Season card access", new SeasonCardOptions().LateAccessGroupName);
    }

    [Fact]
    public async Task The_access_service_reads_today_in_the_season_time_zone()
    {
        // 23:30 UTC on 30 November is already 1 December in Copenhagen.
        var service = AccessService(new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeSpan.Zero), groups: []);

        Assert.Equal(2026, await service.GetAvailableSeasonYearAsync(new MemberIdentityUser { UserName = "octocat" }));
    }

    [Theory]
    [InlineData("Season card access", 2025)]
    [InlineData("season CARD access", 2025)]
    [InlineData("Early access", null)]
    public async Task A_late_joiner_is_recognised_by_member_group_outside_the_season(string group, int? expected)
    {
        var service = AccessService(new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero), groups: [group]);

        Assert.Equal(expected, await service.GetAvailableSeasonYearAsync(new MemberIdentityUser { Id = Guid.NewGuid().ToString(), UserName = "octocat", IsExternalOnly = true }));
    }

    [Fact]
    public async Task A_failure_reading_groups_gives_no_late_access()
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.GetRolesAsync(It.IsAny<MemberIdentityUser>())).ThrowsAsync(new InvalidOperationException());
        var service = new SeasonCardAccessService(
            new TestOptionsMonitor<SeasonCardOptions>(Defaults),
            new FixedTimeProvider(new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero)),
            memberManager.Object,
            NullLogger<SeasonCardAccessService>.Instance);

        Assert.Null(await service.GetAvailableSeasonYearAsync(new MemberIdentityUser { UserName = "octocat" }));
    }

    [Fact]
    public async Task Nobody_signed_in_gets_nothing()
    {
        var service = AccessService(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero), groups: []);

        Assert.Null(await service.GetAvailableSeasonYearAsync(null));
    }

    private static SeasonCardAccessService AccessService(DateTimeOffset now, IList<string> groups)
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.GetRolesAsync(It.IsAny<MemberIdentityUser>())).ReturnsAsync(groups);
        return new SeasonCardAccessService(
            new TestOptionsMonitor<SeasonCardOptions>(Defaults),
            new FixedTimeProvider(now),
            memberManager.Object,
            NullLogger<SeasonCardAccessService>.Instance);
    }

    [Fact]
    public void A_card_made_in_January_is_named_after_the_year_it_wraps_up()
    {
        var seasonYear = SeasonCardSeason.SeasonYearFor(new DateOnly(2027, 1, 20), new SeasonCardOptions())!.Value;

        Assert.Equal("Umbraco Wrapped 2026", SeasonCardText.WrappedName(seasonYear));
        Assert.Equal("The Octocat's Umbraco Wrapped 2026", SeasonCardText.ShareHeading("The Octocat", seasonYear));
        Assert.Equal("The Octocat's Umbraco Wrapped 2026: Red fox", SeasonCardText.ShareTitle("The Octocat", seasonYear, "Red fox"));
    }
}
