namespace UmbracoCommunity.Web.Features.SeasonCards.Models;

/// <summary>The API's answer when a member makes a card.</summary>
/// <param name="Card">The new card.</param>
/// <param name="CardsLeft">How many more cards they can make this season.</param>
public sealed record SeasonCardCreatedDto(SeasonCardDto Card, int CardsLeft);
