using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// Keeps the newest rows of the <c>ProfileFeedItems</c> table in memory for <see cref="FreshFor"/>, per set of sections,
/// so the Community activity block doesn't read the table on every page view (on 18-12-2026 and 20-12-2026 a burst of
/// such reads timed out and got the site recycled). Only the rows are kept: <see cref="ProfileFeedService"/> still checks
/// who and what may be shown on every request, so hiding something takes effect at once.
/// <list type="bullet">
/// <item>One read at a time per key: requests that arrive while it runs wait for that read rather than starting their own.</item>
/// <item>Once there are rows, a request never waits: stale rows are served while one request's read refreshes them.</item>
/// <item>A failed read keeps the stale rows and isn't retried for <see cref="RetryAfter"/>; with no rows yet it throws, as
/// a direct read would.</item>
/// </list>
/// Per server; another server's rows can be up to <see cref="FreshFor"/> older or newer.
/// </summary>
public sealed class ProfileFeedRowCache(TimeProvider timeProvider, ILogger<ProfileFeedRowCache> logger)
{
    /// <summary>How long rows are served before they are read again.</summary>
    internal static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(1);

    /// <summary>How long stale rows are served after a failed read before the next try.</summary>
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>The rows for <paramref name="key"/>, read with <paramref name="read"/> when there are none or they are stale.</summary>
    public async Task<IReadOnlyList<ProfileFeedRow>> GetAsync(
        string key,
        Func<CancellationToken, Task<IReadOnlyList<ProfileFeedRow>>> read,
        CancellationToken cancellationToken = default)
    {
        var entry = _entries.GetOrAdd(key, _ => new Entry());
        Task<IReadOnlyList<ProfileFeedRow>> refresh;
        lock (entry)
        {
            var now = timeProvider.GetUtcNow();
            if (entry.Rows != null && now < entry.FreshUntil)
            {
                return entry.Rows;
            }

            // Not tied to this request: the read finishes (bounded by the command timeout) and serves whoever comes next.
            entry.Refresh ??= RefreshAsync(key, entry, read);
            if (entry.Rows != null)
            {
                return entry.Rows;
            }

            refresh = entry.Refresh;
        }

        return await refresh.WaitAsync(cancellationToken);
    }

    /// <summary>Forgets every key's rows, so the next request reads them again.</summary>
    public void Clear() => _entries.Clear();

    private async Task<IReadOnlyList<ProfileFeedRow>> RefreshAsync(
        string key,
        Entry entry,
        Func<CancellationToken, Task<IReadOnlyList<ProfileFeedRow>>> read)
    {
        // Yield first so the caller leaves the lock before the read starts.
        await Task.Yield();
        try
        {
            var rows = await read(CancellationToken.None);
            lock (entry)
            {
                entry.Rows = rows;
                entry.FreshUntil = timeProvider.GetUtcNow() + FreshFor;
            }

            return rows;
        }
        catch (Exception ex)
        {
            lock (entry)
            {
                if (entry.Rows == null)
                {
                    throw;
                }

                logger.LogWarning(ex, "Couldn't read the community activity feed for {Key}; showing what was read before", key);
                entry.FreshUntil = timeProvider.GetUtcNow() + RetryAfter;
                return entry.Rows;
            }
        }
        finally
        {
            lock (entry)
            {
                entry.Refresh = null;
            }
        }
    }

    private sealed class Entry
    {
        public IReadOnlyList<ProfileFeedRow>? Rows;
        public DateTimeOffset FreshUntil;
        public Task<IReadOnlyList<ProfileFeedRow>>? Refresh;
    }
}
