using System.Numerics;

namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>
/// A plain RGB pixel buffer with anti-aliased polygon filling (non-zero winding, 4×4 coverage samples per pixel),
/// enough to draw the simple shapes a sanitised season card SVG is made of without a drawing library.
/// </summary>
public sealed class RgbCanvas
{
    private const int SubRows = 4;

    private readonly float[] _pixels;

    public RgbCanvas(int width, int height, Vector3 background)
    {
        Width = width;
        Height = height;
        _pixels = new float[width * height * 3];
        for (var i = 0; i < width * height; i++)
        {
            _pixels[i * 3] = background.X;
            _pixels[(i * 3) + 1] = background.Y;
            _pixels[(i * 3) + 2] = background.Z;
        }
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>
    /// Fills the area covered by <paramref name="polygons"/> (each closed implicitly; overlaps count once under the
    /// non-zero rule) with <paramref name="colour"/> at <paramref name="alpha"/>, inside <paramref name="clip"/>.
    /// </summary>
    public void Fill(IReadOnlyList<IReadOnlyList<Vector2>> polygons, Vector3 colour, float alpha, RectangleBounds clip)
    {
        if (alpha <= 0)
        {
            return;
        }

        var edges = new List<(float X0, float Y0, float X1, float Y1, int Dir)>();
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var polygon in polygons)
        {
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(b.X) || !float.IsFinite(b.Y))
                {
                    return;
                }

                minX = Math.Min(minX, a.X);
                maxX = Math.Max(maxX, a.X);
                minY = Math.Min(minY, a.Y);
                maxY = Math.Max(maxY, a.Y);
                if (a.Y != b.Y)
                {
                    edges.Add(a.Y < b.Y ? (a.X, a.Y, b.X, b.Y, 1) : (b.X, b.Y, a.X, a.Y, -1));
                }
            }
        }

        if (edges.Count == 0)
        {
            return;
        }

        var x0 = Math.Max(clip.Left, (int)MathF.Floor(minX));
        var x1 = Math.Min(clip.Right, (int)MathF.Ceiling(maxX));
        var y0 = Math.Max(clip.Top, (int)MathF.Floor(minY));
        var y1 = Math.Min(clip.Bottom, (int)MathF.Ceiling(maxY));
        if (x0 >= x1 || y0 >= y1)
        {
            return;
        }

        var span = x1 - x0;
        var coverage = new float[span];
        var crossings = new List<(float X, int Dir)>();
        const float weight = 1f / SubRows;

        for (var py = y0; py < y1; py++)
        {
            Array.Clear(coverage);
            var any = false;

            for (var s = 0; s < SubRows; s++)
            {
                var y = py + ((s + 0.5f) / SubRows);
                crossings.Clear();
                foreach (var e in edges)
                {
                    if (y >= e.Y0 && y < e.Y1)
                    {
                        crossings.Add((e.X0 + ((y - e.Y0) / (e.Y1 - e.Y0) * (e.X1 - e.X0)), e.Dir));
                    }
                }

                if (crossings.Count < 2)
                {
                    continue;
                }

                crossings.Sort((p, q) => p.X.CompareTo(q.X));
                var winding = 0;
                for (var i = 0; i < crossings.Count - 1; i++)
                {
                    winding += crossings[i].Dir;
                    if (winding == 0)
                    {
                        continue;
                    }

                    var xa = Math.Clamp(crossings[i].X, x0, x1);
                    var xb = Math.Clamp(crossings[i + 1].X, x0, x1);
                    if (xb <= xa)
                    {
                        continue;
                    }

                    any = true;
                    AddSpan(coverage, xa - x0, xb - x0, weight);
                }
            }

            if (!any)
            {
                continue;
            }

            for (var i = 0; i < span; i++)
            {
                var a = Math.Min(1f, coverage[i]) * alpha;
                if (a <= 0)
                {
                    continue;
                }

                var index = ((py * Width) + x0 + i) * 3;
                _pixels[index] += (colour.X - _pixels[index]) * a;
                _pixels[index + 1] += (colour.Y - _pixels[index + 1]) * a;
                _pixels[index + 2] += (colour.Z - _pixels[index + 2]) * a;
            }
        }
    }

    /// <summary>The pixels as 8-bit RGB, row by row.</summary>
    public byte[] ToRgbBytes()
    {
        var bytes = new byte[_pixels.Length];
        for (var i = 0; i < _pixels.Length; i++)
        {
            bytes[i] = (byte)Math.Clamp((int)MathF.Round(_pixels[i] * 255f), 0, 255);
        }

        return bytes;
    }

    private static void AddSpan(float[] coverage, float xa, float xb, float weight)
    {
        var ia = (int)xa;
        var ib = (int)xb;
        if (ia == ib)
        {
            coverage[ia] += (xb - xa) * weight;
            return;
        }

        coverage[ia] += (ia + 1 - xa) * weight;
        for (var i = ia + 1; i < ib && i < coverage.Length; i++)
        {
            coverage[i] += weight;
        }

        if (ib < coverage.Length)
        {
            coverage[ib] += (xb - ib) * weight;
        }
    }
}
