using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Feeds.CommunityBlogs;

public class CommunityBlogsImageDownloaderTests : IDisposable
{
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), "cb-img-" + Guid.NewGuid().ToString("N"));

    private CommunityBlogsImageDownloader Create(StubHandler handler)
    {
        Directory.CreateDirectory(_webRoot);
        var env = new Mock<IWebHostEnvironment>();
        env.SetupGet(e => e.WebRootPath).Returns(_webRoot);
        var http = new HttpClient(handler);
        return new CommunityBlogsImageDownloader(
            new CommunityBlogsImageHttpClient(http), env.Object, NullLogger<CommunityBlogsImageDownloader>.Instance);
    }

    private static StubHandler ImageResponder(string contentType, byte[] bytes) => new(_ =>
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    });

    private static CommunityBlogsData DataWith(params CommunityBlogPost[] posts) =>
        new(posts, DateTimeOffset.Parse("2026-06-15T10:00:00Z"));

    private static CommunityBlogPost Post(string id, string? cover, string? avatar) =>
        new(id, "Title " + id, "https://blog.example/" + id, null, cover, DateTimeOffset.Parse("2026-06-01T00:00:00Z"),
            [new CommunityBlogAuthor("Author", avatar, null)]);

    [Fact]
    public async Task Downloads_every_authors_avatar_and_keeps_missing_ones_null()
    {
        var d = Create(ImageResponder("image/png", new byte[] { 1, 2, 3 }));
        var post = Post("1", null, null) with
        {
            Authors =
            [
                new CommunityBlogAuthor("Jane", "https://x/jane.png", "https://jane.example"),
                new CommunityBlogAuthor("Joe", null, null),
                new CommunityBlogAuthor("Kim", "https://x/kim.png", null),
            ],
        };

        var result = await d.LocalizeAsync(DataWith(post), CancellationToken.None);

        var authors = result.Posts.Single().Authors;
        Assert.Equal(new[] { "Jane", "Joe", "Kim" }, authors.Select(a => a.Name));
        Assert.StartsWith("/community-blog-images/", authors[0].AvatarUrl);
        Assert.Equal("https://jane.example", authors[0].ProfileUrl);
        Assert.Null(authors[1].AvatarUrl);
        Assert.StartsWith("/community-blog-images/", authors[2].AvatarUrl);
        Assert.NotEqual(authors[0].AvatarUrl, authors[2].AvatarUrl);
    }

    [Fact]
    public async Task Downloads_cover_and_avatar_to_local_paths()
    {
        var d = Create(ImageResponder("image/png", new byte[] { 1, 2, 3 }));
        var result = await d.LocalizeAsync(DataWith(Post("1", "https://x/cover.png", "https://x/avatar.png")), CancellationToken.None);

        var post = result.Posts.Single();
        Assert.StartsWith("/community-blog-images/", post.CoverImageUrl);
        Assert.EndsWith(".png", post.CoverImageUrl);
        Assert.StartsWith("/community-blog-images/", post.AuthorAvatarUrl);
        Assert.EndsWith(".png", post.AuthorAvatarUrl);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_webRoot, "community-blog-images")).Length);
    }

    [Fact]
    public async Task Non_image_content_type_becomes_null()
    {
        var d = Create(new StubHandler(_ =>
        {
            var c = new StringContent("<html>", System.Text.Encoding.UTF8, "text/html");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = c };
        }));
        var result = await d.LocalizeAsync(DataWith(Post("1", "https://x/notimage", null)), CancellationToken.None);
        Assert.Null(result.Posts.Single().CoverImageUrl);
    }

    [Fact]
    public async Task Download_failure_becomes_null_and_does_not_throw()
    {
        var d = Create(StubHandler.Throws());
        var result = await d.LocalizeAsync(DataWith(Post("1", "https://x/cover.png", null)), CancellationToken.None);
        Assert.Null(result.Posts.Single().CoverImageUrl);
    }

    [Fact]
    public async Task Null_image_urls_stay_null_without_http()
    {
        var handler = ImageResponder("image/png", new byte[] { 1 });
        var d = Create(handler);
        var result = await d.LocalizeAsync(DataWith(Post("1", null, null)), CancellationToken.None);
        Assert.Null(result.Posts.Single().CoverImageUrl);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Same_url_is_downloaded_once_and_reused()
    {
        var handler = ImageResponder("image/png", new byte[] { 9 });
        var d = Create(handler);
        var result = await d.LocalizeAsync(
            DataWith(Post("1", "https://x/same.png", null), Post("2", "https://x/same.png", null)),
            CancellationToken.None);

        Assert.Equal(result.Posts[1].CoverImageUrl, result.Posts[0].CoverImageUrl);
        Assert.Equal(1, handler.CallCount); // second post reused the existing file
        Assert.Single(Directory.GetFiles(Path.Combine(_webRoot, "community-blog-images")));
    }

    [Fact]
    public async Task Prunes_files_no_longer_referenced()
    {
        var dir = Path.Combine(_webRoot, "community-blog-images");
        Directory.CreateDirectory(dir);
        var stale = Path.Combine(dir, "stale.png");
        File.WriteAllBytes(stale, new byte[] { 0 });

        var d = Create(ImageResponder("image/png", new byte[] { 1, 2 }));
        await d.LocalizeAsync(DataWith(Post("1", "https://x/cover.png", null)), CancellationToken.None);

        Assert.False(File.Exists(stale)); // pruned
        Assert.EndsWith(".png", Assert.Single(Directory.GetFiles(dir)));
    }

    [Fact]
    public async Task Already_local_path_is_kept_and_not_pruned()
    {
        var dir = Path.Combine(_webRoot, "community-blog-images");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "keep.png"), new byte[] { 1 });

        var handler = ImageResponder("image/png", new byte[] { 1 });
        var d = Create(handler);
        var result = await d.LocalizeAsync(DataWith(Post("1", "/community-blog-images/keep.png", null)), CancellationToken.None);

        Assert.Equal("/community-blog-images/keep.png", result.Posts.Single().CoverImageUrl);
        Assert.Equal(0, handler.CallCount);
        Assert.True(File.Exists(Path.Combine(dir, "keep.png")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_webRoot)) Directory.Delete(_webRoot, recursive: true);
    }
}
