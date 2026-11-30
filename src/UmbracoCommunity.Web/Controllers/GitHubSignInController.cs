using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Web.Common.Security;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Members.SignUp;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Controllers;

/// <summary>
/// Starts a GitHub sign-in from the onboarding page's two forms: "Sign up with GitHub", which needs the privacy policy
/// box ticked (checked here, whatever the browser did) and stores the agreement in a <see cref="PrivacyConsentCookie"/>
/// to be recorded after sign-in, and "Already have a profile? Sign in with GitHub", which doesn't.
/// </summary>
/// <remarks>
/// The challenge is the one Umbraco's own <c>UmbExternalLoginController.ExternalLogin</c> makes: GitHub returns to
/// Umbraco's <c>ExternalLoginCallback</c> surface action (through a <c>ufprt</c> query on the onboarding page), which
/// still finds, links or creates the member and redirects to the local return URL. Before that, <see cref="SignUpGate"/>
/// stops a sign-in that would create a member without agreement. The onboarding page is identified by its key (a
/// hidden field), which gives the tenant (for the policy version) and where to send the visitor back to.
/// </remarks>
public class GitHubSignInController : Controller
{
    public const string Route = "/signin/github";

    /// <summary>The <c>intent</c> of the "Sign up with GitHub" form; anything else is a plain sign-in.</summary>
    public const string SignUpIntent = "signup";

    private readonly IUmbracoContextAccessor _umbracoContextAccessor;
    private readonly IPublishedUrlProvider _publishedUrlProvider;
    private readonly IMemberSignInManager _memberSignInManager;
    private readonly IAuthenticationSchemeProvider _schemeProvider;
    private readonly IDataProtectionProvider _dataProtectionProvider;
    private readonly PrivacyConsentCookie _consentCookie;
    private readonly IPrivacyPolicyVersionProvider _policyVersionProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GitHubSignInController> _logger;

    public GitHubSignInController(
        IUmbracoContextAccessor umbracoContextAccessor,
        IPublishedUrlProvider publishedUrlProvider,
        IMemberSignInManager memberSignInManager,
        IAuthenticationSchemeProvider schemeProvider,
        IDataProtectionProvider dataProtectionProvider,
        PrivacyConsentCookie consentCookie,
        IPrivacyPolicyVersionProvider policyVersionProvider,
        TimeProvider timeProvider,
        ILogger<GitHubSignInController> logger)
    {
        _umbracoContextAccessor = umbracoContextAccessor;
        _publishedUrlProvider = publishedUrlProvider;
        _memberSignInManager = memberSignInManager;
        _schemeProvider = schemeProvider;
        _dataProtectionProvider = dataProtectionProvider;
        _consentCookie = consentCookie;
        _policyVersionProvider = policyVersionProvider;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <param name="pageKey">The onboarding page the form is on.</param>
    /// <param name="intent"><see cref="SignUpIntent"/> for "Sign up with GitHub"; otherwise a plain sign-in.</param>
    /// <param name="privacyConsent">The privacy policy box: must be ticked to sign up.</param>
    /// <param name="returnUrl">Where to go after signing in; only a local path is used.</param>
    [HttpPost(Route)]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StartSignIn(
        [FromForm] Guid pageKey,
        [FromForm] string? intent = null,
        [FromForm] bool privacyConsent = false,
        [FromForm] string? returnUrl = null)
    {
        if (FindOnboardingPage(pageKey) is not { } page
            || page.Url(_publishedUrlProvider) is not { Length: > 0 } pageUrl
            || SignInLinks.LocalReturnUrl(SignInLinks.PathOf(pageUrl)) is not { } pagePath)
        {
            return Redirect("/");
        }

        var localReturnUrl = SignInLinks.LocalReturnUrl(returnUrl);

        if (await _schemeProvider.GetSchemeAsync(GitHubExternalLoginProviderOptions.SchemeName) == null)
        {
            _logger.LogWarning("GitHub sign-in was started but isn't configured (GitHub:ClientId / GitHub:ClientSecret)");
            return Redirect(SignInLinks.BackToOnboarding(pagePath, localReturnUrl, SignUpErrors.Unavailable));
        }

        if (string.Equals(intent, SignUpIntent, StringComparison.Ordinal))
        {
            if (!privacyConsent)
            {
                return Redirect(SignInLinks.BackToOnboarding(pagePath, localReturnUrl, SignUpErrors.ConsentRequired));
            }

            var consent = new PrivacyConsent(_timeProvider.GetUtcNow().UtcDateTime, _policyVersionProvider.GetVersion(page));
            _consentCookie.Write(Response, consent);
        }
        else
        {
            // A plain sign-in records nothing, even if an earlier sign-up attempt left an agreement behind.
            _consentCookie.Delete(Response);
        }

        // As UmbExternalLoginController.ExternalLogin: back to its callback, on the page the form was on.
        var callbackUrl = CallbackUrl(pagePath, localReturnUrl ?? pagePath);
        var properties = _memberSignInManager.ConfigureExternalAuthenticationProperties(
            GitHubExternalLoginProviderOptions.SchemeName, callbackUrl);
        properties.Items[SignUpGate.FormPageItem] = pagePath;
        if (localReturnUrl != null)
        {
            properties.Items[SignUpGate.ReturnUrlItem] = localReturnUrl;
        }

        return Challenge(properties, GitHubExternalLoginProviderOptions.SchemeName);
    }

    /// <summary>
    /// The URL GitHub's handler sends the visitor on to: Umbraco's <c>UmbExternalLogin.ExternalLoginCallback</c> surface
    /// action, routed through <paramref name="pagePath"/> (a content page) by an encrypted <c>ufprt</c> query, exactly as
    /// <c>Url.SurfaceAction</c> builds it.
    /// </summary>
    internal string CallbackUrl(string pagePath, string returnUrl) =>
        pagePath.EnsureEndsWith('?') + "ufprt=" + EncryptionHelper.CreateEncryptedRouteString(
            _dataProtectionProvider, "UmbExternalLogin", "ExternalLoginCallback", string.Empty, new { returnUrl });

    private IPublishedContent? FindOnboardingPage(Guid pageKey)
    {
        if (pageKey == Guid.Empty || !_umbracoContextAccessor.TryGetUmbracoContext(out var umbracoContext))
        {
            return null;
        }

        var content = umbracoContext.Content?.GetById(pageKey);
        return content?.ContentType.Alias == OnboardingPage.ModelTypeAlias ? content : null;
    }
}
