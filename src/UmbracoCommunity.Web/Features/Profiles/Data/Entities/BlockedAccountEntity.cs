namespace UmbracoCommunity.Web.Features.Profiles.Data.Entities;

/// <summary>
/// A GitHub account a moderator blocked (spam, abuse) from the <em>Profile match review</em> dashboard. While the row is
/// there the account can't sign up or sign in, a signed-in member is signed out, the profile APIs refuse them and their
/// profile is shown nowhere (see <see cref="Blocking.IBlockedAccounts"/>). Holds only what that needs: the GitHub user
/// id (when it could be resolved), the handle as it was when blocked, the member key, an optional reason, when and by
/// which backoffice user. No email or other details.
/// </summary>
public class BlockedAccountEntity
{
    public const int MaxGitHubUserIdLength = 50;
    public const int MaxGitHubHandleLength = 100;
    public const int MaxReasonLength = 500;
    public const int MaxBlockedByLength = 200;

    public int Id { get; set; }

    /// <summary>
    /// GitHub's numeric user id (the provider key of the member's GitHub login), which stays the same when the account
    /// renames its handle. Null when it couldn't be resolved: the block then matches the handle only.
    /// </summary>
    public string? GitHubUserId { get; set; }

    /// <summary>The GitHub handle as it was when blocked; matched without case.</summary>
    public string GitHubHandle { get; set; } = string.Empty;

    /// <summary>The Umbraco member blocked, when there was one.</summary>
    public Guid? MemberKey { get; set; }

    /// <summary>Why, for other moderators. Optional.</summary>
    public string? Reason { get; set; }

    public DateTime BlockedUtc { get; set; }

    /// <summary>The name of the backoffice user who blocked it.</summary>
    public string? BlockedBy { get; set; }
}
