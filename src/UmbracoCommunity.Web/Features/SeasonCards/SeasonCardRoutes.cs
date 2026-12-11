namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Addresses of the season card pages. The share page (<c>{tenant root}/wrapped/{shareId}</c>) is found by
/// <see cref="SeasonCardContentFinder"/>; the share image (<c>/wrapped/{shareId}.png</c>) is mapped in
/// <c>UseApplicationEndpoints</c>.
/// </summary>
public static class SeasonCardRoutes
{
    public const string Segment = "wrapped";

    public const string ImagePattern = "wrapped/{shareId}.png";

    public const string ImageRouteName = "SeasonCardImage";

    public const string ImageController = "SeasonCardImage";

    public const string ImageAction = "Image";

    /// <summary>The share page under a tenant whose root has the relative or absolute URL <paramref name="rootUrl"/>.</summary>
    public static string SharePath(string rootUrl, string shareId) => $"{rootUrl.TrimEnd('/')}/{Segment}/{shareId}";

    /// <summary>The output cache tag of a card's share image, evicted when the card is deleted with the member's account.</summary>
    public static string ImageCacheTag(string shareId) => $"season-card-image:{shareId}";

    /// <summary>Site-relative path of the share image.</summary>
    public static string ImagePath(string shareId) => $"/{Segment}/{shareId}.png";
}
