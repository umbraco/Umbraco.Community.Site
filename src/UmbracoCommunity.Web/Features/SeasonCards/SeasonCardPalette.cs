using System.Globalization;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// The only colours a season card may use: the site's brand colours from <c>css/root.css</c> in StaticAssets
/// (<c>--color-identity-*</c> and the few greys, blue and green used alongside them). Keep in step with that file.
/// </summary>
public static class SeasonCardPalette
{
    /// <summary>The palette, as lower-case <c>#rrggbb</c>.</summary>
    public static readonly IReadOnlyList<string> Colours =
    [
        "#283a97", // --color-identity-blue
        "#1b264f", // --color-identity-dark
        "#000000", // --color-identity-darkest
        "#f1f0ee", // --color-identity-smoke
        "#ffffff", // --color-identity-white
        "#f79c37", // --color-identity-orange
        "#fad634", // --color-identity-yellow
        "#f5c1bc", // --color-identity-pink
        "#e3cce0", // --color-identity-red
        "#b3afbd", // --color-identity-purple
        "#5e6279", // --color-light-blue
        "#39d18c", // --color-green
        "#d9d9d9", // --color-grey
        "#707070", // --color-dark-grey
    ];

    private static readonly (string Hex, int R, int G, int B)[] Parsed =
        [.. Colours.Select(c => (c, Channel(c, 1), Channel(c, 3), Channel(c, 5)))];

    /// <summary>
    /// The palette colour closest to a <c>#rgb</c> or <c>#rrggbb</c> value (a weighted RGB distance), or null when the
    /// value is not such a hex colour.
    /// </summary>
    public static string? Snap(string? value)
    {
        if (!TryParseHex(value, out var r, out var g, out var b))
        {
            return null;
        }

        var best = Parsed[0];
        var bestDistance = double.MaxValue;
        foreach (var colour in Parsed)
        {
            // "Redmean" weighting: closer to how far apart colours look than plain RGB distance.
            var mean = (r + colour.R) / 2.0;
            var dr = r - colour.R;
            var dg = g - colour.G;
            var db = b - colour.B;
            var distance = ((512 + mean) * dr * dr / 256) + (4 * dg * dg) + ((767 - mean) * db * db / 256);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = colour;
            }
        }

        return best.Hex;
    }

    /// <summary>Reads <c>#rgb</c> or <c>#rrggbb</c> (any case). Anything else (names, <c>url(...)</c>, <c>rgb()</c>) is false.</summary>
    public static bool TryParseHex(string? value, out int r, out int g, out int b)
    {
        r = g = b = 0;
        var text = value?.Trim();
        if (text is not { Length: 4 or 7 } || text[0] != '#' || !text.AsSpan(1).ToString().All(Uri.IsHexDigit))
        {
            return false;
        }

        if (text.Length == 4)
        {
            r = Convert.ToInt32(new string(text[1], 2), 16);
            g = Convert.ToInt32(new string(text[2], 2), 16);
            b = Convert.ToInt32(new string(text[3], 2), 16);
            return true;
        }

        r = Channel(text, 1);
        g = Channel(text, 3);
        b = Channel(text, 5);
        return true;
    }

    private static int Channel(string hex, int index) =>
        int.Parse(hex.AsSpan(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
