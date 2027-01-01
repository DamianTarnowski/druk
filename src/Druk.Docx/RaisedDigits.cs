using System.Buffers;

namespace Druk.Docx;

/// <summary>Digits above and below the line. In a Word file they are ordinary ones with a look, so article 417¹ reads 4171 there.</summary>
internal static class RaisedDigits
{
    private const string Above = "⁰¹²³⁴⁵⁶⁷⁸⁹", Below = "₀₁₂₃₄₅₆₇₈₉";

    /// <summary>All signs that stand above or below the line as such.</summary>
    public static readonly SearchValues<char> All = SearchValues.Create(Above + Below + "⁻₋");

    /// <summary>A digit as it is written above or below the line.</summary>
    public static char Lifted(char digit, bool isRaised) => (isRaised ? Above : Below)[digit - '0'];

    /// <summary>A text with all such digits as ordinary ones, sign by sign.</summary>
    public static string Lower(string text) => !text.AsSpan().ContainsAny(All) ? text : string.Create(text.Length, text, (to, from) =>
    {
        for (var i = 0; i < to.Length; i++) to[i] = from[i] switch { '⁻' or '₋' => '-', var one when Above.IndexOf(one) is >= 0 and var digit => (char)('0' + digit), var one when Below.IndexOf(one) is >= 0 and var digit => (char)('0' + digit), var one => one };
    });

    /// <summary>A text by somebody who writes such digits as people see them, with the words in the same way that have them in another text and are written here as the file holds them.</summary>
    /// <param name="text">What somebody says.</param>
    /// <param name="shown">The other text as people see it.</param>
    /// <param name="held">The same as the file holds it, sign by sign.</param>
    public static string Lift(string text, string shown, string held)
    {
        var known = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (from, to) in Words(shown))
            if (shown[from..to] is var seen && held[from..to] is var own && own != seen) known.TryAdd(own, seen);
        if (known.Count == 0) return text;
        foreach (var (from, to) in Words(shown)) if (known.ContainsKey(shown[from..to])) known[shown[from..to]] = null; // it stands there in both ways, so each means itself
        var made = text.ToCharArray();
        foreach (var (from, to) in Words(text)) if (known.GetValueOrDefault(text[from..to]) is { } seen) seen.CopyTo(made.AsSpan(from));
        return new(made);
    }

    // Letters and digits that stand together.
    private static IEnumerable<(int From, int To)> Words(string text)
    {
        for (var at = 0; at < text.Length; at++)
        {
            var from = at;
            while (at < text.Length && (char.IsLetterOrDigit(text[at]) || All.Contains(text[at]))) at++;
            if (at > from) yield return (from, at);
        }
    }
}
