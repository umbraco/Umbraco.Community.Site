using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Services;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.SeasonCards;

namespace UmbracoCommunity.Web.Features.Profiles;

public enum AccountDeletionStatus
{
    /// <summary>Everything was deleted.</summary>
    Deleted,

    /// <summary>
    /// The profile and its data are gone, but a later clean-up step failed (the member, a picture, the avatar). It is
    /// logged as an error; the member can't tell the difference, and the deletion note is there for administrators.
    /// </summary>
    DeletedWithProblems,

    /// <summary>Nothing of the member's was deleted (the note or the profile data couldn't be written). Safe to retry.</summary>
    Failed,
}

/// <summary>
/// Deletes a member's account when they ask to, from the account page: everything this site stores about them. The
/// external content platform is not told; the <see cref="Data.Entities.DeletedAccountEntity"/> note tells
/// administrators to remove them there by hand.
/// </summary>
/// <remarks>
/// <para>In order, each step logged and the later ones carrying on when one fails:</para>
/// <list type="number">
/// <item>Writes the deletion note (handle, platform profile id, when), first, so administrators always hear of it.</item>
/// <item>Deletes the profile row and everything stored with it in one transaction (<see cref="MemberProfileStore.DeleteAsync"/>),
/// their season cards included.
/// If the note or this fails, nothing else happens and the member stays signed in to try again.</item>
/// <item>Deletes the Umbraco member: a lightweight external member (which takes its member groups and GitHub login
/// with it), or a content member not converted yet. The GitHub login link is then deleted again and checked, so signing
/// in with GitHub later always creates a new, empty member.</item>
/// <item>Deletes the profile again, in case a page request that was already running set it up afresh before the
/// member was gone (automatic onboarding, see <see cref="ProfileAutoOnboardingService"/>) or stored a season card.</item>
/// <item>Deletes the uploaded avatar's media item and the pictures attached to activity the member added. Timeline
/// preview pictures and the <c>ProfileTimelinePreviews</c>/<c>SocialPostJudgments</c> rows are shared per address,
/// not the member's, so they stay.</item>
/// <item>Forgets the profile's cached activity and the cached share images of their season cards, so nothing of them
/// is served again.</item>
/// </list>
/// <para>Once the note is written the request's cancellation is ignored, so a closed tab can't stop a deletion half way.
/// Signing the member out is the caller's job (it needs the request).</para>
/// </remarks>
public sealed class AccountDeletionService
{
    private readonly MemberProfileStore _profiles;
    private readonly DeletedAccountStore _deletedAccounts;
    private readonly IExternalMemberService _externalMemberService;
    private readonly IMemberService _memberService;
    private readonly IExternalLoginWithKeyService _externalLoginService;
    private readonly IMediaService _mediaService;
    private readonly ProfileActivityImageStore _activityImages;
    private readonly AppCaches _appCaches;
    private readonly IOutputCacheStore _outputCache;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AccountDeletionService> _logger;
    private readonly Search.CommunityProfilesIndexer? _profilesIndexer;

    public AccountDeletionService(
        MemberProfileStore profiles,
        DeletedAccountStore deletedAccounts,
        IExternalMemberService externalMemberService,
        IMemberService memberService,
        IExternalLoginWithKeyService externalLoginService,
        IMediaService mediaService,
        ProfileActivityImageStore activityImages,
        AppCaches appCaches,
        IOutputCacheStore outputCache,
        TimeProvider timeProvider,
        ILogger<AccountDeletionService> logger,
        Search.CommunityProfilesIndexer? profilesIndexer = null)
    {
        _profilesIndexer = profilesIndexer;
        _profiles = profiles;
        _deletedAccounts = deletedAccounts;
        _externalMemberService = externalMemberService;
        _memberService = memberService;
        _externalLoginService = externalLoginService;
        _mediaService = mediaService;
        _activityImages = activityImages;
        _appCaches = appCaches;
        _outputCache = outputCache;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// The confirmation the member typed matches their GitHub handle: compared without case, ignoring spaces around it
    /// and a leading "@".
    /// </summary>
    public static bool ConfirmationMatches(string? typed, string? gitHubHandle)
    {
        var confirmation = typed?.Trim().TrimStart('@').Trim();
        return !string.IsNullOrEmpty(confirmation)
            && !string.IsNullOrWhiteSpace(gitHubHandle)
            && string.Equals(confirmation, gitHubHandle.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deletes the account of the member with this key and GitHub handle (the member's <c>UserName</c>).</summary>
    public async Task<AccountDeletionStatus> DeleteAsync(Guid memberKey, string gitHubHandle, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gitHubHandle);

        try
        {
            var profile = await _profiles.GetByMemberKeyAsync(memberKey, cancellationToken);
            await _deletedAccounts.RecordAsync(gitHubHandle, profile?.PlatformProfileId, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Could not note the account deletion of {Handle}; nothing was deleted", gitHubHandle);
            return AccountDeletionStatus.Failed;
        }

        // From here on the deletion finishes even if the request is cancelled.
        var leftovers = new List<DeletedProfileFiles>();
        try
        {
            if (await _profiles.DeleteAsync(memberKey, CancellationToken.None) is { } files)
            {
                leftovers.Add(files);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not delete the profile of {Handle} ({MemberKey}); nothing else was deleted", gitHubHandle, memberKey);
            return AccountDeletionStatus.Failed;
        }

        // Search already leaves the profile out (it has no row); this just tidies this server's index entry.
        _profilesIndexer?.Remove(memberKey);

        var completed = await TryDeleteMemberAsync(memberKey, gitHubHandle);

        // A page request already under way when the profile went could have set it up again before the member was gone.
        try
        {
            if (await _profiles.DeleteAsync(memberKey, CancellationToken.None) is { } recreated)
            {
                _logger.LogInformation("Deleted the profile data of {Handle} again: some was stored during the deletion", gitHubHandle);
                leftovers.Add(recreated);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not check whether the profile of {Handle} ({MemberKey}) was set up again during its deletion", gitHubHandle, memberKey);
            completed = false;
        }

        foreach (var files in leftovers)
        {
            completed &= TryDeleteAvatar(files.AvatarMediaKey, gitHubHandle);
            foreach (var path in files.ActivityImagePaths)
            {
                // Logs and carries on by itself when a picture can't be deleted.
                _activityImages.Delete(path);
            }
        }

        ProfileActivityService.ClearCaches(_appCaches.RuntimeCache, gitHubHandle);
        _appCaches.RuntimeCache.Clear(ProfileActivityEntryService.CacheKey(gitHubHandle));
        foreach (var shareId in leftovers.SelectMany(files => files.SeasonCardShareIds))
        {
            completed &= await TryEvictSeasonCardImageAsync(shareId, gitHubHandle);
        }

        _logger.LogInformation("Member {Handle} ({MemberKey}) deleted their account", gitHubHandle, memberKey);
        return completed ? AccountDeletionStatus.Deleted : AccountDeletionStatus.DeletedWithProblems;
    }

    private async Task<bool> TryDeleteMemberAsync(Guid memberKey, string gitHubHandle)
    {
        var deleted = true;
        try
        {
            if (await _externalMemberService.GetByKeyAsync(memberKey) != null)
            {
                // Takes the member's groups and external logins with it.
                var result = await _externalMemberService.DeleteAsync(memberKey);
                if (!result.Success)
                {
                    _logger.LogError("Could not delete the external member {Handle} ({MemberKey}): {Status}", gitHubHandle, memberKey, result.Status);
                    deleted = false;
                }
            }
            else if (_memberService.GetById(memberKey) is { } contentMember)
            {
                // A member not converted to an external member yet (see ExternalMemberMigrationService).
                var result = _memberService.Delete(contentMember);
                if (!result.Success)
                {
                    _logger.LogError("Could not delete the member {Handle} ({MemberKey}): {Result}", gitHubHandle, memberKey, result.Result?.Result);
                    deleted = false;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not delete the member {Handle} ({MemberKey})", gitHubHandle, memberKey);
            deleted = false;
        }

        // Umbraco deletes the logins with the member (for a content member only after the commit). A GitHub login left
        // behind would point a later sign-in with this GitHub account at a member that no longer exists, so make sure.
        try
        {
            _externalLoginService.DeleteUserLogins(memberKey);
            if (_externalLoginService.GetExternalLogins(memberKey).Any())
            {
                _logger.LogError("The external logins of {Handle} ({MemberKey}) are still there after deleting them", gitHubHandle, memberKey);
                deleted = false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not delete the external logins of {Handle} ({MemberKey})", gitHubHandle, memberKey);
            deleted = false;
        }

        return deleted;
    }

    // The share page is gone with the card, but its image may still be served from the output cache until it expires.
    private async Task<bool> TryEvictSeasonCardImageAsync(string shareId, string gitHubHandle)
    {
        try
        {
            await _outputCache.EvictByTagAsync(SeasonCardRoutes.ImageCacheTag(shareId), CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not forget the cached season card image of {Handle}", gitHubHandle);
            return false;
        }
    }

    private bool TryDeleteAvatar(Guid? mediaKey, string gitHubHandle)
    {
        if (mediaKey is not { } key)
        {
            return true;
        }

        try
        {
            if (_mediaService.GetById(key) is { } media)
            {
                var result = _mediaService.Delete(media);
                if (!result.Success)
                {
                    _logger.LogError("Could not delete the avatar {MediaKey} of {Handle}: {Result}", key, gitHubHandle, result.Result?.Result);
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not delete the avatar {MediaKey} of {Handle}", key, gitHubHandle);
            return false;
        }
    }
}
