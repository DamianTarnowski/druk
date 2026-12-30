using System.Collections.Frozen;

namespace Druk.Typography;

/// <summary>Spaces at which a line must not end, by the customs of a language.</summary>
internal static class LineRules
{
    private static readonly FrozenSet<string> PolishBefore = FrozenSet.ToFrozenSet(
        ["art.", "ust.", "pkt", "pkt.", "lit.", "nr", "poz.", "par.", "zał.", "s.", "str.", "tj.", "tzw.", "ok.", "sygn.", "dr", "mgr", "inż.", "prof.", "ul.", "al.", "pl.", "os.", "godz.", "§", "§§", "nip", "regon", "krs"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> PolishAfterNumber = FrozenSet.ToFrozenSet(
        ["zł", "gr", "pln", "eur", "usd", "tys.", "mln", "mld", "r.", "%", "szt.", "kg", "g", "km", "m", "cm", "mm", "m²", "m³", "l", "h", "min", "godz.", "°c", "kwh"], StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> PolishMonths = FrozenSet.ToFrozenSet(
        ["stycznia", "lutego", "marca", "kwietnia", "maja", "czerwca", "lipca", "sierpnia", "września", "października", "listopada", "grudnia"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Marks the spaces that hold the words around them together.</summary>
    public static void Hold(ReadOnlySpan<char> text, string? language, Span<bool> held)
    {
        var polish = Is(language, "pl");
        if (!polish && !Is(language, "cs") && !Is(language, "sk")) return;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '\n' or '\u200B') start = i + 1;
            if (text[i] != ' ') continue;
            var left = text[start..i].TrimStart("(„\"«[");
            start = i + 1;
            if (left.IsEmpty || i + 1 == text.Length || text[i + 1] is ' ' or '\n') continue;
            var rest = text[(i + 1)..];
            var end = rest.IndexOfAny(' ', '\n');
            held[i] = left.Length == 1 && char.IsLetter(left[0]) || polish && Polish(left, end < 0 ? rest : rest[..end]);
        }
    }

    private static bool Is(string? language, string code) =>
        language is not null && language.StartsWith(code, StringComparison.OrdinalIgnoreCase) && (language.Length == 2 || language[2] is '-' or '_');

    private static bool Polish(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        if (left.Length <= 5 && PolishBefore.Contains(left.ToString())) return true;
        if (!char.IsAsciiDigit(left[^1])) return false;
        var bare = right.TrimEnd(",;:)!?”\"");
        if (bare.Length is > 0 and <= 5 && (PolishAfterNumber.Contains(bare.ToString()) || bare[^1] == '.' && PolishAfterNumber.Contains(bare[..^1].ToString()))) return true;
        var digits = left.TrimStart("-+−");
        if (digits.Length > 3 || digits.IndexOfAnyExceptInRange('0', '9') >= 0) return false;
        if (digits.Length <= 2 && bare.TrimEnd('.').Length <= 12 && PolishMonths.Contains(bare.TrimEnd('.').ToString())) return true;
        // 1 234 567,89: a group of up to three digits before a group of exactly three
        return right.Length >= 3 && right[..3].IndexOfAnyExceptInRange('0', '9') < 0 && (right.Length == 3 || !char.IsAsciiDigit(right[3]));
    }
}
