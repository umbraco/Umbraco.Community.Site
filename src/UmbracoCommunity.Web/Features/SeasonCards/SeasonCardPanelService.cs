using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.SeasonCards.Data;
using UmbracoCommunity.Web.Features.SeasonCards.Models;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;
using UmbracoCommunity.Web.Models.ViewModels.Components;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Decides whether the account page shows the signed-in member's season card section, and fills it with their cards
/// for the season. Shown only to a signed-in member a season is open to (see <see cref="SeasonCardAccessService"/>).
/// Nobody else sees a member's cards except through a card's share link.
/// </summary>
public sealed class SeasonCardPanelService
{
    private readonly IMemberManager _memberManager;
    private readonly SeasonCardAccessService _access;
    private readonly SeasonCardService _seasonCards;
    private readonly SeasonCardTenant _tenant;

    public SeasonCardPanelService(
        IMemberManager memberManager,
        SeasonCardAccessService access,
        SeasonCardService seasonCards,
        SeasonCardTenant tenant)
    {
        _memberManager = memberManager;
        _access = access;
        _seasonCards = seasonCards;
        _tenant = tenant;
    }

    /// <summary>The section for the signed-in member, or null when it isn't offered to them.</summary>
    public async Task<SeasonCardPanelViewModel?> ForCurrentMemberAsync(IPublishedContent currentPage, Uri baseUri, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null || await _access.GetAvailableSeasonYearAsync(member) is not { } seasonYear)
        {
            return null;
        }

        var cards = await _seasonCards.ListAsync(member.Key, seasonYear, cancellationToken);
        return Panel(cards, _seasonCards.MaxCardsPerSeason, shareId => _tenant.ShareUrl(currentPage, baseUri, shareId), SeasonCardService.IsDrawing(member.Key));
    }

    /// <summary>
    /// The section for these cards (newest first) of a member who can make <paramref name="maxCards"/> per season, and
    /// whether a card of theirs is being drawn right now.
    /// </summary>
    public static SeasonCardPanelViewModel Panel(IReadOnlyList<SeasonCardEntity> cards, int maxCards, Func<string, string?> shareUrl, bool isDrawing = false) =>
        new([.. cards.Select(card => ToDto(card, shareUrl(card.ShareId)))], Math.Max(0, maxCards - cards.Count), maxCards, isDrawing);

    /// <summary>A stored card as a page or the API shows it, its drawing labelled with the animal.</summary>
    public static SeasonCardDto ToDto(SeasonCardEntity card, string? shareUrl) =>
        new(card.AnimalName, card.Reason, SeasonCardSvgSanitizer.ForDisplay(card.Svg, card.AnimalName), shareUrl, card.Story);
}
