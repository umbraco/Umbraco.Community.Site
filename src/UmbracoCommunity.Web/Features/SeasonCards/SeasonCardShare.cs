namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>A card as its public share page and share image show it.</summary>
/// <param name="ShareId">The token in the card's link.</param>
/// <param name="Handle">The member's GitHub handle, for the link to their profile.</param>
/// <param name="DisplayName">The name on the member's public profile.</param>
/// <param name="AnimalName">The animal on the card.</param>
/// <param name="Reason">The stored line about why it fits the member.</param>
/// <param name="Svg">The stored, sanitised SVG.</param>
/// <param name="SeasonYear">The season the card is for.</param>
/// <param name="Story">The stored personal story, or null on an older card.</param>
/// <param name="AvatarUrl">
/// The photo the member's public profile shows (their upload or their GitHub photo, as <c>ProfileAvatarUrlResolver</c>
/// resolves it), or null when there is none. Only the share page shows it, not the share image.
/// </param>
public sealed record SeasonCardShare(
    string ShareId,
    string Handle,
    string DisplayName,
    string AnimalName,
    string Reason,
    string Svg,
    int SeasonYear,
    string? Story = null,
    string? AvatarUrl = null);
