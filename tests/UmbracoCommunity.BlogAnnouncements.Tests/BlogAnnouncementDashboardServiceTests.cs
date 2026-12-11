using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UmbracoCommunity.BlogAnnouncements;
using UmbracoCommunity.BlogAnnouncements.Dashboard;
using UmbracoCommunity.BlogAnnouncements.Delivery;
using UmbracoCommunity.BlogAnnouncements.Infrastructure;
using UmbracoCommunity.BlogAnnouncements.Models.Entities;
using UmbracoCommunity.BlogAnnouncements.Suppression;
using Xunit;

namespace UmbracoCommunity.BlogAnnouncements.Tests;

public class BlogAnnouncementDashboardServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteContextFactory _factory = new();
    private readonly SuppressedBlogPosts _suppressed;

    public BlogAnnouncementDashboardServiceTests()
        => _suppressed = new SuppressedBlogPosts(_factory, new FrozenTime(Now), NullLogger<SuppressedBlogPosts>.Instance);

    private BlogAnnouncementDashboardService CreateService(
        IDiscordAnnouncer announcer,
        BlogAnnouncementsOptions? options = null)
        => new(
            _factory,
            announcer,
            new OptionsMonitorStub<BlogAnnouncementsOptions>(options ?? new BlogAnnouncementsOptions()),
            new FrozenTime(Now),
            _suppressed,
            NullLogger<BlogAnnouncementDashboardService>.Instance);

    private AnnouncedBlogPost Seed(
        AnnouncementStatus status,
        DateTime? publishedAtUtc = null,
        string title = "A Post",
        string? author = "Jane",
        DateTime? announcedUtc = null)
    {
        var post = new AnnouncedBlogPost
        {
            PlatformPostId = Guid.NewGuid(),
            Url = "https://blog.example/a",
            Title = title,
            PublishedAtUtc = publishedAtUtc ?? Now.UtcDateTime.AddDays(-1),
            Fingerprint = Guid.NewGuid().ToString(),
            FirstSeenUtc = Now.UtcDateTime,
            Status = status,
            AuthorName = author,
            AnnouncedUtc = announcedUtc,
        };
        using var db = _factory.CreateDbContext();
        db.AnnouncedBlogPosts.Add(post);
        db.SaveChanges();
        return post;
    }

    [Fact]
    public async Task ListPosts_DefaultWindow_ExcludesPostsOlderThan30Days()
    {
        Seed(AnnouncementStatus.Announced, publishedAtUtc: Now.UtcDateTime.AddDays(-5), title: "Recent");
        Seed(AnnouncementStatus.SkippedTooOld, publishedAtUtc: Now.UtcDateTime.AddDays(-45), title: "Old");
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        var result = await service.ListPostsAsync(new PostQuery(null, null, null, null, 0, 25), default);

        Assert.Equal(1, result.Total);
        Assert.Equal("Recent", result.Items.Single().Title);
    }

    [Fact]
    public async Task ListPosts_FiltersByStatusAndSearch()
    {
        Seed(AnnouncementStatus.Announced, title: "Umbraco 18 released", author: "Jane");
        Seed(AnnouncementStatus.Pending, title: "Umbraco 18 released", author: "Bob");
        Seed(AnnouncementStatus.Announced, title: "Something else", author: "Carol");
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        var byStatus = await service.ListPostsAsync(
            new PostQuery(AnnouncementStatus.Announced, null, null, null, 0, 25), default);
        Assert.Equal(2, byStatus.Total);

        var bySearch = await service.ListPostsAsync(
            new PostQuery(AnnouncementStatus.Announced, "bob", null, null, 0, 25), default);
        Assert.Equal(0, bySearch.Total); // Bob's post is Pending, not Announced

        var searchTitle = await service.ListPostsAsync(
            new PostQuery(null, "umbraco 18", null, null, 0, 25), default);
        Assert.Equal(2, searchTitle.Total);
    }

    [Fact]
    public async Task Announce_Repost_Success_MarksAnnouncedAndRecordsAttempt()
    {
        var post = Seed(AnnouncementStatus.Announced);
        var announcer = new RecordingAnnouncer(DeliveryResult.Ok(204));
        var service = CreateService(announcer, new BlogAnnouncementsOptions { DryRun = false });

        var result = await service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.Repost, default);

        Assert.Equal(ManualAnnounceOutcome.Delivered, result.Outcome);
        Assert.Equal(AnnouncementStatus.Announced, result.Status);
        Assert.Equal(Now.UtcDateTime, result.AnnouncedUtc);
        Assert.Equal(1, announcer.Calls);

        await using var db = _factory.CreateDbContext();
        var attempt = await db.AnnouncementAttempts.SingleAsync();
        Assert.Equal(AnnouncementTrigger.Repost, attempt.Trigger);
        Assert.Equal("Success", attempt.Outcome);
    }

    [Fact]
    public async Task Announce_PostNow_OnAlreadyAnnounced_IsRejected()
    {
        var post = Seed(AnnouncementStatus.Announced);
        var announcer = new RecordingAnnouncer(DeliveryResult.Ok(204));
        var service = CreateService(announcer, new BlogAnnouncementsOptions { DryRun = false });

        var result = await service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.PostNow, default);

        Assert.Equal(ManualAnnounceOutcome.InvalidStatusForPostNow, result.Outcome);
        Assert.Equal(0, announcer.Calls);
    }

    [Fact]
    public async Task Announce_PostNow_OnSkippedTooOld_Delivers()
    {
        var post = Seed(AnnouncementStatus.SkippedTooOld);
        var announcer = new RecordingAnnouncer(DeliveryResult.Ok(204));
        var service = CreateService(announcer, new BlogAnnouncementsOptions { DryRun = false });

        var result = await service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.PostNow, default);

        Assert.Equal(ManualAnnounceOutcome.Delivered, result.Outcome);
        Assert.Equal(AnnouncementStatus.Announced, result.Status);
    }

    [Fact]
    public async Task Announce_DryRun_LeavesStatusAndRecordsDryRunAttempt()
    {
        var post = Seed(AnnouncementStatus.Pending);
        var announcer = new RecordingAnnouncer(DeliveryResult.Dry);
        var service = CreateService(announcer, new BlogAnnouncementsOptions { DryRun = true });

        var result = await service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.PostNow, default);

        Assert.Equal(ManualAnnounceOutcome.Delivered, result.Outcome);
        Assert.Equal(AnnouncementStatus.Pending, result.Status);
        Assert.Null(result.AnnouncedUtc);

        await using var db = _factory.CreateDbContext();
        Assert.Equal("DryRun", (await db.AnnouncementAttempts.SingleAsync()).Outcome);
    }

    [Fact]
    public async Task Announce_UnknownPost_ReturnsNotFound()
    {
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        var result = await service.AnnounceAsync(Guid.NewGuid(), AnnouncementTrigger.Repost, default);

        Assert.Equal(ManualAnnounceOutcome.PostNotFound, result.Outcome);
    }

    [Fact]
    public async Task Announce_InvalidTrigger_IsRejected()
    {
        var post = Seed(AnnouncementStatus.Announced);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        var result = await service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.Auto, default);

        Assert.Equal(ManualAnnounceOutcome.InvalidTrigger, result.Outcome);
    }

    [Fact]
    public async Task Announce_ConcurrentDeliveryForSamePost_IsGuarded()
    {
        var post = Seed(AnnouncementStatus.Announced);
        var gate = new GatedAnnouncer();
        var service = CreateService(gate, new BlogAnnouncementsOptions { DryRun = false });

        // First call enters the announcer and blocks on the gate.
        var first = service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.Repost, default);
        await gate.Entered.Task; // ensure the first call holds the in-flight slot

        // Second call for the same post while the first is in flight.
        var second = await service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.Repost, default);
        Assert.Equal(ManualAnnounceOutcome.InFlight, second.Outcome);

        gate.Release.SetResult(DeliveryResult.Ok(204));
        Assert.Equal(ManualAnnounceOutcome.Delivered, (await first).Outcome);
    }

    [Fact]
    public async Task Reset_AnnouncedPost_BecomesPendingWithHistoryKeptAndResetAttemptAppended()
    {
        var post = Seed(AnnouncementStatus.Announced);
        using (var db = _factory.CreateDbContext())
        {
            db.AnnouncementAttempts.Add(new AnnouncementAttempt
            {
                PlatformPostId = post.PlatformPostId,
                AttemptedUtc = Now.UtcDateTime.AddHours(-1),
                Outcome = "Success",
                HttpStatus = 204,
                Trigger = AnnouncementTrigger.Auto,
            });
            db.SaveChanges();
        }
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        var outcome = await service.ResetAsync(post.PlatformPostId, default);

        Assert.Equal(ResetOutcome.Reset, outcome);
        await using var verify = _factory.CreateDbContext();
        var row = await verify.AnnouncedBlogPosts.SingleAsync();
        Assert.Equal(AnnouncementStatus.Pending, row.Status);
        Assert.Null(row.AnnouncedUtc);

        var attempts = await verify.AnnouncementAttempts.OrderBy(a => a.AttemptedUtc).ToListAsync();
        Assert.Equal(2, attempts.Count); // original delivery history kept + reset row appended
        Assert.Equal("Reset", attempts[1].Outcome);
        Assert.Equal(AnnouncementTrigger.Reset, attempts[1].Trigger);
        Assert.Null(attempts[1].HttpStatus);
        Assert.Equal(Now.UtcDateTime, attempts[1].AttemptedUtc);
    }

    [Fact]
    public async Task Reset_FailedPost_IsAllowed()
    {
        var post = Seed(AnnouncementStatus.Failed);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        Assert.Equal(ResetOutcome.Reset, await service.ResetAsync(post.PlatformPostId, default));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(AnnouncementStatus.Pending, (await db.AnnouncedBlogPosts.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(AnnouncementStatus.Pending)]
    [InlineData(AnnouncementStatus.SkippedTooOld)]
    [InlineData(AnnouncementStatus.Suppressed)]
    public async Task Reset_NonAnnouncedStatuses_AreRejected(AnnouncementStatus status)
    {
        var post = Seed(status);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        Assert.Equal(ResetOutcome.InvalidStatus, await service.ResetAsync(post.PlatformPostId, default));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(status, (await db.AnnouncedBlogPosts.SingleAsync()).Status);
        Assert.Equal(0, await db.AnnouncementAttempts.CountAsync());
    }

    [Fact]
    public async Task Reset_UnknownPost_ReturnsNotFound()
    {
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));
        Assert.Equal(ResetOutcome.PostNotFound, await service.ResetAsync(Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Reset_WhileDeliveryInFlight_IsGuarded()
    {
        var post = Seed(AnnouncementStatus.Announced);
        var gate = new GatedAnnouncer();
        var service = CreateService(gate, new BlogAnnouncementsOptions { DryRun = false });

        // Hold a manual delivery in flight for the same post.
        var delivery = service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.Repost, default);
        await gate.Entered.Task;

        Assert.Equal(ResetOutcome.InFlight, await service.ResetAsync(post.PlatformPostId, default));

        gate.Release.SetResult(DeliveryResult.Ok(204));
        Assert.Equal(ManualAnnounceOutcome.Delivered, (await delivery).Outcome);
    }

    [Theory]
    [InlineData(AnnouncementStatus.Pending)]
    [InlineData(AnnouncementStatus.Announced)]
    [InlineData(AnnouncementStatus.SkippedTooOld)]
    [InlineData(AnnouncementStatus.Failed)]
    public async Task Suppress_FromAnyNonInFlightStatus_SuppressesAndAppendsAuditRow(AnnouncementStatus status)
    {
        var announcedUtc = status == AnnouncementStatus.Announced ? Now.UtcDateTime.AddHours(-2) : (DateTime?)null;
        var post = Seed(status, announcedUtc: announcedUtc);
        var announcer = new RecordingAnnouncer(DeliveryResult.Ok(204));
        var service = CreateService(announcer);

        Assert.Equal(SuppressionOutcome.Done, await service.SuppressAsync(post.PlatformPostId, default));

        await using var db = _factory.CreateDbContext();
        var row = await db.AnnouncedBlogPosts.SingleAsync();
        Assert.Equal(AnnouncementStatus.Suppressed, row.Status);
        Assert.Equal(announcedUtc, row.AnnouncedUtc); // kept, so unsuppress can restore Announced
        var attempt = await db.AnnouncementAttempts.SingleAsync();
        Assert.Equal(AnnouncementTrigger.Suppress, attempt.Trigger);
        Assert.Equal("Suppressed", attempt.Outcome);
        Assert.Null(attempt.HttpStatus);
        Assert.Equal(Now.UtcDateTime, attempt.AttemptedUtc);
        Assert.Equal(0, announcer.Calls);
    }

    [Fact]
    public async Task Suppress_ClaimedPost_IsRefusedAsInFlight()
    {
        var post = Seed(AnnouncementStatus.Claimed);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        Assert.Equal(SuppressionOutcome.InFlight, await service.SuppressAsync(post.PlatformPostId, default));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(AnnouncementStatus.Claimed, (await db.AnnouncedBlogPosts.SingleAsync()).Status);
        Assert.Equal(0, await db.AnnouncementAttempts.CountAsync());
        Assert.False(_suppressed.IsSuppressed(post.PlatformPostId));
    }

    [Fact]
    public async Task Suppress_AlreadySuppressed_IsInvalidStatus()
    {
        var post = Seed(AnnouncementStatus.Suppressed);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        Assert.Equal(SuppressionOutcome.InvalidStatus, await service.SuppressAsync(post.PlatformPostId, default));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.AnnouncementAttempts.CountAsync());
    }

    [Fact]
    public async Task Suppress_UnknownPost_ReturnsNotFound()
    {
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));
        Assert.Equal(SuppressionOutcome.PostNotFound, await service.SuppressAsync(Guid.NewGuid(), default));
        Assert.Equal(SuppressionOutcome.PostNotFound, await service.UnsuppressAsync(Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Suppress_WhileDeliveryInFlight_IsGuarded()
    {
        var post = Seed(AnnouncementStatus.Announced);
        var gate = new GatedAnnouncer();
        var service = CreateService(gate, new BlogAnnouncementsOptions { DryRun = false });

        var delivery = service.AnnounceAsync(post.PlatformPostId, AnnouncementTrigger.Repost, default);
        await gate.Entered.Task;

        Assert.Equal(SuppressionOutcome.InFlight, await service.SuppressAsync(post.PlatformPostId, default));

        gate.Release.SetResult(DeliveryResult.Ok(204));
        Assert.Equal(ManualAnnounceOutcome.Delivered, (await delivery).Outcome);
    }

    [Fact]
    public async Task Unsuppress_PreviouslyAnnouncedPost_RestoresAnnounced()
    {
        var announcedUtc = Now.UtcDateTime.AddDays(-1);
        var post = Seed(AnnouncementStatus.Suppressed, announcedUtc: announcedUtc);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        Assert.Equal(SuppressionOutcome.Done, await service.UnsuppressAsync(post.PlatformPostId, default));

        await using var db = _factory.CreateDbContext();
        var row = await db.AnnouncedBlogPosts.SingleAsync();
        Assert.Equal(AnnouncementStatus.Announced, row.Status);
        Assert.Equal(announcedUtc, row.AnnouncedUtc);
        var attempt = await db.AnnouncementAttempts.SingleAsync();
        Assert.Equal(AnnouncementTrigger.Unsuppress, attempt.Trigger);
        Assert.Equal("Unsuppressed", attempt.Outcome);
    }

    [Fact]
    public async Task Unsuppress_NeverAnnouncedPost_BecomesSkippedTooOld_NotPending()
    {
        var post = Seed(AnnouncementStatus.Suppressed);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        Assert.Equal(SuppressionOutcome.Done, await service.UnsuppressAsync(post.PlatformPostId, default));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(AnnouncementStatus.SkippedTooOld, (await db.AnnouncedBlogPosts.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(AnnouncementStatus.Pending)]
    [InlineData(AnnouncementStatus.Announced)]
    [InlineData(AnnouncementStatus.SkippedTooOld)]
    [InlineData(AnnouncementStatus.Failed)]
    [InlineData(AnnouncementStatus.Claimed)]
    public async Task Unsuppress_NotSuppressedPost_IsRefused(AnnouncementStatus status)
    {
        var post = Seed(status);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        var outcome = await service.UnsuppressAsync(post.PlatformPostId, default);

        Assert.Equal(status == AnnouncementStatus.Claimed ? SuppressionOutcome.InFlight : SuppressionOutcome.InvalidStatus, outcome);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(status, (await db.AnnouncedBlogPosts.SingleAsync()).Status);
        Assert.Equal(0, await db.AnnouncementAttempts.CountAsync());
    }

    [Fact]
    public async Task SuppressAndUnsuppress_UpdateTheSuppressedSetStraightAway()
    {
        var post = Seed(AnnouncementStatus.Announced, announcedUtc: Now.UtcDateTime.AddDays(-1));
        var other = Seed(AnnouncementStatus.Suppressed);
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        // Loaded from the database (the time is frozen, so it would never reload by itself).
        Assert.Equal(other.PlatformPostId, Assert.Single(_suppressed.GetSuppressedPostIds()));

        await service.SuppressAsync(post.PlatformPostId, default);
        Assert.True(_suppressed.IsSuppressed(post.PlatformPostId));
        Assert.True(_suppressed.IsSuppressed(other.PlatformPostId));

        await service.UnsuppressAsync(post.PlatformPostId, default);
        Assert.False(_suppressed.IsSuppressed(post.PlatformPostId));
        Assert.True(_suppressed.IsSuppressed(other.PlatformPostId));
    }

    [Theory]
    [InlineData(AnnouncementTrigger.Repost)]
    [InlineData(AnnouncementTrigger.PostNow)]
    public async Task Announce_SuppressedPost_IsRefused(AnnouncementTrigger trigger)
    {
        var post = Seed(AnnouncementStatus.Suppressed);
        var announcer = new RecordingAnnouncer(DeliveryResult.Ok(204));
        var service = CreateService(announcer, new BlogAnnouncementsOptions { DryRun = false });

        var result = await service.AnnounceAsync(post.PlatformPostId, trigger, default);

        Assert.Equal(ManualAnnounceOutcome.PostSuppressed, result.Outcome);
        Assert.Equal(0, announcer.Calls);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(AnnouncementStatus.Suppressed, (await db.AnnouncedBlogPosts.SingleAsync()).Status);
    }

    [Fact]
    public void GetSettings_ReflectsOptionsAndWebhookConfigured()
    {
        var options = new BlogAnnouncementsOptions
        {
            RecencyWindowDays = 14,
            MaxAnnouncementsPerCycle = 3,
            DryRun = false,
            Discord = new DiscordAnnouncementOptions { WebhookUrl = "https://discord.example/webhook" },
        };
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)), options);

        var settings = service.GetSettings();

        Assert.Equal(14, settings.RecencyWindowDays);
        Assert.Equal(3, settings.MaxAnnouncementsPerCycle);
        Assert.False(settings.DryRun);
        Assert.True(settings.WebhookConfigured);
    }

    [Fact]
    public async Task Timestamps_AreStampedUtc_AfterDatabaseRoundtrip()
    {
        // EF materializes DateTimeKind.Unspecified from SQLite; the DTO layer must stamp UTC so
        // System.Text.Json emits a trailing "Z" and browsers don't parse the value as local time.
        var post = Seed(AnnouncementStatus.Announced);
        using (var db = _factory.CreateDbContext())
        {
            db.AnnouncementAttempts.Add(new AnnouncementAttempt
            {
                PlatformPostId = post.PlatformPostId,
                AttemptedUtc = Now.UtcDateTime,
                Outcome = "Success",
                Trigger = AnnouncementTrigger.Auto,
            });
            db.AnnouncementRuns.Add(new AnnouncementRun { RunUtc = Now.UtcDateTime, Fetched = 1 });
            db.SaveChanges();
        }
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)));

        var listItem = (await service.ListPostsAsync(new PostQuery(null, null, null, null, 0, 25), default)).Items.Single();
        Assert.Equal(DateTimeKind.Utc, listItem.PublishedAtUtc.Kind);

        var detail = (await service.GetPostAsync(post.PlatformPostId, default))!;
        Assert.Equal(DateTimeKind.Utc, detail.PublishedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, detail.FirstSeenUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, detail.Attempts.Single().AttemptedUtc.Kind);

        var run = (await service.ListRunsAsync(0, 25, default)).Items.Single();
        Assert.Equal(DateTimeKind.Utc, run.RunUtc.Kind);
    }

    [Fact]
    public void GetSettings_EmptyWebhook_ReportsNotConfigured()
    {
        var service = CreateService(new RecordingAnnouncer(DeliveryResult.Ok(204)), new BlogAnnouncementsOptions());
        Assert.False(service.GetSettings().WebhookConfigured);
    }

    [Fact]
    public async Task SendTestMessage_PassesThroughAnnouncerResult()
    {
        var announcer = new RecordingAnnouncer(DeliveryResult.Ok(204));
        var service = CreateService(announcer, new BlogAnnouncementsOptions { DryRun = false });

        var result = await service.SendTestMessageAsync(default);

        Assert.True(result.Success);
        Assert.Equal(1, announcer.Calls);
        Assert.Contains("Test message", announcer.Payloads.Single().Title);
    }

    public void Dispose() => _factory.Dispose();

    // --- test doubles ---

    private sealed class RecordingAnnouncer : IDiscordAnnouncer
    {
        private readonly DeliveryResult _result;
        public int Calls { get; private set; }
        public List<AnnouncementPayload> Payloads { get; } = new();

        public RecordingAnnouncer(DeliveryResult result) => _result = result;

        public Task<DeliveryResult> AnnounceAsync(AnnouncementPayload payload, CancellationToken cancellationToken)
        {
            Calls++;
            Payloads.Add(payload);
            return Task.FromResult(_result);
        }
    }

    private sealed class GatedAnnouncer : IDiscordAnnouncer
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<DeliveryResult> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<DeliveryResult> AnnounceAsync(AnnouncementPayload payload, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            return await Release.Task;
        }
    }

    private sealed class OptionsMonitorStub<T> : IOptionsMonitor<T>
    {
        public OptionsMonitorStub(T value) => CurrentValue = value;
        public T CurrentValue { get; }
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FrozenTime : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FrozenTime(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class SqliteContextFactory : IDbContextFactory<BlogAnnouncementsDbContext>, IDisposable
    {
        private readonly SqliteConnection _connection;

        public SqliteContextFactory()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            using var ctx = CreateDbContext();
            ctx.Database.EnsureCreated();
        }

        public BlogAnnouncementsDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<BlogAnnouncementsDbContext>()
                .UseSqlite(_connection)
                .Options;
            return new BlogAnnouncementsDbContext(options);
        }

        public void Dispose() => _connection.Dispose();
    }
}
