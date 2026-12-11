using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using UmbracoCommunity.Web.Features.WebBotAuth;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class LinkPreviewServiceTests
{
    // Address literals need no DNS lookup, so these tests never touch the network.
    private const string PublicUrl = "https://93.184.216.34/";

    private static (LinkPreviewService Service, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        Create(respond, NullLogger<LinkPreviewService>.Instance);

    private static (LinkPreviewService Service, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond, ILogger<LinkPreviewService> logger)
    {
        var handler = new StubHandler(respond);
        var client = new LinkPreviewHttpClient(new HttpClient(handler));
        return (new LinkPreviewService(client, logger), handler);
    }

    private static HttpResponseMessage Html(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    [Theory]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://10.0.0.5/")]
    [InlineData("https://192.168.1.10/")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://[::1]/")]
    [InlineData("http://93.184.216.34/")]
    public async Task Addresses_that_are_private_or_not_https_are_refused_without_a_request(string url)
    {
        var (service, handler) = Create(_ => Html("<head></head>"));

        var preview = await service.FetchAsync(url, CancellationToken.None);

        Assert.Equal(LinkPreviewStatus.Unreachable, preview.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_page_with_no_share_image_falls_back_to_its_favicon()
    {
        var (service, _) = Create(_ => Html("<head><title>Hi</title></head>"));

        var preview = await service.FetchAsync(PublicUrl, CancellationToken.None);

        Assert.Equal(LinkPreviewStatus.Available, preview.Status);
        Assert.Null(preview.ImageUrl);
        Assert.Equal("https://93.184.216.34/favicon.ico", preview.FaviconUrl);
    }

    [Theory]
    [InlineData("https://10.0.0.5/inside")]
    [InlineData("http://93.184.216.34/plain")]
    public async Task A_redirect_to_a_blocked_address_is_not_followed(string target)
    {
        var (service, handler) = Create(request =>
            request.RequestUri!.Host == "93.184.216.34" && request.RequestUri.Scheme == "https"
                ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(target) } }
                : Html("<head></head>"));

        var preview = await service.FetchAsync(PublicUrl, CancellationToken.None);

        Assert.Equal(LinkPreviewStatus.Unreachable, preview.Status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_redirect_to_another_public_https_address_is_followed()
    {
        var (service, handler) = Create(request => request.RequestUri!.AbsolutePath == "/"
            ? new HttpResponseMessage(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri("/home", UriKind.Relative) } }
            : Html("""<head><meta property="og:image" content="/c.png"></head>"""));

        var preview = await service.FetchAsync(PublicUrl, CancellationToken.None);

        Assert.Equal("https://93.184.216.34/c.png", preview.ImageUrl);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Pages_that_are_not_html_or_that_fail_are_unreachable()
    {
        var (notHtml, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
        var (failing, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        Assert.Equal(LinkPreviewStatus.Unreachable, (await notHtml.FetchAsync(PublicUrl, CancellationToken.None)).Status);
        Assert.Equal(LinkPreviewStatus.Unreachable, (await failing.FetchAsync(PublicUrl, CancellationToken.None)).Status);
    }

    [Theory]
    [InlineData("application/rss+xml")]
    [InlineData("application/atom+xml")]
    [InlineData("application/xml")]
    [InlineData("text/xml")]
    public async Task A_feed_is_reachable_and_named_after_its_title(string mediaType)
    {
        var (service, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<rss><channel><title>DEV Community: Octo Cat</title><item><title>A post</title></item></channel></rss>", Encoding.UTF8, mediaType),
        });

        var preview = await service.FetchAsync(PublicUrl + "feed/octocat", CancellationToken.None);

        Assert.Equal(LinkPreviewStatus.Available, preview.Status);
        Assert.Equal("DEV Community: Octo Cat", preview.Title);
        Assert.Null(preview.ImageUrl);
        Assert.Equal("https://93.184.216.34/favicon.ico", preview.FaviconUrl);
    }

    [Fact]
    public async Task A_failure_is_logged_with_its_reason_and_the_host_but_not_the_path()
    {
        var logger = new ListLogger();
        var (service, _) = Create(_ => new HttpResponseMessage((HttpStatusCode)999), logger);

        await service.FetchAsync(PublicUrl + "in/octocat", CancellationToken.None);

        var message = Assert.Single(logger.Messages);
        Assert.Contains("93.184.216.34", message);
        Assert.Contains("answered 999", message);
        Assert.DoesNotContain("octocat", message);
    }

    [Fact]
    public async Task A_page_that_is_not_html_or_a_feed_logs_its_content_type()
    {
        var logger = new ListLogger();
        var (service, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") }, logger);

        await service.FetchAsync(PublicUrl, CancellationToken.None);

        Assert.Contains("application/json", Assert.Single(logger.Messages));
    }

    [Theory]
    [InlineData("https://www.linkedin.com/in/octocat", "https://www.linkedin.com/favicon.ico")]
    [InlineData("https://nl.linkedin.com/in/octocat", "https://www.linkedin.com/favicon.ico")]
    [InlineData("https://www.nuget.org/profiles/octocat", "https://www.nuget.org/favicon.ico")]
    [InlineData("https://nuget.org/profiles/octocat", "https://www.nuget.org/favicon.ico")]
    public async Task LinkedIn_and_NuGet_profiles_are_fine_without_reading_the_page(string url, string icon)
    {
        var (service, handler) = Create(_ => new HttpResponseMessage((HttpStatusCode)999));

        var preview = await service.FetchAsync(url, CancellationToken.None);

        Assert.Equal(LinkPreviewStatus.Available, preview.Status);
        Assert.Equal(icon, preview.FaviconUrl);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("https://www.nuget.org/packages/Umbraco.Cms")]
    [InlineData("https://notlinkedin.com/in/octocat")]
    public void Other_pages_on_those_sites_and_lookalikes_are_still_read(string url)
    {
        Assert.Null(LinkPreviewService.WithoutReading(new Uri(url)));
    }

    private static (LinkPreviewService Service, ListLogger Logger) CreateSigned(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var gen = new Org.BouncyCastle.Crypto.Generators.Ed25519KeyPairGenerator();
        gen.Init(new Org.BouncyCastle.Crypto.Parameters.Ed25519KeyGenerationParameters(new Org.BouncyCastle.Security.SecureRandom()));
        var pem = new StringWriter();
        new Org.BouncyCastle.OpenSsl.PemWriter(pem).WriteObject(gen.GenerateKeyPair().Private);
        var keys = new KeyDirectoryService(
            Microsoft.Extensions.Options.Options.Create(new WebBotAuthOptions { SigningPrivateKey = pem.ToString() }),
            TimeProvider.System,
            NullLogger<KeyDirectoryService>.Instance);

        var logger = new ListLogger();
        var signing = new WebBotAuthSigningHandler(keys, NullLogger<WebBotAuthSigningHandler>.Instance) { InnerHandler = new StubHandler(respond) };
        return (new LinkPreviewService(new LinkPreviewHttpClient(new HttpClient(signing)), logger), logger);
    }

    private static HttpResponseMessage ViaCloudflare(HttpResponseMessage response, string? mitigated = null)
    {
        response.Headers.TryAddWithoutValidation("cf-ray", "8e1f2a3b4c5d6e7f-AMS");
        if (mitigated != null)
        {
            response.Headers.TryAddWithoutValidation("cf-mitigated", mitigated);
        }

        return response;
    }

    [Fact]
    public async Task A_page_read_through_cloudflare_is_logged_as_signed_with_its_ray()
    {
        var (service, logger) = CreateSigned(_ => ViaCloudflare(Html("<head><title>Hi</title></head>")));

        Assert.Equal(LinkPreviewStatus.Available, (await service.FetchAsync(PublicUrl, CancellationToken.None)).Status);

        var message = Assert.Single(logger.Messages);
        Assert.Contains("read through Cloudflare", message);
        Assert.Contains("signed, Cloudflare ray 8e1f2a3b4c5d6e7f-AMS", message);
    }

    [Fact]
    public async Task A_page_read_without_cloudflare_is_not_logged()
    {
        var (service, logger) = CreateSigned(_ => Html("<head><title>Hi</title></head>"));

        await service.FetchAsync(PublicUrl, CancellationToken.None);

        Assert.Empty(logger.Messages);
    }

    [Fact]
    public async Task A_cloudflare_block_is_logged_with_signing_and_the_mitigation()
    {
        var (service, logger) = CreateSigned(_ => ViaCloudflare(new HttpResponseMessage(HttpStatusCode.Forbidden), "challenge"));

        await service.FetchAsync(PublicUrl, CancellationToken.None);

        var message = Assert.Single(logger.Messages);
        Assert.Contains("answered 403", message);
        Assert.Contains("signed, Cloudflare ray 8e1f2a3b4c5d6e7f-AMS, blocked by Cloudflare: challenge", message);
    }

    [Fact]
    public async Task Without_a_signing_key_a_failure_says_unsigned()
    {
        var logger = new ListLogger();
        var (service, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.Forbidden), logger);

        await service.FetchAsync(PublicUrl, CancellationToken.None);

        Assert.Contains("(unsigned)", Assert.Single(logger.Messages));
    }

    private sealed class ListLogger : ILogger<LinkPreviewService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }
}
