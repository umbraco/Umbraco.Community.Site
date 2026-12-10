using System.Reflection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Web.Common.Security;
using UmbracoCommunity.Web.Controllers;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Members.SignUp;
using UmbracoCommunity.Web.Models.PublishedModels;
using UmbracoCommunity.Web.Tests.Features.Members.SignUp;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Controllers;

/// <summary>
/// The onboarding page's sign-in endpoint: "Sign up with GitHub" needs the privacy policy box (checked on the server)
/// and stores the agreement in the consent cookie; "Sign in" doesn't, and records nothing. Both start Umbraco's GitHub
/// challenge with a local return URL only.
/// </summary>
public class GitHubSignInControllerTests
{
    private const string PagePath = "/onboarding/";
    private const string PolicyVersion = "2026-11-01T09:30:00Z";
    // The real time, not a fixed date: the consent cookie's data protector checks its expiry against the system clock,
    // so a cookie protected at a fixed moment reads back as expired once that moment is more than 15 minutes ago.
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly Guid _pageKey = Guid.NewGuid();
    private readonly EphemeralDataProtectionProvider _dataProtection = new();
    private readonly PrivacyConsentCookie _cookie;
    private readonly Mock<IPublishedContent> _page = new();
    private readonly Mock<IPublishedContentCache> _contentCache = new();
    private readonly Mock<IAuthenticationSchemeProvider> _schemes = new();
    private readonly Mock<IMemberSignInManager> _signInManager = new();
    private readonly Mock<IPrivacyPolicyVersionProvider> _policyVersion = new();

    public GitHubSignInControllerTests()
    {
        _cookie = new PrivacyConsentCookie(_dataProtection, new FixedTimeProvider(Now));

        var contentType = new Mock<IPublishedContentType>();
        contentType.SetupGet(t => t.Alias).Returns(OnboardingPage.ModelTypeAlias);
        contentType.SetupGet(t => t.ItemType).Returns(PublishedItemType.Content);
        _page.SetupGet(p => p.ContentType).Returns(contentType.Object);
        _page.SetupGet(p => p.Key).Returns(_pageKey);
        _contentCache.Setup(c => c.GetById(_pageKey)).Returns(_page.Object);

        _schemes.Setup(s => s.GetSchemeAsync(GitHubExternalLoginProviderOptions.SchemeName))
            .ReturnsAsync(new AuthenticationScheme(GitHubExternalLoginProviderOptions.SchemeName, "GitHub", typeof(DummyHandler)));
        _signInManager
            .Setup(m => m.ConfigureExternalAuthenticationProperties(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .Returns((string? provider, string? redirectUrl, string? _) =>
            {
                var properties = new AuthenticationProperties { RedirectUri = redirectUrl };
                properties.Items["LoginProvider"] = provider;
                return properties;
            });
        _policyVersion.Setup(p => p.GetVersion(_page.Object)).Returns(PolicyVersion);
    }

    private GitHubSignInController CreateController(string pageUrl = PagePath)
    {
        var umbracoContext = new Mock<IUmbracoContext>();
        umbracoContext.SetupGet(c => c.Content).Returns(_contentCache.Object);
        var context = umbracoContext.Object;
        var accessor = new Mock<IUmbracoContextAccessor>();
        accessor.Setup(a => a.TryGetUmbracoContext(out context)).Returns(true);

        var urlProvider = new Mock<IPublishedUrlProvider>();
        urlProvider
            .Setup(u => u.GetUrl(_page.Object, It.IsAny<UrlMode>(), It.IsAny<string?>(), It.IsAny<Uri?>()))
            .Returns(pageUrl);

        return new GitHubSignInController(
            accessor.Object,
            urlProvider.Object,
            _signInManager.Object,
            _schemes.Object,
            _dataProtection,
            _cookie,
            _policyVersion.Object,
            new FixedTimeProvider(Now),
            NullLogger<GitHubSignInController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static string SetCookie(Controller controller) => controller.Response.Headers.SetCookie.ToString();

    private PrivacyConsent? ConsentIn(Controller controller)
    {
        var header = SetCookie(controller);
        var prefix = PrivacyConsentCookie.CookieName + "=";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        return _cookie.Unprotect(header[prefix.Length..header.IndexOf(';')]);
    }

    [Fact]
    public async Task Sign_up_without_the_box_ticked_goes_back_to_the_form_with_an_error()
    {
        var controller = CreateController();

        var result = await controller.StartSignIn(_pageKey, GitHubSignInController.SignUpIntent, privacyConsent: false, returnUrl: "/blog/");

        Assert.Equal("/onboarding/?returnUrl=%2Fblog%2F&signup=consent-required#create-profile",
            Assert.IsType<RedirectResult>(result).Url);
        Assert.Empty(SetCookie(controller));
        _signInManager.Verify(
            m => m.ConfigureExternalAuthenticationProperties(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task Sign_up_with_the_box_ticked_stores_the_agreement_and_starts_the_github_challenge()
    {
        var controller = CreateController();

        var result = await controller.StartSignIn(_pageKey, GitHubSignInController.SignUpIntent, privacyConsent: true, returnUrl: "/blog/");

        Assert.Equal(new PrivacyConsent(Now.UtcDateTime, PolicyVersion), ConsentIn(controller));

        var challenge = Assert.IsType<ChallengeResult>(result);
        Assert.Equal(new[] { GitHubExternalLoginProviderOptions.SchemeName }, challenge.AuthenticationSchemes);
        Assert.Equal(PagePath, challenge.Properties!.Items[SignUpGate.FormPageItem]);
        Assert.Equal("/blog/", challenge.Properties.Items[SignUpGate.ReturnUrlItem]);
        Assert.StartsWith(PagePath + "?ufprt=", challenge.Properties.RedirectUri);
    }

    [Fact]
    public async Task The_callback_is_umbracos_external_login_callback_with_the_return_url()
    {
        var controller = CreateController();

        var result = await controller.StartSignIn(_pageKey, intent: null, returnUrl: "/blog/");

        var redirectUri = ((ChallengeResult)result).Properties!.RedirectUri!;
        var ufprt = Uri.UnescapeDataString(redirectUri[(redirectUri.IndexOf("ufprt=", StringComparison.Ordinal) + "ufprt=".Length)..]);
        Assert.True(EncryptionHelper.DecryptAndValidateEncryptedRouteString(_dataProtection, ufprt, out var parts));
        Assert.Contains("UmbExternalLogin", parts!.Values);
        Assert.Contains("ExternalLoginCallback", parts.Values);
        Assert.Contains("/blog/", parts.Values);
    }

    [Fact]
    public async Task Plain_sign_in_needs_no_box_and_records_nothing()
    {
        var controller = CreateController();

        var result = await controller.StartSignIn(_pageKey, intent: null, privacyConsent: false, returnUrl: "/blog/");

        Assert.IsType<ChallengeResult>(result);
        Assert.StartsWith(PrivacyConsentCookie.CookieName + "=;", SetCookie(controller)); // a leftover agreement is deleted
        Assert.Null(ConsentIn(controller));
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example")]
    [InlineData(null)]
    public async Task A_return_url_that_is_not_local_is_not_used(string? returnUrl)
    {
        var controller = CreateController();

        var result = await controller.StartSignIn(_pageKey, GitHubSignInController.SignUpIntent, privacyConsent: true, returnUrl: returnUrl);

        var properties = ((ChallengeResult)result).Properties!;
        Assert.DoesNotContain(SignUpGate.ReturnUrlItem, properties.Items);
        var redirectUri = properties.RedirectUri!;
        var ufprt = Uri.UnescapeDataString(redirectUri[(redirectUri.IndexOf("ufprt=", StringComparison.Ordinal) + "ufprt=".Length)..]);
        Assert.True(EncryptionHelper.DecryptAndValidateEncryptedRouteString(_dataProtection, ufprt, out var parts));
        Assert.Contains(PagePath, parts!.Values); // the callback falls back to the onboarding page
        Assert.DoesNotContain(parts.Values, v => v != null && v.Contains("evil"));
    }

    [Fact]
    public async Task A_rejected_sign_up_drops_a_return_url_that_is_not_local()
    {
        var result = await CreateController().StartSignIn(_pageKey, GitHubSignInController.SignUpIntent, privacyConsent: false, returnUrl: "https://evil.example/");

        Assert.Equal("/onboarding/?signup=consent-required#create-profile", Assert.IsType<RedirectResult>(result).Url);
    }

    [Fact]
    public async Task An_onboarding_page_on_another_domain_uses_its_path()
    {
        var controller = CreateController("https://codegarden.umbraco.com/onboarding/");

        var result = await controller.StartSignIn(_pageKey, intent: null);

        Assert.StartsWith("/onboarding/?ufprt=", ((ChallengeResult)result).Properties!.RedirectUri);
    }

    [Fact]
    public async Task An_unknown_page_goes_home()
    {
        var result = await CreateController().StartSignIn(Guid.NewGuid(), GitHubSignInController.SignUpIntent, privacyConsent: true);

        Assert.Equal("/", Assert.IsType<RedirectResult>(result).Url);
    }

    [Fact]
    public async Task A_page_that_is_not_an_onboarding_page_goes_home()
    {
        var otherType = new Mock<IPublishedContentType>();
        otherType.SetupGet(t => t.Alias).Returns(AccountPage.ModelTypeAlias);
        _page.SetupGet(p => p.ContentType).Returns(otherType.Object);

        var controller = CreateController();
        var result = await controller.StartSignIn(_pageKey, GitHubSignInController.SignUpIntent, privacyConsent: true);

        Assert.Equal("/", Assert.IsType<RedirectResult>(result).Url);
        Assert.Empty(SetCookie(controller));
    }

    [Fact]
    public async Task Without_github_configured_it_explains_instead_of_failing()
    {
        _schemes.Setup(s => s.GetSchemeAsync(GitHubExternalLoginProviderOptions.SchemeName)).ReturnsAsync((AuthenticationScheme?)null);

        var result = await CreateController().StartSignIn(_pageKey, GitHubSignInController.SignUpIntent, privacyConsent: true);

        Assert.Equal("/onboarding/?signup=unavailable#create-profile", Assert.IsType<RedirectResult>(result).Url);
    }

    [Fact]
    public void The_endpoint_is_an_anonymous_antiforgery_protected_post()
    {
        var action = typeof(GitHubSignInController).GetMethod(nameof(GitHubSignInController.StartSignIn))!;

        Assert.Equal(GitHubSignInController.Route, action.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.NotNull(action.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        Assert.NotNull(action.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Null(action.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>());
    }

    private sealed class DummyHandler : IAuthenticationHandler
    {
        public Task InitializeAsync(AuthenticationScheme scheme, HttpContext context) => Task.CompletedTask;
        public Task<AuthenticateResult> AuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(AuthenticationProperties? properties) => Task.CompletedTask;
    }
}
