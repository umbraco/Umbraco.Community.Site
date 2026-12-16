using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// Reads every member profile and their Umbraco Wrapped cards for one season, in two queries (profiles, then cards
/// grouped by member), never one per member.
/// </summary>
public sealed class CommunityStatsStore
{
    private readonly IDbContextFactory<MemberProfilesDbContext> _contextFactory;

    public CommunityStatsStore(IDbContextFactory<MemberProfilesDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    /// <summary>One row per profile, with the cards the member made in <paramref name="seasonYear"/>.</summary>
    public async Task<IReadOnlyList<CommunityStatsMemberRow>> ListMembersAsync(int seasonYear, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);

        var profiles = await context.MemberProfiles
            .AsNoTracking()
            .Select(p => new
            {
                p.MemberKey,
                p.GitHubHandle,
                p.Slug,
                p.DisplayName,
                p.DisplayNameOverride,
                p.CreatedUtc,
                p.OnboardingCompletedUtc,
                p.IsProfileVisible,
                p.IsListedInDirectory,
            })
            .ToListAsync(ct);

        // Grouped in memory: at most a few cards per member, so this stays small.
        var cards = (await context.SeasonCards
                .AsNoTracking()
                .Where(c => c.SeasonYear == seasonYear)
                .Select(c => new { c.MemberKey, c.Number, c.AnimalName, c.AnimalKind, c.ShareId, c.CreatedUtc })
                .ToListAsync(ct))
            .GroupBy(c => c.MemberKey)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<CommunityStatsCard>)g
                    .OrderBy(c => c.Number)
                    .Select(c => new CommunityStatsCard(c.Number, c.AnimalName, c.AnimalKind, c.ShareId, c.CreatedUtc))
                    .ToList());

        return profiles
            .Select(p =>
            {
                return new CommunityStatsMemberRow(
                    p.MemberKey,
                    p.GitHubHandle,
                    p.Slug,
                    ProfileText.Normalize(p.DisplayNameOverride) ?? p.DisplayName,
                    p.CreatedUtc,
                    p.OnboardingCompletedUtc,
                    p.IsProfileVisible,
                    p.IsListedInDirectory,
                    cards.GetValueOrDefault(p.MemberKey) ?? []);
            })
            .ToList();
    }
}
