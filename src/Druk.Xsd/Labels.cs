using System.Text;

namespace Druk;

/// <summary>What a field is called on the page, made from the words of the schema.</summary>
/// <param name="Text">The words, without the list of values that some of them end with.</param>
/// <param name="Choices">What values mean where the words say it: "1 - yes, 2 - no".</param>
internal sealed record Label(string Text, IReadOnlyDictionary<string, string>? Choices)
{
    private const string Means = "Wartość 1 oznacza ";

    /// <summary>Makes a label of the words of a schema, or of a name when there are none.</summary>
    public static Label Of(string? words, string name, Kind? kind)
    {
        if (words is null || Node.Line(words) is not { } text) return new(Named(name), null);
        Dictionary<string, string>? choices = null;
        // Only a field that has these values can have a list of what they mean. Elsewhere "1 - 3" is something else.
        if (kind?.Values?.ContainsKey("1") == true || kind?.Values is null && text.StartsWith(Means, StringComparison.Ordinal)) text = Divide(text, out choices) is { Length: > 0 } rest ? rest : Named(name);
        text = text.TrimEnd(' ', ':', ',', ';', '.');
        return new(text.Length == 0 ? Named(name) : char.IsLower(text[0]) && !text.StartsWith("e-", StringComparison.Ordinal) ? char.ToUpperInvariant(text[0]) + text[1..] : text, choices);
    }

    /// <summary>"Subject: 1 - contract, 2 - court ruling" is the label "Subject" and what 1 and 2 mean.</summary>
    private static string Divide(string text, out Dictionary<string, string>? choices)
    {
        choices = null;
        if (text.StartsWith(Means, StringComparison.Ordinal))
        {
            if (text.Contains("artość 2 ", StringComparison.Ordinal)) return text; // it tells about all of them, in sentences
            choices = new() { ["1"] = "" }; // yes
            return text[Means.Length..];
        }
        var (start, from) = (Mark(text, 1, 0, out var next), 0);
        if (start < 0) return text;
        choices = [];
        for (var number = 1; ; number++)
        {
            from = next;
            var end = Mark(text, number + 1, from, out next);
            var said = (end < 0 ? text[from..] : text[from..end]).Trim(' ', ',', ';', '.');
            if (said.Length > 0) choices[number.ToString(System.Globalization.CultureInfo.InvariantCulture)] = said;
            if (end < 0 || number == 98) break;
        }
        var label = text[..start].TrimEnd(' ', ':', ',', ';', '.', '(');
        foreach (var word in (ReadOnlySpan<string>)["Wybór", "Wartość", "Wartości", "Value", "Values"])
            if (label.EndsWith(word, StringComparison.Ordinal)) label = label[..^word.Length].TrimEnd(' ', ':', ',', ';', '.');
        return label;
    }

    /// <summary>Where the number stands with a dash and a word behind it, and nothing but room or a sign before it.</summary>
    private static int Mark(string text, int number, int from, out int next)
    {
        var digits = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (var at = from; (at = text.IndexOf(digits, at, StringComparison.Ordinal)) >= 0; at++)
        {
            next = at + digits.Length;
            if (at > 0 && text[at - 1] is not (' ' or ':' or ',' or ';' or '.' or '(')) continue;
            var word = text.AsSpan(0, at).TrimEnd(" ."); // "from line 1 - without tax" speaks of a line
            word = word[(word.LastIndexOfAny(' ', '(') + 1)..];
            if (word is "poz" or "pkt" or "art" or "ust" or "lit" or "nr" or "str" or "§" || word.Equals("część", StringComparison.OrdinalIgnoreCase) || word.Equals("wiersz", StringComparison.OrdinalIgnoreCase) || word.Equals("line", StringComparison.OrdinalIgnoreCase)) continue;
            while (next < text.Length && text[next] == ' ') next++;
            if (next >= text.Length || text[next] is not ('-' or '–' or '=')) continue;
            next++;
            while (next < text.Length && text[next] == ' ') next++;
            if (next < text.Length && !char.IsAsciiDigit(text[next])) return at;
        }
        next = -1;
        return -1;
    }

    /// <summary>A name as words: <c>OrderDate</c> is "Order date". One with an underscore, such as <c>P_29</c>, is a number that people know, and stays.</summary>
    public static string Named(string name)
    {
        if (Ministry.Names.TryGetValue(name, out var known)) return known;
        if (name.Length == 0 || name.Contains('_') || !name.Any(char.IsLower)) return name;
        var text = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var letter = name[i];
            if (letter is '-' or '.')
            {
                text.Append(' ');
                continue;
            }
            var starts = i > 0 && (char.IsUpper(letter) && (!char.IsUpper(name[i - 1]) || i + 1 < name.Length && char.IsLower(name[i + 1])) || char.IsAsciiDigit(letter) && char.IsLetter(name[i - 1]));
            if (starts && text.Length > 0 && text[^1] != ' ') text.Append(' ');
            text.Append(i == 0 ? char.ToUpperInvariant(letter) : starts && !(i + 1 < name.Length && char.IsUpper(name[i + 1])) ? char.ToLowerInvariant(letter) : letter);
        }
        return text.ToString();
    }

    /// <summary>The text cut to a length: after its first sentence if that says enough, and otherwise between two words.</summary>
    public static string Cut(string text, int most)
    {
        if (text.Length <= most) return text;
        for (var at = text.IndexOf(". ", StringComparison.Ordinal); at > 0 && at <= most; at = text.IndexOf(". ", at + 1, StringComparison.Ordinal))
        {
            // No sentence ends with "Dz. U." or "art. 5".
            var word = 0;
            while (word < at && char.IsLetter(text[at - 1 - word])) word++;
            if (at >= 12 && word > 3 && at + 2 < text.Length && char.IsUpper(text[at + 2])) return text[..at];
        }
        var room = text.LastIndexOf(' ', most - 1);
        if (room < most / 2) room = most - 1;
        if (char.IsHighSurrogate(text[room - 1])) room--;
        return text[..room].TrimEnd(' ', ',', ';', ':', '-', '–', '(', '.') + "…";
    }

    /// <summary>A long text in capitals as people write it.</summary>
    public static string Calm(string text) => text.Length > 24 && text.Count(char.IsUpper) > 4 * text.Count(char.IsLower) ? text[0] + text[1..].ToLowerInvariant() : text;
}
