using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileTimelineImageStoreTests
{
    // Address literals need no DNS lookup, so these tests never touch the network.
    private const string ImageUrl = "https://93.184.216.34/cover.png";

    internal static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private readonly InMemoryMediaFileSystem _media = new();

    private static AppCaches NewCaches() => new(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));

    private (ProfileTimelineImageStore Store, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond, AppCaches? caches = null)
    {
        var handler = new StubHandler(respond);
        var store = new ProfileTimelineImageStore(
            _media.FileSystem,
            new LinkPreviewHttpClient(new HttpClient(handler)),
            caches ?? NewCaches(),
            NullLogger<ProfileTimelineImageStore>.Instance);
        return (store, handler);
    }

    internal static HttpResponseMessage Image(byte[] bytes, string mediaType = "image/png") =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue(mediaType) } } };

    [Fact]
    public async Task A_picture_is_stored_in_the_media_file_system_named_by_a_hash_of_its_address()
    {
        var (store, _) = Create(_ => Image(Png));

        var url = await store.GetOrStoreAsync(ImageUrl, CancellationToken.None);

        var path = $"{ProfileTimelineImageStore.Folder}/{ProfileTimelineImageStore.FileName(ImageUrl)}.png";
        Assert.Equal("/media/" + path, url);
        Assert.Equal(Png, Assert.Contains(path, _media.Files));
        Assert.Matches("^[0-9a-f]{32}$", ProfileTimelineImageStore.FileName(ImageUrl));
    }

    [Fact]
    public async Task A_picture_is_stored_once_and_reused()
    {
        var (store, handler) = Create(_ => Image(Png));

        var first = await store.GetOrStoreAsync(ImageUrl, CancellationToken.None);
        var second = await store.GetOrStoreAsync(ImageUrl, CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Single(handler.Requests);
        Assert.Single(_media.Files);
    }

    [Fact]
    public async Task The_stored_copy_keeps_being_used_after_the_picture_disappears_from_its_site()
    {
        var (store, _) = Create(_ => Image(Png));
        var stored = await store.GetOrStoreAsync(ImageUrl, CancellationToken.None);

        // Another server (fresh memory), with the picture's site now failing.
        var (later, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        Assert.Equal(stored, later.FindStored(ImageUrl));
        Assert.Equal(stored, await later.GetOrStoreAsync(ImageUrl, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    public async Task A_response_that_is_not_an_accepted_image_type_is_refused(string mediaType)
    {
        var (store, _) = Create(_ => Image(Png, mediaType));

        Assert.Null(await store.GetOrStoreAsync(ImageUrl, CancellationToken.None));
        Assert.Empty(_media.Files);
    }

    [Theory]
    [InlineData("application/octet-stream")]
    [InlineData("binary/octet-stream")]
    public async Task An_image_served_as_a_generic_binary_is_kept_because_its_bytes_are_checked(string mediaType)
    {
        var (store, _) = Create(_ => Image(Png, mediaType));

        Assert.NotNull(await store.GetOrStoreAsync(ImageUrl, CancellationToken.None));
    }

    [Fact]
    public async Task A_generic_binary_that_is_not_an_image_is_refused()
    {
        var (store, _) = Create(_ => Image(Encoding.UTF8.GetBytes("<svg onload=alert(1)></svg>"), "application/octet-stream"));

        Assert.Null(await store.GetOrStoreAsync(ImageUrl, CancellationToken.None));
        Assert.Empty(_media.Files);
    }

    [Fact]
    public async Task A_file_that_claims_to_be_an_image_but_is_not_is_refused()
    {
        var (store, _) = Create(_ => Image(Encoding.UTF8.GetBytes("<svg onload=alert(1)></svg>")));

        Assert.Null(await store.GetOrStoreAsync(ImageUrl, CancellationToken.None));
        Assert.Empty(_media.Files);
    }

    [Fact]
    public async Task A_picture_over_the_size_limit_is_refused()
    {
        var big = new byte[ProfileTimelineImageStore.MaxBytes + 1];
        Png.CopyTo(big, 0);
        var (store, _) = Create(_ => Image(big));

        Assert.Null(await store.GetOrStoreAsync(ImageUrl, CancellationToken.None));
        Assert.Empty(_media.Files);
    }

    [Theory]
    [InlineData("http://93.184.216.34/cover.png")]
    [InlineData("https://10.0.0.5/cover.png")]
    [InlineData("https://127.0.0.1/cover.png")]
    public async Task Pictures_that_are_not_https_or_point_inside_are_never_fetched(string url)
    {
        var (store, handler) = Create(_ => Image(Png));

        Assert.Null(await store.GetOrStoreAsync(url, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_redirect_to_a_blocked_address_is_not_followed()
    {
        var (store, handler) = Create(request => request.RequestUri!.Host == "93.184.216.34"
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://10.0.0.5/inside.png") } }
            : Image(Png));

        Assert.Null(await store.GetOrStoreAsync(ImageUrl, CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Two_renders_asking_for_the_same_new_picture_at_once_share_one_download()
    {
        var release = new TaskCompletionSource();
        var handler = new GatedHandler(release.Task);
        var caches = NewCaches();
        ProfileTimelineImageStore NewStore() => new(
            _media.FileSystem,
            new LinkPreviewHttpClient(new HttpClient(handler)),
            caches,
            NullLogger<ProfileTimelineImageStore>.Instance);

        var first = NewStore().GetOrStoreAsync(ImageUrl, CancellationToken.None);
        var second = NewStore().GetOrStoreAsync(ImageUrl, CancellationToken.None);
        release.SetResult();

        Assert.Equal(await first, await second);
        Assert.Equal(1, handler.Count);
        Assert.Single(_media.Files);
    }

    private sealed class GatedHandler(Task gate) : HttpMessageHandler
    {
        private int _count;

        public int Count => _count;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _count);
            await gate;
            return Image(Png);
        }
    }

    [Fact]
    public async Task A_failed_picture_is_not_fetched_again_straight_away()
    {
        var (store, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        await store.GetOrStoreAsync(ImageUrl, CancellationToken.None);
        await store.GetOrStoreAsync(ImageUrl, CancellationToken.None);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public void Each_accepted_format_is_recognised_by_its_first_bytes()
    {
        Assert.Equal(".jpg", ProfileTimelineImageStore.Sniff([0xFF, 0xD8, 0xFF, 0xE0])!.Value.Extension);
        Assert.Equal(".png", ProfileTimelineImageStore.Sniff(Png)!.Value.Extension);
        Assert.Equal(".gif", ProfileTimelineImageStore.Sniff("GIF89a..."u8)!.Value.Extension);
        Assert.Equal(".webp", ProfileTimelineImageStore.Sniff("RIFF\0\0\0\0WEBPVP8 "u8)!.Value.Extension);
        Assert.Null(ProfileTimelineImageStore.Sniff("<svg"u8));
        Assert.Null(ProfileTimelineImageStore.Sniff([]));
    }

    internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private readonly object _lock = new();

        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                Requests.Add(request.RequestUri!);
            }

            return Task.FromResult(respond(request));
        }
    }
}
