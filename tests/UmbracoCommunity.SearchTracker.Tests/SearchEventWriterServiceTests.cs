using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.SearchTracker.Infrastructure;
using UmbracoCommunity.SearchTracker.Recording;

namespace UmbracoCommunity.SearchTracker.Tests;

public class SearchEventWriterServiceTests : SqliteTestBase
{
    private static readonly Guid SiteA = Guid.NewGuid();
    private static readonly Guid SiteB = Guid.NewGuid();
    private static readonly DateTime Day1 = new(2026, 11, 4, 23, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime Day2 = new(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc);

    private (SearchEventWriterService Writer, SearchEventChannel Channel) Create()
    {
        var options = TestOptions.Create();
        var channel = new SearchEventChannel(options);
        var writer = new SearchEventWriterService(channel, Factory, new SearchTrackerSchemaState(), options,
            NullLogger<SearchEventWriterService>.Instance);
        return (writer, channel);
    }

    [Fact]
    public async Task Groups_a_batch_into_one_row_per_site_day_and_term()
    {
        var (writer, channel) = Create();
        channel.Writer.TryWrite(new SearchEvent(SiteA, "forms", 2, Day1));
        channel.Writer.TryWrite(new SearchEvent(SiteA, "forms", 0, Day1));
        channel.Writer.TryWrite(new SearchEvent(SiteA, "forms", 0, Day2));
        channel.Writer.TryWrite(new SearchEvent(SiteB, "forms", 4, Day1));

        await writer.DrainOnceAsync(int.MaxValue, CancellationToken.None);

        using var context = CreateContext();
        var rows = context.SearchTermDaily.OrderBy(r => r.Day).ThenBy(r => r.SearchCount).ToList();
        Assert.Equal(3, rows.Count);
        var day1 = Assert.Single(rows, r => r.SiteKey == SiteA && r.Day == new DateOnly(2026, 11, 4));
        Assert.True(day1.SearchCount == 2 && day1.ZeroResultCount == 1 && day1.LastResultCount == 0);
        Assert.Equal(1, Assert.Single(rows, r => r.SiteKey == SiteA && r.Day == new DateOnly(2026, 11, 5)).ZeroResultCount);
        Assert.Equal(0, Assert.Single(rows, r => r.SiteKey == SiteB).ZeroResultCount);
    }

    [Fact]
    public async Task Adds_to_an_existing_row()
    {
        Seed(Row(SiteA, "2026-11-05", "forms", searches: 5, zero: 1));
        var (writer, channel) = Create();
        channel.Writer.TryWrite(new SearchEvent(SiteA, "forms", 0, Day2));
        channel.Writer.TryWrite(new SearchEvent(SiteA, "forms", 7, Day2));

        await writer.DrainOnceAsync(int.MaxValue, CancellationToken.None);

        using var context = CreateContext();
        var row = context.SearchTermDaily.Single();
        Assert.Equal(7, row.SearchCount);
        Assert.Equal(2, row.ZeroResultCount);
        Assert.Equal(7, row.LastResultCount);
    }

    [Fact]
    public async Task Retries_when_another_instance_inserted_the_row_first()
    {
        var options = TestOptions.Create();
        var channel = new SearchEventChannel(options);
        var factory = new RacingContextFactory(DbOptions, () => Seed(Row(SiteA, "2026-11-05", "forms", searches: 5)));
        var writer = new SearchEventWriterService(channel, factory, new SearchTrackerSchemaState(), options,
            NullLogger<SearchEventWriterService>.Instance);
        channel.Writer.TryWrite(new SearchEvent(SiteA, "forms", 2, Day2));

        await writer.DrainOnceAsync(int.MaxValue, CancellationToken.None);

        using var context = CreateContext();
        var row = context.SearchTermDaily.Single();
        Assert.Equal(6, row.SearchCount);
        Assert.Equal(2, row.LastResultCount);
    }

    private sealed class RacingContextFactory : IDbContextFactory<SearchTrackerDbContext>
    {
        private readonly DbContextOptions<SearchTrackerDbContext> _options;
        private readonly Action _race;
        private bool _raced;

        public RacingContextFactory(DbContextOptions<SearchTrackerDbContext> options, Action race)
        {
            _options = options;
            _race = race;
        }

        public SearchTrackerDbContext CreateDbContext()
        {
            if (_raced) return new SearchTrackerDbContext(_options);
            _raced = true;
            var options = new DbContextOptionsBuilder<SearchTrackerDbContext>(_options)
                .AddInterceptors(new RaceInterceptor(_race))
                .Options;
            return new SearchTrackerDbContext(options);
        }
    }

    private sealed class RaceInterceptor(Action race) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            race();
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
