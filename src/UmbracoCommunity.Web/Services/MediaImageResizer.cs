using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.Models;

namespace UmbracoCommunity.Web.Services;

/// <inheritdoc />
/// <remarks>
/// <see cref="IImageUrlGenerator"/> adds the <c>hmac</c> command when <c>Umbraco:CMS:Imaging:HMACSecretKey</c> is set,
/// so the URLs pass ImageSharp.Web's request authorization. Resizing uses ImageSharp's <c>min</c> mode: with only a width
/// it keeps the picture's shape, and with a width and height the shortest side reaches its size (a "cover" fit); in both
/// cases a picture already smaller than asked is returned at its own size rather than enlarged.
/// GIFs keep their format, so an animated GIF stays a GIF rather than going through WebP's animation encoder.
/// </remarks>
public sealed class MediaImageResizer : IMediaImageResizer
{
    /// <summary>The quality of a picture converted to WebP, as <see cref="ImageUrlBuilder"/> uses.</summary>
    public const int Quality = 85;

    private const string WebpFormat = "webp";

    private readonly IImageUrlGenerator _imageUrlGenerator;
    private readonly string _mediaRootUrl;

    public MediaImageResizer(IImageUrlGenerator imageUrlGenerator, IFileSystem mediaFileSystem)
    {
        _imageUrlGenerator = imageUrlGenerator;

        // "/media/" for the physical file system and the Azure blob providers alike.
        var root = mediaFileSystem.GetUrl(string.Empty);
        _mediaRootUrl = root.EndsWith('/') ? root : root + "/";
    }

    public string? Resize(string? url, int width, int? height = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        if (height is { } h)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(h);
        }

        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith(_mediaRootUrl, StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        var queryStart = url.IndexOfAny(['?', '#']);
        var path = queryStart < 0 ? url : url[..queryStart];
        if (queryStart >= 0 && url[queryStart..].Contains("hmac=", StringComparison.OrdinalIgnoreCase))
        {
            // Already an ImageSharp address: adding commands would leave it with two signatures.
            return url;
        }

        var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (extension == "svg")
        {
            return url;
        }

        var isGif = extension == "gif";
        var options = new ImageUrlGenerationOptions(url)
        {
            Width = width,
            Height = height,
            ImageCropMode = ImageCropMode.Min,
            Format = isGif || extension == WebpFormat ? null : WebpFormat,
            Quality = isGif ? null : Quality,
        };

        return _imageUrlGenerator.GetImageUrl(options) ?? url;
    }
}
