using System.Text.Json.Serialization;

namespace UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;

/// <summary>A community blog post, mapped from the external content API for rendering.</summary>
/// <param name="Authors">Every author, in order (usually one; none when the platform sent no named author).</param>
public sealed record CommunityBlogPost(
    string Id,
    string Title,
    string Url,
    string? Excerpt,
    string? CoverImageUrl,
    DateTimeOffset PublishedAt,
    IReadOnlyList<CommunityBlogAuthor> Authors)
{
    /// <summary>
    /// Reads a post back from the disk cache (<see cref="CommunityBlogsService"/>). A file written
    /// before posts had an author list only has the single author's fields, so those become the
    /// list when <paramref name="authors"/> is missing or empty.
    /// </summary>
    [JsonConstructor]
    public CommunityBlogPost(
        string id,
        string title,
        string url,
        string? excerpt,
        string? coverImageUrl,
        DateTimeOffset publishedAt,
        IReadOnlyList<CommunityBlogAuthor>? authors,
        string? authorName,
        string? authorAvatarUrl,
        string? authorProfileUrl)
        : this(id, title, url, excerpt, coverImageUrl, publishedAt,
            AuthorsOrSingle(authors, authorName, authorAvatarUrl, authorProfileUrl))
    {
    }

    private static IReadOnlyList<CommunityBlogAuthor> AuthorsOrSingle(
        IReadOnlyList<CommunityBlogAuthor>? authors, string? name, string? avatarUrl, string? profileUrl)
    {
        if (authors is { Count: > 0 })
        {
            return CommunityBlogAuthor.Distinct(authors);
        }

        return string.IsNullOrWhiteSpace(name) ? [] : [new CommunityBlogAuthor(name.Trim(), avatarUrl, profileUrl)];
    }

    // The first author's details and the joined names are also written to the disk cache file:
    // the Blog Announcements "Poll Blog Posts" action reads them from there, and an older build of
    // the site (after a rollback) still finds its single author.

    /// <summary>The first author's name.</summary>
    public string? AuthorName => Authors.Count > 0 ? Authors[0].Name : null;

    /// <summary>The first author's avatar.</summary>
    public string? AuthorAvatarUrl => Authors.Count > 0 ? Authors[0].AvatarUrl : null;

    /// <summary>The first author's profile URL.</summary>
    public string? AuthorProfileUrl => Authors.Count > 0 ? Authors[0].ProfileUrl : null;

    /// <summary>Every author's name as one line: "A", "A &amp; B", "A, B &amp; C". Null without authors.</summary>
    public string? AuthorNames => CommunityBlogAuthor.JoinNames(Authors);
}

/// <summary>The aggregated, ordered set of posts plus when it was built.</summary>
public sealed record CommunityBlogsData(
    IReadOnlyList<CommunityBlogPost> Posts,
    DateTimeOffset LastUpdatedUtc)
{
    public static CommunityBlogsData Empty { get; } =
        new(Array.Empty<CommunityBlogPost>(), DateTimeOffset.MinValue);
}

/// <summary>One page of posts for the listing view.</summary>
public sealed record PagedCommunityBlogPosts(
    IReadOnlyList<CommunityBlogPost> Items,
    int Page,
    int PageSize,
    int TotalItems,
    int TotalPages);
