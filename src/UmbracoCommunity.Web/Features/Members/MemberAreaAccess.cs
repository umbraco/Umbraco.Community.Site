using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Blocking;

namespace UmbracoCommunity.Web.Features.Members;

/// <summary>
/// Whether the signed-in member may use the member area: the account page and every profile API that changes or
/// builds their profile. Anyone can still sign up and sign in through the onboarding page; this decides what they can
/// do afterwards. Open when the tenant's Settings node has <c>enableMemberSignIn</c> switched on, otherwise only for
/// members of the <see cref="ProfileAccessService.EarlyAccessGroupName"/> group (which <see cref="EarlyAccessLoginHandler"/>
/// fills at sign-in, before the first page is shown).
/// </summary>
/// <remarks>
/// The profile APIs aren't tied to a tenant, so for them the area counts as open when any tenant has sign-in on. Any
/// failure resolves to closed. Scoped, so the answer is worked out once per request.
/// </remarks>
public sealed class MemberAreaAccess
{
    private readonly IMemberManager _memberManager;
    private readonly IPublishedContentQuery _publishedContentQuery;
    private readonly ILogger<MemberAreaAccess> _logger;
    private bool? _isInEarlyAccess;

    public MemberAreaAccess(IMemberManager memberManager, IPublishedContentQuery publishedContentQuery, ILogger<MemberAreaAccess> logger)
    {
        _memberManager = memberManager;
        _publishedContentQuery = publishedContentQuery;
        _logger = logger;
    }

    /// <summary>The pure decision: sign-in is switched on, or the member is in early access.</summary>
    public static bool IsOpen(bool signInEnabled, bool isInEarlyAccess) => signInEnabled || isInEarlyAccess;

    /// <summary>Open for the signed-in member on <paramref name="page"/>'s tenant.</summary>
    public Task<bool> IsOpenAsync(IPublishedContent page) =>
        IsOpenAsync(() => page.GetSiteSettings()?.EnableMemberSignIn ?? false);

    /// <summary>Open for the signed-in member on any tenant (for requests that have no page, such as the profile APIs).</summary>
    public Task<bool> IsOpenOnAnyTenantAsync() =>
        IsOpenAsync(AnyTenantHasSignInEnabled);

    /// <summary>
    /// Open for the member with GitHub handle <paramref name="handle"/> (not necessarily the one signed in) on any tenant.
    /// Used to treat a closed member's profile as not there at all, so its page is a 404 like one never set up.
    /// </summary>
    public async Task<bool> IsOpenForMemberAsync(string handle)
    {
        try
        {
            if (AnyTenantHasSignInEnabled())
            {
                return true;
            }

            var member = await _memberManager.FindByNameAsync(handle);
            var roles = member == null ? [] : await _memberManager.GetRolesAsync(member);
            return IsOpen(signInEnabled: false, roles.Contains(ProfileAccessService.EarlyAccessGroupName, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not work out whether the member area is open for a member; treating it as closed");
            return false;
        }
    }

    private bool AnyTenantHasSignInEnabled() =>
        _publishedContentQuery.ContentAtRoot().Any(root => root.GetSiteSettings()?.EnableMemberSignIn == true);

    private async Task<bool> IsOpenAsync(Func<bool> signInEnabled)
    {
        try
        {
            return signInEnabled() || IsOpen(signInEnabled: false, await IsInEarlyAccessAsync());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not work out whether the member area is open; treating it as closed");
            return false;
        }
    }

    // Not IMemberManager.IsMemberAuthorizedAsync: it int.Parse()s the identity Id, a GUID for external members.
    private async Task<bool> IsInEarlyAccessAsync()
    {
        if (_isInEarlyAccess is { } known)
        {
            return known;
        }

        var member = await _memberManager.GetCurrentMemberAsync();
        var roles = member == null ? [] : await _memberManager.GetRolesAsync(member);
        _isInEarlyAccess = roles.Contains(ProfileAccessService.EarlyAccessGroupName, StringComparer.OrdinalIgnoreCase);
        return _isInEarlyAccess.Value;
    }
}

/// <summary>
/// Refuses the action with 403 when a signed-in member may not use the member area (see <see cref="MemberAreaAccess"/>),
/// or when a moderator blocked their account (<see cref="IBlockedAccounts"/>), so a blocked member can't show their
/// profile again. Anonymous requests pass through, so each action's own "not signed in" answer is unchanged.
/// </summary>
public sealed class RequireMemberAreaAttribute : TypeFilterAttribute
{
    public RequireMemberAreaAttribute() : base(typeof(RequireMemberAreaFilter))
    {
    }

    private sealed class RequireMemberAreaFilter : IAsyncActionFilter
    {
        private readonly IMemberManager _memberManager;
        private readonly MemberAreaAccess _access;
        private readonly IBlockedAccounts _blockedAccounts;

        public RequireMemberAreaFilter(IMemberManager memberManager, MemberAreaAccess access, IBlockedAccounts blockedAccounts)
        {
            _memberManager = memberManager;
            _access = access;
            _blockedAccounts = blockedAccounts;
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (_memberManager.IsLoggedIn()
                && await _memberManager.GetCurrentMemberAsync() is { } member
                && await _blockedAccounts.IsBlockedMemberAsync(member.Key, member.UserName, context.HttpContext.RequestAborted))
            {
                context.Result = new ObjectResult(new ProblemDetails
                {
                    Status = 403,
                    Title = "This account can't use community profiles.",
                })
                { StatusCode = 403 };
                return;
            }

            if (_memberManager.IsLoggedIn() && !await _access.IsOpenOnAnyTenantAsync())
            {
                context.Result = new ObjectResult(new ProblemDetails
                {
                    Status = 403,
                    Title = "Community profiles aren't open yet.",
                })
                { StatusCode = 403 };
                return;
            }

            await next();
        }
    }
}
