using System.Runtime.CompilerServices;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Web.Common.Security;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Members.SignUp;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Members.SignUp;

/// <summary>
/// No member is created without agreeing to the privacy policy: a GitHub sign-in for an account with no member is
/// refused without a valid consent cookie (sent back to sign up, nothing left behind), allowed with one, and existing
/// members always get in.
/// </summary>
public class SignUpGateTests
{
    private const string GitHubUserId = "583231";
    private const string Email = "octocat@example.com";

    private readonly Mock<IMemberManager> _memberManager = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly PrivacyConsentCookie _cookie = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private readonly SignUpGate _gate;

    public SignUpGateTests()
    {
        _gate = new SignUpGate(_memberManager.Object, _cookie, NullLogger<SignUpGate>.Instance);
    }

    private static ClaimsPrincipal GitHubPrincipal(string? email = Email) =>
        new(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.NameIdentifier, GitHubUserId), new Claim(ClaimTypes.Name, "octocat") }
                .Concat(email == null ? [] : [new Claim(ClaimTypes.Email, email)]),
            "GitHub"));

    private HttpContext CreateHttpContext(bool withConsent = false, PrivacyConsentCookie? cookie = null)
    {
        var services = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        if (withConsent)
        {
            var value = (cookie ?? _cookie).Protect(new PrivacyConsent(DateTime.UtcNow, "2026-11-01T00:00:00Z"));
            httpContext.Request.Headers.Cookie = $"{PrivacyConsentCookie.CookieName}={value}";
        }

        return httpContext;
    }

    private void SetUpExistingMemberByLogin() =>
        _memberManager
            .Setup(m => m.FindByLoginAsync(GitHubExternalLoginProviderOptions.SchemeName, GitHubUserId))
            .ReturnsAsync(new MemberIdentityUser(1));

    private void SetUpExistingMemberByEmail() =>
        _memberManager.Setup(m => m.FindByEmailAsync(Email)).ReturnsAsync(new MemberIdentityUser(1));

    [Fact]
    public async Task Refuses_a_new_member_without_a_consent_cookie() =>
        (await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal())).Should().BeTrue();

    [Fact]
    public async Task Allows_a_new_member_with_a_valid_consent_cookie() =>
        (await _gate.RefusesAsync(CreateHttpContext(withConsent: true).Request, GitHubPrincipal())).Should().BeFalse();

    [Fact]
    public async Task Refuses_a_new_member_whose_consent_cookie_is_not_ours()
    {
        var foreignCookie = new PrivacyConsentCookie(new EphemeralDataProtectionProvider(), TimeProvider.System);

        (await _gate.RefusesAsync(CreateHttpContext(withConsent: true, foreignCookie).Request, GitHubPrincipal())).Should().BeTrue();
    }

    [Fact]
    public async Task Allows_an_existing_member_linked_to_this_github_account_without_agreement()
    {
        SetUpExistingMemberByLogin();

        (await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal())).Should().BeFalse();
    }

    [Fact]
    public async Task Allows_an_existing_member_with_the_same_email_without_agreement()
    {
        // Umbraco links the GitHub login to that member rather than creating one.
        SetUpExistingMemberByEmail();

        (await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal())).Should().BeFalse();
    }

    [Fact]
    public async Task A_failed_member_lookup_lets_umbraco_decide()
    {
        _memberManager.Setup(m => m.FindByLoginAsync(It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("db down"));

        (await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal())).Should().BeFalse();
    }

    [Fact]
    public async Task A_refused_sign_in_stops_before_signing_in_and_goes_back_to_sign_up()
    {
        var httpContext = CreateHttpContext();
        var properties = new AuthenticationProperties { RedirectUri = "/onboarding/?ufprt=encrypted" };
        properties.Items[SignUpGate.FormPageItem] = "/onboarding/";
        properties.Items[SignUpGate.ReturnUrlItem] = "/blog/";
        var context = TicketReceived(httpContext, properties);

        var refused = await _gate.HandleTicketReceivedAsync(context);

        refused.Should().BeTrue();
        context.Result!.Handled.Should().BeTrue("the handler must not write the external cookie or carry on to Umbraco's callback");
        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        httpContext.Response.Headers.Location.ToString()
            .Should().Be("/onboarding/?returnUrl=%2Fblog%2F&signup=no-profile#create-profile");
        _authentication.Verify(a => a.SignOutAsync(httpContext, IdentityConstants.ExternalScheme, It.IsAny<AuthenticationProperties?>()), Times.Once);
    }

    [Fact]
    public async Task An_allowed_sign_in_carries_on_untouched()
    {
        SetUpExistingMemberByLogin();
        var httpContext = CreateHttpContext();
        var context = TicketReceived(httpContext, new AuthenticationProperties { RedirectUri = "/onboarding/?ufprt=x" });

        var refused = await _gate.HandleTicketReceivedAsync(context);

        refused.Should().BeFalse();
        context.Result.Should().BeNull();
        httpContext.Response.Headers.Location.ToString().Should().BeEmpty();
    }

    [Theory]
    [InlineData("/onboarding/", "/blog/", "/onboarding/?returnUrl=%2Fblog%2F&signup=no-profile#create-profile")]
    [InlineData(null, null, "/onboarding/?signup=no-profile#create-profile")]
    [InlineData("//evil.example/", "https://evil.example/", "/onboarding/?signup=no-profile#create-profile")]
    public void Refused_sign_ins_go_back_to_a_local_onboarding_page(string? formPage, string? returnUrl, string expected)
    {
        var properties = new AuthenticationProperties { RedirectUri = "/onboarding/?ufprt=encrypted" };
        if (formPage != null) properties.Items[SignUpGate.FormPageItem] = formPage;
        if (returnUrl != null) properties.Items[SignUpGate.ReturnUrlItem] = returnUrl;

        SignUpGate.RefusedRedirectUrl(properties).Should().Be(expected);
    }

    [Fact]
    public void Refused_sign_ins_without_any_page_go_home() =>
        SignUpGate.RefusedRedirectUrl(null).Should().Be("/?signup=no-profile#create-profile");

    [Fact]
    public void Umbraco_auto_linking_refuses_to_create_a_member_without_agreement()
    {
        var options = OptionsWithAutoLinking(out var calls);
        SignUpGate.RequireConsentForNewMembers(options, () => false);
        var newMember = MemberIdentityUser.CreateNew(Email, Email, "communityMember", true, "octocat");

        var act = () => options.AutoLinkOptions!.OnAutoLinking!(newMember, LoginInfo());

        act.Should().Throw<SignUpWithoutConsentException>();
        calls.Value.Should().Be(0);
    }

    [Fact]
    public void Umbraco_auto_linking_creates_a_member_with_agreement()
    {
        var options = OptionsWithAutoLinking(out var calls);
        SignUpGate.RequireConsentForNewMembers(options, () => true);
        var newMember = MemberIdentityUser.CreateNew(Email, Email, "communityMember", true, "octocat");

        options.AutoLinkOptions!.OnAutoLinking!(newMember, LoginInfo());

        calls.Value.Should().Be(1);
    }

    [Fact]
    public void Umbraco_auto_linking_still_links_an_existing_member_without_agreement()
    {
        var options = OptionsWithAutoLinking(out var calls);
        SignUpGate.RequireConsentForNewMembers(options, () => false);
        var existingMember = new MemberIdentityUser(42);
        existingMember.HasIdentity.Should().BeTrue();

        options.AutoLinkOptions!.OnAutoLinking!(existingMember, LoginInfo());

        calls.Value.Should().Be(1);
    }

    [Fact]
    public void The_real_github_options_are_wrapped()
    {
        var options = new MemberExternalLoginProviderOptions();
        GitHubExternalLoginProviderOptions.Configure(options);
        SignUpGate.RequireConsentForNewMembers(options, () => false);

        var act = () => options.AutoLinkOptions!.OnAutoLinking!(
            MemberIdentityUser.CreateNew(Email, Email, "communityMember", true, "octocat"), LoginInfo());

        act.Should().Throw<SignUpWithoutConsentException>();
    }

    private static MemberExternalLoginProviderOptions OptionsWithAutoLinking(out StrongBox<int> calls)
    {
        var counter = new StrongBox<int>(0);
        calls = counter;
        return new MemberExternalLoginProviderOptions
        {
            AutoLinkOptions = new MemberExternalSignInAutoLinkOptions(true)
            {
                OnAutoLinking = (_, _) => counter.Value++,
            },
        };
    }

    private static ExternalLoginInfo LoginInfo() =>
        new(GitHubPrincipal(), GitHubExternalLoginProviderOptions.SchemeName, GitHubUserId, "GitHub");

    private static TicketReceivedContext TicketReceived(HttpContext httpContext, AuthenticationProperties properties) =>
        new(
            httpContext,
            new AuthenticationScheme(GitHubExternalLoginProviderOptions.SchemeName, "GitHub", typeof(OAuthHandler<OAuthOptions>)),
            new OAuthOptions(),
            new AuthenticationTicket(GitHubPrincipal(), properties, GitHubExternalLoginProviderOptions.SchemeName));
}
