using System.Buffers.Binary;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.OpenBadges;

public class PngBadgeBakerTests
{
    private const string Assertion = "{\"id\":\"https://community.example/badges/assertions/abc.json\",\"note\":\"ünïcode\"}";

    [Fact]
    public void The_baked_image_is_still_a_png_that_decodes()
    {
        var baked = PngBadgeBaker.Bake(SamplePng(), Assertion);

        Assert.True(PngBadgeBaker.IsPng(baked));
        using var image = Image.Load<Rgba32>(baked);
        Assert.Equal(8, image.Width);
        Assert.Equal(8, image.Height);
    }

    [Fact]
    public void One_openbadges_itxt_chunk_goes_straight_before_the_first_idat()
    {
        var baked = PngBadgeBaker.Bake(SamplePng(), Assertion);

        var types = PngBadgeBaker.ReadChunks(baked).Select(c => c.Type).ToList();
        var itxt = types.IndexOf("iTXt");
        Assert.True(itxt > 0, $"Expected the iTXt chunk after the first chunk, but its index was {itxt}.");
        Assert.Equal("IDAT", types[itxt + 1]);
        Assert.Equal(itxt + 1, types.IndexOf("IDAT"));
        Assert.Single(OpenBadgesChunks(baked));
    }

    [Fact]
    public void The_chunk_holds_the_keyword_uncompressed_and_the_text()
    {
        var baked = PngBadgeBaker.Bake(SamplePng(), Assertion);

        var data = OpenBadgesChunks(baked).Single();
        var keyword = Encoding.Latin1.GetBytes("openbadges");
        Assert.Equal(keyword, data[..keyword.Length]);
        Assert.Equal(0, data[keyword.Length]);     // keyword terminator
        Assert.Equal(0, data[keyword.Length + 1]); // compression flag: uncompressed
        Assert.Equal(0, data[keyword.Length + 2]); // compression method
        Assert.Equal(0, data[keyword.Length + 3]); // empty language tag
        Assert.Equal(0, data[keyword.Length + 4]); // empty translated keyword
        Assert.Equal(Assertion, Encoding.UTF8.GetString(data[(keyword.Length + 5)..]));
    }

    [Fact]
    public void Every_chunk_has_a_valid_crc()
    {
        var baked = PngBadgeBaker.Bake(SamplePng(), Assertion);

        foreach (var chunk in PngBadgeBaker.ReadChunks(baked))
        {
            var stored = BinaryPrimitives.ReadUInt32BigEndian(baked.AsSpan(chunk.DataOffset + chunk.Length, 4));
            var crc = PngBadgeBaker.Crc32(baked.AsSpan(chunk.Offset + 4, chunk.Length + 4));
            Assert.True(crc == stored, $"chunk {chunk.Type}: expected CRC {stored:X8}, got {crc:X8}");
        }
    }

    [Fact]
    public void The_crc_matches_the_png_reference_value() =>
        Assert.Equal(0xAE426082u, PngBadgeBaker.Crc32(Encoding.ASCII.GetBytes("IEND")));

    [Fact]
    public void Baking_again_replaces_the_existing_badge_data()
    {
        var once = PngBadgeBaker.Bake(SamplePng(), "first");

        var twice = PngBadgeBaker.Bake(once, Assertion);

        var data = Assert.Single(OpenBadgesChunks(twice));
        Assert.EndsWith(Assertion, Encoding.UTF8.GetString(data));
    }

    [Fact]
    public void Something_that_is_not_a_png_is_refused()
    {
        var act = () => PngBadgeBaker.Bake(Encoding.ASCII.GetBytes("GIF89a not a png"), Assertion);

        Assert.ThrowsAny<ArgumentException>(act);
    }

    private static List<byte[]> OpenBadgesChunks(byte[] png) =>
        PngBadgeBaker.ReadChunks(png)
            .Where(c => c.Type == "iTXt")
            .Select(c => png.AsSpan(c.DataOffset, c.Length).ToArray())
            .Where(d => Encoding.Latin1.GetString(d).StartsWith("openbadges\0", StringComparison.Ordinal))
            .ToList();

    internal static byte[] SamplePng()
    {
        using var image = new Image<Rgba32>(8, 8, new Rgba32(27, 38, 79, 255));
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }
}
