using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UmbracoCommunity.BlogAnnouncements.Suppression;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Feeds.CommunityBlogs;

public class CommunityBlogsServiceTests : IDisposable
{
    private readonly string _tempRoot =
        Path.Combine(Path.GetTempPath(), "cb-tests-" + Guid.NewGuid().ToString("N"));

    private CommunityBlogsService CreateService(
        CommunityBlogsApiClient client,
        CommunityBlogsOptions options,
        ICommunityBlogsIndexer? indexer = null,
        ISuppressedBlogPosts? suppressed = null)
    {
        Directory.CreateDirectory(_tempRoot);
        var env = new Mock<IHostEnvironment>();
        env.SetupGet(e => e.ContentRootPath).Returns(_tempRoot);

        var aggregator = new CommunityBlogsAggregator(
            client,
            new TestOptionsMonitor<CommunityBlogsOptions>(options),
            new FixedTimeProvider(DateTimeOffset.Parse("2026-06-15T10:00:00Z")),
            NullLogger<CommunityBlogsAggregator>.Instance);

        return new CommunityBlogsService(
            aggregator,
            CreateDownloader(),
            new MemoryCache(new MemoryCacheOptions()),
            new TestOptionsMonitor<CommunityBlogsOptions>(options),
            env.Object,
            indexer ?? Mock.Of<ICommunityBlogsIndexer>(),
            suppressed ?? new FakeSuppressedBlogPosts(),
            NullLogger<CommunityBlogsService>.Instance);
    }

    private CommunityBlogsImageDownloader CreateDownloader()
    {
        // Posts used in these tests have null image URLs, so no HTTP/file work happens here.
        var env = new Moq.Mock<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        env.SetupGet(e => e.WebRootPath).Returns(_tempRoot);
        var http = new HttpClient(StubHandler.Throws());
        return new CommunityBlogsImageDownloader(
            new CommunityBlogsImageHttpClient(http), env.Object,
            NullLogger<CommunityBlogsImageDownloader>.Instance);
    }

    private static CommunityBlogsApiClient ClientReturning(string json)
    {
        var http = new HttpClient(StubHandler.Json(json)) { BaseAddress = new Uri("https://test.local/api/v1/") };
        return new CommunityBlogsApiClient(new CommunityBlogsHttpClient(http), new TestOptionsMonitor<CommunityBlogsOptions>(new()));
    }

    // First request returns the given JSON; every later request throws (network error).
    // Lets a single service instance exercise the success-then-failure refresh sequence.
    private static CommunityBlogsApiClient ClientSucceedingThenFailing(string json)
    {
        var firstCall = true;
        var handler = new StubHandler(_ =>
        {
            if (firstCall)
            {
                firstCall = false;
                return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
                };
            }

            throw new HttpRequestException("simulated network error");
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://test.local/api/v1/") };
        return new CommunityBlogsApiClient(new CommunityBlogsHttpClient(http), new TestOptionsMonitor<CommunityBlogsOptions>(new()));
    }

    private static string FivePosts() => """
    {
      "data": [
        { "id": "1", "type": "blog_post", "title": "P1", "url": "https://x/1", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-05T00:00:00Z", "author": null },
        { "id": "2", "type": "blog_post", "title": "P2", "url": "https://x/2", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-04T00:00:00Z", "author": null },
        { "id": "3", "type": "blog_post", "title": "P3", "url": "https://x/3", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-03T00:00:00Z", "author": null },
        { "id": "4", "type": "blog_post", "title": "P4", "url": "https://x/4", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-02T00:00:00Z", "author": null },
        { "id": "5", "type": "blog_post", "title": "P5", "url": "https://x/5", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-01T00:00:00Z", "author": null }
      ],
      "pagination": { "nextCursor": null, "hasMore": false }
    }
    """;

    [Fact]
    public async Task Refresh_then_GetData_returns_posts()
    {
        var service = CreateService(ClientReturning(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });

        await service.RefreshAsync();

        Assert.Equal(5, service.GetData().Posts.Count);
    }

    [Fact]
    public async Task GetPage_slices_and_reports_totals()
    {
        var service = CreateService(ClientReturning(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });
        await service.RefreshAsync();

        var page2 = service.GetPage(2, 2);

        Assert.Equal(2, page2.Page);
        Assert.Equal(2, page2.PageSize);
        Assert.Equal(5, page2.TotalItems);
        Assert.Equal(3, page2.TotalPages);
        Assert.Equal(new[] { "3", "4" }, page2.Items.Select(p => p.Id));
    }

    private static string MixedHostPosts() => """
    {
      "data": [
        { "id": "1", "type": "blog_post", "title": "P1", "url": "https://community.umbraco.com/blog/1", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-06T00:00:00Z", "author": null },
        { "id": "2", "type": "blog_post", "title": "P2", "url": "https://other.dev/2", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-05T00:00:00Z", "author": null },
        { "id": "3", "type": "blog_post", "title": "P3", "url": "https://WWW.Community.Umbraco.com/blog/3", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-04T00:00:00Z", "author": null },
        { "id": "4", "type": "blog_post", "title": "P4", "url": "not a url", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-03T00:00:00Z", "author": null },
        { "id": "5", "type": "blog_post", "title": "P5", "url": "https://blog.example.org/5", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-02T00:00:00Z", "author": null }
      ],
      "pagination": { "nextCursor": null, "hasMore": false }
    }
    """;

    [Fact]
    public async Task GetPage_filters_excluded_hosts_before_paging()
    {
        var service = CreateService(ClientReturning(MixedHostPosts()),
            new CommunityBlogsOptions
            {
                ApiKey = "psk_test",
                ApiBaseUrl = "https://test.local/api/v1/",
                ExcludedListingHosts = ["www.community.umbraco.com"],
            });
        await service.RefreshAsync();

        var page1 = service.GetPage(1, 2);
        var page2 = service.GetPage(2, 2);

        Assert.Equal(3, page1.TotalItems);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal(new[] { "2", "4" }, page1.Items.Select(p => p.Id));
        Assert.Equal(new[] { "5" }, page2.Items.Select(p => p.Id));
        // The unfiltered data is untouched (feed/announcements still see everything).
        Assert.Equal(5, service.GetData().Posts.Count);
    }

    [Fact]
    public async Task GetPage_without_excluded_hosts_returns_all_posts()
    {
        var service = CreateService(ClientReturning(MixedHostPosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });
        await service.RefreshAsync();

        var page = service.GetPage(1, 10);

        Assert.Equal(5, page.TotalItems);
        Assert.False(service.IsExcludedFromListings("https://community.umbraco.com/blog/1"));
    }

    [Fact]
    public void IsExcludedFromListings_uses_configured_hosts()
    {
        var service = CreateService(ClientReturning(MixedHostPosts()),
            new CommunityBlogsOptions { ExcludedListingHosts = ["community.umbraco.com"] });

        Assert.True(service.IsExcludedFromListings("https://WWW.community.umbraco.com/blog/1"));
        Assert.False(service.IsExcludedFromListings("https://other.dev/2"));
    }

    [Fact]
    public async Task GetPage_clamps_out_of_range_page()
    {
        var service = CreateService(ClientReturning(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });
        await service.RefreshAsync();

        Assert.Equal(3, service.GetPage(99, 2).Page);
        Assert.Equal(1, service.GetPage(0, 2).Page);
    }

    [Fact]
    public void GetData_returns_empty_when_nothing_cached_or_on_disk()
    {
        var service = CreateService(ClientReturning(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });

        Assert.Same(CommunityBlogsData.Empty, service.GetData());
    }

    [Fact]
    public async Task Refresh_keeps_existing_data_when_fetch_fails()
    {
        var service = CreateService(ClientReturning(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });
        await service.RefreshAsync(); // 5 posts now cached + on disk

        // Build a fresh service over the SAME temp root with a failing client (so it reads disk).
        var failing = new HttpClient(StubHandler.Throws()) { BaseAddress = new Uri("https://test.local/api/v1/") };
        var failingClient = new CommunityBlogsApiClient(new CommunityBlogsHttpClient(failing), new TestOptionsMonitor<CommunityBlogsOptions>(new()));
        var env = new Mock<IHostEnvironment>();
        env.SetupGet(e => e.ContentRootPath).Returns(_tempRoot);
        var aggregator = new CommunityBlogsAggregator(failingClient,
            new TestOptionsMonitor<CommunityBlogsOptions>(new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" }),
            new FixedTimeProvider(DateTimeOffset.Parse("2026-06-15T10:00:00Z")),
            NullLogger<CommunityBlogsAggregator>.Instance);
        var service2 = new CommunityBlogsService(aggregator, CreateDownloader(), new MemoryCache(new MemoryCacheOptions()),
            new TestOptionsMonitor<CommunityBlogsOptions>(new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" }),
            env.Object, Mock.Of<ICommunityBlogsIndexer>(), new FakeSuppressedBlogPosts(), NullLogger<CommunityBlogsService>.Instance);

        await service2.RefreshAsync(); // fails -> must not wipe disk

        Assert.Equal(5, service2.GetData().Posts.Count); // read back from disk
    }

    [Fact]
    public void GetPage_on_empty_data_returns_empty_first_page()
    {
        // No RefreshAsync has run, so GetData() is empty.
        var service = CreateService(ClientReturning(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });

        var page = service.GetPage(1, 12);

        Assert.Empty(page.Items);
        Assert.Equal(1, page.Page);
        Assert.Equal(12, page.PageSize);
        Assert.Equal(0, page.TotalItems);
        Assert.Equal(0, page.TotalPages);
    }

    [Fact]
    public async Task RefreshAsync_WhenDataAggregated_RebuildsSearchIndex()
    {
        var indexer = new Mock<ICommunityBlogsIndexer>();
        var service = CreateService(ClientReturning(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" }, indexer.Object);

        await service.RefreshAsync();

        indexer.Verify(i => i.Rebuild(It.Is<CommunityBlogsData>(d => d.Posts.Count > 0)), Times.Once);
    }

    [Fact]
    public async Task RefreshAsync_WhenNoData_AndNoCache_DoesNotRebuildSearchIndex()
    {
        var indexer = new Mock<ICommunityBlogsIndexer>();
        // A failing client makes the aggregator return null, so RefreshAsync no-ops.
        // With no prior cache, GetData() is empty (Posts.Count == 0) and Rebuild is NOT called.
        var failing = new HttpClient(StubHandler.Throws()) { BaseAddress = new Uri("https://test.local/api/v1/") };
        var failingClient = new CommunityBlogsApiClient(new CommunityBlogsHttpClient(failing), new TestOptionsMonitor<CommunityBlogsOptions>(new()));
        var service = CreateService(failingClient,
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" }, indexer.Object);

        await service.RefreshAsync();

        indexer.Verify(i => i.Rebuild(It.IsAny<CommunityBlogsData>()), Times.Never);
    }

    [Fact]
    public async Task RefreshAsync_WhenNoData_ButCacheHasPosts_RebuildsIndexFromCache()
    {
        var indexer = new Mock<ICommunityBlogsIndexer>();
        // One service instance: first refresh succeeds (populates cache + index),
        // second refresh fails so the aggregator returns null but the cache still has posts.
        var service = CreateService(ClientSucceedingThenFailing(FivePosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" }, indexer.Object);

        await service.RefreshAsync(); // success -> Rebuild #1
        await service.RefreshAsync(); // failure -> Rebuild #2 from cached fallback

        // Rebuilt exactly twice, and the fallback rebuild used the cached posts.
        indexer.Verify(i => i.Rebuild(It.Is<CommunityBlogsData>(d => d.Posts.Count > 0)), Times.Exactly(2));
    }

    // Upstream post ids are GUIDs (the Blog Announcements store keys on them).
    private const string IdA = "0b5a3c8e-1111-4a6b-9c1d-000000000001";
    private const string IdB = "0b5a3c8e-1111-4a6b-9c1d-000000000002";
    private const string IdC = "0b5a3c8e-1111-4a6b-9c1d-000000000003";
    private const string IdD = "0b5a3c8e-1111-4a6b-9c1d-000000000004";
    private const string IdE = "0b5a3c8e-1111-4a6b-9c1d-000000000005";

    private static string FiveGuidPosts() => $$"""
    {
      "data": [
        { "id": "{{IdA}}", "type": "blog_post", "title": "PA", "url": "https://x/a", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-05T00:00:00Z", "author": null },
        { "id": "{{IdB}}", "type": "blog_post", "title": "PB", "url": "https://x/b", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-04T00:00:00Z", "author": null },
        { "id": "{{IdC}}", "type": "blog_post", "title": "PC", "url": "https://x/c", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-03T00:00:00Z", "author": null },
        { "id": "{{IdD}}", "type": "blog_post", "title": "PD", "url": "https://x/d", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-02T00:00:00Z", "author": null },
        { "id": "{{IdE}}", "type": "blog_post", "title": "PE", "url": "https://x/e", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-01T00:00:00Z", "author": null }
      ],
      "pagination": { "nextCursor": null, "hasMore": false }
    }
    """;

    [Fact]
    public async Task GetData_leaves_out_suppressed_posts()
    {
        var suppressed = new FakeSuppressedBlogPosts(IdB, IdD);
        var service = CreateService(ClientReturning(FiveGuidPosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" },
            suppressed: suppressed);
        await service.RefreshAsync();

        Assert.Equal(new[] { IdA, IdC, IdE }, service.GetData().Posts.Select(p => p.Id));
    }

    [Fact]
    public async Task GetPage_leaves_out_suppressed_posts_before_paging()
    {
        var suppressed = new FakeSuppressedBlogPosts(IdA, IdC);
        var service = CreateService(ClientReturning(FiveGuidPosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" },
            suppressed: suppressed);
        await service.RefreshAsync();

        var page1 = service.GetPage(1, 2);
        var page2 = service.GetPage(2, 2);

        Assert.Equal(3, page1.TotalItems);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal(new[] { IdB, IdD }, page1.Items.Select(p => p.Id));
        Assert.Equal(new[] { IdE }, page2.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task GetPage_combines_suppression_with_excluded_hosts()
    {
        var suppressed = new FakeSuppressedBlogPosts(IdB);
        var service = CreateService(ClientReturning(FiveGuidPosts().Replace("https://x/a", "https://community.umbraco.com/blog/a")),
            new CommunityBlogsOptions
            {
                ApiKey = "psk_test",
                ApiBaseUrl = "https://test.local/api/v1/",
                ExcludedListingHosts = ["community.umbraco.com"],
            },
            suppressed: suppressed);
        await service.RefreshAsync();

        var page = service.GetPage(1, 10);

        Assert.Equal(3, page.TotalItems);
        Assert.Equal(new[] { IdC, IdD, IdE }, page.Items.Select(p => p.Id));
        // The RSS feed (GetData) keeps the excluded-host post but not the suppressed one.
        Assert.Equal(new[] { IdA, IdC, IdD, IdE }, service.GetData().Posts.Select(p => p.Id));
    }

    [Fact]
    public async Task Unsuppressing_shows_the_post_again_without_a_refresh()
    {
        var suppressed = new FakeSuppressedBlogPosts(IdC);
        var service = CreateService(ClientReturning(FiveGuidPosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" },
            suppressed: suppressed);
        await service.RefreshAsync();
        Assert.Equal(4, service.GetData().Posts.Count);

        suppressed.Ids.Remove(Guid.Parse(IdC));

        Assert.Equal(5, service.GetData().Posts.Count);
        Assert.Equal(5, service.GetPage(1, 10).TotalItems);
    }

    [Fact]
    public async Task Search_index_keeps_suppressed_posts()
    {
        // Search drops suppressed posts at query time, so the index itself keeps every post.
        var indexer = new Mock<ICommunityBlogsIndexer>();
        var service = CreateService(ClientReturning(FiveGuidPosts()),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" },
            indexer.Object, new FakeSuppressedBlogPosts(IdA));

        await service.RefreshAsync();

        indexer.Verify(i => i.Rebuild(It.Is<CommunityBlogsData>(d => d.Posts.Count == 5)), Times.Once);
    }

    [Theory]
    [InlineData(IdB, true)]
    [InlineData("0B5A3C8E-1111-4A6B-9C1D-000000000002", true)]
    [InlineData(IdA, false)]
    [InlineData("not-a-guid", false)]
    [InlineData(null, false)]
    public void IsSuppressed_matches_post_ids(string? postId, bool expected)
    {
        var service = CreateService(ClientReturning(FiveGuidPosts()), new CommunityBlogsOptions(),
            suppressed: new FakeSuppressedBlogPosts(IdB));

        Assert.Equal(expected, service.IsSuppressed(postId));
    }

    private string CacheFilePath => Path.Combine(_tempRoot, "umbraco", "Data", "TEMP", "CommunityBlogsCache", "community-blogs.json");

    [Fact]
    public void GetData_reads_a_cache_file_written_before_posts_had_an_author_list()
    {
        // The service creates the cache folder; the file is the shape the site wrote before authors.
        var service = CreateService(ClientReturning(FivePosts()), new CommunityBlogsOptions());
        File.WriteAllText(CacheFilePath, """
        {
          "posts": [
            {
              "id": "a", "title": "Solo", "url": "https://blog.example/a", "excerpt": null, "coverImageUrl": null,
              "publishedAt": "2026-06-01T00:00:00+00:00",
              "authorName": "Jane Doe", "authorAvatarUrl": "/community-blog-images/jane.png", "authorProfileUrl": "https://jane.example"
            },
            {
              "id": "b", "title": "Nobody", "url": "https://blog.example/b", "excerpt": null, "coverImageUrl": null,
              "publishedAt": "2026-05-01T00:00:00+00:00",
              "authorName": null, "authorAvatarUrl": null, "authorProfileUrl": null
            }
          ],
          "lastUpdatedUtc": "2026-06-15T10:00:00+00:00"
        }
        """);

        var posts = service.GetData().Posts;

        Assert.Equal(2, posts.Count);
        Assert.Equal(new[] { new CommunityBlogAuthor("Jane Doe", "/community-blog-images/jane.png", "https://jane.example") }, posts[0].Authors);
        Assert.Equal("Jane Doe", posts[0].AuthorNames);
        Assert.Empty(posts[1].Authors);
        Assert.Null(posts[1].AuthorName);
        // Written before posts had a source, too.
        Assert.NotEmpty(posts);
        Assert.All(posts, p => Assert.Null(p.Source));
    }

    [Fact]
    public async Task Cache_file_keeps_every_author_and_the_first_authors_fields()
    {
        var json = """
        {
          "data": [
            {
              "id": "d7f6ab2c-56f4-405e-b573-9a3a2d6f3512", "type": "blog_post",
              "title": "From Someone Should Organise Something to a Festival",
              "url": "https://24days.in/umbraco-cms/2026/someone-should-organise/",
              "publishedAt": "2026-12-05T00:00:00Z",
              "author": { "name": "Bernadet Goey", "profileUrl": "https://24days.in/umbraco-cms/authors/bernadet-goey", "avatarUrl": null, "type": "person" },
              "authors": [
                { "name": "Bernadet Goey", "profileUrl": "https://24days.in/umbraco-cms/authors/bernadet-goey", "avatarUrl": null, "type": "person" },
                { "name": "Dutch Umbraco Alliance", "profileUrl": null, "avatarUrl": null, "type": "person" }
              ],
              "source": { "id": "24days", "name": "24 Days In Umbraco", "url": "https://24days.in/umbraco-cms/" }
            }
          ],
          "pagination": { "nextCursor": null, "hasMore": false }
        }
        """;
        var service = CreateService(ClientReturning(json),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });
        await service.RefreshAsync();

        // What other readers (the Blog Announcements poll, an older build) find in the file.
        using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(CacheFilePath));
        var written = file.RootElement.GetProperty("posts")[0];
        Assert.Equal(2, written.GetProperty("authors").GetArrayLength());
        Assert.Equal("Bernadet Goey", written.GetProperty("authorName").GetString());
        Assert.Equal("https://24days.in/umbraco-cms/authors/bernadet-goey", written.GetProperty("authorProfileUrl").GetString());
        Assert.Equal("Bernadet Goey & Dutch Umbraco Alliance", written.GetProperty("authorNames").GetString());

        // And a fresh service reads it back with both authors.
        var reread = CreateService(ClientReturning(json), new CommunityBlogsOptions()).GetData().Posts.Single();
        Assert.Equal(
            new[]
            {
                new CommunityBlogAuthor("Bernadet Goey", null, "https://24days.in/umbraco-cms/authors/bernadet-goey"),
                new CommunityBlogAuthor("Dutch Umbraco Alliance", null, null),
            },
            reread.Authors);
        Assert.Equal(new CommunityBlogSource("24days", "24 Days In Umbraco", "https://24days.in/umbraco-cms/"), reread.Source);
    }

    private sealed class FakeSuppressedBlogPosts : ISuppressedBlogPosts
    {
        public FakeSuppressedBlogPosts(params string[] ids) => Ids = ids.Select(Guid.Parse).ToHashSet();

        public HashSet<Guid> Ids { get; }

        public bool IsSuppressed(Guid platformPostId) => Ids.Contains(platformPostId);

        public IReadOnlySet<Guid> GetSuppressedPostIds() => Ids;
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true);
    }
}
