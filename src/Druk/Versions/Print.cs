using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Druk.Layout;
using Druk.Typography;

namespace Druk.Versions;

/// <summary>What a block says, short enough to be compared with many others.</summary>
/// <param name="Kind">Blocks of different kinds are never two versions of one.</param>
/// <param name="Id">The name it has in the document.</param>
/// <param name="Sum">The same only for blocks that say the same. It is a SHA-256, so that nobody can write a text that passes for another.</param>
/// <param name="Words">Its words as numbers in their order by size, the first few thousand of them.</param>
internal sealed record Print(string Kind, string? Id, (UInt128, UInt128) Sum, ulong[] Words)
{
    /// <summary>How much two of them have in common, from 0 to 1000.</summary>
    public int Likeness(Print other)
    {
        if (Kind != other.Kind) return 0;
        if (Sum == other.Sum) return 1000;
        var (mine, its) = (Words, other.Words);
        if (mine.Length + its.Length == 0) return 0;
        // Never more than that, so most pairs need no counting.
        if (2000L * Math.Min(mine.Length, its.Length) / (mine.Length + its.Length) < Comparer.Alike) return 0;
        var common = 0;
        for (int i = 0, j = 0; i < mine.Length && j < its.Length;)
            if (mine[i] == its[j]) (common, i, j) = (common + 1, i + 1, j + 1);
            else if (mine[i] < its[j]) i++;
            else j++;
        return (int)(2000L * common / (mine.Length + its.Length));
    }
}

/// <summary>Reads what the blocks of one document say. Each object is read once.</summary>
/// <param name="document">The document.</param>
/// <param name="same">Numbers for pictures, drawings and codes, the same for equal ones in both documents.</param>
internal sealed class Prints(Document document, Dictionary<object, int> same)
{
    private const int MostWords = 4000;

    private readonly Dictionary<object, Print> _known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, string> _pictures = new(ReferenceEqualityComparer.Instance);
    private int _depth;

    private readonly Chapters _chapters = new(document, new(10_000, default));
    private bool _lost;

    /// <summary>What a reference to a heading or a point says. Nothing when there is no such place, and when the document cannot be laid out anyway.</summary>
    public string? Number(NumberOf asked) => Ask(() => _chapters.Find(asked));

    /// <summary>A heading with its number, as a list of contents has it.</summary>
    public string Title(Heading heading) => Ask(() => _chapters.Title(heading, _chapters.Number(heading))) ?? Builder.Plain(heading.Content);

    private string? Ask(Func<string?> find)
    {
        if (_lost) return null;
        try
        {
            return find();
        }
        catch (RefusedException)
        {
            _lost = true; // whoever lays it out hears why
            return null;
        }
    }

    public Print Of(Block? block)
    {
        if (block is null) return Nothing; // whoever goes through the blocks leaves it out
        if (_known.TryGetValue(block, out var known)) return known;
        if (_depth >= Builder.Deepest) return new("Deep", block.Id, default, []);
        _depth++;
        var made = block switch
        {
            Paragraph paragraph => Read("Text", block, paragraph.Content),
            Heading heading => Read("Text", block, heading.Content),
            Column column => Join("Column", block, column.Blocks.Select(Of)),
            MultiColumn columns => Join("MultiColumn", block, columns.Blocks.Select(Of)),
            List list => Join("List", block, [new(Shape(list), null, default, []), .. list.Items.Select(Of)]),
            FirstThatFits choice => Join($"First{choice.Variants.Count}", block, choice.Variants.Select(Of)),
            Frame frame => Join("Frame", block, frame.Content is { } content ? [Of(content)] : []),
            Row row => Join($"Row{row.Items.Count}", block, row.Items.Select(item => item?.Content is { } content ? Of(content) : Nothing)),
            Table table => Join($"Table{table.Columns.Count}", block, [.. Rows(table.Header), .. Rows(table.Rows), .. table.Footer is { } footer ? Rows(footer(new(0, table.Rows.Count, true))) : []]),
            Contents or Spacer or Rule or PageBreak => new(block.GetType().Name, block.Id, default, []),
            _ => new(block.GetType().Name, block.Id, Sum(Opaque(block)), []),
        };
        _depth--;
        return _known[block] = made;
    }

    /// <summary>How the first item of a list is marked.</summary>
    public static string Mark(List list) => list.Marker?.Invoke(list.Start) ?? "–";

    /// <summary>How a list marks its items, whichever number it starts with: 2.1 and 3.12 are alike, and so are a) and c), but not 1. and a dot.</summary>
    public static string Shape(List list)
    {
        var shape = new StringBuilder();
        foreach (var letter in Mark(list))
            if ((char.IsDigit(letter) ? '1' : char.IsLetter(letter) ? 'a' : letter) is var kind && (kind is not ('1' or 'a') || shape.Length == 0 || shape[^1] != kind)) shape.Append(kind);
        return shape.ToString();
    }

    private static readonly Print Nothing = new("Nothing", null, default, []);

    public IEnumerable<Print> Rows(IReadOnlyList<TableRow> rows) => rows.Select(row => Row(rows, row));

    private Print Row(IReadOnlyList<TableRow> rows, TableRow? row)
    {
        if (row is null) return Nothing;
        if (_known.TryGetValue(row, out var known)) return known;
        var shape = "R" + string.Join(',', row.Cells.Select(cell => cell is null ? "-" : $"{cell.Columns}/{cell.Rows}"));
        return _known[row] = Join(shape, null, row.Cells.Select(cell => cell?.Content is { } content ? Of(content) : Nothing));
    }

    /// <summary>Several of them as one.</summary>
    public static Print Join(string kind, Block? block, IEnumerable<Print> parts)
    {
        var bytes = new ArrayBufferWriter<byte>();
        var words = new List<ulong>();
        foreach (var part in parts)
        {
            Encoding.UTF8.GetBytes(part.Kind, bytes);
            BinaryPrimitives.WriteUInt128LittleEndian(bytes.GetSpan(16), part.Sum.Item1);
            bytes.Advance(16);
            BinaryPrimitives.WriteUInt128LittleEndian(bytes.GetSpan(16), part.Sum.Item2);
            bytes.Advance(16);
            if (words.Count < MostWords) words.AddRange(part.Words.AsSpan(0, Math.Min(part.Words.Length, MostWords - words.Count)));
        }
        words.Sort();
        return new(kind, block?.Id, Sum(bytes.WrittenSpan), [.. words]);
    }

    private Print Read(string kind, Block block, IReadOnlyList<Inline> content)
    {
        var text = new StringBuilder();
        var words = new List<ulong>();
        foreach (var atom in Atoms(content))
        {
            text.Append(atom.Key).Append('\u0001');
            if (atom.IsWord && words.Count < MostWords) words.Add(Hash(atom.Key));
        }
        words.Sort();
        return new(kind, block.Id, Sum(Encoding.Unicode.GetBytes(text.ToString())), [.. words]);
    }

    /// <summary>A number for a word that is the same on every machine (FNV-1a). Two words with one number only look a little more alike.</summary>
    private static ulong Hash(string word)
    {
        var hash = 14695981039346656037;
        foreach (var letter in word) hash = unchecked((hash ^ letter) * 1099511628211);
        return hash;
    }

    private static (UInt128, UInt128) Sum(ReadOnlySpan<byte> bytes)
    {
        Span<byte> sum = stackalloc byte[32];
        SHA256.HashData(bytes, sum);
        return (BinaryPrimitives.ReadUInt128LittleEndian(sum), BinaryPrimitives.ReadUInt128LittleEndian(sum[16..]));
    }

    private static (UInt128, UInt128) Sum(string text) => Sum(Encoding.UTF8.GetBytes(text));

    /// <summary>What stands for something that is no text: the same for equal things, and for a picture that was read from its file again.</summary>
    private string Opaque(object what)
    {
        if (what is Image { Picture: { } picture })
        {
            if (_pictures.TryGetValue(picture, out var known)) return known;
            return _pictures[picture] = $"{picture.Width} {picture.Height} {picture.Turn} {Convert.ToHexString(SHA256.HashData(picture.Data.Bytes))}";
        }
        if (what is QrCode code) return code.Text ?? "";
        if (what is Barcode bars) return $"{bars.Kind} {bars.Text}";
        if (what is Canvas canvas) what = Sketch(canvas) ?? what; // charts are the same when they look the same, wherever their numbers came from
        if (!same.TryGetValue(what, out var number)) same[what] = number = same.Count + 1;
        return string.Create(CultureInfo.InvariantCulture, $"{number}");
    }

    /// <summary>What a chart or anything else that draws itself looks like, or nothing when it cannot be drawn. Whoever lays the document out hears why.</summary>
    public Drawing? Sketch(Canvas canvas)
    {
        const double Width = 500;
        if (_sketches.TryGetValue(canvas, out var known)) return known;
        try
        {
            var effort = new Effort(100, default);
            var builder = _builder ??= new(document, new Shaper(document, new Resources(), new(), effort, tagged: false) { Lenient = true, Plainly = true }, effort);
            var style = Shaper.Combine((document.Style ?? new()) with { Font = document.Style?.Font ?? document.Font }, Press.Plain);
            return _sketches[canvas] = builder.Sketch(canvas, Math.Max(Width, canvas.Width ?? 0), new(style, Align.Left));
        }
        catch (Exception problem) when (problem is RefusedException or DamagedFontException)
        {
            return _sketches[canvas] = null;
        }
    }

    private readonly Dictionary<Canvas, Drawing?> _sketches = new(ReferenceEqualityComparer.Instance);
    private Builder? _builder;

    /// <summary>What a block that is no text shows, in a word.</summary>
    public string Name(Block block) => block switch
    {
        QrCode code => code.Description ?? code.Text ?? "",
        Barcode code => code.Description ?? code.Text ?? "",
        Image image => image.Description,
        Drawing drawing => drawing.Description,
        Canvas canvas => Sketch(canvas)?.Description,
        _ => null,
    } is { Length: > 0 } said ? said : $"[{block.GetType().Name}]";

    /// <summary>Divides text into what is either the same in two versions or not: words, numbers, marks and spaces, and each thing that is no text.</summary>
    public List<Atom> Atoms(IReadOnlyList<Inline> content)
    {
        var atoms = new List<Atom>();
        Divide(content, null, atoms, 0);
        return atoms;
    }

    private void Divide(IReadOnlyList<Inline> content, Within? within, List<Atom> to, int depth)
    {
        if (depth > Shaper.Deepest) return;
        foreach (var inline in content)
            switch (inline)
            {
                case null:
                    break;
                case Link link:
                    Divide(link.Content, new(link.Target, within?.Style is { } outer ? link.Style?.Over(outer) ?? outer : link.Style), to, depth + 1);
                    break;
                case Text { Value: { Length: > 0 } value } text:
                    // The same word that leads somewhere else is another one.
                    var tail = within is null ? "" : "\u0002" + within.Target;
                    for (int from = 0, end; from < value.Length; from = end)
                    {
                        end = Tokens.End(value, from);
                        var said = value[from..end];
                        to.Add(new(Tokens.Plain(said) + tail, text, said, within));
                    }
                    break;
                case Text:
                    break;
                default:
                    to.Add(new("\u0003" + inline switch
                    {
                        Blank blank => "b" + blank.Name + "\u0004" + blank.Text,
                        NumberOf number => "n" + Number(number),
                        PageOf page => "p" + page.Id,
                        Footnote note => "f" + note.Mark + "\u0004" + string.Concat(Notes(note, depth)),
                        InlineDrawing drawing => "d" + (drawing.Drawing is { } drawn ? Opaque(drawn) : ""),
                        InlineImage image => "i" + (image.Picture is null ? "" : Opaque(image.Alone)),
                        Leader leader => "l" + leader.Mark,
                        _ => inline.GetType().Name,
                    } + (within is null ? "" : "\u0002" + within.Target), inline, null, within));
                    break;
            }
    }

    private IEnumerable<string> Notes(Footnote note, int depth)
    {
        var inside = new List<Atom>();
        if (depth < Shaper.Deepest) Divide(note.Content, null, inside, depth + 16); // a note in a note is refused when it is laid out
        return inside.Select(atom => atom.Key + "\u0001");
    }
}

/// <summary>The link that a piece of text belongs to.</summary>
internal sealed record Within(string Target, TextStyle? Style);

/// <summary>The smallest piece of text that is compared.</summary>
/// <param name="Key">Two with the same are the same.</param>
/// <param name="Source">What it was taken from.</param>
/// <param name="Text">Its letters, or nothing when it is no text.</param>
/// <param name="Within">The link that it belongs to.</param>
internal readonly record struct Atom(string Key, Inline Source, string? Text, Within? Within)
{
    /// <summary>Whether it says something by itself, unlike a space or a comma.</summary>
    public bool IsWord => Text is null ? Source is not Leader : char.IsLetterOrDigit(Text[0]) || char.IsSurrogate(Text[0]);
}

/// <summary>Where words and numbers end.</summary>
internal static class Tokens
{
    private const int Longest = 200;

    /// <summary>A token without what nobody sees: a space is a space whether it holds words together or not.</summary>
    public static string Plain(string token)
    {
        if (token.Length == 0 || !token.AsSpan().ContainsAny('\u00A0', '\u202F', '\u00AD') && !(token.Length > 1 && char.IsWhiteSpace(token[0]))) return token == "\t" ? " " : token;
        if (char.IsWhiteSpace(token[0])) return " ";
        return token.Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace("\u00AD", "");
    }

    /// <summary>After the token that begins here. A number is one token with all that belongs to it, as in 1 234,56 or 12.03.2026 or 5/2026, so that nobody has to put it together out of pieces.</summary>
    public static int End(string text, int from)
    {
        var at = from;
        if (char.IsAsciiDigit(text[at]))
        {
            for (at++; at < text.Length && at - from < Longest; at++)
            {
                if (char.IsAsciiDigit(text[at])) continue;
                var next = at + 1 < text.Length && char.IsAsciiDigit(text[at + 1]);
                if (next && text[at] is '.' or ',' or ':' or '/' or '-') continue;
                if (next && text[at] is ' ' or '\u00A0' or '\u202F' && Three(text, at + 1) && Leads(text, from, at)) continue;
                break;
            }
            // What is written together with a number, as in 5a or 3rd.
            while (at < text.Length && at - from < Longest && char.IsLetterOrDigit(text[at])) at++;
            return at;
        }
        for (; at < text.Length && at - from < Longest && (IsLetter(text, at) || at > from && (char.IsAsciiDigit(text[at]) || text[at] == '\u00AD')); at++)
            if (char.IsSurrogatePair(text, at)) at++;
        if (at > from) return at;
        // Spaces one after another are one. Of a character in two halves nobody gets one half.
        if (char.IsWhiteSpace(text[at]) && text[at] is not ('\n' or '\r'))
        {
            while (at < text.Length && at - from < Longest && char.IsWhiteSpace(text[at]) && text[at] is not ('\n' or '\r')) at++;
            return at;
        }
        return from + (char.IsSurrogatePair(text, from) ? 2 : 1);

        static bool IsLetter(string text, int at) => char.IsLetter(text, at) || CharUnicodeInfo.GetUnicodeCategory(text, at) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

        // Exactly three digits follow.
        static bool Three(string text, int at) => at + 3 <= text.Length && char.IsAsciiDigit(text[at]) && char.IsAsciiDigit(text[at + 1]) && char.IsAsciiDigit(text[at + 2]) && (at + 3 == text.Length || !char.IsAsciiDigit(text[at + 3]));

        // The group before has one to three digits when it is the first, and three otherwise.
        static bool Leads(string text, int from, int at)
        {
            var digits = 0;
            while (at - 1 - digits >= from && char.IsAsciiDigit(text[at - 1 - digits])) digits++;
            return digits == 3 || digits is 1 or 2 && at - digits == from;
        }
    }
}
