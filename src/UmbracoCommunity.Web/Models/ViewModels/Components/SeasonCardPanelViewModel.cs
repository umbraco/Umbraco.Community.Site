using UmbracoCommunity.Web.Features.SeasonCards.Models;

namespace UmbracoCommunity.Web.Models.ViewModels.Components;

/// <summary>
/// The season card section on the account page (<c>Views/Partials/Components/SeasonCardPanel.cshtml</c>): the member's cards for the open season and whether they
/// can make another.
/// </summary>
/// <param name="Cards">The member's cards for the season, newest first. Empty before they have made one.</param>
/// <param name="CardsLeft">How many more cards they can make this season.</param>
/// <param name="MaxCards">How many cards a member can make per season.</param>
/// <param name="IsDrawing">
/// A card for the member is being drawn right now (on this server, see <c>SeasonCardService.IsDrawing</c>): the section
/// says so instead of offering the button.
/// </param>
public sealed record SeasonCardPanelViewModel(IReadOnlyList<SeasonCardDto> Cards, int CardsLeft, int MaxCards, bool IsDrawing = false)
{
    /// <summary>What the section says, in place of the button, while a card is being drawn.</summary>
    public const string DrawingMessage = "Your new card is still being drawn. Come back in a minute to see it.";
}
