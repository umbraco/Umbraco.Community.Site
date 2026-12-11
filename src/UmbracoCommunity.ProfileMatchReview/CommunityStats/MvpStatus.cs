namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>Where a member stands on the MVP list kept in the site (<c>Features/Mvp/Data/mvp.json</c>).</summary>
public enum MvpStatus
{
    /// <summary>Never on the list.</summary>
    No,

    /// <summary>On the list in an earlier year, not the newest.</summary>
    Past,

    /// <summary>On the list in its newest year.</summary>
    Current,
}
