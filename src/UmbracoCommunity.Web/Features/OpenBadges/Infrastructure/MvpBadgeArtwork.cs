using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using UmbracoCommunity.Web.Features.OpenBadges.Configuration;

namespace UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;

/// <summary>
/// The MVP badge artwork, one PNG per year with the year drawn in. A year with designed artwork, an embedded resource
/// named <c>Features/OpenBadges/Assets/mvp-{year}.png</c>, uses that. Any other year is composed from
/// <c>mvp-template.png</c> (the 2026 artwork with its year covered) and <c>mvp-digits.png</c> (the digits 0-9 in the
/// badge's font, Lato Bold), so new years need no new files. The images are resized to
/// <see cref="OpenBadgesOptions.ImageSize"/> once and kept in memory. Which years are issued at all is up to
/// <see cref="MvpBadgeService"/>.
/// </summary>
public sealed class MvpBadgeArtwork
{
    private const string ResourcePrefix = "UmbracoCommunity.Web.Features.OpenBadges.Assets.mvp-";
    private const string TemplateResource = ResourcePrefix + "template.png";
    private const string DigitsResource = ResourcePrefix + "digits.png";

    // The digits sprite: one cell per digit, 0 to 9, with the glyph drawn from a pen position DigitPenX into its cell.
    private const int DigitCellWidth = 40;
    private const int DigitPenX = 4;

    // Lato Bold at 51px, as on the 2026 artwork: every digit is this wide and digit pairs have no kerning, so a year
    // laid out digit by digit matches the year set as text.
    private const double DigitAdvance = 29.578125;

    // Where the year sits on the 738px template: centred on this x, with the sprite's top edge on this y.
    private const double YearCentreX = 369;
    private const int YearTop = 470;

    private readonly Assembly _assembly;
    private readonly int _imageSize;
    private readonly ConcurrentDictionary<int, Lazy<byte[]?>> _images = new();

    public MvpBadgeArtwork(IOptions<OpenBadgesOptions> options)
        : this(typeof(MvpBadgeArtwork).Assembly, options.Value.ImageSize)
    {
    }

    internal MvpBadgeArtwork(Assembly assembly, int imageSize)
    {
        _assembly = assembly;
        _imageSize = imageSize;
    }

    /// <summary>Whether <paramref name="year"/> has designed artwork, rather than artwork composed from the template.</summary>
    public bool HasDesign(int year) => _assembly.GetManifestResourceInfo(ResourceName(year)) is not null;

    /// <summary>Whether artwork can be drawn for <paramref name="year"/>: designed, or a four-digit year to compose.</summary>
    public bool CanDraw(int year) => HasDesign(year) || year is >= 1000 and <= 9999;

    /// <summary>The badge image for <paramref name="year"/> as PNG bytes, or null when it can't be drawn.</summary>
    public byte[]? GetPng(int year) =>
        CanDraw(year) ? _images.GetOrAdd(year, y => new Lazy<byte[]?>(() => Load(y))).Value : null;

    private byte[]? Load(int year)
    {
        using var image = HasDesign(year) ? LoadResource(ResourceName(year)) : Compose(year);
        if (image is null)
        {
            return null;
        }

        if (_imageSize > 0 && (image.Width != _imageSize || image.Height != _imageSize))
        {
            image.Mutate(x => x.Resize(new ResizeOptions
            {
                Size = new Size(_imageSize, _imageSize),
                Mode = ResizeMode.Max,
                Sampler = KnownResamplers.Lanczos3,
            }));
        }

        using var output = new MemoryStream();
        image.Save(output, new PngEncoder { ColorType = PngColorType.RgbWithAlpha });
        return output.ToArray();
    }

    /// <summary>
    /// The full-size artwork for <paramref name="year"/> composed from the template and digits, ignoring any designed
    /// artwork. Null when the parts are missing or the year isn't four digits.
    /// </summary>
    internal Image<Rgba32>? Compose(int year)
    {
        if (year is < 1000 or > 9999)
        {
            return null;
        }

        var template = LoadResource(TemplateResource);
        using var digits = LoadResource(DigitsResource);
        if (template is null || digits is null)
        {
            template?.Dispose();
            return null;
        }

        var text = year.ToString(CultureInfo.InvariantCulture);

        // Centre the ink, not the advance widths, as the year on the designed artwork is: from the left edge of the
        // first digit's glyph to the right edge of the last one, relative to the first pen position.
        var inkStart = InkLeft(digits, text[0] - '0') - DigitPenX;
        var inkEnd = ((text.Length - 1) * DigitAdvance) + InkRight(digits, text[^1] - '0') - DigitPenX;
        var firstPen = YearCentreX - ((inkStart + inkEnd) / 2);

        for (var i = 0; i < text.Length; i++)
        {
            var digit = text[i] - '0';
            using var glyph = digits.Clone(c => c.Crop(new Rectangle(digit * DigitCellWidth, 0, DigitCellWidth, digits.Height)));
            var x = (int)Math.Round(firstPen + (i * DigitAdvance)) - DigitPenX;
            template.Mutate(c => c.DrawImage(glyph, new Point(x, YearTop), 1f));
        }

        return template;
    }

    /// <summary>The first column of <paramref name="digit"/>'s cell with any ink, relative to the cell.</summary>
    private static int InkLeft(Image<Rgba32> digits, int digit)
    {
        for (var x = 0; x < DigitCellWidth; x++)
        {
            if (ColumnHasInk(digits, (digit * DigitCellWidth) + x))
            {
                return x;
            }
        }

        return DigitPenX;
    }

    /// <summary>One past the last column of <paramref name="digit"/>'s cell with any ink, relative to the cell.</summary>
    private static int InkRight(Image<Rgba32> digits, int digit)
    {
        for (var x = DigitCellWidth - 1; x >= 0; x--)
        {
            if (ColumnHasInk(digits, (digit * DigitCellWidth) + x))
            {
                return x + 1;
            }
        }

        return DigitPenX;
    }

    private static bool ColumnHasInk(Image<Rgba32> image, int x)
    {
        for (var y = 0; y < image.Height; y++)
        {
            if (image[x, y].A > 0)
            {
                return true;
            }
        }

        return false;
    }

    private Image<Rgba32>? LoadResource(string name)
    {
        using var stream = _assembly.GetManifestResourceStream(name);
        return stream is null ? null : Image.Load<Rgba32>(stream);
    }

    private static string ResourceName(int year) => $"{ResourcePrefix}{year}.png";
}
