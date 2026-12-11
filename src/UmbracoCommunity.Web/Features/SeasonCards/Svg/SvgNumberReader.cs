using System.Globalization;

namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>
/// Reads the numbers in SVG path data, point lists and transforms: separated by whitespace and/or one comma, or by
/// nothing at all where the grammar allows it (<c>1-2</c>, <c>.5.5</c>).
/// </summary>
internal ref struct SvgNumberReader
{
    private readonly ReadOnlySpan<char> _text;
    private int _position;

    public SvgNumberReader(ReadOnlySpan<char> text)
    {
        _text = text;
        _position = 0;
    }

    public int Position => _position;

    public bool AtEnd
    {
        get
        {
            SkipSeparators();
            return _position >= _text.Length;
        }
    }

    public char Peek()
    {
        SkipSeparators();
        return _position < _text.Length ? _text[_position] : '\0';
    }

    public char ReadChar()
    {
        SkipSeparators();
        return _text[_position++];
    }

    public bool NextIsNumber()
    {
        var c = Peek();
        return char.IsAsciiDigit(c) || c is '-' or '+' or '.';
    }

    /// <summary>An arc flag: a single 0 or 1, which may run straight into the next number (<c>a10 10 0 01 5 5</c>).</summary>
    public bool TryReadFlag(out bool flag)
    {
        flag = false;
        var c = Peek();
        if (c is not ('0' or '1'))
        {
            return false;
        }

        flag = c == '1';
        _position++;
        return true;
    }

    public bool TryReadNumber(out float value)
    {
        value = 0;
        SkipSeparators();
        var start = _position;
        var i = _position;

        if (i < _text.Length && _text[i] is '+' or '-')
        {
            i++;
        }

        var digits = 0;
        while (i < _text.Length && char.IsAsciiDigit(_text[i]))
        {
            i++;
            digits++;
        }

        if (i < _text.Length && _text[i] == '.')
        {
            i++;
            while (i < _text.Length && char.IsAsciiDigit(_text[i]))
            {
                i++;
                digits++;
            }
        }

        if (digits == 0)
        {
            return false;
        }

        if (i < _text.Length && _text[i] is 'e' or 'E')
        {
            var e = i + 1;
            if (e < _text.Length && _text[e] is '+' or '-')
            {
                e++;
            }

            var expDigits = 0;
            while (e < _text.Length && char.IsAsciiDigit(_text[e]))
            {
                e++;
                expDigits++;
            }

            if (expDigits > 0)
            {
                i = e;
            }
        }

        if (!float.TryParse(_text[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !float.IsFinite(value))
        {
            return false;
        }

        _position = i;
        return true;
    }

    private void SkipSeparators()
    {
        while (_position < _text.Length && (char.IsWhiteSpace(_text[_position]) || _text[_position] == ','))
        {
            _position++;
        }
    }
}
