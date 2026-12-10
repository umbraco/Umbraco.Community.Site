using UmbracoCommunity.Web.Features.SeasonCards.Data;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// The outcome of asking for a season card: the new card and how many the member can still make this season, or a
/// message for the member saying why there is none (their cards are then unchanged).
/// </summary>
public sealed record SeasonCardCreateResult(SeasonCardEntity? Card, string? Error)
{
    public const string NoProfileError = "Finish setting up your profile first, then come back for your card.";

    public const string HiddenProfileError =
        "Your card is drawn from your public profile, and yours is hidden at the moment. Show your profile, then come back for your card.";

    public const string TooSoonError = "You've just made a card. Try again in a bit.";

    public const string TryAgainLaterError = "We couldn't draw your card just now. Please try again later.";

    /// <summary>How many more cards the member can make this season, after this one. 0 on a failure.</summary>
    public int CardsLeft { get; init; }

    /// <summary>True when the member has already made all their cards for the season.</summary>
    public bool LimitReached { get; init; }

    /// <summary>The message for a member who has made all their cards for the season.</summary>
    public static string AllMadeError(int maxCards) =>
        maxCards == 1
            ? "You've made your Umbraco Wrapped card for this year."
            : $"You've made all {maxCards} of your Umbraco Wrapped cards for this year.";

    public static SeasonCardCreateResult Success(SeasonCardEntity card, int cardsLeft) => new(card, null) { CardsLeft = cardsLeft };

    public static SeasonCardCreateResult Failure(string error) => new(null, error);

    public static SeasonCardCreateResult AllMade(int maxCards) => new(null, AllMadeError(maxCards)) { LimitReached = true };
}
