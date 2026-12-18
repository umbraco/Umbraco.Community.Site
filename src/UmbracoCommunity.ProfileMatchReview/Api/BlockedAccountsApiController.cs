using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.ProfileMatchReview.Api.Models;
using UmbracoCommunity.Web.Features.Profiles.Blocking;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;

namespace UmbracoCommunity.ProfileMatchReview.Api;

/// <summary>
/// Accounts moderators blocked (spam, abuse): the GitHub account can't sign up or sign in again, a signed-in member is
/// signed out, and the profile is shown nowhere (see <see cref="BlockedAccountService"/>). Blocking deletes nothing;
/// unblocking lets the account sign in again but leaves the profile hidden. Same moderators as the match review.
/// </summary>
public sealed class BlockedAccountsApiController : ProfileMatchReviewApiControllerBase
{
    private readonly BlockedAccountService _service;

    public BlockedAccountsApiController(BlockedAccountService service, IBackOfficeSecurityAccessor backOfficeSecurityAccessor)
        : base(backOfficeSecurityAccessor)
    {
        _service = service;
    }

    /// <summary>Every blocked account, newest first.</summary>
    [HttpGet("blocked-accounts")]
    [ProducesResponseType<IReadOnlyList<BlockedAccountResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<BlockedAccountResponse>>> List(CancellationToken ct = default)
    {
        if (!IsReviewer)
        {
            return NotReviewer();
        }

        var blocks = await _service.ListAsync(ct);
        return blocks.Select(ToResponse).ToList();
    }

    /// <summary>
    /// Blocks an account by GitHub handle, profile address or profile URL. Answers with the block, also when the account
    /// was already blocked (its profile is hidden again).
    /// </summary>
    [HttpPost("blocked-accounts")]
    [ProducesResponseType<BlockedAccountResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BlockedAccountResponse>> Block([FromBody] BlockAccountRequest request, CancellationToken ct = default)
    {
        if (!IsReviewer)
        {
            return NotReviewer();
        }

        var result = await _service.BlockAsync(request.Handle, request.Reason, CurrentUser?.Name, ct);
        if (result.Status == BlockAccountStatus.InvalidHandle || result.Block == null)
        {
            return Problem(
                title: "Not a GitHub handle",
                detail: "Enter a GitHub handle, a profile address or a profile URL.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return ToResponse(result.Block);
    }

    /// <summary>Removes a block. The account can sign in again; its profile stays hidden until the member shows it.</summary>
    [HttpDelete("blocked-accounts/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unblock(int id, CancellationToken ct = default)
    {
        if (!IsReviewer)
        {
            return NotReviewer();
        }

        return await _service.UnblockAsync(id, ct) ? NoContent() : NotFound();
    }

    private static BlockedAccountResponse ToResponse(BlockedAccountEntity block) =>
        new(block.Id, block.GitHubHandle, block.GitHubUserId, block.Reason, block.BlockedUtc, block.BlockedBy);
}
