using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Web.Common.Authorization;
using UmbracoCommunity.Extensions.Infrastructure;
using UmbracoCommunity.Web.Features.Seed;

namespace UmbracoCommunity.Extensions.Controllers;

[ApiVersion("1.0")]
[ApiExplorerSettings(GroupName = "UmbracoCommunity.Extensions")]
[Authorize(Policy = AuthorizationPolicies.SectionAccessSettings)]
public sealed class SeedExportApiController : UmbracoCommunityExtensionsApiControllerBase
{
    private readonly ISeedExportService _service;
    private readonly ILogger<SeedExportApiController> _logger;

    public SeedExportApiController(ISeedExportService service, ILogger<SeedExportApiController> logger)
    {
        _service = service;
        _logger = logger;
    }

    [HttpGet("seed/status")]
    [ProducesResponseType<SeedExportStatus>(StatusCodes.Status200OK)]
    public ActionResult<SeedExportStatus> Status() => _service.GetStatus();

    [HttpPost("seed/regenerate")]
    [ProducesResponseType<SeedExportStatus>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public IActionResult Regenerate()
    {
        if (_service.GetStatus().IsRunning)
        {
            // ProblemDetails rather than the status object: the backoffice's response interceptors only keep a
            // 409 body that looks like ProblemDetails. The dashboard reloads the status itself afterwards.
            return Problem(
                title: "A regeneration is already in progress",
                detail: "Wait for the current snapshot export to finish, then try again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _service.RegenerateAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Manual seed regenerate failed.");
            }
        });

        return Accepted(_service.GetStatus());
    }
}
