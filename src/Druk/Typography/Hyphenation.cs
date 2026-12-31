using System.Globalization;

namespace Druk;

/// <summary>
/// Where the words of a language may be divided at the end of a line, by the patterns of F. M. Liang that TeX and most word processors use. The package
/// Druk.Hyphenation has them for a dozen languages. Set it as <see cref="TextStyle.Hyphenation"/>.
/// </summary>
public sealed class Hyphenation
{
    private const int LongestWord = 100, LongestPattern = 60;

    // A tree of letters, one level after another: the children of a node stand together, in the order of their letters.
    private readonly char[] _letters;
    private readonly int[] _children; // where the children of every node start; those of the next node start where they end
    private readonly int[] _levels;   // where the digits of the pattern that ends in a node start, or -1
    private readonly byte[] _digits;
    private readonly Dictionary<string, int[]> _exceptions;
    private readonly int _left, _right;

    /// <summary>Whether an apostrophe belongs to the word, as in French and Ukrainian, because there are patterns with one.</summary>
    internal bool KnowsApostrophes { get; }

    private Hyphenation((string Letters, byte[] Digits)[] patterns, Dictionary<string, int[]> exceptions, int left, int right)
    {
        (_exceptions, _left, _right) = (exceptions, left, right);
        KnowsApostrophes = patterns.Any(pattern => pattern.Letters.Contains('\''));
        List<char> letters = ['\0'];
        List<int> children = [], levels = [];
        List<byte> digits = [];
        var level = new List<(int From, int To)> { (0, patterns.Length) }; // which patterns go through each node of this level
        for (var depth = 0; level.Count > 0; depth++)
        {
            var next = new List<(int, int)>();
            foreach (var (from, to) in level)
            {
                var at = from;
                levels.Add(-1);
                if (at < to && patterns[at].Letters.Length == depth)
                {
                    levels[^1] = digits.Count;
                    digits.AddRange(patterns[at++].Digits);
                }
                children.Add(letters.Count);
                while (at < to)
                {
                    var (start, letter) = (at, patterns[at].Letters[depth]);
                    while (at < to && patterns[at].Letters[depth] == letter) at++;
                    letters.Add(letter);
                    next.Add((start, at));
                }
            }
            level = next;
        }
        children.Add(letters.Count);
        (_letters, _children, _levels, _digits) = ([.. letters], [.. children], [.. levels], [.. digits]);
    }

    /// <summary>Reads patterns as TeX has them: <c>.ab1c a2bc3</c>, with an odd digit where a word may be divided and an even one where it may not.</summary>
    /// <param name="patterns">The patterns, with spaces or ends of lines between them.</param>
    /// <param name="exceptions">Words that the patterns get wrong, with hyphens where they may be divided: <c>ta-ble pro-ject</c>.</param>
    /// <param name="left">The fewest letters that stay before the hyphen.</param>
    /// <param name="right">The fewest letters that go to the next line.</param>
    /// <exception cref="FormatException">The text is not a list of patterns.</exception>
    public static Hyphenation Load(string patterns, string exceptions = "", int left = 2, int right = 2)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(exceptions);
        ArgumentOutOfRangeException.ThrowIfLessThan(left, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(right, 1);
        var found = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var word in patterns.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var letters = Lower(string.Concat(word.Where(ch => !char.IsAsciiDigit(ch))));
            if (letters.Length is 0 or > LongestPattern || word.Zip(word.Skip(1), (one, next) => char.IsAsciiDigit(one) && char.IsAsciiDigit(next)).Contains(true)) throw new FormatException($"'{word}' is not a pattern.");
            var digits = new byte[letters.Length + 1];
            var at = 0;
            foreach (var ch in word)
                if (!char.IsAsciiDigit(ch)) at++;
                else digits[at] = (byte)(ch - '0');
            found[letters] = digits;
        }
        var words = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (var word in exceptions.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var places = new List<int>();
            var letters = 0;
            foreach (var ch in word)
                if (ch != '-') letters++;
                else places.Add(letters);
            words[Lower(word.Replace("-", ""))] = [.. places];
        }
        return new([.. found.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value))], words, left, right);
    }

    /// <summary>The word with soft hyphens (U+00AD) where it may be divided.</summary>
    /// <param name="word">A single word: letters and nothing else.</param>
    public string Divide(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        var places = new bool[word.Length];
        Mark(word, places);
        return string.Concat(word.Select((ch, i) => places[i] ? "\u00AD" + ch : ch.ToString()));
    }

    /// <summary>Marks the letters of a word that may be the first ones in a new line.</summary>
    internal void Mark(ReadOnlySpan<char> word, Span<bool> places)
    {
        if (word.Length > LongestWord || word.Length - _right < _left) return;
        Span<char> text = stackalloc char[word.Length + 2]; // with a full stop on both sides, which is how patterns call the ends of a word
        text[0] = text[^1] = '.';
        for (var i = 0; i < word.Length; i++) text[i + 1] = word[i] == '’' ? '\'' : char.ToLowerInvariant(word[i]);
        if (_exceptions.Count > 0 && _exceptions.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(text[1..^1], out var known))
        {
            foreach (var place in known) if (place >= _left && place <= word.Length - _right && !IsMark(word[place])) places[place] = true;
            return;
        }
        Span<byte> levels = stackalloc byte[text.Length + 1];
        levels.Clear();
        for (var start = 0; start < text.Length; start++)
            for (int at = start, node = 0; ; at++)
            {
                if (_levels[node] is >= 0 and var digits)
                    for (var i = 0; i <= at - start; i++) levels[start + i] = Math.Max(levels[start + i], _digits[digits + i]);
                if (at == text.Length) break;
                var (from, to) = (_children[node], _children[node + 1]);
                node = from + _letters.AsSpan(from, to - from).BinarySearch(text[at]);
                if (node < from) break;
            }
        for (var i = _left; i <= word.Length - _right; i++) if (levels[i + 1] % 2 == 1 && !IsMark(word[i])) places[i] = true;
    }

    /// <summary>An accent written on its own belongs to the letter before it, and so does the second half of a rare letter.</summary>
    private static bool IsMark(char ch) => char.IsLowSurrogate(ch) || ch >= 0x300 && char.GetUnicodeCategory(ch) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;

    private static string Lower(string text) => string.Create(text.Length, text, (to, from) =>
    {
        for (var i = 0; i < to.Length; i++) to[i] = char.ToLowerInvariant(from[i]);
    });
}
