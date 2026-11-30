using FluentAssertions;
using UmbracoCommunity.Web.Features.Members.SignUp;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Members.SignUp;

public class SignInLinksTests
{
    [Theory]
    [InlineData("/", "/")]
    [InlineData("/blog/", "/blog/")]
    [InlineData("/p/octocat?tab=timeline", "/p/octocat?tab=timeline")]
    [InlineData("  /events/  ", "/events/")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("https://evil.example/", null)]
    [InlineData("http://evil.example/", null)]
    [InlineData("//evil.example/", null)]
    [InlineData("/\\evil.example/", null)]
    [InlineData("\\\\evil.example/", null)]
    [InlineData("/path\\..\\evil", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("evil.example", null)]
    [InlineData("/a\r\nLocation: https://evil.example/", null)]
    [InlineData("/a\tb", null)]
    public void LocalReturnUrl_only_allows_paths_on_this_site(string? url, string? expected) =>
        SignInLinks.LocalReturnUrl(url).Should().Be(expected);

    [Fact]
    public void LocalReturnUrl_refuses_very_long_urls() =>
        SignInLinks.LocalReturnUrl("/" + new string('a', 3000)).Should().BeNull();

    [Theory]
    [InlineData("/onboarding/", "/blog/2026/", "/onboarding/?returnUrl=%2Fblog%2F2026%2F")]
    [InlineData("/onboarding/", "/p/octocat?tab=timeline", "/onboarding/?returnUrl=%2Fp%2Foctocat%3Ftab%3Dtimeline")]
    [InlineData("/onboarding/", "/onboarding/", "/onboarding/")]
    [InlineData("/onboarding/", "/onboarding?returnUrl=%2F", "/onboarding/")]
    [InlineData("/onboarding/", "//evil.example/", "/onboarding/")]
    [InlineData("/onboarding/", null, "/onboarding/")]
    [InlineData("https://codegarden.umbraco.com/onboarding/", "/tickets/", "https://codegarden.umbraco.com/onboarding/?returnUrl=%2Ftickets%2F")]
    public void ToOnboarding_carries_a_local_return_url(string onboardingUrl, string? current, string expected) =>
        SignInLinks.ToOnboarding(onboardingUrl, current).Should().Be(expected);

    [Fact]
    public void BackToOnboarding_keeps_the_return_url_and_points_at_the_sign_up_section() =>
        SignInLinks.BackToOnboarding("/onboarding/", "/blog/", SignUpErrors.NoProfile)
            .Should().Be("/onboarding/?returnUrl=%2Fblog%2F&signup=no-profile#create-profile");

    [Fact]
    public void BackToOnboarding_drops_a_return_url_that_is_not_local() =>
        SignInLinks.BackToOnboarding("/onboarding/", "https://evil.example/", SignUpErrors.ConsentRequired)
            .Should().Be("/onboarding/?signup=consent-required#create-profile");

    [Theory]
    [InlineData("/onboarding/", "/onboarding/")]
    [InlineData("/onboarding/?ufprt=abc", "/onboarding/")]
    [InlineData("/onboarding/#x", "/onboarding/")]
    [InlineData("https://community.umbraco.com/onboarding/?a=b", "/onboarding/")]
    public void PathOf_strips_host_query_and_fragment(string url, string expected) =>
        SignInLinks.PathOf(url).Should().Be(expected);
}

public class PrivacyPolicyVersionProviderTests
{
    [Fact]
    public void Version_is_the_update_date_in_utc_iso_8601() =>
        PrivacyPolicyVersionProvider.FormatVersion(new DateTime(2026, 11, 1, 9, 30, 15, 123, DateTimeKind.Utc))
            .Should().Be("2026-11-01T09:30:15Z");

    [Fact]
    public void A_local_update_date_is_converted_to_utc()
    {
        var utc = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);

        PrivacyPolicyVersionProvider.FormatVersion(utc.ToLocalTime()).Should().Be("2026-06-01T08:00:00Z");
    }
}
