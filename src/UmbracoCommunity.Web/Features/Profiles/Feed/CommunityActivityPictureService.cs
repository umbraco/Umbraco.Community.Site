using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// The picture at the top of each card on the Community activity block, from what this site already holds, so showing
/// the wall never reaches out to another site. For each of an entry's items in turn, the first of:
/// <list type="number">
/// <item>a picture the member attached themselves (<see cref="ProfileFeedItem.ImageUrl"/>);</item>
/// <item>our copy of the picture the activity comes with, such as a video's thumbnail (<see cref="ProfileFeedItem.PreviewSourceUrl"/>);</item>
/// <item>our copy of the share image of the page it links to, as kept by <see cref="ProfileTimelinePreviewStore"/>, unless
/// it's a site's default picture (<see cref="SiteWideImageMinPages"/>).</item>
/// </list>
/// Copies are made by <see cref="ProfileTimelinePreviewService"/>: when a profile timeline shows the item, and for recent
/// feed items by <see cref="ProfileFeedJob"/> (<see cref="WarmUpDays"/>). An entry with none of these gets no picture.
/// </summary>
public sealed class CommunityActivityPictureService(
    ProfileTimelinePreviewStore previewStore,
    ProfileTimelineImageStore imageStore,
    IMemoryCache cache,
    ILogger<CommunityActivityPictureService> logger)
{
    /// <summary>
    /// A share image this many kept pages have in common is a site's default picture (every forum topic gets the forum's
    /// logo, every package without an icon NuGet's, every event a meet-up group's photo), not one about the item, so the
    /// card shows its section's icon instead. Almost every real share image belongs to one page.
    /// </summary>
    public const int SiteWideImageMinPages = 3;

    private const string SiteWideImagesCacheKey = "CommunityActivity:SiteWideImages";

    /// <summary>How long the list of site-wide images is kept; it only changes as previews are fetched.</summary>
    private static readonly TimeSpan SiteWideImagesCacheDuration = TimeSpan.FromHours(1);

    /// <summary>How far back <see cref="ProfileFeedJob"/> fetches previews for feed items, as the wall shows the newest.</summary>
    public const int WarmUpDays = 60;

    /// <summary>The picture of each entry that has one, by <see cref="ProfileFeedEntry.Key"/>.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetAsync(
        IReadOnlyList<ProfileFeedEntry> entries,
        CancellationToken cancellationToken = default)
    {
        var pageUrls = entries
            .SelectMany(e => e.Items)
            .Where(i => i.ImageUrl == null && i.PreviewSourceUrl == null && i.Url != null)
            .Select(i => i.Url!)
            .ToList();

        IReadOnlyDictionary<string, string> pageImages;
        try
        {
            pageImages = pageUrls.Count == 0
                ? new Dictionary<string, string>()
                : WithoutSiteWide(
                    (await previewStore.GetAsync(pageUrls, cancellationToken)).ToDictionary(p => p.Key, p => p.Value.ImageUrl, StringComparer.Ordinal),
                    await SiteWideImagesAsync(cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Without the kept previews the cards just show fewer pictures.
            logger.LogWarning(ex, "Could not load the kept previews for the community activity block");
            pageImages = new Dictionary<string, string>();
        }

        return Pictures(entries, pageImages, imageStore.FindStored);
    }

    /// <summary>The kept share images by page, leaving out the <paramref name="siteWide"/> ones.</summary>
    public static IReadOnlyDictionary<string, string> WithoutSiteWide(IReadOnlyDictionary<string, string> pageImages, IReadOnlySet<string> siteWide) =>
        pageImages.Where(p => !siteWide.Contains(p.Value)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    private async Task<IReadOnlySet<string>> SiteWideImagesAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(SiteWideImagesCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = SiteWideImagesCacheDuration;
            return previewStore.ListSharedImagesAsync(SiteWideImageMinPages, cancellationToken);
        }) ?? new HashSet<string>();

    /// <summary>
    /// The picture of each entry that has one, given the share images kept per page (<paramref name="pageImages"/>, at
    /// their own sites' addresses) and how to find our copy of a picture (<paramref name="findStored"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> Pictures(
        IEnumerable<ProfileFeedEntry> entries,
        IReadOnlyDictionary<string, string> pageImages,
        Func<string, string?> findStored)
    {
        var pictures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.Items.Select(item => PictureOf(item, pageImages, findStored)).FirstOrDefault(p => p != null) is { } picture)
            {
                pictures[entry.Key] = picture;
            }
        }

        return pictures;
    }

    private static string? PictureOf(ProfileFeedItem item, IReadOnlyDictionary<string, string> pageImages, Func<string, string?> findStored)
    {
        if (!string.IsNullOrEmpty(item.ImageUrl))
        {
            return item.ImageUrl;
        }

        if (!string.IsNullOrEmpty(item.PreviewSourceUrl))
        {
            return findStored(item.PreviewSourceUrl);
        }

        return item.Url != null && pageImages.TryGetValue(item.Url, out var source) ? findStored(source) : null;
    }
}
