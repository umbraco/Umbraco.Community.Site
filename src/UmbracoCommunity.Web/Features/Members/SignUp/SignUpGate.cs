using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Web.Common.Security;

namespace UmbracoCommunity.Web.Features.Members.SignUp;

/// <summary>
/// No member is created without agreeing to the privacy policy: when GitHub sends back someone who has no member yet
/// and there is no valid <see cref="PrivacyConsentCookie"/> (they chose "Already have a profile? Sign in" on the
/// onboarding page), the sign-in stops before Umbraco auto-creates a member, and they go back to the onboarding page
/// to agree and sign up. Existing members always sign in, agreement or not.
/// </summary>
/// <remarks>
/// <para>Two checks:</para>
/// <list type="number">
/// <item><see cref="HandleTicketReceivedAsync"/> runs in the GitHub handler's <c>OnTicketReceived</c> on
/// <c>/signin-github</c>, before the external sign-in cookie is written and before Umbraco's callback runs. A refused
/// sign-in ends there with a redirect, so no member, external login or profile row is created and nothing is left
/// half signed in (a leftover external cookie from an earlier attempt is cleared too).</item>
/// <item><see cref="RequireConsentForNewMembers"/> wraps the auto-link options' <c>OnAutoLinking</c>, which Umbraco
/// calls just before it creates a member: a safety net that refuses the creation if anything ever gets past the first
/// check. Umbraco then shows its own error instead of the friendly message.</item>
/// </list>
/// <para>"Has a member" is decided as Umbraco decides whether to create one: a member linked to this GitHub login, or
/// one with the same email (which Umbraco links instead of creating a new member).</para>
/// </remarks>
public sealed class SignUpGate
{
    /// <summary>Authentication property: path of the onboarding page the sign-in started from.</summary>
    public const string FormPageItem = "umbracoCommunity.formPage";

    /// <summary>Authentication property: the local return URL the visitor came with.</summary>
    public const string ReturnUrlItem = "umbracoCommunity.returnUrl";

    private readonly IMemberManager _memberManager;
    private readonly PrivacyConsentCookie _consentCookie;
    private readonly ILogger<SignUpGate> _logger;

    public SignUpGate(IMemberManager memberManager, PrivacyConsentCookie consentCookie, ILogger<SignUpGate> logger)
    {
        _memberManager = memberManager;
        _consentCookie = consentCookie;
        _logger = logger;
    }

    /// <summary>
    /// True when signing in this GitHub account would create a new member, and the visitor hasn't agreed to the
    /// privacy policy. A failed member lookup lets the sign-in carry on: the <c>OnAutoLinking</c> safety net still
    /// refuses an unagreed creation.
    /// </summary>
    public async Task<bool> RefusesAsync(HttpRequest request, ClaimsPrincipal gitHubPrincipal)
    {
        if (_consentCookie.Read(request) != null)
        {
            return false;
        }

        try
        {
            return !await HasMemberAsync(gitHubPrincipal);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not check whether a GitHub sign-in belongs to an existing member; letting Umbraco decide");
            return false;
        }
    }

    /// <summary>
    /// The GitHub handler's <c>OnTicketReceived</c>: refuses a sign-up without agreement by sending the visitor back to
    /// the onboarding page, which then explains why (<see cref="SignUpErrors.NoProfile"/>). Returns true when refused.
    /// </summary>
    public async Task<bool> HandleTicketReceivedAsync(TicketReceivedContext context)
    {
        if (context.Principal is not { } principal || !await RefusesAsync(context.Request, principal))
        {
            return false;
        }

        _logger.LogInformation("Refused a GitHub sign-in with no member and no agreement to the privacy policy; sent back to sign up");

        try
        {
            // Only a leftover from an earlier attempt: this sign-in stops before writing one.
            await context.HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not clear the external sign-in cookie");
        }

        context.Response.Redirect(RefusedRedirectUrl(context.Properties));
        context.HandleResponse();
        return true;
    }

    /// <summary>
    /// Where a refused sign-up goes: the onboarding page it started from (else the page Umbraco's callback would have
    /// used, else the home page), keeping the return URL.
    /// </summary>
    public static string RefusedRedirectUrl(AuthenticationProperties? properties)
    {
        string? formPage = null;
        string? returnUrl = null;
        properties?.Items.TryGetValue(FormPageItem, out formPage);
        properties?.Items.TryGetValue(ReturnUrlItem, out returnUrl);

        formPage = SignInLinks.LocalReturnUrl(formPage)
            ?? (properties?.RedirectUri is { } redirectUri ? SignInLinks.LocalReturnUrl(SignInLinks.PathOf(redirectUri)) : null)
            ?? "/";

        return SignInLinks.BackToOnboarding(formPage, returnUrl, SignUpErrors.NoProfile);
    }

    /// <summary>
    /// Makes Umbraco's auto-linking refuse to create a member while <paramref name="hasConsent"/> is false, then runs the
    /// options' own <c>OnAutoLinking</c>. Linking a GitHub login to an existing member (found by email) is not affected.
    /// </summary>
    public static void RequireConsentForNewMembers(MemberExternalLoginProviderOptions options, Func<bool> hasConsent)
    {
        if (options.AutoLinkOptions is not { } autoLinkOptions)
        {
            return;
        }

        var onAutoLinking = autoLinkOptions.OnAutoLinking;
        autoLinkOptions.OnAutoLinking = (member, loginInfo) =>
        {
            // HasIdentity is false for the member Umbraco is about to create.
            if (!member.HasIdentity && !hasConsent())
            {
                throw new SignUpWithoutConsentException();
            }

            onAutoLinking?.Invoke(member, loginInfo);
        };
    }

    private async Task<bool> HasMemberAsync(ClaimsPrincipal principal)
    {
        var providerKey = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrEmpty(providerKey)
            && await _memberManager.FindByLoginAsync(GitHubExternalLoginProviderOptions.SchemeName, providerKey) != null)
        {
            return true;
        }

        var email = principal.FindFirstValue(ClaimTypes.Email);
        return !string.IsNullOrWhiteSpace(email) && await _memberManager.FindByEmailAsync(email) != null;
    }
}

/// <summary>Thrown from <c>OnAutoLinking</c> to stop Umbraco creating a member who hasn't agreed to the privacy policy.</summary>
public sealed class SignUpWithoutConsentException()
    : InvalidOperationException("Agree to the privacy policy on the onboarding page to create a profile.");
