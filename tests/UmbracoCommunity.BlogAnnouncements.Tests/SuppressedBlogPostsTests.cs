using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.BlogAnnouncements.Infrastructure;
using UmbracoCommunity.BlogAnnouncements.Models.Entities;
using UmbracoCommunity.BlogAnnouncements.Suppression;
using Xunit;

namespace UmbracoCommunity.BlogAnnouncements.Tests;

public class SuppressedBlogPostsTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ConnectionFactory _factory;
    private readonly SteppingTime _time = new(new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero));

    public SuppressedBlogPostsTests()
    {
        _connection.Open();
        _factory = new ConnectionFactory(_connection);
    }

    private SuppressedBlogPosts Create() => new(_factory, _time, NullLogger<SuppressedBlogPosts>.Instance);

    private void CreateSchema()
    {
        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
    }

    private Guid Seed(AnnouncementStatus status)
    {
        var id = Guid.NewGuid();
        using var db = _factory.CreateDbContext();
        db.AnnouncedBlogPosts.Add(new AnnouncedBlogPost
        {
            PlatformPostId = id,
            Url = "https://blog.example/" + id,
            Title = "Post",
            PublishedAtUtc = _time.GetUtcNow().UtcDateTime,
            Fingerprint = id.ToString(),
            FirstSeenUtc = _time.GetUtcNow().UtcDateTime,
            Status = status,
        });
        db.SaveChanges();
        return id;
    }

    [Fact]
    public void Loads_only_suppressed_posts()
    {
        CreateSchema();
        var suppressed = Seed(AnnouncementStatus.Suppressed);
        Seed(AnnouncementStatus.Announced);
        Seed(AnnouncementStatus.SkippedTooOld);

        Create().GetSuppressedPostIds().Should().BeEquivalentTo([suppressed]);
    }

    [Fact]
    public void Reloads_after_the_refresh_interval()
    {
        CreateSchema();
        var sut = Create();
        sut.GetSuppressedPostIds().Should().BeEmpty();

        // Suppressed by another instance: not seen until the cached set is a minute old.
        var id = Seed(AnnouncementStatus.Suppressed);
        _time.Advance(SuppressedBlogPosts.RefreshInterval - TimeSpan.FromSeconds(1));
        sut.IsSuppressed(id).Should().BeFalse();

        _time.Advance(TimeSpan.FromSeconds(1));
        sut.IsSuppressed(id).Should().BeTrue();
    }

    [Fact]
    public void Fails_open_when_the_table_does_not_exist_yet()
    {
        // No schema: the startup migration hasn't run yet.
        var sut = Create();

        sut.GetSuppressedPostIds().Should().BeEmpty();
        sut.IsSuppressed(Guid.NewGuid()).Should().BeFalse();

        // Once the table exists it's picked up on the next reload.
        CreateSchema();
        var id = Seed(AnnouncementStatus.Suppressed);
        _time.Advance(SuppressedBlogPosts.RefreshInterval);
        sut.IsSuppressed(id).Should().BeTrue();
    }

    [Fact]
    public void Keeps_the_last_known_set_when_a_reload_fails()
    {
        CreateSchema();
        var id = Seed(AnnouncementStatus.Suppressed);
        var sut = Create();
        sut.IsSuppressed(id).Should().BeTrue();

        // Closing the in-memory connection drops the database; the next read opens an empty one.
        _connection.Close();
        _time.Advance(SuppressedBlogPosts.RefreshInterval);

        sut.IsSuppressed(id).Should().BeTrue();
    }

    [Fact]
    public void Mark_before_first_load_is_picked_up_from_the_database()
    {
        CreateSchema();
        var id = Seed(AnnouncementStatus.Suppressed);
        var sut = Create();

        sut.MarkSuppressed(id); // nothing loaded yet: a no-op, the load sees the saved row

        sut.IsSuppressed(id).Should().BeTrue();
    }

    public void Dispose() => _connection.Dispose();

    private sealed class ConnectionFactory : IDbContextFactory<BlogAnnouncementsDbContext>
    {
        private readonly SqliteConnection _connection;

        public ConnectionFactory(SqliteConnection connection) => _connection = connection;

        public BlogAnnouncementsDbContext CreateDbContext()
            => new(new DbContextOptionsBuilder<BlogAnnouncementsDbContext>().UseSqlite(_connection).Options);
    }

    private sealed class SteppingTime : TimeProvider
    {
        private DateTimeOffset _now;
        public SteppingTime(DateTimeOffset now) => _now = now;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
