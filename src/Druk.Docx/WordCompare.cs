using System.Text;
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
        foreach (var (file, which) in (ReadOnlySpan<(WordFile, string)>)[(before, "this"), (after, "the other")]) if (file.Unread is { } more) Note($"Not all of {which} file was compared. {more}");
        var (ones, others) = (Made(before, joined: false), Made(after, joined: true));
        foreach (var place in Enum.GetValues<WordPlace>())
        {
            ct.ThrowIfCancellationRequested();
            WordParagraph[] old = [.. ones.Where(one => one.Place == place)], now = [.. others.Where(one => one.Place == place)];
            if (place == WordPlace.Body) Read(place, old, now);
            else Stories(place, old, now);
        }
        Look();
        if (_edits.Count > 0 && before.Lock is { } closed) Note("Nothing in this file can be changed. " + closed);
        // Some places turn out to be closed only when somebody tries.
        for (var round = 0; round < 10 && _edits.Count > 0 && new Reviser(before, _edits, new() { Author = "x" }, ct).Revise(only: true) is WordReviseResult.Rejected { Problems: var problems } && problems.All(one => one.Edit >= 0); round++)
        {
            foreach (var problem in problems)
                Note(_edits[problem.Edit] switch
                {
                    WordEdit.InsertRow row => $"The other file has a row that cannot be put in as a change: '{Short(string.Join(" | ", row.Cells))}'. {problem.Message}",
                    WordEdit.DeleteRow row => $"The row with paragraph {row.Paragraph} is not in the other file, and it cannot be taken out as a change. {problem.Message}",
                    WordEdit.Insert one => $"The other file has a paragraph that cannot be put in as a change: '{Short(one.Text)}'. {problem.Message}",
                    WordEdit.Replace one => $"Paragraph {one.Paragraph} differs, and that cannot be shown as a change. {problem.Message} The other file says: '{Short(one.Text)}'.",
                    WordEdit.Delete one => $"Paragraph {one.Paragraph} is not in the other file, and it cannot be taken out as a change. {problem.Message}",
                    _ => problem.Message,
                });
            foreach (var edit in problems.Select(one => one.Edit).Distinct().OrderDescending()) _edits.RemoveAt(edit);
        }
        return new(Fixed<WordEdit>.Of(_edits), Fixed<string>.Of(_notices));
    }

    /// <summary>The paragraphs as they are when what is marked as deleted is gone.</summary>
    /// <param name="file">The file.</param>
    /// <param name="joined">Whether those without an end between them are one. Edits speak of each of them, so in the older file they are not.</param>
    private static List<WordParagraph> Made(WordFile file, bool joined)
    {
        var (made, text) = (new List<WordParagraph>(file.Paragraphs.Count), new StringBuilder());
        for (var i = 0; i < file.Paragraphs.Count; i++)
        {
            var one = file.Paragraphs[i];
            if (file.Spots[i].IsGone) continue;
            if (!joined || one.Place == WordPlace.TextBox || !one.JoinsNext && text.Length == 0) made.Add(one);
            else
            {
                text.Append(one.Text);
                if (one.JoinsNext) continue;
                made.Add(one with { Text = text.ToString() });
                text.Clear();
            }
        }
        return made;
    }

    private static bool Same(WordParagraph[] old, WordParagraph[] now) => old.Select(one => one.Text).SequenceEqual(now.Select(one => one.Text), StringComparer.Ordinal);

    /// <summary>Every note, every header and every box is a text of its own, and what is new in one never comes into another.</summary>
    private void Stories(WordPlace place, WordParagraph[] old, WordParagraph[] now)
    {
        var (olds, news) = (Parts(before, old, out var ones), Parts(after, now, out var others));
        var partners = WordTables.Together(_comparer.Texts([.. old.Select(Kind)], [.. now.Select(Kind)]), olds, news, old).ToDictionary(pair => pair.Old, pair => pair.New);
        for (var i = 0; i < ones.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            Read(place, ones[i], partners.TryGetValue(i, out var its) ? others[its] : []);
        }
        var known = partners.Values.ToHashSet();
        for (var i = 0; i < others.Count; i++)
            if (!known.Contains(i) && others[i].FirstOrDefault(one => one.Text.Length > 0) is { } first)
                Note($"The other file has {place switch { WordPlace.Header => "a header", WordPlace.Footer => "a footer", WordPlace.TextBox => "a text box", _ => "a note" }} that this one has not, and it cannot be put in as a change. In it stands: '{Short(first.Text)}'.");

        static int?[] Parts(WordFile file, WordParagraph[] all, out List<WordParagraph[]> parts)
        {
            var (which, found) = (new int?[all.Length], new List<List<WordParagraph>>());
            for (var i = 0; i < all.Length; i++)
            {
                if (i == 0 || file.Spots[all[i].Number - 1].Story != file.Spots[all[i - 1].Number - 1].Story) found.Add([]);
                found[^1].Add(all[i]);
                which[i] = found.Count - 1;
            }
            parts = found.ConvertAll(part => part.ToArray());
            return which;
        }
    }

    private void Read(WordPlace place, WordParagraph[] old, WordParagraph[] now)
    {
        if (Same(old, now))
        {
            for (var i = 0; i < old.Length; i++) _both.Add((old[i], now[i]));
            return;
        }
        // The words of a cell belong to a cell, and those of a heading to a heading, so neither goes with a plain paragraph.
        var alone = new List<WordTables.Row>();
        // The only paragraph of a note stays that, whatever it says.
        var pairs = place != WordPlace.Body && old is [{ Cell: null }] && now is [{ Cell: null }] ? [(0, 0)] : WordTables.Paired(_comparer.Texts([.. old.Select(Kind)], [.. now.Select(Kind)]), old, now, alone);
        var (notices, edits) = (_notices.Count, _edits.Count);
        var (gone, come) = (Gone(alone, old), new HashSet<int>()); // what stands in rows that go, also in tables inside of them, and paragraphs of the new file that stand in new rows
        foreach (var row in alone)
            if (row.Cells is not { } cells)
            {
                _edits.Add(new WordEdit.DeleteRow(old[row.Place].Number));
            }
            else if (!gone[row.Place] && !gone[row.Like])
            {
                _edits.Add(new WordEdit.InsertRow(old[row.Place].Number, [.. cells.Select(cell => string.Join('\n', cell.Select(at => now[at].Text)))]) { Before = row.Before, Like = old[row.Like].Number, IsExact = true });
                if (cells.Exists(cell => cell.Count > 1)) Note($"The paragraphs in a cell of a new row have become lines of one: '{Short(string.Join(" / ", cells.First(cell => cell.Count > 1).Select(at => now[at].Text)))}'.");
                foreach (var cell in cells) come.UnionWith(cell);
            }
        var partner = new Dictionary<int, int>(); // of a new one: the old one
        foreach (var (one, other) in pairs) if (one >= 0 && other >= 0 && !gone[one]) partner[other] = one;
        var (last, behindTable) = (-1, -1); // the old paragraph that stands before the place where we are, and the first one behind the last table
        var front = (Anchor: -1, Before: false); // the old paragraph outside of tables next to which the last new one before this stands
        foreach (var (each, other) in pairs)
        {
            var one = each;
            if (one >= 0) last = one;
            if (one >= 0 && gone[one]) one = -1; // what the other file has kept of it is new there
            if (other >= 0 && one >= 0)
            {
                front = (one, false);
                if (old[one].Cell is not null)
                {
                    // Behind a table there is always a paragraph.
                    if (one >= behindTable) for (behindTable = one; behindTable < old.Length && old[behindTable].Cell is not null; behindTable++) { }
                    front = (behindTable, true);
                }
            }
            if (other >= 0 ? come.Contains(other) : one < 0) continue;
            if (one >= 0 && other >= 0)
            {
                _both.Add((old[one], now[other]));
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
        if (_notices.Count == notices && !Agrees()) Note("The other file says some of this in another place than it can be put in here. Compare the order of the paragraphs.");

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
                (behind, next) = (above is { } its ? Math.Max(partner[its], last >= 0 && old[last].Cell == cell ? last : -1) : -1, below is { } theirs ? partner[theirs] : -1);
                if (above is null && below is null)
                {
                    Note($"The other file has a table or a cell that this one has not, and it cannot be put in as a change. In it stands: '{Short(fresh.Text)}'.");
                    return;
                }
            }
            else (behind, next) = front switch { (-1, _) => (-1, 0), (var at, true) => (-1, at), var (at, _) => (at, at + 1) };
            var anchor = behind >= 0 && old[behind].Lock is null ? behind : next >= 0 && next < old.Length && old[next].Lock is null && (old[next].Cell is null) == (fresh.Cell is null) ? next : -1;
            if (anchor < 0)
            {
                Note($"There is no place in this file for what the other one says besides: '{Short(fresh.Text)}'.");
                return;
            }
            if (fresh.Cell is null) front = (anchor, anchor == next && anchor != behind);
            _edits.Add(new WordEdit.Insert(old[anchor].Number, fresh.Text) { Before = anchor == next && anchor != behind, Like = Like(fresh, anchor), IsExact = true });
        }

        // Whether the file says the same as the other one when all of this is done.
        bool Agrees()
        {
            var (above, below) = (new Dictionary<int, StringBuilder>(), new Dictionary<int, StringBuilder>());
            var (texts, where) = (new Dictionary<int, string>(), new Dictionary<int, int>());
            for (var i = 0; i < old.Length; i++) where[old[i].Number] = i;
            foreach (var edit in _edits.Skip(edits))
                switch (edit)
                {
                    case WordEdit.Replace one: texts[where[one.Paragraph]] = one.Text; break;
                    case WordEdit.Delete one: texts[where[one.Paragraph]] = ""; break;
                    case WordEdit.Insert one: Say(one.Before ? above : below, where[one.Paragraph], one.Text); break;
                    case WordEdit.InsertRow one:
                        var at = where[one.Paragraph]; // the first one in its row
                        var row = before.Spots[one.Paragraph - 1].Element.Ancestors().First(its => its.Name.LocalName == "tr");
                        if (!one.Before) while (at + 1 < old.Length && old[at + 1].Cell is not null && before.Spots[old[at + 1].Number - 1].Element.Ancestors().Contains(row)) at++;
                        foreach (var cell in one.Cells) Say(one.Before ? above : below, at, cell);
                        break;
                }
            var made = new StringBuilder();
            for (var i = 0; i < old.Length; i++)
            {
                if (above.TryGetValue(i, out var first)) made.Append(first);
                if (!gone[i]) Add(made, texts.GetValueOrDefault(i, old[i].Text));
                if (below.TryGetValue(i, out var then)) made.Append(then);
            }
            var wanted = new StringBuilder();
            foreach (var one in now) Add(wanted, one.Text);
            return Plain(made.ToString()) == Plain(wanted.ToString());

            static void Say(Dictionary<int, StringBuilder> to, int at, string text)
            {
                if (!to.TryGetValue(at, out var its)) to.Add(at, its = new());
                Add(its, text);
            }

            static void Add(StringBuilder to, string text)
            {
                if (text.Length > 0) to.Append(text).Append('\n');
            }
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

    /// <summary>Which paragraphs go with their rows. A row inside of another one that goes is taken from the list: nothing is said of it twice.</summary>
    private bool[] Gone(List<WordTables.Row> alone, WordParagraph[] old)
    {
        var (gone, rows) = (new bool[old.Length], new HashSet<XElement>());
        foreach (var row in alone) if (row.Cells is null) rows.Add(Rows(row.Place).First());
        if (rows.Count == 0) return gone;
        alone.RemoveAll(row => row.Cells is null && Rows(row.Place).Skip(1).Any(rows.Contains));
        for (var i = 0; i < old.Length; i++) gone[i] = old[i].Cell is not null && Rows(i).Any(rows.Contains);
        return gone;

        IEnumerable<XElement> Rows(int at) => before.Spots[old[at].Number - 1].Element.Ancestors().Where(one => one.Name.LocalName == "tr");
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

    private static string Short(string text) => Words.Short(text, 200);

    private readonly List<(WordParagraph Old, WordParagraph New)> _both = [];

    /// <summary>Looks at what is no word in paragraphs that stay: whoever hears that two files say the same relies on it.</summary>
    private void Look()
    {
        var moves = _edits.Exists(one => one is not (WordEdit.Replace or WordEdit.Remark));
        var numbers = new List<string>();
        foreach (var (old, now) in _both)
        {
            ct.ThrowIfCancellationRequested();
            if (Plain(old.Hidden ?? "") != Plain(now.Hidden ?? ""))
                Note(now.Hidden is null ? $"Word hides words in paragraph {old.Number} that can be seen in the other file: '{Short(old.Hidden!)}'." : $"In the other file, Word hides words in what is paragraph {old.Number} here: '{Short(now.Hidden)}'.");
            if ((old.HasMore || now.HasMore) && !Things(before, old).SequenceEqual(Things(after, now), StringComparer.Ordinal))
                Note($"Something that is no text differs in paragraph {old.Number}, such as a picture, a formula, a symbol, a ticked box or the mark of a note.");
            // Where paragraphs come or go, the numbers of others move, and only their kind can be compared.
            if (old.Label != now.Label && (!moves || Kind(old.Label) != Kind(now.Label))) numbers.Add($"paragraph {old.Number} has {(old.Label is null ? "none" : $"'{Short(old.Label)}'")} here and {(now.Label is null ? "none" : $"'{Short(now.Label)}'")} there");
        }
        if (numbers.Count > 0) Note($"Word writes other numbers before some paragraphs: {string.Join("; ", numbers.Take(3))}{(numbers.Count > 3 ? $"; and {numbers.Count - 3} more" : "")}.");

        static string Kind(string? label)
        {
            var made = new StringBuilder();
            foreach (var one in label ?? "")
                if (!char.IsLetterOrDigit(one)) made.Append(one);
                else if (made.Length == 0 || made[^1] != '0') made.Append('0');
            return label is null || label.Any(char.IsLetterOrDigit) ? made.ToString() : "•";
        }
    }

    private static List<string> Things(WordFile file, WordParagraph one)
    {
        var (spot, made) = (file.Spots[one.Number - 1], new List<string>());
        foreach (var piece in new Phrase(spot.Element, spot.Open).Pieces)
            if (piece.Kind == Bit.Thing && piece.Node.Name.LocalName != "br") // where a page ends is a matter of looks
                made.Add(piece.Node.Name.LocalName switch
                {
                    "sym" => string.Join(' ', piece.Node.Attributes().Where(its => its.Name.LocalName is "font" or "char").Select(its => its.Value)),
                    "oMath" or "oMathPara" => "formula " + piece.Node.Value,
                    "AlternateContent" or "drawing" or "pict" or "object" => "picture",
                    var name => name,
                });
            else if (piece.Node.Descendants(piece.Node.Name.Namespace + "checkBox").FirstOrDefault() is { } box)
                made.Add($"box {(string?)(box.Element(box.Name.Namespace + "checked") ?? box.Element(box.Name.Namespace + "default"))?.Attribute(box.Name.Namespace + "val")} {box.Element(box.Name.Namespace + "checked") is not null}");
        return made;
    }
}
