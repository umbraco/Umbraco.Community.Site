using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>
/// Draws a sanitised season card SVG (see <see cref="SeasonCardSvgSanitizer"/>) onto an <see cref="RgbCanvas"/>: the
/// allowed shapes, group transforms and paint (fill, stroke, opacity, fill-opacity), with the SVG defaults (black
/// fill, no stroke, stroke width 1). Joins are drawn round; caps are round unless butt (the default). Group opacity is applied to each shape in the
/// group, which differs from SVG only where shapes in a half-transparent group overlap.
/// </summary>
public static class SvgShapeRenderer
{
    private const int MaxDepth = 32;

    /// <summary>Draws <paramref name="sanitisedSvg"/> with its 400×400 view box mapped by <paramref name="placement"/>, clipped to <paramref name="clip"/>.</summary>
    public static void Draw(string sanitisedSvg, RgbCanvas canvas, Matrix3x2 placement, RectangleBounds clip)
    {
        if (!SeasonCardSvgSanitizer.TrySanitize(sanitisedSvg, out var clean))
        {
            return;
        }

        var root = XElement.Parse(clean);
        var paint = new Paint("#000000", "none", 1f, "butt", 1f, 1f);
        DrawChildren(root, canvas, placement, clip, paint, 0);
    }

    private static void DrawChildren(XElement parent, RgbCanvas canvas, Matrix3x2 matrix, RectangleBounds clip, Paint paint, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        foreach (var element in parent.Elements())
        {
            var local = matrix;
            if ((string?)element.Attribute("transform") is { } transform && SvgTransform.TryParse(transform, out var t))
            {
                local = t * matrix;
            }

            var own = paint with
            {
                Fill = (string?)element.Attribute("fill") ?? paint.Fill,
                Stroke = (string?)element.Attribute("stroke") ?? paint.Stroke,
                StrokeWidth = Number(element, "stroke-width") ?? paint.StrokeWidth,
                LineCap = (string?)element.Attribute("stroke-linecap") ?? paint.LineCap,
                Opacity = paint.Opacity * (Number(element, "opacity") ?? 1f),
                FillOpacity = Number(element, "fill-opacity") ?? paint.FillOpacity,
            };

            if (element.Name.LocalName == "g")
            {
                DrawChildren(element, canvas, local, clip, own, depth + 1);
                continue;
            }

            var shape = Geometry(element);
            if (shape.Count == 0)
            {
                continue;
            }

            var device = shape
                .Select(s => new SvgSubpath(s.Points.Select(p => Vector2.Transform(p, local)).ToList(), s.Closed))
                .ToList();

            if (element.Name.LocalName != "line" && Colour(own.Fill) is { } fill)
            {
                canvas.Fill(device.Select(s => (IReadOnlyList<Vector2>)s.Points).ToList(), fill, own.Opacity * own.FillOpacity, clip);
            }

            if (Colour(own.Stroke) is { } stroke && own.StrokeWidth > 0)
            {
                var scale = MathF.Sqrt(MathF.Abs(local.GetDeterminant()));
                var closedShape = element.Name.LocalName is "rect" or "circle" or "ellipse" or "polygon";
                canvas.Fill(StrokePolygons(device, own.StrokeWidth * scale / 2, closedShape, own.LineCap), stroke, own.Opacity, clip);
            }
        }
    }

    private static List<SvgSubpath> Geometry(XElement element)
    {
        float N(string name) => Number(element, name) ?? 0f;

        switch (element.Name.LocalName)
        {
            case "path":
                return SvgPathData.TryParse((string?)element.Attribute("d"), out var subpaths) ? [.. subpaths] : [];

            case "polygon":
            case "polyline":
                var points = Points((string?)element.Attribute("points"));
                return points.Count >= 2 ? [new SvgSubpath(points, element.Name.LocalName == "polygon")] : [];

            case "line":
                return [new SvgSubpath([new Vector2(N("x1"), N("y1")), new Vector2(N("x2"), N("y2"))], false)];

            case "circle":
                return [new SvgSubpath(Ellipse(N("cx"), N("cy"), N("r"), N("r")), true)];

            case "ellipse":
                return [new SvgSubpath(Ellipse(N("cx"), N("cy"), N("rx"), N("ry")), true)];

            case "rect":
                return [new SvgSubpath(Rect(N("x"), N("y"), N("width"), N("height"), Number(element, "rx"), Number(element, "ry")), true)];

            default:
                return [];
        }
    }

    private static List<Vector2> Ellipse(float cx, float cy, float rx, float ry)
    {
        if (rx <= 0 || ry <= 0)
        {
            return [];
        }

        var steps = Math.Clamp((int)(Math.Max(rx, ry) * 1.5f), 16, 160);
        return [.. Enumerable.Range(0, steps).Select(i =>
        {
            var angle = 2 * MathF.PI * i / steps;
            return new Vector2(cx + (rx * MathF.Cos(angle)), cy + (ry * MathF.Sin(angle)));
        })];
    }

    private static List<Vector2> Rect(float x, float y, float width, float height, float? rxValue, float? ryValue)
    {
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        // As SVG: a missing rx or ry takes the other's value, and both are capped at half the side.
        var rx = Math.Min(rxValue ?? ryValue ?? 0, width / 2);
        var ry = Math.Min(ryValue ?? rxValue ?? 0, height / 2);
        if (rx <= 0 || ry <= 0)
        {
            return [new(x, y), new(x + width, y), new(x + width, y + height), new(x, y + height)];
        }

        var points = new List<Vector2>();
        void Corner(float cx, float cy, float startAngle)
        {
            for (var i = 0; i <= 8; i++)
            {
                var angle = startAngle + (MathF.PI / 2 * i / 8);
                points.Add(new Vector2(cx + (rx * MathF.Cos(angle)), cy + (ry * MathF.Sin(angle))));
            }
        }

        Corner(x + width - rx, y + ry, -MathF.PI / 2);
        Corner(x + width - rx, y + height - ry, 0);
        Corner(x + rx, y + height - ry, MathF.PI / 2);
        Corner(x + rx, y + ry, MathF.PI);
        return points;
    }

    /// <summary>
    /// The outline of a stroke as polygons all wound the same way (so overlaps fill once): a quad per segment and a
    /// disc at each join, and at the ends of an open line unless its caps are butt.
    /// </summary>
    private static List<IReadOnlyList<Vector2>> StrokePolygons(List<SvgSubpath> subpaths, float halfWidth, bool closedShape, string lineCap)
    {
        var polygons = new List<IReadOnlyList<Vector2>>();
        if (halfWidth <= 0)
        {
            return polygons;
        }

        foreach (var subpath in subpaths)
        {
            var points = subpath.Points.ToList();
            var closed = closedShape || subpath.Closed;
            if (closed && points.Count > 1 && points[0] != points[^1])
            {
                points.Add(points[0]);
            }

            for (var i = 0; i < points.Count - 1; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                var direction = b - a;
                var length = direction.Length();
                if (length <= 0)
                {
                    continue;
                }

                var normal = new Vector2(-direction.Y, direction.X) / length * halfWidth;
                polygons.Add(Oriented([a + normal, b + normal, b - normal, a - normal]));
            }

            for (var i = 0; i < points.Count; i++)
            {
                var isEnd = !closed && (i == 0 || i == points.Count - 1);
                if (isEnd && lineCap == "butt")
                {
                    continue;
                }

                polygons.Add(Oriented(Ellipse(points[i].X, points[i].Y, halfWidth, halfWidth)));
            }
        }

        return polygons;
    }

    private static IReadOnlyList<Vector2> Oriented(List<Vector2> polygon)
    {
        var area = 0f;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        if (area < 0)
        {
            polygon.Reverse();
        }

        return polygon;
    }

    private static List<Vector2> Points(string? value)
    {
        var points = new List<Vector2>();
        if (string.IsNullOrEmpty(value))
        {
            return points;
        }

        var reader = new SvgNumberReader(value.AsSpan());
        while (!reader.AtEnd)
        {
            if (!reader.TryReadNumber(out var x) || !reader.TryReadNumber(out var y))
            {
                return [];
            }

            points.Add(new Vector2(x, y));
        }

        return points;
    }

    private static Vector3? Colour(string value) =>
        SeasonCardPalette.TryParseHex(value, out var r, out var g, out var b) ? new Vector3(r / 255f, g / 255f, b / 255f) : null;

    private static float? Number(XElement element, string name) =>
        float.TryParse((string?)element.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) ? n : null;

    private sealed record Paint(string Fill, string Stroke, float StrokeWidth, string LineCap, float Opacity, float FillOpacity);
}
