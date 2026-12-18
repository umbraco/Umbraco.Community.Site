using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;

namespace UmbracoCommunity.Web.Features.Profiles.Data;

/// <summary>
/// The GitHub accounts moderators blocked (see <see cref="BlockedAccountEntity"/>). Same shape as the other stores: a new
/// context per call. Read through <see cref="Blocking.IBlockedAccounts"/>, which caches the list; change it through
/// <see cref="Blocking.BlockedAccountService"/>, which keeps that cache current.
/// </summary>
public class BlockedAccountStore
{
    private readonly IDbContextFactory<MemberProfilesDbContext> _contextFactory;

    public BlockedAccountStore(IDbContextFactory<MemberProfilesDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    /// <summary>Every block, newest first.</summary>
    public async Task<IReadOnlyList<BlockedAccountEntity>> ListAsync(CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.BlockedAccounts
            .AsNoTracking()
            .OrderByDescending(b => b.BlockedUtc)
            .ThenByDescending(b => b.Id)
            .ToListAsync(ct);
    }

    /// <summary>
    /// The block that already covers this account: the same GitHub user id, member or handle (without case). Null when
    /// there is none.
    /// </summary>
    public async Task<BlockedAccountEntity?> FindAsync(string? gitHubUserId, Guid? memberKey, string handle, CancellationToken ct = default)
    {
        var lower = handle.ToLower();
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.BlockedAccounts
            .AsNoTracking()
            .Where(b => (gitHubUserId != null && b.GitHubUserId == gitHubUserId)
                || (memberKey != null && b.MemberKey == memberKey)
                || b.GitHubHandle.ToLower() == lower)
            .OrderBy(b => b.Id)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Stores a new block.</summary>
    public async Task<BlockedAccountEntity> AddAsync(BlockedAccountEntity entity, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        context.BlockedAccounts.Add(entity);
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Fills in the GitHub user id of handle-only blocks for <paramref name="handle"/>, once a sign-in by that handle
    /// tells us the id, so the block keeps holding after the account renames its handle. Returns how many were filled.
    /// </summary>
    public async Task<int> AttachGitHubUserIdAsync(string handle, string gitHubUserId, CancellationToken ct = default)
    {
        var lower = handle.ToLower();
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        if (await context.BlockedAccounts.AnyAsync(b => b.GitHubUserId == gitHubUserId, ct))
        {
            return 0; // Already blocked by id (the id is unique).
        }

        var entity = await context.BlockedAccounts
            .Where(b => b.GitHubUserId == null && b.GitHubHandle.ToLower() == lower)
            .OrderBy(b => b.Id)
            .FirstOrDefaultAsync(ct);
        if (entity == null) return 0;

        entity.GitHubUserId = gitHubUserId;
        await context.SaveChangesAsync(ct);
        return 1;
    }

    /// <summary>Removes a block. Returns the removed row, or null when there is no such block.</summary>
    public async Task<BlockedAccountEntity?> RemoveAsync(int id, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.BlockedAccounts.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (entity == null) return null;

        context.BlockedAccounts.Remove(entity);
        await context.SaveChangesAsync(ct);
        return entity;
    }
}
