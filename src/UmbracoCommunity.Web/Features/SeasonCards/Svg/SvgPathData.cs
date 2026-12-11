using System.Numerics;

namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>
/// Parses SVG path data (<c>d</c>: every command of SVG 1.1, absolute and relative) into subpaths of straight lines,
/// flattening curves and arcs. Used both to check a path the sanitiser keeps and to draw it for the share image.
/// </summary>
public static class SvgPathData
{
    /// <summary>The most points one path may flatten to; a longer path is refused.</summary>
    public const int MaxPoints = 20_000;

    public static bool TryParse(string? data, out IReadOnlyList<SvgSubpath> subpaths)
    {
        subpaths = [];
        if (string.IsNullOrWhiteSpace(data))
        {
            return false;
        }

        var result = new List<SvgSubpath>();
        var reader = new SvgNumberReader(data.AsSpan());
        var current = Vector2.Zero;
        var start = Vector2.Zero;
        var lastControl = (Vector2?)null;
        var lastCommand = '\0';
        List<Vector2>? points = null;
        var total = 0;

        void Flush(bool closed)
        {
            if (points is { Count: > 0 })
            {
                result.Add(new SvgSubpath(points, closed));
            }

            points = null;
        }

        bool Add(Vector2 p)
        {
            if (points == null)
            {
                points = [current];
                total++;
            }

            points.Add(p);
            return ++total <= MaxPoints;
        }

        var command = '\0';
        while (!reader.AtEnd)
        {
            if (char.IsAsciiLetter(reader.Peek()))
            {
                command = reader.ReadChar();
                if ("MmLlHhVvCcSsQqTtAaZz".IndexOf(command) < 0)
                {
                    return false;
                }
            }
            else if (command == '\0' || command is 'Z' or 'z')
            {
                // Numbers before any command, or after Z without a new command.
                return false;
            }

            var relative = char.IsLower(command);
            var origin = relative ? current : Vector2.Zero;
            var upper = char.ToUpperInvariant(command);

            switch (upper)
            {
                case 'M':
                    if (!ReadPoint(ref reader, origin, out var moveTo))
                    {
                        return false;
                    }

                    Flush(false);
                    current = start = moveTo;
                    lastControl = null;

                    // Further pairs after a moveto are implicit linetos.
                    command = relative ? 'l' : 'L';
                    break;

                case 'L':
                    if (!ReadPoint(ref reader, origin, out var lineTo) || !Add(lineTo))
                    {
                        return false;
                    }

                    current = lineTo;
                    lastControl = null;
                    break;

                case 'H':
                    if (!reader.TryReadNumber(out var x))
                    {
                        return false;
                    }

                    var h = new Vector2(relative ? current.X + x : x, current.Y);
                    if (!Add(h))
                    {
                        return false;
                    }

                    current = h;
                    lastControl = null;
                    break;

                case 'V':
                    if (!reader.TryReadNumber(out var y))
                    {
                        return false;
                    }

                    var v = new Vector2(current.X, relative ? current.Y + y : y);
                    if (!Add(v))
                    {
                        return false;
                    }

                    current = v;
                    lastControl = null;
                    break;

                case 'C':
                case 'S':
                    Vector2 c1;
                    if (upper == 'C')
                    {
                        if (!ReadPoint(ref reader, origin, out c1))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        c1 = lastControl is { } lc && "CcSs".Contains(lastCommand) ? (2 * current) - lc : current;
                    }

                    if (!ReadPoint(ref reader, origin, out var c2) || !ReadPoint(ref reader, origin, out var cubicEnd))
                    {
                        return false;
                    }

                    foreach (var p in Cubic(current, c1, c2, cubicEnd))
                    {
                        if (!Add(p))
                        {
                            return false;
                        }
                    }

                    current = cubicEnd;
                    lastControl = c2;
                    break;

                case 'Q':
                case 'T':
                    Vector2 q;
                    if (upper == 'Q')
                    {
                        if (!ReadPoint(ref reader, origin, out q))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        q = lastControl is { } lq && "QqTt".Contains(lastCommand) ? (2 * current) - lq : current;
                    }

                    if (!ReadPoint(ref reader, origin, out var quadEnd))
                    {
                        return false;
                    }

                    foreach (var p in Quadratic(current, q, quadEnd))
                    {
                        if (!Add(p))
                        {
                            return false;
                        }
                    }

                    current = quadEnd;
                    lastControl = q;
                    break;

                case 'A':
                    if (!reader.TryReadNumber(out var rx) || !reader.TryReadNumber(out var ry) || !reader.TryReadNumber(out var rotation)
                        || !reader.TryReadFlag(out var largeArc) || !reader.TryReadFlag(out var sweep)
                        || !ReadPoint(ref reader, origin, out var arcEnd))
                    {
                        return false;
                    }

                    foreach (var p in Arc(current, rx, ry, rotation, largeArc, sweep, arcEnd))
                    {
                        if (!Add(p))
                        {
                            return false;
                        }
                    }

                    current = arcEnd;
                    lastControl = null;
                    break;

                case 'Z':
                    if (points != null && current != start)
                    {
                        points.Add(start);
                    }

                    Flush(true);
                    current = start;
                    lastControl = null;
                    break;
            }

            lastCommand = command;
        }

        Flush(false);
        subpaths = result;
        return result.Count > 0;
    }

    private static bool ReadPoint(ref SvgNumberReader reader, Vector2 origin, out Vector2 point)
    {
        point = default;
        if (!reader.TryReadNumber(out var x) || !reader.TryReadNumber(out var y))
        {
            return false;
        }

        point = origin + new Vector2(x, y);
        return true;
    }

    private static int Steps(float length) => Math.Clamp((int)MathF.Ceiling(length / 4f), 2, 48);

    private static IEnumerable<Vector2> Cubic(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
    {
        var steps = Steps(Vector2.Distance(p0, p1) + Vector2.Distance(p1, p2) + Vector2.Distance(p2, p3));
        for (var i = 1; i <= steps; i++)
        {
            var t = (float)i / steps;
            var u = 1 - t;
            yield return (u * u * u * p0) + (3 * u * u * t * p1) + (3 * u * t * t * p2) + (t * t * t * p3);
        }
    }

    private static IEnumerable<Vector2> Quadratic(Vector2 p0, Vector2 p1, Vector2 p2)
    {
        var steps = Steps(Vector2.Distance(p0, p1) + Vector2.Distance(p1, p2));
        for (var i = 1; i <= steps; i++)
        {
            var t = (float)i / steps;
            var u = 1 - t;
            yield return (u * u * p0) + (2 * u * t * p1) + (t * t * p2);
        }
    }

    /// <summary>An elliptical arc, by the endpoint-to-centre conversion of SVG 1.1 appendix F.6.5.</summary>
    internal static IEnumerable<Vector2> Arc(Vector2 from, float rx, float ry, float rotationDegrees, bool largeArc, bool sweep, Vector2 to)
    {
        if (from == to)
        {
            yield break;
        }

        rx = MathF.Abs(rx);
        ry = MathF.Abs(ry);
        if (rx == 0 || ry == 0)
        {
            yield return to;
            yield break;
        }

        var phi = rotationDegrees * MathF.PI / 180f;
        var cos = MathF.Cos(phi);
        var sin = MathF.Sin(phi);

        var dx = (from.X - to.X) / 2;
        var dy = (from.Y - to.Y) / 2;
        var x1 = (cos * dx) + (sin * dy);
        var y1 = (-sin * dx) + (cos * dy);

        // Radii too small for the endpoints are scaled up, as the spec says.
        var lambda = (x1 * x1 / (rx * rx)) + (y1 * y1 / (ry * ry));
        if (lambda > 1)
        {
            var scale = MathF.Sqrt(lambda);
            rx *= scale;
            ry *= scale;
        }

        var numerator = (rx * rx * ry * ry) - (rx * rx * y1 * y1) - (ry * ry * x1 * x1);
        var denominator = (rx * rx * y1 * y1) + (ry * ry * x1 * x1);
        var factor = denominator == 0 ? 0 : MathF.Sqrt(MathF.Max(0, numerator / denominator));
        if (largeArc == sweep)
        {
            factor = -factor;
        }

        var cx1 = factor * rx * y1 / ry;
        var cy1 = factor * -ry * x1 / rx;
        var cx = (cos * cx1) - (sin * cy1) + ((from.X + to.X) / 2);
        var cy = (sin * cx1) + (cos * cy1) + ((from.Y + to.Y) / 2);

        var theta1 = Angle(1, 0, (x1 - cx1) / rx, (y1 - cy1) / ry);
        var delta = Angle((x1 - cx1) / rx, (y1 - cy1) / ry, (-x1 - cx1) / rx, (-y1 - cy1) / ry);
        if (!sweep && delta > 0)
        {
            delta -= 2 * MathF.PI;
        }
        else if (sweep && delta < 0)
        {
            delta += 2 * MathF.PI;
        }

        var steps = Math.Clamp((int)MathF.Ceiling(MathF.Abs(delta) * MathF.Max(rx, ry) / 4f), 2, 96);
        for (var i = 1; i < steps; i++)
        {
            var angle = theta1 + (delta * i / steps);
            var ex = rx * MathF.Cos(angle);
            var ey = ry * MathF.Sin(angle);
            yield return new Vector2((cos * ex) - (sin * ey) + cx, (sin * ex) + (cos * ey) + cy);
        }

        yield return to;
    }

    private static float Angle(float ux, float uy, float vx, float vy)
    {
        var angle = MathF.Atan2((ux * vy) - (uy * vx), (ux * vx) + (uy * vy));
        return float.IsFinite(angle) ? angle : 0;
    }
}
