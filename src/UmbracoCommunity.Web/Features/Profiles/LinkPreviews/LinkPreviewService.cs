using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using UmbracoCommunity.Web.Features.WebBotAuth;

namespace UmbracoCommunity.Web.Features.Profiles.LinkPreviews;

/// <summary>
/// Fetches the title, share image and icon of a member-supplied link, always from the server and never from the
/// visitor's browser. Only https is fetched, every hop of a redirect chain is re-checked, connections are limited
/// to public addresses by <see cref="PublicNetworkGuard"/>, and the time spent and bytes read are capped. An RSS or
/// Atom feed counts as reachable too (its title, no image), and LinkedIn and NuGet profiles are not read at all (see
/// <see cref="WithoutReading"/>). Requests carry our verified-bot signature (<c>WebBotAuthSigningHandler</c>). Any
/// failure is logged with its reason (host only) and yields <see cref="LinkPreview.Unreachable"/> rather than an
/// exception.
/// </summary>
public sealed class LinkPreviewService
{
    private const int MaxRedirects = 3;
    private const int MaxHtmlBytes = 256 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(6);

    private readonly HttpClient _http;
    private readonly ILogger<LinkPreviewService> _logger;

    public LinkPreviewService(LinkPreviewHttpClient typedClient, ILogger<LinkPreviewService> logger)
    {
        _http = typedClient.Client;
        _logger = logger;
    }

    public async Task<LinkPreview> FetchAsync(string url, CancellationToken cancellationToken)
    {
        if (!ProfileLinkUrl.TryParse(url, out var uri))
        {
            _logger.LogInformation("Link preview skipped: the address is not a valid https link.");
            return LinkPreview.Unreachable;
        }

        if (WithoutReading(uri) is { } known)
        {
            return known;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                if (await PublicNetworkGuard.ResolvePublicAddressAsync(uri.Host, timeout.Token) is null)
                {
                    return Unreachable(uri, "the host did not resolve to a public address");
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Accept.ParseAdd("text/html, application/xhtml+xml, application/rss+xml;q=0.8, application/atom+xml;q=0.8, application/xml;q=0.7, text/xml;q=0.7");
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

                var status = (int)response.StatusCode;
                if (status is >= 300 and < 400)
                {
                    if (response.Headers.Location is null)
                    {
                        return Unreachable(uri, $"it answered {status} without a Location header", request, response);
                    }

                    if (!ProfileLinkUrl.TryParse(new Uri(uri, response.Headers.Location).ToString(), out var next))
                    {
                        return Unreachable(uri, $"it redirected ({status}) to an address that is not a valid https link", request, response);
                    }

                    uri = next;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return Unreachable(uri, $"it answered {status}", request, response);
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
                if (mediaType is "text/html" or "application/xhtml+xml")
                {
                    var page = LinkPreviewHtmlParser.Parse(await ReadLimitedAsync(response, timeout.Token), uri);
                    LogReadThroughCloudflare(uri, request, response);
                    return page;
                }

                if (IsFeed(mediaType))
                {
                    var feed = LinkPreviewHtmlParser.ParseFeed(await ReadLimitedAsync(response, timeout.Token), uri);
                    LogReadThroughCloudflare(uri, request, response);
                    return feed;
                }

                return Unreachable(uri, $"it answered with {mediaType ?? "no content type"}, not a web page or feed", request, response);
            }

            return Unreachable(uri, $"it redirected more than {MaxRedirects} times");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or UriFormatException or RegexMatchTimeoutException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            var reason = ex is OperationCanceledException ? $"it took longer than {Timeout.TotalSeconds:0} seconds" : ex.GetType().Name + ": " + ex.Message;
            return Unreachable(uri, reason);
        }
    }

    /// <summary>
    /// Sites whose pages we know we can't read from the server, answered without asking them: LinkedIn turns servers
    /// away (999, or 429 when asked again) and NuGet profile pages take longer than <see cref="Timeout"/> from Azure.
    /// The link is fine, so it gets the site's own icon and no title rather than "Couldn't be reached".
    /// </summary>
    internal static LinkPreview? WithoutReading(Uri uri)
    {
        var host = uri.IdnHost.ToLowerInvariant().TrimEnd('.');
        if (host is "linkedin.com" || host.EndsWith(".linkedin.com", StringComparison.Ordinal))
        {
            return new LinkPreview(LinkPreviewStatus.Available, null, null, "https://www.linkedin.com/favicon.ico");
        }

        if (host is "nuget.org" or "www.nuget.org" && uri.AbsolutePath.StartsWith("/profiles/", StringComparison.OrdinalIgnoreCase))
        {
            return new LinkPreview(LinkPreviewStatus.Available, null, null, "https://www.nuget.org/favicon.ico");
        }

        return null;
    }

    /// <summary>RSS, Atom and plain XML answers: a member's feed link is reachable even though it isn't a web page.</summary>
    internal static bool IsFeed(string? mediaType) =>
        mediaType is "application/rss+xml" or "application/atom+xml" or "application/xml" or "text/xml" or "application/rdf+xml";

    /// <summary>
    /// Logs why a link couldn't be read (host only: the path can name the member) and returns the unreachable preview.
    /// Information, not Warning: sites blocking servers is routine and not ours to fix.
    /// </summary>
    private LinkPreview Unreachable(Uri uri, string reason, HttpRequestMessage? request = null, HttpResponseMessage? response = null)
    {
        if (request is null)
        {
            _logger.LogInformation("Link preview for {Host} failed: {Reason}.", uri.Host, reason);
        }
        else
        {
            // "signed"/"unsigned" plus Cloudflare's ray id and cf-mitigated, so a 403 shows whether it was Cloudflare's
            // bot protection turning away our signed request (see WebBotAuthDiagnostics).
            _logger.LogInformation(
                "Link preview for {Host} failed: {Reason} ({Via}).",
                uri.Host,
                reason,
                WebBotAuthDiagnostics.Describe(request, response));
        }

        return LinkPreview.Unreachable;
    }

    /// <summary>
    /// Proof that the verified-bot signature works: a page read through Cloudflare is logged (with whether it was
    /// signed and the ray id). Pages not behind Cloudflare are not, to keep the log quiet.
    /// </summary>
    private void LogReadThroughCloudflare(Uri uri, HttpRequestMessage request, HttpResponseMessage response)
    {
        if (WebBotAuthDiagnostics.CloudflareRay(response) is not null)
        {
            _logger.LogInformation(
                "Link preview for {Host} read through Cloudflare ({Via}).",
                uri.Host,
                WebBotAuthDiagnostics.Describe(request, response));
        }
    }

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxHtmlBytes];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return Encoding.UTF8.GetString(buffer, 0, total);
    }
}
