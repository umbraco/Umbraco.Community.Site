using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.ProfileMatchReview.Api.Models;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.ProfileMatchReview.Api;

/// <summary>
/// The members who deleted their account from the account page. Everything this site stored about them is already gone;
/// the external content platform isn't told, so each one is listed (GitHub handle, the platform's profile id when known,
/// when) for a moderator to remove there by hand and then remove from this list. Same moderators as the match review.
/// </summary>
public sealed class DeletedAccountsApiController : ProfileMatchReviewApiControllerBase
{
    private readonly DeletedAccountStore _store;

    public DeletedAccountsApiController(DeletedAccountStore store, IBackOfficeSecurityAccessor backOfficeSecurityAccessor)
        : base(backOfficeSecurityAccessor)
    {
        _store = store;
    }

    /// <summary>Every deleted account still to be dealt with, newest first.</summary>
    [HttpGet("deleted-accounts")]
    [ProducesResponseType<IReadOnlyList<DeletedAccountResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<DeletedAccountResponse>>> List(CancellationToken ct = default)
    {
        if (!IsReviewer)
        {
            return NotReviewer();
        }

        var accounts = await _store.ListAsync(ct);
        return accounts.Select(a => new DeletedAccountResponse(a.Id, a.GitHubHandle, a.PlatformProfileId, a.DeletedUtc)).ToList();
    }

    /// <summary>Removes a deleted account from the list, once it has been removed from the external platform.</summary>
    [HttpDelete("deleted-accounts/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Remove(int id, CancellationToken ct = default)
    {
        if (!IsReviewer)
        {
            return NotReviewer();
        }

        return await _store.RemoveAsync(id, ct) ? NoContent() : NotFound();
    }
}
