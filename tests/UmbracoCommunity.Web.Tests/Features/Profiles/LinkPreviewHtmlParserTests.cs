using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class LinkPreviewHtmlParserTests
{
    private static readonly Uri Page = new("https://example.org/blog/post");

    [Fact]
    public void Reads_the_share_image_title_and_icon_resolving_relative_addresses()
    {
        const string html = """
            <html><head>
            <title>Fallback title</title>
            <meta property="og:title" content="Shared &amp; titled">
            <meta property="og:image" content="/img/cover.png">
            <link rel="shortcut icon" href="/icons/site.png">
            </head><body></body></html>
            """;

        var preview = LinkPreviewHtmlParser.Parse(html, Page);

        Assert.Equal(LinkPreviewStatus.Available, preview.Status);
        Assert.Equal("Shared & titled", preview.Title);
        Assert.Equal("https://example.org/img/cover.png", preview.ImageUrl);
        Assert.Equal("https://example.org/icons/site.png", preview.FaviconUrl);
    }

    [Fact]
    public void A_page_without_a_share_image_still_gets_its_favicon()
    {
        var preview = LinkPreviewHtmlParser.Parse("<html><head><title>Plain</title></head></html>", Page);

        Assert.Null(preview.ImageUrl);
        Assert.Equal("Plain", preview.Title);
        Assert.Equal("https://example.org/favicon.ico", preview.FaviconUrl);
    }

    [Fact]
    public void Images_that_are_not_https_are_dropped()
    {
        const string html = """<head><meta property="og:image" content="http://example.org/a.png"><link rel="icon" href="data:image/png;base64,AAAA"></head>""";

        var preview = LinkPreviewHtmlParser.Parse(html, Page);

        Assert.Null(preview.ImageUrl);
        Assert.Equal("https://example.org/favicon.ico", preview.FaviconUrl);
    }

    [Fact]
    public void Reads_the_share_description_falling_back_to_the_plain_description()
    {
        const string withShare = """<head><meta name="description" content="Plain"><meta property="og:description" content="Shared &amp; described"></head>""";
        const string plainOnly = """<head><meta name="description" content="  Plain words  "></head>""";

        Assert.Equal("Shared & described", LinkPreviewHtmlParser.Parse(withShare, Page).Description);
        Assert.Equal("Plain words", LinkPreviewHtmlParser.Parse(plainOnly, Page).Description);
        Assert.Null(LinkPreviewHtmlParser.Parse("<head></head>", Page).Description);
    }

    [Fact]
    public void The_share_description_wins_over_an_earlier_twitter_description()
    {
        // As GitHub sends a pull request: twitter:description first and encoded once more than og:description.
        const string html = """
            <html><head>
            <meta name="description" content="Contribute to a repository on GitHub.">
            <meta name="twitter:description" content="Members choose what their profile&amp;amp;#39;s Highlights show">
            <meta property="og:description" content="Members choose what their profile&amp;#39;s Highlights show">
            </head><body></body></html>
            """;

        Assert.Equal("Members choose what their profile's Highlights show", LinkPreviewHtmlParser.Parse(html, Page).Description);
    }

    [Fact]
    public void A_twitter_description_is_used_when_there_is_no_share_description()
    {
        const string html = """
            <html><head>
            <meta name="description" content="Plain description.">
            <meta name="twitter:description" content="Twitter&#39;s description.">
            </head><body></body></html>
            """;

        Assert.Equal("Twitter's description.", LinkPreviewHtmlParser.Parse(html, Page).Description);
    }

    [Fact]
    public void A_long_description_is_cut()
    {
        var html = $"""<head><meta property="og:description" content="{new string('a', 1000)}"></head>""";

        Assert.Equal(300, LinkPreviewHtmlParser.Parse(html, Page).Description?.Length);
    }

    [Fact]
    public void A_feed_is_named_after_its_own_title_even_in_cdata()
    {
        const string atom = """
            <?xml version="1.0"?>
            <feed xmlns="http://www.w3.org/2005/Atom"><title type="text"><![CDATA[Octo's &amp; blog]]></title>
            <entry><title>First post</title></entry></feed>
            """;

        var preview = LinkPreviewHtmlParser.ParseFeed(atom, Page);

        Assert.Equal(LinkPreviewStatus.Available, preview.Status);
        Assert.Equal("Octo's & blog", preview.Title);
        Assert.Equal("https://example.org/favicon.ico", preview.FaviconUrl);
    }

    [Fact]
    public void A_feed_without_a_title_is_still_available()
    {
        Assert.Equal(
            new LinkPreview(LinkPreviewStatus.Available, null, null, "https://example.org/favicon.ico"),
            LinkPreviewHtmlParser.ParseFeed("<rss><channel></channel></rss>", Page));
    }
}
