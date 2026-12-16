using Umbraco.Cms.Core.Models.PublishedContent;
using UmbracoCommunity.Web.Features.SeasonCards;

namespace UmbracoCommunity.Web.Models.Pages;

/// <summary>A season card's public share page (see <c>SeasonCardContentFinder</c>).</summary>
public class SeasonCardPageViewModel(IPublishedContent currentPage) : PageViewModelBase(currentPage)
{
    public required string DisplayName { get; init; }

    /// <summary>The season the card is for, named after the year it wraps up (see <c>SeasonCardText.WrappedName</c>).</summary>
    public required int SeasonYear { get; init; }

    public required string AnimalName { get; init; }

    public required string Reason { get; init; }

    /// <summary>The card's personal story, or null on an older card.</summary>
    public string? Story { get; init; }

    /// <summary>The sanitised drawing, labelled for display.</summary>
    public required string Svg { get; init; }

    /// <summary>The photo the member's public profile shows, or null when there is none.</summary>
    public string? AvatarUrl { get; init; }

    /// <summary>What the member did in the wrapped year, or null when the page shows no figures (see <c>SeasonCardService.GetYearStatsAsync</c>).</summary>
    public SeasonCardYearStats? Stats { get; init; }

    /// <summary>The member's public profile, or null when the tenant has no profile page.</summary>
    public string? ProfileUrl { get; init; }

    /// <summary>The "What community animal are you?" invitation under the card, or null when there is none for this viewer (see <c>SeasonCardInvitations</c>).</summary>
    public SeasonCardCallToAction? CallToAction { get; init; }
}
