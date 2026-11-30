using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Web.Common.Security;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles.Controllers;

/// <summary>
/// Lets the signed-in member delete their own account (the account page's Delete account panel). Always the current
/// member, never one named by the caller, and only when the GitHub handle they typed to confirm matches theirs (checked
/// here again, whatever the page did). The work is <see cref="AccountDeletionService"/>; afterwards the member is signed
/// out. Like the other member APIs it needs the antiforgery request token from <c>api/antiforgery/token</c> in the
/// <c>RequestVerificationToken</c> header.
/// </summary>
[ApiController]
[AutoValidateAntiforgeryToken]
[Route("api/profile/account")]
public class AccountDeletionApiController : ControllerBase
{
    // Shown to the member as they are.
    internal const string MismatchMessage = "Type your GitHub username exactly as shown to confirm.";
    internal const string FailedMessage = "We couldn't delete your account just now. Nothing was removed, so please try again in a moment.";

    private readonly IMemberManager _memberManager;
    private readonly IMemberSignInManager _signInManager;
    private readonly AccountDeletionService _accountDeletionService;
    private readonly ILogger<AccountDeletionApiController> _logger;

    public AccountDeletionApiController(
        IMemberManager memberManager,
        IMemberSignInManager signInManager,
        AccountDeletionService accountDeletionService,
        ILogger<AccountDeletionApiController> logger)
    {
        _memberManager = memberManager;
        _signInManager = signInManager;
        _accountDeletionService = accountDeletionService;
        _logger = logger;
    }

    /// <summary>
    /// Deletes the current member's account and signs them out. 204 when done (also when a clean-up step failed: their
    /// profile is gone either way, and the failure is logged for administrators); 400 when the confirmation doesn't
    /// match; 500 when nothing could be deleted, in which case the member stays signed in and can try again.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> Delete([FromBody] DeleteAccountRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        var handle = member.UserName;
        if (string.IsNullOrWhiteSpace(handle) || !AccountDeletionService.ConfirmationMatches(request.Confirmation, handle))
        {
            return BadRequest(new { error = MismatchMessage });
        }

        var status = await _accountDeletionService.DeleteAsync(member.Key, handle, cancellationToken);
        if (status == AccountDeletionStatus.Failed)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = FailedMessage });
        }

        try
        {
            // Clears all four of Umbraco's member cookies, like LoginController.Logout.
            await _signInManager.SignOutAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not sign out {Handle} after deleting their account", handle);
        }

        return NoContent();
    }
}
