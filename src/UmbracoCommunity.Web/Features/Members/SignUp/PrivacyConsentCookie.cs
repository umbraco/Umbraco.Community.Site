using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace UmbracoCommunity.Web.Features.Members.SignUp;

/// <summary>A visitor's agreement to the privacy policy, made on the onboarding page just before signing up.</summary>
/// <param name="AcceptedUtc">When they ticked the box and sent the form.</param>
/// <param name="PolicyVersion">The privacy policy's version at that moment (see <see cref="PrivacyPolicyVersionProvider"/>).</param>
public sealed record PrivacyConsent(DateTime AcceptedUtc, string? PolicyVersion);

/// <summary>
/// Carries a <see cref="PrivacyConsent"/> across the GitHub sign-in round trip: written by
/// <see cref="Controllers.GitHubSignInController"/> when a visitor signs up with the box ticked, read by
/// <see cref="SignUpGate"/> (no new member without it) and by <see cref="PrivacyConsentLoginHandler"/>, which stores the
/// agreement on the member's profile and deletes the cookie.
/// </summary>
/// <remarks>
/// The value is Data Protection protected and time limited (<see cref="Lifetime"/>), so it can't be made up or reused
/// later; a tampered, expired or unreadable cookie counts as no agreement. HttpOnly, Secure and SameSite=Lax: Lax is
/// needed because GitHub sends the visitor back with a top-level cross-site GET.
/// </remarks>
public sealed class PrivacyConsentCookie
{
    public const string CookieName = ".UmbracoCommunity.PrivacyConsent";

    /// <summary>How long a visitor has to finish signing in with GitHub after agreeing.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    // v2: the expiry moved into the payload (see Protect). A v1 value no longer reads, which only means ticking the box
    // again for anyone mid sign-up when this shipped.
    private const string Purpose = "UmbracoCommunity.Members.SignUp.PrivacyConsent.v2";

    private readonly IDataProtector _protector;
    private readonly TimeProvider _timeProvider;

    public PrivacyConsentCookie(IDataProtectionProvider dataProtectionProvider, TimeProvider timeProvider)
    {
        _protector = dataProtectionProvider.CreateProtector(Purpose);
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// The protected cookie value, valid for <see cref="Lifetime"/> from now. The expiry travels inside the protected
    /// payload and is checked against the same <see cref="TimeProvider"/>: a time-limited data protector would check
    /// it against the real clock instead, so the two halves could disagree.
    /// </summary>
    public string Protect(PrivacyConsent consent) =>
        _protector.Protect(JsonSerializer.Serialize(new Payload(consent, _timeProvider.GetUtcNow() + Lifetime)));

    /// <summary>The agreement in a cookie value, or null when it is missing, tampered with, expired or unreadable.</summary>
    public PrivacyConsent? Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(value));
            return payload != null && payload.ExpiresUtc > _timeProvider.GetUtcNow() ? payload.Consent : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    public void Write(HttpResponse response, PrivacyConsent consent) =>
        response.Cookies.Append(CookieName, Protect(consent), CreateOptions(Lifetime));

    /// <summary>The agreement in the request's cookie, or null (see <see cref="Unprotect"/>).</summary>
    public PrivacyConsent? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(CookieName, out var value) ? Unprotect(value) : null;

    public static bool IsPresent(HttpRequest request) => request.Cookies.ContainsKey(CookieName);

    public void Delete(HttpResponse response) => response.Cookies.Delete(CookieName, CreateOptions(null));

    private sealed record Payload(PrivacyConsent Consent, DateTimeOffset ExpiresUtc);

    private static CookieOptions CreateOptions(TimeSpan? maxAge) => new()
    {
        Path = "/",
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        // Needed for the sign-up the visitor asked for, so not subject to cookie consent.
        IsEssential = true,
        MaxAge = maxAge,
    };
}
