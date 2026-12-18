using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.Web.Features.Profiles.Blocking;

/// <summary>
/// Cached list of blocked accounts behind <see cref="IBlockedAccounts"/> (singleton). Read from the database and read
/// again once older than <see cref="RefreshInterval"/>, so another server picks up a change within a minute; on this
/// server <see cref="Changed"/> makes the next read fresh. A failed read is logged and the last list (or nothing) is
/// used until the next interval: fail open, as explained on <see cref="IBlockedAccounts"/>.
/// </summary>
public sealed class BlockedAccounts : IBlockedAccounts
{
    /// <summary>How long a list is used before it's read from the database again.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    private readonly IDbContextFactory<MemberProfilesDbContext> _contextFactory;
    private readonly TimeProvider _time;
    private readonly ILogger<BlockedAccounts> _logger;
    private readonly SemaphoreSlim _reloadLock = new(1, 1);

    private volatile Snapshot? _snapshot;

    public BlockedAccounts(IDbContextFactory<MemberProfilesDbContext> contextFactory, TimeProvider time, ILogger<BlockedAccounts> logger)
    {
        _contextFactory = contextFactory;
        _time = time;
        _logger = logger;
    }

    public BlockedAccountSet? Cached => _snapshot?.Set;

    public async Task<BlockedAccountSet> GetAsync(CancellationToken cancellationToken = default)
    {
        var current = _snapshot;
        if (current is not null && !IsStale(current))
        {
            return current.Set;
        }

        // One read at a time. While one runs, others keep using the stale list; only a cold start waits.
        if (current is not null)
        {
            if (!await _reloadLock.WaitAsync(0, cancellationToken))
            {
                return current.Set;
            }
        }
        else
        {
            await _reloadLock.WaitAsync(cancellationToken);
        }

        try
        {
            current = _snapshot;
            if (current is not null && !IsStale(current))
            {
                return current.Set;
            }

            var reloaded = new Snapshot(await LoadAsync(current?.Set, cancellationToken), _time.GetUtcNow());
            _snapshot = reloaded;
            return reloaded.Set;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    public async Task<bool> IsBlockedAsync(string? gitHubUserId, string? handle, CancellationToken cancellationToken = default) =>
        (await GetAsync(cancellationToken)).Matches(gitHubUserId, handle);

    public async Task<bool> IsBlockedMemberAsync(Guid memberKey, string? handle = null, CancellationToken cancellationToken = default)
    {
        var set = await GetAsync(cancellationToken);
        if (set.IsEmpty)
        {
            return false;
        }

        if (set.Matches(handle: handle, memberKey: memberKey))
        {
            return true;
        }

        if (handle != null || set.Handles.IsEmpty)
        {
            return false;
        }

        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
            var profileHandle = await context.MemberProfiles
                .AsNoTracking()
                .Where(p => p.MemberKey == memberKey)
                .Select(p => p.GitHubHandle)
                .FirstOrDefaultAsync(cancellationToken);
            return set.Matches(handle: profileHandle);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Couldn't read a member's handle to check whether they're blocked; treating them as not blocked.");
            return false;
        }
    }

    public void Changed() => _snapshot = null;

    private bool IsStale(Snapshot snapshot) => _time.GetUtcNow() - snapshot.LoadedAt >= RefreshInterval;

    private async Task<BlockedAccountSet> LoadAsync(BlockedAccountSet? previous, CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
            var blocks = await context.BlockedAccounts.AsNoTracking().ToListAsync(cancellationToken);
            return BlockedAccountSet.From(blocks);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail open: keep what we had (or nothing), and try again after the next interval.
            _logger.LogWarning(ex, "Couldn't read the blocked accounts; using the last list read until the next reload.");
            return previous ?? BlockedAccountSet.Empty;
        }
    }

    private sealed record Snapshot(BlockedAccountSet Set, DateTimeOffset LoadedAt);
}
