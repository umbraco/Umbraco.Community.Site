using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.Web.Features.Members.SignUp;

/// <summary>
/// Stores a member's agreement to the privacy policy when they sign in with the box ticked ("Sign up with GitHub" on
/// the onboarding page): reads the <see cref="PrivacyConsentCookie"/>, writes the time and policy version to their
/// profile row (creating the row, onboarding in progress, when it doesn't exist yet), and deletes the cookie. A later
/// sign-up overwrites it with the latest agreement; a plain sign-in records nothing.
/// </summary>
/// <remarks>
/// Runs during Umbraco's GitHub callback request. The row is created the way <see cref="ProfileAutoOnboardingService"/>
/// creates it (<see cref="MemberProfileStore.GetOrStartOnboardingAsync"/>), so automatic onboarding then finishes it on
/// the next page request as usual. A missing, tampered or expired cookie is ignored (and deleted). Failures are logged
/// and never block the sign-in.
/// </remarks>
internal sealed class PrivacyConsentLoginHandler : INotificationAsyncHandler<MemberLoginSuccessNotification>
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly PrivacyConsentCookie _consentCookie;
    private readonly IExternalMemberService _externalMemberService;
    private readonly IMemberService _memberService;
    private readonly ILogger<PrivacyConsentLoginHandler> _logger;

    public PrivacyConsentLoginHandler(
        IHttpContextAccessor httpContextAccessor,
        PrivacyConsentCookie consentCookie,
        IExternalMemberService externalMemberService,
        IMemberService memberService,
        ILogger<PrivacyConsentLoginHandler> logger)
    {
        _httpContextAccessor = httpContextAccessor;
        _consentCookie = consentCookie;
        _externalMemberService = externalMemberService;
        _memberService = memberService;
        _logger = logger;
    }

    public async Task HandleAsync(MemberLoginSuccessNotification notification, CancellationToken cancellationToken)
    {
        try
        {
            if (_httpContextAccessor.HttpContext is not { } httpContext
                || !PrivacyConsentCookie.IsPresent(httpContext.Request))
            {
                return;
            }

            var consent = _consentCookie.Read(httpContext.Request);
            _consentCookie.Delete(httpContext.Response);

            if (consent == null)
            {
                _logger.LogInformation("Ignored an invalid or expired privacy policy agreement for member {MemberKey}", notification.MemberKey);
                return;
            }

            if (notification.MemberKey is not { } memberKey)
            {
                return;
            }

            var (handle, name) = await FindMemberAsync(memberKey);
            if (string.IsNullOrWhiteSpace(handle))
            {
                _logger.LogWarning("Could not record the privacy policy agreement of member {MemberKey}: no such member", memberKey);
                return;
            }

            // The store is scoped: resolved from the request (this runs in Umbraco's sign-in callback).
            var store = httpContext.RequestServices.GetRequiredService<MemberProfileStore>();
            await EnsureProfileAsync(store, memberKey, handle, ProfileText.Normalize(name) ?? handle, cancellationToken);
            await store.SetPrivacyPolicyAgreementAsync(memberKey, consent.AcceptedUtc, consent.PolicyVersion, cancellationToken);

            _logger.LogInformation(
                "Recorded the privacy policy agreement (version {Version}) of {Handle} ({MemberKey})",
                consent.PolicyVersion ?? "none", handle, memberKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not record the privacy policy agreement of member {MemberKey}", notification.MemberKey);
        }
    }

    private static async Task EnsureProfileAsync(MemberProfileStore store, Guid memberKey, string handle, string name, CancellationToken cancellationToken)
    {
        try
        {
            await store.GetOrStartOnboardingAsync(memberKey, handle, name, cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another request created the row first (the member key is unique): it's there now.
            await store.GetOrStartOnboardingAsync(memberKey, handle, name, cancellationToken);
        }
    }

    private async Task<(string? Handle, string? Name)> FindMemberAsync(Guid memberKey)
    {
        if (await _externalMemberService.GetByKeyAsync(memberKey) is { } externalMember)
        {
            return (externalMember.UserName, externalMember.Name);
        }

        // A member not converted to an external member yet (see ExternalMemberMigrationService).
        return _memberService.GetById(memberKey) is { } member ? (member.Username, member.Name) : (null, null);
    }
}
