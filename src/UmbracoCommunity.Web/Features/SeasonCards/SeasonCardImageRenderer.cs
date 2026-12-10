using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Renders a card's share image: a 1200×630 PNG with the animal on a light panel against the site's dark blue, drawn
/// with <see cref="SvgShapeRenderer"/> (no drawing library needed, since a sanitised card is only simple shapes) and
/// encoded with ImageSharp. The PNG carries machine-readable disclosure that the picture was made by a model: an XMP
/// packet (<see cref="DisclosureXmp"/>) in an <c>iTXt</c> chunk with the keyword <see cref="XmpKeyword"/>. There is
/// no text in the image; the share page's title and description carry the words.
/// </summary>
public static class SeasonCardImageRenderer
{
    public const int Width = 1200;
    public const int Height = 630;

    /// <summary>The keyword XMP uses for its PNG <c>iTXt</c> chunk (XMP Specification Part 3).</summary>
    public const string XmpKeyword = "XML:com.adobe.xmp";

    /// <summary>IPTC's digital source type for media made by a trained model.</summary>
    public const string TrainedAlgorithmicMedia = "http://cv.iptc.org/newscodes/digitalsourcetype/trainedAlgorithmicMedia";

    public const string IptcExtensionNamespace = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";

    /// <summary>The XMP packet put in every share image.</summary>
    public static readonly string DisclosureXmp =
        "<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>" +
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" +
        "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
        $"<rdf:Description rdf:about=\"\" xmlns:Iptc4xmpExt=\"{IptcExtensionNamespace}\">" +
        $"<Iptc4xmpExt:DigitalSourceType>{TrainedAlgorithmicMedia}</Iptc4xmpExt:DigitalSourceType>" +
        "</rdf:Description>" +
        "</rdf:RDF>" +
        "</x:xmpmeta>" +
        "<?xpacket end=\"r\"?>";

    private const int PanelSize = 570;
    private const int ArtSize = 530;

    private static readonly Vector3 Dark = Hex("#1b264f");
    private static readonly Vector3 Smoke = Hex("#f1f0ee");
    private static readonly Vector3 Pink = Hex("#f5c1bc");
    private static readonly Vector3 Yellow = Hex("#fad634");
    private static readonly Vector3 Blue = Hex("#283a97");

    public static byte[] Render(string sanitisedSvg)
    {
        var canvas = new RgbCanvas(Width, Height, Dark);
        var all = new RectangleBounds(0, 0, Width, Height);

        // Flat brand shapes around the panel.
        canvas.Fill([Circle(1110, 70, 150)], Yellow, 1, all);
        canvas.Fill([Circle(90, 590, 170)], Pink, 1, all);
        canvas.Fill([Circle(1040, 600, 90)], Blue, 1, all);

        var panelLeft = (Width - PanelSize) / 2;
        var panelTop = (Height - PanelSize) / 2;
        canvas.Fill([RoundedSquare(panelLeft, panelTop, PanelSize, 40)], Smoke, 1, all);

        var artLeft = (Width - ArtSize) / 2;
        var artTop = (Height - ArtSize) / 2;
        var placement = Matrix3x2.CreateScale(ArtSize / 400f) * Matrix3x2.CreateTranslation(artLeft, artTop);
        SvgShapeRenderer.Draw(sanitisedSvg, canvas, placement, new RectangleBounds(artLeft, artTop, artLeft + ArtSize, artTop + ArtSize));

        using var image = Image.LoadPixelData<Rgb24>(canvas.ToRgbBytes(), Width, Height);
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return PngBadgeBaker.AddTextChunk(output.ToArray(), XmpKeyword, DisclosureXmp);
    }

    private static Vector2[] Circle(float cx, float cy, float r) =>
        [.. Enumerable.Range(0, 180).Select(i => new Vector2(cx + (r * MathF.Cos(i * MathF.PI / 90)), cy + (r * MathF.Sin(i * MathF.PI / 90))))];

    private static List<Vector2> RoundedSquare(float left, float top, float size, float radius)
    {
        var points = new List<Vector2>();
        (float X, float Y, float Start)[] corners =
        [
            (left + size - radius, top + radius, -MathF.PI / 2),
            (left + size - radius, top + size - radius, 0),
            (left + radius, top + size - radius, MathF.PI / 2),
            (left + radius, top + radius, MathF.PI),
        ];
        foreach (var (x, y, start) in corners)
        {
            for (var i = 0; i <= 12; i++)
            {
                var angle = start + (MathF.PI / 2 * i / 12);
                points.Add(new Vector2(x + (radius * MathF.Cos(angle)), y + (radius * MathF.Sin(angle))));
            }
        }

        return points;
    }

    private static Vector3 Hex(string hex)
    {
        SeasonCardPalette.TryParseHex(hex, out var r, out var g, out var b);
        return new Vector3(r / 255f, g / 255f, b / 255f);
    }
}
