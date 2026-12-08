using UmbracoCommunity.Web.Controllers.Render;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Controllers.Render;

public class OnboardingPageControllerTests
{
    [Theory]
    [InlineData("/", "/privacy-policy/")]
    [InlineData("/codegarden/", "/codegarden/privacy-policy/")]
    [InlineData("https://community.umbraco.com/", "https://community.umbraco.com/privacy-policy/")]
    [InlineData(null, "/privacy-policy/")]
    [InlineData("", "/privacy-policy/")]
    [InlineData("#", "/privacy-policy/")]
    public void PrivacyPolicyUrl_IsUnderTheTenantRoot(string? rootUrl, string expected) =>
        Assert.Equal(expected, OnboardingPageController.PrivacyPolicyUrl(rootUrl));

    [Theory]
    [InlineData("consent-required", "consent-required")]
    [InlineData("no-profile", "no-profile")]
    [InlineData("unavailable", "unavailable")]
    [InlineData("<script>", null)]
    [InlineData(null, null)]
    public void SignUpError_only_accepts_known_values(string? value, string? expected) =>
        Assert.Equal(expected, OnboardingPageController.SignUpError(value));
}
