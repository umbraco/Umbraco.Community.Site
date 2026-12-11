using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Moq;
using UmbracoCommunity.Web.Features.OpenBadges.Configuration;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using UmbracoCommunity.Web.Features.OpenBadges.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.OpenBadges;

public class MvpBadgeServiceTests
{
    private const string Handle = "octocat";
    private const string Email = "octocat@example.com";
    private const string ProfileUrl = "https://community.example/profile/octocat";
    private static readonly Uri BaseUri = OpenBadgesTestData.BaseUri;

    private readonly Mock<IMvpBadgeEligibility> _eligibility = new();
    private DateTimeOffset _now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
    private readonly Mock<IOpenBadgeRecipientResolver> _recipients = new();

    public MvpBadgeServiceTests()
    {
        _eligibility.Setup(e => e.GetStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(MvpStatus.None);
        _recipients.Setup(r => r.GetProfileUrl(BaseUri, Handle)).Returns(ProfileUrl);
    }

    [Fact]
    public async Task An_mvp_can_download_a_badge_for_every_mvp_year_newest_first()
    {
        GivenStatus(Handle, new MvpStatus([2024, 2026, 2011], IsCurrent: true));

        Assert.Equal(new[] { 2026, 2024, 2011 }, (await Service().GetDownloadableYearsAsync(Handle, Email)));
    }

    [Fact]
    public async Task A_past_mvp_can_download_their_past_badges()
    {
        GivenStatus(Handle, new MvpStatus([2025, 2019], IsCurrent: false));
        var service = Service();

        Assert.Equal(new[] { 2025, 2019 }, (await service.GetDownloadableYearsAsync(Handle, Email)));
        Assert.NotNull((await service.BakeAsync(BaseUri, Handle, Email, 2019)));
    }

    [Fact]
    public async Task A_past_years_badge_resolves_and_never_expires()
    {
        GivenStatus(Handle, new MvpStatus([2019], IsCurrent: false));

        var assertion = await Service().GetAssertionAsync(BaseUri, Id(Handle, 2019));

        Assert.NotNull(assertion);
        Assert.False(assertion!.ContainsKey("expires"), "an MVP year stays true, and Sessionize hides expired badges");
        Assert.Equal("https://community.example/badges/mvp/2019.json", assertion["badge"]!.GetValue<string>());
    }

    [Fact]
    public async Task No_badge_is_offered_before_the_first_mvp_year()
    {
        GivenStatus(Handle, new MvpStatus([2026, 1999], IsCurrent: true));

        Assert.Equal(new[] { 2026 }, await Service().GetDownloadableYearsAsync(Handle, Email));
    }

    [Fact]
    public async Task The_assertion_of_an_mvp_resolves()
    {
        GivenStatus(Handle, new MvpStatus([2026], IsCurrent: true));
        var id = Id(Handle, 2026);

        var assertion = await Service().GetAssertionAsync(BaseUri, id);

        Assert.NotNull(assertion);
        Assert.Equal($"https://community.example/badges/assertions/{id}.json", assertion!["id"]!.GetValue<string>());
        Assert.Equal("email", assertion["recipient"]!["type"]!.GetValue<string>());
        Assert.Equal(Recipient(Handle, 2026).Identity, assertion["recipient"]!["identity"]!.GetValue<string>());
        Assert.Equal(Recipient(Handle, 2026).Salt, assertion["recipient"]!["salt"]!.GetValue<string>());
        Assert.Equal(ProfileUrl, assertion["evidence"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_assertion_of_someone_who_was_not_an_mvp_that_year_does_not_resolve()
    {
        GivenStatus(Handle, new MvpStatus([2025], IsCurrent: false));
        var id = Id(Handle, 2026);

        Assert.Null((await Service().GetAssertionAsync(BaseUri, id)));
    }

    [Fact]
    public async Task The_assertion_of_a_non_mvp_does_not_resolve()
    {
        var id = Id("someone", 2026);

        Assert.Null((await Service().GetAssertionAsync(BaseUri, id)));
    }

    [Fact]
    public async Task A_made_up_id_does_not_resolve_and_does_not_look_anyone_up()
    {
        Assert.Null((await Service().GetAssertionAsync(BaseUri, "b2N0b2NhdDoyMDI2AAAAAAAAAAAAAAAAAAAAAA")));

        _eligibility.Verify(e => e.GetStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Without_a_profile_page_the_badge_is_still_issued_without_evidence()
    {
        GivenStatus(Handle, new MvpStatus([2026], IsCurrent: true));
        _recipients.Setup(r => r.GetProfileUrl(BaseUri, Handle)).Returns((string?)null);
        var service = Service();

        var assertion = await service.GetAssertionAsync(BaseUri, Id(Handle, 2026));
        Assert.NotNull(assertion);
        Assert.False(assertion!.ContainsKey("evidence"));
        Assert.NotNull((await service.BakeAsync(BaseUri, Handle, Email, 2026)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Without_an_email_no_badge_is_offered(string? email)
    {
        GivenStatus(Handle, new MvpStatus([2026], IsCurrent: true));
        var service = Service();

        Assert.Empty((await service.GetDownloadableYearsAsync(Handle, email)));
        Assert.Null((await service.BakeAsync(BaseUri, Handle, email, 2026)));
    }

    [Fact]
    public async Task The_baked_badge_is_issued_to_the_members_hashed_email()
    {
        GivenStatus(Handle, new MvpStatus([2026], IsCurrent: true));

        var baked = await Service().BakeAsync(BaseUri, Handle, "OctoCat@Example.com", 2026);

        var recipient = JsonNode.Parse(BakedText(baked!))!["recipient"]!.AsObject();
        Assert.True(recipient["hashed"]!.GetValue<bool>());
        Assert.Equal(Recipient(Handle, 2026).Identity, recipient["identity"]!.GetValue<string>());
        Assert.DoesNotContain("octocat@example.com", BakedText(baked!)); // the address itself is never baked in
    }

    [Fact]
    public async Task An_always_eligible_email_gets_the_current_years_badge_without_being_an_mvp()
    {
        _eligibility.Setup(e => e.GetCurrentMvpYear()).Returns(2026);
        var service = Service(AlwaysEligible(" Staff@Example.com "));
        GivenStatus("staffer", new MvpStatus([2019], IsCurrent: false));

        Assert.Equal(new[] { 2026, 2019 }, (await service.GetDownloadableYearsAsync("staffer", "staff@example.com")));
        var baked = await service.BakeAsync(BaseUri, "staffer", "STAFF@example.com", 2026);

        Assert.NotNull(baked);
        var id = JsonNode.Parse(BakedText(baked!))!["id"]!.GetValue<string>();
        var token = id["https://community.example/badges/assertions/".Length..^".json".Length];
        Assert.NotNull((await service.GetAssertionAsync(BaseUri, token)));
    }

    [Fact]
    public async Task The_exception_does_not_extend_to_other_emails()
    {
        _eligibility.Setup(e => e.GetCurrentMvpYear()).Returns(2026);
        var service = Service(AlwaysEligible("staff@example.com"));

        Assert.Empty((await service.GetDownloadableYearsAsync("staffer", "someone-else@example.com")));
        Assert.Null((await service.GetAssertionAsync(BaseUri, Id("staffer", 2026))));

        Assert.Equal(new[] { 2026 }, await service.GetDownloadableYearsAsync("staffer", "staff@example.com")); // the calendar is in the 2026 MVP year
    }

    [Fact]
    public async Task The_download_bakes_the_same_assertion_the_hosted_url_serves()
    {
        GivenStatus(Handle, new MvpStatus([2026], IsCurrent: true));
        var service = Service();

        var baked = await service.BakeAsync(BaseUri, Handle, Email, 2026);

        Assert.NotNull(baked);
        var bakedAssertion = JsonNode.Parse(BakedText(baked!))!.AsObject();
        var id = bakedAssertion["id"]!.GetValue<string>();
        var token = id["https://community.example/badges/assertions/".Length..^".json".Length];
        var hosted = await service.GetAssertionAsync(BaseUri, token);
        Assert.True(JsonNode.DeepEquals(bakedAssertion, hosted));
    }

    [Fact]
    public async Task The_download_can_bake_just_the_assertion_url()
    {
        GivenStatus(Handle, new MvpStatus([2026], IsCurrent: true));

        var baked = await Service(new OpenBadgesOptions { SigningKey = OpenBadgesTestData.SigningKey, BakeAssertionUrl = true })
            .BakeAsync(BaseUri, Handle, Email, 2026);

        Assert.StartsWith("https://community.example/badges/assertions/", BakedText(baked!));
        Assert.EndsWith(".json", BakedText(baked!));
    }

    [Fact]
    public async Task Only_the_members_own_mvp_years_can_be_downloaded()
    {
        GivenStatus(Handle, new MvpStatus([2026, 2019], IsCurrent: true));

        Assert.Null((await Service().BakeAsync(BaseUri, Handle, Email, 2025)));
    }

    [Fact]
    public async Task Without_a_signing_key_everything_is_off()
    {
        GivenStatus(Handle, new MvpStatus([2026], IsCurrent: true));
        var service = Service(new OpenBadgesOptions());

        Assert.False(service.IsEnabled);
        Assert.Null(service.GetIssuer(BaseUri));
        Assert.Null(service.GetBadgeClass(BaseUri, 2026));
        Assert.Null(service.GetImage(2026));
        Assert.Empty((await service.GetDownloadableYearsAsync(Handle, Email)));
    }

    [Theory]
    [InlineData(2006, false)]
    [InlineData(2007, true)]
    [InlineData(2026, true)]
    [InlineData(2027, false)]
    public void Badges_are_issued_from_the_first_mvp_year_to_the_current_one(int year, bool issued) =>
        Assert.Equal(issued, Service().IsIssuable(year));

    [Fact]
    public void A_new_mvp_year_is_issued_from_1_june_even_before_the_mvp_list_has_it()
    {
        _eligibility.Setup(e => e.GetCurrentMvpYear()).Returns(2026);

        _now = new DateTimeOffset(2027, 5, 31, 23, 0, 0, TimeSpan.Zero);
        Assert.False(Service().IsIssuable(2027));

        _now = new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(2027, Service().GetCurrentMvpYear());
        Assert.True(Service().IsIssuable(2027));
    }

    [Fact]
    public void Badge_classes_exist_only_for_issued_years()
    {
        var service = Service();

        Assert.NotNull(service.GetBadgeClass(BaseUri, 2026));
        Assert.Null(service.GetBadgeClass(BaseUri, 1999));
        Assert.Null(service.GetImage(1999));
    }

    private static OpenBadgesOptions AlwaysEligible(params string[] emails) =>
        new() { SigningKey = OpenBadgesTestData.SigningKey, AlwaysEligibleEmails = emails };

    private static OpenBadgeRecipient Recipient(string handle, int year)
    {
        var salt = OpenBadgesTestData.Tokens().Salt(handle, year);
        return OpenBadgeRecipient.ForEmail(Email, salt);
    }

    private static string Id(string handle, int year)
    {
        var tokens = OpenBadgesTestData.Tokens();
        return tokens.Create(handle, year, OpenBadgeRecipient.HashEmail(Email, tokens.Salt(handle, year)));
    }

    private void GivenStatus(string handle, MvpStatus status) =>
        _eligibility.Setup(e => e.GetStatusAsync(handle, It.IsAny<CancellationToken>())).ReturnsAsync(status);

    private MvpBadgeService Service(OpenBadgesOptions? options = null)
    {
        options ??= OpenBadgesTestData.Options();
        return new MvpBadgeService(
            OpenBadgesTestData.Tokens(options.SigningKey),
            new MvpBadgeArtwork(Options.Create(options)),
            _eligibility.Object,
            _recipients.Object,
            new FixedTime(_now),
            Options.Create(options));
    }

    private static string BakedText(byte[] png)
    {
        var chunk = PngBadgeBaker.ReadChunks(png).Single(c => c.Type == "iTXt");
        var data = png.AsSpan(chunk.DataOffset, chunk.Length);
        return Encoding.UTF8.GetString(data[("openbadges".Length + 5)..]);
    }
}
