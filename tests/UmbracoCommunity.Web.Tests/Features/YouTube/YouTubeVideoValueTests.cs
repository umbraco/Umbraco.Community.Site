using System.Text.Json;
using System.Text.Json.Nodes;
using UmbracoCommunity.Web.Features.YouTube;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.YouTube;

public class YouTubeVideoValueTests
{
    private const string Json = """{"url":"https://youtu.be/dQw4w9WgXcQ","videoId":"dQw4w9WgXcQ","title":"Keynote","posterKey":"6753cbce-e0e9-4bc4-a812-9502dd378956"}""";

    [Fact]
    public void Reads_a_stored_json_string()
    {
        var value = YouTubeVideoValue.TryParse(Json)!;

        Assert.Equal("https://youtu.be/dQw4w9WgXcQ", value.Url);
        Assert.Equal("dQw4w9WgXcQ", value.VideoId);
        Assert.Equal("Keynote", value.Title);
        Assert.Equal(Guid.Parse("6753cbce-e0e9-4bc4-a812-9502dd378956"), value.PosterKey);
    }

    [Fact]
    public void Reads_values_nested_in_blocks()
    {
        Assert.Equal("dQw4w9WgXcQ", YouTubeVideoValue.TryParse(JsonNode.Parse(Json))!.VideoId);
        Assert.Equal("dQw4w9WgXcQ", YouTubeVideoValue.TryParse(JsonDocument.Parse(Json).RootElement)!.VideoId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    public void Returns_null_for_empty_or_broken_values(string? source)
    {
        Assert.Null(YouTubeVideoValue.TryParse(source));
    }

    [Fact]
    public void Round_trips_through_json()
    {
        var value = YouTubeVideoValue.TryParse(Json)!;

        Assert.Equivalent(value, YouTubeVideoValue.TryParse(value.ToJson()), strict: true);
    }

    [Fact]
    public void Embeds_through_youtube_nocookie()
    {
        Assert.Equal("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?start=30",
            new YouTubeVideo("https://youtu.be/dQw4w9WgXcQ?t=30", "dQw4w9WgXcQ", null, null).EmbedUrl);
    }
}
