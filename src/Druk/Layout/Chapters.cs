using System.Globalization;
using System.Text;

namespace Druk.Layout;

/// <summary>
/// The headings and the notes of a document in the order in which they are laid out, with their numbers. It is found out only when something asks. Those that are gone
/// since another version of the document have the numbers they had there, and all others those of the new version.
/// </summary>
/// <param name="document">The document.</param>
/// <param name="effort">What it may cost.</param>
/// <param name="all">Whether what is gone is counted like everything else, as Word does it.</param>
internal sealed partial class Chapters(Document document, Effort effort, bool all = false)
{
    private readonly record struct Entry(Heading Heading, string? Number);

    private readonly List<Entry> _entries = [];
    private readonly Dictionary<Heading, string> _first = new(ReferenceEqualityComparer.Instance); // the number of the first place where a heading stands
    private readonly Dictionary<string, string> _named = new(StringComparer.Ordinal);
    private readonly int[] _counts = new int[6], _before = new int[6]; // in this version, and in the one before it
    private int _notesNow, _notesBefore;
    private RefusedException? _refused;
    private bool _known, _moved; // the second one says that what is gone is counted here and has moved a number
    private Dictionary<(object Note, int Letter), int>? _places; // of the notes
    private readonly List<(Footnote Note, string Mark, TextChange? Change)> _notes = [];
    private readonly HashSet<(object Note, int Letter)> _repeated = new(Pairs.Same);
    private int _letter; // in which the notes are that are looked for

    /// <summary>In which of the documents that are printed as one the text stands that is laid out now, from 0. The same note may stand in each of them, and each counts for itself.</summary>
    public int Letter { get; set; }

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

    /// <summary>All the headings that are counted among the places, with their numbers.</summary>
    public IEnumerable<(int Level, string? Number)> All
    {
        get
        {
            Find();
            return _entries.Select(entry => (entry.Heading.Level, entry.Number));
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

    /// <summary>The place of a note among all of them, counted from 1, or 0 when it is not in the body of the document.</summary>
    public int Place(Footnote note)
    {
        if (_places is null)
        {
            _places = new(Pairs.Same);
            foreach (var block in document.Body) FindNotes(block, 0, document.Style?.Change);
        }
        return _places.GetValueOrDefault((note, Letter));
    }

    /// <summary>Whether a note stands in more than one place.</summary>
    public bool IsRepeated(Footnote note) => Place(note) > 0 && _repeated.Contains((note, Letter));

    /// <summary>A note, its number, and whether it came or went.</summary>
    public (Footnote Note, string Mark, TextChange? Change) Note(int place) => _notes[place - 1];

    /// <summary>What bookmarks and lists of contents call a heading.</summary>
    public string Title(Heading heading, string? number) => Builder.Plain(heading.Content, number: Find) is { Length: > 0 } text ? string.IsNullOrEmpty(number) ? text : $"{number} {text}" : "";

    private void Find()
    {
        if (_refused is not null) throw new RefusedException(_refused.Reason, _refused.Message);
        if (_known) return;
        _known = true;
        try
        {
            foreach (var block in document.Body) Collect(block, 0, document.Style?.Change);
        }
        catch (RefusedException refused)
        {
            _refused = refused; // there are some of the headings now, and nobody should count with them
            throw;
        }
    }

    private void Collect(Block? block, int depth, TextChange? around)
    {
        if (block is null || depth > Builder.Deepest) return; // too deep is refused when it comes to that
        effort.Add(1);
        switch (block)
        {
            case Heading heading:
                var number = Counts && heading.Numbered ? Next(heading.Level, (Builder.ChangeOf(heading) ?? around)?.Kind) : null;
                _entries.Add(new(heading, number));
                if (number is null) break;
                _first.TryAdd(heading, number);
                if (heading.Id is { } id) _named.TryAdd(id, number);
                break;
            case PageBreak { StartsAnew: true }:
                Array.Clear(_counts);
                Array.Clear(_before);
                break;
            case not FirstThatFits: // nobody knows beforehand which of its variants will be printed
                foreach (var (inside, change) in Changed(block, around)) Collect(inside, depth + 1, change);
                break;
        }
    }

    /// <summary>The blocks that stand right in this one, in their order.</summary>
    public static IEnumerable<Block?> Inside(Block block) => block switch
    {
        Column column => column.Blocks,
        MultiColumn columns => columns.Blocks,
        Row row => row.Items.Select(item => item?.Content),
        Frame frame => [frame.Content],
        List list => list.Items,
        Table table => table.Header.Concat(table.Rows).SelectMany(line => line?.Cells ?? []).Select(cell => cell?.Content),
        _ => [],
    };

    /// <summary>The same, each with what is said around it of whether it came or went.</summary>
    private static IEnumerable<(Block? Block, TextChange? Change)> Changed(Block block, TextChange? around)
    {
        around = Builder.ChangeOf(block) ?? around;
        return block is not Table table ? Inside(block).Select(inside => (inside, around))
            : table.Header.Select(row => (Row: row, Style: (TextStyle?)table.HeaderStyle)).Concat(TableBuilder.Signed(table, table.Rows).Select(row => (Row: row, Style: (TextStyle?)null)))
                .SelectMany(line => (line.Row?.Cells ?? []).Select(cell => (cell?.Content, cell?.Style?.Change ?? line.Row?.Style?.Change ?? line.Style?.Change ?? around)));
    }

    private void FindNotes(Block? block, int depth, TextChange? around)
    {
        if (block is null || depth > Builder.Deepest) return;
        effort.Add(1);
        if (block is PageBreak { StartsAnew: true }) (_notesNow, _notesBefore, _letter) = (0, 0, _letter + 1);
        else if (block is Paragraph paragraph) FindNotes(paragraph.Content, 0, paragraph.Style?.Change ?? around);
        else if (block is Heading heading) FindNotes(heading.Content, 0, heading.Style?.Change ?? around);
        else if (block is FirstThatFits choice)
        {
            // Only one of them will be printed, so they all count from the same number.
            var (start, most) = ((_notesNow, _notesBefore), (Now: _notesNow, Before: _notesBefore));
            foreach (var variant in choice.Variants)
            {
                (_notesNow, _notesBefore) = start;
                FindNotes(variant, depth + 1, around);
                most = (Math.Max(most.Now, _notesNow), Math.Max(most.Before, _notesBefore));
            }
            (_notesNow, _notesBefore) = most;
        }
        else foreach (var (inside, change) in Changed(block, around)) FindNotes(inside, depth + 1, change);
    }

    private void FindNotes(IReadOnlyList<Inline> content, int depth, TextChange? around)
    {
        effort.Add(content.Count);
        for (var i = 0; i < content.Count; i++)
            if (content[i] is Link link && depth < Shaper.Deepest) FindNotes(link.Content, depth + 1, link.Style?.Change ?? around);
            else if (content[i] is Footnote note)
            {
                if (!_places!.TryAdd((note, _letter), _places.Count + 1))
                {
                    _repeated.Add((note, _letter));
                    continue;
                }
                var change = note.Change ?? around;
                var mark = note.Mark;
                if (string.IsNullOrEmpty(mark))
                {
                    var kind = all ? null : change?.Kind;
                    if (kind != ChangeKind.Inserted) _notesBefore++;
                    if (kind != ChangeKind.Deleted) _notesNow++;
                    mark = (kind == ChangeKind.Deleted ? _notesBefore : _notesNow).ToString(CultureInfo.InvariantCulture);
                }
                _notes.Add((note, mark, change));
            }
    }

    /// <summary>Counts one more heading and writes its number, or nothing when headings of its level have none.</summary>
    private string? Next(int level, ChangeKind? change)
    {
        if (level > document.HeadingNumbers.Count || document.HeadingNumbers[level - 1] is not { Format: { Length: > 0 } format }) return null;
        if (all && change is not null) (change, _moved) = (null, true);
        if (change != ChangeKind.Inserted) Count(_before);
        if (change != ChangeKind.Deleted) Count(_counts);
        var counts = change == ChangeKind.Deleted ? _before : _counts;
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
            if (end < 0 || Place(format.AsSpan((i + 1)..end)) is not var (from, kind) || from > level)
                throw new RefusedException(DocumentRejection.WrongNumber, $"The numbers of headings of level {level} are written as '{format}'. In braces there may be a level from 1 to {level}, and after a colon one of 1, I, i, A and a, as in {{1:I}}.");
            text.Append(Write(counts[from - 1], kind));
            i = end;
        }
        return text.ToString();

        void Count(int[] counts)
        {
            counts[level - 1]++;
            for (var i = level; i < counts.Length; i++) if (i >= document.HeadingNumbers.Count || document.HeadingNumbers[i] is not { Restarts: false }) counts[i] = 0;
        }
    }

    /// <summary>What stands in braces in a format: the level whose number is meant, and how it is written.</summary>
    public static (int Level, char Kind)? Place(ReadOnlySpan<char> inside) => inside switch
    {
        [>= '1' and <= '6' and var level] => (level - '0', '1'),
        [>= '1' and <= '6' and var level, ':', '1' or 'I' or 'i' or 'A' or 'a'] => (level - '0', inside[2]),
        _ => null,
    };

    /// <summary>The number of a page. Letters are doubled after the last one, as PDF and Word have it, and the numbers of headings go on as in a spreadsheet.</summary>
    public static string Write(int number, NumberStyle style) => style switch
    {
        NumberStyle.LowerRoman => Write(number, 'i'),
        NumberStyle.UpperRoman => Write(number, 'I'),
        NumberStyle.LowerLetter or NumberStyle.UpperLetter when number is > 0 and < 1000 => new((char)((style == NumberStyle.LowerLetter ? 'a' : 'A') + (number - 1) % 26), (number + 25) / 26),
        _ => number.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>A number as a format asks for it: 1, I, i, A or a.</summary>
    public static string Write(int number, char kind) => (number, kind) switch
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
