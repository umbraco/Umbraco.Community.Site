using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Web.Common.Security;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Blocking;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Middleware;

/// <summary>
/// Onboards a signed-in member automatically the first time they're seen without a completed
/// profile, and sends them straight to their account page. Fires on every request after Umbraco's
/// own auth pipeline has run, regardless of how the member arrived (GitHub callback, a direct
/// profile visit, a shared link) — the same technique as <see cref="BlogFolderRedirectMiddleware"/>.
/// </summary>
/// <remarks>
/// The setup itself (profile row, GitHub name/company/bio as the member's own text, onboarding
/// completed, profile left hidden) is <see cref="ProfileAutoOnboardingService"/>. Once completed,
/// a member costs one profile lookup per page request and is never redirected again. Only page
/// requests are handled, since the account page is resolved from the current content's tenant
/// (<see cref="PublishedContentExtensions.GetSingletonPage{T}"/>); a request already for the account
/// page, or a tenant without one, continues without a redirect. Failures never block the request.
/// <para>
/// A member who may not use the member area yet (<see cref="MemberAreaAccess"/>: sign-in switched off on the tenant and
/// not in Early access) stays signed in but isn't set up or redirected; the account page tells them it isn't open yet.
/// </para>
/// <para>
/// A member whose account a moderator blocked (<see cref="IBlockedAccounts"/>) is signed out on their next page request
/// and sent to the same address again, now signed out. (The profile APIs refuse them through <see cref="RequireMemberAreaAttribute"/>.)
/// </para>
/// </remarks>
public class OnboardingRedirectMiddleware
{
    private static readonly string[] ExcludedPathPrefixes =
    [
        "/umbraco",
        "/media",
        "/api/",
        "/logout",
    ];

    private readonly IUmbracoContextAccessor _umbracoContextAccessor;
    private readonly ILogger<OnboardingRedirectMiddleware> _logger;
    private readonly RequestDelegate _next;

    public OnboardingRedirectMiddleware(
        IUmbracoContextAccessor umbracoContextAccessor,
        ILogger<OnboardingRedirectMiddleware> logger,
        RequestDelegate next)
    {
        _umbracoContextAccessor = umbracoContextAccessor;
        _logger = logger;
        _next = next;
    }

    // IMemberManager/ProfileAutoOnboardingService are scoped services — they must be resolved per
    // request via InvokeAsync parameters (ASP.NET Core's DI convention for middleware),
    // not the constructor, which only ever runs once against the app's root provider.
    public async Task InvokeAsync(
        HttpContext context,
        IMemberManager memberManager,
        MemberAreaAccess memberAreaAccess,
        ProfileAutoOnboardingService autoOnboarding,
        IBlockedAccounts blockedAccounts,
        IMemberSignInManager signInManager)
    {
        if (!ShouldCheck(context) || !memberManager.IsLoggedIn())
        {
            await _next(context);
            return;
        }

        if (await SignOutIfBlockedAsync(context, memberManager, blockedAccounts, signInManager))
        {
            return;
        }

        // The account page is found relative to the requested page's tenant, so only page
        // requests can be onboarded (and redirected); anything else waits for the next page.
        if (!_umbracoContextAccessor.TryGetUmbracoContext(out var umbracoContext)
            || umbracoContext?.PublishedRequest?.PublishedContent is not { } currentContent)
        {
            await _next(context);
            return;
        }

        if (!await memberAreaAccess.IsOpenAsync(currentContent))
        {
            await _next(context);
            return;
        }

        bool onboarded;
        try
        {
            var member = await memberManager.GetCurrentMemberAsync();
            onboarded = member != null
                && await autoOnboarding.EnsureOnboardedAsync(member.Key, member.UserName, member.Name, context.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Automatic onboarding failed; continuing without it");
            onboarded = false;
        }

        if (!onboarded
            || string.Equals(currentContent.ContentType.Alias, AccountPage.ModelTypeAlias, StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var accountPage = currentContent.GetSingletonPage<AccountPage>();
        if (accountPage == null)
        {
            await _next(context);
            return;
        }

        context.Response.Redirect(accountPage.Url(), permanent: false);
    }

    private async Task<bool> SignOutIfBlockedAsync(
        HttpContext context,
        IMemberManager memberManager,
        IBlockedAccounts blockedAccounts,
        IMemberSignInManager signInManager)
    {
        try
        {
            var member = await memberManager.GetCurrentMemberAsync();
            if (member == null || !await blockedAccounts.IsBlockedMemberAsync(member.Key, member.UserName, context.RequestAborted))
            {
                return false;
            }

            await signInManager.SignOutAsync();
            _logger.LogInformation("Signed out a blocked member");
            context.Response.Redirect(UriHelper.BuildRelative(context.Request.PathBase, context.Request.Path, context.Request.QueryString), permanent: false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not check whether the signed-in member is blocked; continuing");
            return false;
        }
    }

    private static bool ShouldCheck(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        return !ExcludedPathPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
