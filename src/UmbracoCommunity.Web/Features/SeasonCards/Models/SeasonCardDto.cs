namespace UmbracoCommunity.Web.Features.SeasonCards.Models;

/// <summary>One of a member's cards as the account page and the API show it, with its own share link.</summary>
/// <param name="AnimalName">The animal on the card.</param>
/// <param name="Reason">Why it fits the member.</param>
/// <param name="Svg">The sanitised drawing, labelled for display (see <see cref="Svg.SeasonCardSvgSanitizer.ForDisplay"/>).</param>
/// <param name="ShareUrl">The card's public page.</param>
/// <param name="Story">A few personal sentences under the reason. Null on cards made before there were stories.</param>
public sealed record SeasonCardDto(string AnimalName, string Reason, string Svg, string? ShareUrl, string? Story = null);
