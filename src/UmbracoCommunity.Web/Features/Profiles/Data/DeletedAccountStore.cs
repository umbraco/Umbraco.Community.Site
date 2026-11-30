using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;

namespace UmbracoCommunity.Web.Features.Profiles.Data;

/// <summary>
/// The notes left when members delete their account (see <see cref="DeletedAccountEntity"/>), for administrators to
/// act on and then remove. Same shape as the other stores: a new context per call.
/// </summary>
public class DeletedAccountStore
{
    private readonly IDbContextFactory<MemberProfilesDbContext> _contextFactory;

    public DeletedAccountStore(IDbContextFactory<MemberProfilesDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    /// <summary>
    /// Notes that the member with this handle deleted their account. A note for the same handle (compared without case)
    /// that an administrator hasn't removed yet is updated rather than duplicated, so a retried deletion leaves one note.
    /// </summary>
    public async Task<DeletedAccountEntity> RecordAsync(string gitHubHandle, string? platformProfileId, DateTime deletedUtc, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.DeletedAccounts.FirstOrDefaultAsync(d => d.GitHubHandle.ToLower() == gitHubHandle.ToLower(), ct);
        if (entity == null)
        {
            entity = new DeletedAccountEntity { GitHubHandle = gitHubHandle };
            context.DeletedAccounts.Add(entity);
        }

        entity.PlatformProfileId = platformProfileId ?? entity.PlatformProfileId;
        entity.DeletedUtc = deletedUtc;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>Every note, newest first.</summary>
    public async Task<IReadOnlyList<DeletedAccountEntity>> ListAsync(CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.DeletedAccounts
            .AsNoTracking()
            .OrderByDescending(d => d.DeletedUtc)
            .ThenByDescending(d => d.Id)
            .ToListAsync(ct);
    }

    /// <summary>Removes a note once it has been dealt with. Returns false when there is no such note.</summary>
    public async Task<bool> RemoveAsync(int id, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.DeletedAccounts.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (entity == null) return false;

        context.DeletedAccounts.Remove(entity);
        await context.SaveChangesAsync(ct);
        return true;
    }
}
