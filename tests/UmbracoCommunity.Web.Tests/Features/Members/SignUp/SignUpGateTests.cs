using System.Runtime.CompilerServices;
using System.Security.Claims;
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
using UmbracoCommunity.Web.Features.Profiles.Blocking;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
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
        Assert.True(await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal()));

    [Fact]
    public async Task Allows_a_new_member_with_a_valid_consent_cookie() =>
        Assert.False(await _gate.RefusesAsync(CreateHttpContext(withConsent: true).Request, GitHubPrincipal()));

    [Fact]
    public async Task Refuses_a_new_member_whose_consent_cookie_is_not_ours()
    {
        var foreignCookie = new PrivacyConsentCookie(new EphemeralDataProtectionProvider(), TimeProvider.System);

        Assert.True((await _gate.RefusesAsync(CreateHttpContext(withConsent: true, foreignCookie).Request, GitHubPrincipal())));
    }

    [Fact]
    public async Task Allows_an_existing_member_linked_to_this_github_account_without_agreement()
    {
        SetUpExistingMemberByLogin();

        Assert.False((await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal())));
    }

    [Fact]
    public async Task Allows_an_existing_member_with_the_same_email_without_agreement()
    {
        // Umbraco links the GitHub login to that member rather than creating one.
        SetUpExistingMemberByEmail();

        Assert.False((await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal())));
    }

    [Fact]
    public async Task A_failed_member_lookup_lets_umbraco_decide()
    {
        _memberManager.Setup(m => m.FindByLoginAsync(It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("db down"));

        Assert.False((await _gate.RefusesAsync(CreateHttpContext().Request, GitHubPrincipal())));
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

        Assert.True(refused);
        Assert.True(context.Result!.Handled, "the handler must not write the external cookie or carry on to Umbraco's callback");
        Assert.Equal(StatusCodes.Status302Found, httpContext.Response.StatusCode);
        Assert.Equal("/onboarding/?returnUrl=%2Fblog%2F&signup=no-profile#create-profile",
            httpContext.Response.Headers.Location.ToString());
        _authentication.Verify(a => a.SignOutAsync(httpContext, IdentityConstants.ExternalScheme, It.IsAny<AuthenticationProperties?>()), Times.Once);
    }

    [Fact]
    public async Task An_allowed_sign_in_carries_on_untouched()
    {
        SetUpExistingMemberByLogin();
        var httpContext = CreateHttpContext();
        var context = TicketReceived(httpContext, new AuthenticationProperties { RedirectUri = "/onboarding/?ufprt=x" });

        var refused = await _gate.HandleTicketReceivedAsync(context);

        Assert.False(refused);
        Assert.Null(context.Result);
        Assert.Empty(httpContext.Response.Headers.Location.ToString());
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

        Assert.Equal(expected, SignUpGate.RefusedRedirectUrl(properties));
    }

    [Fact]
    public void Refused_sign_ins_without_any_page_go_home() =>
        Assert.Equal("/?signup=no-profile#create-profile", SignUpGate.RefusedRedirectUrl(null));

    [Fact]
    public void Umbraco_auto_linking_refuses_to_create_a_member_without_agreement()
    {
        var options = OptionsWithAutoLinking(out var calls);
        SignUpGate.RequireConsentForNewMembers(options, () => false);
        var newMember = MemberIdentityUser.CreateNew(Email, Email, "communityMember", true, "octocat");

        var act = () => options.AutoLinkOptions!.OnAutoLinking!(newMember, LoginInfo());

        Assert.ThrowsAny<SignUpWithoutConsentException>(act);
        Assert.Equal(0, calls.Value);
    }

    [Fact]
    public void Umbraco_auto_linking_creates_a_member_with_agreement()
    {
        var options = OptionsWithAutoLinking(out var calls);
        SignUpGate.RequireConsentForNewMembers(options, () => true);
        var newMember = MemberIdentityUser.CreateNew(Email, Email, "communityMember", true, "octocat");

        options.AutoLinkOptions!.OnAutoLinking!(newMember, LoginInfo());

        Assert.Equal(1, calls.Value);
    }

    [Fact]
    public void Umbraco_auto_linking_still_links_an_existing_member_without_agreement()
    {
        var options = OptionsWithAutoLinking(out var calls);
        SignUpGate.RequireConsentForNewMembers(options, () => false);
        var existingMember = new MemberIdentityUser(42);
        Assert.True(existingMember.HasIdentity);

        options.AutoLinkOptions!.OnAutoLinking!(existingMember, LoginInfo());

        Assert.Equal(1, calls.Value);
    }

    [Fact]
    public void The_real_github_options_are_wrapped()
    {
        var options = new MemberExternalLoginProviderOptions();
        GitHubExternalLoginProviderOptions.Configure(options);
        SignUpGate.RequireConsentForNewMembers(options, () => false);

        var act = () => options.AutoLinkOptions!.OnAutoLinking!(
            MemberIdentityUser.CreateNew(Email, Email, "communityMember", true, "octocat"), LoginInfo());

        Assert.ThrowsAny<SignUpWithoutConsentException>(act);
    }

    private SignUpGate GateBlocking(params BlockedAccountEntity[] blocks) =>
        new(_memberManager.Object, _cookie, NullLogger<SignUpGate>.Instance, new FakeBlockedAccounts(BlockedAccountSet.From(blocks)));

    [Fact]
    public async Task A_blocked_github_account_is_refused_even_as_an_existing_member()
    {
        SetUpExistingMemberByLogin();
        var gate = GateBlocking(new BlockedAccountEntity { GitHubUserId = GitHubUserId, GitHubHandle = "an-old-handle" });
        var httpContext = CreateHttpContext(withConsent: true);
        var properties = new AuthenticationProperties { RedirectUri = "/onboarding/?ufprt=encrypted" };
        properties.Items[SignUpGate.FormPageItem] = "/onboarding/";
        var context = TicketReceived(httpContext, properties);

        var refused = await gate.HandleTicketReceivedAsync(context);

        Assert.True(refused);
        Assert.True(context.Result!.Handled, "a blocked account must not be signed in or created");
        Assert.Equal("/onboarding/?signup=blocked#create-profile", httpContext.Response.Headers.Location.ToString());
        _memberManager.Verify(m => m.FindByLoginAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task A_blocked_handle_is_refused_without_case()
    {
        var gate = GateBlocking(new BlockedAccountEntity { GitHubHandle = "OctoCat" });

        Assert.True(await gate.IsBlockedAsync(GitHubPrincipal()));
    }

    [Fact]
    public async Task An_account_that_isnt_blocked_carries_on()
    {
        SetUpExistingMemberByLogin();
        var gate = GateBlocking(new BlockedAccountEntity { GitHubUserId = "1", GitHubHandle = "someone-else" });
        var context = TicketReceived(CreateHttpContext(), new AuthenticationProperties { RedirectUri = "/onboarding/?ufprt=x" });

        Assert.False(await gate.HandleTicketReceivedAsync(context));
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task An_unreadable_block_list_lets_the_sign_in_carry_on()
    {
        var gate = new SignUpGate(_memberManager.Object, _cookie, NullLogger<SignUpGate>.Instance, new FakeBlockedAccounts(null));

        Assert.False(await gate.IsBlockedAsync(GitHubPrincipal()));
    }

    [Fact]
    public void Umbracos_own_callbacks_refuse_a_blocked_account_too()
    {
        var options = new MemberExternalLoginProviderOptions();
        GitHubExternalLoginProviderOptions.Configure(options);
        SignUpGate.RefuseBlockedAccounts(options, new FakeBlockedAccounts(BlockedAccountSet.From(
            [new BlockedAccountEntity { GitHubUserId = GitHubUserId, GitHubHandle = "an-old-handle" }])));

        Assert.ThrowsAny<BlockedAccountSignInException>(() => options.AutoLinkOptions!.OnAutoLinking!(
            MemberIdentityUser.CreateNew(Email, Email, "communityMember", true, "octocat"), LoginInfo()));
        Assert.False(options.AutoLinkOptions!.OnExternalLogin!(new MemberIdentityUser(42), LoginInfo()));
    }

    [Fact]
    public void Umbracos_own_callbacks_still_sign_in_an_account_that_isnt_blocked()
    {
        var options = new MemberExternalLoginProviderOptions();
        GitHubExternalLoginProviderOptions.Configure(options);
        SignUpGate.RefuseBlockedAccounts(options, new FakeBlockedAccounts(BlockedAccountSet.Empty));
        var member = new MemberIdentityUser(42);

        Assert.True(options.AutoLinkOptions!.OnExternalLogin!(member, LoginInfo()));
        Assert.Equal("octocat", member.UserName);
    }

    /// <summary>A fixed block list; null makes every read fail.</summary>
    private sealed class FakeBlockedAccounts(BlockedAccountSet? set) : IBlockedAccounts
    {
        public BlockedAccountSet? Cached => set;

        public Task<BlockedAccountSet> GetAsync(CancellationToken cancellationToken = default) =>
            set != null ? Task.FromResult(set) : Task.FromException<BlockedAccountSet>(new InvalidOperationException("db down"));

        public async Task<bool> IsBlockedAsync(string? gitHubUserId, string? handle, CancellationToken cancellationToken = default) =>
            (await GetAsync(cancellationToken)).Matches(gitHubUserId, handle);

        public async Task<bool> IsBlockedMemberAsync(Guid memberKey, string? handle = null, CancellationToken cancellationToken = default) =>
            (await GetAsync(cancellationToken)).Matches(handle: handle, memberKey: memberKey);

        public void Changed()
        {
        }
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
