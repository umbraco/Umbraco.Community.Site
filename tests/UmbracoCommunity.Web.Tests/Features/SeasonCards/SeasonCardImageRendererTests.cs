using System.Text;
using System.Xml.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardImageRendererTests
{
    private const string Svg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 400\">" +
        "<rect width=\"400\" height=\"400\" fill=\"#39d18c\"/>" +
        "<g transform=\"translate(200 200)\"><circle r=\"100\" fill=\"#f79c37\"/></g>" +
        "<path d=\"M 20 380 l 40 -40 h 20 v 20 q 10 10 20 0 c 5 5 10 5 15 0 a 10 10 0 0 1 20 0 z\" fill=\"#000000\"/>" +
        "<line x1=\"0\" y1=\"0\" x2=\"400\" y2=\"0\" stroke=\"#ffffff\" stroke-width=\"8\"/>" +
        "</svg>";

    [Fact]
    public void The_image_is_a_1200_by_630_png()
    {
        var png = SeasonCardImageRenderer.Render(Svg);

        Assert.True(PngBadgeBaker.IsPng(png));
        using var image = Image.Load<Rgba32>(png);
        Assert.Equal(1200, image.Width);
        Assert.Equal(630, image.Height);
    }

    [Fact]
    public void The_drawing_is_painted_into_the_middle()
    {
        using var image = Image.Load<Rgba32>(SeasonCardImageRenderer.Render(Svg));

        // The circle (orange) is in the centre of the 530px art box; its background (green) fills the box's corners.
        Assert.Equal(new Rgba32(0xf7, 0x9c, 0x37), image[600, 315]);
        Assert.Equal(new Rgba32(0x39, 0xd1, 0x8c), image[340, 120]);

        // Outside the panel: the site's dark blue.
        Assert.Equal(new Rgba32(0x1b, 0x26, 0x4f), image[200, 315]);
    }

    [Fact]
    public void One_well_formed_xmp_chunk_discloses_that_the_picture_was_made_by_a_model()
    {
        var png = SeasonCardImageRenderer.Render(Svg);

        var chunks = PngBadgeBaker.ReadChunks(png).ToList();
        var xmpChunks = chunks.Where(c => c.Type == "iTXt" && Keyword(png, c) == SeasonCardImageRenderer.XmpKeyword).ToList();
        Assert.Single(xmpChunks);

        var chunk = xmpChunks[0];
        Assert.Equal("IDAT", chunks[chunks.IndexOf(chunk) + 1].Type);

        // iTXt: keyword, null, compression flag 0 (uncompressed), method 0, empty language tag, null, empty translated keyword, null, text.
        var data = png.AsSpan(chunk.DataOffset, chunk.Length).ToArray();
        var keywordLength = SeasonCardImageRenderer.XmpKeyword.Length;
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0 }, data[keywordLength..(keywordLength + 5)]);

        // The CRC is right, so readers don't skip the chunk.
        var crc = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(chunk.DataOffset + chunk.Length, 4));
        Assert.Equal(PngBadgeBaker.Crc32(png.AsSpan(chunk.Offset + 4, chunk.Length + 4)), crc);

        var xmp = Encoding.UTF8.GetString(data, keywordLength + 5, data.Length - keywordLength - 5);
        Assert.StartsWith("<?xpacket begin=\"﻿\"", xmp);
        Assert.EndsWith("<?xpacket end=\"r\"?>", xmp);

        XNamespace iptc = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";
        var document = XDocument.Parse(xmp);
        Assert.Equal("http://cv.iptc.org/newscodes/digitalsourcetype/trainedAlgorithmicMedia", document.Descendants(iptc + "DigitalSourceType").Single().Value);
    }

    [Fact]
    public void Adding_a_text_chunk_twice_keeps_one()
    {
        var png = SeasonCardImageRenderer.Render(Svg);

        var again = PngBadgeBaker.AddTextChunk(png, SeasonCardImageRenderer.XmpKeyword, SeasonCardImageRenderer.DisclosureXmp);

        Assert.Equal(1, PngBadgeBaker.ReadChunks(again).Count(c => c.Type == "iTXt" && Keyword(again, c) == SeasonCardImageRenderer.XmpKeyword));
    }

    [Fact]
    public void Paths_with_every_command_parse()
    {
        Assert.True(SvgPathData.TryParse("M10 10 L20 20 H30 V40 C50 50 60 60 70 70 S80 80 90 90 Q100 100 110 110 T120 120 A5 5 0 1 0 130 130 Z m1 1 l1 1 h1 v1 c1 1 1 1 1 1 s1 1 1 1 q1 1 1 1 t1 1 a1 1 0 0 1 1 1 z", out var subpaths));
        Assert.Equal(2, subpaths.Count);
        Assert.True(subpaths[0].Closed);

        // Compact forms: no separators between numbers, and arc flags written together.
        Assert.True(SvgPathData.TryParse("M.5.5l-1-2a10 10 0 01 5 5z", out _));
    }

    [Fact]
    public void A_path_that_flattens_to_too_many_points_is_refused()
    {
        var huge = "M0 0 " + string.Concat(Enumerable.Repeat("a 1000 1000 0 1 1 0 1 ", 400));

        Assert.False(SvgPathData.TryParse(huge, out _));
    }

    private static string Keyword(byte[] png, PngBadgeBaker.PngChunk chunk)
    {
        var data = png.AsSpan(chunk.DataOffset, chunk.Length);
        var end = data.IndexOf((byte)0);
        return end < 0 ? string.Empty : Encoding.Latin1.GetString(data[..end]);
    }
}
