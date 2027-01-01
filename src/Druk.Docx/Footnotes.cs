using System.Globalization;
using Druk.Layout;

namespace Druk.Docx;

/// <summary>The notes at the bottom of pages. Word keeps them in a file of their own and counts them by their places in the text.</summary>
/// <param name="shared">What all parts of the file have in common.</param>
/// <param name="open">Makes the file, when there is a first note.</param>
internal sealed class Footnotes(Shared shared, Func<Part> open)
{
    /// <summary>The style of the numbers.</summary>
    public const string Style = "FootnoteReference";

    /// <param name="Id">Its number in the file, which nobody sees.</param>
    /// <param name="Mark">What stands in the text.</param>
    /// <param name="Counted">Whether Word counts it. Otherwise the mark is written as it is.</param>
    /// <param name="Bookmark">What other places in the text find it by, when there are any.</param>
    public sealed record Entry(int Id, string Mark, bool Counted, string? Bookmark);

    private readonly Dictionary<Footnote, Entry> _entries = new(ReferenceEqualityComparer.Instance); // of this letter, where there are many
    private Part? _part;
    private Flow? _flow;
    private int _counted, _all;

    /// <summary>Counts from 1 again, in a document of its own.</summary>
    public void Restart()
    {
        _counted = 0;
        _entries.Clear();
    }

    public bool Any => _part is not null;

    /// <summary>A note that stands somewhere in the text, and whether this is the first time. Then it is written as well.</summary>
    public (Entry Entry, bool First) Of(Footnote note, string mark)
    {
        if (_entries.TryGetValue(note, out var known)) return (known, false);
        var counted = string.IsNullOrEmpty(note.Mark);
        if (counted && mark != (_counted + 1).ToString(CultureInfo.InvariantCulture))
        {
            counted = false;
            shared.Notes.Add(DocxChangeKind.Numbering, "The number of a note is plain text, because Word would count it otherwise: there are notes in blocks that were not chosen.");
        }
        if (counted) _counted++;
        var id = ++_all;
        var entry = _entries[note] = new(id, Words.InAttribute(mark), counted, shared.Shaper.Chapters.IsRepeated(note) ? string.Create(CultureInfo.InvariantCulture, $"_Note{id}") : null);
        if (_part is null)
        {
            _part = open();
            _part.Root("footnotes", ("r", Names.Relation));
            // The lines above the notes are notes as well, and the settings name them.
            foreach (var (number, type) in (ReadOnlySpan<(int, string)>)[(-1, "separator"), (0, "continuationSeparator")])
            {
                _part.Start("footnote");
                _part.With("type", type).With("id", number);
                _part.Start("p");
                _part.Start("pPr");
                _part.Start("spacing");
                _part.With("after", 0).With("line", 240).With("lineRule", "auto");
                _part.End();
                _part.End();
                _part.Start("r");
                _part.Empty(type);
                _part.End();
                _part.End();
                _part.End();
            }
            _flow = new(shared, _part, footer: null);
        }
        _flow!.Note(note, entry);
        return (entry, true);
    }

    public void Finish() => _part?.End();
}
