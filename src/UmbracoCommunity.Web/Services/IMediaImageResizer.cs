namespace UmbracoCommunity.Web.Services;

/// <summary>
/// Resizes a picture stored in the media file system at display time, through Umbraco's ImageSharp middleware, for
/// pictures that are only known by their address (not a media item), such as the stored copies behind profile
/// timeline cards. The stored address itself never changes: only the address handed to the browser asks for a size.
/// </summary>
public interface IMediaImageResizer
{
    /// <summary>
    /// A signed ImageSharp address for <paramref name="url"/> at most <paramref name="width"/> pixels wide (and, with
    /// <paramref name="height"/>, just large enough to cover a box of that size). A picture smaller than that is never
    /// enlarged. JPEG and PNG pictures are served as WebP; GIF and WebP keep their own format. Anything that isn't a
    /// picture in the media file system (null, a remote or other local address, an SVG, an address that already asks
    /// ImageSharp for something) is returned unchanged.
    /// </summary>
    string? Resize(string? url, int width, int? height = null);
}
