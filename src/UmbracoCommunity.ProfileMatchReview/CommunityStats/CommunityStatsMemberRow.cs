namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>One member profile with its Wrapped cards for one season, as read by <see cref="CommunityStatsStore"/>.</summary>
/// <param name="Name">The name the profile shows (the member's own, else the one from GitHub).</param>
/// <param name="Cards">The member's cards in the season, in the order they were made.</param>
public sealed record CommunityStatsMemberRow(
    Guid MemberKey,
    string Handle,
    string Slug,
    string Name,
    DateTime CreatedUtc,
    DateTime? OnboardingCompletedUtc,
    bool IsProfileVisible,
    bool IsListedInDirectory,
    IReadOnlyList<CommunityStatsCard> Cards)
{
    public int WrappedCards => Cards.Count;

    public DateTime? FirstWrappedCardUtc => Cards.Count == 0 ? null : Cards.Min(c => c.CreatedUtc);
}

/// <summary>
/// One Umbraco Wrapped card: its place in the member's cards, its animal and the animal's kind (null on older cards), and the
/// token in its share link.
/// </summary>
public sealed record CommunityStatsCard(int Number, string AnimalName, string? AnimalKind, string ShareId, DateTime CreatedUtc);
