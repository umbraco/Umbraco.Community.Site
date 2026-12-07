using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles.Controllers;

/// <summary>
/// Lets the signed-in member choose what their timeline's "Highlights" view is made of: the sections, and single items
/// added one by one (see <see cref="ProfileHighlights"/>). The stored choices come with <c>GET api/profile/display</c>.
/// Always scoped to the current member, never trusting an id from the caller, and only for members who are offered the
/// display choices (see <see cref="ProfileAccessService.CanChooseProfileDisplayAsync"/>). Every PUT must carry the
/// antiforgery request token from <c>api/antiforgery/token</c> in the <c>RequestVerificationToken</c> header.
/// </summary>
[ApiController]
[AutoValidateAntiforgeryToken]
[RequireMemberArea]
[Route("api/profile/highlights")]
public class ProfileHighlightsApiController : ControllerBase
{
    private const string NotOfferedError = "Choosing what your profile shows isn't available to you yet.";
    private const string NoProfileError = "Finish setting up your profile first.";

    private readonly IMemberManager _memberManager;
    private readonly MemberProfileStore _store;
    private readonly ProfileAccessService _profileAccessService;

    public ProfileHighlightsApiController(
        IMemberManager memberManager,
        MemberProfileStore store,
        ProfileAccessService profileAccessService)
    {
        _memberManager = memberManager;
        _store = store;
        _profileAccessService = profileAccessService;
    }

    /// <summary>
    /// Replaces the member's highlight choices. <c>sections</c> null goes back to the default highlights; an empty list
    /// leaves only the items added one by one. Item ids aren't checked against the member's activity: one that isn't
    /// there is simply ignored when the timeline is shown, as hidden item ids are.
    /// </summary>
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] UpdateProfileHighlightsRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        if (!await _profileAccessService.CanChooseProfileDisplayAsync())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = NotOfferedError });
        }

        if (!ProfileHighlights.TryNormalize(request, out var choices, out var error))
        {
            return BadRequest(new { error });
        }

        var existing = await _store.GetByMemberKeyAsync(member.Key, cancellationToken);
        if (existing?.OnboardingStatus != OnboardingStatus.Completed)
        {
            return BadRequest(new { error = NoProfileError });
        }

        var entity = await _store.SetHighlightChoicesAsync(member.Key, choices, cancellationToken);
        if (entity == null)
        {
            return BadRequest(new { error = NoProfileError });
        }

        return Ok(ToResponse(ProfileHighlights.StoredChoices(entity)));
    }

    internal static ProfileHighlightsResponse ToResponse(ProfileHighlightChoices choices) =>
        new(choices.Sections, choices.ActivityIds, ProfileHighlights.DefaultSections);
}
