using System.Numerics;

namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>Parses an SVG <c>transform</c> list (matrix, translate, scale, rotate, skewX, skewY) into one matrix.</summary>
public static class SvgTransform
{
    public const int MaxLength = 300;

    public static bool TryParse(string? value, out Matrix3x2 matrix)
    {
        matrix = Matrix3x2.Identity;
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength)
        {
            return false;
        }

        var text = value.AsSpan();
        var i = 0;
        var any = false;
        while (true)
        {
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == ','))
            {
                i++;
            }

            if (i >= text.Length)
            {
                break;
            }

            var nameStart = i;
            while (i < text.Length && char.IsAsciiLetter(text[i]))
            {
                i++;
            }

            var name = text[nameStart..i].ToString();
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            if (i >= text.Length || text[i] != '(')
            {
                return false;
            }

            var close = text[i..].IndexOf(')');
            if (close < 0)
            {
                return false;
            }

            var args = new List<float>();
            var reader = new SvgNumberReader(text.Slice(i + 1, close - 1));
            while (!reader.AtEnd)
            {
                if (!reader.TryReadNumber(out var n) || args.Count >= 6)
                {
                    return false;
                }

                args.Add(n);
            }

            i += close + 1;
            if (!TryBuild(name, args, out var step))
            {
                return false;
            }

            // Each function applies to what follows it, so later ones are applied to points first.
            matrix = step * matrix;
            any = true;
        }

        return any;
    }

    private static bool TryBuild(string name, List<float> a, out Matrix3x2 m)
    {
        m = Matrix3x2.Identity;
        switch (name)
        {
            case "matrix" when a.Count == 6:
                m = new Matrix3x2(a[0], a[1], a[2], a[3], a[4], a[5]);
                return true;
            case "translate" when a.Count is 1 or 2:
                m = Matrix3x2.CreateTranslation(a[0], a.Count == 2 ? a[1] : 0);
                return true;
            case "scale" when a.Count is 1 or 2:
                m = Matrix3x2.CreateScale(a[0], a.Count == 2 ? a[1] : a[0]);
                return true;
            case "rotate" when a.Count is 1 or 3:
                var radians = a[0] * MathF.PI / 180f;
                m = a.Count == 3
                    ? Matrix3x2.CreateRotation(radians, new Vector2(a[1], a[2]))
                    : Matrix3x2.CreateRotation(radians);
                return true;
            case "skewX" when a.Count == 1:
                m = Matrix3x2.CreateSkew(a[0] * MathF.PI / 180f, 0);
                return true;
            case "skewY" when a.Count == 1:
                m = Matrix3x2.CreateSkew(0, a[0] * MathF.PI / 180f);
                return true;
            default:
                return false;
        }
    }
}
