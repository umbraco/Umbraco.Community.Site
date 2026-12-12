using UmbracoCommunity.ProfileMatchReview.CommunityStats;

namespace UmbracoCommunity.ProfileMatchReview.Api.Models;

/// <summary>
/// One member profile on the Community stats dashboard: handle, address, the profile's name, dates and flags; never an
/// email.
/// </summary>
/// <param name="Handle">The GitHub handle.</param>
/// <param name="Slug">The profile's address on the profile page (<see cref="CommunityStatsResponse.ProfilePageUrl"/>).</param>
/// <param name="Name">The name the profile shows.</param>
/// <param name="OnboardingCompletedUtc">When the profile was set up; null = not set up.</param>
/// <param name="WrappedCards">How many Umbraco Wrapped cards were made in <see cref="CommunityStatsResponse.SeasonYear"/>.</param>
/// <param name="FirstWrappedCardUtc">When the first of them was made; null = none.</param>
public sealed record CommunityStatsMemberResponse(
    string Handle,
    string Slug,
    string Name,
    DateTime CreatedUtc,
    DateTime? OnboardingCompletedUtc,
    bool IsProfileVisible,
    bool IsListedInDirectory,
    MvpStatus Mvp,
    HqStatus Hq,
    int WrappedCards,
    DateTime? FirstWrappedCardUtc,
    IReadOnlyList<CommunityStatsCardResponse> Cards);

/// <summary>One of a member's Umbraco Wrapped cards.</summary>
/// <param name="Number">The card's place in the member's cards for the season, from 1.</param>
/// <param name="AnimalKind">The kind of animal, as stored with the card; null on cards made before kinds were stored.</param>
/// <param name="ShareId">The token in the card's share page (<see cref="CommunityStatsResponse.WrappedUrl"/>).</param>
public sealed record CommunityStatsCardResponse(int Number, string AnimalName, string? AnimalKind, string ShareId, DateTime CreatedUtc);

/// <summary>Everything the Community stats dashboard shows; it filters and counts in the browser.</summary>
/// <param name="SeasonYear">The Umbraco Wrapped season the card counts are for (the latest that has started).</param>
/// <param name="CurrentMvpYear">The newest year on the MVP list, null when the list is empty.</param>
/// <param name="ProfilePageUrl">The Community site's profile page, ending in a slash; null when it has none.</param>
/// <param name="WrappedUrl">
/// Where Wrapped share pages live on the Community site, ending in a slash (a card is <c>{WrappedUrl}{shareId}</c>);
/// null when it has none. A card's page is only found while its member's profile is public.
/// </param>
/// <param name="HqPending">Members whose HQ status is still being checked: refresh in a minute.</param>
/// <param name="HqFailed">Members whose HQ status couldn't be checked; tried again after 15 minutes.</param>
public sealed record CommunityStatsResponse(
    int SeasonYear,
    int? CurrentMvpYear,
    string? ProfilePageUrl,
    string? WrappedUrl,
    int HqPending,
    int HqFailed,
    IReadOnlyList<CommunityStatsMemberResponse> Members);
