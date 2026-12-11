using UmbracoCommunity.ProfileMatchReview.CommunityStats;

namespace UmbracoCommunity.ProfileMatchReview.Api.Models;

/// <summary>
/// One member profile on the Community stats dashboard. Only the handle, address, dates and flags: never an email or name.
/// </summary>
/// <param name="Handle">The GitHub handle.</param>
/// <param name="Slug">The profile's address on the profile page (<see cref="CommunityStatsResponse.ProfilePageUrl"/>).</param>
/// <param name="OnboardingCompletedUtc">When the profile was set up; null = not set up.</param>
/// <param name="WrappedCards">Umbraco Wrapped cards made in <see cref="CommunityStatsResponse.SeasonYear"/>.</param>
/// <param name="FirstWrappedCardUtc">When the first of them was made; null = none.</param>
public sealed record CommunityStatsMemberResponse(
    string Handle,
    string Slug,
    DateTime CreatedUtc,
    DateTime? OnboardingCompletedUtc,
    bool IsProfileVisible,
    bool IsListedInDirectory,
    MvpStatus Mvp,
    HqStatus Hq,
    int WrappedCards,
    DateTime? FirstWrappedCardUtc);

/// <summary>Everything the Community stats dashboard shows; it filters and counts in the browser.</summary>
/// <param name="SeasonYear">The Umbraco Wrapped season the card counts are for (the latest that has started).</param>
/// <param name="CurrentMvpYear">The newest year on the MVP list, null when the list is empty.</param>
/// <param name="ProfilePageUrl">The Community site's profile page, ending in a slash; null when it has none.</param>
/// <param name="HqPending">Members whose HQ status is still being checked: refresh in a minute.</param>
/// <param name="HqFailed">Members whose HQ status couldn't be checked; tried again after 15 minutes.</param>
public sealed record CommunityStatsResponse(
    int SeasonYear,
    int? CurrentMvpYear,
    string? ProfilePageUrl,
    int HqPending,
    int HqFailed,
    IReadOnlyList<CommunityStatsMemberResponse> Members);
