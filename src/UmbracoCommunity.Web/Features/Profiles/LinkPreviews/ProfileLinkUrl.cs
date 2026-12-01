namespace UmbracoCommunity.Web.Features.Profiles.LinkPreviews;

public static class ProfileLinkUrl
{
    public const int MaxLength = 2048;

    /// <summary>Accepts only absolute https URLs without credentials.</summary>
    public static bool TryParse(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value)
            || value.Length > MaxLength
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || string.IsNullOrEmpty(parsed.Host))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>Shown when a member's link has no domain ending, see <see cref="HasDomainEnding"/>.</summary>
    public const string MissingDomainEndingError = "That address is missing its domain ending, such as .com or .dev.";

    /// <summary>
    /// True when the link's host could be a real site: an IP address, or a name with at least two parts whose last
    /// part (the domain ending) is two or more letters, or an internationalised ending (<c>xn--…</c>). Catches typos
    /// such as <c>https://myblog</c> when a member adds a link; already stored links aren't checked.
    /// </summary>
    public static bool HasDomainEnding(Uri uri)
    {
        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            return true;
        }

        var labels = uri.IdnHost.TrimEnd('.').Split('.');
        if (labels.Length < 2 || labels.Any(string.IsNullOrEmpty))
        {
            return false;
        }

        var ending = labels[^1];
        return ending.StartsWith("xn--", StringComparison.OrdinalIgnoreCase)
            || (ending.Length >= 2 && ending.All(char.IsAsciiLetter));
    }
}
