namespace UmbracoCommunity.Web.Features.WebBotAuth;

/// <summary>
/// How our outgoing requests to member-supplied sites introduce themselves: the same user agent as the crawler, which
/// is registered with Cloudflare as a verified bot together with the key in our key directory.
/// </summary>
public static class WebBotAuthIdentity
{
    public const string UserAgent = "Mozilla/5.0 (compatible; UmbracoCommunityBot/1.0)";
}
