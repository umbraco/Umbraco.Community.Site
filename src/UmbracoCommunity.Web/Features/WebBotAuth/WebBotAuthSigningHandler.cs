using Microsoft.Extensions.Logging;

namespace UmbracoCommunity.Web.Features.WebBotAuth;

/// <summary>
/// Adds Web Bot Auth signature headers to every request of the HttpClient it is attached to, so sites behind Cloudflare
/// recognise us as the verified bot instead of blocking the Azure address range with a 403. Signing happens per request,
/// so each redirect hop (another host) gets its own signature. Without a signing key, or if signing fails, the request
/// goes out unsigned (a failure is logged once per process).
/// </summary>
public sealed class WebBotAuthSigningHandler : DelegatingHandler
{
    private static int _warned;

    private readonly KeyDirectoryService _keys;
    private readonly ILogger<WebBotAuthSigningHandler> _logger;

    public WebBotAuthSigningHandler(KeyDirectoryService keys, ILogger<WebBotAuthSigningHandler> logger)
    {
        _keys = keys;
        _logger = logger;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (_keys.IsConfigured && request.RequestUri is { IsAbsoluteUri: true } uri)
        {
            try
            {
                var signed = _keys.SignRequest(uri);
                request.Headers.Remove("Signature-Agent");
                request.Headers.Remove("Signature-Input");
                request.Headers.Remove("Signature");
                request.Headers.TryAddWithoutValidation("Signature-Agent", signed.SignatureAgent);
                request.Headers.TryAddWithoutValidation("Signature-Input", signed.SignatureInput);
                request.Headers.TryAddWithoutValidation("Signature", signed.Signature);
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref _warned, 1) == 0)
                {
                    _logger.LogError(ex, "Web Bot Auth signing failed; outgoing requests are sent unsigned.");
                }
            }
        }

        return base.SendAsync(request, cancellationToken);
    }
}
