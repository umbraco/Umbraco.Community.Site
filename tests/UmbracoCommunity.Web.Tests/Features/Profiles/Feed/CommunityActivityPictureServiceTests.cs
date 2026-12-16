using UmbracoCommunity.Web.Features.Profiles.Feed;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

public class CommunityActivityPictureServiceTests
{
    private static readonly Dictionary<string, string> Stored = new(StringComparer.Ordinal)
    {
        ["https://i.ytimg.example/1.jpg"] = "/media/timeline/video.webp",
        ["https://blog.example/share.png"] = "/media/timeline/share.webp",
    };

    private static readonly Dictionary<string, string> PageImages = new(StringComparer.Ordinal)
    {
        ["https://blog.example/post"] = "https://blog.example/share.png",
        ["https://blog.example/not-copied-yet"] = "https://blog.example/elsewhere.png",
    };

    private static IReadOnlyDictionary<string, string> Pictures(params ProfileFeedEntry[] entries) =>
        CommunityActivityPictureService.Pictures(entries, PageImages, source => Stored.GetValueOrDefault(source));

    [Fact]
    public void The_members_own_picture_comes_first()
    {
        var entry = Entry(Item("a", url: "https://blog.example/post", own: "/media/own.png"));

        Assert.Equal("/media/own.png", Pictures(entry)[entry.Key]);
    }

    [Fact]
    public void A_video_shows_our_copy_of_its_thumbnail()
    {
        var entry = Entry(Item("a", source: "https://i.ytimg.example/1.jpg"));

        Assert.Equal("/media/timeline/video.webp", Pictures(entry)[entry.Key]);
    }

    [Fact]
    public void A_link_shows_our_copy_of_its_pages_share_image()
    {
        var entry = Entry(Item("a", url: "https://blog.example/post"));

        Assert.Equal("/media/timeline/share.webp", Pictures(entry)[entry.Key]);
    }

    [Fact]
    public void Uses_the_first_item_with_a_picture()
    {
        var entry = Entry(Item("a", url: "https://example.com/none"), Item("b", url: "https://blog.example/post"));

        Assert.Equal("/media/timeline/share.webp", Pictures(entry)[entry.Key]);
    }

    [Fact]
    public void Never_shows_a_picture_from_another_site()
    {
        var notCopied = Entry(Item("a", url: "https://blog.example/not-copied-yet"));
        var thumbnailNotCopied = Entry(Item("b", source: "https://i.ytimg.example/2.jpg"));
        var nothing = Entry(Item("c", url: "https://example.com/none"));

        Assert.Empty(Pictures(notCopied, thumbnailNotCopied, nothing));
    }

    [Fact]
    public void Leaves_out_a_sites_default_picture()
    {
        var pageImages = new Dictionary<string, string>
        {
            ["https://forum.example/t/1"] = "https://forum.example/logo.png",
            ["https://blog.example/post"] = "https://blog.example/share.png",
        };

        var kept = CommunityActivityPictureService.WithoutSiteWide(pageImages, new HashSet<string> { "https://forum.example/logo.png" });

        Assert.Equal(new[] { "https://blog.example/post" }, kept.Keys);
    }

    private static int _day;

    private static ProfileFeedEntry Entry(params ProfileFeedItem[] items) =>
        new(new ProfileFeedPerson(Guid.NewGuid(), "Ada", "/people/ada/", "/avatar.png"), PlatformActivityGroups.Blog, "blog", "published a blog post",
            new DateOnly(2026, 12, 1).AddDays(_day++ % 20), items);

    private static ProfileFeedItem Item(string id, string? url = null, string? own = null, string? source = null) =>
        new(Guid.Empty, id, PlatformActivityGroups.Blog, "blog", "Title " + id, url, null, own,
            new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc), PreviewSourceUrl: source);
}
