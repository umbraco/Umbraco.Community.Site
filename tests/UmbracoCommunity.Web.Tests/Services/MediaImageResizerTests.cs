using FluentAssertions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Middleware;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Imaging.ImageSharp.Media;
using UmbracoCommunity.Web.Services;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Services;

public class MediaImageResizerTests
{
    private const string Key = "c2VjcmV0LWtleS1mb3ItdGVzdHMtb25seS0xMjM0NTY3ODkwYWJjZGVmZ2hpamtsbW5vcA==";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Resize_NoUrl_ReturnsItUnchanged(string? url)
    {
        Resizer().Resize(url, 720).Should().Be(url);
    }

    [Theory]
    [InlineData("https://example.com/media/profile-timeline/a.jpg")]
    [InlineData("//example.com/media/profile-timeline/a.jpg")]
    [InlineData("/api/feed-submission/image-proxy?url=https%3A%2F%2Fexample.com%2Fa.png")]
    [InlineData("/community-blog-images/a.jpg")]
    [InlineData("/mediafiles/a.jpg")]
    [InlineData("media/profile-timeline/a.jpg")]
    public void Resize_NotInTheMediaFileSystem_ReturnsItUnchanged(string url)
    {
        Resizer().Resize(url, 720).Should().Be(url);
    }

    [Fact]
    public void Resize_Svg_ReturnsItUnchanged()
    {
        Resizer().Resize("/media/profile-activity/a.svg", 720).Should().Be("/media/profile-activity/a.svg");
    }

    [Fact]
    public void Resize_AnImageSharpAddressAlready_ReturnsItUnchanged()
    {
        const string url = "/media/profile-timeline/a.jpg?width=100&hmac=abc";

        Resizer().Resize(url, 720).Should().Be(url);
    }

    [Theory]
    [InlineData("/media/profile-timeline/a.jpg")]
    [InlineData("/media/profile-timeline/a.png")]
    [InlineData("/MEDIA/profile-timeline/a.JPG")]
    public void Resize_JpegOrPng_ShrinksWithoutEnlargingAndConvertsToWebp(string url)
    {
        var query = Query(Resizer().Resize(url, 720));

        query["width"].ToString().Should().Be("720");
        query.Should().NotContainKey("height");
        query["rmode"].ToString().Should().Be("min");
        query["format"].ToString().Should().Be("webp");
        query["quality"].ToString().Should().Be(MediaImageResizer.Quality.ToString());
    }

    [Fact]
    public void Resize_WithHeight_AsksForBoth()
    {
        var query = Query(Resizer().Resize("/media/profile-activity/a.png", 192, 128));

        query["width"].ToString().Should().Be("192");
        query["height"].ToString().Should().Be("128");
        query["rmode"].ToString().Should().Be("min");
    }

    [Fact]
    public void Resize_Gif_KeepsItsFormatSoAnimationsSurvive()
    {
        var resized = Resizer().Resize("/media/profile-timeline/a.gif", 720);

        var query = Query(resized);
        query["width"].ToString().Should().Be("720");
        query.Should().NotContainKey("format");
        query.Should().NotContainKey("quality");
    }

    [Fact]
    public void Resize_Webp_IsResizedWithoutAFormatChange()
    {
        var query = Query(Resizer().Resize("/media/profile-timeline/a.webp", 720));

        query["width"].ToString().Should().Be("720");
        query.Should().NotContainKey("format");
    }

    [Fact]
    public void Resize_UrlWithAQuery_AppendsTheCommands()
    {
        var resized = Resizer().Resize("/media/profile-timeline/a.jpg?v=2", 720);

        resized.Should().StartWith("/media/profile-timeline/a.jpg?v=2&");
        resized!.Count(c => c == '?').Should().Be(1);
        Query(resized)["width"].ToString().Should().Be("720");
    }

    [Fact]
    public void Resize_WithAKey_SignsTheAddress()
    {
        var (generator, authorization) = RealGenerator(Key);
        var resizer = new MediaImageResizer(generator, MediaFileSystem());

        var resized = resizer.Resize("/media/profile-timeline/a.jpg", 720)!;

        var hmac = Query(resized)["hmac"].ToString();
        hmac.Should().NotBeNullOrEmpty();
        var unsigned = resized[..resized.IndexOf("&hmac=", StringComparison.Ordinal)];
        authorization.ComputeHMAC(unsigned, CommandHandling.None).Should().Be(hmac);
    }

    [Fact]
    public void Resize_WithoutAKey_LeavesTheAddressUnsigned()
    {
        var (generator, _) = RealGenerator(string.Empty);

        var resized = new MediaImageResizer(generator, MediaFileSystem()).Resize("/media/profile-timeline/a.jpg", 720);

        Query(resized).Should().NotContainKey("hmac");
    }

    [Fact]
    public void Resize_WhenTheGeneratorGivesNothing_ReturnsTheStoredAddress()
    {
        var resizer = new MediaImageResizer(Mock.Of<IImageUrlGenerator>(), MediaFileSystem());

        resizer.Resize("/media/profile-timeline/a.jpg", 720).Should().Be("/media/profile-timeline/a.jpg");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Resize_WidthNotPositive_Throws(int width)
    {
        var act = () => Resizer().Resize("/media/a.jpg", width);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static MediaImageResizer Resizer() => new(RealGenerator(Key).Generator, MediaFileSystem());

    private static IFileSystem MediaFileSystem()
    {
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.Setup(f => f.GetUrl(It.IsAny<string>())).Returns((string path) => "/media/" + path.TrimStart('/'));
        return fileSystem.Object;
    }

    /// <summary>Umbraco's own generator, signing with <paramref name="key"/> as the site does.</summary>
    private static (IImageUrlGenerator Generator, RequestAuthorizationUtilities Authorization) RealGenerator(string key)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddImageSharp(options => options.HMACSecretKey = key.Length == 0 ? [] : Convert.FromBase64String(key));
        var provider = services.BuildServiceProvider();
        var authorization = provider.GetRequiredService<RequestAuthorizationUtilities>();
        var options = provider.GetRequiredService<IOptions<ImageSharpMiddlewareOptions>>();
        return (new ImageSharpImageUrlGenerator(options.Value.Configuration, authorization, options), authorization);
    }

    private static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> Query(string? url)
    {
        url.Should().NotBeNull();
        var start = url!.IndexOf('?');
        return start < 0 ? [] : QueryHelpers.ParseQuery(url[start..]);
    }
}
