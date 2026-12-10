using System.Xml.Linq;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardSvgSanitizerTests
{
    private const string Ns = "http://www.w3.org/2000/svg";

    // Something drawable, so a test about one bad part doesn't fail for having nothing left.
    private const string Body = "<circle cx=\"200\" cy=\"200\" r=\"150\" fill=\"#f79c37\"/>";

    private static string Wrap(string inner, string rootAttributes = "") =>
        $"<svg xmlns=\"{Ns}\" viewBox=\"0 0 400 400\" {rootAttributes}>{Body}{inner}</svg>";

    private static string Sanitize(string input)
    {
        Assert.True(SeasonCardSvgSanitizer.TrySanitize(input, out var svg));
        return svg;
    }

    private static XElement Parse(string svg) => XElement.Parse(svg);

    [Fact]
    public void A_clean_drawing_keeps_its_shapes_with_a_fixed_root()
    {
        var svg = Sanitize(
            $"<svg xmlns=\"{Ns}\" viewBox=\"0 0 800 800\" width=\"800\" height=\"800\">" +
            "<g transform=\"translate(10 20) scale(1.5)\" fill=\"#283a97\">" +
            "<path d=\"M10 10 L 100 10 C 120 40, 140 40, 160 10 Q 200 0 220 40 A 30 30 0 0 1 260 60 Z\"/>" +
            "<rect x=\"5\" y=\"5\" width=\"50\" height=\"40\" rx=\"4\"/>" +
            "<ellipse cx=\"100\" cy=\"100\" rx=\"30\" ry=\"20\" fill-opacity=\"0.5\"/>" +
            "<polygon points=\"0,0 10,0 10,10\"/>" +
            "<polyline points=\"0 0 5 5 10 0\" fill=\"none\" stroke=\"#000000\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
            "<line x1=\"0\" y1=\"0\" x2=\"10\" y2=\"10\" stroke=\"#ffffff\" opacity=\"0.8\"/>" +
            "</g></svg>");

        Assert.StartsWith($"<svg viewBox=\"0 0 400 400\" xmlns=\"{Ns}\">", svg);
        var root = Parse(svg);
        Assert.Equal(new[] { "viewBox" }, root.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => a.Name.LocalName));
        Assert.Equal(new[] { "g", "path", "rect", "ellipse", "polygon", "polyline", "line" }, root.Descendants().Select(e => e.Name.LocalName));
        Assert.All(root.Descendants(), e => Assert.Equal(Ns, e.Name.NamespaceName));
    }

    [Fact]
    public void Script_elements_and_everything_in_them_are_dropped()
    {
        var svg = Sanitize(Wrap("<script>alert(1)</script><g><script type=\"text/javascript\"><![CDATA[alert(2)]]></script></g>"));

        Assert.DoesNotContain("script", svg);
        Assert.DoesNotContain("alert", svg);
    }

    [Fact]
    public void Event_handler_attributes_are_dropped()
    {
        var svg = Sanitize(
            $"<svg xmlns=\"{Ns}\" onload=\"alert(1)\"><circle cx=\"1\" cy=\"1\" r=\"5\" onclick=\"alert(2)\" onmouseover=\"x()\"/></svg>");

        Assert.DoesNotContain("onload", svg);
        Assert.DoesNotContain("onclick", svg);
        Assert.DoesNotContain("onmouseover", svg);
        Assert.DoesNotContain("alert", svg);
    }

    [Fact]
    public void Links_and_use_elements_are_dropped_with_their_javascript_hrefs()
    {
        var svg = Sanitize(Wrap(
            "<a href=\"javascript:alert(1)\"><circle cx=\"1\" cy=\"1\" r=\"5\"/></a>" +
            "<use href=\"#x\"/><use xmlns:xlink=\"http://www.w3.org/1999/xlink\" xlink:href=\"javascript:alert(2)\"/>" +
            "<path xmlns:xlink=\"http://www.w3.org/1999/xlink\" xlink:href=\"javascript:alert(3)\" href=\"javascript:alert(4)\" d=\"M0 0 L 10 10\"/>"));

        Assert.DoesNotContain("href", svg);
        Assert.DoesNotContain("javascript", svg);
        Assert.DoesNotContain("xlink", svg);
        Assert.DoesNotContain("<use", svg);
        Assert.Equal(new[] { "circle", "path" }, Parse(svg).Elements().Select(e => e.Name.LocalName));
    }

    [Fact]
    public void Foreign_objects_images_text_and_styles_are_dropped()
    {
        var svg = Sanitize(Wrap(
            "<foreignObject width=\"100\" height=\"100\"><div xmlns=\"http://www.w3.org/1999/xhtml\"><iframe src=\"https://evil.example\"/></div></foreignObject>" +
            "<image href=\"https://evil.example/x.png\" width=\"10\" height=\"10\"/>" +
            "<text x=\"1\" y=\"1\">Hello</text>" +
            "<style>circle { fill: url(https://evil.example) }</style>" +
            "<defs><linearGradient id=\"g\"><stop offset=\"0\"/></linearGradient></defs>" +
            "<filter id=\"f\"/>"));

        foreach (var word in new[] { "foreignObject", "iframe", "image", "text", "Hello", "style", "evil", "defs", "Gradient", "filter" })
        {
            Assert.DoesNotContain(word, svg);
        }
    }

    [Fact]
    public void Style_class_and_id_attributes_are_dropped()
    {
        var svg = Sanitize(
            $"<svg xmlns=\"{Ns}\" style=\"background:url(https://evil.example)\" class=\"a\" id=\"root\">" +
            "<circle cx=\"1\" cy=\"1\" r=\"5\" style=\"fill:red\" class=\"b\" id=\"c\" data-x=\"1\" tabindex=\"0\"/></svg>");

        Assert.DoesNotContain("style", svg);
        Assert.DoesNotContain("class", svg);
        Assert.DoesNotContain("id=", svg);
        Assert.DoesNotContain("data-x", svg);
        Assert.DoesNotContain("tabindex", svg);
        Assert.DoesNotContain("evil", svg);
    }

    [Fact]
    public void A_nested_svg_is_dropped_with_its_content()
    {
        var svg = Sanitize(Wrap($"<svg xmlns=\"{Ns}\" onload=\"alert(1)\"><rect width=\"10\" height=\"10\"/></svg>"));

        Assert.Equal(new[] { "circle" }, Parse(svg).Descendants().Select(e => e.Name.LocalName));
    }

    [Fact]
    public void Elements_in_foreign_namespaces_are_dropped()
    {
        var svg = Sanitize(Wrap("<x:circle xmlns:x=\"urn:evil\" cx=\"1\" cy=\"1\" r=\"5\"/><h:script xmlns:h=\"http://www.w3.org/1999/xhtml\">alert(1)</h:script>"));

        Assert.DoesNotContain("urn:evil", svg);
        Assert.DoesNotContain("alert", svg);
        Assert.Single(Parse(svg).Descendants());
    }

    [Fact]
    public void A_root_that_is_not_svg_is_refused()
    {
        Assert.False(SeasonCardSvgSanitizer.TrySanitize("<html><body><svg/></body></html>", out _));
        Assert.False(SeasonCardSvgSanitizer.TrySanitize($"<svg xmlns=\"urn:not-svg\">{Body}</svg>", out _));
    }

    [Theory]
    [InlineData("<!DOCTYPE svg [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]><svg xmlns=\"http://www.w3.org/2000/svg\"><title>&xxe;</title><circle r=\"5\"/></svg>")]
    [InlineData("<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\"><svg xmlns=\"http://www.w3.org/2000/svg\"><circle r=\"5\"/></svg>")]
    [InlineData("<!DOCTYPE svg [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\">]><svg xmlns=\"http://www.w3.org/2000/svg\"><title>&b;</title><circle r=\"5\"/></svg>")]
    public void A_document_with_a_dtd_or_entities_is_refused(string input)
    {
        Assert.False(SeasonCardSvgSanitizer.TrySanitize(input, out var svg));
        Assert.Empty(svg);
    }

    [Theory]
    [InlineData("url(#gradient)")]
    [InlineData("url(https://evil.example/x.svg#p)")]
    [InlineData("red")]
    [InlineData("rgb(255,0,0)")]
    [InlineData("currentColor")]
    [InlineData("#12345")]
    [InlineData("#ff0000; background:url(x)")]
    public void A_paint_that_is_not_a_hex_colour_or_none_is_dropped(string paint)
    {
        var svg = Sanitize($"<svg xmlns=\"{Ns}\"><circle cx=\"1\" cy=\"1\" r=\"5\" fill=\"{paint}\" stroke=\"{paint}\"/></svg>");

        var circle = Parse(svg).Elements().Single();
        Assert.Null(circle.Attribute("fill"));
        Assert.Null(circle.Attribute("stroke"));
    }

    [Theory]
    [InlineData("#ff0000", "#f79c37")]
    [InlineData("#f79c37", "#f79c37")]
    [InlineData("#F79C37", "#f79c37")]
    [InlineData("#000", "#000000")]
    [InlineData("#fffffe", "#ffffff")]
    [InlineData("#00ff00", "#39d18c")]
    [InlineData("#2a3b99", "#283a97")]
    public void Hex_colours_are_snapped_to_the_palette(string input, string expected)
    {
        var svg = Sanitize($"<svg xmlns=\"{Ns}\"><circle cx=\"1\" cy=\"1\" r=\"5\" fill=\"{input}\" stroke=\"{input}\"/></svg>");

        var circle = Parse(svg).Elements().Single();
        Assert.Equal(expected, (string?)circle.Attribute("fill"));
        Assert.Equal(expected, (string?)circle.Attribute("stroke"));
        Assert.Contains(expected, SeasonCardPalette.Colours);
    }

    [Fact]
    public void Every_colour_in_the_output_is_in_the_palette_or_none()
    {
        var svg = Sanitize(Wrap("<g fill=\"#123456\" stroke=\"#abcdef\"><rect width=\"10\" height=\"10\" fill=\"NONE\"/></g>"));

        var colours = Parse(svg).DescendantsAndSelf()
            .SelectMany(e => e.Attributes().Where(a => a.Name.LocalName is "fill" or "stroke"))
            .Select(a => a.Value);

        Assert.All(colours, v => Assert.True(v == "none" || SeasonCardPalette.Colours.Contains(v)));
    }

    [Theory]
    [InlineData("x", "abc")]
    [InlineData("x", "5px")]
    [InlineData("x", "1e400")]
    [InlineData("x", "99999")]
    [InlineData("y", "expression(alert(1))")]
    [InlineData("rx", "-5")]
    [InlineData("opacity", "half")]
    [InlineData("stroke-width", "-1")]
    [InlineData("stroke-linecap", "url(x)")]
    public void Invalid_values_are_dropped(string attribute, string value)
    {
        var svg = Sanitize(Wrap($"<rect width=\"10\" height=\"10\" {attribute}=\"{value}\"/>"));

        Assert.Null(Parse(svg).Elements(XName.Get("rect", Ns)).Single().Attribute(attribute));
    }

    [Fact]
    public void Numbers_are_written_out_again_and_opacity_is_clamped()
    {
        var svg = Sanitize($"<svg xmlns=\"{Ns}\"><circle cx=\" 010.50000 \" cy=\"1e1\" r=\"5\" opacity=\"3\"/></svg>");

        var circle = Parse(svg).Elements().Single();
        Assert.Equal("10.5", (string?)circle.Attribute("cx"));
        Assert.Equal("10", (string?)circle.Attribute("cy"));
        Assert.Equal("1", (string?)circle.Attribute("opacity"));
    }

    [Theory]
    [InlineData("M0 0 L 10 10 <script>")]
    [InlineData("M0 0 url(x)")]
    [InlineData("10 10 L 20 20")]
    [InlineData("M0 0 L 10")]
    [InlineData("M0 0 X 10 10")]
    public void Path_data_that_does_not_parse_drops_the_path(string d)
    {
        var svg = Sanitize(Wrap($"<path d=\"{System.Security.SecurityElement.Escape(d)}\"/>"));

        Assert.Empty(Parse(svg).Elements(XName.Get("path", Ns)));
    }

    [Theory]
    [InlineData("translate(10)")]
    [InlineData("rotate(45 200 200) scale(.5)")]
    [InlineData("matrix(1,0,0,1,10,10)")]
    public void Valid_transforms_are_kept(string transform)
    {
        var svg = Sanitize(Wrap($"<g transform=\"{transform}\"><rect width=\"10\" height=\"10\"/></g>"));

        Assert.NotNull(Parse(svg).Elements(XName.Get("g", Ns)).Single().Attribute("transform"));
    }

    [Theory]
    [InlineData("url(#x)")]
    [InlineData("translate(10) javascript:alert(1)")]
    [InlineData("perspective(10)")]
    [InlineData("matrix(1,0,0)")]
    public void Invalid_transforms_are_dropped(string transform)
    {
        var svg = Sanitize(Wrap($"<g transform=\"{transform}\"><rect width=\"10\" height=\"10\"/></g>"));

        Assert.Null(Parse(svg).Elements(XName.Get("g", Ns)).Single().Attribute("transform"));
    }

    [Fact]
    public void Comments_and_processing_instructions_are_left_out()
    {
        var svg = Sanitize($"<?xml version=\"1.0\"?><?xml-stylesheet href=\"https://evil.example/x.css\"?><svg xmlns=\"{Ns}\"><!-- secret -->{Body}</svg>");

        Assert.DoesNotContain("secret", svg);
        Assert.DoesNotContain("stylesheet", svg);
        Assert.DoesNotContain("<?", svg);
    }

    [Fact]
    public void A_title_keeps_only_its_text()
    {
        var svg = Sanitize(Wrap("<title onload=\"x\">Red <tspan>fox</tspan></title>"));

        var title = Parse(svg).Element(XName.Get("title", Ns))!;
        Assert.Equal("Red fox", title.Value);
        Assert.False(title.HasAttributes);
        Assert.False(title.HasElements);
    }

    [Fact]
    public void Oversized_input_is_refused()
    {
        var huge = Wrap(string.Concat(Enumerable.Repeat("<circle cx=\"1\" cy=\"1\" r=\"1\"/>", 3000)));
        Assert.True(huge.Length > SeasonCardSvgSanitizer.MaxLength);

        Assert.False(SeasonCardSvgSanitizer.TrySanitize(huge, out _));
    }

    [Fact]
    public void The_number_of_elements_is_capped()
    {
        var many = Wrap(string.Concat(Enumerable.Repeat("<rect width=\"1\" height=\"1\"/>", 1000)));

        var svg = Sanitize(many);

        Assert.True(Parse(svg).Descendants().Count() < SeasonCardSvgSanitizer.MaxElements);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><circle r=\"0\"/><rect width=\"10\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><circle r=\"5\" fill=\"none\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><g opacity=\"0\"><circle r=\"5\"/></g></svg>")]
    [InlineData("not xml at all")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><circle r=\"5\">")]
    [InlineData("")]
    public void Nothing_drawable_left_is_refused(string input)
    {
        Assert.False(SeasonCardSvgSanitizer.TrySanitize(input, out var svg));
        Assert.Empty(svg);
    }

    [Fact]
    public void A_markdown_code_fence_around_the_svg_is_removed()
    {
        Assert.StartsWith("<svg", Sanitize($"```svg\n{Wrap(string.Empty)}\n```"));
    }

    [Fact]
    public void The_output_is_never_the_input_text()
    {
        var input = $"<svg xmlns=\"{Ns}\" viewBox=\"0 0 400 400\">\n  <circle   cx='200' cy='200' r='150' fill='#F79C37'/>\n</svg>";

        var svg = Sanitize(input);

        Assert.NotEqual(input, svg);
        Assert.Equal($"<svg viewBox=\"0 0 400 400\" xmlns=\"{Ns}\"><circle cx=\"200\" cy=\"200\" r=\"150\" fill=\"#f79c37\" /></svg>", svg);
    }

    [Fact]
    public void Sanitising_twice_gives_the_same_result()
    {
        var once = Sanitize(Wrap("<g transform=\"translate(5,5)\" fill=\"#ff0000\"><path d=\"M0 0 L 10 10 Z\"/></g>"));

        Assert.Equal(once, Sanitize(once));
    }

    [Fact]
    public void For_display_the_svg_is_labelled_with_the_animal_and_escaped()
    {
        var stored = Sanitize(Wrap(string.Empty));

        var display = SeasonCardSvgSanitizer.ForDisplay(stored, "Red \"fox\" <b>");

        var root = Parse(display);
        Assert.Equal("img", (string?)root.Attribute("role"));
        Assert.Equal("Red \"fox\" <b>", (string?)root.Attribute("aria-label"));
        Assert.Equal("false", (string?)root.Attribute("focusable"));
        Assert.DoesNotContain("<b>", display);
    }
}
