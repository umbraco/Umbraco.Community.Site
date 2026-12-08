using UmbracoCommunity.BlogAnnouncements.Delivery;
using UmbracoCommunity.BlogAnnouncements.Models.Entities;
using Xunit;

namespace UmbracoCommunity.BlogAnnouncements.Tests;

public class AnnouncementPayloadFactoryTests
{
    private const int Max = AnnouncementPayloadFactory.MaxExcerptLength;

    [Fact]
    public void TruncateExcerpt_NullOrShort_PassesThroughUnchanged()
    {
        Assert.Null(AnnouncementPayloadFactory.TruncateExcerpt(null));
        Assert.Equal("", AnnouncementPayloadFactory.TruncateExcerpt(""));
        Assert.Equal("A short excerpt.", AnnouncementPayloadFactory.TruncateExcerpt("A short excerpt."));
    }

    [Fact]
    public void TruncateExcerpt_ExactlyAtLimit_IsUnchanged()
    {
        var exact = new string('a', Max);
        Assert.Equal(exact, AnnouncementPayloadFactory.TruncateExcerpt(exact));
    }

    [Fact]
    public void TruncateExcerpt_LongText_CutsAtWordBoundaryWithEllipsis()
    {
        // Repeating words guarantee the cap lands mid-word somewhere past a boundary.
        var text = string.Join(" ", Enumerable.Repeat("wordhere", 60)); // 539 chars
        var result = AnnouncementPayloadFactory.TruncateExcerpt(text)!;

        Assert.EndsWith("…", result);
        Assert.True(result.Length <= Max + 1, $"Length was {result.Length}"); // content ≤ cap, plus the ellipsis
        var withoutEllipsis = result[..^1];
        Assert.False(withoutEllipsis.EndsWith(' '), "The excerpt ends with a space");
        // No chopped token: every space-separated chunk must be a full "wordhere".
        var words = withoutEllipsis.Split(' ');
        Assert.NotEmpty(words);
        Assert.All(words, w => Assert.Equal("wordhere", w));
    }

    [Fact]
    public void TruncateExcerpt_TrimsTrailingPunctuationBeforeEllipsis()
    {
        // Force the word boundary to land right after "sentence," so the comma would otherwise
        // render as ",…".
        var head = new string('a', Max - 12); // leaves room for " sentence, x…"
        var text = $"{head} sentence, extended well past the cap so truncation must kick in";
        var result = AnnouncementPayloadFactory.TruncateExcerpt(text)!;

        Assert.EndsWith("…", result);
        Assert.DoesNotContain(",…", result);
        Assert.False(result[..^1].EndsWith(','), "The excerpt ends with a comma before the ellipsis");
    }

    [Fact]
    public void TruncateExcerpt_SingleUnbrokenToken_HardCutsAtLimit()
    {
        // e.g. a giant URL with no whitespace — no boundary to back up to.
        var url = "https://example.com/" + new string('x', 500);
        var result = AnnouncementPayloadFactory.TruncateExcerpt(url)!;

        Assert.EndsWith("…", result);
        Assert.Equal(Max + 1, result.Length);
        Assert.Equal(url[..Max].TrimEnd('/'), result[..^1]);
    }

    [Fact]
    public void FromPost_TruncatesLongExcerpt_AndLeavesShortOnesAlone()
    {
        var longPost = Post(excerpt: string.Join(" ", Enumerable.Repeat("paragraph", 100)));
        var shortPost = Post(excerpt: "A short excerpt.");

        var excerptLength = AnnouncementPayloadFactory.FromPost(longPost).Excerpt!.Length;
        Assert.True(excerptLength <= Max + 1, $"Length was {excerptLength}");
        Assert.EndsWith("…", AnnouncementPayloadFactory.FromPost(longPost).Excerpt);
        Assert.Equal("A short excerpt.", AnnouncementPayloadFactory.FromPost(shortPost).Excerpt);
    }

    [Fact]
    public void CreateTestMessage_ExcerptIsWithinCap()
    {
        var payload = AnnouncementPayloadFactory.CreateTestMessage(DateTimeOffset.UtcNow);
        Assert.True(payload.Excerpt!.Length <= Max, $"Length was {payload.Excerpt.Length}");
    }

    private static AnnouncedBlogPost Post(string? excerpt) => new()
    {
        PlatformPostId = Guid.NewGuid(),
        Url = "https://blog.example/a",
        Title = "A Post",
        PublishedAtUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc),
        Fingerprint = "fp",
        FirstSeenUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc),
        Excerpt = excerpt,
    };
}
