using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Community.NotFoundTracker.Models.Api;
using Umbraco.Community.NotFoundTracker.Models.Entities;
using Umbraco.Community.NotFoundTracker.Services;

namespace Umbraco.Community.NotFoundTracker.Controllers;

public sealed class NotFoundTrackerApiController : NotFoundTrackerApiControllerBase
{
    private readonly INotFoundHitService _hits;
    private readonly INotFoundIgnoreRuleService _rules;
    private readonly INotFoundRedirectService _redirects;
    private readonly INotFoundUserScopeService _scope;
    private readonly NotFoundHostnameGroupService _hostnameGroups;
    private readonly Infrastructure.AutoPresetSeedingService _seedingService;

    public NotFoundTrackerApiController(
        INotFoundHitService hits,
        INotFoundIgnoreRuleService rules,
        INotFoundRedirectService redirects,
        INotFoundUserScopeService scope,
        NotFoundHostnameGroupService hostnameGroups,
        Infrastructure.AutoPresetSeedingService seedingService)
    {
        _hits = hits;
        _rules = rules;
        _redirects = redirects;
        _scope = scope;
        _hostnameGroups = hostnameGroups;
        _seedingService = seedingService;
    }

    [HttpGet("hits")]
    [ProducesResponseType<HitListResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<HitListResponse>> ListHits(
        [FromQuery(Name = "hostname")] string[]? hostname,
        [FromQuery] byte? status,
        [FromQuery] string? search,
        [FromQuery] byte sort = 0,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 25,
        CancellationToken ct = default)
    {
        var hostnames = hostname?
            .Where(h => !string.IsNullOrEmpty(h))
            .Select(Matching.UrlNormalizer.NormalizeHostname)
            .Where(h => !string.IsNullOrEmpty(h))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var query = new HitListQuery
        {
            Hostnames = hostnames is { Count: > 0 } ? hostnames : null,
            Status = status.HasValue ? (HitStatus)status.Value : HitStatus.Active,
            Search = search,
            Sort = (HitSort)sort,
            Skip = Math.Max(0, skip),
            Take = Math.Clamp(take, 1, 200),
        };

        var (items, total) = await _hits.ListAsync(query, await _scope.GetCurrentScopeAsync(ct), ct);
        return Ok(new HitListResponse
        {
            Total = total,
            Items = items.Select(MapItem).ToList(),
        });
    }

    [HttpGet("hits/{id:int}")]
    [ProducesResponseType<HitDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<HitDetail>> GetHit(int id, CancellationToken ct)
    {
        var hit = await _hits.GetAsync(id, await _scope.GetCurrentScopeAsync(ct), ct);
        if (hit is null) return NotFound();

        return Ok(new HitDetail
        {
            Id = hit.Id,
            Hostname = hit.Hostname,
            Path = hit.Path,
            HitCount = hit.HitCount,
            FirstSeenUtc = hit.FirstSeenUtc,
            LastSeenUtc = hit.LastSeenUtc,
            LastUserAgent = hit.LastUserAgent,
            Status = (byte)hit.Status,
            QueryStrings = hit.QueryStrings.Select(q => new HitQueryStringItem
            {
                QueryString = q.QueryString,
                HitCount = q.HitCount,
                LastSeenUtc = q.LastSeenUtc,
            }).ToList(),
        });
    }

    [HttpGet("hits/hostnames")]
    [ProducesResponseType<IReadOnlyList<string>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<string>>> GetHostnames(CancellationToken ct)
    {
        var hosts = await _hits.GetDistinctHostnamesAsync(await _scope.GetCurrentScopeAsync(ct), ct);
        return Ok(hosts);
    }

    [HttpGet("hits/hostname-groups")]
    [ProducesResponseType<IReadOnlyList<HostnameGroup>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<HostnameGroup>>> GetHostnameGroups(CancellationToken ct)
    {
        var groups = await _hostnameGroups.GetGroupsAsync(await _scope.GetCurrentScopeAsync(ct), ct);
        return Ok(groups);
    }

    [HttpDelete("hits/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteHit(int id, CancellationToken ct)
    {
        var ok = await _hits.DeleteAsync(id, await _scope.GetCurrentScopeAsync(ct), ct);
        return ok ? NoContent() : NotFound();
    }

    [HttpPost("hits/bulk-delete")]
    [ProducesResponseType<BulkOpResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<BulkOpResponse>> BulkDeleteHits([FromBody] BulkIdsRequest request, CancellationToken ct)
    {
        var (processed, skipped) = await _hits.BulkDeleteAsync(request.Ids, await _scope.GetCurrentScopeAsync(ct), ct);
        return Ok(new BulkOpResponse { Processed = processed, Skipped = skipped });
    }

    [HttpPost("hits/{id:int}/redirect")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateRedirect(int id, [FromBody] CreateRedirectRequest request, CancellationToken ct)
    {
        var result = await _redirects.CreateRedirectForHitAsync(id, request.TargetContentKey, request.Culture, await _scope.GetCurrentScopeAsync(ct), ct);

        return result.Kind switch
        {
            RedirectResultKind.Ok => NoContent(),
            RedirectResultKind.HitNotFound => NotFound(),
            RedirectResultKind.Forbidden => Problem(
                title: "No access to this site", detail: result.Reason, statusCode: StatusCodes.Status403Forbidden),
            RedirectResultKind.TargetContentNotFound => Problem(
                title: "Target content not found",
                detail: "The page you picked isn't published, so it can't be a redirect target.",
                statusCode: StatusCodes.Status400BadRequest),
            RedirectResultKind.TargetContentNotAccessible => Problem(
                title: "No access to the target content", detail: result.Reason, statusCode: StatusCodes.Status403Forbidden),
            _ => Problem(
                title: "Redirect failed", detail: result.Reason, statusCode: StatusCodes.Status500InternalServerError),
        };
    }

    [HttpPost("hits/{id:int}/ignore")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateIgnoreFromHit(
        int id, [FromBody] CreateIgnoreRuleRequest request, CancellationToken ct)
    {
        var scope = await _scope.GetCurrentScopeAsync(ct);

        // Resolve the hit so we can flip its status after rule creation.
        var hit = await _hits.GetAsync(id, scope, ct);
        if (hit is null) return NotFound();

        // Create the rule.
        var ruleResult = await _rules.CreateAsync(
            new CreateIgnoreRuleInput(request.Path, (IgnoreMatchType)request.MatchType, request.Hostname, request.Note),
            scope, ct);

        if (ruleResult.Result != IgnoreRuleMutationResult.Ok)
            return MapMutation(ruleResult);

        // Delete the hit — the editor's intent ("ignore this URL") means stop showing it.
        // The ignore rule prevents future recording; deleting the existing row clears it now.
        await _hits.DeleteAsync(id, scope, ct);

        return NoContent();
    }

    [HttpPost("hits/bulk-ignore")]
    [ProducesResponseType<BulkOpResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<BulkOpResponse>> BulkIgnoreHits([FromBody] BulkIgnoreRequest request, CancellationToken ct)
    {
        var scope = await _scope.GetCurrentScopeAsync(ct);
        var matchType = (IgnoreMatchType)request.MatchType;
        var processed = 0;
        var skipped = 0;

        foreach (var id in request.Ids)
        {
            var hit = await _hits.GetAsync(id, scope, ct);
            if (hit is null) { skipped++; continue; }

            var ruleResult = await _rules.CreateAsync(
                new CreateIgnoreRuleInput(hit.Path, matchType, hit.Hostname, Note: null),
                scope, ct);

            if (ruleResult.Result == IgnoreRuleMutationResult.Ok)
            {
                await _hits.DeleteAsync(id, scope, ct);
                processed++;
            }
            else
            {
                // Duplicate rule, forbidden, etc. — count as skipped.
                skipped++;
            }
        }

        return Ok(new BulkOpResponse { Processed = processed, Skipped = skipped });
    }

    [HttpGet("ignore-rules")]
    [ProducesResponseType<IReadOnlyList<IgnoreRuleItem>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<IgnoreRuleItem>>> ListIgnoreRules(CancellationToken ct)
    {
        var rules = await _rules.ListAsync(await _scope.GetCurrentScopeAsync(ct), ct);
        return Ok(rules.Select(MapRule).ToList());
    }

    [HttpPost("ignore-rules")]
    [ProducesResponseType<IgnoreRuleItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateIgnoreRule([FromBody] CreateIgnoreRuleRequest request, CancellationToken ct)
    {
        var result = await _rules.CreateAsync(
            new CreateIgnoreRuleInput(request.Path, (IgnoreMatchType)request.MatchType, request.Hostname, request.Note),
            await _scope.GetCurrentScopeAsync(ct), ct);

        return MapMutation(result);
    }

    [HttpPut("ignore-rules/{id:int}")]
    [ProducesResponseType<IgnoreRuleItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateIgnoreRule(int id, [FromBody] UpdateIgnoreRuleRequest request, CancellationToken ct)
    {
        var result = await _rules.UpdateAsync(id,
            new UpdateIgnoreRuleInput(request.Path, (IgnoreMatchType)request.MatchType, request.Hostname, request.Note),
            await _scope.GetCurrentScopeAsync(ct), ct);

        return MapMutation(result);
    }

    [HttpDelete("ignore-rules/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteIgnoreRule(int id, CancellationToken ct)
    {
        var result = await _rules.DeleteAsync(id, await _scope.GetCurrentScopeAsync(ct), ct);
        return MapMutation(result);
    }

    [HttpPost("ignore-rules/reseed-auto-preset")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ReseedAutoPreset(CancellationToken ct)
    {
        var scope = await _scope.GetCurrentScopeAsync(ct);
        if (!scope.HasFullAccess)
        {
            return Problem(
                title: "Full access required",
                detail: "Re-seeding the auto-preset needs access to every site.",
                statusCode: StatusCodes.Status403Forbidden);
        }
        await _seedingService.SeedAndReconcileAsync(ct);
        return NoContent();
    }

    private IActionResult MapMutation(IgnoreRuleMutation m) => m.Result switch
    {
        IgnoreRuleMutationResult.Ok => m.Entity is null ? NoContent() : Ok(MapRule(m.Entity)),
        IgnoreRuleMutationResult.NotFound => NotFound(),
        // The backoffice replaces 403 bodies with its own generic permissions message, so the
        // detail here only reaches API callers outside the backoffice.
        IgnoreRuleMutationResult.Forbidden => Problem(
            title: "Not allowed", detail: m.Reason, statusCode: StatusCodes.Status403Forbidden),
        IgnoreRuleMutationResult.ReadOnly => Problem(
            title: "Rule is read-only", detail: m.Reason, statusCode: StatusCodes.Status409Conflict),
        IgnoreRuleMutationResult.Conflict => Problem(
            title: "Ignore rule already exists",
            detail: m.Reason ?? "An ignore rule with this hostname, match type, and path already exists.",
            statusCode: StatusCodes.Status409Conflict),
        IgnoreRuleMutationResult.InvalidInput => Problem(
            title: "Invalid ignore rule", detail: m.Reason, statusCode: StatusCodes.Status400BadRequest),
        _ => Problem(title: "Ignore rule change failed", statusCode: StatusCodes.Status500InternalServerError),
    };

    private static IgnoreRuleItem MapRule(NotFoundIgnoreRuleEntity r) => new()
    {
        Id = r.Id,
        Hostname = r.Hostname,
        MatchType = (byte)r.MatchType,
        Path = r.Path,
        Source = (byte)r.Source,
        Note = r.Note,
        CreatedUtc = r.CreatedUtc,
        IsReadOnly = r.Source == IgnoreRuleSource.ConfigSeeded,
    };

    private static HitListItem MapItem(HitListRow row) => new()
    {
        Id = row.Hit.Id,
        Hostname = row.Hit.Hostname,
        Path = row.Hit.Path,
        HitCount = row.Hit.HitCount,
        FirstSeenUtc = row.Hit.FirstSeenUtc,
        LastSeenUtc = row.Hit.LastSeenUtc,
        Status = (byte)row.Hit.Status,
        QueryStringCount = row.QueryStringCount,
    };
}
