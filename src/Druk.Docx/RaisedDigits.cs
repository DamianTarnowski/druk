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

    /// <summary>A text in which the words that stand in another one, with their digits above or below the line, are written as the file has them.</summary>
    /// <param name="text">What somebody says.</param>
    /// <param name="shown">The other text as people see it.</param>
    /// <param name="held">The same as the file has it, sign by sign.</param>
    public static string Lower(string text, ReadOnlySpan<char> shown, ReadOnlySpan<char> held)
    {
        if (!text.AsSpan().ContainsAny(All)) return text;
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, to) in Words(shown.ToString()))
            if (!shown[from..to].SequenceEqual(held[from..to])) known.TryAdd(shown[from..to].ToString(), held[from..to].ToString());
        if (known.Count == 0) return text;
        var made = text.ToCharArray();
        foreach (var (from, to) in Words(text)) if (known.TryGetValue(text[from..to], out var its)) its.CopyTo(made.AsSpan(from));
        return new(made);
    }

    // Letters and digits that stand together, with one of them above or below the line.
    private static IEnumerable<(int From, int To)> Words(string text)
    {
        for (var at = 0; at < text.Length; at++)
        {
            var (from, isOne) = (at, false);
            for (; at < text.Length && (char.IsLetterOrDigit(text[at]) || All.Contains(text[at])); at++) isOne |= All.Contains(text[at]);
            if (isOne) yield return (from, at);
        }
    }
}
