namespace UmbracoCommunity.ProfileMatchReview.Api.Models;

/// <summary>
/// A blocked account: its GitHub handle as it was when blocked, GitHub's user id when it could be resolved (null =
/// blocked by handle only), the reason, when and by whom.
/// </summary>
public sealed record BlockedAccountResponse(
    int Id,
    string Handle,
    string? GitHubUserId,
    string? Reason,
    DateTime BlockedUtc,
    string? BlockedBy);

/// <summary>
/// What to block: a GitHub handle, a profile address or a profile URL (its last path segment is used), and an optional
/// reason for other moderators.
/// </summary>
public sealed record BlockAccountRequest(string? Handle, string? Reason);
