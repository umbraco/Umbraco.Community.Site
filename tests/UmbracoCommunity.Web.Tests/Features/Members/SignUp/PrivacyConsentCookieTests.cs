using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using UmbracoCommunity.Web.Features.Members.SignUp;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Members.SignUp;

public class PrivacyConsentCookieTests
{
    private static readonly PrivacyConsent Consent = new(new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc), "2026-11-01T09:30:00Z");

    private readonly EphemeralDataProtectionProvider _dataProtection = new();

    private PrivacyConsentCookie CreateCookie(TimeProvider? timeProvider = null) =>
        new(_dataProtection, timeProvider ?? TimeProvider.System);

    [Fact]
    public void Round_trips_the_agreement()
    {
        var cookie = CreateCookie();

        Assert.Equal(Consent, cookie.Unprotect(cookie.Protect(Consent)));
    }

    [Fact]
    public void Round_trips_an_agreement_without_a_policy_version()
    {
        var cookie = CreateCookie();
        var consent = Consent with { PolicyVersion = null };

        Assert.Equal(consent, cookie.Unprotect(cookie.Protect(consent)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-protected")]
    [InlineData("""{"AcceptedUtc":"2026-11-30T12:00:00Z","PolicyVersion":null}""")]
    public void A_missing_or_made_up_value_is_no_agreement(string? value) =>
        Assert.Null(CreateCookie().Unprotect(value));

    [Fact]
    public void A_tampered_value_is_no_agreement()
    {
        var cookie = CreateCookie();
        var value = cookie.Protect(Consent);
        var tampered = value[..^4] + (value[^4] == 'A' ? 'B' : 'A') + value[^3..];

        Assert.Null(cookie.Unprotect(tampered));
    }

    [Fact]
    public void A_value_from_another_key_ring_is_no_agreement()
    {
        var value = CreateCookie().Protect(Consent);

        Assert.Null(new PrivacyConsentCookie(new EphemeralDataProtectionProvider(), TimeProvider.System).Unprotect(value));
    }

    [Fact]
    public void An_expired_value_is_no_agreement()
    {
        // Protected as if 16 minutes ago: it expired a minute ago.
        var past = new FixedTimeProvider(DateTimeOffset.UtcNow - PrivacyConsentCookie.Lifetime - TimeSpan.FromMinutes(1));
        var value = CreateCookie(past).Protect(Consent);

        Assert.Null(CreateCookie().Unprotect(value));
    }

    [Fact]
    public void Writes_a_short_lived_http_only_secure_lax_cookie_that_reads_back()
    {
        var cookie = CreateCookie();
        var response = new DefaultHttpContext().Response;

        cookie.Write(response, Consent);

        var setCookie = response.Headers.SetCookie.ToString();
        Assert.StartsWith(PrivacyConsentCookie.CookieName + "=", setCookie);
        Assert.Contains("httponly", setCookie);
        Assert.Contains("secure", setCookie);
        Assert.Contains("samesite=lax", setCookie);
        Assert.Contains("max-age=900", setCookie);
        Assert.Contains("path=/", setCookie);

        var value = setCookie[(PrivacyConsentCookie.CookieName.Length + 1)..setCookie.IndexOf(';')];
        var request = new DefaultHttpContext().Request;
        request.Headers.Cookie = $"{PrivacyConsentCookie.CookieName}={value}";

        Assert.True(PrivacyConsentCookie.IsPresent(request));
        Assert.Equal(Consent, cookie.Read(request));
    }

    [Fact]
    public void Delete_expires_the_cookie()
    {
        var response = new DefaultHttpContext().Response;

        CreateCookie().Delete(response);

        var setCookie = response.Headers.SetCookie.ToString();
        Assert.StartsWith(PrivacyConsentCookie.CookieName + "=;", setCookie);
        Assert.Contains("expires=Thu, 01 Jan 1970", setCookie);
    }
}

/// <summary>A clock stopped at one moment.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
