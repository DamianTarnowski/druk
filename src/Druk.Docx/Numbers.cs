using System.Globalization;

namespace Druk.Docx;

/// <summary>What Word puts before the items of a list by itself.</summary>
/// <param name="Format">Its name for the kind of numbers.</param>
/// <param name="Before">What stands before the number.</param>
/// <param name="After">What stands after it. For a mark that is always the same, that is the mark.</param>
internal readonly record struct Marks(string Format, string Before, string After)
{
    private const int Longest = 30; // characters around a number

    /// <summary>
    /// Finds out what kind of numbers these are by looking at all of them, whoever wrote them: <c>1.</c>, <c>§ 2</c>, <c>(c)</c>, <c>iv)</c>. Null when they
    /// follow no rule that Word has.
    /// </summary>
    public static Marks? Find(IReadOnlyList<string> marks, int start)
    {
        if (marks.Count == 0 || start < 0 || (long)start + marks.Count > short.MaxValue) return null;
        foreach (var format in (ReadOnlySpan<string>)["decimal", "lowerLetter", "upperLetter", "lowerRoman", "upperRoman"])
        {
            if (Write(format, start) is not { } first) continue;
            for (var at = marks[0].IndexOf(first, StringComparison.Ordinal); at >= 0; at = marks[0].IndexOf(first, at + 1, StringComparison.Ordinal))
            {
                if (at > Longest) break;
                if (marks[0].Length - at - first.Length > Longest) continue;
                var (before, after) = (marks[0][..at], marks[0][(at + first.Length)..]);
                // A number inside a longer one, or a letter inside a word, is there by chance.
                if (before.Length > 0 && char.IsLetterOrDigit(before[^1]) || after.Length > 0 && char.IsLetterOrDigit(after[0]) || !Fits(before) || !Fits(after)) continue;
                var all = true;
                for (var i = 1; i < marks.Count && all; i++) all = Write(format, start + i) is { } next && marks[i].Length == before.Length + next.Length + after.Length && marks[i].StartsWith(before, StringComparison.Ordinal) && marks[i].EndsWith(after, StringComparison.Ordinal) && marks[i].AsSpan(before.Length, next.Length).SequenceEqual(next);
                if (all) return new(format, before, after);
            }
        }
        var same = marks[0].Length > 0 && Fits(marks[0]);
        for (var i = 1; i < marks.Count && same; i++) same = marks[i] == marks[0];
        return same ? new("bullet", "", marks[0]) : null;
    }

    /// <summary>In such a text a per cent sign stands before the level whose number is meant, and there is no way to write one that means itself.</summary>
    public static bool Fits(string text) => text.Length <= Longest && !text.Contains('%') && text.EnumerateRunes().All(rune => Words.IsAllowed(rune) && rune != System.Text.Rune.ReplacementChar);

    public static string? Write(string format, int number) => format switch
    {
        "decimal" => number.ToString(CultureInfo.InvariantCulture),
        "lowerLetter" => number is >= 1 and <= 26 ? ((char)('a' + number - 1)).ToString() : null, // after z Word goes on with aa, bb
        "upperLetter" => number is >= 1 and <= 26 ? ((char)('A' + number - 1)).ToString() : null,
        "lowerRoman" => Roman(number)?.ToLowerInvariant(),
        _ => Roman(number),
    };

    private static string? Roman(int number)
    {
        if (number is < 1 or > 3999) return null;
        var text = "";
        foreach (var (value, letters) in (ReadOnlySpan<(int, string)>)[(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")])
            for (; number >= value; number -= value) text += letters;
        return text;
    }
}

/// <summary>
/// The lists of the file. Lists with the same bullets are one. Each with numbers has a definition of its own, which says where it starts: when lists share one and
/// each only starts it again, Word starts again in the middle of some of them, and the second item is another 1.
/// </summary>
/// <param name="taken">How many of the first numbers of lists are taken, because headings may need them.</param>
internal sealed class Numbers(int taken)
{
    /// <summary>Versions of Word differ in how many lists they take. This many are safe.</summary>
    public const int Most = 2000;

    public const int Levels = 9;

    /// <param name="Marks">What stands before the items.</param>
    /// <param name="Level">How many lists it stands in, up to 8.</param>
    /// <param name="Left">Where the marks stand, in twentieths of a point.</param>
    /// <param name="Hanging">How much further the text stands.</param>
    /// <param name="Look">How the marks look.</param>
    /// <param name="Under">The style of the items.</param>
    private sealed record Shape(Marks Marks, int Level, int Left, int Hanging, Letters Look, Letters Under);

    private readonly Dictionary<Shape, int> _bullets = [];
    private readonly List<(Shape Shape, int Start)> _lists = [];

    public bool Any => _lists.Count > 0;

    /// <summary>The number of a new list, or null when there are too many.</summary>
    public int? Add(Marks marks, int start, int depth, int left, int hanging, Letters look, Letters under)
    {
        var shape = new Shape(marks, Math.Min(depth, Levels - 1), left, hanging, look, under);
        var bullets = marks.Format == "bullet";
        if (bullets && _bullets.TryGetValue(shape, out var number)) return number;
        // Bullets of a thousand kinds leave room for as many lists with numbers, so that whoever refers to one of those knows beforehand that Word will count it.
        if (_lists.Count == Most || bullets && _bullets.Count == Most / 2) return null;
        _lists.Add((shape, bullets ? 1 : start));
        number = _lists.Count + taken;
        if (bullets) _bullets[shape] = number;
        return number;
    }

    /// <param name="part">Where to write.</param>
    /// <param name="outline">The numbers of headings, if Word counts them.</param>
    /// <param name="styles">The styles of the headings.</param>
    public void Write(Part part, Outline? outline, Styles styles)
    {
        part.Root("numbering");
        for (var i = 0; i < _lists.Count; i++)
        {
            var (shape, start) = _lists[i];
            part.Start("abstractNum");
            part.With("abstractNumId", i);
            part.Value("multiLevelType", "hybridMultilevel");
            for (var level = 0; level < Levels; level++)
            {
                part.Start("lvl");
                part.With("ilvl", level);
                part.Value("start", level == shape.Level ? start : 1);
                part.Value("numFmt", shape.Marks.Format);
                // A no-break space, because a text that refers to the point takes it over: no line may end between "§" and its number.
                part.Value("lvlText", shape.Marks.Format == "bullet" ? shape.Marks.After : $"{shape.Marks.Before}%{level + 1}{shape.Marks.After.TrimEnd(' ')}".Replace(' ', '\u00A0'));
                part.Value("lvlJc", "left");
                part.Start("pPr");
                part.Start("ind");
                // The levels that the document does not use are there for whoever moves an item in or out.
                part.With("left", Math.Max(0, shape.Left + (level - shape.Level) * shape.Hanging) + shape.Hanging).With("hanging", shape.Hanging);
                part.End();
                part.End();
                Styles.Write(part, shape.Look, shape.Under);
                part.End();
            }
            part.End();
        }
        if (outline is not null)
        {
            part.Start("abstractNum");
            part.With("abstractNumId", _lists.Count);
            outline.Write(part, styles);
            part.End();
            part.Start("num");
            part.With("numId", Outline.List);
            part.Value("abstractNumId", _lists.Count);
            part.End();
        }
        for (var i = 0; i < _lists.Count; i++)
        {
            part.Start("num");
            part.With("numId", i + 1 + taken);
            part.Value("abstractNumId", i);
            part.End();
        }
        part.End();
    }
}
