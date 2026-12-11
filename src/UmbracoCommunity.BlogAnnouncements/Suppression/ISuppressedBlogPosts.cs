namespace UmbracoCommunity.BlogAnnouncements.Suppression;

/// <summary>
/// Which community blog posts an editor has suppressed from the Blog Announcements dashboard
/// (<see cref="Models.Entities.AnnouncementStatus.Suppressed"/>). The host uses it to hide those
/// posts from the community blogs RSS feed, the blog listings and site search. Synchronous and
/// cheap (an in-memory set, reloaded at most once a minute), so it can be called from Razor
/// views and per-post filters. Fails open: if the tracking store can't be read, nothing is
/// reported as suppressed.
/// </summary>
public interface ISuppressedBlogPosts
{
    /// <summary>True when the post with this upstream id is suppressed.</summary>
    bool IsSuppressed(Guid platformPostId);

    /// <summary>The upstream ids of all suppressed posts.</summary>
    IReadOnlySet<Guid> GetSuppressedPostIds();
}
