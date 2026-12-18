using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Web.Common.Security;
using UmbracoCommunity.Web.Features.Profiles.Blocking;
using UmbracoCommunity.Web.Features.Profiles.Data;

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
/// <para>Before either, a blocked GitHub account (<see cref="IBlockedAccounts"/>, by GitHub user id or handle) is refused
/// outright, member or not, and sent back with <see cref="SignUpErrors.Blocked"/>. <see cref="RefuseBlockedAccounts"/>
/// adds the same check to Umbraco's <c>OnAutoLinking</c> and <c>OnExternalLogin</c> as a safety net. A failed read of the
/// block list lets the sign-in carry on (fail open), as a failed member lookup does.</para>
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
    private readonly IBlockedAccounts? _blockedAccounts;
    private readonly BlockedAccountStore? _blockedAccountStore;

    public SignUpGate(
        IMemberManager memberManager,
        PrivacyConsentCookie consentCookie,
        ILogger<SignUpGate> logger,
        IBlockedAccounts? blockedAccounts = null,
        BlockedAccountStore? blockedAccountStore = null)
    {
        _memberManager = memberManager;
        _consentCookie = consentCookie;
        _logger = logger;
        _blockedAccounts = blockedAccounts;
        _blockedAccountStore = blockedAccountStore;
    }

    /// <summary>
    /// True when the GitHub account signing in is blocked, by its user id (<see cref="ClaimTypes.NameIdentifier"/>) or
    /// handle (<see cref="ClaimTypes.Name"/>). A handle-only block learns the account's id here, so it still holds after
    /// a rename. Fails open: a failed read is logged and lets the sign-in carry on.
    /// </summary>
    public async Task<bool> IsBlockedAsync(ClaimsPrincipal gitHubPrincipal, CancellationToken cancellationToken = default)
    {
        if (_blockedAccounts == null)
        {
            return false;
        }

        var gitHubUserId = gitHubPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
        var handle = gitHubPrincipal.FindFirstValue(ClaimTypes.Name);
        try
        {
            var blocked = await _blockedAccounts.GetAsync(cancellationToken);
            if (!blocked.Matches(gitHubUserId, handle))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(gitHubUserId) && !string.IsNullOrEmpty(handle) && !blocked.GitHubUserIds.Contains(gitHubUserId)
                && _blockedAccountStore != null && await _blockedAccountStore.AttachGitHubUserIdAsync(handle, gitHubUserId, cancellationToken) > 0)
            {
                _blockedAccounts.Changed();
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not check whether a GitHub sign-in is blocked; letting it carry on");
            return false;
        }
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
        if (context.Principal is not { } principal)
        {
            return false;
        }

        if (await IsBlockedAsync(principal, context.HttpContext.RequestAborted))
        {
            _logger.LogInformation("Refused a GitHub sign-in by a blocked account");
            await RefuseAsync(context, SignUpErrors.Blocked);
            return true;
        }

        if (!await RefusesAsync(context.Request, principal))
        {
            return false;
        }

        _logger.LogInformation("Refused a GitHub sign-in with no member and no agreement to the privacy policy; sent back to sign up");
        await RefuseAsync(context, SignUpErrors.NoProfile);
        return true;
    }

    private async Task RefuseAsync(TicketReceivedContext context, string signUpError)
    {
        try
        {
            // Only a leftover from an earlier attempt: this sign-in stops before writing one.
            await context.HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not clear the external sign-in cookie");
        }

        context.Response.Redirect(RefusedRedirectUrl(context.Properties, signUpError));
        context.HandleResponse();
    }

    /// <summary>
    /// Where a refused sign-up goes: the onboarding page it started from (else the page Umbraco's callback would have
    /// used, else the home page), keeping the return URL, with <paramref name="signUpError"/> saying why.
    /// </summary>
    public static string RefusedRedirectUrl(AuthenticationProperties? properties, string signUpError = SignUpErrors.NoProfile)
    {
        string? formPage = null;
        string? returnUrl = null;
        properties?.Items.TryGetValue(FormPageItem, out formPage);
        properties?.Items.TryGetValue(ReturnUrlItem, out returnUrl);

        formPage = SignInLinks.LocalReturnUrl(formPage)
            ?? (properties?.RedirectUri is { } redirectUri ? SignInLinks.LocalReturnUrl(SignInLinks.PathOf(redirectUri)) : null)
            ?? "/";

        return SignInLinks.BackToOnboarding(formPage, returnUrl, signUpError);
    }

    /// <summary>
    /// Safety net behind <see cref="HandleTicketReceivedAsync"/>: makes Umbraco's auto-linking refuse to create or link a
    /// member, and its <c>OnExternalLogin</c> refuse to sign one in, when the GitHub account is blocked. Uses the cached
    /// block list (reading it once if nothing is cached yet), as these callbacks are synchronous; then runs the options'
    /// own callbacks. Umbraco shows its own error for a refusal here.
    /// </summary>
    public static void RefuseBlockedAccounts(MemberExternalLoginProviderOptions options, IBlockedAccounts blockedAccounts)
    {
        if (options.AutoLinkOptions is not { } autoLinkOptions)
        {
            return;
        }

        var onAutoLinking = autoLinkOptions.OnAutoLinking;
        autoLinkOptions.OnAutoLinking = (member, loginInfo) =>
        {
            if (IsBlocked(blockedAccounts, loginInfo.Principal, loginInfo.ProviderKey))
            {
                throw new BlockedAccountSignInException();
            }

            onAutoLinking?.Invoke(member, loginInfo);
        };

        var onExternalLogin = autoLinkOptions.OnExternalLogin;
        autoLinkOptions.OnExternalLogin = (member, loginInfo) =>
            !IsBlocked(blockedAccounts, loginInfo.Principal, loginInfo.ProviderKey)
            && (onExternalLogin?.Invoke(member, loginInfo) ?? true);
    }

    private static bool IsBlocked(IBlockedAccounts blockedAccounts, ClaimsPrincipal? principal, string? providerKey)
    {
        try
        {
            // ASP.NET Core has no synchronization context, so waiting here can't deadlock; normally the list is cached
            // already, as HandleTicketReceivedAsync read it moments before.
            var set = blockedAccounts.Cached ?? blockedAccounts.GetAsync().GetAwaiter().GetResult();
            return set.Matches(
                providerKey ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier),
                principal?.FindFirstValue(ClaimTypes.Name));
        }
        catch (Exception)
        {
            return false; // Fail open, as everywhere else in sign-in.
        }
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

/// <summary>Thrown from <c>OnAutoLinking</c> to stop Umbraco creating or linking a member for a blocked GitHub account.</summary>
public sealed class BlockedAccountSignInException()
    : InvalidOperationException("This account can't sign in.");

/// <summary>Thrown from <c>OnAutoLinking</c> to stop Umbraco creating a member who hasn't agreed to the privacy policy.</summary>
public sealed class SignUpWithoutConsentException()
    : InvalidOperationException("Agree to the privacy policy on the onboarding page to create a profile.");
