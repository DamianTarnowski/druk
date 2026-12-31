using System.Buffers;
using System.Collections.Frozen;

namespace Druk.Typography;

/// <summary>Spaces at which a line must not end, by the customs of a language.</summary>
internal static class LineRules
{
    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> PolishBefore = Words(
        ["sp.", "p.", "pp.", "np.", "por.", "zob.", "tel.", "lok.", "św.", "ks.", "art.", "ust.", "pkt", "pkt.", "lit.", "nr", "poz.", "par.", "zał.", "s.", "str.", "tj.", "tzw.", "ok.", "sygn.", "dr", "mgr", "inż.", "prof.", "ul.", "al.", "pl.", "os.", "godz.", "§", "§§", "nip", "regon", "krs"]);

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> PolishAfterNumber = Words(
        ["zł", "gr", "pln", "eur", "usd", "tys.", "mln", "mld", "r.", "%", "szt.", "kg", "g", "km", "m", "cm", "mm", "m²", "m³", "l", "h", "min", "godz.", "°c", "kwh"]);

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> PolishMonths = Words(
        ["stycznia", "lutego", "marca", "kwietnia", "maja", "czerwca", "lipca", "sierpnia", "września", "października", "listopada", "grudnia"]);

    /// <summary>Words to look up in a text without copying them out of it.</summary>
    private static FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> Words(string[] words) => words.ToFrozenSet(StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>All that a word may end at: spaces of every kind and ends of lines.</summary>
    private static readonly SearchValues<char> Ends = SearchValues.Create(" \t\n\r\u00A0\u2007\u200B\u2028\u2029\u202F");

    /// <summary>The same for a text in pieces, of which some went and others came in their place. An old amount and the new one right behind it are two words, although nothing is between them.</summary>
    public static void Hold(ReadOnlySpan<char> text, string? language, Span<bool> held, IEnumerable<(int Length, ChangeKind? Kind)> pieces)
    {
        var (from, at) = (0, 0);
        ChangeKind? before = null;
        foreach (var (length, kind) in pieces)
        {
            if (kind is not null && before is not null && kind != before)
            {
                Hold(text[from..at], language, held[from..at]);
                from = at;
            }
            if (length == 0) continue;
            at += length;
            before = kind;
        }
        Hold(text[from..], language, held[from..]);
    }

    /// <summary>Marks the spaces that hold the words around them together.</summary>
    public static void Hold(ReadOnlySpan<char> text, string? language, Span<bool> held)
    {
        var polish = Is(language, "pl");
        if (!polish && !Is(language, "cs") && !Is(language, "sk")) return;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != ' ')
            {
                if (Ends.Contains(text[i])) start = i + 1;
                continue;
            }
            var left = text[start..i].TrimStart("(„\"«[");
            start = i + 1;
            while (start < text.Length && text[start] == ' ') start++; // several spaces hold as one or not at all
            if (!left.IsEmpty && start < text.Length && text[start] is not ('\n' or '\r' or '\u2028' or '\u2029'))
            {
                var rest = text[start..];
                var end = rest.IndexOfAny(Ends);
                held[i..start].Fill(left.Length == 1 && char.IsLetter(left[0]) || polish && Polish(left, end < 0 ? rest : rest[..end]));
            }
            i = start - 1;
        }
    }

    /// <summary>Whether this is the name of a language, as in RFC 3066: letters, and after hyphens letters and digits, never more than eight. A single letter says that the rest is somebody's own.</summary>
    public static bool IsLanguage(string text)
    {
        var parts = text.Split('-');
        return Array.TrueForAll(parts, part => part.Length is > 0 and <= 8 && part.All(char.IsAsciiLetterOrDigit)) && parts[0].All(char.IsAsciiLetter)
            && (parts[0].Length > 1 || parts.Length > 1 && parts[0] is "i" or "I" or "x" or "X");
    }

    private static bool Is(string? language, string code) =>
        language is not null && language.StartsWith(code, StringComparison.OrdinalIgnoreCase) && (language.Length == 2 || language[2] is '-' or '_');

    private static bool Polish(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        if (left.Length <= 5 && PolishBefore.Contains(left)) return true;
        if (!char.IsAsciiDigit(left[^1])) return false;
        var bare = right.TrimEnd(",;:)!?”\"");
        if (bare.Length is > 0 and <= 5 && (PolishAfterNumber.Contains(bare) || bare[^1] == '.' && PolishAfterNumber.Contains(bare[..^1]))) return true;
        var digits = left.TrimStart("-+−");
        if (digits.Length > 3 || digits.IndexOfAnyExceptInRange('0', '9') >= 0) return false;
        if (digits.Length <= 2 && bare.TrimEnd('.').Length <= 12 && PolishMonths.Contains(bare.TrimEnd('.'))) return true;
        // 1 234 567,89: a group of up to three digits before a group of exactly three
        return right.Length >= 3 && right[..3].IndexOfAnyExceptInRange('0', '9') < 0 && (right.Length == 3 || !char.IsAsciiDigit(right[3]));
    }

    /// <summary>Whether the hyphen here joins two words, so that a line may end after it: Kowalska-Nowak, but not e-mail or 2026-01-02.</summary>
    public static bool IsBetweenWords(ReadOnlySpan<char> text, int at) =>
        at >= 2 && at + 2 < text.Length && char.IsLetter(text[at - 2]) && char.IsLetter(text[at - 1]) && char.IsLetter(text[at + 1]) && char.IsLetter(text[at + 2]);

    /// <summary>Whether the word around this place is an address or a path, whose hyphens belong to it, and where the word starts and ends.</summary>
    public static (int Start, int End, bool IsAddress) WordAt(ReadOnlySpan<char> text, int at)
    {
        var (start, end) = (at, at);
        while (start > 0 && !IsSpace(text[start - 1])) start--;
        while (end < text.Length && !IsSpace(text[end])) end++;
        for (var i = start + 1; i < end - 1; i++)
            if (text[i] is '/' or '\\' or '@' or '_' or '=' or '&' or '#' || text[i] is '.' or ':' && char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i + 1])) return (start, end, true);
        return (start, end, false);

        static bool IsSpace(char ch) => ch == '\u200B' || char.IsWhiteSpace(ch);
    }

    /// <summary>Marks the letters that may be the first ones in a new line, in all words of a part of a text that nobody has divided by hand.</summary>
    /// <param name="text">The whole text.</param>
    /// <param name="from">Where the part starts.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="hyphenation">The rules of its language.</param>
    /// <param name="places">Where the marks go, one for every character of the text.</param>
    /// <param name="last">The word looked at last, for the next part, so that no word is looked at once for each of its parts.</param>
    public static void Divide(string text, int from, int to, Hyphenation hyphenation, Span<bool> places, ref (int End, bool IsWhole) last)
    {
        for (var at = from; at < to; at++)
        {
            if (!char.IsLetter(text[at])) continue;
            if (at >= last.End)
            {
                var word = WordAt(text, at);
                last = (Math.Max(at + 1, word.End), word.IsAddress || text.AsSpan(word.Start, word.End - word.Start).Contains('\u00AD'));
            }
            var end = Math.Min(last.End, to);
            if (last.IsWhole)
            {
                at = end - 1;
                continue;
            }
            for (var i = at; i < end; i++)
            {
                var start = i;
                while (i < end && (IsLetter(text[i]) || IsInside(i))) i++;
                // A word that goes on in another part, or has digits in it, stays whole.
                if (i - start < 2 || Goes(start - 1) || Goes(i)) continue;
                hyphenation.Mark(text.AsSpan(start, i - start), places[start..i]);
            }
            at = end - 1;
        }

        bool Goes(int at) => at >= 0 && at < text.Length && (IsLetter(text[at]) || char.IsDigit(text[at]) || IsInside(at));

        bool IsInside(int at) => text[at] is '\'' or '’' && hyphenation.KnowsApostrophes && at > 0 && at + 1 < text.Length && IsLetter(text[at - 1]) && IsLetter(text[at + 1]);

        static bool IsLetter(char ch) => char.IsLetter(ch) || ch >= 0x300 && char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark;
    }

    /// <summary>Whether a word too long for any line, as an address on the web may be, is better cut after this character than between two letters.</summary>
    public static bool IsSeam(ReadOnlySpan<char> text, int at)
    {
        if (!IsMark(text[at]) || at + 1 >= text.Length || IsMark(text[at + 1])) return false;
        return text[at] is not ('.' or ',' or ':') || !char.IsAsciiDigit(text[at + 1]); // not in the middle of an amount

        static bool IsMark(char ch) => ch is '/' or '?' or '&' or '=' or '_' or '@' or '-' or '+' or ';' or '#' or '.' or ',' or ':';
    }
}
