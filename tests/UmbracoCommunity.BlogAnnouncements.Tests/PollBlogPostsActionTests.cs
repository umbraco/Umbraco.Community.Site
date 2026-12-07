using FluentAssertions;
using UmbracoCommunity.BlogAnnouncements.Automate;
using Xunit;

namespace UmbracoCommunity.BlogAnnouncements.Tests;

public class PollBlogPostsActionTests
{
    [Theory]
    [InlineData("Bernadet Goey & Dutch Umbraco Alliance", "Bernadet Goey", "Bernadet Goey & Dutch Umbraco Alliance")]
    [InlineData(null, "Jane", "Jane")] // a cache file written before posts had an author list
    [InlineData(" ", "Jane", "Jane")]
    [InlineData(null, null, null)]
    public void AuthorLine_prefers_every_authors_name(string? authorNames, string? authorName, string? expected)
    {
        PollBlogPostsAction.AuthorLine(authorNames, authorName).Should().Be(expected);
    }

    [Fact]
    public void AuthorLine_fits_the_tracking_store_column()
    {
        var line = PollBlogPostsAction.AuthorLine(new string('a', 600), null)!;

        line.Length.Should().Be(512);
        line.Should().EndWith("…");
    }
}
