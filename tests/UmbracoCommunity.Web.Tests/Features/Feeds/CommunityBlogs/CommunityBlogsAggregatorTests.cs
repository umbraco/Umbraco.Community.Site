using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Feeds.CommunityBlogs;

public class CommunityBlogsAggregatorTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-06-15T10:00:00Z");

    private static string Page(string id, string publishedAt, string? nextCursor, bool hasMore) => $$"""
    {
      "data": [
        {
          "id": "{{id}}",
          "type": "blog_post",
          "title": "Post {{id}}",
          "url": "https://blog.example/{{id}}",
          "content": "Excerpt {{id}}",
          "coverImageUrl": "https://blog.example/{{id}}.png",
          "publishedAt": "{{publishedAt}}",
          "author": { "name": "Author {{id}}", "profileUrl": "https://blog.example", "avatarUrl": "https://blog.example/avatar.png" }
        }
      ],
      "pagination": { "nextCursor": {{(nextCursor is null ? "null" : $"\"{nextCursor}\"")}}, "hasMore": {{(hasMore ? "true" : "false")}} }
    }
    """;

    private static (CommunityBlogsApiClient Client, StubHandler Handler) CreateClient(
        StubHandler handler, CommunityBlogsOptions options)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://test.local/api/v1/") };
        var typed = new CommunityBlogsHttpClient(http);
        var client = new CommunityBlogsApiClient(typed, new TestOptionsMonitor<CommunityBlogsOptions>(options));
        return (client, handler);
    }

    [Fact]
    public async Task Client_sends_authorization_header_and_cursor()
    {
        var handler = StubHandler.Json(Page("a", "2026-06-10T00:00:00Z", null, false));
        var (client, h) = CreateClient(handler, new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });

        await client.GetBlogPostsAsync("CUR123", 50, CancellationToken.None);

        var request = h.Requests.Single();
        request.Headers.GetValues("Authorization").Single().Should().Be("psk_test");
        request.RequestUri!.Query.Should().Contain("limit=50").And.Contain("cursor=CUR123");
    }

    private static CommunityBlogsAggregator CreateAggregator(StubHandler handler, CommunityBlogsOptions options)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://test.local/api/v1/") };
        var client = new CommunityBlogsApiClient(new CommunityBlogsHttpClient(http), new TestOptionsMonitor<CommunityBlogsOptions>(options));
        return new CommunityBlogsAggregator(
            client,
            new TestOptionsMonitor<CommunityBlogsOptions>(options),
            new FixedTimeProvider(Now),
            NullLogger<CommunityBlogsAggregator>.Instance);
    }

    [Fact]
    public async Task Maps_fields_and_orders_newest_first()
    {
        // page 1 -> hasMore -> page 2 (end). Older first in the wire order to prove re-sort.
        var responder = new Func<HttpRequestMessage, HttpResponseMessage>(req =>
        {
            var body = req.RequestUri!.Query.Contains("cursor=NEXT")
                ? Page("new", "2026-06-12T00:00:00Z", null, false)
                : Page("old", "2026-06-01T00:00:00Z", "NEXT", true);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        });
        var aggregator = CreateAggregator(new StubHandler(responder),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/", FetchBatchSize = 1, MaxPosts = 100 });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        data.Should().NotBeNull();
        data!.Posts.Should().HaveCount(2);
        data.Posts[0].Id.Should().Be("new"); // newest first
        data.Posts[0].Title.Should().Be("Post new");
        data.Posts[0].Url.Should().Be("https://blog.example/new");
        data.Posts[0].Excerpt.Should().Be("Excerpt new");
        data.Posts[0].CoverImageUrl.Should().Be("https://blog.example/new.png");
        data.Posts[0].AuthorName.Should().Be("Author new");
        data.Posts[0].AuthorAvatarUrl.Should().Be("https://blog.example/avatar.png");
        data.LastUpdatedUtc.Should().Be(Now);
    }

    [Fact]
    public async Task Stops_at_MaxPosts()
    {
        // Every page says hasMore with a unique cursor, so only the cap halts the walk.
        var counter = 0;
        var responder = new Func<HttpRequestMessage, HttpResponseMessage>(_ =>
        {
            counter++;
            var body = Page($"p{counter}", "2026-06-01T00:00:00Z", $"C{counter}", true);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        });
        var aggregator = CreateAggregator(new StubHandler(responder),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/", FetchBatchSize = 1, MaxPosts = 3 });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        data!.Posts.Should().HaveCount(3);
    }

    [Fact]
    public async Task Returns_null_when_first_page_fails()
    {
        var aggregator = CreateAggregator(StubHandler.Throws(),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        data.Should().BeNull(); // signals "keep existing data"
    }

    [Fact]
    public async Task Returns_null_when_api_key_missing()
    {
        var aggregator = CreateAggregator(StubHandler.Json(Page("a", "2026-06-01T00:00:00Z", null, false)),
            new CommunityBlogsOptions { ApiKey = "" });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        data.Should().BeNull();
    }

    [Fact]
    public async Task Skips_items_without_url_or_title()
    {
        const string body = """
        {
          "data": [
            { "id": "1", "type": "blog_post", "title": "Good", "url": "https://x/1", "content": null, "coverImageUrl": null, "publishedAt": "2026-06-01T00:00:00Z", "author": null },
            { "id": "2", "type": "blog_post", "title": "No URL", "url": null, "content": null, "coverImageUrl": null, "publishedAt": "2026-06-02T00:00:00Z", "author": null }
          ],
          "pagination": { "nextCursor": null, "hasMore": false }
        }
        """;
        var aggregator = CreateAggregator(StubHandler.Json(body),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        data!.Posts.Should().ContainSingle().Which.Id.Should().Be("1");
        data.Posts[0].Excerpt.Should().BeNull();
        data.Posts[0].AuthorName.Should().BeNull();
    }

    [Fact]
    public async Task Returns_partial_data_when_a_later_page_fails()
    {
        // First page succeeds (hasMore -> cursor NEXT); the second page throws.
        var responder = new Func<HttpRequestMessage, HttpResponseMessage>(req =>
        {
            if (req.RequestUri!.Query.Contains("cursor=NEXT"))
            {
                throw new HttpRequestException("boom on page 2");
            }

            var body = Page("first", "2026-06-01T00:00:00Z", "NEXT", true);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        });
        var aggregator = CreateAggregator(new StubHandler(responder),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/", FetchBatchSize = 1, MaxPosts = 100 });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        data.Should().NotBeNull(); // first page succeeded, so we keep what we got
        data!.Posts.Should().ContainSingle().Which.Id.Should().Be("first");
    }

    [Fact]
    public async Task Stops_when_cursor_repeats()
    {
        // Every page returns the SAME nextCursor, so the repeated-cursor guard must halt the walk.
        var counter = 0;
        var responder = new Func<HttpRequestMessage, HttpResponseMessage>(_ =>
        {
            counter++;
            var body = Page($"p{counter}", "2026-06-01T00:00:00Z", "SAME", true);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        });
        var handler = new StubHandler(responder);
        var aggregator = CreateAggregator(handler,
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/", FetchBatchSize = 1, MaxPosts = 100 });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        data!.Posts.Should().HaveCount(2);   // page 1 + page 2, then the repeated cursor stops it
        handler.CallCount.Should().Be(2);
    }

    [Fact]
    public async Task Decodes_html_entities_in_text_fields()
    {
        const string body = """
        {
          "data": [
            {
              "id": "1",
              "type": "blog_post",
              "title": "Tom &amp; Jerry",
              "url": "https://x/1",
              "content": "Here&#x27;s how I did it &amp; more",
              "coverImageUrl": null,
              "publishedAt": "2026-06-01T00:00:00Z",
              "author": { "name": "Joe &#x27;Dev&#x27;", "profileUrl": null, "avatarUrl": null }
            }
          ],
          "pagination": { "nextCursor": null, "hasMore": false }
        }
        """;
        var aggregator = CreateAggregator(StubHandler.Json(body),
            new CommunityBlogsOptions { ApiKey = "psk_test", ApiBaseUrl = "https://test.local/api/v1/" });

        var data = await aggregator.BuildAsync(CancellationToken.None);

        var post = data!.Posts.Single();
        post.Title.Should().Be("Tom & Jerry");
        post.Excerpt.Should().Be("Here's how I did it & more");
        post.AuthorName.Should().Be("Joe 'Dev'");
    }

    private static PublicPostDto Dto(PublicAuthorDto? author, IReadOnlyList<PublicAuthorDto>? authors) =>
        new("id", "blog_post", null, "Title", "https://blog.example/post", null, null,
            DateTimeOffset.Parse("2026-06-01T00:00:00Z"), author, authors);

    private static PublicAuthorDto Author(string? name, string? profileUrl = null, string? avatarUrl = null) =>
        new(name, profileUrl, avatarUrl, "person");

    [Fact]
    public void Map_keeps_every_author_in_order()
    {
        var bernadet = Author("Bernadet Goey", "https://24days.in/umbraco-cms/authors/bernadet-goey");
        var alliance = Author("Dutch Umbraco Alliance");

        var post = CommunityBlogsAggregator.Map(Dto(bernadet, [bernadet, alliance]))!;

        post.Authors.Should().Equal(
            new CommunityBlogAuthor("Bernadet Goey", null, "https://24days.in/umbraco-cms/authors/bernadet-goey"),
            new CommunityBlogAuthor("Dutch Umbraco Alliance", null, null));
        post.AuthorName.Should().Be("Bernadet Goey");
        post.AuthorNames.Should().Be("Bernadet Goey & Dutch Umbraco Alliance");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_falls_back_to_the_single_author_without_an_author_list(bool emptyList)
    {
        var post = CommunityBlogsAggregator.Map(Dto(Author("Jane", "https://jane.example", "https://jane.example/a.png"), emptyList ? [] : null))!;

        post.Authors.Should().Equal(new CommunityBlogAuthor("Jane", "https://jane.example/a.png", "https://jane.example"));
    }

    [Fact]
    public void Map_has_no_authors_when_none_is_sent()
    {
        CommunityBlogsAggregator.Map(Dto(null, null))!.Authors.Should().BeEmpty();
    }

    [Fact]
    public void Map_skips_nameless_and_repeated_authors_and_decodes_names()
    {
        var post = CommunityBlogsAggregator.Map(Dto(null,
        [
            Author("Tom &amp; Jerry", "https://tj.example"),
            Author("  "),
            Author(null, "https://nobody.example"),
            Author("tom & jerry", "https://tj.example"),
            Author("Kim"),
        ]))!;

        post.Authors.Select(a => a.Name).Should().Equal("Tom & Jerry", "Kim");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/authors/jane", null)]
    [InlineData(" https://jane.example/ ", "https://jane.example/")]
    [InlineData("http://jane.example", "http://jane.example")]
    public void Map_keeps_only_web_profile_urls(string? profileUrl, string? expected)
    {
        var post = CommunityBlogsAggregator.Map(Dto(null, [Author("Jane", profileUrl)]))!;

        post.Authors.Single().ProfileUrl.Should().Be(expected);
    }
    private static PublicPostDto WithSource(PublicPostSourceDto? source) =>
        Dto(Author("Jane"), null) with { Source = source };

    [Fact]
    public void Map_keeps_the_source_blog()
    {
        var post = CommunityBlogsAggregator.Map(WithSource(
            new PublicPostSourceDto("24days", "24 Days In Umbraco", "https://24days.in/umbraco-cms/")))!;

        post.Source.Should().Be(new CommunityBlogSource("24days", "24 Days In Umbraco", "https://24days.in/umbraco-cms/"));
    }

    [Fact]
    public void Map_has_no_source_for_a_personal_blog()
    {
        CommunityBlogsAggregator.Map(WithSource(null))!.Source.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Map_drops_a_source_without_a_name(string? name)
    {
        CommunityBlogsAggregator.Map(WithSource(new PublicPostSourceDto("24days", name, "https://24days.in/")))!
            .Source.Should().BeNull();
    }

    [Fact]
    public void Map_decodes_the_source_name()
    {
        CommunityBlogsAggregator.Map(WithSource(new PublicPostSourceDto(null, " Tom &amp; Jerry's Blog ", null)))!
            .Source.Should().Be(new CommunityBlogSource(null, "Tom & Jerry's Blog", null));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/umbraco-cms/", null)]
    [InlineData("ftp://24days.in/", null)]
    [InlineData(" https://24days.in/umbraco-cms/ ", "https://24days.in/umbraco-cms/")]
    public void Map_keeps_only_web_source_urls(string? url, string? expected)
    {
        var post = CommunityBlogsAggregator.Map(WithSource(new PublicPostSourceDto("24days", "24 Days In Umbraco", url)))!;

        post.Source!.Url.Should().Be(expected);
    }

    [Fact]
    public void Source_is_read_from_the_api_json()
    {
        var json = """
        {
          "id": "1", "type": "blog_post", "title": "T", "url": "https://24days.in/a", "publishedAt": "2026-12-05T00:00:00Z",
          "author": { "name": "Jane" },
          "source": { "id": "24days", "name": "24 Days In Umbraco", "url": "https://24days.in/umbraco-cms/" }
        }
        """;
        var dto = System.Text.Json.JsonSerializer.Deserialize<PublicPostDto>(json, CommunityBlogsJsonOptions.Default)!;

        CommunityBlogsAggregator.Map(dto)!.Source!.Name.Should().Be("24 Days In Umbraco");
    }
}
