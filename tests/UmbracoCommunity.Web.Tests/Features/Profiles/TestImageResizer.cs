using Moq;
using UmbracoCommunity.Web.Services;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

internal static class TestImageResizer
{
    /// <summary>Hands every address back as it is, so tests can compare API answers with the stored addresses.</summary>
    public static IMediaImageResizer Unchanged()
    {
        var resizer = new Mock<IMediaImageResizer>();
        resizer
            .Setup(r => r.Resize(It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int?>()))
            .Returns((string? url, int _, int? _) => url);
        return resizer.Object;
    }

    /// <summary>Marks every address it resizes with <c>?w={width}</c>, so a test can see a picture went through it.</summary>
    public static IMediaImageResizer Marking()
    {
        var resizer = new Mock<IMediaImageResizer>();
        resizer
            .Setup(r => r.Resize(It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int?>()))
            .Returns((string? url, int width, int? _) => url == null ? null : $"{url}?w={width}");
        return resizer.Object;
    }
}
