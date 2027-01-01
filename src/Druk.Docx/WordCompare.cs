using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Druk.Versions;

namespace Druk.Docx;

/// <summary>Finds what has to be done to one Word file so that it says what another one says.</summary>
internal sealed partial class WordCompare(WordFile before, WordFile after, CancellationToken ct)
{
    private const int MostNotices = 100;

    private readonly Comparer _comparer = new();
    private readonly List<WordEdit> _edits = [];
    private readonly List<string> _notices = [];
    private readonly List<(WordParagraph Old, WordParagraph New)> _both = [];
    private readonly Dictionary<(WordPlace, string), string> _notes = [], _named = []; // by an old and by a new note: the new one
    private readonly Dictionary<int, WordParagraph> _comes = []; // by a paragraph of the newer file: what this one has in its place when the changes are made
    private readonly HashSet<string> _damaged = [];
    private WordFile? _made; // with the changes, if there are any
    private bool _isShort; // whether something of the other file has been told of instead of put in

    public WordComparison Compare()
    {
        foreach (var (file, which) in (ReadOnlySpan<(WordFile, string)>)[(before, "this"), (after, "the other")]) if (file.Unread is { } more) Note($"Not all of {which} file was compared. {more}");
        var (ones, others) = (Made(before), Made(after));
        foreach (var place in Enum.GetValues<WordPlace>())
        {
            ct.ThrowIfCancellationRequested();
            WordParagraph[] old = [.. ones.Where(one => one.Place == place)], now = [.. others.Where(one => one.Place == place)];
            if (place == WordPlace.Body) Read(place, old, now);
            else Stories(place, old, now);
        }
        if (_edits.Count > 0 && before.Lock is { } closed) Note("Nothing in this file can be changed. " + closed);
        // Some places turn out to be closed only when somebody tries.
        for (var round = 0; _edits.Count > 0 && new Reviser(before, _edits, new() { Author = "x" }, ct).Revise(only: true, always: true) is WordReviseResult.Rejected { Problems: var problems }; round++)
        {
            if (round == 50 || problems.Any(one => one.Edit < 0))
            {
                Miss($"The other file says something else, and that cannot be put in as changes. {problems[0].Message}");
                _edits.Clear();
                break;
            }
            // With one new paragraph at a closed place go all the others there, or there would be a round for each of them.
            var shut = new Dictionary<int, string>();
            foreach (var problem in problems) shut.TryAdd(problem.Edit, problem.Message); // there may be more than one reason
            foreach (var problem in problems)
                if (problem.Kind != WordProblemKind.Text && _edits[problem.Edit] is WordEdit.Insert first)
                    for (var i = 0; i < _edits.Count; i++)
                        if (_edits[i] is WordEdit.Insert other && other.Paragraph == first.Paragraph && other.Before == first.Before) shut.TryAdd(i, problem.Message);
            foreach (var (edit, message) in shut.OrderBy(one => one.Key))
                Miss(_edits[edit] switch
                {
                    WordEdit.InsertRow row => $"The other file has a row that cannot be put in as a change: '{Short(string.Join(" | ", row.Cells))}'. {message}",
                    WordEdit.DeleteRow row => $"The row with paragraph {row.Paragraph} is not in the other file, and it cannot be taken out as a change. {message}",
                    WordEdit.Insert one => $"The other file has a paragraph that cannot be put in as a change: '{Short(one.Text)}'. {message}",
                    WordEdit.Replace one => $"Paragraph {one.Paragraph} differs, and that cannot be shown as a change. {message} The other file says: '{Short(one.Text)}'.",
                    WordEdit.Delete one => $"Paragraph {one.Paragraph} is not in the other file, and it cannot be taken out as a change. {message}",
                    _ => message,
                });
            foreach (var edit in shut.Keys.OrderDescending()) _edits.RemoveAt(edit);
        }
        Prove(others);
        return new(Fixed<WordEdit>.Of(_edits), Fixed<string>.Of(_notices));
    }

    /// <summary>The paragraphs as they are when what is marked as deleted is gone. Those without an end between them are one, which has the number of the last of them.</summary>
    private static List<WordParagraph> Made(WordFile file)
    {
        var made = new List<WordParagraph>(file.Paragraphs.Count);
        var open = new Dictionary<XElement, (StringBuilder Text, bool Hides, bool HasMore)>(); // in every text of its own, because the boxes in a paragraph stand behind it
        foreach (var one in file.Paragraphs)
        {
            var spot = file.Spots[one.Number - 1];
            if (spot.IsGone) continue;
            if (!open.Remove(spot.Story, out var said))
            {
                if (!one.JoinsNext)
                {
                    made.Add(one);
                    continue;
                }
                said = (new(), false, false);
            }
            said = (said.Text.Append(one.Text), said.Hides || one.Hidden is not null, said.HasMore || one.HasMore);
            if (one.JoinsNext) open.Add(spot.Story, said);
            else made.Add(one with { Text = said.Text.ToString(), HasMore = said.HasMore, Hidden = said.Hides ? "" : null });
        }
        return made;
    }

    /// <summary>The paragraphs of the older file that are this one.</summary>
    private List<WordParagraph> Parts(WordParagraph one) => _parts.TryGetValue(one.Number, out var known) ? known : _parts[one.Number] = Parts(before, one);

    private readonly Dictionary<int, List<WordParagraph>> _parts = [];

    private static List<WordParagraph> Parts(WordFile file, WordParagraph one)
    {
        var (parts, story) = (new List<WordParagraph> { file.Paragraphs[one.Number - 1] }, file.Spots[one.Number - 1].Story);
        for (var at = one.Number - 1; at > 0; at--)
        {
            var other = file.Paragraphs[at - 1];
            if (one.Place != WordPlace.TextBox && other.Place == WordPlace.TextBox) continue; // the boxes in a paragraph stand behind it
            if (!other.JoinsNext || file.Spots[at - 1].Story != story) break;
            if (!file.Spots[at - 1].IsGone) parts.Add(other);
        }
        parts.Reverse();
        return parts;
    }

    private static bool Same(WordParagraph[] old, WordParagraph[] now) => old.Select(one => one.Text).SequenceEqual(now.Select(one => one.Text), StringComparer.Ordinal) && Places(old).SequenceEqual(Places(now));

    /// <summary>In which table, which row of it and which cell every paragraph stands, whatever else is in the file.</summary>
    private static List<(int Table, int Row, int Cell)> Places(IReadOnlyList<WordParagraph> all)
    {
        var (made, tables) = (new List<(int, int, int)>(all.Count), new Dictionary<int, (int Number, Dictionary<int, int> Rows)>());
        foreach (var one in all)
        {
            if (one.Cell is not { } cell)
            {
                made.Add(default);
                continue;
            }
            if (!tables.TryGetValue(cell.Table, out var table)) tables.Add(cell.Table, table = (tables.Count + 1, []));
            if (!table.Rows.TryGetValue(cell.Row, out var row)) table.Rows.Add(cell.Row, row = table.Rows.Count + 1);
            made.Add((table.Number, row, cell.Column));
        }
        return made;
    }

    /// <summary>Every note, every header and every box is a text of its own, and what is new in one never comes into another.</summary>
    private void Stories(WordPlace place, WordParagraph[] old, WordParagraph[] now)
    {
        var (olds, news) = (Split(before, old, out var ones), Split(after, now, out var others));
        var partners = WordTables.Together(_comparer.Texts([.. old.Select(Kind)], [.. now.Select(Kind)]), olds, news, old).ToDictionary(pair => pair.Old, pair => pair.New);
        for (var i = 0; i < ones.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!partners.TryGetValue(i, out var its))
            {
                Read(place, ones[i], []);
                continue;
            }
            if (Name(before, ones[i][0]) is { } one && Name(after, others[its][0]) is { } other) _notes[(place, one)] = _named[(place, other)] = other;
            Read(place, ones[i], others[its]);
        }
        var known = partners.Values.ToHashSet();
        for (var i = 0; i < others.Count; i++)
            if (!known.Contains(i) && others[i].FirstOrDefault(one => one.Text.Length > 0) is { } first)
                Miss($"The other file has {place switch { WordPlace.Header => "a header", WordPlace.Footer => "a footer", WordPlace.TextBox => "a text box", _ => "a note" }} that this one has not, and it cannot be put in as a change. In it stands: '{Short(first.Text)}'.");

        static string? Name(WordFile file, WordParagraph one) => file.Spots[one.Number - 1].Story is var story ? (string?)story.Attribute(story.Name.Namespace + "id") : null;

        static int?[] Split(WordFile file, WordParagraph[] all, out List<WordParagraph[]> parts)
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
        var pairs = Pairs(old, now, place, alone);
        var (gone, come) = (Gone(alone, old), new HashSet<int>()); // what stands in rows that go, also in tables inside of them, and paragraphs of the new file that stand in new rows
        foreach (var row in alone)
            if (row.Cells is not { } cells)
            {
                _edits.Add(new WordEdit.DeleteRow(old[row.Place].Number));
            }
            else if (!gone[row.Place] && !gone[row.Like])
            {
                _edits.Add(new WordEdit.InsertRow(old[row.Place].Number, [.. cells.Select(cell => cell.TrueForAll(at => now[at].Text.Length == 0) ? "" : string.Join('\n', cell.Select(at => now[at].Text)))]) { Before = row.Before, Like = old[row.Like].Number, IsExact = true });
                if (cells.Exists(IsMany)) Note($"The paragraphs in a cell of a new row have become lines of one: '{Short(string.Join(" / ", cells.First(IsMany).Select(at => now[at].Text)))}'.");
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
                foreach (var (part, text) in Shared(old[one], now[other].Text))
                    if (Plain(part.Text) == Plain(text)) { }
                    else if (part.Lock is { } reason) Miss($"Paragraph {part.Number} differs, and it cannot be changed. {reason} The other file says: '{Short(text)}'.");
                    else _edits.Add(new WordEdit.Replace(part.Number, text) { IsExact = true });
            }
            else if (one >= 0)
            {
                foreach (var part in Parts(old[one]))
                    if (part.Lock is { } reason)
                    {
                        if (part.Text.Length > 0) Miss($"Paragraph {part.Number} is not in the other file, and it cannot be taken out. {reason}");
                    }
                    else if (part.Text.Length > 0 || part.Cell is null) _edits.Add(new WordEdit.Delete(part.Number));
            }
            // Of one that holds only a picture or something like that, nothing but an empty paragraph could come.
            else if (now[other] is { } fresh && (fresh.Text.Length > 0 || fresh is { Cell: null, HasMore: false } && place == WordPlace.Body)) Insert(fresh, other, last);
        }

        bool IsMany(List<int> cell) => cell.Count > 1 && cell.Exists(at => now[at].Text.Length > 0);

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
                    Miss($"The other file has a table or a cell that this one has not, and it cannot be put in as a change. In it stands: '{Short(fresh.Text)}'.");
                    return;
                }
            }
            else (behind, next) = front switch { (-1, _) => (-1, 0), (var at, true) => (-1, at), var (at, _) => (at, at + 1) };
            var anchor = behind >= 0 && old[behind].Lock is null ? behind : next >= 0 && next < old.Length && Parts(old[next])[0].Lock is null && (old[next].Cell is null) == (fresh.Cell is null) ? next : -1;
            if (anchor < 0)
            {
                Miss($"There is no place in this file for what the other one says besides: '{Short(fresh.Text)}'.");
                return;
            }
            var isBefore = anchor == next && anchor != behind;
            if (fresh.Cell is null) front = (anchor, isBefore);
            var beside = isBefore ? Parts(old[anchor])[0].Number : old[anchor].Number;
            _edits.Add(new WordEdit.Insert(beside, fresh.Text) { Before = isBefore, Like = Like(fresh, anchor) is { } like && like != beside ? like : null, IsExact = true });
        }

        // The nearest old paragraph that looks like the new one, so that a new clause is numbered like the others. Other programs give styles other names, but a number stays one.
        int Like(WordParagraph fresh, int anchor)
        {
            var ((style, list), shape) = (Look(after.Spots[fresh.Number - 1].Element), Shape(fresh.Label));
            var (near, next) = (anchor, 0);
            for (var away = 0; away < 200; away++)
                foreach (var at in away == 0 ? (int[])[anchor] : [anchor - away, anchor + away])
                {
                    if (at < 0 || at >= old.Length) continue;
                    var look = Look(before.Spots[old[at].Number - 1].Element);
                    var alike = (Shape(old[at].Label) == shape ? 4 : 0) + (look.List == list ? 2 : 0) + (look.Style == style ? 1 : 0);
                    if (alike > next) (near, next) = (at, alike);
                    if (alike == 7) return old[at].Number;
                }
            return old[near].Number;
        }
    }

    /// <summary>Which paragraph of one file is which of the other. The only one of a note stays that, whatever it says.</summary>
    private List<(int Old, int New)> Pairs(WordParagraph[] old, WordParagraph[] now, WordPlace place, List<WordTables.Row> alone) => place != WordPlace.Body && old is [{ Cell: null }] && now is [{ Cell: null }] ? [(0, 0)]
        : Holding(WordTables.Paired(_comparer.Texts([.. old.Select(Kind)], [.. now.Select(Kind)]), old, now, alone), old, now, place == WordPlace.Body);

    /// <summary>
    /// A paragraph that holds a picture, a box or something like that is the one that holds one at the same place of the other file, whatever its words are. If the one went and the
    /// other came, the picture would be lost. An empty one is the empty one there. And the last paragraph of a text can only say something else: it stays when it is taken out.
    /// </summary>
    private static List<(int Old, int New)> Holding(List<(int Old, int New)> pairs, WordParagraph[] old, WordParagraph[] now, bool hasEnd)
    {
        var made = new List<(int Old, int New)>(pairs.Count);
        var (gone, come) = (new List<int>(), new List<int>()); // one after another, without a pair between them
        foreach (var pair in pairs)
        {
            if (pair.Old < 0) come.Add(pair.New);
            else if (pair.New < 0) gone.Add(pair.Old);
            else
            {
                Add(gone, come, isEmpty: false, isEnd: false);
                made.Add(pair);
                gone.Clear();
                come.Clear();
            }
        }
        Add(gone, come, isEmpty: false, hasEnd);
        return made;

        void Add(List<int> gone, List<int> come, bool isEmpty, bool isEnd)
        {
            var (i, j) = (0, 0);
            while (true)
            {
                var (one, other) = (gone.FindIndex(i, at => Fits(old[at])), come.FindIndex(j, at => Fits(now[at])));
                var isPair = one >= 0 && other >= 0;
                var (those, these) = (gone[i..(isPair ? one : gone.Count)], come[j..(isPair ? other : come.Count)]);
                if (!isEmpty) Add(those, these, isEmpty: true, isEnd && !isPair);
                else
                {
                    var isLast = isEnd && !isPair && those.Count > 0 && these.Count > 0 && (old[those[^1]], now[these[^1]]) is ({ Cell: null, HasMore: false } last, { Cell: null } its) && last.Heading > 0 == its.Heading > 0;
                    made.AddRange(those[..^(isLast ? 1 : 0)].Select(at => (at, -1)));
                    made.AddRange(these[..^(isLast ? 1 : 0)].Select(at => (-1, at)));
                    if (isLast) made.Add((those[^1], these[^1]));
                }
                if (!isPair) break;
                made.Add((gone[one], come[other]));
                (i, j) = (one + 1, other + 1);
            }

            bool Fits(WordParagraph one) => one.Cell is null && (isEmpty ? one.Text.Length == 0 : one.HasMore);
        }
    }

    /// <summary>What every part of a paragraph that is one only because the ends in it are marked as deleted has to say, so that together they say something else.</summary>
    private IEnumerable<(WordParagraph Part, string Text)> Shared(WordParagraph old, string text)
    {
        var parts = Parts(old);
        if (parts.Count == 1) return [(parts[0], text)];
        var (made, runs, from, cut) = (new List<(WordParagraph, string)>(), _comparer.Texts(old.Text, text), 0, 0);
        foreach (var part in parts)
        {
            from += part.Text.Length;
            var end = part == parts[^1] ? text.Length : Math.Max(cut, End(from));
            made.Add((part, text[cut..end]));
            cut = end;
        }
        return made;

        // Where a place in the old words is in the new ones. In words that have changed, all that is new stands before it.
        int End(int at)
        {
            foreach (var (same, one, oneEnd, other, otherEnd) in runs)
                if (at <= one) return other;
                else if (at <= oneEnd) return same && oneEnd - one == otherEnd - other ? other + at - one : otherEnd;
            return text.Length;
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

    private static (string? Style, (string? Number, string? Level) List) Look(XElement paragraph)
    {
        var w = paragraph.Name.Namespace;
        var (look, numbers) = (paragraph.Element(w + "pPr"), paragraph.Element(w + "pPr")?.Element(w + "numPr"));
        return ((string?)look?.Element(w + "pStyle")?.Attribute(w + "val"), ((string?)numbers?.Element(w + "numId")?.Attribute(w + "val"), (string?)numbers?.Element(w + "ilvl")?.Attribute(w + "val")));
    }

    // One that holds only a picture or the end of a page is not any empty one.
    private static (string, string) Kind(WordParagraph one) => (one.Cell is not null ? "cell" : one.Heading > 0 ? "heading" : "text", one is { Text: "", HasMore: true } ? "\uFFFC" : one.Text);

    // Which space it is, nobody sees.
    [GeneratedRegex(@"[^\S\n]+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces(); // of which kind they are and how many is a matter of looks, unless there is a tab

    private static string Plain(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace("\u00AD", "");

    private void Note(string text)
    {
        if (_notices.Count < MostNotices) _notices.Add(text);
        else if (_notices.Count == MostNotices) _notices.Add("There is more that cannot be shown.");
    }

    /// <summary>Tells of something in the other file that the changes do not bring.</summary>
    private void Miss(string text)
    {
        _isShort = true;
        Note(text);
    }

    private static string Short(string text) => Words.Short(text, 200);

    /// <summary>What a number before a paragraph looks like, whichever it is.</summary>
    private static string? Shape(string? label)
    {
        if (label is null) return null;
        var made = new StringBuilder();
        for (var at = 0; at < label.Length;)
        {
            var end = at;
            if (char.IsDigit(label[at])) while (end < label.Length && char.IsDigit(label[end])) end++;
            else while (end < label.Length && char.IsLetter(label[end])) end++;
            if (end == at) made.Append(label[at++]);
            else
            {
                var word = label.AsSpan(at, end - at);
                if (char.IsDigit(word[0])) made.Append('0');
                else if (word.Length == 1 || !word.ContainsAnyExcept("ivxlcdmIVXLCDM")) made.Append('a');
                else made.Append(word);
                at = end;
            }
        }
        return made.ToString();
    }

    /// <summary>Looks at what becomes of the older file: whoever reads the changes relies on it that they are all there is.</summary>
    private void Prove(List<WordParagraph> others)
    {
        if (_edits.Count > 0)
            if (new Reviser(before, _edits, new() { Author = "x" }, ct).Revise(always: true) is WordReviseResult.Done done && WordFile.Open(done.Bytes, ct) is WordOpenResult.Opened(var file)) _made = file;
            else
            {
                Note("What becomes of this file when the changes are made could not be looked at.");
                return;
            }
        var result = _made ?? before;
        var ones = Made(result);
        if (!_isShort && Enum.GetValues<WordPlace>().Any(place => !Says(result, ones, place).SequenceEqual(Says(after, others, place), StringComparer.Ordinal)))
            Note("The other file says some of this in another place than it can be put in here. Compare the order of the paragraphs.");

        var was = _both.ToDictionary(pair => pair.New.Number, pair => pair.Old);
        var (numbers, count, alone, plain) = (new List<string>(), 0, new List<string>(), new HashSet<WordPlace>());
        foreach (var place in Enum.GetValues<WordPlace>())
        {
            WordParagraph[] its = [.. ones.Where(one => one.Place == place)], theirs = [.. others.Where(one => one.Place == place)];
            if (its.All(one => IsPlain(result, one)) && theirs.All(one => IsPlain(after, one)))
            {
                plain.Add(place);
                continue;
            }
            var pairs = Same(its, theirs) ? [.. Enumerable.Range(0, its.Length).Select(at => (at, at))] : Pairs(its, theirs, place, []);
            var behind = place switch { WordPlace.Body => "At its beginning", WordPlace.Header => "In a header", WordPlace.Footer => "In a footer", WordPlace.TextBox => "In a text box", _ => "In a note" };
            foreach (var (one, other) in pairs)
            {
                if (one >= 0 && other >= 0)
                {
                    _comes[theirs[other].Number] = its[one];
                    var isOld = was.TryGetValue(theirs[other].Number, out var old);
                    if (isOld) behind = $"Behind paragraph {old!.Number}";
                    if (its[one].Label != theirs[other].Label && count++ < 3)
                        numbers.Add($"{(isOld ? $"paragraph {old!.Number}" : $"the new paragraph '{Words.Short(theirs[other].Text, 60)}'")} has {Said(its[one].Label)} here and {Said(theirs[other].Label)} there");
                }
                else if (one >= 0 && its[one].Text.Length == 0)
                {
                    if (its[one].HasMore && Seen(result, its[one], isOld: true).Things.Count > 0) alone.Add($"{behind} something stays that the other file has not and that is no text, such as a picture, a formula, a symbol or the mark of a note.");
                    else if (its[one].Label is not null) alone.Add($"{behind} an empty paragraph stays that has the number {Said(its[one].Label)}, and the other file has not got it.");
                }
                else if (other >= 0 && theirs[other].Text.Length == 0)
                {
                    if (theirs[other].HasMore && Seen(after, theirs[other], isOld: false).Things.Count > 0) alone.Add($"{behind} the other file has something new that is no text, such as a picture, a formula, a symbol or the mark of a note, and that cannot be put in as a change.");
                    else if (theirs[other].Label is not null) alone.Add($"{behind} the other file has an empty paragraph with the number {Said(theirs[other].Label)} that is not here.");
                }
                // That one with words is not there has been told.
                else if (other >= 0 && theirs[other].Hidden is not null && Veiled(theirs[other].Text, Seen(after, theirs[other], isOld: false).Veils) is { Length: > 0 } hides)
                    alone.Add($"In the other file, Word hides words in a paragraph that cannot be put in here: '{Short(hides)}'.");
            }
        }
        if (count > 0) Note($"Word writes other numbers before some paragraphs{(_edits.Count > 0 ? ", also when the changes are made" : "")}: {string.Join("; ", numbers)}{(count > 3 ? $"; and {count - 3} more" : "")}.");
        foreach (var one in alone) Note(one);
        if (!_isShort && !Heads(result, ones).SequenceEqual(Heads(after, others), StringComparer.Ordinal)) Note("Some pages have another header or footer in the other file, and that cannot be put in as a change.");
        Look(others.Where(one => !plain.Contains(one.Place)), was);

        static bool IsPlain(WordFile file, WordParagraph one) => one is { Label: null, HasMore: false, Hidden: null, Cell: null } && !HasLink(file, one);

        static string Said(string? label) => label is null ? "none" : $"'{Short(label)}'";

        // All the words with the cells in which they stand. Of notes, headers and boxes nobody asks for their order.
        static List<string> Says(WordFile file, List<WordParagraph> all, WordPlace place)
        {
            WordParagraph[] its = [.. all.Where(one => one.Place == place)];
            var (places, made, text) = (Places(its), new List<string>(), new StringBuilder());
            var (last, story) = ((0, 0, 0), (XElement?)null);
            for (var i = 0; i < its.Length; i++)
            {
                if (its[i].Text.Length == 0) continue;
                if (place != WordPlace.Body && file.Spots[its[i].Number - 1].Story is var another && another != story)
                {
                    (last, story) = (default, another);
                    Close();
                }
                if (place == WordPlace.Body && places[i] != last) text.Append(CultureInfo.InvariantCulture, $"\0{last = places[i]}\n");
                text.Append(Spaces().Replace(Plain(its[i].Text), run => run.Value.Contains('\t') ? run.Value : " ")).Append('\n');
            }
            Close();
            if (place != WordPlace.Body) made.Sort(StringComparer.Ordinal);
            return made;

            void Close()
            {
                if (text.Length > 0) made.Add(string.Join('\n', text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)));
                text.Clear();
            }
        }
    }

    /// <summary>The words of the headers and footers, one section after another. What is there only for the first page counts where the section has one, and what is on every second page not.</summary>
    private static List<string> Heads(WordFile file, List<WordParagraph> all)
    {
        var words = all.Where(one => one.Place is WordPlace.Header or WordPlace.Footer).GroupBy(one => file.Spots[one.Number - 1].Part.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(its => its.Key, its => string.Join('\n', its.Where(one => one.Text.Length > 0).Select(one => Spaces().Replace(Plain(one.Text), " "))), StringComparer.OrdinalIgnoreCase);
        var made = new List<string>();
        if (words.Values.All(text => text.Length == 0)) return made;
        var (w, now) = (file.Document.Root.Name.Namespace, new SortedDictionary<string, string>(StringComparer.Ordinal)); // a section that says nothing has what the one before it has
        foreach (var section in file.Document.Root.Descendants(w + "sectPr"))
        {
            if (section.Parent?.Name.LocalName == "sectPrChange") continue;
            foreach (var one in section.Elements().Where(one => one.Name.LocalName is "headerReference" or "footerReference"))
                now[$"{one.Name.LocalName} {(string?)one.Attribute(w + "type") ?? "default"}"] = file.Leads(one) is { } path ? words.GetValueOrDefault(path, "") : "";
            var hasFirst = section.Element(w + "titlePg") is { } first && (string?)first.Attribute(w + "val") is null or "1" or "true" or "on";
            var says = string.Join('\0', now.Where(one => one.Value.Length > 0 && (one.Key.EndsWith("default", StringComparison.Ordinal) || hasFirst && one.Key.EndsWith("first", StringComparison.Ordinal))).Select(one => one.Key + one.Value));
            if (made.Count == 0 || made[^1] != says) made.Add(says);
        }
        return made;
    }

    /// <summary>Looks at what is no word, in the paragraphs as they are when the changes are made: whoever hears that two files say the same relies on it.</summary>
    private void Look(IEnumerable<WordParagraph> others, Dictionary<int, WordParagraph> was)
    {
        var isAside = false;
        foreach (var now in others)
        {
            ct.ThrowIfCancellationRequested();
            var isOld = was.TryGetValue(now.Number, out var old);
            var isMade = _comes.TryGetValue(now.Number, out var come) && Plain(come.Text) == Plain(now.Text);
            if (!isMade && (!isOld || now.Text.Length == 0)) continue; // of an empty one that is not there has been told
            // Where the changes could not be made, there is only what stood there before.
            var (file, its) = isMade ? (_made ?? before, come!) : (before, old!);
            if (!isAside && now is { Cell: not null, Text.Length: > 0 } && its.Cell is not null && file.Spots[its.Number - 1].Column != after.Spots[now.Number - 1].Column)
            {
                isAside = true;
                Note($"Some cells stand under other columns in the other file, such as the one that says '{Short(now.Text)}'.");
            }
            if (!its.HasMore && !now.HasMore && its.Hidden is null && now.Hidden is null && !HasLink(file, its) && !HasLink(after, now)) continue;
            var name = isOld ? $"paragraph {old!.Number}" : $"the new paragraph '{Words.Short(now.Text, 60)}'";
            var (one, other) = (Seen(file, its, isOld: true), Seen(after, now, isOld: false));
            var (hidden, hides) = (Veiled(its.Text, one.Veils), Veiled(now.Text, other.Veils));
            var isSame = Plain(its.Text) == Plain(now.Text);
            var runs = isSame ? [(true, 0, its.Text.Length, 0, now.Text.Length)] : _comparer.Texts(its.Text, now.Text);
            var (letters, theirs) = (Letters(its.Text), Letters(now.Text));
            if (hidden != hides)
                Note(hides.Length == 0 ? $"Word hides words in {name} that can be seen in the other file: '{Short(hidden)}'."
                    : isOld ? $"In the other file, Word hides words in what is {name} here: '{Short(hides)}'." : $"In the other file, Word hides words in a new paragraph, and here everybody would see them: '{Short(hides)}'.");
            else if (hidden.Length > 0 && (!AreAlike() || isSame && Bare(its.Text, one.Veils) != Bare(now.Text, other.Veils)))
                Note($"In the other file, Word hides words at another place of what is {name} here: '{Short(hides)}'.");
            if (!one.Things.Select(thing => thing.Name).SequenceEqual(other.Things.Select(thing => thing.Name), StringComparer.Ordinal))
                Note($"Something that is no text differs in {name}, such as a picture, a formula, a symbol, a ticked box or the mark of a note.");
            else if (one.Things.Zip(other.Things).Any(pair => !IsThere(pair.First.At, pair.Second.At)))
                Note($"Something that is no text stands at another place in {name}, such as a picture, a formula, a symbol or the mark of a note.");
            if (!one.Links.SequenceEqual(other.Links, StringComparer.Ordinal))
                Note((one.Links.Except(other.Links).FirstOrDefault(), other.Links.Except(one.Links).FirstOrDefault()) switch
                {
                    ({ } here, { } there) => $"A link in {name} leads to '{Short(here)}', and in the other file to '{Short(there)}'.",
                    ({ } here, null) => $"A link in {name} leads to '{Short(here)}', and the other file has none there.",
                    (null, { } there) => $"In the other file, a link in {name} leads to '{Short(there)}', and here there is none.",
                    _ => $"The links in {name} lead to the same places in the other file, but not in this order.",
                });

            // Whether the letters that stay are hidden in both or in none.
            bool AreAlike()
            {
                foreach (var (same, from, to, start, end) in runs)
                {
                    if (!same) continue;
                    for (var (i, j) = (from, start); i < to && j < end;)
                        if (letters[i + 1] == letters[i]) i++;
                        else if (theirs[j + 1] == theirs[j]) j++;
                        else if (one.Veils[i++] != other.Veils[j++]) return false;
                }
                return true;
            }

            // Whether a place between the words is the same in both. Where they have changed, nobody can tell.
            bool IsThere(int at, int there)
            {
                foreach (var (same, from, to, start, end) in runs)
                    if (at >= from && at <= to && there >= start && there <= end && (!same || letters[at] - letters[from] == theirs[there] - theirs[start])) return true;
                return runs.Count == 0;
            }
        }

        // For every place, how many letters stand before it that people see.
        static int[] Letters(string text)
        {
            var made = new int[text.Length + 1];
            for (var i = 0; i < text.Length; i++) made[i + 1] = made[i] + (char.IsWhiteSpace(text[i]) && text[i] is not ('\t' or '\n') || text[i] == '\u00AD' ? 0 : 1);
            return made;
        }

    }

    private static string Veiled(string text, bool[] veils) => Plain(string.Concat(text.Where((_, at) => veils[at])));

    private static bool HasLink(WordFile file, WordParagraph one) => one.Text.Length > 0 && Parts(file, one).Exists(part => file.Spots[part.Number - 1].HasLink);

    private static string Bare(string text, bool[] veils) => Plain(string.Concat(text.Where((_, at) => !veils[at])));

    /// <summary>What a formula says and how it is built, however it is divided into pieces.</summary>
    private static string Formula(XElement one) => one.Name.LocalName switch
    {
        "r" => string.Concat(one.Elements().Where(its => its.Name.LocalName == "t").Select(its => its.Value)),
        "chr" or "begChr" or "endChr" or "type" => $"{one.Name.LocalName}={(string?)one.Attribute(one.Name.Namespace + "val")} ",
        "rPr" or "ctrlPr" => "",
        var name when name.EndsWith("Pr", StringComparison.Ordinal) => string.Concat(one.Elements().Select(Formula)),
        var name => $"{name}({string.Concat(one.Elements().Select(Formula))})",
    };

    /// <summary>What of a paragraph is hidden, what stands in it besides words, with its place, and where its links lead.</summary>
    private (bool[] Veils, List<(string Name, int At)> Things, List<string> Links) Seen(WordFile file, WordParagraph all, bool isOld)
    {
        var (veils, things, links, start) = (new bool[all.Text.Length], new List<(string, int)>(), new List<string>(), 0);
        foreach (var one in Parts(file, all))
        {
            var spot = file.Spots[one.Number - 1];
            var look = spot.Element.Element(spot.Element.Name.Namespace + "pPr");
            var phrase = new Phrase(spot.Element, spot.Open);
            // One link may be several, because something else is in it. Programs write an address with a stroke at its end or without.
            foreach (var (target, _, _) in file.Links(spot.Part, phrase)) if (target.TrimEnd('/') is var its && (links.Count == 0 || links[^1] != its)) links.Add(its);
            foreach (var piece in phrase.Pieces)
            {
                if (one.Hidden is not null && piece.From < piece.To && (one.Hidden.Length == one.Text.Length || file.Counting.IsHidden(piece.Run, look))) veils.AsSpan(start + piece.From, piece.To - piece.From).Fill(true);
                if (piece.Kind == Bit.Thing && piece.Node.Name.LocalName != "br") // where a page ends is a matter of looks
                    things.Add(((file.Counting.IsHidden(piece.Run, look) ? "hidden " : "") + piece.Node.Name.LocalName switch
                    {
                        "sym" => $"{(string?)piece.Node.Attribute(piece.Node.Name.Namespace + "font")} {(string?)piece.Node.Attribute(piece.Node.Name.Namespace + "char")}",
                        "oMath" or "oMathPara" => Formula(piece.Node),
                        "AlternateContent" or "drawing" or "pict" or "object" => "picture " + Pictures(piece.Node),
                        "footnoteReference" => "note " + Which(WordPlace.Footnote, piece.Node),
                        "endnoteReference" => "note at the end " + Which(WordPlace.Endnote, piece.Node),
                        var name => name,
                    }, start + piece.From));
                else if (piece.Node.Descendants(piece.Node.Name.Namespace + "checkBox").FirstOrDefault() is { } box)
                    things.Add(($"box {(string?)(box.Element(box.Name.Namespace + "checked") ?? box.Element(box.Name.Namespace + "default"))?.Attribute(box.Name.Namespace + "val")} {box.Element(box.Name.Namespace + "checked") is not null}", start + piece.From));
            }
            start += one.Text.Length;

            // What says where the pictures of a header are is read only now, and may be damaged.
            string Pictures(XElement drawing)
            {
                var shown = file.Pictures(spot.Part, drawing, out var damage);
                if (damage is not null && _damaged.Add(damage)) Note($"Some pictures could not be compared. {damage}");
                return shown;
            }
        }
        return (veils, things, links);

        // Which note it is, by the name that it has in the newer file. Its words are compared for themselves, and one that only one file has is told of there.
        string? Which(WordPlace place, XElement mark) => (string?)mark.Attribute(mark.Name.Namespace + "id") is { } id && (isOld ? _notes : _named).TryGetValue((place, id), out var name) ? name : null;
    }
}
