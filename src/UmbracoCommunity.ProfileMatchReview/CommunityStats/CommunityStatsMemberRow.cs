namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>One member profile with its Wrapped cards for one season, as read by <see cref="CommunityStatsStore"/>.</summary>
public sealed record CommunityStatsMemberRow(
    Guid MemberKey,
    string Handle,
    string Slug,
    DateTime CreatedUtc,
    DateTime? OnboardingCompletedUtc,
    bool IsProfileVisible,
    bool IsListedInDirectory,
    int WrappedCards,
    DateTime? FirstWrappedCardUtc);
