using System.Globalization;

namespace Druk.Vector;

/// <summary>Reads numbers one after another out of the attributes of an SVG file, which may be written with commas, spaces or nothing between them.</summary>
internal ref struct Scanner(ReadOnlySpan<char> text)
{
    /// <summary>Larger numbers mean nothing in a drawing, and readers of PDF files count with small ones.</summary>
    public const double Most = 10_000_000;

    private readonly ReadOnlySpan<char> _text = text;
    private int _at;

    public readonly bool Ended => _at >= _text.Length;

    public readonly char Next => _at < _text.Length ? _text[_at] : '\0';

    public readonly ReadOnlySpan<char> Rest => _text[_at..];

    public void Skip(int count = 1) => _at += count;

    public void Space()
    {
        while (_at < _text.Length && _text[_at] is ' ' or '\t' or '\n' or '\r' or '\f') _at++;
    }

    /// <summary>Spaces with at most one comma among them. False when there is a comma.</summary>
    public bool Comma()
    {
        Space();
        if (Next != ',') return false;
        _at++;
        Space();
        return true;
    }

    /// <summary>The first words of a text. Splitting it would note the place of every space, and there may be a million.</summary>
    public static List<string> Words(ReadOnlySpan<char> text, int most, string between = " \t\n\r")
    {
        var words = new List<string>();
        while (words.Count < most && text.IndexOfAnyExcept(between) is >= 0 and var start)
        {
            text = text[start..];
            var end = text.IndexOfAny(between);
            words.Add((end < 0 ? text : text[..end]).ToString());
            text = end < 0 ? [] : text[end..];
        }
        return words;
    }

    /// <summary>Letters, digits and hyphens: a name.</summary>
    public ReadOnlySpan<char> Name()
    {
        var start = _at;
        while (_at < _text.Length && (char.IsAsciiLetterOrDigit(_text[_at]) || _text[_at] is '-' or '_')) _at++;
        return _text[start.._at];
    }

    /// <summary>A number after ISO spaces, or false, and then nothing but the spaces has been read.</summary>
    public bool Number(out double value)
    {
        Space();
        var (start, at) = (_at, _at);
        if (at < _text.Length && _text[at] is '+' or '-') at++;
        var digits = Digits(ref at);
        if (at < _text.Length && _text[at] == '.')
        {
            at++;
            digits += Digits(ref at);
        }
        value = 0;
        if (digits == 0) return false;
        if (at < _text.Length && _text[at] is 'e' or 'E') // "1em" is a one and a unit
        {
            var power = at + 1;
            if (power < _text.Length && _text[power] is '+' or '-') power++;
            if (Digits(ref power) > 0) at = power;
        }
        if (!double.TryParse(_text[start..at], NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !(Math.Abs(value) <= Most)) return false;
        _at = at;
        return true;
    }

    /// <summary>One of the flags of an arc, which may stand right before the next number.</summary>
    public bool Flag(out bool value)
    {
        Space();
        value = Next == '1';
        if (Next is not ('0' or '1')) return false;
        _at++;
        return true;
    }

    private readonly int Digits(ref int at)
    {
        var start = at;
        while (at < _text.Length && char.IsAsciiDigit(_text[at])) at++;
        return at - start;
    }
}
