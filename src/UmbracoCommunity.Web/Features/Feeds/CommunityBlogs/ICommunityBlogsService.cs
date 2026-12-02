namespace UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;

public interface ICommunityBlogsService
{
    /// <summary>Re-aggregates posts and persists them (memory + disk). No-ops if nothing could be fetched.</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the current data from memory, falling back to the disk cache, then stale, then empty,
    /// without the posts an editor suppressed in the Blog Announcements dashboard (see
    /// <see cref="IsSuppressed"/>). Used by the RSS feed and, through <see cref="GetPage"/>, the listings.
    /// The caches themselves keep suppressed posts, so unsuppressing shows them again straight away.
    /// </summary>
    CommunityBlogsData GetData();

    /// <summary>
    /// Returns one page of posts for reader-facing listings (1-based, clamped to the valid range),
    /// leaving out posts whose URL host is in <see cref="CommunityBlogsOptions.ExcludedListingHosts"/>.
    /// Filtering happens before paging, so totals and page counts reflect the filtered set. Use
    /// <see cref="GetData"/> for all posts except suppressed ones (which <see cref="GetPage"/> also leaves out).
    /// </summary>
    PagedCommunityBlogPosts GetPage(int page, int pageSize);

    /// <summary>True when <paramref name="url"/>'s host is in <see cref="CommunityBlogsOptions.ExcludedListingHosts"/>.</summary>
    bool IsExcludedFromListings(string? url);

    /// <summary>
    /// True when the post with this id (the upstream post GUID) was suppressed in the Blog
    /// Announcements dashboard. Suppressed posts are left out of the RSS feed, listings and site
    /// search. Takes effect at once on the instance that suppressed it, within a minute elsewhere.
    /// </summary>
    bool IsSuppressed(string? postId);
}
