using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.SearchTracker.Infrastructure;
using UmbracoCommunity.SearchTracker.Recording;
using UmbracoCommunity.SearchTracker.Reporting;

namespace UmbracoCommunity.SearchTracker.Tests;

public class SearchReportServiceTests : SqliteTestBase
{
    private static readonly Guid SiteA = Guid.NewGuid();
    private static readonly Guid SiteB = Guid.NewGuid();
    private static readonly ReportFilter AllSites = new(null, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 5));

    public SearchReportServiceTests()
    {
        Seed(
            Row(SiteA, "2026-11-01", "forms", 4, 0, latest: 5),
            Row(SiteA, "2026-11-03", "forms", 2, 0, latest: 2),
            Row(SiteA, "2026-11-03", "headless", 3, 3, latest: 0),
            Row(SiteA, "2026-10-01", "old term", 9, 9),
            Row(SiteB, "2026-11-05", "tickets", 6, 1, latest: 4),
            Row(SiteB, "2026-11-05", "forms", 1, 0, latest: 3));
    }

    private SearchReportService Service => new(Factory);

    private static TermQuery Query(TermSort sort = TermSort.Searches, bool nothingFoundOnly = false, string? contains = null)
        => new(contains, nothingFoundOnly, sort, 0, 25);

    [Fact]
    public async Task Summary_totals_the_range_and_fills_empty_days()
    {
        var summary = await Service.GetSummaryAsync(AllSites, SiteScope.Full, CancellationToken.None);

        Assert.Equal(16, summary.TotalSearches);
        Assert.Equal(4, summary.ZeroResultSearches);
        Assert.Equal(3, summary.UniqueTerms);
        Assert.Equal(new[] { 4, 0, 5, 0, 7 }, summary.Days.Select(d => d.Searches));
    }

    [Fact]
    public async Task Terms_are_aggregated_across_sites_and_days()
    {
        var (items, total) = await Service.GetTermsAsync(AllSites, Query(), SiteScope.Full, CancellationToken.None);

        Assert.Equal(3, total);
        Assert.Equal(new[] { ("forms", 7), ("tickets", 6), ("headless", 3) }, items.Select(i => (i.Term, i.Searches)));
        Assert.Equal(new DateOnly(2026, 11, 5), items[0].LastSearched);
    }

    [Fact]
    public async Task Terms_list_the_sites_they_were_searched_on()
    {
        var (items, _) = await Service.GetTermsAsync(AllSites, Query(), SiteScope.Full, CancellationToken.None);
        var (siteBItems, _) = await Service.GetTermsAsync(AllSites with { SiteKey = SiteB }, Query(), SiteScope.Full, CancellationToken.None);

        Assert.Equivalent(new[] { SiteA, SiteB }, items.Single(i => i.Term == "forms").SiteKeys, strict: true);
        Assert.Equal(new[] { SiteA }, items.Single(i => i.Term == "headless").SiteKeys);
        Assert.Equal(new[] { SiteB }, siteBItems.Single(i => i.Term == "forms").SiteKeys);
    }

    [Fact]
    public async Task Latest_result_count_comes_from_the_most_recent_day()
    {
        var (items, _) = await Service.GetTermsAsync(AllSites, Query(), SiteScope.Full, CancellationToken.None);

        Assert.Equal(new (string, int?)[] { ("forms", 3), ("tickets", 4), ("headless", 0) }, items.Select(i => (i.Term, i.LatestResultCount)));
    }

    [Fact]
    public async Task Nothing_found_only_uses_the_latest_result_count()
    {
        var (items, _) = await Service.GetTermsAsync(AllSites, Query(nothingFoundOnly: true), SiteScope.Full, CancellationToken.None);

        Assert.Equal(new[] { "headless" }, items.Select(i => i.Term));
    }

    [Fact]
    public async Task Fewest_results_sorts_by_latest_result_count()
    {
        var (items, _) = await Service.GetTermsAsync(AllSites, Query(TermSort.FewestResults), SiteScope.Full, CancellationToken.None);

        Assert.Equal(new[] { "headless", "forms", "tickets" }, items.Select(i => i.Term));
    }

    [Fact]
    public async Task Contains_filters_terms()
    {
        var (items, total) = await Service.GetTermsAsync(AllSites, Query(contains: "TICK"), SiteScope.Full, CancellationToken.None);

        Assert.Equal(1, total);
        Assert.Equal("tickets", items.Single().Term);
    }

    [Fact]
    public async Task Restricted_scope_only_sees_its_sites()
    {
        var scope = new SiteScope(new HashSet<Guid> { SiteB }, hasFullAccess: false);

        var (items, _) = await Service.GetTermsAsync(AllSites, Query(), scope, CancellationToken.None);
        var forbiddenSite = await Service.GetSummaryAsync(AllSites with { SiteKey = SiteA }, scope, CancellationToken.None);

        Assert.Equal(new[] { "tickets", "forms" }, items.Select(i => i.Term));
        Assert.Equal(0, forbiddenSite.TotalSearches);
        Assert.Equal(new[] { SiteB }, (await Service.GetSiteKeysAsync(scope, CancellationToken.None)));
    }

    [Fact]
    public async Task Trend_returns_one_entry_per_day()
    {
        var trend = await Service.GetTermTrendAsync(AllSites, "forms", SiteScope.Full, CancellationToken.None);

        Assert.Equal(new[] { 4, 0, 2, 0, 1 }, trend.Select(d => d.Searches));
    }

    [Fact]
    public async Task Delete_removes_a_term_for_one_site_only()
    {
        var deleted = await Service.DeleteTermAsync(SiteA, "forms", SiteScope.Full, CancellationToken.None);

        Assert.Equal(2, deleted);
        using var context = CreateContext();
        Assert.Equal(1, context.SearchTermDaily.Count(r => r.Term == "forms"));
    }

    [Fact]
    public async Task Delete_does_nothing_outside_the_scope()
    {
        var scope = new SiteScope(new HashSet<Guid> { SiteB }, hasFullAccess: false);

        var deleted = await Service.DeleteTermAsync(SiteA, "forms", scope, CancellationToken.None);

        Assert.Equal(0, deleted);
    }

    [Fact]
    public async Task Retention_sweep_deletes_rows_older_than_the_window()
    {
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero));
        var sweeper = new SearchTrackerRetentionService(Factory, new SearchTrackerSchemaState(),
            TestOptions.Create(o => o.RetentionDays = 30), time, NullLogger<SearchTrackerRetentionService>.Instance);

        await sweeper.SweepAsync(CancellationToken.None);

        using var context = CreateContext();
        Assert.False(context.SearchTermDaily.Any(r => r.Term == "old term"));
        Assert.Equal(5, context.SearchTermDaily.Count());
    }
}
