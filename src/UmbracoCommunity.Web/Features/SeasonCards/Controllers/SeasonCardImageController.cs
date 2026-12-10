using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using UmbracoCommunity.Web.Extensions;

namespace UmbracoCommunity.Web.Features.SeasonCards.Controllers;

/// <summary>
/// The share image of a season card, <c>/wrapped/{shareId}.png</c> (routed in <c>UseApplicationEndpoints</c>): a
/// 1200×630 PNG (see <see cref="SeasonCardImageRenderer"/>). Not found while the feature is off, for an unknown card
/// (one deleted with the member's account included), and once the member's profile is hidden.
/// </summary>
public class SeasonCardImageController : Controller
{
    private readonly SeasonCardAccessService _access;
    private readonly SeasonCardService _seasonCards;

    public SeasonCardImageController(SeasonCardAccessService access, SeasonCardService seasonCards)
    {
        _access = access;
        _seasonCards = seasonCards;
    }

    [HttpGet]
    [OutputCache(PolicyName = OutputCachePolicies.ExternalApi)]
    public async Task<IActionResult> Image(string shareId, CancellationToken cancellationToken)
    {
        if (!_access.IsEnabled)
        {
            return NotFound();
        }

        // Only the drawing and whether it may be shown: this plain endpoint has no Umbraco context to build a profile in.
        var svg = await _seasonCards.GetShareImageSvgAsync(shareId, cancellationToken);
        if (svg == null)
        {
            return NotFound();
        }

        // Tagged per card, so a card deleted with the member's account leaves the cache with it (AccountDeletionService).
        HttpContext.Features.Get<IOutputCacheFeature>()?.Context.Tags.Add(SeasonCardRoutes.ImageCacheTag(shareId));
        return File(SeasonCardImageRenderer.Render(svg), "image/png");
    }
}
