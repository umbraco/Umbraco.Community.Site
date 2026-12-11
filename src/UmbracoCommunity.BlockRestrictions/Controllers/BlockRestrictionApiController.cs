using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UmbracoCommunity.BlockRestrictions.Models;

namespace UmbracoCommunity.BlockRestrictions.Controllers;

/// <summary>
/// API controller for block restriction operations.
/// Provides endpoints for:
///   - Resolving effective restrictions for a content node (used by property editors)
///   - CRUD operations on restriction rules (used by the workspace view)
///   - Querying element types and data types (used by the workspace view)
///
/// All endpoints require backoffice authentication (inherited from base controller).
/// Read-only endpoints include response cache headers for browser-level caching.
/// </summary>
public class BlockRestrictionApiController : BlockRestrictionApiControllerBase
{
    private readonly BlockRestrictionService _service;

    public BlockRestrictionApiController(BlockRestrictionService service)
    {
        _service = service;
    }

    /// <summary>
    /// Resolves the effective block restrictions for a content node by walking
    /// up the content tree. This is the primary endpoint called by the restricted
    /// property editors when they load in the content editor.
    ///
    /// For existing content: resolves by walking up from the node in the content tree.
    /// For new content (node doesn't exist yet): falls back to checking the document
    /// type directly, then walking up from the parent node. The contentTypeKey and
    /// parentKey query parameters enable this fallback.
    ///
    /// Returns HasRestrictions=false (fail-open) if no rules are found at any level, and also when
    /// resolution fails entirely (no node and no fallback params). That used to be a 404, but the
    /// backoffice's API client interceptors replace 404 bodies, so an expected outcome isn't sent
    /// as an error.
    ///
    /// Cached for 60s in the browser (same node won't re-fetch during an editing session).
    /// Also cached server-side for 60s in the service layer.
    /// </summary>
    [HttpGet("allowed-blocks/{nodeKey:guid}")]
    [ResponseCache(Duration = 60, Location = ResponseCacheLocation.Client)]
    [ProducesResponseType<AllowedBlocksResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAllowedBlocks(
        Guid nodeKey,
        [FromQuery] Guid? contentTypeKey = null,
        [FromQuery] Guid? parentKey = null)
    {
        // Try the standard resolution path (existing content node).
        var result = await _service.ResolveAllowedBlocksForNodeAsync(nodeKey);

        // If the node wasn't found (new content), fall back to content type + parent.
        if (result == null && (contentTypeKey.HasValue || parentKey.HasValue))
        {
            result = await _service.ResolveForNewContentAsync(contentTypeKey, parentKey);
        }

        // Nothing to resolve from: no restrictions apply (fail-open).
        return Ok(result ?? new AllowedBlocksResponse { HasRestrictions = false });
    }

    /// <summary>
    /// Gets the restriction rule for a specific document type (without tree walking).
    /// Used by the workspace view to load the current config when opening the Blocks tab.
    /// If no rule exists (the doc type inherits from ancestors), the response has HasRule = false.
    /// </summary>
    [HttpGet("rules/{docTypeKey:guid}")]
    [ProducesResponseType<BlockRestrictionRuleDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRule(Guid docTypeKey)
    {
        var result = await _service.GetConfigForDocumentTypeAsync(docTypeKey);
        return Ok(result ?? new BlockRestrictionRuleDto { HasRule = false, DocumentTypeKey = docTypeKey });
    }

    /// <summary>
    /// Creates or updates a restriction rule for a document type.
    /// Called when the user clicks "Update" in the workspace view with restrictions enabled.
    /// Invalidates the server-side resolved cache (via the service's version counter).
    /// </summary>
    [HttpPut("rules/{docTypeKey:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SaveRule(Guid docTypeKey, [FromBody] SaveBlockRestrictionRequest request)
    {
        await _service.SaveConfigAsync(docTypeKey, request.AllowedBlockAliases);
        return NoContent();
    }

    /// <summary>
    /// Deletes the restriction rule for a document type, returning it to inheritance.
    /// Called when the user toggles off restrictions and clicks "Update" in the workspace view.
    /// Idempotent: returns 204 whether or not a rule existed, since either way the document type
    /// is left without one.
    /// </summary>
    [HttpDelete("rules/{docTypeKey:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteRule(Guid docTypeKey)
    {
        await _service.DeleteConfigAsync(docTypeKey);
        return NoContent();
    }

    /// <summary>
    /// Lists all element types in Umbraco (content types where IsElement = true).
    /// Used by the workspace view to populate the block type checklist.
    /// Cached for 5 minutes in the browser — element types change infrequently.
    /// </summary>
    [HttpGet("element-types")]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Client)]
    [ProducesResponseType<List<ElementTypeInfo>>(StatusCodes.Status200OK)]
    public IActionResult GetElementTypes()
    {
        var result = _service.GetAllElementTypes();
        return Ok(result);
    }

    /// <summary>
    /// Lists all data types using the restricted Block Grid or Block List property
    /// editor UIs, along with their configured block element type keys.
    /// Used by the workspace view's "Filter by data type" dropdown.
    /// Cached for 5 minutes in the browser — data type configuration changes infrequently.
    /// </summary>
    [HttpGet("block-data-types")]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Client)]
    [ProducesResponseType<List<BlockDataTypeInfo>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBlockDataTypes()
    {
        var result = await _service.GetBlockDataTypes();
        return Ok(result);
    }

    /// <summary>
    /// Previews what a file import would do without making any changes.
    /// Compares JSON files in umbraco/BlockRestrictions/ against the current DB state.
    /// </summary>
    [HttpGet("file-import/preview")]
    [ProducesResponseType<FileImportPreviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PreviewFileImport()
    {
        var result = await _service.PreviewFileImportAsync();
        return Ok(result);
    }

    /// <summary>
    /// Applies the file import: upserts rules from JSON files and deletes orphaned DB rules.
    /// </summary>
    [HttpPost("file-import/apply")]
    [ProducesResponseType<FileImportApplyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ApplyFileImport()
    {
        var result = await _service.ApplyFileImportAsync();
        return Ok(result);
    }

    /// <summary>
    /// Exports an existing database rule to a JSON file on disk.
    /// Used to create a file for an orphaned DB rule so it persists across environments.
    /// Returns 404 if the document type has no rule in the database (a genuine error here: the
    /// dashboard only offers this for rules it has just listed).
    /// </summary>
    [HttpPost("file-import/export-rule/{docTypeKey:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportRuleToFile(Guid docTypeKey)
    {
        var exported = await _service.ExportRuleToFileAsync(docTypeKey);
        if (!exported)
        {
            // The backoffice's interceptors replace every 404 body with their own "not found" text, so the
            // editor won't see this detail; it's for anyone calling the API directly.
            return Problem(
                title: "Rule not found",
                detail: "This document type has no block restriction rule in the database to export.",
                statusCode: StatusCodes.Status404NotFound);
        }
        return NoContent();
    }

    /// <summary>
    /// Downloads all database rules as a zip archive of JSON files.
    /// </summary>
    [HttpGet("file-import/export-db")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/zip")]
    public async Task<IActionResult> ExportDbRulesAsZip()
    {
        var bytes = await _service.ExportDbRulesAsZipAsync();
        var filename = $"block-restrictions-db-{DateTime.UtcNow:yyyy-MM-dd}.zip";
        return File(bytes, "application/zip", filename);
    }

    /// <summary>
    /// Downloads all JSON files currently on disk as a zip archive.
    /// </summary>
    [HttpGet("file-import/export-files")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/zip")]
    public IActionResult ExportDiskFilesAsZip()
    {
        var bytes = _service.ExportDiskFilesAsZip();
        var filename = $"block-restrictions-files-{DateTime.UtcNow:yyyy-MM-dd}.zip";
        return File(bytes, "application/zip", filename);
    }

    /// <summary>
    /// Uploads a zip archive containing block restriction JSON files and writes them to disk.
    /// </summary>
    [HttpPost("file-import/upload")]
    [ProducesResponseType<FileUploadResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public IActionResult UploadZip(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            // Problem() goes through ProblemDetailsFactory, which sets `type`; the backoffice only keeps
            // bodies that have type, title and status.
            return Problem(
                title: "No file uploaded",
                detail: "Choose a .zip file of block restriction rules, then upload it again.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        using var stream = file.OpenReadStream();
        var result = _service.ImportZipToFiles(stream);
        return Ok(result);
    }
}
