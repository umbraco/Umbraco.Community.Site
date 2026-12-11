using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>
/// Turns SVG text from a model into a small, safe SVG for a season card. The text is parsed as XML (DTDs prohibited, no
/// resolver, size capped) and a new tree is built from it through strict allowlists: only simple shape elements, only
/// geometry and paint attributes, numbers checked, colours limited to <see cref="SeasonCardPalette"/> (other hex colours
/// are snapped to the nearest palette colour; anything that isn't a hex colour or <c>none</c> is dropped). Everything
/// else (scripts, styles, links, text, images, comments, foreign namespaces, nested <c>svg</c>) is left out. The root is
/// always <c>&lt;svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 400"&gt;</c>. Only the rebuilt tree is ever
/// serialised; the input text is never passed on.
/// </summary>
public static partial class SeasonCardSvgSanitizer
{
    public const string SvgNamespace = "http://www.w3.org/2000/svg";
    public const string ViewBox = "0 0 400 400";

    /// <summary>The largest input (and output) accepted, in characters.</summary>
    public const int MaxLength = 60_000;

    /// <summary>The most elements kept, the root included; the rest are left out.</summary>
    public const int MaxElements = 400;

    private const int MaxDepth = 16;
    private const int MaxDataLength = 12_000;
    private const int MaxTitleLength = 100;
    private const double MaxCoordinate = 10_000;

    private static readonly XNamespace Svg = SvgNamespace;

    private static readonly HashSet<string> Shapes = ["path", "circle", "ellipse", "rect", "polygon", "polyline", "line"];

    private static readonly HashSet<string> PaintAttributes =
        ["transform", "fill", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "opacity", "fill-opacity"];

    private static readonly Dictionary<string, string[]> GeometryAttributes = new()
    {
        ["g"] = [],
        ["path"] = ["d"],
        ["circle"] = ["cx", "cy", "r"],
        ["ellipse"] = ["cx", "cy", "rx", "ry"],
        ["rect"] = ["x", "y", "width", "height", "rx", "ry"],
        ["polygon"] = ["points"],
        ["polyline"] = ["points"],
        ["line"] = ["x1", "y1", "x2", "y2"],
    };

    // Lengths that may not be negative.
    private static readonly HashSet<string> NonNegative = ["r", "rx", "ry", "width", "height", "stroke-width"];

    /// <summary>
    /// Sanitises <paramref name="input"/>. Returns false (and nothing) when it isn't well-formed XML, has a DTD, is too
    /// big, isn't an <c>svg</c> root, or has nothing left to draw once cleaned.
    /// </summary>
    public static bool TrySanitize(string? input, out string svg)
    {
        svg = string.Empty;
        var text = StripCodeFence(input);
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength)
        {
            return false;
        }

        XElement source;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxLength,
                MaxCharactersFromEntities = 1024,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = true,
            };
            using var stringReader = new StringReader(text);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            source = XDocument.Load(xmlReader, LoadOptions.None).Root ?? throw new XmlException("No root element.");
        }
        catch (XmlException)
        {
            return false;
        }

        if (!IsSvgElement(source, "svg"))
        {
            return false;
        }

        var root = new XElement(Svg + "svg", new XAttribute("viewBox", ViewBox));
        var budget = new Budget { Remaining = MaxElements - 1 };
        foreach (var child in source.Elements())
        {
            CopyChild(child, root, budget, depth: 1);
        }

        if (!root.Descendants().Any(IsDrawable))
        {
            return false;
        }

        var output = root.ToString(SaveOptions.DisableFormatting);
        if (output.Length > MaxLength)
        {
            return false;
        }

        svg = output;
        return true;
    }

    /// <summary>
    /// The stored (already sanitised) SVG ready to put in a page: <c>role="img"</c> and <c>aria-label</c> set to
    /// <paramref name="label"/>, not focusable. Returns an empty string if the stored SVG doesn't parse.
    /// </summary>
    public static string ForDisplay(string storedSvg, string label)
    {
        if (!TrySanitize(storedSvg, out var clean))
        {
            return string.Empty;
        }

        var root = XElement.Parse(clean);
        root.SetAttributeValue("role", "img");
        root.SetAttributeValue("aria-label", label);
        root.SetAttributeValue("focusable", "false");
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static void CopyChild(XElement source, XElement target, Budget budget, int depth)
    {
        if (budget.Remaining <= 0 || depth > MaxDepth)
        {
            return;
        }

        if (source.Name.NamespaceName is not ("" or SvgNamespace))
        {
            return;
        }

        var name = source.Name.LocalName;
        if (name == "title")
        {
            var title = NormaliseSpace(source.Value);
            if (title.Length > 0 && !target.Elements(Svg + "title").Any())
            {
                target.Add(new XElement(Svg + "title", title.Length > MaxTitleLength ? title[..MaxTitleLength] : title));
                budget.Remaining--;
            }

            return;
        }

        if (!GeometryAttributes.TryGetValue(name, out var geometry))
        {
            // Not allowed (script, style, use, image, text, foreignObject, a nested svg, defs, gradients...):
            // left out with everything inside it.
            return;
        }

        var element = new XElement(Svg + name);
        foreach (var attribute in source.Attributes())
        {
            // Namespaced attributes (xlink:href, xml:*, anything foreign) and namespace declarations are never kept.
            if (attribute.IsNamespaceDeclaration || attribute.Name.Namespace != XNamespace.None)
            {
                continue;
            }

            var attributeName = attribute.Name.LocalName;
            if (!geometry.Contains(attributeName) && !PaintAttributes.Contains(attributeName))
            {
                continue;
            }

            if (CleanValue(attributeName, attribute.Value) is { } value)
            {
                element.SetAttributeValue(attributeName, value);
            }
        }

        if (name != "g" && !HasGeometry(element))
        {
            return;
        }

        target.Add(element);
        budget.Remaining--;

        if (name == "g")
        {
            foreach (var child in source.Elements())
            {
                CopyChild(child, element, budget, depth + 1);
            }
        }
    }

    private static string? CleanValue(string attribute, string raw)
    {
        var value = raw.Trim();
        switch (attribute)
        {
            case "fill":
            case "stroke":
                return value.Equals("none", StringComparison.OrdinalIgnoreCase) ? "none" : SeasonCardPalette.Snap(value);

            case "stroke-linecap":
                return value is "butt" or "round" or "square" ? value : null;

            case "stroke-linejoin":
                return value is "miter" or "round" or "bevel" ? value : null;

            case "opacity":
            case "fill-opacity":
                return TryNumber(value, out var opacity) ? Format(Math.Clamp(opacity, 0, 1)) : null;

            case "transform":
                return value.Length <= SvgTransform.MaxLength && TransformPattern().IsMatch(value) && SvgTransform.TryParse(value, out _)
                    ? NormaliseSpace(value)
                    : null;

            case "d":
                return value.Length <= MaxDataLength && PathPattern().IsMatch(value) && SvgPathData.TryParse(value, out _)
                    ? NormaliseSpace(value)
                    : null;

            case "points":
                return CleanPoints(value);

            default:
                // Every other allowed attribute is a plain number.
                if (!TryNumber(value, out var number) || (NonNegative.Contains(attribute) && number < 0))
                {
                    return null;
                }

                return Format(number);
        }
    }

    private static string? CleanPoints(string value)
    {
        if (value.Length > MaxDataLength || !PointsPattern().IsMatch(value))
        {
            return null;
        }

        var numbers = new List<string>();
        var reader = new SvgNumberReader(value.AsSpan());
        while (!reader.AtEnd)
        {
            if (!reader.TryReadNumber(out var n) || Math.Abs(n) > MaxCoordinate)
            {
                return null;
            }

            numbers.Add(Format(n));
        }

        if (numbers.Count < 4 || numbers.Count % 2 != 0)
        {
            return null;
        }

        return string.Join(' ', numbers.Chunk(2).Select(p => $"{p[0]},{p[1]}"));
    }

    private static bool HasGeometry(XElement element)
    {
        double Number(string name) =>
            double.TryParse((string?)element.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;

        return element.Name.LocalName switch
        {
            "path" => element.Attribute("d") != null,
            "polygon" or "polyline" => element.Attribute("points") != null,
            "circle" => Number("r") > 0,
            "ellipse" => Number("rx") > 0 && Number("ry") > 0,
            "rect" => Number("width") > 0 && Number("height") > 0,
            "line" => true,
            _ => false,
        };
    }

    // Something a viewer would see: a shape whose fill or stroke isn't switched off (on the shape or a group above it).
    private static bool IsDrawable(XElement element)
    {
        if (!Shapes.Contains(element.Name.LocalName) || Inherited(element, "opacity") == "0")
        {
            return false;
        }

        var fill = Inherited(element, "fill");
        var stroke = Inherited(element, "stroke");
        var filled = fill != "none" && element.Name.LocalName != "line";
        return filled || (stroke != null && stroke != "none");
    }

    private static string? Inherited(XElement element, string attribute) =>
        element.AncestorsAndSelf().Select(e => (string?)e.Attribute(attribute)).FirstOrDefault(v => v != null);

    private static bool IsSvgElement(XElement element, string localName) =>
        element.Name.LocalName == localName && element.Name.NamespaceName is "" or SvgNamespace;

    private static bool TryNumber(string value, out double number)
    {
        number = 0;
        return NumberPattern().IsMatch(value)
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && double.IsFinite(number)
            && Math.Abs(number) <= MaxCoordinate;
    }

    private static string Format(double number) => number.ToString("0.###", CultureInfo.InvariantCulture);

    private static string NormaliseSpace(string value) => WhitespacePattern().Replace(value, " ").Trim();

    // Models often wrap the SVG in a Markdown code fence.
    private static string? StripCodeFence(string? input)
    {
        var text = input?.Trim();
        if (text == null || !text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstLineEnd = text.IndexOf('\n');
        var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        return firstLineEnd < 0 || lastFence <= firstLineEnd ? text : text[(firstLineEnd + 1)..lastFence].Trim();
    }

    [GeneratedRegex(@"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^[MmLlHhVvCcSsQqTtAaZz0-9eE.,+\-\s]+$")]
    private static partial Regex PathPattern();

    [GeneratedRegex(@"^[0-9eE.,+\-\s]+$")]
    private static partial Regex PointsPattern();

    [GeneratedRegex(@"^(\s*(matrix|translate|scale|rotate|skewX|skewY)\s*\([0-9eE.,+\-\s]*\)\s*,?)+\s*$")]
    private static partial Regex TransformPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();

    private sealed class Budget
    {
        public int Remaining { get; set; }
    }
}
