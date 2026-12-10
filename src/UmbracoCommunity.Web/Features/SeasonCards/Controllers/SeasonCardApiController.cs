using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.SeasonCards.Models;
using UmbracoCommunity.Web.Features.Members;

namespace UmbracoCommunity.Web.Features.SeasonCards.Controllers;

/// <summary>
/// The signed-in member's season cards (see <see cref="SeasonCardService"/>). Always for the signed-in member, never an
/// id from the caller. <c>POST</c> makes their next card for the season and returns it with how many they can still make
/// (<see cref="SeasonCardCreatedDto"/>); 409 once they have made all their cards, 400 with a message for any other
/// refusal. The card is drawn and stored even when the member leaves the page before it is ready (the work only stops
/// when the app shuts down), and it is on the account page when they come back. Every POST must carry the antiforgery request token from <c>api/antiforgery/token</c> in the
/// <c>RequestVerificationToken</c> header. 404 while the feature is off.
/// </summary>
[ApiController]
[AutoValidateAntiforgeryToken]
[RequireMemberArea]
[Route("api/profile/season-card")]
public class SeasonCardApiController : ControllerBase
{
    private const string NotOfferedError = "Umbraco Wrapped isn't available right now.";

    private readonly IMemberManager _memberManager;
    private readonly SeasonCardAccessService _access;
    private readonly SeasonCardService _seasonCards;
    private readonly SeasonCardTenant _tenant;
    private readonly IHostApplicationLifetime _lifetime;

    public SeasonCardApiController(
        IMemberManager memberManager,
        SeasonCardAccessService access,
        SeasonCardService seasonCards,
        SeasonCardTenant tenant,
        IHostApplicationLifetime lifetime)
    {
        _lifetime = lifetime;
        _memberManager = memberManager;
        _access = access;
        _seasonCards = seasonCards;
        _tenant = tenant;
    }

    [HttpPost]
    public async Task<IActionResult> Create()
    {
        if (!_access.IsEnabled)
        {
            return NotFound();
        }

        // Always the signed-in member's own cards.
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        if (await _access.GetAvailableSeasonYearAsync(member) is not { } seasonYear)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = NotOfferedError });
        }

        var requestUri = new Uri($"{Request.Scheme}://{Request.Host}/");
        var sectionsOpenToAll = _tenant.SectionsOpenToAll(requestUri);

        // Not the request's token: leaving or reloading the page must not stop the card being drawn and stored.
        var result = await _seasonCards.CreateNextAsync(member.Key, seasonYear, sectionsOpenToAll, _lifetime.ApplicationStopping);

        // Nobody is waiting for the answer any more: the card is stored, and the account page shows it.
        if (HttpContext.RequestAborted.IsCancellationRequested)
        {
            return new EmptyResult();
        }

        return ToResponse(result, shareId => _tenant.ShareUrl(requestUri, shareId));
    }

    /// <summary>The response for <paramref name="result"/>: the new card, 409 when all cards are made, otherwise 400.</summary>
    internal static IActionResult ToResponse(SeasonCardCreateResult result, Func<string, string?> shareUrl)
    {
        if (result.Card is { } card)
        {
            return new OkObjectResult(new SeasonCardCreatedDto(SeasonCardPanelService.ToDto(card, shareUrl(card.ShareId)), result.CardsLeft));
        }

        var body = new { error = result.Error };
        return result.LimitReached ? new ConflictObjectResult(body) : new BadRequestObjectResult(body);
    }
}
