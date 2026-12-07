using System.Xml.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Feeds.CommunityBlogs;

public class CommunityBlogsFeedControllerTests
{
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    private static XDocument RenderFeed(params CommunityBlogPost[] posts)
    {
        var service = new Mock<ICommunityBlogsService>();
        service.Setup(s => s.GetData()).Returns(new CommunityBlogsData(posts, DateTimeOffset.UtcNow));

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("community.example");
        httpContext.Request.Path = "/feeds/community-blogs.xml";

        var controller = new CommunityBlogsFeedController(service.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var file = controller.Index().Should().BeOfType<FileContentResult>().Subject;
        using var stream = new MemoryStream(file.FileContents);
        return XDocument.Load(stream); // throws if the XML isn't well-formed
    }

    private static CommunityBlogPost Post(string id, params CommunityBlogAuthor[] authors) =>
        new(id, "Title " + id, "https://blog.example/" + id, null, null, DateTimeOffset.Parse("2026-12-05T00:00:00Z"), authors);

    [Fact]
    public void Each_author_gets_a_creator_element_in_order()
    {
        var doc = RenderFeed(Post("a",
            new CommunityBlogAuthor("Bernadet Goey", null, "https://24days.in/umbraco-cms/authors/bernadet-goey"),
            new CommunityBlogAuthor("Dutch Umbraco Alliance & <Friends>", null, null)));

        doc.Descendants("item").Single().Elements(Dc + "creator").Select(e => e.Value)
            .Should().Equal("Bernadet Goey", "Dutch Umbraco Alliance & <Friends>");
    }

    [Fact]
    public void A_post_without_authors_has_no_creator()
    {
        var doc = RenderFeed(Post("a"));

        doc.Descendants("item").Single().Elements(Dc + "creator").Should().BeEmpty();
    }
}
