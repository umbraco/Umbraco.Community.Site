namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>Where the Community site's profiles live, for linking to them from the backoffice.</summary>
public interface ICommunityProfilePageUrl
{
    /// <summary>The Community tenant's profile page URL (a profile is <c>{url}{slug}/</c>), or null when it has none.</summary>
    string? Get();
}
