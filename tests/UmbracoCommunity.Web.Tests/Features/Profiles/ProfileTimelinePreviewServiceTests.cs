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

public class ProfileTimelinePreviewServiceTests : IDisposable
{
    // Address literals need no DNS lookup, so these tests never touch the network.
    private const string Host = "https://93.184.216.34";

    private static readonly DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly InMemoryMediaFileSystem _media = new();

    public ProfileTimelinePreviewServiceTests()
    {
        using var context = _database.CreateDbContext();
        context.Database.Migrate();
    }

    public void Dispose() => _database.Dispose();

    // Each call is a fresh server: its own memory, sharing the database and the media file system.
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

    // Pages offer a share picture at /share-{page}.png, with a description.
    private static HttpResponseMessage Site(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        return path.EndsWith(".png", StringComparison.Ordinal)
            ? ProfileTimelineImageStoreTests.Image(ProfileTimelineImageStoreTests.Png)
            : Html($"""<meta property="og:image" content="/share-{path.Trim('/')}.png"><meta property="og:description" content="What the page says it is">""");
    }

    private static int Pages(StubHandler handler) => handler.Requests.Count(r => !r.AbsolutePath.EndsWith(".png", StringComparison.Ordinal));

    private static ProfileTimelineEntry Entry(string id, string? url = null, string? imageUrl = null, string? description = null) =>
        new(PlatformActivityGroups.Blog, id, $"Title {id}", url ?? $"{Host}/{id}", description, Now, null, imageUrl);

    [Fact]
    public async Task An_entry_whose_page_offers_a_picture_gets_a_card_with_our_stored_copy_of_it()
    {
        var (service, _) = Create(Site);

        var result = await service.AddCardsAsync([Entry("b1")], CancellationToken.None);

        var card = result.Single().Card;
        Assert.NotNull(card);
        Assert.StartsWith($"/media/{ProfileTimelineImageStore.Folder}/", card!.ImageUrl);
        Assert.EndsWith(".png", card.ImageUrl);
        Assert.Equal("Title b1", card.Title);
        Assert.Equal("What the page says it is", card.Description);
        Assert.Single(_media.Files);
    }

    [Fact]
    public async Task The_entrys_own_description_is_preferred_over_the_pages()
    {
        var (service, _) = Create(Site);

        var result = await service.AddCardsAsync([Entry("b1", description: "In the member's words")], CancellationToken.None);

        Assert.Equal("In the member's words", result.Single().Card!.Description);
    }

    [Fact]
    public async Task An_entry_whose_page_has_no_picture_stays_a_plain_line()
    {
        var (service, _) = Create(_ => Html("<title>No picture here</title>"));

        var result = await service.AddCardsAsync([Entry("b1")], CancellationToken.None);

        Assert.Null(result.Single().Card);
    }

    [Fact]
    public async Task A_video_thumbnail_already_known_is_stored_too_without_reading_the_page()
    {
        var (service, handler) = Create(Site);

        var result = await service.AddCardsAsync([Entry("v1", imageUrl: $"{Host}/thumb.png")], CancellationToken.None);

        Assert.StartsWith($"/media/{ProfileTimelineImageStore.Folder}/", result.Single().Card!.ImageUrl);
        Assert.Equal("/thumb.png", Assert.Single(handler.Requests).AbsolutePath);
    }

    private const string OwnPicture = "/media/profile-activity/0123456789abcdef0123456789abcdef.png";

    [Fact]
    public async Task A_picture_the_member_attached_is_the_card_picture_ahead_of_the_page_and_nothing_is_fetched()
    {
        var (service, handler) = Create(Site);

        var result = await service.AddCardsAsync(
            [
                Entry("added:1", description: "In the member's words") with { OwnImageUrl = OwnPicture },
                Entry("added:2", imageUrl: $"{Host}/thumb.png") with { OwnImageUrl = OwnPicture },
            ],
            CancellationToken.None);

        Assert.NotEmpty(result);
        Assert.All(result, e => Assert.True(e.Card != null && e.Card.ImageUrl == OwnPicture));
        Assert.Equal("In the member's words", result[0].Card!.Description);
        // The page isn't read, so it offers no description.
        Assert.Null(result[1].Card!.Description);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Entries_with_their_own_picture_leave_the_outside_work_to_the_others()
    {
        var (service, handler) = Create(Site);
        var entries = Enumerable.Range(1, ProfileTimelinePreviewService.MaxFetchesPerRender)
            .Select(i => Entry($"added:{i}") with { OwnImageUrl = OwnPicture })
            .Append(Entry("b1"))
            .ToList();

        var result = await service.AddCardsAsync(entries, CancellationToken.None);

        Assert.NotEmpty(result);
        Assert.All(result, e => Assert.True(e.Card != null));
        Assert.Equal(1, Pages(handler));
    }

    [Fact]
    public async Task Pages_that_are_not_https_or_point_inside_are_never_fetched()
    {
        var (service, handler) = Create(Site);

        var result = await service.AddCardsAsync(
            [Entry("a", url: "http://93.184.216.34/a"), Entry("b", url: "https://10.0.0.5/b")],
            CancellationToken.None);

        Assert.NotEmpty(result);
        Assert.All(result, e => Assert.True(e.Card == null));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_render_does_outside_work_for_only_a_few_entries_and_the_rest_follow_on_a_later_render()
    {
        var (service, handler) = Create(Site);
        var entries = Enumerable.Range(1, ProfileTimelinePreviewService.MaxFetchesPerRender + 3).Select(i => Entry($"b{i}")).ToList();

        var first = await service.AddCardsAsync(entries, CancellationToken.None);

        Assert.Equal(ProfileTimelinePreviewService.MaxFetchesPerRender, Pages(handler));
        var fetched = first.Take(ProfileTimelinePreviewService.MaxFetchesPerRender).ToList();
        Assert.NotEmpty(fetched);
        Assert.All(fetched, e => Assert.NotNull(e.Card));
        var notFetched = first.Skip(ProfileTimelinePreviewService.MaxFetchesPerRender).ToList();
        Assert.NotEmpty(notFetched);
        Assert.All(notFetched, e => Assert.Null(e.Card));

        var second = await service.AddCardsAsync(entries, CancellationToken.None);

        Assert.NotEmpty(second);
        Assert.All(second, e => Assert.True(e.Card != null));
        Assert.Equal(entries.Count, Pages(handler));
    }

    [Fact]
    public async Task A_failing_page_is_remembered_and_not_fetched_again_straight_away()
    {
        var (service, handler) = Create(request => request.RequestUri!.AbsolutePath == "/broken"
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : Site(request));
        var entries = new[] { Entry("ok"), Entry("broken") };

        await service.AddCardsAsync(entries, CancellationToken.None);
        var again = await service.AddCardsAsync(entries, CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count());
        Assert.Equal(new[] { true, false }, again.Select(e => e.Card != null));
    }

    [Fact]
    public async Task A_card_keeps_working_after_its_page_and_picture_disappear()
    {
        var (service, _) = Create(Site);
        var stored = (await service.AddCardsAsync([Entry("b1")], CancellationToken.None)).Single().Card;

        // Later, on a fresh server, the whole site is gone.
        var (later, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var result = await later.AddCardsAsync([Entry("b1")], CancellationToken.None);

        Assert.Equal(stored, result.Single().Card);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_page_that_throws_falls_back_to_a_plain_line()
    {
        var (service, _) = Create(_ => throw new HttpRequestException("boom"));

        var result = await service.AddCardsAsync([Entry("b1")], CancellationToken.None);

        Assert.Null(result.Single().Card);
    }

    [Fact]
    public async Task Entries_keep_their_order()
    {
        var (service, _) = Create(Site);
        var entries = new[] { Entry("b1"), Entry("b2", url: "http://93.184.216.34/b2"), Entry("b3") };

        var result = await service.AddCardsAsync(entries, CancellationToken.None);

        Assert.Equal(new[] { "b1", "b2", "b3" }, result.Select(e => e.ActivityId));
        Assert.Equal(new[] { true, false, true }, result.Select(e => e.Card != null));
    }

    [Fact]
    public void A_card_needs_a_stored_picture()
    {
        var entry = Entry("b1", description: "Mine");

        Assert.Null(ProfileTimelinePreviewService.Card(entry, null, "Page"));
        Assert.Equal(new ProfileTimelineCard("/media/x.png", "Title b1", "Mine"), ProfileTimelinePreviewService.Card(entry, "/media/x.png", "Page"));
    }

    [Fact]
    public void An_entry_without_a_page_never_wants_a_card()
    {
        var meetup = new ProfileTimelineEntry(PlatformActivityGroups.Meetups, "m1", "A meet-up", null, null, Now, null, null);

        Assert.False(ProfileTimelinePreviewService.WantsCard(meetup));
        Assert.True(ProfileTimelinePreviewService.WantsCard(Entry("b1")));
    }
}
