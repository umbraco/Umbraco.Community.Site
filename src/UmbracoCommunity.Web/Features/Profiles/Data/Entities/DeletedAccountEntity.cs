namespace UmbracoCommunity.Web.Features.Profiles.Data.Entities;

/// <summary>
/// A note that a member deleted their account, kept so an administrator can remove the same person from the external
/// content platform by hand (it isn't told automatically) and then delete the note. Holds only what that needs: the
/// GitHub handle, the platform's profile id when known, and when it happened. Nothing else about the member is kept.
/// While the note is there, a new profile for the same handle starts with <see cref="MemberProfileEntity.PlatformLookupPaused"/>
/// set, so the person starts over with an empty account.
/// </summary>
public class DeletedAccountEntity
{
    public const int MaxGitHubHandleLength = 100;
    public const int MaxPlatformProfileIdLength = 100;

    public int Id { get; set; }

    /// <summary>The deleted member's GitHub handle, as it was when they deleted their account.</summary>
    public string GitHubHandle { get; set; } = string.Empty;

    /// <summary>The external platform's profile id from the deleted profile, if it had one.</summary>
    public string? PlatformProfileId { get; set; }

    public DateTime DeletedUtc { get; set; }
}
