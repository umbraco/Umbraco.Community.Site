namespace UmbracoCommunity.ProfileMatchReview.Api.Models;

/// <summary>A member who deleted their account, still to be removed from the external content platform by hand.</summary>
public sealed record DeletedAccountResponse(int Id, string Handle, string? PlatformProfileId, DateTime DeletedUtc);
