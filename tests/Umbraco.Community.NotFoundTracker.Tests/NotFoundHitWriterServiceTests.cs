using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Umbraco.Community.NotFoundTracker.Configuration;
using Umbraco.Community.NotFoundTracker.Infrastructure;
using Umbraco.Community.NotFoundTracker.Recording;

namespace Umbraco.Community.NotFoundTracker.Tests;

public class NotFoundHitWriterServiceTests : IDisposable
{
    private readonly DbContextOptions<NotFoundTrackerDbContext> _dbOptions;
    private readonly Microsoft.Data.Sqlite.SqliteConnection _keepAlive;

    public NotFoundHitWriterServiceTests()
    {
        // Named, shared-cache in-memory SQLite, unique per test. Each context opens its own
        // connection (as in production), because the writer runs on a background thread while
        // the test polls: sharing one SqliteConnection between them fails intermittently with
        // "SQLite Error 5: unable to delete/modify user-function due to active statements",
        // as every new context re-registers EF's SQLite functions on the connection it's given.
        // _keepAlive only holds the database open; nothing queries through it.
        var connectionString = $"Data Source=notfound-writer-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
        _keepAlive.Open();

        _dbOptions = new DbContextOptionsBuilder<NotFoundTrackerDbContext>()
            .UseSqlite(connectionString)
            .Options;

        using var context = new NotFoundTrackerDbContext(_dbOptions);
        context.Database.EnsureCreated();
    }

    public void Dispose() => _keepAlive.Dispose();

    private NotFoundTrackerDbContext CreateContext() => new(_dbOptions);

    private static IOptions<NotFoundTrackerOptions> Options(NotFoundTrackerOptions? opts = null)
        => new OptionsWrapper<NotFoundTrackerOptions>(opts ?? new NotFoundTrackerOptions
        {
            WriterFlushInterval = TimeSpan.FromMilliseconds(50),
            WriterBatchSize = 100,
            ChannelCapacity = 1000,
        });

    [Fact]
    public async Task Writer_upserts_a_new_hit_row()
    {
        var options = Options();
        var channel = new NotFoundHitChannel(options);
        var factory = new TestContextFactory(_dbOptions);
        var writer = new NotFoundHitWriterService(channel, factory, options, NullLogger<NotFoundHitWriterService>.Instance);

        var evt = new NotFoundHitEvent("example.com", "/foo", null, "TestUA", DateTime.UtcNow);
        Assert.True(channel.Writer.TryWrite(evt));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var runTask = writer.StartAsync(cts.Token);

        // Wait for the row to appear (writer flushes every 50ms).
        await WaitForRowCountAsync(1, cts.Token);

        await writer.StopAsync(CancellationToken.None);

        using var context = CreateContext();
        var rows = await context.NotFoundHits.ToListAsync();
        Assert.Single(rows);
        Assert.Equal("example.com", rows[0].Hostname);
        Assert.Equal("/foo", rows[0].Path);
        Assert.Equal(1, rows[0].HitCount);
        Assert.Equal("TestUA", rows[0].LastUserAgent);
    }

    [Fact]
    public async Task Writer_increments_hit_count_on_repeated_hits()
    {
        var options = Options();
        var channel = new NotFoundHitChannel(options);
        var factory = new TestContextFactory(_dbOptions);
        var writer = new NotFoundHitWriterService(channel, factory, options, NullLogger<NotFoundHitWriterService>.Instance);

        for (var i = 0; i < 25; i++)
        {
            channel.Writer.TryWrite(new NotFoundHitEvent("example.com", "/foo", null, "UA", DateTime.UtcNow));
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await writer.StartAsync(cts.Token);
        await WaitForHitCountAsync("example.com", "/foo", 25, cts.Token);
        await writer.StopAsync(CancellationToken.None);

        using var context = CreateContext();
        var row = await context.NotFoundHits.SingleAsync();
        Assert.Equal(25, row.HitCount);
    }

    [Fact]
    public async Task Writer_records_query_string_children()
    {
        var options = Options();
        var channel = new NotFoundHitChannel(options);
        var factory = new TestContextFactory(_dbOptions);
        var writer = new NotFoundHitWriterService(channel, factory, options, NullLogger<NotFoundHitWriterService>.Instance);

        channel.Writer.TryWrite(new NotFoundHitEvent("example.com", "/foo", "?a=1", "UA", DateTime.UtcNow));
        channel.Writer.TryWrite(new NotFoundHitEvent("example.com", "/foo", "?a=1", "UA", DateTime.UtcNow));
        channel.Writer.TryWrite(new NotFoundHitEvent("example.com", "/foo", "?a=2", "UA", DateTime.UtcNow));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await writer.StartAsync(cts.Token);
        await WaitForRowCountAsync(1, cts.Token);
        await Task.Delay(150, cts.Token); // give the writer one more cycle
        await writer.StopAsync(CancellationToken.None);

        using var context = CreateContext();
        var qsRows = await context.NotFoundHitQueryStrings.ToListAsync();
        Assert.Equal(2, qsRows.Count);
        Assert.Equal(2, qsRows.Single(q => q.QueryString == "?a=1").HitCount);
        Assert.Equal(1, qsRows.Single(q => q.QueryString == "?a=2").HitCount);
    }

    [Fact]
    public async Task Writer_drains_remaining_events_on_shutdown()
    {
        var options = Options(new NotFoundTrackerOptions
        {
            WriterFlushInterval = TimeSpan.FromSeconds(10),  // long — would normally not flush
            WriterBatchSize = 100,
            ChannelCapacity = 1000,
        });
        var channel = new NotFoundHitChannel(options);
        var factory = new TestContextFactory(_dbOptions);
        var writer = new NotFoundHitWriterService(channel, factory, options, NullLogger<NotFoundHitWriterService>.Instance);

        channel.Writer.TryWrite(new NotFoundHitEvent("example.com", "/late", null, null, DateTime.UtcNow));

        await writer.StartAsync(CancellationToken.None);
        await Task.Delay(50);  // event in channel, not yet flushed by timer
        await writer.StopAsync(CancellationToken.None);

        using var context = CreateContext();
        var rows = await context.NotFoundHits.ToListAsync();
        Assert.Single(rows);
        Assert.Equal("/late", rows[0].Path);
    }

    private async Task WaitForRowCountAsync(int expected, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < deadline)
        {
            using var context = CreateContext();
            if (await context.NotFoundHits.CountAsync(ct) >= expected) return;
            await Task.Delay(25, ct);
        }
        throw new TimeoutException($"Expected {expected} row(s) within timeout.");
    }

    private async Task WaitForHitCountAsync(string host, string path, long expected, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < deadline)
        {
            using var context = CreateContext();
            var row = await context.NotFoundHits.FirstOrDefaultAsync(h => h.Hostname == host && h.Path == path, ct);
            if (row?.HitCount >= expected) return;
            await Task.Delay(25, ct);
        }
        throw new TimeoutException($"HitCount did not reach {expected} within timeout.");
    }

    private sealed class TestContextFactory : IDbContextFactory<NotFoundTrackerDbContext>
    {
        private readonly DbContextOptions<NotFoundTrackerDbContext> _options;
        public TestContextFactory(DbContextOptions<NotFoundTrackerDbContext> options) => _options = options;
        public NotFoundTrackerDbContext CreateDbContext() => new(_options);
    }
}
