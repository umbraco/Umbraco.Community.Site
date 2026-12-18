using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Web.Common.Controllers;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Members.SignUp;
using UmbracoCommunity.Web.Models.Pages;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Controllers.Render;

public class OnboardingPageController : RenderController
{
    private readonly IMemberManager _memberManager;
    private readonly IPublishedUrlProvider _publishedUrlProvider;

    public OnboardingPageController(
        ILogger<OnboardingPageController> logger,
        ICompositeViewEngine compositeViewEngine,
        IUmbracoContextAccessor umbracoContextAccessor,
        IMemberManager memberManager,
        IPublishedUrlProvider publishedUrlProvider)
        : base(logger, compositeViewEngine, umbracoContextAccessor)
    {
        _memberManager = memberManager;
        _publishedUrlProvider = publishedUrlProvider;
    }

    [NonAction]
    public sealed override IActionResult Index() => throw new NotImplementedException();

    public IActionResult Index(CancellationToken cancellationToken)
    {
        var currentPage = CurrentPage ?? throw new InvalidOperationException($"Cannot build view model as {nameof(CurrentPage)} is null.");

        var pageUrl = currentPage.Url(_publishedUrlProvider);
        var returnUrl = SignInLinks.LocalReturnUrl(Request.Query[SignInLinks.ReturnUrlParameter]);
        if (returnUrl != null && SignInLinks.IsSamePage(returnUrl, pageUrl))
        {
            returnUrl = null;
        }

        // Members are onboarded automatically (see OnboardingRedirectMiddleware), so a signed-in member has nothing
        // to do here: send them on to where they were going, or to their account page.
        if (_memberManager.IsLoggedIn())
        {
            if (returnUrl != null)
            {
                return LocalRedirect(returnUrl);
            }

            if (currentPage.GetSingletonPage<AccountPage>()?.Url(_publishedUrlProvider) is { Length: > 0 } accountUrl)
            {
                return Redirect(accountUrl);
            }
        }

        // Anonymous visitors: the header's "Sign in", a profile's "claim this profile" and devrel-shared "get your
        // profile" links all land here. The view offers "Create your profile" and "Already have a profile?".
        var viewModel = new OnboardingPageViewModel(currentPage)
        {
            PrivacyPolicyUrl = PrivacyPolicyUrl(currentPage.Root().Url(_publishedUrlProvider)),
            ReturnUrl = returnUrl,
            SignUpError = SignUpError(Request.Query[SignInLinks.SignUpParameter]),
        };

        return CurrentTemplate(viewModel);
    }

    /// <summary>A known <see cref="SignUpErrors"/> value, or null.</summary>
    internal static string? SignUpError(string? value) =>
        value is SignUpErrors.ConsentRequired or SignUpErrors.NoProfile or SignUpErrors.Unavailable or SignUpErrors.Blocked
            ? value
            : null;

    /// <summary>The privacy policy lives at <c>privacy-policy/</c> under the tenant's root.</summary>
    public static string PrivacyPolicyUrl(string? rootUrl)
    {
        var root = string.IsNullOrEmpty(rootUrl) || rootUrl == "#" ? "/" : rootUrl;
        return root.TrimEnd('/') + "/privacy-policy/";
    }
}
