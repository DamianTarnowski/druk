using System.Xml.Linq;
using Druk.Versions;

namespace Druk.Docx;

/// <summary>Finds what has to be done to one Word file so that it says what another one says.</summary>
internal sealed class WordCompare(WordFile before, WordFile after, CancellationToken ct)
{
    private const int MostNotices = 100;

    private readonly Comparer _comparer = new();
    private readonly List<WordEdit> _edits = [];
    private readonly List<string> _notices = [];

    public WordComparison Compare()
    {
        foreach (var place in Enum.GetValues<WordPlace>())
        {
            ct.ThrowIfCancellationRequested();
            Read(place, [.. before.Paragraphs.Where(one => one.Place == place)], [.. after.Paragraphs.Where(one => one.Place == place)]);
        }
        // Some places turn out to be closed only when somebody tries.
        for (var round = 0; round < 10 && _edits.Count > 0 && new Reviser(before, _edits, new() { Author = "x" }, ct).Revise(only: true) is WordReviseResult.Rejected { Problems: var problems } && problems.All(one => one.Edit >= 0); round++)
        {
            foreach (var problem in problems)
                Note(_edits[problem.Edit] switch
                {
                    WordEdit.InsertRow row => $"The other file has a row that cannot be put in as a change: '{Short(string.Join(" | ", row.Cells))}'. {problem.Message}",
                    WordEdit.DeleteRow row => $"The row with paragraph {row.Paragraph} is not in the other file, and it cannot be taken out as a change. {problem.Message}",
                    _ => problem.Message,
                });
            foreach (var edit in problems.Select(one => one.Edit).Distinct().OrderDescending()) _edits.RemoveAt(edit);
        }
        return new(Fixed<WordEdit>.Of(_edits), Fixed<string>.Of(_notices));
    }

    private void Read(WordPlace place, WordParagraph[] old, WordParagraph[] now)
    {
        if (old.Select(one => one.Text).SequenceEqual(now.Select(one => one.Text), StringComparer.Ordinal)) return;
        // The words of a cell belong to a cell, and those of a heading to a heading, so neither goes with a plain paragraph.
        var alone = new List<WordTables.Row>();
        var pairs = WordTables.Paired(_comparer.Texts([.. old.Select(Kind)], [.. now.Select(Kind)]), old, now, alone);
        var (gone, come) = (new HashSet<(int, int)>(), new HashSet<int>()); // rows of the old file and paragraphs of the new one that are dealt with
        foreach (var row in alone)
            if (row.Cells is not { } cells)
            {
                _edits.Add(new WordEdit.DeleteRow(old[row.Place].Number));
                gone.Add((old[row.Place].Cell!.Value.Table, old[row.Place].Cell!.Value.Row));
            }
            else
            {
                _edits.Add(new WordEdit.InsertRow(old[row.Place].Number, [.. cells.Select(cell => string.Join('\n', cell.Select(at => now[at].Text)))]) { Before = row.Before, Like = old[row.Like].Number, IsExact = true });
                if (cells.Exists(cell => cell.Count > 1)) Note($"The paragraphs in a cell of a new row have become lines of one: '{Short(string.Join(" / ", cells.First(cell => cell.Count > 1).Select(at => now[at].Text)))}'.");
                foreach (var cell in cells) come.UnionWith(cell);
            }
        var partner = new Dictionary<int, int>(); // of a new one: the old one
        foreach (var (one, other) in pairs) if (one >= 0 && other >= 0) partner[other] = one;
        var last = -1; // the old paragraph that stands before the place where we are
        var placed = new Dictionary<int, (int Anchor, bool Before)>(); // where a new paragraph outside of tables stands among the old ones
        foreach (var (one, other) in pairs)
        {
            if (one >= 0) last = one;
            if (other >= 0 && come.Contains(other) || one >= 0 && old[one].Cell is { } its && gone.Contains((its.Table, its.Row))) continue;
            if (one >= 0 && other >= 0)
            {
                placed[other] = (one, false);
                if (Plain(old[one].Text) == Plain(now[other].Text)) continue;
                if (old[one].Lock is { } reason) Note($"Paragraph {old[one].Number} differs, and it cannot be changed. {reason} The other file says: '{Short(now[other].Text)}'.");
                else _edits.Add(new WordEdit.Replace(old[one].Number, now[other].Text) { IsExact = true });
            }
            else if (one >= 0)
            {
                if (old[one].Lock is { } reason)
                {
                    if (old[one].Text.Length > 0) Note($"Paragraph {old[one].Number} is not in the other file, and it cannot be taken out. {reason}");
                }
                else if (old[one].Text.Length > 0 || old[one].Cell is null) _edits.Add(new WordEdit.Delete(old[one].Number));
            }
            else if (now[other] is { } fresh && (fresh.Text.Length > 0 || fresh.Cell is null && place == WordPlace.Body)) Insert(fresh, other, last);
        }

        void Insert(WordParagraph fresh, int other, int last)
        {
            // A new paragraph goes behind the one before it or before the one behind it, if that stands in the same cell or, like it, in none.
            var (behind, next) = (last, last + 1);
            if (fresh.Cell is { } cell)
            {
                // With another table between them there would be no telling on which side of that it comes.
                int? Near(int step)
                {
                    for (var at = other + step; at >= 0 && at < now.Length && now[at].Cell == cell && Math.Abs(at - other) <= 1000; at += step) if (partner.ContainsKey(at)) return at;
                    return null;
                }
                var (above, below) = (Near(-1), Near(1));
                if ((above is null || below < other + (other - above) ? below : above) is not { } its)
                {
                    Note($"The other file has a table or a cell that this one has not, and it cannot be put in as a change. In it stands: '{Short(fresh.Text)}'.");
                    return;
                }
                (behind, next) = its < other ? (Math.Max(partner[its], Same(last, partner[its]) ? last : -1), -1) : (-1, partner[its]);
            }
            else if (other == 0) (behind, next) = (-1, 0);
            else if (now[other - 1].Cell is null && placed.TryGetValue(other - 1, out var known)) (behind, next) = known.Before ? (-1, known.Anchor) : (known.Anchor, -1);
            else if (behind >= 0 && old[behind].Cell is not null)
            {
                // Between two tables, or behind the last one, there is always a paragraph.
                while (next < old.Length && old[next].Cell is not null) next++;
                behind = -1;
            }
            var anchor = behind >= 0 && old[behind].Lock is null ? behind : next >= 0 && next < old.Length && old[next].Lock is null && (old[next].Cell is null) == (fresh.Cell is null) ? next : -1;
            if (anchor < 0 && behind < 0 && next >= old.Length) for (anchor = old.Length - 1; anchor >= 0 && (old[anchor].Cell is not null || old[anchor].Lock is not null); anchor--) { }
            if (anchor < 0)
            {
                Note($"There is no place in this file for what the other one says besides: '{Short(fresh.Text)}'.");
                return;
            }
            if (fresh.Cell is null) placed[other] = (anchor, anchor == next && anchor != behind);
            _edits.Add(new WordEdit.Insert(old[anchor].Number, fresh.Text) { Before = anchor == next && anchor != behind, Like = Like(fresh, anchor), IsExact = true });

            bool Same(int one, int other) => one >= 0 && old[one].Cell == old[other].Cell;
        }

        // The nearest old paragraph of the same style, so that a new clause is numbered like the others.
        int? Like(WordParagraph fresh, int anchor)
        {
            var style = Look(after.Spots[fresh.Number - 1].Element);
            for (var away = 0; away < 200; away++)
                foreach (var at in away == 0 ? (int[])[anchor] : [anchor - away, anchor + away])
                    if (at >= 0 && at < old.Length && Look(before.Spots[old[at].Number - 1].Element) == style) return at == anchor ? null : old[at].Number;
            return null;
        }
    }

    private static (string? Style, string? Level, bool HasNumber) Look(XElement paragraph)
    {
        var w = paragraph.Name.Namespace;
        var (look, numbers) = (paragraph.Element(w + "pPr"), paragraph.Element(w + "pPr")?.Element(w + "numPr"));
        return ((string?)look?.Element(w + "pStyle")?.Attribute(w + "val"), (string?)numbers?.Element(w + "ilvl")?.Attribute(w + "val"), (string?)numbers?.Element(w + "numId")?.Attribute(w + "val") is not (null or "0"));
    }

    private static (string, string) Kind(WordParagraph one) => (one.Cell is not null ? "cell" : one.Heading > 0 ? "heading" : "text", one.Text);

    // Which space it is, nobody sees.
    private static string Plain(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace("\u00AD", "");

    private void Note(string text)
    {
        if (_notices.Count < MostNotices) _notices.Add(text);
        else if (_notices.Count == MostNotices) _notices.Add("There is more that cannot be shown.");
    }

    private static string Short(string text) => text.Length <= 200 ? text : text[..(char.IsHighSurrogate(text[198]) ? 198 : 199)] + "…";
}
