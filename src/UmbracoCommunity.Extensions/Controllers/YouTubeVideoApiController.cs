using Asp.Versioning;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Extensions.Infrastructure;
using UmbracoCommunity.Extensions.Models;
using UmbracoCommunity.Web.Features.YouTube;

namespace UmbracoCommunity.Extensions.Controllers;

/// <summary>
/// Backs the YouTube video picker: looks up a video's title and stills, and imports the chosen still into the
/// Media library as its poster.
/// </summary>
[ApiVersion("1.0")]
[ApiExplorerSettings(GroupName = "UmbracoCommunity.Extensions")]
public sealed class YouTubeVideoApiController : UmbracoCommunityExtensionsApiControllerBase
{
    private readonly IYouTubePosterService _posters;
    private readonly IBackOfficeSecurityAccessor _backOfficeSecurityAccessor;

    public YouTubeVideoApiController(IYouTubePosterService posters, IBackOfficeSecurityAccessor backOfficeSecurityAccessor)
    {
        _posters = posters;
        _backOfficeSecurityAccessor = backOfficeSecurityAccessor;
    }

    [HttpGet("youtube/preview")]
    [ProducesResponseType<YouTubeVideoPreview>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<YouTubeVideoPreview>> GetPreview([FromQuery] string url, CancellationToken cancellationToken)
    {
        var preview = await _posters.GetPreviewAsync(url, cancellationToken);
        return preview is null ? NotAYouTubeVideo() : preview;
    }

    [HttpPost("youtube/posters")]
    [ProducesResponseType<YouTubePoster>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<YouTubePoster>> ImportPoster(ImportYouTubePosterRequest request, CancellationToken cancellationToken)
    {
        if (_backOfficeSecurityAccessor.BackOfficeSecurity?.CurrentUser is not { } user) return Forbid();
        if (!await _posters.CanImportAsync(user))
        {
            // 409, not 403: the user may use this endpoint, but their Media start nodes leave nowhere to import to.
            // The editor needs to read this message, and the backoffice's interceptors replace every 403 body.
            return Problem(
                title: "Can't import stills",
                detail: "Importing a still needs access to a folder in the Media library. Choose an image from the Media library instead.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var poster = await _posters.ImportStillAsync(request.Url, request.Variant, request.ContentKey, request.Title, user, cancellationToken);
        return poster is null
            ? Problem(
                title: "Couldn't import the still",
                detail: "Check the link is a public YouTube video, then try another still.",
                statusCode: StatusCodes.Status400BadRequest)
            : poster;
    }

    [HttpGet("youtube/posters/{mediaKey:guid}")]
    [ProducesResponseType<YouTubePoster>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<YouTubePoster>> GetPoster(Guid mediaKey)
        => _backOfficeSecurityAccessor.BackOfficeSecurity?.CurrentUser is { } user && await _posters.GetPosterAsync(mediaKey, user) is { } poster
            ? poster
            : Problem(title: "Poster not found", detail: "There is no image with this key that you can access.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult NotAYouTubeVideo()
        => Problem(
            title: "Not a YouTube video",
            detail: "Paste a link to a single YouTube video, such as https://www.youtube.com/watch?v=…",
            statusCode: StatusCodes.Status400BadRequest);
}
