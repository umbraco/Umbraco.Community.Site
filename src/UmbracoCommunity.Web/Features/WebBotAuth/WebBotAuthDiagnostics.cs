namespace UmbracoCommunity.Web.Features.WebBotAuth;

/// <summary>
/// What a log line needs to show whether Cloudflare let a request through: whether it went out signed (the request
/// message carries the headers <see cref="WebBotAuthSigningHandler"/> added), and the Cloudflare headers of the answer.
/// </summary>
public static class WebBotAuthDiagnostics
{
    /// <summary>True when the request was sent with a Web Bot Auth signature.</summary>
    public static bool IsSigned(HttpRequestMessage? request) => request?.Headers.Contains("Signature") == true;

    /// <summary>Cloudflare's id for the request (<c>cf-ray</c>), or null when Cloudflare didn't answer.</summary>
    public static string? CloudflareRay(HttpResponseMessage? response) =>
        response?.Headers.TryGetValues("cf-ray", out var values) == true ? values.FirstOrDefault() : null;

    /// <summary>
    /// Describes an answer for a log line: <c>signed</c> or <c>unsigned</c>, and when Cloudflare answered its ray id
    /// and, when its bot protection stepped in, the <c>cf-mitigated</c> value (e.g. <c>challenge</c>).
    /// </summary>
    public static string Describe(HttpRequestMessage? request, HttpResponseMessage? response)
    {
        var signing = IsSigned(request) ? "signed" : "unsigned";
        if (CloudflareRay(response) is not { } ray)
        {
            return signing;
        }

        var mitigated = response!.Headers.TryGetValues("cf-mitigated", out var values) ? values.FirstOrDefault() : null;
        return mitigated is null
            ? $"{signing}, Cloudflare ray {ray}"
            : $"{signing}, Cloudflare ray {ray}, blocked by Cloudflare: {mitigated}";
    }
}
