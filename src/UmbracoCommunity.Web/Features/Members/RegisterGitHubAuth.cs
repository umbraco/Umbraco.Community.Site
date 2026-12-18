using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using AspNet.Security.OAuth.GitHub;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Web.Common.Security;
using UmbracoCommunity.Web.Features.Members.SignUp;
using UmbracoCommunity.Web.Features.Profiles.Blocking;

namespace UmbracoCommunity.Web.Features.Members;

public class RegisterGitHubAuth : IComposer
{
    public void Compose(IUmbracoBuilder builder)
    {
        // Used by the onboarding page's sign-in endpoint (GitHubSignInController) even without GitHub configured.
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<PrivacyConsentCookie>();
        builder.Services.AddSingleton<IPrivacyPolicyVersionProvider, PrivacyPolicyVersionProvider>();

        var clientId = builder.Config["GitHub:ClientId"] ?? string.Empty;
        var clientSecret = builder.Config["GitHub:ClientSecret"] ?? string.Empty;

        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
            return;

        builder.AddNotificationAsyncHandler<MemberLoginSuccessNotification, EarlyAccessLoginHandler>();
        builder.AddNotificationAsyncHandler<MemberLoginSuccessNotification, PrivacyConsentLoginHandler>();

        // No member is created without agreeing to the privacy policy (see SignUpGate): the GitHub handler's
        // OnTicketReceived below refuses it with a friendly redirect, and this refuses it in Umbraco's auto-linking too.
        builder.Services.AddScoped<SignUpGate>();
        builder.Services.AddOptions<MemberExternalLoginProviderOptions>(GitHubExternalLoginProviderOptions.SchemeName)
            .PostConfigure<IHttpContextAccessor, PrivacyConsentCookie>((options, httpContextAccessor, consentCookie) =>
                SignUpGate.RequireConsentForNewMembers(
                    options,
                    () => httpContextAccessor.HttpContext is { } httpContext && consentCookie.Read(httpContext.Request) != null))
            // Blocked accounts are refused in OnTicketReceived too (SignUpGate); this is the safety net.
            .PostConfigure<IBlockedAccounts>(SignUpGate.RefuseBlockedAccounts);

        builder.AddMemberExternalLogins(logins =>
        {
            logins.AddMemberLogin(
                auth => auth.AddOAuth<GitHubAuthenticationOptions, GitHubAuthenticationHandler>(
                    GitHubExternalLoginProviderOptions.SchemeName,
                    "GitHub",
                    options =>
                    {
                        options.ClientId = clientId;
                        options.ClientSecret = clientSecret;
                        options.Scope.Add("read:user");
                        options.Scope.Add("user:email");

                        options.Events.OnCreatingTicket = async context =>
                        {
                            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user/emails");
                            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);
                            request.Headers.UserAgent.ParseAdd("UmbracoCommunity/1.0");
                            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

                            var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted);
                            if (!response.IsSuccessStatusCode) return;

                            var json = await response.Content.ReadAsStringAsync(context.HttpContext.RequestAborted);
                            var emails = JsonSerializer.Deserialize<List<GitHubEmail>>(json,
                                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                            var primary = emails?.FirstOrDefault(e => e.Primary && e.Verified);
                            if (primary == null) return;

                            context.Identity?.TryRemoveClaim(context.Identity.FindFirst(ClaimTypes.Email));
                            context.Identity?.AddClaim(new Claim(ClaimTypes.Email, primary.Email));
                        };

                        options.Events.OnTicketReceived = context =>
                            context.HttpContext.RequestServices.GetRequiredService<SignUpGate>().HandleTicketReceivedAsync(context);
                    }),
                GitHubExternalLoginProviderOptions.Configure);
        });
    }

    private sealed record GitHubEmail(string Email, bool Primary, bool Verified);
}
