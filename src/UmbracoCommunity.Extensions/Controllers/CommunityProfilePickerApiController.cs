using Asp.Versioning;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UmbracoCommunity.Extensions.Infrastructure;
using UmbracoCommunity.Web.Features.Profiles.RichTextLinks;

namespace UmbracoCommunity.Extensions.Controllers;

/// <summary>
/// Backs the rich text editor's <em>Link to community profile</em> picker: finds the profiles an editor may link to
/// from a page, which depend on the page's site.
/// </summary>
[ApiVersion("1.0")]
[ApiExplorerSettings(GroupName = "UmbracoCommunity.Extensions")]
public sealed class CommunityProfilePickerApiController(RichTextProfilePickerService picker) : UmbracoCommunityExtensionsApiControllerBase
{
    /// <summary>
    /// Profiles matching <paramref name="query"/> that a link on the page with key <paramref name="contentKey"/> may
    /// point to (for a page that isn't saved yet, the page it's created under).
    /// </summary>
    [HttpGet("community-profiles/search")]
    [ProducesResponseType<RichTextProfilePickerResults>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RichTextProfilePickerResults>> SearchCommunityProfiles(
        [FromQuery] Guid contentKey,
        [FromQuery] string? query,
        CancellationToken cancellationToken)
        => await picker.SearchAsync(await picker.TenantForAsync(contentKey), query, cancellationToken);

    /// <summary>The profile of <paramref name="memberKey"/>, when a link on the page with key <paramref name="contentKey"/> may point to it.</summary>
    [HttpGet("community-profiles/{memberKey:guid}")]
    [ProducesResponseType<RichTextProfilePickerProfile>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RichTextProfilePickerProfile>> GetCommunityProfile(
        Guid memberKey,
        [FromQuery] Guid contentKey,
        CancellationToken cancellationToken)
        => await picker.GetAsync(await picker.TenantForAsync(contentKey), memberKey, cancellationToken) is { } profile
            ? profile
            : Problem(
                title: "Profile not available",
                detail: "This profile isn't public, or isn't listed in the community directory, on this page's site.",
                statusCode: StatusCodes.Status404NotFound);
}
