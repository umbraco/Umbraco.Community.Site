using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.ProfileMatchReview.Api.Models;
using UmbracoCommunity.ProfileMatchReview.CommunityStats;

namespace UmbracoCommunity.ProfileMatchReview.Api;

/// <summary>
/// The Community stats dashboard's data: every member profile with its Umbraco Wrapped cards, MVP and HQ status. The
/// dashboard filters and counts in the browser. Same reviewers as the match review; not cached, as it's live.
/// </summary>
public sealed class CommunityStatsApiController : ProfileMatchReviewApiControllerBase
{
    private readonly CommunityStatsService _service;

    public CommunityStatsApiController(CommunityStatsService service, IBackOfficeSecurityAccessor backOfficeSecurityAccessor)
        : base(backOfficeSecurityAccessor)
    {
        _service = service;
    }

    /// <summary>Every member profile, newest first. May wait up to about 10 seconds while HQ statuses are checked.</summary>
    [HttpGet("community-stats")]
    [ProducesResponseType<CommunityStatsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CommunityStatsResponse>> Get(CancellationToken ct = default)
    {
        if (!IsReviewer)
        {
            return NotReviewer();
        }

        return await _service.GetAsync(ct);
    }
}
