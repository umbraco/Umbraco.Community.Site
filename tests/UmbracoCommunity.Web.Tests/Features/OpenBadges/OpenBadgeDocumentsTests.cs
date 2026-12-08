using System.Text.Json.Nodes;
using UmbracoCommunity.Web.Features.OpenBadges.Configuration;
using UmbracoCommunity.Web.Features.OpenBadges.Controllers;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.OpenBadges;

public class OpenBadgeDocumentsTests
{
    private static readonly Uri BaseUri = OpenBadgesTestData.BaseUri;
    private const string ProfileUrl = "https://community.example/profile/octocat";

    /// <summary>Sessionize's own example: <c>support@sessionize.com</c> with the salt <c>abc123</c>.</summary>
    private const string SessionizeExampleIdentity = "sha256$f15790e1153887b8387a10d8b4f84897a82da00247ea23fb6c6b47056c3f7d2f";

    [Fact]
    public void The_issuer_has_the_required_properties()
    {
        var issuer = OpenBadgeDocuments.Issuer(BaseUri, new OpenBadgesOptions());

        Assert.Equal("https://w3id.org/openbadges/v2", Text(issuer, "@context"));
        Assert.Equal("Issuer", Text(issuer, "type"));
        Assert.Equal("https://community.example/badges/issuer.json", Text(issuer, "id"));
        Assert.Equal("Umbraco Community", Text(issuer, "name"));
        Assert.Equal("https://community.example/", Text(issuer, "url"));
        Assert.False(issuer.ContainsKey("email"), "no address is configured, so none is made up");
    }

    [Fact]
    public void The_issuer_uses_the_configured_url_and_email()
    {
        var issuer = OpenBadgeDocuments.Issuer(BaseUri, new OpenBadgesOptions { IssuerUrl = "https://umbraco.example", IssuerEmail = "badges@umbraco.example" });

        Assert.Equal("https://umbraco.example", Text(issuer, "url"));
        Assert.Equal("badges@umbraco.example", Text(issuer, "email"));
    }

    [Fact]
    public void The_badge_class_has_the_required_properties()
    {
        var badge = OpenBadgeDocuments.MvpBadgeClass(BaseUri, 2026, new OpenBadgesOptions());

        Assert.Equal("https://w3id.org/openbadges/v2", Text(badge, "@context"));
        Assert.Equal("BadgeClass", Text(badge, "type"));
        Assert.Equal("https://community.example/badges/mvp/2026.json", Text(badge, "id"));
        Assert.Equal("Umbraco MVP 2026", Text(badge, "name"));
        Assert.False(string.IsNullOrWhiteSpace(Text(badge, "description")));
        Assert.Equal("https://community.example/badges/mvp/2026.png", Text(badge, "image"));
        Assert.False(string.IsNullOrWhiteSpace(Text(badge["criteria"]!.AsObject(), "narrative")));
        Assert.Equal("https://community.example/badges/issuer.json", Text(badge, "issuer"));
    }

    [Fact]
    public void The_assertion_is_hosted_and_issued_to_a_hashed_email()
    {
        var assertion = OpenBadgeDocuments.MvpAssertion(BaseUri, "abc", 2026, OpenBadgeRecipient.ForEmail("support@sessionize.com", "abc123"), ProfileUrl, new OpenBadgesOptions());

        Assert.Equal("https://w3id.org/openbadges/v2", Text(assertion, "@context"));
        Assert.Equal("Assertion", Text(assertion, "type"));
        Assert.Equal("https://community.example/badges/assertions/abc.json", Text(assertion, "id"));
        Assert.Equal("https://community.example/badges/mvp/2026.json", Text(assertion, "badge"));

        var recipient = assertion["recipient"]!.AsObject();
        Assert.Equal("email", Text(recipient, "type"));
        Assert.True(recipient["hashed"]!.GetValue<bool>());
        Assert.Equal("abc123", Text(recipient, "salt"));
        Assert.Equal(SessionizeExampleIdentity, Text(recipient, "identity"));

        Assert.Equal(ProfileUrl, Text(assertion, "evidence"));
        Assert.Equal("HostedBadge", Text(assertion["verification"]!.AsObject(), "type"));
        Assert.Equal("2026-06-01T00:00:00Z", Text(assertion, "issuedOn"));
        Assert.False(assertion.ContainsKey("expires"));
    }

    [Theory]
    [InlineData("support@sessionize.com")]
    [InlineData("  Support@Sessionize.COM ")]
    public void The_email_hash_matches_sessionizes_example_whatever_the_case(string email) =>
        Assert.Equal(SessionizeExampleIdentity, OpenBadgeRecipient.ForEmail(email, "abc123").Identity);

    [Fact]
    public void Without_a_profile_page_the_assertion_has_no_evidence()
    {
        var assertion = OpenBadgeDocuments.MvpAssertion(BaseUri, "abc", 2026, OpenBadgeRecipient.ForEmail("support@sessionize.com", "abc123"), null, new OpenBadgesOptions());

        Assert.False(assertion.ContainsKey("evidence"));
    }

    [Fact]
    public void The_assertion_id_shares_the_issuer_origin_so_hosted_verification_passes()
    {
        var assertion = OpenBadgeDocuments.MvpAssertion(BaseUri, "abc", 2026, OpenBadgeRecipient.ForEmail("support@sessionize.com", "abc123"), ProfileUrl, new OpenBadgesOptions());
        var issuer = OpenBadgeDocuments.Issuer(BaseUri, new OpenBadgesOptions());

        Assert.Equal(new Uri(Text(issuer, "id")!).GetLeftPart(UriPartial.Authority),
            new Uri(Text(assertion, "id")!).GetLeftPart(UriPartial.Authority));
    }

    [Theory]
    [InlineData(null, "application/ld+json")]
    [InlineData("*/*", "application/ld+json")]
    [InlineData("application/ld+json", "application/ld+json")]
    [InlineData("application/ld+json, application/json;q=0.9", "application/ld+json")]
    [InlineData("application/json", "application/json")]
    public void Json_ld_is_served_unless_only_plain_json_is_accepted(string? accept, string expected) =>
        Assert.Equal(expected, OpenBadgesController.PreferredJsonContentType(accept));

    private static string? Text(JsonObject json, string property) => json[property]?.GetValue<string>();
}
