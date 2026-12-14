using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;
using StubHandler = UmbracoCommunity.Web.Tests.Features.Profiles.ProfileTimelineImageStoreTests.StubHandler;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileFeaturedTests : IDisposable
{
    // Address literals need no DNS lookup, so these tests never touch the network.
    private const string Host = "https://93.184.216.34";
    private const string OwnPicture = "/media/profile-activity/0123456789abcdef0123456789abcdef.png";

    private static readonly DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly InMemoryMediaFileSystem _media = new();

    public ProfileFeaturedTests()
    {
        using var context = _database.CreateDbContext();
        context.Database.Migrate();
    }

    public void Dispose() => _database.Dispose();

    private (ProfileTimelinePreviewService Service, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        var client = new LinkPreviewHttpClient(new HttpClient(handler));
        var caches = new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));
        var service = new ProfileTimelinePreviewService(
            new LinkPreviewService(client, NullLogger<LinkPreviewService>.Instance),
            new ProfileTimelinePreviewStore(_database),
            new ProfileTimelineImageStore(_media.FileSystem, client, caches, NullLogger<ProfileTimelineImageStore>.Instance),
            caches,
            NullLogger<ProfileTimelinePreviewService>.Instance);
        return (service, handler);
    }

    private static HttpResponseMessage Html(string head) =>
        new(HttpStatusCode.OK) { Content = new StringContent($"<html><head>{head}</head></html>", Encoding.UTF8, "text/html") };

    // Pages under /with-picture/ offer a share picture; every other page offers none.
    private static HttpResponseMessage Site(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith(".png", StringComparison.Ordinal))
        {
            return ProfileTimelineImageStoreTests.Image(ProfileTimelineImageStoreTests.Png);
        }

        return path.StartsWith("/with-picture/", StringComparison.Ordinal)
            ? Html("""<meta property="og:image" content="/share.png">""")
            : Html("<title>No picture here</title>");
    }

    private static CommunityProfile Profile(
        IReadOnlyList<ProfileBlogPost>? blogPosts = null,
        IReadOnlyList<ProfileVideo>? videos = null,
        IReadOnlyList<ProfilePackage>? packages = null,
        IReadOnlyList<ProfileTalk>? talks = null,
        IReadOnlyList<ProfileFeaturedItem>? featured = null,
        IReadOnlyDictionary<string, string>? activityImages = null) =>
        new(
            Handle: "octocat",
            PlatformId: null,
            Identity: new ProfileIdentity("The Octocat", null, null, null, null, null, false, [], "octocat", null, [], false),
            BlogPosts: blogPosts ?? [],
            Videos: videos ?? [],
            ForumPosts: [],
            Packages: packages ?? [],
            Talks: talks ?? [],
            Badges: [],
            SocialPosts: [],
            Meetups: [])
        {
            FeaturedItems = featured ?? [],
            ActivityImages = activityImages ?? new Dictionary<string, string>(),
        };

    private static ProfileFeaturedItem Pinned(string group, string id, string path) =>
        new(group, id, $"Title {id}", $"{Host}{path}", null, Now, null, "Why I pinned it");

    private async Task<IReadOnlyList<ProfileFeaturedHighlight>> ResolveAsync(ProfileTimelinePreviewService service, CommunityProfile profile)
    {
        var highlights = ProfileFeatured.Highlights(profile);
        var carded = await service.AddCardsAsync(ProfileFeatured.ImageLookups(highlights), CancellationToken.None);
        return ProfileFeatured.WithImages(highlights, carded);
    }

    [Fact]
    public async Task A_pinned_blog_post_whose_page_offers_a_picture_shows_our_stored_copy_of_it()
    {
        var (service, _) = Create(Site);

        var result = await ResolveAsync(service, Profile(featured: [Pinned(PlatformActivityGroups.Blog, "b1", "/with-picture/b1")]));

        var highlight = result.Single();
        Assert.Equal("Blog post", highlight.Kind);
        Assert.Equal("Why I pinned it", highlight.Reason);
        Assert.StartsWith($"/media/{ProfileTimelineImageStore.Folder}/", highlight.ImageUrl);
        Assert.Single(_media.Files);
    }

    [Fact]
    public async Task A_pinned_item_whose_page_offers_no_picture_has_none()
    {
        var (service, _) = Create(Site);

        var result = await ResolveAsync(service, Profile(featured: [Pinned(PlatformActivityGroups.Blog, "b1", "/plain/b1")]));

        Assert.Null(result.Single().ImageUrl);
    }

    [Fact]
    public async Task A_picture_the_member_attached_comes_first_and_nothing_is_fetched()
    {
        var (service, handler) = Create(Site);
        var profile = Profile(
            featured: [Pinned(PlatformActivityGroups.Other, "added:1", "/with-picture/a")],
            activityImages: new Dictionary<string, string> { ["added:1"] = OwnPicture });

        var result = await ResolveAsync(service, profile);

        Assert.Equal(OwnPicture, result.Single().ImageUrl);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_pinned_video_uses_its_thumbnail_without_reading_its_page()
    {
        var (service, handler) = Create(Site);
        var profile = Profile(
            videos: [new ProfileVideo("A video", $"{Host}/plain/v1", $"{Host}/thumb.png", Now, ActivityId: "v1")],
            featured: [Pinned(PlatformActivityGroups.Videos, "v1", "/plain/v1")]);

        var result = await ResolveAsync(service, profile);

        Assert.StartsWith($"/media/{ProfileTimelineImageStore.Folder}/", result.Single().ImageUrl);
        Assert.True(result.Single().IsVideo);
        Assert.Equal("/thumb.png", Assert.Single(handler.Requests).AbsolutePath);
    }

    [Fact]
    public void Without_pins_nothing_is_featured_even_when_the_member_has_activity()
    {
        // #361: picking the latest of each type for them looked as if they had pinned things they hadn't.
        var profile = Profile(
            packages: [new ProfilePackage("A package", $"{Host}/p", ["1.0.0"])],
            talks: [new ProfileTalk("A talk", "Codegarden", Now, $"{Host}/t")],
            blogPosts: [new ProfileBlogPost("A post", $"{Host}/b", Now, null)],
            videos: [new ProfileVideo("A video", $"{Host}/v", $"{Host}/thumb.png", Now)]);

        Assert.Empty(ProfileFeatured.Highlights(profile));
    }

    [Fact]
    public void A_pinned_Codegarden_is_an_event_with_its_own_label_and_icon()
    {
        var profile = Profile(featured:
        [
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "cg25", "Attended Codegarden 2025", null, null, Now, "In person", null),
            Pinned(PlatformActivityGroups.Meetups, "m1", "/meetup"),
        ]);

        Assert.Equal(new[]
        {
            ("Codegarden", "codegarden", true),
            ("Meet-up", "meetup", false),
        }, ProfileFeatured.Highlights(profile).Select(h => (h.Kind, h.IconKey, h.ImageLookup == null)));
    }

    [Fact]
    public void A_pinned_event_attended_is_an_Event_unless_it_is_a_Codegarden_also_from_its_kept_copy()
    {
        var profile = Profile(featured:
        [
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "dk", "Attended Umbraco DK Festival", null, null, Now, "In person", null),
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "cg26", "Attended Codegarden 2026", null, null, Now, "In person", null),
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "old-dk", "Attended Umbraco DK Festival", null, null, Now, "In person", null),
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "old-cg", "Attended Codegarden 2024", null, null, Now, "Online", null),
        ]) with
        {
            EventsAttended =
            [
                new ProfileEventAttendance("Umbraco DK Festival", "In person", Now, "dk"),
                new ProfileEventAttendance("Codegarden 2026", "In person", Now, "cg26") { IsCodegarden = true },
            ],
        };

        Assert.Equal(new[]
        {
            ("Event", "attended"),
            ("Codegarden", "codegarden"),
            ("Event", "attended"),
            ("Codegarden", "codegarden"),
        }, ProfileFeatured.Highlights(profile).Select(h => (h.Kind, h.IconKey)));
    }

    [Fact]
    public void A_pinned_talk_at_one_of_Umbracos_events_is_a_talk_also_from_its_kept_copy()
    {
        var profile = Profile(featured:
        [
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "t1", "Loaded talk", null, null, Now, null, null),
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "t2", "Kept talk", null, null, Now, "Spoke at Umbraco DK Festival 2026", null),
            new ProfileFeaturedItem(PlatformActivityGroups.Meetups, "cg25", "Attended Codegarden 2025", null, null, Now, "In person", null),
        ]) with
        {
            EventTalks = [new ProfileEventTalk("Loaded talk", null, Now, "t1")],
        };

        Assert.Equal(new[]
        {
            ("Talk", "talk"),
            ("Talk", "talk"),
            ("Codegarden", "codegarden"),
        }, ProfileFeatured.Highlights(profile).Select(h => (h.Kind, h.IconKey)));
    }

    [Fact]
    public void No_highlight_has_a_picture_before_it_is_resolved()
    {
        var profile = Profile(
            videos: [new ProfileVideo("A video", $"{Host}/v1", $"{Host}/thumb.png", Now, ActivityId: "v1")],
            featured: [Pinned(PlatformActivityGroups.Blog, "b1", "/with-picture/b1"), Pinned(PlatformActivityGroups.Videos, "v1", "/v1")]);

        var highlights = ProfileFeatured.Highlights(profile);
        Assert.Equal(2, highlights.Count());
        Assert.All(highlights, h => Assert.Null(h.ImageUrl));
    }

    [Theory]
    [InlineData("/media/profile-timeline/a.png", "https://example.com/a", true)]
    [InlineData(null, "https://example.com/a", false)]
    [InlineData("", "https://example.com/a", false)]
    [InlineData("/media/profile-timeline/a.png", null, false)]
    public void A_card_shows_its_picture_only_with_both_a_picture_and_a_link(string? imageUrl, string? url, bool expected)
    {
        var highlight = new ProfileFeaturedHighlight("Blog post", "blog", "A post", url) { ImageUrl = imageUrl };

        Assert.Equal(expected, highlight.HasImage);
    }

    [Fact]
    public void Highlights_without_a_card_keep_no_picture_and_the_rest_line_up_in_order()
    {
        var highlights = new[]
        {
            new ProfileFeaturedHighlight("Talk", "talk", "No page", null),
            new ProfileFeaturedHighlight("Blog post", "blog", "First", $"{Host}/a") { ImageLookup = Entry("a") },
            new ProfileFeaturedHighlight("Blog post", "blog", "Second", $"{Host}/b") { ImageLookup = Entry("b") },
        };
        var carded = new[]
        {
            Entry("a"),
            Entry("b") with { Card = new ProfileTimelineCard("/media/profile-timeline/b.png", "Second", null) },
        };

        var result = ProfileFeatured.WithImages(highlights, carded);

        Assert.Equal(new[] { null, null, "/media/profile-timeline/b.png" }, result.Select(h => h.ImageUrl));
    }

    private static ProfileTimelineEntry Entry(string id) =>
        new(PlatformActivityGroups.Blog, id, id, $"{Host}/{id}", null, Now, null, null);

    [Fact]
    public void A_pinned_uProfile_has_its_own_label_and_icon()
    {
        var id = ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-september-2025-ada/");
        var profile = Profile(featured:
        [
            new ProfileFeaturedItem(PlatformActivityGroups.Blog, id, "uProfile September 2025 - Ada", "https://umbraco.com/blog/uprofile-september-2025-ada/", null, Now, "Featured in uProfile", null),
            Pinned(PlatformActivityGroups.Blog, "b1", "/blog"),
        ]);

        Assert.Equal(new[]
        {
            ("uProfile", "uprofile"),
            ("Blog post", "blog"),
        }, ProfileFeatured.Highlights(profile).Select(h => (h.Kind, h.IconKey)));
    }
}
