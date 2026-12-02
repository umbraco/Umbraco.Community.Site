using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using UmbracoCommunity.BlogAnnouncements.Infrastructure;
using UmbracoCommunity.BlogAnnouncements.Models.Entities;

namespace UmbracoCommunity.BlogAnnouncements.Suppression;

/// <summary>
/// Cached set of suppressed post ids behind <see cref="ISuppressedBlogPosts"/>. Loaded from the
/// tracking store (<c>Status == Suppressed</c>) and reloaded once it is older than
/// <see cref="RefreshInterval"/>, so another app instance picks up a change within a minute.
/// <see cref="Dashboard.BlogAnnouncementDashboardService"/> updates it straight away on this
/// instance when an editor suppresses or unsuppresses a post. A failed read (database down, or the
/// table not created yet because the startup migration hasn't run) is logged and treated as
/// "nothing suppressed" until the next reload, so the feed and listings keep working.
/// </summary>
public sealed class SuppressedBlogPosts : ISuppressedBlogPosts
{
    /// <summary>How long a loaded set is used before it's read from the database again.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    private readonly IDbContextFactory<BlogAnnouncementsDbContext> _contextFactory;
    private readonly TimeProvider _time;
    private readonly ILogger<SuppressedBlogPosts> _logger;
    private readonly object _reloadLock = new();

    private volatile Snapshot? _snapshot;

    public SuppressedBlogPosts(
        IDbContextFactory<BlogAnnouncementsDbContext> contextFactory,
        TimeProvider time,
        ILogger<SuppressedBlogPosts> logger)
    {
        _contextFactory = contextFactory;
        _time = time;
        _logger = logger;
    }

    public bool IsSuppressed(Guid platformPostId) => GetSuppressedPostIds().Contains(platformPostId);

    public IReadOnlySet<Guid> GetSuppressedPostIds()
    {
        var current = _snapshot;
        if (current is not null && !IsStale(current))
        {
            return current.Ids;
        }

        // One reload at a time. While one is running, other callers keep using the stale set
        // rather than queueing up behind the database; only a cold start (no set yet) waits.
        if (current is not null && !Monitor.TryEnter(_reloadLock))
        {
            return current.Ids;
        }

        if (current is null)
        {
            Monitor.Enter(_reloadLock);
        }

        try
        {
            current = _snapshot;
            if (current is not null && !IsStale(current))
            {
                return current.Ids;
            }

            var reloaded = new Snapshot(Load(current?.Ids), _time.GetUtcNow());
            _snapshot = reloaded;
            return reloaded.Ids;
        }
        finally
        {
            Monitor.Exit(_reloadLock);
        }
    }

    /// <summary>Records on this instance that a post was just suppressed (already saved to the database).</summary>
    internal void MarkSuppressed(Guid platformPostId) => Update(ids => ids.Add(platformPostId));

    /// <summary>Records on this instance that a post was just unsuppressed (already saved to the database).</summary>
    internal void MarkUnsuppressed(Guid platformPostId) => Update(ids => ids.Remove(platformPostId));

    private void Update(Func<ImmutableHashSet<Guid>, ImmutableHashSet<Guid>> change)
    {
        lock (_reloadLock)
        {
            // Nothing loaded yet: the next read loads from the database, which has the change.
            if (_snapshot is { } current)
            {
                _snapshot = current with { Ids = change(current.Ids) };
            }
        }
    }

    private bool IsStale(Snapshot snapshot) => _time.GetUtcNow() - snapshot.LoadedAt >= RefreshInterval;

    private ImmutableHashSet<Guid> Load(ImmutableHashSet<Guid>? previous)
    {
        try
        {
            using var db = _contextFactory.CreateDbContext();
            var ids = db.AnnouncedBlogPosts.AsNoTracking()
                .Where(p => p.Status == AnnouncementStatus.Suppressed)
                .Select(p => p.PlatformPostId)
                .ToList();
            return ids.ToImmutableHashSet();
        }
        catch (Exception ex)
        {
            // Fail open: keep what we had (or nothing), and try again after the next interval.
            _logger.LogWarning(ex, "Couldn't read suppressed blog posts; showing all posts until the next reload.");
            return previous ?? ImmutableHashSet<Guid>.Empty;
        }
    }

    private sealed record Snapshot(ImmutableHashSet<Guid> Ids, DateTimeOffset LoadedAt);
}
