using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.Web.Features.SeasonCards.Data;

/// <summary>
/// Keeps season cards (see <see cref="SeasonCardEntity"/>): a few per member and season, each in its own numbered place.
/// Cards are only added here; they are deleted with the member's account (<see cref="MemberProfileStore.DeleteAsync"/>).
/// </summary>
public class SeasonCardStore
{
    private readonly IDbContextFactory<MemberProfilesDbContext> _contextFactory;

    public SeasonCardStore(IDbContextFactory<MemberProfilesDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    /// <summary>The member's cards for the season, newest first.</summary>
    public async Task<List<SeasonCardEntity>> ListAsync(Guid memberKey, int seasonYear, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.SeasonCards.AsNoTracking()
            .Where(c => c.MemberKey == memberKey && c.SeasonYear == seasonYear)
            .OrderByDescending(c => c.Number)
            .ToListAsync(ct);
    }

    /// <summary>True when the member has made at least one card for the season.</summary>
    public async Task<bool> AnyAsync(Guid memberKey, int seasonYear, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.SeasonCards.AsNoTracking().AnyAsync(c => c.MemberKey == memberKey && c.SeasonYear == seasonYear, ct);
    }

    public async Task<SeasonCardEntity?> GetByShareIdAsync(string shareId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(shareId) || shareId.Length > SeasonCardEntity.MaxShareIdLength)
        {
            return null;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.SeasonCards.AsNoTracking().FirstOrDefaultAsync(c => c.ShareId == shareId, ct);
    }

    /// <summary>
    /// Adds <paramref name="card"/> in its <see cref="SeasonCardEntity.Number"/> place, and returns the card that is
    /// stored there: the new one, or the one that got there first (another request, possibly on another server, that
    /// saved the same place at the same moment wins through the unique index, and this one is dropped).
    /// </summary>
    public async Task<SeasonCardEntity> AddOrGetExistingAsync(SeasonCardEntity card, CancellationToken ct = default)
    {
        await using (var context = await _contextFactory.CreateDbContextAsync(ct))
        {
            context.SeasonCards.Add(card);
            try
            {
                await context.SaveChangesAsync(ct);
                return card;
            }
            catch (DbUpdateException)
            {
                // Most likely the unique index on (MemberKey, SeasonYear, Number): another request stored this place first.
            }
        }

        await using var reread = await _contextFactory.CreateDbContextAsync(ct);
        return await reread.SeasonCards.AsNoTracking()
            .FirstOrDefaultAsync(c => c.MemberKey == card.MemberKey && c.SeasonYear == card.SeasonYear && c.Number == card.Number, ct)
            ?? throw new InvalidOperationException("Could not store the season card.");
    }
}
