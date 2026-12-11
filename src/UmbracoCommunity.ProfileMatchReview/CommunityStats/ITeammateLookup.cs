namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>Asks the content platform whether a GitHub handle belongs to an Umbraco teammate.</summary>
public interface ITeammateLookup
{
    /// <summary>True when the platform marks the handle as a teammate, false when not or unknown to it. Throws when it can't be asked.</summary>
    Task<bool> IsTeammateAsync(string handle, CancellationToken ct);
}
