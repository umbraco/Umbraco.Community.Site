namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>Whether a member counts as Umbraco HQ (see <see cref="CommunityStatsGroups.HqStatusOf"/>).</summary>
public enum HqStatus
{
    /// <summary>Not in the Umbraco HQ member group, and the content platform says they aren't a teammate.</summary>
    No,

    /// <summary>In the Umbraco HQ member group, or a teammate on the content platform.</summary>
    Yes,

    /// <summary>Not in the group, and the content platform hasn't answered (yet).</summary>
    Unknown,
}
