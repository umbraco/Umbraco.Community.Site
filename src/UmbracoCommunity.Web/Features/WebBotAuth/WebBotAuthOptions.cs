namespace UmbracoCommunity.Web.Features.WebBotAuth;

public sealed class WebBotAuthOptions
{
    public const string SectionName = "WebBotAuth";

    /// <summary>
    /// Ed25519 private key (PKCS8 PEM) whose public half is published in the key directory.
    /// A secret: set it in appsettings.Local.json or the environment, never commit it.
    /// When empty the directory endpoint returns 404.
    /// </summary>
    public string? SigningPrivateKey { get; set; }

    /// <summary>
    /// The published key directory our own outgoing requests name in their <c>Signature-Agent</c> header, so Cloudflare
    /// can look the key up. Must be the https URL where this site (Live) serves the directory, the same one the
    /// crawler uses for its requests.
    /// </summary>
    public string KeyDirectoryUrl { get; set; } = "https://community.umbraco.com/.well-known/http-message-signatures-directory";

    /// <summary>How long a response signature stays valid, in seconds.</summary>
    public int SignatureLifetimeSeconds { get; set; } = 300;

    /// <summary>Cache-Control max-age for the directory response. Must stay below the signature lifetime.</summary>
    public int CacheMaxAgeSeconds { get; set; } = 60;
}
