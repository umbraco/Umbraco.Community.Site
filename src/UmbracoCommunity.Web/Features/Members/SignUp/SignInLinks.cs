using Microsoft.AspNetCore.WebUtilities;

namespace UmbracoCommunity.Web.Features.Members.SignUp;

/// <summary>
/// Return URLs and links to the onboarding page, where every GitHub sign-in starts (the header's "Sign in" and a
/// profile's "claim this profile" link there).
/// </summary>
public static class SignInLinks
{
    public const string ReturnUrlParameter = "returnUrl";

    /// <summary>Query parameter the onboarding page reads to explain why the visitor is back (see <see cref="SignUpErrors"/>).</summary>
    public const string SignUpParameter = "signup";

    /// <summary>Id of the onboarding page's "Create your profile" section, the fragment of links that point at it.</summary>
    public const string CreateProfileAnchor = "create-profile";

    private const int MaxReturnUrlLength = 2048;

    /// <summary>
    /// <paramref name="url"/> when it is a path on this site (starts with a single <c>/</c>), otherwise null. Refuses
    /// absolute and protocol-relative URLs (<c>//host</c>, <c>/\host</c>), backslashes and control characters, so it
    /// can't be used for an open redirect.
    /// </summary>
    public static string? LocalReturnUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        url = url.Trim();
        if (url.Length > MaxReturnUrlLength || url[0] != '/')
        {
            return null;
        }

        if (url.Length > 1 && (url[1] == '/' || url[1] == '\\'))
        {
            return null;
        }

        return url.Any(c => c == '\\' || char.IsControl(c)) ? null : url;
    }

    /// <summary>
    /// The link to the onboarding page that brings the visitor back to <paramref name="currentPathAndQuery"/> after
    /// signing in. No return URL when it isn't local, or when the visitor is on the onboarding page already.
    /// </summary>
    public static string ToOnboarding(string onboardingUrl, string? currentPathAndQuery)
    {
        var returnUrl = LocalReturnUrl(currentPathAndQuery);
        if (returnUrl == null || IsSamePage(returnUrl, onboardingUrl))
        {
            return onboardingUrl;
        }

        return QueryHelpers.AddQueryString(onboardingUrl, ReturnUrlParameter, returnUrl);
    }

    /// <summary>The onboarding page again, keeping the return URL, with an explanation of what went wrong.</summary>
    public static string BackToOnboarding(string onboardingUrl, string? returnUrl, string signUpError)
    {
        var url = onboardingUrl;
        if (LocalReturnUrl(returnUrl) is { } local)
        {
            url = QueryHelpers.AddQueryString(url, ReturnUrlParameter, local);
        }

        return QueryHelpers.AddQueryString(url, SignUpParameter, signUpError) + "#" + CreateProfileAnchor;
    }

    /// <summary>The path of a URL that may be absolute (a page on another tenant's domain) or a path already.</summary>
    public static string PathOf(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https")
        {
            return absolute.AbsolutePath;
        }

        var end = url.IndexOfAny(['?', '#']);
        return end < 0 ? url : url[..end];
    }

    /// <summary>True when both URLs are the same page (same path, ignoring the query and a trailing slash).</summary>
    public static bool IsSamePage(string url, string otherUrl) =>
        string.Equals(
            PathOf(url).TrimEnd('/'),
            PathOf(otherUrl).TrimEnd('/'),
            StringComparison.OrdinalIgnoreCase);
}

/// <summary>Why a visitor is sent back to the onboarding page (the <see cref="SignInLinks.SignUpParameter"/> value).</summary>
public static class SignUpErrors
{
    /// <summary>They chose "Sign up with GitHub" without ticking the privacy policy box.</summary>
    public const string ConsentRequired = "consent-required";

    /// <summary>They signed in with a GitHub account that has no profile yet, without agreeing to the privacy policy.</summary>
    public const string NoProfile = "no-profile";

    /// <summary>GitHub sign-in isn't set up on this site.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>A moderator blocked this GitHub account (see <see cref="Profiles.Blocking.IBlockedAccounts"/>).</summary>
    public const string Blocked = "blocked";
}
