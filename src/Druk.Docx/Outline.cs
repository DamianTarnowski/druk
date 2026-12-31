using System.Text;
using Druk.Layout;

namespace Druk.Docx;

/// <summary>
/// The numbers of headings as Word counts them by itself. There are formats that it has no way to write, and it counts by rules of its own, so this counts the headings
/// of the document as Word would, and there is an outline only when every number comes out just as Druk has it.
/// </summary>
internal sealed class Outline
{
    /// <summary>The list in the file that headings belong to.</summary>
    public const int List = 1;

    public const int Levels = 6;

    /// <summary>A piece of a format: text, or the number of a level.</summary>
    private readonly record struct Piece(string Text, int Level, char Kind);

    /// <param name="Pieces">What the number is made of.</param>
    /// <param name="Kind">How the own number of this level is written, wherever it stands.</param>
    /// <param name="Plain">Whether all numbers in it are written with digits, whatever they are at their own levels.</param>
    /// <param name="Restarts">Whether it starts from 1 again after a more important heading.</param>
    private sealed record Level(List<Piece> Pieces, char Kind, bool Plain, bool Restarts)
    {
        /// <summary>The number, or null when Word would write another one.</summary>
        public string? Write(int[] counts, Level?[] levels)
        {
            var text = new StringBuilder();
            foreach (var piece in Pieces)
            {
                if (piece.Level > 0 && counts[piece.Level - 1] == 0) return null; // Druk says 0 there, and programs differ
                if (piece.Level == 0) text.Append(piece.Text);
                else if (Marks.Write(Name(Plain ? '1' : levels[piece.Level - 1]!.Kind), counts[piece.Level - 1]) is { } number) text.Append(number);
                else return null;
            }
            return text.ToString();
        }
    }

    private readonly Level?[] _levels;

    private Outline(Level?[] levels) => _levels = levels;

    /// <summary>Whether headings of this level have numbers.</summary>
    public bool Has(int level) => _levels[level - 1] is not null;

    /// <summary>The full stops at the end of the numbers of this level, which Word leaves out when it speaks of them.</summary>
    public string End(int level) => _levels[level - 1] is { Pieces: [.., { Level: 0, Text: var text }] } ? text[text.TrimEnd('.').Length..] : "";

    public static Outline? Find(Document document, Chapters chapters, Effort effort)
    {
        var formats = document.HeadingNumbers.Take(Levels).Select(one => one?.Format is { Length: > 0 } format ? Read(format) : null).ToArray();
        var levels = new Level?[Levels];
        for (var i = 0; i < formats.Length; i++)
        {
            if (formats[i] is not { } pieces) continue;
            var kind = Kind(i + 1);
            var plain = pieces.TrueForAll(piece => piece.Level == 0 || piece.Kind == '1');
            if (!plain && !pieces.TrueForAll(piece => piece.Level == 0 || piece.Kind == Kind(piece.Level))) return null;
            // Written with digits only, but some of the levels are not: the format says so for itself.
            levels[i] = new(pieces, kind, plain && pieces.Exists(piece => piece.Level > 0 && Kind(piece.Level) != '1'), document.HeadingNumbers[i].Restarts);
        }
        var counts = new int[Levels];
        foreach (var (level, number) in chapters.All)
        {
            effort.Add(1);
            if (number is null) continue;
            if (levels[level - 1] is not { } own) return null;
            counts[level - 1]++;
            for (var i = level; i < Levels; i++) if (levels[i] is not { Restarts: false }) counts[i] = 0;
            if (own.Write(counts, levels) != number.TrimEnd()) return null;
        }
        // An item of a list has the number of the list, and a paragraph can have only one.
        foreach (var block in document.Body) if (InList(block, false, 0)) return null;
        return new(levels);

        // How a level is written: as in its own format, or else as in the first one that speaks of it.
        char Kind(int level) => (formats[level - 1] ?? []).Concat(formats.SelectMany(format => format ?? [])).Where(piece => piece.Level == level).Select(piece => piece.Kind).FirstOrDefault('1');

        bool InList(Block? block, bool list, int depth)
        {
            if (block is null || depth > Builder.Deepest) return false;
            effort.Add(1);
            if (block is Heading) return list;
            if (block is FirstThatFits) return false; // no numbers there
            foreach (var inside in Chapters.Inside(block)) if (InList(inside, list || block is Druk.List, depth + 1)) return true;
            return false;
        }
    }

    /// <summary>Takes a format apart, or gives nothing when it is wrong or Word cannot have it.</summary>
    private static List<Piece>? Read(string format)
    {
        var pieces = new List<Piece>();
        format = format.TrimEnd();
        if (!Marks.Fits(format)) return null;
        for (var i = 0; i < format.Length;)
        {
            var at = format.IndexOf('{', i);
            if (at < 0) at = format.Length;
            if (at > i) pieces.Add(new(format[i..at], 0, ' '));
            if (at == format.Length) break;
            var end = format.IndexOf('}', at);
            if (end < 0 || Chapters.Place(format.AsSpan((at + 1)..end)) is not var (level, kind)) return null;
            pieces.Add(new("", level, kind));
            i = end + 1;
        }
        return pieces;
    }

    private static string Name(char kind) => kind switch { 'I' => "upperRoman", 'i' => "lowerRoman", 'A' => "upperLetter", 'a' => "lowerLetter", _ => "decimal" };

    /// <summary>Writes the levels of the list.</summary>
    /// <param name="part">Where to write.</param>
    /// <param name="styles">The styles of the headings, which the levels belong to.</param>
    public void Write(Part part, Styles styles)
    {
        part.Value("multiLevelType", "multilevel");
        for (var i = 0; i < Numbers.Levels; i++)
        {
            var level = i < Levels ? _levels[i] : null;
            part.Start("lvl");
            part.With("ilvl", i);
            part.Value("start", 1);
            part.Value("numFmt", level is null ? "none" : Name(level.Kind));
            if (level is { Restarts: false }) part.Value("lvlRestart", 0);
            if (level is not null && styles.Heading(i + 1) is { } style) part.Value("pStyle", style.Id);
            if (level is { Plain: true }) part.Empty("isLgl");
            part.Value("suff", level is null ? "nothing" : "space");
            part.Value("lvlText", level is null ? "" : string.Concat(level.Pieces.Select(piece => piece.Level == 0 ? piece.Text.Replace(' ', '\u00A0') : $"%{piece.Level}")));
            part.Value("lvlJc", "left");
            part.Start("pPr");
            part.Start("ind");
            part.With("left", 0).With("firstLine", 0);
            part.End();
            part.End();
            part.End();
        }
    }
}
