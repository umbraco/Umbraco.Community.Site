using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using UmbracoCommunity.Web.Features.OpenBadges.Configuration;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.OpenBadges;

public class MvpBadgeArtworkTests
{
    private static MvpBadgeArtwork Artwork(int imageSize = 400) =>
        new(Options.Create(new OpenBadgesOptions { ImageSize = imageSize }));

    [Fact]
    public void The_2026_artwork_is_designed_and_resized_to_the_configured_size()
    {
        var artwork = Artwork();

        Assert.True(artwork.HasDesign(2026));
        var png = artwork.GetPng(2026);

        Assert.NotNull(png);
        Assert.True(PngBadgeBaker.IsPng(png));
        var info = Image.Identify(png);
        Assert.Equal(400, info.Width);
        Assert.Equal(400, info.Height);
    }

    [Theory]
    [InlineData(2007)]
    [InlineData(2011)]
    [InlineData(2027)]
    [InlineData(2042)]
    public void A_year_without_designed_artwork_is_composed(int year)
    {
        var artwork = Artwork();

        Assert.False(artwork.HasDesign(year));
        var png = artwork.GetPng(year);

        Assert.NotNull(png);
        Assert.Equal(400, Image.Identify(png).Width);
    }

    [Fact]
    public void Each_composed_year_differs_only_in_the_year()
    {
        var artwork = Artwork(imageSize: 0);
        using var a = artwork.Compose(2027)!;
        using var b = artwork.Compose(2031)!;

        Assert.Equal(0, DifferingPixels(a, b, outside: YearArea));
        var differing = DifferingPixels(a, b, inside: YearArea);
        Assert.True(differing > 0, $"Expected pixels inside the year area to differ, but {differing} did.");
    }

    [Fact]
    public void Composing_2026_matches_the_designed_2026_artwork()
    {
        var artwork = Artwork(imageSize: 0);
        using var composed = artwork.Compose(2026)!;
        using var designed = Image.Load<Rgba32>(typeof(MvpBadgeArtwork).Assembly
            .GetManifestResourceStream("UmbracoCommunity.Web.Features.OpenBadges.Assets.mvp-2026.png")!);

        // The same glyphs in the same place; the designed year sits on fractional pixels, so the anti-aliased edges
        // differ a little (about 5). Off by a whole pixel in any direction is about 7 or more.
        var mean = MeanDifference(composed, designed, YearArea);
        Assert.True(mean < 6, $"Expected a mean difference below 6, but it was {mean}.");
    }

    [Theory]
    [InlineData(999)]
    [InlineData(10000)]
    public void A_year_that_is_not_four_digits_cannot_be_drawn(int year)
    {
        var artwork = Artwork();

        Assert.False(artwork.CanDraw(year));
        Assert.Null(artwork.GetPng(year));
    }

    private static readonly Rectangle YearArea = new(290, 465, 161, 76);

    private static int DifferingPixels(Image<Rgba32> a, Image<Rgba32> b, Rectangle? inside = null, Rectangle? outside = null)
    {
        var count = 0;
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var inYear = YearArea.Contains(x, y);
                if ((inside is not null && !inYear) || (outside is not null && inYear))
                {
                    continue;
                }

                if (a[x, y] != b[x, y])
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static double MeanDifference(Image<Rgba32> a, Image<Rgba32> b, Rectangle area)
    {
        long total = 0;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var (p, q) = (a[x, y], b[x, y]);
                total += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B);
            }
        }

        return total / (double)(area.Width * area.Height * 3);
    }
}
