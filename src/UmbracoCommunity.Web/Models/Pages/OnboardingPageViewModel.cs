using Umbraco.Cms.Core.Models.PublishedContent;

namespace UmbracoCommunity.Web.Models.Pages;

/// <summary>
/// The onboarding page as anonymous visitors see it, where every GitHub sign-in starts: "Create your profile" (agree to
/// the privacy policy, then sign up with GitHub) and "Already have a profile? Sign in with GitHub". Signed-in members
/// are sent on to their return URL or account page, so they never get here.
/// </summary>
public class OnboardingPageViewModel(IPublishedContent currentPage) : PageViewModelBase(currentPage)
{
    /// <summary>The tenant's privacy policy page, which visitors must agree to before signing up.</summary>
    public string PrivacyPolicyUrl { get; set; } = "/privacy-policy/";

    /// <summary>Where to send the visitor after signing in: a local path, or null for the default.</summary>
    public string? ReturnUrl { get; init; }

    /// <summary>Why the visitor was sent back here (a <see cref="Features.Members.SignUp.SignUpErrors"/> value), or null.</summary>
    public string? SignUpError { get; init; }
}
