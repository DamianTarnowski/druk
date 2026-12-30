using System.Globalization;
using System.Text;

namespace Druk.Layout;

/// <summary>The headings of a document in the order in which they are laid out, with their numbers. It is found out only when something asks.</summary>
internal sealed class Chapters(Document document, Effort effort)
{
    private readonly record struct Entry(Heading Heading, string? Number);

    private readonly List<Entry> _entries = [];
    private readonly Dictionary<Heading, string> _first = new(ReferenceEqualityComparer.Instance); // the number of the first place where a heading stands
    private readonly Dictionary<string, string> _named = new(StringComparer.Ordinal);
    private readonly int[] _counts = new int[6];
    private bool _known;

    /// <summary>Whether any heading has a number.</summary>
    public bool Counts { get; } = document.HeadingNumbers.Count > 0;

    /// <summary>The headings with something to say that a list of contents may show.</summary>
    public List<(int Place, int Level, string Text)> Listed
    {
        get
        {
            if (field is not null) return field;
            Find();
            field = [];
            for (var i = 0; i < _entries.Count; i++)
                if (_entries[i].Heading is { Bookmark: true } heading && Title(heading, _entries[i].Number) is { Length: > 0 } text) field.Add((i + 1, heading.Level, text));
            return field;
        }
    }

    /// <summary>The number of a heading, by its place among all of them, counted from 1.</summary>
    public string? Number(int place)
    {
        if (!Counts || place < 1) return null;
        Find();
        return place <= _entries.Count ? _entries[place - 1].Number : null;
    }

    /// <summary>The number of a heading where it stands first. The same one may stand in a document many times.</summary>
    public string? Number(Heading heading)
    {
        if (!Counts) return null;
        Find();
        return _first.GetValueOrDefault(heading);
    }

    /// <summary>The number of the heading with this name, as it is written in the middle of a sentence.</summary>
    public string? Number(string? id)
    {
        if (!Counts || id is null) return null;
        Find();
        return _named.GetValueOrDefault(id)?.TrimEnd('.', ' ');
    }

    /// <summary>What bookmarks and lists of contents call a heading.</summary>
    public static string Title(Heading heading, string? number) => Builder.Plain(heading.Content) is { Length: > 0 } text ? string.IsNullOrEmpty(number) ? text : $"{number} {text}" : "";

    private void Find()
    {
        if (_known) return;
        _known = true;
        foreach (var block in document.Body) Collect(block, 0);
    }

    private void Collect(Block? block, int depth)
    {
        if (block is null || depth > Builder.Deepest) return; // too deep is refused when it comes to that
        effort.Add(1);
        switch (block)
        {
            case Heading heading:
                var number = Counts && heading.Numbered ? Next(heading.Level) : null;
                _entries.Add(new(heading, number));
                if (number is null) break;
                _first.TryAdd(heading, number);
                if (heading.Id is { } id) _named.TryAdd(id, number);
                break;
            case Column column:
                foreach (var inside in column.Blocks) Collect(inside, depth + 1);
                break;
            case Row row:
                foreach (var item in row.Items) Collect(item?.Content, depth + 1);
                break;
            case Frame frame:
                Collect(frame.Content, depth + 1);
                break;
            case List list:
                foreach (var item in list.Items) Collect(item, depth + 1);
                break;
            case Table table:
                foreach (var line in table.Header.Concat(table.Rows))
                    if (line is not null) foreach (var cell in line.Cells) Collect(cell?.Content, depth + 1);
                break;
        }
    }

    /// <summary>Counts one more heading and writes its number, or nothing when headings of its level have none.</summary>
    private string? Next(int level)
    {
        if (level > document.HeadingNumbers.Count || document.HeadingNumbers[level - 1] is not { Format: { Length: > 0 } format }) return null;
        _counts[level - 1]++;
        for (var i = level; i < _counts.Length; i++) if (i >= document.HeadingNumbers.Count || document.HeadingNumbers[i] is not { Restarts: false }) _counts[i] = 0;
        effort.Add(format.Length);
        var text = new StringBuilder();
        for (var i = 0; i < format.Length; i++)
        {
            if (format[i] != '{')
            {
                text.Append(format[i]);
                continue;
            }
            var end = format.IndexOf('}', i);
            var inside = end < 0 ? "" : format[(i + 1)..end];
            if (inside is not ([>= '1' and <= '6'] or [>= '1' and <= '6', ':', '1' or 'I' or 'i' or 'A' or 'a']) || inside[0] - '0' > level)
                throw new RefusedException(PdfRejection.WrongNumber, $"The numbers of headings of level {level} are written as '{format}'. In braces there may be a level from 1 to {level}, and after a colon one of 1, I, i, A and a, as in {{1:I}}.");
            text.Append(Write(_counts[inside[0] - '1'], inside.Length > 1 ? inside[2] : '1'));
            i = end;
        }
        return text.ToString();
    }

    private static string Write(int number, char kind) => (number, kind) switch
    {
        ( > 0 and < 4000, 'I') => Roman(number),
        ( > 0 and < 4000, 'i') => Roman(number).ToLowerInvariant(),
        ( > 0, 'A' or 'a') => Letters(number, kind),
        _ => number.ToString(CultureInfo.InvariantCulture),
    };

    private static string Roman(int number)
    {
        ReadOnlySpan<(int Value, string Sign)> signs = [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
        var text = new StringBuilder();
        foreach (var (value, sign) in signs)
            for (; number >= value; number -= value) text.Append(sign);
        return text.ToString();
    }

    /// <summary>A to Z, and then AA, AB as the columns of a spreadsheet.</summary>
    private static string Letters(int number, char first)
    {
        var text = "";
        for (; number > 0; number = (number - 1) / 26) text = (char)(first + (number - 1) % 26) + text;
        return text;
    }
}
