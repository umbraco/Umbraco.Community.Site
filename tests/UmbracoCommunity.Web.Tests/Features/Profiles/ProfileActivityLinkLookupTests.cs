using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Controllers;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// Filling in the add-activity form from the page behind the link: what is read from a page, what the member gets back
/// (only what was found, cut to the entry limits, the picture as our own copy), and the guards on the server reading an
/// address a member typed (https and public addresses only, a per-member limit on page reads, answers cached per address).
/// </summary>
public class ProfileActivityLinkLookupTests : IDisposable
{
    // Address literals need no DNS lookup, so these tests never touch the network.
    private const string Host = "https://93.184.216.34";
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly InMemoryMediaFileSystem _media = new();
    private readonly SettableTime _time = new(Now);

    public ProfileActivityLinkLookupTests()
    {
        using var context = _database.CreateDbContext();
        context.Database.Migrate();
    }

    public void Dispose() => _database.Dispose();

    /// <summary>A lookup service whose page reads go to <paramref name="respond"/> (every read fails when it is null).</summary>
    internal static ProfileActivityLinkLookupService Create(
        MemberProfilesTestDatabase database,
        InMemoryMediaFileSystem media,
        Func<HttpRequestMessage, HttpResponseMessage>? respond = null,
        TimeProvider? time = null,
        ProfileTimelineImageStoreTests.StubHandler? handler = null)
    {
        handler ??= new ProfileTimelineImageStoreTests.StubHandler(respond ?? (_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var client = new LinkPreviewHttpClient(new HttpClient(handler));
        var caches = new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));
        time ??= TimeProvider.System;
        return new ProfileActivityLinkLookupService(
            new LinkPreviewService(client, NullLogger<LinkPreviewService>.Instance),
            new ProfileTimelineImageStore(media.FileSystem, client, caches, NullLogger<ProfileTimelineImageStore>.Instance),
            new ProfileTimelinePreviewStore(database),
            new ProfileActivityLinkLookupThrottle(time),
            caches,
            time,
            NullLogger<ProfileActivityLinkLookupService>.Instance);
    }

    private (ProfileActivityLinkLookupService Service, ProfileTimelineImageStoreTests.StubHandler Handler) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new ProfileTimelineImageStoreTests.StubHandler(respond);
        return (Create(_database, _media, time: _time, handler: handler), handler);
    }

    private static HttpResponseMessage Html(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private const string FullPage = """
        <html><head>
          <title>Fallback title</title>
          <meta property="og:title" content="Building a package &amp; shipping it" />
          <meta property="og:type" content="article" />
          <meta property="og:description" content="How I built it." />
          <meta property="og:image" content="/cover.png" />
          <meta property="article:published_time" content="2026-10-03T21:30:00-05:00" />
        </head><body>Hi</body></html>
        """;

    // ---- reading a page ----

    [Fact]
    public void A_page_gives_its_title_description_picture_type_and_published_date()
    {
        var preview = LinkPreviewHtmlParser.Parse(FullPage, new Uri(Host + "/post"));

        Assert.Equal("Building a package & shipping it", preview.Title);
        Assert.Equal("How I built it.", preview.Description);
        Assert.Equal(Host + "/cover.png", preview.ImageUrl);
        Assert.Equal("article", preview.PageType);
        // The day as the page writes it, not moved to UTC.
        Assert.Equal(new DateOnly(2026, 10, 3), preview.PublishedDate);
    }

    [Fact]
    public void The_title_falls_back_to_twitter_then_the_title_tag()
    {
        Assert.Equal("Tweet title", LinkPreviewHtmlParser.Parse("""<head><meta name="twitter:title" content="Tweet title"><title>Tag</title></head>""", new Uri(Host))
            .Title);
        Assert.Equal("Tag title", LinkPreviewHtmlParser.Parse("<head><title> Tag title </title></head>", new Uri(Host)).Title);
    }

    [Theory]
    [InlineData("""<head><meta itemprop="datePublished" content="2026-09-01"></head>""")]
    [InlineData("""<head><script type="application/ld+json">{"@type":"BlogPosting","datePublished": "2026-09-01T08:00:00Z"}</script></head>""")]
    [InlineData("""<head></head><body><article><time class="x" datetime="2026-09-01">1 Sep</time></article></body>""")]
    [InlineData("""<head><meta property="og:published_time" content="2026-09-01T00:00:00Z"></head>""")]
    public void The_published_date_is_found_where_pages_put_it(string html)
    {
        Assert.Equal(new DateOnly(2026, 9, 1), LinkPreviewHtmlParser.Parse(html, new Uri(Host)).PublishedDate);
    }

    [Fact]
    public void A_date_that_is_not_a_date_is_ignored()
    {
        Assert.Null(LinkPreviewHtmlParser.Parse("""<head><meta property="article:published_time" content="last tuesday"></head>""", new Uri(Host))
            .PublishedDate);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=1", null, "videos")]
    [InlineData("https://youtu.be/1", null, "videos")]
    [InlineData("https://vimeo.com/1", "article", "videos")]
    [InlineData("https://www.nuget.org/packages/Our.Package", null, "packages")]
    [InlineData("https://marketplace.umbraco.com/package/our.package", null, "packages")]
    [InlineData("https://example.dev/post", "article", "blog")]
    [InlineData("https://example.dev/clip", "video.other", "videos")]
    [InlineData("https://example.dev/", "website", null)]
    [InlineData("https://notyoutube.com/", null, null)]
    public void The_kind_is_guessed_from_the_site_and_page_type(string url, string? pageType, string? kind)
    {
        Assert.Equal(kind, ProfileActivityLinkLookupService.GuessKind(new Uri(url), pageType));
    }

    // ---- looking a link up ----

    [Fact]
    public async Task A_page_fills_in_everything_with_its_picture_copied_to_this_site()
    {
        var (service, _) = Create(request => request.RequestUri!.AbsolutePath == "/cover.png"
            ? ProfileTimelineImageStoreTests.Image(ProfileTimelineImageStoreTests.Png)
            : Html(FullPage));

        var details = await service.LookUpAsync(Guid.NewGuid(), Host + "/post");

        Assert.Equal(ProfileActivityEntry.Blog, details.Kind);
        Assert.Equal("Building a package & shipping it", details.Title);
        Assert.Equal(new DateOnly(2026, 10, 3), details.Date);
        Assert.Equal("How I built it.", details.Description);
        var path = $"{ProfileTimelineImageStore.Folder}/{ProfileTimelineImageStore.FileName(Host + "/cover.png")}.png";
        Assert.Equal("/media/" + path, details.ImageUrl);
        Assert.Contains(path, _media.Files);
        // Kept for the timeline card, so it needs no outside work later.
        Assert.Contains(Host + "/post", await new ProfileTimelinePreviewStore(_database).GetAsync([Host + "/post"]));
    }

    [Fact]
    public async Task Only_what_the_page_offers_is_returned_cut_to_the_entry_limits()
    {
        var longTitle = new string('t', ProfileActivityEntry.MaxTitleLength + 50);
        var (service, _) = Create(_ => Html($"<head><title>{longTitle}</title><meta property=\"article:published_time\" content=\"2027-01-01\"></head>"));

        var details = await service.LookUpAsync(Guid.NewGuid(), Host + "/partial");

        Assert.Equal(ProfileActivityEntry.MaxTitleLength, details.Title!.Length);
        Assert.Null(details.Description);
        Assert.Null(details.ImageUrl);
        Assert.Null(details.Kind);
        // A date in the future isn't one the member could add.
        Assert.Null(details.Date);
    }

    [Fact]
    public async Task A_page_that_cannot_be_read_gives_an_empty_answer()
    {
        var (service, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        Assert.Equal(ActivityLinkDetails.Empty, await service.LookUpAsync(Guid.NewGuid(), Host + "/down"));
    }

    [Fact]
    public async Task A_picture_that_cannot_be_copied_is_left_out()
    {
        var (service, _) = Create(request => request.RequestUri!.AbsolutePath == "/cover.png"
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : Html(FullPage));

        var details = await service.LookUpAsync(Guid.NewGuid(), Host + "/post");

        Assert.NotNull(details.Title);
        Assert.Null(details.ImageUrl);
    }

    [Theory]
    [InlineData("http://93.184.216.34/plain")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://10.0.0.5/inside")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://user:pw@93.184.216.34/")]
    [InlineData("not a link")]
    [InlineData(null)]
    public async Task Addresses_that_are_not_https_or_not_public_are_never_read(string? url)
    {
        var (service, handler) = Create(_ => Html(FullPage));

        Assert.Equal(ActivityLinkDetails.Empty, await service.LookUpAsync(Guid.NewGuid(), url));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Each_member_may_have_only_a_few_pages_read_a_minute()
    {
        var (service, handler) = Create(_ => Html("<head><title>T</title></head>"));
        var member = Guid.NewGuid();
        for (var i = 0; i < ProfileActivityLinkLookupService.MaxLookupsPerWindow; i++)
        {
            Assert.Equal("T", (await service.LookUpAsync(member, $"{Host}/page-{i}")).Title);
        }

        Assert.Equal(ActivityLinkDetails.Empty, await service.LookUpAsync(member, Host + "/one-more"));
        Assert.Equal(ProfileActivityLinkLookupService.MaxLookupsPerWindow, handler.Requests.Count());

        // Another member isn't held back, and the member can go on after a minute.
        Assert.Equal("T", (await service.LookUpAsync(Guid.NewGuid(), Host + "/someone-else")).Title);
        _time.Advance(ProfileActivityLinkLookupService.LookupWindow);
        Assert.Equal("T", (await service.LookUpAsync(member, Host + "/later")).Title);
    }

    [Fact]
    public async Task An_address_is_read_once_and_the_answer_reused_without_counting()
    {
        var (service, handler) = Create(_ => Html("<head><title>T</title></head>"));
        var member = Guid.NewGuid();

        for (var i = 0; i < ProfileActivityLinkLookupService.MaxLookupsPerWindow + 5; i++)
        {
            Assert.Equal("T", (await service.LookUpAsync(member, Host + "/same")).Title);
        }

        Assert.Single(handler.Requests);
    }

    // ---- the endpoint ----

    private async Task<ProfileActivityEntryApiController> ControllerAsync(bool inEarlyAccess, ProfileActivityLinkLookupService lookup)
    {
        var memberKey = Guid.NewGuid();
        var store = new MemberProfileStore(_database);
        await store.GetOrStartOnboardingAsync(memberKey, "octocat", "The Octocat");
        await store.CompleteOnboardingAsync(memberKey);

        var member = new MemberIdentityUser { Key = memberKey, UserName = "octocat" };
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(true);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        memberManager.Setup(m => m.GetRolesAsync(member))
            .ReturnsAsync(new List<string> { inEarlyAccess ? ProfileAccessService.EarlyAccessGroupName : "Community Members" });
        var provider = new MemberProfileDataProvider(
            store,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<Umbraco.Cms.Core.Media.IImageUrlGenerator>()),
            TestImageProxy.Create());
        var images = new ProfileActivityImageStore(_media.FileSystem, NullLogger<ProfileActivityImageStore>.Instance);
        var entries = new ProfileActivityEntryService(
            new MemberActivityEntryStore(_database),
            Mock.Of<IProfileSyncClient>(),
            images,
            new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            NullLogger<ProfileActivityEntryService>.Instance);
        return new ProfileActivityEntryApiController(
            memberManager.Object,
            store,
            new ProfileAccessService(memberManager.Object, provider, NullLogger<ProfileAccessService>.Instance),
            entries,
            images,
            lookup,
            TestImageResizer.Unchanged());
    }

    [Fact]
    public async Task The_endpoint_answers_with_what_the_page_offers()
    {
        var (service, _) = Create(_ => Html("<head><title>From the page</title></head>"));
        var controller = await ControllerAsync(inEarlyAccess: true, service);

        var result = await controller.Preview(new LookUpActivityLinkRequest(Host + "/x"));

        Assert.Equal("From the page", Assert.IsType<ActivityLinkDetails>(Assert.IsType<OkObjectResult>(result).Value).Title);
    }

    [Fact]
    public async Task The_endpoint_gives_an_empty_answer_for_a_link_that_cannot_be_read()
    {
        var (service, _) = Create(_ => Html(FullPage));
        var controller = await ControllerAsync(inEarlyAccess: true, service);

        Assert.Equal(ActivityLinkDetails.Empty, Assert.IsType<OkObjectResult>(await controller.Preview(new LookUpActivityLinkRequest("http://93.184.216.34/x"))).Value);
    }

    [Fact]
    public async Task Members_outside_early_access_can_look_links_up_too()
    {
        var (service, handler) = Create(_ => Html(FullPage));
        var controller = await ControllerAsync(inEarlyAccess: false, service);

        var result = await controller.Preview(new LookUpActivityLinkRequest(Host + "/x"));

        Assert.False(result is ObjectResult { StatusCode: StatusCodes.Status403Forbidden });
        Assert.NotEmpty(handler.Requests);
    }

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
