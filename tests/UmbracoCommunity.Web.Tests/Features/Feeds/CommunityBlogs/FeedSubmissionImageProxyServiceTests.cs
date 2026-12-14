using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs.Controllers;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Feeds.CommunityBlogs;

public class FeedSubmissionImageProxyServiceTests
{
    private static FeedSubmissionImageProxyService Create() => new(
        new FeedSubmissionImageProxyHttpClient(new HttpClient()),
        new MemoryCache(new MemoryCacheOptions()),
        new EphemeralDataProtectionProvider(),
        NullLogger<FeedSubmissionImageProxyService>.Instance);

    private static FeedSubmissionImageProxyService Create(FakeHandler handler) => new(
        new FeedSubmissionImageProxyHttpClient(new HttpClient(handler)),
        new MemoryCache(new MemoryCacheOptions()),
        new EphemeralDataProtectionProvider(),
        NullLogger<FeedSubmissionImageProxyService>.Instance);

    private static string TokenOf(string? proxyUrl) => Uri.UnescapeDataString(proxyUrl!.Split("token=")[1]);

    [Fact]
    public async Task A_tampered_or_foreign_token_is_refused()
    {
        var service = Create();
        var token = TokenOf(service.CreateProxyUrl("https://example.org/a.png"));

        Assert.Null((await service.FetchAsync(token + "x", CancellationToken.None)));
        Assert.Null((await service.FetchAsync("not-a-token", CancellationToken.None)));
        Assert.Null((await Create().FetchAsync(token, CancellationToken.None)));
    }

    [Theory]
    [InlineData("https://127.0.0.1/a.png")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("ftp://example.org/a.png")]
    public async Task A_valid_token_for_a_private_or_non_web_address_is_still_refused(string url)
    {
        var service = Create();

        Assert.Null((await service.FetchAsync(TokenOf(service.CreateProxyUrl(url)), CancellationToken.None)));
    }

    [Fact]
    public void The_same_image_gets_the_same_url_so_the_browser_can_cache_it()
    {
        // Each reload of a member's links (after every reorder) used to give each icon a new URL, so the browser
        // fetched every icon again until the rate limit answered 429 and the icons went blank.
        var service = Create();

        var first = service.CreateProxyUrl("https://example.org/favicon.ico");
        var again = service.CreateProxyUrl("https://example.org/favicon.ico");
        var other = service.CreateProxyUrl("https://example.org/other.ico");

        Assert.Equal(first, again);
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void A_reused_url_still_carries_a_valid_token()
    {
        var protector = new EphemeralDataProtectionProvider();
        var service = new FeedSubmissionImageProxyService(
            new FeedSubmissionImageProxyHttpClient(new HttpClient()),
            new MemoryCache(new MemoryCacheOptions()),
            protector,
            NullLogger<FeedSubmissionImageProxyService>.Instance);
        service.CreateProxyUrl("https://example.org/favicon.ico");

        var token = TokenOf(service.CreateProxyUrl("https://example.org/favicon.ico"));

        Assert.Equal("https://example.org/favicon.ico",
            protector.CreateProtector("UmbracoCommunity.FeedSubmissionImageProxy.v1").ToTimeLimitedDataProtector()
                .Unprotect(token));
    }

    [Fact]
    public void The_image_proxy_has_its_own_rate_limit_rather_than_the_submission_one()
    {
        var action = typeof(FeedSubmissionApiController).GetMethod(nameof(FeedSubmissionApiController.ImageProxy))!;

        Assert.Equal(FeedSubmissionRateLimiting.ImageProxyPolicyName,
            action.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
    }

    [Fact]
    public async Task A_redirect_to_another_public_host_is_followed()
    {
        // #444: Sessionize's icon (/favicon) answers 301 to cdn.sessionize.com, and the proxy used to refuse every
        // redirect, so the icon never showed. Public IP literals keep the test off real DNS.
        var handler = new FakeHandler(request => request.RequestUri!.Host switch
        {
            "8.8.8.8" => Redirect("https://1.1.1.1/favicon"),
            "1.1.1.1" => Svg(),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var service = Create(handler);

        var result = await service.FetchAsync(TokenOf(service.CreateProxyUrl("https://8.8.8.8/favicon")), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("image/svg+xml", result.Value.ContentType);
        Assert.Equal(["https://8.8.8.8/favicon", "https://1.1.1.1/favicon"], handler.Requested);
    }

    [Theory]
    [InlineData("https://127.0.0.1/favicon")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("file:///etc/passwd")]
    public async Task A_redirect_to_a_private_or_non_web_address_is_not_followed(string target)
    {
        var handler = new FakeHandler(request => request.RequestUri!.Host == "8.8.8.8" ? Redirect(target) : Svg());
        var service = Create(handler);

        var result = await service.FetchAsync(TokenOf(service.CreateProxyUrl("https://8.8.8.8/favicon")), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(["https://8.8.8.8/favicon"], handler.Requested);
    }

    [Fact]
    public async Task Redirects_are_followed_only_a_few_times()
    {
        var hops = 0;
        var handler = new FakeHandler(_ => Redirect($"https://8.8.8.8/{++hops}"));
        var service = Create(handler);

        var result = await service.FetchAsync(TokenOf(service.CreateProxyUrl("https://8.8.8.8/start")), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(4, handler.Requested.Count);
    }

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
        response.Headers.Location = new Uri(location);
        return response;
    }

    private static HttpResponseMessage Svg() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("<svg xmlns=\"http://www.w3.org/2000/svg\"/>", MediaTypeHeaderValue.Parse("image/svg+xml; charset=utf-8")),
    };

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri!.ToString());
            return Task.FromResult(respond(request));
        }
    }
}
