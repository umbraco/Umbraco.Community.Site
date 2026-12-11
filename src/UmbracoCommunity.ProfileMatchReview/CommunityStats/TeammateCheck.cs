namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>What the content platform said about one GitHub handle, as far as <see cref="TeammateStatusCache"/> knows.</summary>
public enum TeammateCheck
{
    /// <summary>The platform marks them as a teammate.</summary>
    Teammate,

    /// <summary>The platform doesn't, or has no profile for them.</summary>
    NotTeammate,

    /// <summary>Still being asked: not answered within the request's time budget.</summary>
    Pending,

    /// <summary>The platform couldn't be asked (error or timeout); asked again once the failure has expired.</summary>
    Failed,
}
