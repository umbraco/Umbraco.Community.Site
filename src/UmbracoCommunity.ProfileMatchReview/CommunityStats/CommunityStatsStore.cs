using Microsoft.EntityFrameworkCore;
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

    /// <summary>One row per profile, with how many cards the member made in <paramref name="seasonYear"/> and when the first was made.</summary>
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
                .Select(c => new { c.MemberKey, c.CreatedUtc })
                .ToListAsync(ct))
            .GroupBy(c => c.MemberKey)
            .ToDictionary(g => g.Key, g => (Count: g.Count(), First: (DateTime?)g.Min(c => c.CreatedUtc)));

        return profiles
            .Select(p =>
            {
                var made = cards.GetValueOrDefault(p.MemberKey);
                return new CommunityStatsMemberRow(
                    p.MemberKey,
                    p.GitHubHandle,
                    p.Slug,
                    p.CreatedUtc,
                    p.OnboardingCompletedUtc,
                    p.IsProfileVisible,
                    p.IsListedInDirectory,
                    made.Count,
                    made.First);
            })
            .ToList();
    }
}
