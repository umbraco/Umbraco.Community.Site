using System.Globalization;
using System.Numerics;
using System.Xml.Linq;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>Where the model would hide the Umbraco "U" in its drawing (see <see cref="SeasonCardLogo"/>).</summary>
/// <param name="X">The centre of the U, across the 400×400 canvas.</param>
/// <param name="Y">The centre of the U, down the 400×400 canvas.</param>
/// <param name="Size">The width of the U on the canvas.</param>
/// <param name="Colour">A palette colour (<see cref="SeasonCardPalette"/>).</param>
public sealed record SeasonCardLogoPlacement(double? X, double? Y, double? Size, string? Colour);

/// <summary>
/// Hides a small Umbraco "U" in every new card's drawing, as an easter egg. The model only says where
/// (<see cref="SeasonCardLogoPlacement"/>); the code draws the official letterform, so it is always right. The placement
/// is clamped to <see cref="MinSize"/>–<see cref="MaxSize"/> wide and kept whole inside the canvas; a missing or broken
/// placement uses <see cref="DefaultX"/>/<see cref="DefaultY"/>/<see cref="DefaultSize"/>. The colour must be a palette
/// colour that stands out a little from what is drawn behind it (measured by rendering the drawing), otherwise the
/// palette colour closest to a gentle <see cref="TargetContrast"/> is used. The U is added as the drawing's last element,
/// so it is on top, and the result still passes <see cref="SeasonCardSvgSanitizer"/>.
/// </summary>
public static class SeasonCardLogo
{
    /// <summary>
    /// The U of the Umbraco logo (the letter only, without the circle), from the site's logo file, moved so the U's
    /// top-left is at 0,0. It is <see cref="NaturalWidth"/> by <see cref="NaturalHeight"/>.
    /// </summary>
    public const string PathData =
        "M14.1875 18.7127C12.2461 18.7724 10.3046 18.5932 8.408 18.19C7.0042 17.9062 5.8243 16.9654 5.2419 15.6512C4.6744 14.3519 4.4056 12.3357 4.4205 9.6177C4.4355 8.199 4.5251 6.7802 4.6893 5.3764C4.8536 4.0024 5.0179 2.8674 5.1672 1.9714L5.3315 1.0902C5.3315 1.0604 5.3315 1.0454 5.3315 1.0156C5.3315 0.7617 5.1523 0.5526 4.9134 0.5078L1.6875 0H1.6427C1.4038 0 1.2096 0.1643 1.1499 0.3883C1.0902 0.5974 1.0603 0.7467 0.9707 1.2396C0.7915 2.1954 0.6123 3.1213 0.4331 4.4654C0.2389 5.9289 0.1194 7.4074 0.0746 8.8859C0 9.9164 0 10.9469 0.0746 11.9773C0.1493 14.7103 0.6272 16.9056 1.4785 18.5335C2.3297 20.1613 3.8082 21.3411 5.8691 22.058C7.9301 22.7748 10.7975 23.1332 14.4862 23.1183H14.9492C18.638 23.1332 21.5053 22.7897 23.5663 22.058C25.6272 21.3411 27.0908 20.1613 27.957 18.5335C28.8231 16.8907 29.2861 14.7103 29.3608 11.9773C29.4355 10.9469 29.4355 9.9164 29.3608 8.8859C29.316 7.4074 29.1965 5.9289 29.0024 4.4654C28.8082 3.1362 28.6439 2.2103 28.4647 1.2396C28.3751 0.7467 28.3303 0.5974 28.2855 0.3883C28.2258 0.1643 28.0316 0 27.7927 0H27.7031L24.4773 0.5078C24.2383 0.5526 24.0591 0.7617 24.0591 1.0156C24.0591 1.0454 24.0591 1.0604 24.0591 1.0902L24.2383 1.9714C24.4026 2.8674 24.5669 4.0024 24.7312 5.3614C24.8954 6.7653 24.985 8.184 25 9.6028C25.0298 12.3208 24.7461 14.322 24.1786 15.6362C23.6111 16.9355 22.4462 17.8764 21.0573 18.175C19.1607 18.5783 17.2192 18.7575 15.2777 18.6978L14.1875 18.7127Z";

    public const double NaturalWidth = 29.4355;
    public const double NaturalHeight = 23.1332;

    /// <summary>The narrowest and widest the U is drawn, on the 400×400 canvas.</summary>
    public const double MinSize = 14;
    public const double MaxSize = 30;

    /// <summary>Where the U goes when the model gives no usable placement: small, near the bottom-right corner.</summary>
    public const double DefaultX = 368;
    public const double DefaultY = 376;
    public const double DefaultSize = 18;

    /// <summary>The space kept between the U and the canvas edge.</summary>
    public const double EdgeMargin = 4;

    /// <summary>The least contrast (WCAG ratio) a colour needs against what is behind the U to be kept.</summary>
    public const double MinContrast = 1.3;

    /// <summary>The contrast aimed for when the code picks the colour: findable, not loud.</summary>
    public const double TargetContrast = 2;

    private const double Canvas = 400;

    // The card art's own background (.dc-season-card__art), behind anything the drawing leaves open.
    private static readonly Vector3 ArtBackground = new(0xf1 / 255f, 0xf0 / 255f, 0xee / 255f);

    private static readonly XNamespace SvgNs = SeasonCardSvgSanitizer.SvgNamespace;

    /// <summary>
    /// <paramref name="sanitisedSvg"/> with the U added as its last element, or null when the result would be too big
    /// for <see cref="SeasonCardSvgSanitizer"/> (so the model is asked again).
    /// </summary>
    public static string? AddTo(string sanitisedSvg, SeasonCardLogoPlacement? placement)
    {
        var (x, y, size) = Place(placement);
        var scale = size / NaturalWidth;
        var left = x - (size / 2);
        var top = y - (NaturalHeight * scale / 2);
        var colour = ChooseColour(sanitisedSvg, placement?.Colour, left, top, size, NaturalHeight * scale);

        var root = XElement.Parse(sanitisedSvg);

        // The U always counts: make room for it within the element limit by leaving out the last detail drawn.
        while (root.DescendantsAndSelf().Count() >= SeasonCardSvgSanitizer.MaxElements
               && root.Descendants().LastOrDefault(e => !e.HasElements) is { } last)
        {
            last.Remove();
        }

        root.Add(new XElement(
            SvgNs + "path",
            new XAttribute("d", PathData),
            new XAttribute("transform", $"translate({Format(left)} {Format(top)}) scale({Format(scale, "0.#####")})"),
            new XAttribute("fill", colour)));

        var svg = root.ToString(SaveOptions.DisableFormatting);
        return svg.Length <= SeasonCardSvgSanitizer.MaxLength ? svg : null;
    }

    /// <summary>The centre and width of the U: the model's, clamped, or the default spot.</summary>
    public static (double X, double Y, double Size) Place(SeasonCardLogoPlacement? placement)
    {
        if (placement is not { X: { } x, Y: { } y, Size: { } size } || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(size))
        {
            return (DefaultX, DefaultY, DefaultSize);
        }

        size = Math.Clamp(size, MinSize, MaxSize);
        var halfWidth = size / 2;
        var halfHeight = NaturalHeight * (size / NaturalWidth) / 2;
        return (
            Math.Clamp(x, EdgeMargin + halfWidth, Canvas - EdgeMargin - halfWidth),
            Math.Clamp(y, EdgeMargin + halfHeight, Canvas - EdgeMargin - halfHeight),
            size);
    }

    // The model's colour when it is a palette colour that shows against what is drawn behind the U, otherwise the
    // palette colour whose contrast with that is closest to TargetContrast.
    private static string ChooseColour(string sanitisedSvg, string? requested, double left, double top, double width, double height)
    {
        var behind = AverageBehind(sanitisedSvg, left, top, width, height);
        var colour = requested?.Trim().ToLowerInvariant();
        if (colour != null && SeasonCardPalette.Colours.Contains(colour) && Contrast(Rgb(colour), behind) >= MinContrast)
        {
            return colour;
        }

        return SeasonCardPalette.Colours
            .Where(c => Contrast(Rgb(c), behind) >= MinContrast)
            .OrderBy(c => Math.Abs(Contrast(Rgb(c), behind) - TargetContrast))
            .FirstOrDefault() ?? SeasonCardPalette.Colours[0];
    }

    // Renders the drawing at its own size and averages the pixels in the U's box.
    private static Vector3 AverageBehind(string sanitisedSvg, double left, double top, double width, double height)
    {
        var canvas = new RgbCanvas((int)Canvas, (int)Canvas, ArtBackground);
        SvgShapeRenderer.Draw(sanitisedSvg, canvas, Matrix3x2.Identity, new RectangleBounds(0, 0, (int)Canvas, (int)Canvas));
        var pixels = canvas.ToRgbBytes();

        var x0 = Math.Clamp((int)left, 0, (int)Canvas - 1);
        var y0 = Math.Clamp((int)top, 0, (int)Canvas - 1);
        var x1 = Math.Clamp((int)Math.Ceiling(left + width), x0 + 1, (int)Canvas);
        var y1 = Math.Clamp((int)Math.Ceiling(top + height), y0 + 1, (int)Canvas);
        var sum = Vector3.Zero;
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var i = ((y * (int)Canvas) + x) * 3;
                sum += new Vector3(pixels[i], pixels[i + 1], pixels[i + 2]) / 255f;
            }
        }

        return sum / ((x1 - x0) * (y1 - y0));
    }

    /// <summary>The WCAG contrast ratio of two colours (channels 0–1).</summary>
    internal static double Contrast(Vector3 a, Vector3 b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    internal static Vector3 Rgb(string hex)
    {
        SeasonCardPalette.TryParseHex(hex, out var r, out var g, out var b);
        return new Vector3(r / 255f, g / 255f, b / 255f);
    }

    private static double Luminance(Vector3 c)
    {
        static double Channel(float v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return (0.2126 * Channel(c.X)) + (0.7152 * Channel(c.Y)) + (0.0722 * Channel(c.Z));
    }

    private static string Format(double value, string format = "0.###") => value.ToString(format, CultureInfo.InvariantCulture);
}
