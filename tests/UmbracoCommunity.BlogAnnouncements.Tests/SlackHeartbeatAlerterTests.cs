using System.Text.Json;
using UmbracoCommunity.BlogAnnouncements.Monitoring;
using Xunit;

namespace UmbracoCommunity.BlogAnnouncements.Tests;

public class SlackHeartbeatAlerterTests
{
    private static readonly DateTime LastRun = new(2026, 11, 18, 8, 46, 0, DateTimeKind.Utc);

    private static JsonElement BuildJson(TimeSpan age)
    {
        var alert = new StaleRunAlert(LastRun, age, LastRun.Add(age));
        var body = SlackHeartbeatAlerter.BuildBody(alert);
        var json = JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return JsonDocument.Parse(json).RootElement;
    }

    private static string DetailText(JsonElement root)
        => root.GetProperty("blocks")[1].GetProperty("text").GetProperty("text").GetString()!;

    [Fact]
    public void BuildBody_StatesTheProblemAndWhenItLastRan()
    {
        var root = BuildJson(TimeSpan.FromHours(3));

        Assert.Equal(
            "Blog announcements have stopped",
            root.GetProperty("blocks")[0].GetProperty("text").GetProperty("text").GetString());

        var detail = DetailText(root);
        Assert.Contains("3 hours", detail);

        // The timestamp a responder needs to line up against deploys and logs.
        Assert.Contains("2026-11-18 08:46", detail);
    }

    [Fact]
    public void BuildBody_SetsFallbackTextSoNotificationsAreReadable()
    {
        // Slack shows `text`, not the blocks, in push notifications and the sidebar preview.
        // Without it the alert arrives as "This content can't be displayed".
        var root = BuildJson(TimeSpan.FromHours(3));

        var text = root.GetProperty("text").GetString()!;
        Assert.Contains("Blog announcements have stopped", text);
        Assert.Contains("3 hours", text);
    }

    [Fact]
    public void BuildBody_UsesSlackMarkupNotDiscordMarkdown()
    {
        // Slack's mrkdwn is *single asterisk* for bold; ** renders literally.
        var root = BuildJson(TimeSpan.FromHours(3));

        Assert.Equal(
            "mrkdwn",
            root.GetProperty("blocks")[1].GetProperty("text").GetProperty("type").GetString());
        Assert.DoesNotContain("**", DetailText(root));
    }

    [Fact]
    public void BuildBody_HeaderIsPlainTextAsSlackRequires()
    {
        // A header block only accepts plain_text; mrkdwn there is rejected with invalid_blocks.
        var root = BuildJson(TimeSpan.FromHours(3));

        var header = root.GetProperty("blocks")[0];
        Assert.Equal("header", header.GetProperty("type").GetString());
        Assert.Equal("plain_text", header.GetProperty("text").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData(90, "1 hour 30 minutes")]
    [InlineData(60, "1 hour")]
    [InlineData(45, "45 minutes")]
    [InlineData(2880, "2 days")]
    public void BuildBody_DescribesAgeInPlainWords(int minutes, string expected)
    {
        Assert.Contains(expected, DetailText(BuildJson(TimeSpan.FromMinutes(minutes))));
    }
}
