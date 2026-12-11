using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.Profiles.Search;
using UmbracoCommunity.Web.Features.Profiles.Slugs;
using UmbracoCommunity.Web.Features.Members;

namespace UmbracoCommunity.Web.Features.Profiles.Controllers;

/// <summary>
/// Profile-editing API behind the Account page (avatar, name, headline, bio, address, visibility) —
/// always scoped to the current signed-in member, never trusting an id from the caller.
/// Every POST, PUT and DELETE must carry the antiforgery request token from
/// <c>api/antiforgery/token</c> in the <c>RequestVerificationToken</c> header.
/// </summary>
[ApiController]
[AutoValidateAntiforgeryToken]
[RequireMemberArea]
[Route("api/profile")]
public class ProfileApiController : ControllerBase
{
    private readonly IMemberManager _memberManager;
    private readonly MemberProfileStore _store;
    private readonly ProfileAvatarUrlResolver _avatarUrlResolver;
    private readonly AvatarUploadService _avatarUploadService;
    private readonly CommunityProfilesIndexer? _profilesIndexer;

    public ProfileApiController(
        IMemberManager memberManager,
        MemberProfileStore store,
        ProfileAvatarUrlResolver avatarUrlResolver,
        AvatarUploadService avatarUploadService,
        CommunityProfilesIndexer? profilesIndexer = null)
    {
        _profilesIndexer = profilesIndexer;
        _memberManager = memberManager;
        _store = store;
        _avatarUrlResolver = avatarUrlResolver;
        _avatarUploadService = avatarUploadService;
    }

    /// <summary>Sets the member's own bio. Empty or whitespace-only text clears it, so no bio is shown.</summary>
    [HttpPut("bio")]
    public async Task<IActionResult> UpdateBio([FromBody] UpdateBioRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        if (ProfileText.Normalize(request.Bio) is { Length: > ProfileText.MaxBioLength })
        {
            return BadRequest(new { error = $"Bio must be {ProfileText.MaxBioLength} characters or fewer." });
        }

        var entity = await _store.UpdateBioAsync(member.Key, request.Bio, cancellationToken);
        if (entity == null)
        {
            return BadRequest(new { error = "Onboarding hasn't been started yet." });
        }

        return Ok(ToDetailsResponse(entity));
    }

    /// <summary>Sets the member's own headline. Empty or whitespace-only text clears it, so no headline is shown.</summary>
    [HttpPut("headline")]
    public async Task<IActionResult> UpdateHeadline([FromBody] UpdateHeadlineRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        if (ProfileText.Normalize(request.Headline) is { Length: > ProfileText.MaxHeadlineLength })
        {
            return BadRequest(new { error = $"Headline must be {ProfileText.MaxHeadlineLength} characters or fewer." });
        }

        var entity = await _store.UpdateHeadlineAsync(member.Key, request.Headline, cancellationToken);
        if (entity == null)
        {
            return BadRequest(new { error = "Onboarding hasn't been started yet." });
        }

        return Ok(ToDetailsResponse(entity));
    }

    /// <summary>Sets the member's own display name. A name is required: empty or whitespace-only text is refused.</summary>
    [HttpPut("display-name")]
    public async Task<IActionResult> UpdateDisplayName([FromBody] UpdateDisplayNameRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        var displayName = ProfileText.Normalize(request.DisplayName);
        if (displayName == null)
        {
            return BadRequest(new { error = "Please enter your name. It can't be empty." });
        }

        if (displayName.Length > ProfileText.MaxDisplayNameLength)
        {
            return BadRequest(new { error = $"Display name must be {ProfileText.MaxDisplayNameLength} characters or fewer." });
        }

        var entity = await _store.UpdateDisplayNameAsync(member.Key, displayName, cancellationToken);
        if (entity == null)
        {
            return BadRequest(new { error = "Onboarding hasn't been started yet." });
        }

        await RefreshSearchAsync(member.Key, cancellationToken);
        return Ok(ToDetailsResponse(entity));
    }

    /// <summary>
    /// Changes the address of the member's public profile. Letters, digits and single hyphens (GitHub's username
    /// rules), stored lower-case. 409 when another member has it as their address or GitHub handle. The address left
    /// behind is free for others; the member's GitHub handle keeps redirecting to the new one.
    /// </summary>
    [HttpPut("slug")]
    public async Task<IActionResult> UpdateSlug([FromBody] UpdateProfileSlugRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        var slug = ProfileSlug.Normalize(request.Slug);
        if (slug == null)
        {
            return BadRequest(new
            {
                error = $"Use letters, numbers and single hyphens, up to {ProfileSlug.MaxLength} characters, not starting or ending with a hyphen.",
            });
        }

        var (result, entity) = await _store.ChangeSlugAsync(member.Key, slug, cancellationToken);
        return result switch
        {
            ProfileSlugChange.NoProfile => BadRequest(new { error = "Onboarding hasn't been started yet." }),
            ProfileSlugChange.Taken => Conflict(new { error = $"\"{slug}\" is already someone else's address. Please choose another one." }),
            _ => Ok(new ProfileSlugResponse(entity!.Slug)),
        };
    }

    /// <summary>
    /// Shows or hides the current member's profile. To everyone but its owner, a hidden profile
    /// renders as if the handle had no profile at all.
    /// </summary>
    [HttpPut("visibility")]
    public async Task<IActionResult> UpdateVisibility([FromBody] UpdateProfileVisibilityRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        var updated = await _store.SetProfileVisibleAsync(member.Key, request.Visible, cancellationToken);
        if (!updated)
        {
            return BadRequest(new { error = "Onboarding hasn't been started yet." });
        }

        await RefreshSearchAsync(member.Key, cancellationToken);
        return Ok();
    }

    /// <summary>
    /// Lists the current member's profile in the profile directory or keeps it out. A shown profile stays public either
    /// way; a hidden one is never listed, whatever this says.
    /// </summary>
    [HttpPut("directory-listing")]
    public async Task<IActionResult> UpdateDirectoryListing([FromBody] UpdateDirectoryListingRequest request, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        var updated = await _store.SetListedInDirectoryAsync(member.Key, request.Listed, cancellationToken);
        if (!updated)
        {
            return BadRequest(new { error = "Onboarding hasn't been started yet." });
        }

        await RefreshSearchAsync(member.Key, cancellationToken);
        return Ok();
    }

    [HttpPut("avatar")]
    [RequestSizeLimit(AvatarUploadService.MaxBytes)]
    public async Task<IActionResult> UpdateAvatar(IFormFile file, CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        if (file.Length == 0)
        {
            return BadRequest(new { error = "No file was uploaded." });
        }

        await using var stream = file.OpenReadStream();
        var result = await _avatarUploadService.UploadAsync(member.Key, file.FileName, file.Length, stream, cancellationToken);
        if (!result.Succeeded)
        {
            return BadRequest(new { error = result.Error });
        }

        return Ok(new UpdateAvatarResponse(_avatarUrlResolver.Resolve(result.MediaKey, member.UserName ?? string.Empty), true));
    }

    /// <summary>Removes the member's uploaded avatar, reverting display to their GitHub default.</summary>
    [HttpDelete("avatar")]
    public async Task<IActionResult> RemoveAvatar(CancellationToken cancellationToken)
    {
        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null)
        {
            return Unauthorized();
        }

        await _avatarUploadService.RemoveAsync(member.Key, cancellationToken);

        return Ok(new UpdateAvatarResponse(_avatarUrlResolver.Resolve(null, member.UserName ?? string.Empty), false));
    }

    private static ProfileDetailsResponse ToDetailsResponse(MemberProfileEntity entity) =>
        new(entity.EffectiveDisplayName, entity.Headline, entity.Bio);

    /// <summary>Updates the member's entry in the site search's profile index on this server (other servers catch up on their next rebuild).</summary>
    private Task RefreshSearchAsync(Guid memberKey, CancellationToken cancellationToken) =>
        _profilesIndexer?.RefreshAsync(memberKey, cancellationToken) ?? Task.CompletedTask;
}
