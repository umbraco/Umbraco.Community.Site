using System.Xml.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

/// <summary>The Umbraco "U" the code hides in every new card's drawing, where the model says.</summary>
public class SeasonCardLogoTests
{
    private const string Navy = "#1b264f";
    private const string Yellow = "#fad634";

    // A drawing that is one flat navy area, as the sanitiser outputs it.
    private static readonly string FlatNavy = Sanitised(
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 400\"><rect width=\"400\" height=\"400\" fill=\"{Navy}\"/></svg>");

    private static string Sanitised(string svg)
    {
        Assert.True(SeasonCardSvgSanitizer.TrySanitize(svg, out var clean));
        return clean;
    }

    private static XElement LastElement(string svg) => XElement.Parse(svg).Elements().Last();

    [Fact]
    public void The_U_is_added_once_as_the_last_element_where_the_model_said()
    {
        var svg = SeasonCardLogo.AddTo(FlatNavy, new SeasonCardLogoPlacement(200, 200, 30, Yellow))!;

        var root = XElement.Parse(svg);
        Assert.Equal(1, root.Descendants().Count(e => (string?)e.Attribute("d") == SeasonCardLogo.PathData));
        var u = LastElement(svg);
        Assert.Equal("path", u.Name.LocalName);
        Assert.Equal(Yellow, u.Attribute("fill")!.Value);
        Assert.Equal("translate(185 188.212) scale(1.01918)", u.Attribute("transform")!.Value);
    }

    [Fact]
    public void The_result_passes_the_sanitiser_unchanged_and_keeps_the_U_for_display()
    {
        var svg = SeasonCardLogo.AddTo(FlatNavy, new SeasonCardLogoPlacement(100, 120, 20, Yellow))!;

        Assert.True(SeasonCardSvgSanitizer.TrySanitize(svg, out var again));
        Assert.Equal(svg, again);
        Assert.Contains(SeasonCardLogo.PathData, SeasonCardSvgSanitizer.ForDisplay(svg, "Red fox"));
    }

    [Theory]
    [InlineData(200, 200, 5, 200, 200, 14)]
    [InlineData(200, 200, 99, 200, 200, 30)]
    [InlineData(-50, 1000, 20, 14, 388.14, 20)]
    [InlineData(400, 0, 30, 381, 15.79, 30)]
    public void Size_and_position_are_clamped_so_the_U_is_small_and_whole_on_the_canvas(
        double x, double y, double size, double expectedX, double expectedY, double expectedSize)
    {
        var (placedX, placedY, placedSize) = SeasonCardLogo.Place(new SeasonCardLogoPlacement(x, y, size, Yellow));

        Assert.Equal(expectedX, placedX, 0.01);
        Assert.Equal(expectedY, placedY, 0.01);
        Assert.Equal(expectedSize, placedSize);
    }

    [Theory]
    [InlineData(null, 200.0, 20.0)]
    [InlineData(200.0, null, 20.0)]
    [InlineData(200.0, 200.0, null)]
    [InlineData(double.NaN, 200.0, 20.0)]
    [InlineData(200.0, double.PositiveInfinity, 20.0)]
    public void A_missing_or_broken_placement_uses_the_default_spot(double? x, double? y, double? size)
    {
        Assert.Equal((SeasonCardLogo.DefaultX, SeasonCardLogo.DefaultY, SeasonCardLogo.DefaultSize), SeasonCardLogo.Place(new SeasonCardLogoPlacement(x, y, size, Yellow)));
        Assert.Equal((SeasonCardLogo.DefaultX, SeasonCardLogo.DefaultY, SeasonCardLogo.DefaultSize), SeasonCardLogo.Place(null));
        Assert.Contains(SeasonCardLogo.PathData, SeasonCardLogo.AddTo(FlatNavy, null));
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#123456")]
    [InlineData(null)]
    [InlineData(Navy)] // the colour behind it: would be invisible
    public void A_colour_that_isnt_a_palette_colour_or_wouldnt_show_is_replaced_by_one_that_shows(string? colour)
    {
        var fill = LastElement(SeasonCardLogo.AddTo(FlatNavy, new SeasonCardLogoPlacement(200, 200, 20, colour))!).Attribute("fill")!.Value;

        Assert.Contains(fill, SeasonCardPalette.Colours);
        Assert.True(SeasonCardLogo.Contrast(SeasonCardLogo.Rgb(fill), SeasonCardLogo.Rgb(Navy)) >= SeasonCardLogo.MinContrast);
    }

    [Fact]
    public void A_palette_colour_in_another_case_is_kept()
    {
        Assert.Equal(Yellow, LastElement(SeasonCardLogo.AddTo(FlatNavy, new SeasonCardLogoPlacement(200, 200, 20, " #FAD634 "))!).Attribute("fill")!.Value);
    }

    [Fact]
    public void A_drawing_at_the_element_limit_makes_room_for_the_U()
    {
        var shapes = string.Concat(Enumerable.Range(0, SeasonCardSvgSanitizer.MaxElements).Select(i => $"<circle cx=\"{i % 400}\" cy=\"10\" r=\"2\" fill=\"{Navy}\"/>"));
        var full = Sanitised($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 400\">{shapes}</svg>");

        var svg = SeasonCardLogo.AddTo(full, new SeasonCardLogoPlacement(200, 200, 20, Yellow))!;

        Assert.True(SeasonCardSvgSanitizer.TrySanitize(svg, out var again));
        Assert.Equal(SeasonCardLogo.PathData, LastElement(again).Attribute("d")!.Value);
    }

    [Fact]
    public void The_share_image_draws_the_U()
    {
        var svg = SeasonCardLogo.AddTo(FlatNavy, new SeasonCardLogoPlacement(200, 200, 30, Yellow))!;

        using var image = Image.Load<Rgba32>(SeasonCardImageRenderer.Render(svg));

        // The U's left arm, about 2 canvas units in from its left edge and 8 down, in the 530px art box at (335, 50).
        Assert.Equal(new Rgba32(0xfa, 0xd6, 0x34), image[583, 310]);
        // Inside the U's bowl, nothing is drawn: still the navy behind.
        Assert.Equal(new Rgba32(0x1b, 0x26, 0x4f), image[600, 300]);
    }
}
