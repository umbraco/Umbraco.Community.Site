using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using UmbracoCommunity.Web.Features.Members.SignUp;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Tests.Features.Profiles;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Members.SignUp;

/// <summary>Recording the privacy policy agreement on the member's profile after a sign-up.</summary>
public class PrivacyConsentLoginHandlerTests : IAsyncLifetime, IDisposable
{
    private const string Handle = "octocat";
    private static readonly PrivacyConsent Consent = new(new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc), "2026-11-01T09:30:00Z");

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly PrivacyConsentCookie _cookie = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private readonly Mock<IExternalMemberService> _externalMembers = new();
    private readonly Mock<IMemberService> _members = new();
    private readonly Guid _memberKey = Guid.NewGuid();
    private DefaultHttpContext _httpContext = null!;

    public PrivacyConsentLoginHandlerTests()
    {
        _store = new MemberProfileStore(_database);
        _externalMembers.Setup(s => s.GetByKeyAsync(_memberKey))
            .ReturnsAsync(new ExternalMemberIdentity { Key = _memberKey, UserName = Handle, Name = "The Octocat" });
    }

    public async Task InitializeAsync()
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _database.Dispose();

    private PrivacyConsentLoginHandler CreateHandler(string? cookieValue, MemberProfileStore? store = null)
    {
        _httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(store ?? _store).BuildServiceProvider(),
        };
        if (cookieValue != null)
        {
            _httpContext.Request.Headers.Cookie = $"{PrivacyConsentCookie.CookieName}={cookieValue}";
        }

        return new PrivacyConsentLoginHandler(
            new HttpContextAccessor { HttpContext = _httpContext },
            _cookie,
            _externalMembers.Object,
            _members.Object,
            NullLogger<PrivacyConsentLoginHandler>.Instance);
    }

    private Task SignInAsync(PrivacyConsentLoginHandler handler) =>
        handler.HandleAsync(new MemberLoginSuccessNotification("127.0.0.1", _memberKey), CancellationToken.None);

    private string SetCookieHeader => _httpContext.Response.Headers.SetCookie.ToString();

    [Fact]
    public async Task Records_the_agreement_of_a_new_member_and_starts_their_profile()
    {
        await SignInAsync(CreateHandler(_cookie.Protect(Consent)));

        var profile = await _store.GetByMemberKeyAsync(_memberKey);
        profile.Should().NotBeNull();
        profile!.PrivacyPolicyAcceptedUtc.Should().Be(Consent.AcceptedUtc);
        profile.PrivacyPolicyVersion.Should().Be(Consent.PolicyVersion);
        profile.GitHubHandle.Should().Be(Handle);
        profile.DisplayName.Should().Be("The Octocat");
        profile.OnboardingStatus.Should().Be(OnboardingStatus.InProgress, "automatic onboarding finishes it on the next page");
        profile.IsProfileVisible.Should().BeFalse();
        SetCookieHeader.Should().StartWith(PrivacyConsentCookie.CookieName + "=;", "the cookie is deleted once used");
    }

    [Fact]
    public async Task Updates_an_existing_members_agreement_to_the_latest()
    {
        await _store.GetOrStartOnboardingAsync(_memberKey, Handle, "The Octocat");
        await _store.SetPrivacyPolicyAgreementAsync(_memberKey, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2024-12-01T00:00:00Z");

        await SignInAsync(CreateHandler(_cookie.Protect(Consent)));

        var profile = await _store.GetByMemberKeyAsync(_memberKey);
        profile!.PrivacyPolicyAcceptedUtc.Should().Be(Consent.AcceptedUtc);
        profile.PrivacyPolicyVersion.Should().Be(Consent.PolicyVersion);
    }

    [Fact]
    public async Task Records_a_content_member_not_converted_yet()
    {
        _externalMembers.Setup(s => s.GetByKeyAsync(_memberKey)).ReturnsAsync((ExternalMemberIdentity?)null);
        _members.Setup(s => s.GetById(_memberKey))
            .Returns(Mock.Of<IMember>(m => m.Username == Handle && m.Name == "Octo" && m.Key == _memberKey));

        await SignInAsync(CreateHandler(_cookie.Protect(Consent)));

        (await _store.GetByMemberKeyAsync(_memberKey))!.PrivacyPolicyAcceptedUtc.Should().Be(Consent.AcceptedUtc);
    }

    [Fact]
    public async Task A_plain_sign_in_records_nothing()
    {
        await SignInAsync(CreateHandler(cookieValue: null));

        (await _store.GetByMemberKeyAsync(_memberKey)).Should().BeNull();
        SetCookieHeader.Should().BeEmpty();
    }

    [Theory]
    [InlineData("tampered")]
    [InlineData("CfDJ8not-really-protected")]
    public async Task Ignores_and_deletes_a_bad_cookie(string value)
    {
        await SignInAsync(CreateHandler(value));

        (await _store.GetByMemberKeyAsync(_memberKey)).Should().BeNull();
        SetCookieHeader.Should().StartWith(PrivacyConsentCookie.CookieName + "=;");
    }

    [Fact]
    public async Task Ignores_an_expired_cookie()
    {
        var expired = new PrivacyConsentCookie(
            new EphemeralDataProtectionProvider(),
            new FixedTimeProvider(DateTimeOffset.UtcNow - PrivacyConsentCookie.Lifetime - TimeSpan.FromMinutes(1)));

        await SignInAsync(CreateHandler(expired.Protect(Consent)));

        (await _store.GetByMemberKeyAsync(_memberKey)).Should().BeNull();
    }

    [Fact]
    public async Task Never_throws_when_the_member_lookup_fails()
    {
        _externalMembers.Setup(s => s.GetByKeyAsync(_memberKey)).ThrowsAsync(new InvalidOperationException("db down"));

        var act = () => SignInAsync(CreateHandler(_cookie.Protect(Consent)));

        await act.Should().NotThrowAsync();
        SetCookieHeader.Should().StartWith(PrivacyConsentCookie.CookieName + "=;");
    }

    [Fact]
    public async Task Never_throws_when_the_database_fails()
    {
        using var broken = new MemberProfilesTestDatabase(); // never migrated: no tables

        var act = () => SignInAsync(CreateHandler(_cookie.Protect(Consent), new MemberProfileStore(broken)));

        await act.Should().NotThrowAsync();
    }
}
