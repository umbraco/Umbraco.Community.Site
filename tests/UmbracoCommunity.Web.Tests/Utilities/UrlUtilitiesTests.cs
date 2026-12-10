using Microsoft.AspNetCore.Http;
using Moq;
using Umbraco.Cms.Core.Routing;
using UmbracoCommunity.Web.Utilities;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Utilities;

public class UrlUtilitiesTests
{
    private static UrlUtilities Create(bool withRequest = true)
    {
        var accessor = new Mock<IHttpContextAccessor>();
        if (withRequest)
        {
            var context = new DefaultHttpContext();
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("community.example");
            accessor.Setup(a => a.HttpContext).Returns(context);
        }

        return new UrlUtilities(Mock.Of<IPublishedUrlProvider>(), accessor.Object);
    }

    [Theory]
    // A site path gets the request's scheme and host, on every OS (on Linux "/path" also parses as a file:// URI).
    [InlineData("/wrapped/AbCdEfGhIjKlMnOpQrSt-_.png", "https://community.example/wrapped/AbCdEfGhIjKlMnOpQrSt-_.png")]
    [InlineData("/media/abc/photo.jpg?width=1200&height=630", "https://community.example/media/abc/photo.jpg?width=1200&height=630")]
    [InlineData("/", "https://community.example/")]
    // Protocol-relative: the other host, with the request's scheme.
    [InlineData("//cdn.example/image.png", "https://cdn.example/image.png")]
    // Already absolute web addresses are kept as they are.
    [InlineData("https://avatars.githubusercontent.com/u/1?v=4", "https://avatars.githubusercontent.com/u/1?v=4")]
    [InlineData("http://example.com/a", "http://example.com/a")]
    // A path without a leading slash is relative to the site root.
    [InlineData("blog/post", "https://community.example/blog/post")]
    public void Makes_web_addresses_absolute(string url, string expected)
    {
        Assert.Equal(expected, Create().MakeAbsoluteUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/png;base64,AAAA")]
    public void Anything_that_isnt_a_web_address_gives_nothing(string? url)
    {
        Assert.Null(Create().MakeAbsoluteUrl(url));
    }

    [Fact]
    public void A_relative_url_without_a_request_gives_nothing_but_an_absolute_one_is_kept()
    {
        var urls = Create(withRequest: false);

        Assert.Null(urls.MakeAbsoluteUrl("/wrapped/x.png"));
        Assert.Equal("https://example.com/a", urls.MakeAbsoluteUrl("https://example.com/a"));
    }
}
