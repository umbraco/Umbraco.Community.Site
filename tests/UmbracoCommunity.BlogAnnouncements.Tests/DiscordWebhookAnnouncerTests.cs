using System.Text.Json;
using UmbracoCommunity.BlogAnnouncements.Delivery;
using Xunit;

namespace UmbracoCommunity.BlogAnnouncements.Tests;

public class DiscordWebhookAnnouncerTests
{
    private static JsonElement BuildJson(AnnouncementPayload payload, string? publicBaseUrl = null)
    {
        var body = DiscordWebhookAnnouncer.BuildBody(payload, publicBaseUrl);
        var json = JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return JsonDocument.Parse(json).RootElement;
    }

    private static AnnouncementPayload Payload(string? avatar = "https://cdn.example/a.png", string? cover = "https://cdn.example/c.png")
        => new(
            Title: "Hello World",
            Url: "https://blog.example/hello",
            Excerpt: "An excerpt",
            AuthorName: "Jane Dev",
            AuthorProfileUrl: "https://profile.example/jane",
            AvatarUrl: avatar,
            CoverImageUrl: cover,
            PublishedAt: new DateTimeOffset(2026, 6, 11, 11, 45, 0, TimeSpan.Zero));

    [Fact]
    public void BuildBody_MapsCoreEmbedFields()
    {
        var root = BuildJson(Payload());

        var embed = root.GetProperty("embeds")[0];
        Assert.Equal("Hello World", embed.GetProperty("title").GetString());
        Assert.Equal("https://blog.example/hello", embed.GetProperty("url").GetString());
        Assert.Equal("An excerpt", embed.GetProperty("description").GetString());
        Assert.Equal("https://cdn.example/c.png", embed.GetProperty("image").GetProperty("url").GetString());
        Assert.Equal("Jane Dev", embed.GetProperty("author").GetProperty("name").GetString());
        Assert.Equal("https://profile.example/jane", embed.GetProperty("author").GetProperty("url").GetString());
        Assert.Equal("https://cdn.example/a.png", embed.GetProperty("author").GetProperty("icon_url").GetString());
        Assert.Equal("Community Blog Posts", root.GetProperty("username").GetString());
        // Message identity is constant: no per-message avatar — the webhook's configured avatar shows.
        Assert.False(root.TryGetProperty("avatar_url", out _));
    }

    [Fact]
    public void BuildBody_SeveralAuthors_UsesTheJoinedNamesAndLeavesOutAMissingProfileLink()
    {
        var root = BuildJson(Payload() with { AuthorName = "Bernadet Goey & Dutch Umbraco Alliance", AuthorProfileUrl = null });

        var author = root.GetProperty("embeds")[0].GetProperty("author");
        Assert.Equal("Bernadet Goey & Dutch Umbraco Alliance", author.GetProperty("name").GetString());
        Assert.False(author.TryGetProperty("url", out _));
    }

    [Fact]
    public void BuildBody_CutsAnAuthorLineLongerThanDiscordAllows()
    {
        var root = BuildJson(Payload() with { AuthorName = string.Join(", ", Enumerable.Repeat("Someone Long-Named", 30)) });

        var name = root.GetProperty("embeds")[0].GetProperty("author").GetProperty("name").GetString()!;
        Assert.Equal(DiscordWebhookAnnouncer.MaxEmbedAuthorNameLength, name.Length);
        Assert.EndsWith("…", name);
    }

    [Fact]
    public void BuildBody_AlwaysSetsPerMessageUsername_EvenWithoutUsableAvatar()
    {
        var root = BuildJson(Payload(avatar: null));

        Assert.Equal("Community Blog Posts", root.GetProperty("username").GetString());
        Assert.False(root.TryGetProperty("avatar_url", out _));
        Assert.False(root.GetProperty("embeds")[0].GetProperty("author").TryGetProperty("icon_url", out _));
    }

    [Fact]
    public void BuildBody_TimestampIsPublishedAt()
    {
        var root = BuildJson(Payload());
        var timestamp = root.GetProperty("embeds")[0].GetProperty("timestamp").GetString();
        Assert.Equal(new DateTimeOffset(2026, 6, 11, 11, 45, 0, TimeSpan.Zero), DateTimeOffset.Parse(timestamp!));
    }

    [Fact]
    public void BuildBody_DropsSvgAvatarFromEmbedAuthorIcon()
    {
        var root = BuildJson(Payload(avatar: "https://cdn.example/avatar.svg"));
        Assert.False(root.GetProperty("embeds")[0].GetProperty("author").TryGetProperty("icon_url", out _));
    }

    [Fact]
    public void BuildBody_DropsSvgAvatarEvenWithQueryString()
    {
        var root = BuildJson(Payload(avatar: "https://cdn.example/avatar.svg?token=abc"));
        Assert.False(root.GetProperty("embeds")[0].GetProperty("author").TryGetProperty("icon_url", out _));
    }

    [Fact]
    public void BuildBody_OmitsImageWhenNoCover()
    {
        var root = BuildJson(Payload(cover: null));
        Assert.False(root.GetProperty("embeds")[0].TryGetProperty("image", out _));
    }

    [Fact]
    public void BuildBody_ResolvesRootRelativeCoverAgainstPublicBaseUrl()
    {
        var root = BuildJson(
            Payload(cover: "/community-blog-images/abc123.png"),
            publicBaseUrl: "https://community.umbraco.com");

        Assert.Equal("https://community.umbraco.com/community-blog-images/abc123.png", root.GetProperty("embeds")[0].GetProperty("image").GetProperty("url").GetString());
    }

    [Fact]
    public void BuildBody_ResolvesRootRelativeAvatarAgainstPublicBaseUrl()
    {
        var root = BuildJson(
            Payload(avatar: "/community-blog-images/avatar456.jpg"),
            publicBaseUrl: "https://community.umbraco.com");

        Assert.Equal("https://community.umbraco.com/community-blog-images/avatar456.jpg", root.GetProperty("embeds")[0].GetProperty("author").GetProperty("icon_url").GetString());
    }

    [Fact]
    public void BuildBody_DropsRootRelativeCoverWhenNoPublicBaseUrlConfigured()
    {
        var root = BuildJson(Payload(cover: "/community-blog-images/abc123.png"), publicBaseUrl: null);
        Assert.False(root.GetProperty("embeds")[0].TryGetProperty("image", out _));
    }

    [Fact]
    public void BuildBody_DropsRootRelativeAvatarWhenNoPublicBaseUrlConfigured()
    {
        var root = BuildJson(Payload(avatar: "/community-blog-images/avatar456.jpg"), publicBaseUrl: null);
        Assert.False(root.GetProperty("embeds")[0].GetProperty("author").TryGetProperty("icon_url", out _));
    }
}
