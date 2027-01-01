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
                if (_edits[edit] is not WordEdit.Insert { Text: "" }) Miss(_edits[edit] switch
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
        var (partners, taken) = (new Dictionary<int, int>(), new HashSet<int>());
        var kept = place is WordPlace.Header or WordPlace.Footer ? Over(ones, others, partners, taken) : [];
        foreach (var (one, other) in WordTables.Together(_comparer.Texts([.. old.Select(Kind)], [.. now.Select(Kind)]), olds, news, old))
            if (!partners.ContainsKey(one) && taken.Add(other)) partners.Add(one, other);
        var read = new HashSet<int>();
        for (var i = 0; i < ones.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!partners.TryGetValue(i, out var its))
            {
                if (!kept.Contains(i)) Read(place, ones[i], []);
                continue;
            }
            if (Name(before, ones[i][0]) is { } one && Name(after, others[its][0]) is { } other) _notes[(place, one)] = _named[(place, other)] = other;
            var known = _both.Count;
            Read(place, ones[i], others[its]);
            if (!read.Add(its)) _both.RemoveRange(known, _both.Count - known); // two headers here have become one there
        }
        // A header that says the same as another one is no new one. Whether it stands over the right pages is asked later.
        var said = place is WordPlace.Header or WordPlace.Footer ? read.Select(i => Says(others[i])).Concat(kept.Select(i => Says(ones[i]))).ToHashSet(StringComparer.Ordinal) : [];
        for (var i = 0; i < others.Count; i++)
            if (!read.Contains(i) && others[i].FirstOrDefault(one => one.Text.Length > 0) is { } first && !said.Contains(Says(others[i])))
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

    private static bool IsFull(WordParagraph one) => one.Text.Length > 0 || one.HasMore || one.Label is not null;

    private static string Says(WordParagraph[] part) => string.Join('\n', part.Select(one => one.Text)).Trim();

    /// <summary>Which header or footer is which of the other file. No rule is right for all files, so there are several guesses, and every one is looked at as the pages will be afterwards: the one is taken that loses the fewest of them, and of those the one by which every page gets the right one, or else the first, which changes the least.</summary>
    /// <returns>Those of this file that stay as they are, because nobody knows what has become of their pages, or there would be too much to write.</returns>
    private HashSet<int> Over(List<WordParagraph[]> ones, List<WordParagraph[]> others, Dictionary<int, int> made, HashSet<int> taken)
    {
        if (ones.Count == 0) return [];
        var (here, there) = (Sections(before), Sections(after));
        var (own, its) = (Named(before, ones), Named(after, others));
        // What every one of them says, as a number that stands for it. Nothing is 0.
        var known = new Dictionary<string, int>(StringComparer.Ordinal) { [""] = 0 };
        int[] says = [.. ones.Select(Number)], said = [.. others.Select(Number)];
        // Some stand on no page, such as that of a first page which is not to be another one. They only lie in the file.
        var (shown, theirs) = (On(here.Of, own).ToHashSet(), On(there.Of, its).Where(other => said[other] > 0).ToHashSet());

        var isSame = shown.Select(one => says[one]).Where(text => text > 0).ToHashSet().SetEquals(theirs.Select(other => said[other]));

        // Words say best which section is which. Empty tables say it too, where there are no words, and sections with the same headers look like one.
        (WordParagraph Old, WordParagraph New)[] all = [.. _both.Where(pair => pair.Old.Place == WordPlace.Body)], words = [.. all.Where(pair => IsFull(pair.Old))];
        var (one, other) = (Runs(here), Runs(there));
        var guesses = Guesses(words, one, other).Concat(Guesses(words, here, there)).Concat(all.Length == words.Length ? [] : Guesses(all, one, other).Concat(Guesses(all, here, there)));

        var looks = new Dictionary<(int, int, int, int, int, int), int>();
        var wanted = Looks(there.Of, path => its.TryGetValue(path, out var at) ? said[at] : 0);
        var (byWords, byAll) = (Stretches(words, here, there).ToArray(), Stretches(all, here, there).ToArray());
        var best = guesses.Select(guess => (guess.Pairs, guess.Kept, Lost: theirs.Select(at => said[at]).Except(guess.Pairs.Values.Select(at => said[at])).Count(),
                Made: Looks(here.Of, path => !own.TryGetValue(path, out var at) ? 0 : guess.Pairs.TryGetValue(at, out var now) ? said[now] : guess.Kept.Contains(at) ? says[at] : 0)))
            .OrderBy(guess => guess.Lost).ThenBy(guess => IsWrong(guess.Made, byWords)).ThenBy(guess => IsWrong(guess.Made, byAll)).First();
        foreach (var (at, now) in best.Pairs)
        {
            made.Add(at, now);
            taken.Add(now);
        }
        return best.Kept;

        int Number(WordParagraph[] part)
        {
            var text = Says(part);
            if (!known.TryGetValue(text, out var number)) known.Add(text, number = known.Count);
            return number;
        }

        // For every section a number that stands for what all its headers say.
        int[] Looks(List<string[]> sections, Func<string, int> says) => [.. sections.Select(section =>
        {
            var look = (says(section[0]), says(section[1]), says(section[2]), says(section[3]), says(section[4]), says(section[5]));
            if (!looks.TryGetValue(look, out var number)) looks.Add(look, number = looks.Count);
            return number;
        })];

        bool IsWrong(int[] ours, (int From, int To, int Start, int End, bool IsText)[] stretches) => Array.Exists(stretches, one => !Follows(ours, one.From, one.To, wanted, one.Start, one.End));

        static IEnumerable<int> On(IEnumerable<string[]> sections, Dictionary<string, int> parts) => sections.SelectMany(section => section).Where(parts.ContainsKey).Select(path => parts[path]);

        List<(Dictionary<int, int> Pairs, HashSet<int> Kept)> Guesses((WordParagraph, WordParagraph)[] body, (int[] At, List<string[]> Of) here, (int[] At, List<string[]> Of) there)
        {
            // Which sections may be one: those with the same text in them, which count twice, and those that only stand between such.
            var (over, between) = (new Dictionary<(int Old, int New), int>(), new List<((int Old, int New) Pair, (int Old, int New) Before, (int Old, int New) Behind)>());
            foreach (var (from, to, start, end, isText) in Stretches(body, here, there))
            {
                Between(from, start);
                if (to - from == end - start) for (var i = 1; i < to - from; i++) Between(from + i, start + i);
                if (isText) over[(to, end)] = 2;
                else Between(to, end);

                void Between(int old, int now)
                {
                    if (over.TryAdd((old, now), 1)) between.Add(((old, now), (from, start), (to, end)));
                }
            }
            var votes = Votes(over);
            var voted = votes.Select(vote => vote.Old).ToHashSet();
            var far = shown.Except(On(over.Keys.Select(pair => here.Of[pair.Old]), own)).ToArray();

            // Nobody has touched those that say the same. Or the place decides, first where one section can only be one of the other file.
            Dictionary<int, int>[] ways = [Choose([], isText: true), Choose(Sure(), isText: true), Choose([], isText: false)];
            List<(Dictionary<int, int>, HashSet<int>)> all = [.. ways.Select(way => (way, far.Concat(voted.Where(one => !way.ContainsKey(one))).ToHashSet()))];
            // Where both files have the same ones and only the pages are others, there is nothing to write.
            if (!isSame) return all;
            var still = Choose([], isText: true, isPlace: false);
            return [(still, far.Concat(shown.Where(one => says[one] > 0 && !still.ContainsKey(one))).ToHashSet()), .. all];

            Dictionary<int, int> Choose(IEnumerable<(int, int)> first, bool isText, bool isPlace = true)
            {
                var (pairs, used) = (new Dictionary<int, int>(), new HashSet<int>());
                foreach (var (one, other) in first) Add(one, other);
                if (isText)
                {
                    foreach (var (one, other) in votes) if (says[one] == said[other] && says[one] > 0) Add(one, other);
                    var left = theirs.Order().Where(other => !used.Contains(other)).GroupBy(other => said[other]).ToDictionary(group => group.Key, group => new Queue<int>(group));
                    foreach (var one in shown.Order()) if (!pairs.ContainsKey(one) && left.TryGetValue(says[one], out var same) && same.TryDequeue(out var other)) Add(one, other);
                }
                foreach (var (one, other) in votes) if (isPlace || says[one] == said[other]) Add(one, other);
                if (!isPlace) return pairs;
                // Where there is one section now, both of its headers say what the one there says. That is no more than the files hold themselves, or they stay as they are.
                (int Old, int New)[] again = [.. votes.Where(vote => !pairs.ContainsKey(vote.Old)).DistinctBy(vote => vote.Old)];
                if (again.Sum(vote => (long)others[vote.New].Length) <= 200L + before.Paragraphs.Count + after.Paragraphs.Count) foreach (var (one, other) in again) pairs.Add(one, other);
                return pairs;

                void Add(int one, int other)
                {
                    if (!pairs.ContainsKey(one) && used.Add(other)) pairs.Add(one, other);
                }
            }

            List<(int, int)> Sure()
            {
                var (olds, news) = (over.Keys.CountBy(pair => pair.Old).ToDictionary(), over.Keys.CountBy(pair => pair.New).ToDictionary());
                var sure = over.Where(pair => IsOne(pair.Key)).ToDictionary();
                foreach (var (pair, front, behind) in between) if (!IsOne(front) || !IsOne(behind)) sure.Remove(pair);
                var all = Votes(sure);
                var (ofOld, ofNew) = (all.CountBy(pair => pair.Old).ToDictionary(), all.CountBy(pair => pair.New).ToDictionary());
                return all.FindAll(pair => ofOld[pair.Old] == 1 && ofNew[pair.New] == 1);

                bool IsOne((int Old, int New) pair) => olds[pair.Old] == 1 && news[pair.New] == 1;
            }

            // The pairs that stand over the same sections, the ones of most of them first.
            List<(int Old, int New)> Votes(Dictionary<(int Old, int New), int> sections)
            {
                var made = new Dictionary<(int Old, int New), int>();
                foreach (var (both, count) in sections)
                    for (var i = 0; i < 6; i++)
                        if (own.TryGetValue(here.Of[both.Old][i], out var one) && its.TryGetValue(there.Of[both.New][i], out var other)) made[(one, other)] = made.GetValueOrDefault((one, other)) + count;
                return [.. made.OrderByDescending(vote => vote.Value).ThenBy(vote => vote.Key).Select(vote => vote.Key)];
            }
        }

        static Dictionary<string, int> Named(WordFile file, List<WordParagraph[]> all) => all.Select((part, at) => (file.Spots[part[0].Number - 1].Part.Path, at)).ToDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether the same things follow one another in a stretch of both files, however many sections have the same.</summary>
    private static bool Follows(int[] ours, int from, int to, int[] theirs, int start, int end)
    {
        while (true)
        {
            if (ours[from] != theirs[start]) return false;
            (from, start) = (Next(ours, from, to), Next(theirs, start, end));
            if (from < 0 || start < 0) return from == start;
        }

        static int Next(int[] all, int at, int last)
        {
            for (var next = at + 1; next <= last; next++) if (all[next] != all[at]) return next;
            return -1;
        }
    }

    /// <summary>From one paragraph with something in it that both files have to the next, the sections of this file and of the other one, also those without a word between them. Whether both end with such a paragraph, or with the file.</summary>
    private static IEnumerable<(int From, int To, int Start, int End, bool IsText)> Stretches(IEnumerable<(WordParagraph Old, WordParagraph New)> body, (int[] At, List<string[]> Of) here, (int[] At, List<string[]> Of) there)
    {
        var (from, start, isFirst) = (0, 0, true);
        foreach (var (to, end, isText) in body.Where(pair => pair.Old.Text.Length > 0 || pair.Old.HasMore || pair is { Old.Cell: not null, New.Cell: not null }).Select(pair => (here.At[pair.Old.Number - 1], there.At[pair.New.Number - 1], true)).Append((here.Of.Count - 1, there.Of.Count - 1, false)))
        {
            if (to < from || end < start || !isFirst && to == from && end == start) continue;
            yield return (from, to, start, end, isText);
            (from, start, isFirst) = (to, end, false);
        }
    }

    /// <summary>Sections that follow one another with the same headers and footers as one: whoever reads the pages sees no end between them.</summary>
    private static (int[] At, List<string[]> Of) Runs((int[] At, List<string[]> Of) all)
    {
        var (run, of) = (new int[all.Of.Count], new List<string[]>());
        for (var i = 0; i < run.Length; i++)
        {
            if (of.Count == 0 || !of[^1].SequenceEqual(all.Of[i], StringComparer.OrdinalIgnoreCase)) of.Add(all.Of[i]);
            run[i] = of.Count - 1;
        }
        return ([.. all.At.Select(at => run[at])], of);
    }

    /// <summary>For every paragraph of the text its section, and for every section the headers over its pages, over the first one and over every second one, and then the footers.</summary>
    private static (int[] At, List<string[]> Of) Sections(WordFile file)
    {
        var w = file.Document.Root.Name.Namespace;
        string[] now = ["", "", "", "", "", ""]; // a section that says nothing has what the one before it has
        var (at, of) = (new int[file.Paragraphs.Count], new List<string[]>());
        for (var i = 0; i < at.Length && file.Spots[i].Part == file.Document; i++)
        {
            at[i] = of.Count;
            if (file.Paragraphs[i].Place == WordPlace.Body && file.Spots[i].Element.Element(w + "pPr")?.Element(w + "sectPr") is { } ends) End(ends);
        }
        if (file.Document.Root.Element(w + "body")?.Elements(w + "sectPr").LastOrDefault() is { } last) End(last);
        else of.Add(now);
        return (at, of);

        void End(XElement section)
        {
            foreach (var one in section.Elements())
                if (one.Name.LocalName is "headerReference" or "footerReference") now[(one.Name.LocalName[0] == 'h' ? 0 : 3) + WordFile.Kind(one)] = file.Leads(one) ?? "";
            var hasFirst = Phrase.Is(section.Element(w + "titlePg"));
            of.Add([now[0], now[hasFirst ? 1 : 0], now[file.HasEven ? 2 : 0], now[3], now[hasFirst ? 4 : 3], now[file.HasEven ? 5 : 3]]);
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
        var pairs = Pairs(before, old, now, place, alone);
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
                if (fresh.Text.Length > 0) Miss($"There is no place in this file for what the other one says besides: '{Short(fresh.Text)}'.");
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
    private List<(int Old, int New)> Pairs(WordFile file, WordParagraph[] old, WordParagraph[] now, WordPlace place, List<WordTables.Row> alone) => place != WordPlace.Body && old is [{ Cell: null }] && now is [{ Cell: null }] ? [(0, 0)]
        : Holding(WordTables.Paired(_comparer.Texts([.. old.Select(Kind)], [.. now.Select(Kind)]), old, now, alone, one => file.Spots[one.Number - 1].Seat!, one => after.Spots[one.Number - 1].Seat!), old, now, place == WordPlace.Body);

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
                    var (from, to) = (0, 0);
                    if (those.Count <= 50 && these.Count <= 50)
                        for (var at = 0; at < these.Count; at++)
                            if (those.FindIndex(from, one => IsTurned(old[one], now[these[at]])) is >= 0 and var found)
                            {
                                Alone(those[from..found], these[to..at]);
                                made.Add((those[found], these[at]));
                                (from, to) = (found + 1, at + 1);
                            }
                    (those, these) = (those[from..], these[to..]);
                    var isLast = isEnd && !isPair && those.Count > 0 && these.Count > 0 && (old[those[^1]], now[these[^1]]) is ({ Cell: null, HasMore: false } last, { Cell: null } its) && last.Heading > 0 == its.Heading > 0;
                    Alone(those[..^(isLast ? 1 : 0)], these[..^(isLast ? 1 : 0)]);
                    if (isLast) made.Add((those[^1], these[^1]));
                }
                if (!isPair) break;
                made.Add((gone[one], come[other]));
                (i, j) = (one + 1, other + 1);
            }

            bool Fits(WordParagraph one) => one.Cell is null && (isEmpty ? one.Text.Length == 0 : one.HasMore);

            void Alone(List<int> those, List<int> these)
            {
                made.AddRange(those.Select(at => (at, -1)));
                made.AddRange(these.Select(at => (-1, at)));
            }
        }
    }

    /// <summary>Whether a heading has become a plain paragraph or the other way round, with most of its words the same.</summary>
    private static bool IsTurned(WordParagraph old, WordParagraph now)
    {
        if (old.Heading > 0 == now.Heading > 0 || old.Cell is not null || now.Cell is not null || old.Text.Length is 0 or > 2000 || now.Text.Length is 0 or > 2000) return false;
        var (ones, others) = (Split(old), Split(now));
        var both = ones.Intersect(others, StringComparer.Ordinal).Count();
        return both > 0 && both * 3 >= Math.Max(ones.Count, others.Count) * 2;

        static HashSet<string> Split(WordParagraph one) => one.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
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
        if (!_isShort && Enum.GetValues<WordPlace>().Any(place => place is not (WordPlace.Header or WordPlace.Footer) && !Says(result, ones, place).SequenceEqual(Says(after, others, place), StringComparer.Ordinal)))
            Note("The other file says some of this in another place than it can be put in here. Compare the order of the paragraphs.");

        var was = _both.ToDictionary(pair => pair.New.Number, pair => pair.Old);
        var (numbers, count, alone, plain) = (new List<string>(), 0, new List<(string Said, string? Here, string? There)>(), new HashSet<WordPlace>());
        var (body, told) = ((List<(WordParagraph, WordParagraph)>?)null, new HashSet<(string, string)>()); // headers of both files that have been compared with one another
        foreach (var place in Enum.GetValues<WordPlace>())
        {
            WordParagraph[] its = [.. ones.Where(one => one.Place == place)], theirs = [.. others.Where(one => one.Place == place)];
            if (its.All(one => IsPlain(result, one)) && theirs.All(one => IsPlain(after, one)))
            {
                plain.Add(place);
                continue;
            }
            var pairs = Same(its, theirs) ? [.. Enumerable.Range(0, its.Length).Select(at => (at, at))] : Pairs(result, its, theirs, place, []);
            var isHead = place is WordPlace.Header or WordPlace.Footer;
            var behind = place switch { WordPlace.Body => "At its beginning", WordPlace.Header => "In a header", WordPlace.Footer => "In a footer", WordPlace.TextBox => "In a text box", _ => "In a note" };
            if (place == WordPlace.Body) body = [.. pairs.Where(pair => pair is { Item1: >= 0, Item2: >= 0 }).Select(pair => (its[pair.Item1], theirs[pair.Item2]))];
            if (isHead)
            {
                // Two of them have been compared when every paragraph of the one is one of the other. What they still differ in is told of for the paragraph.
                var (mine, yours) = (its.Where(IsFull).CountBy(one => Path(result, one)).ToDictionary(), theirs.Where(IsFull).CountBy(one => Path(after, one)).ToDictionary());
                foreach (var pair in pairs.Where(pair => pair is { Item1: >= 0, Item2: >= 0 } && Plain(its[pair.Item1].Text) == Plain(theirs[pair.Item2].Text)).GroupBy(pair => (Path(result, its[pair.Item1]), Path(after, theirs[pair.Item2]))))
                    if (mine.GetValueOrDefault(pair.Key.Item1) == pair.Count(one => IsFull(its[one.Item1])) && yours.GetValueOrDefault(pair.Key.Item2) == pair.Count(one => IsFull(theirs[one.Item2]))) told.Add(pair.Key);
            }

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
                    if (its[one].HasMore && Seen(result, its[one], isOld: true).Things.Count > 0) alone.Add(($"{behind} something stays that the other file has not and that is no text, such as a picture, a formula, a symbol or the mark of a note.", isHead ? Path(result, its[one]) : null, null));
                    else if (its[one].Label is not null) alone.Add(($"{behind} an empty paragraph stays that has the number {Said(its[one].Label)}, and the other file has not got it.", isHead ? Path(result, its[one]) : null, null));
                }
                else if (other >= 0 && theirs[other].Text.Length == 0)
                {
                    if (theirs[other].HasMore && Seen(after, theirs[other], isOld: false).Things.Count > 0) alone.Add(($"{behind} the other file has something new that is no text, such as a picture, a formula, a symbol or the mark of a note, and that cannot be put in as a change.", null, isHead ? Path(after, theirs[other]) : null));
                    else if (theirs[other].Label is not null) alone.Add(($"{behind} the other file has an empty paragraph with the number {Said(theirs[other].Label)} that is not here.", null, isHead ? Path(after, theirs[other]) : null));
                }
                // That one with words is not there has been told.
                else if (other >= 0 && theirs[other].Hidden is not null && Veiled(theirs[other].Text, Seen(after, theirs[other], isOld: false).Veils) is { Length: > 0 } hides)
                    alone.Add(($"In the other file, Word hides words in a paragraph that cannot be put in here: '{Short(hides)}'.", null, isHead ? Path(after, theirs[other]) : null));
            }
        }
        if (count > 0) Note($"Word writes other numbers before some paragraphs{(_edits.Count > 0 ? ", also when the changes are made" : "")}: {string.Join("; ", numbers)}{(count > 3 ? $"; and {count - 3} more" : "")}.");
        // A header without a partner is compared as a whole, with the one that stands over the same pages.
        var (toldHere, toldThere) = (told.Select(pair => pair.Item1).ToHashSet(), told.Select(pair => pair.Item2).ToHashSet());
        foreach (var (said, here, there) in alone) if (here is null && there is null || here is not null && toldHere.Contains(here) || there is not null && toldThere.Contains(there)) Note(said);
        Heads(result, ones, others, body, told);
        Look(others.Where(one => !plain.Contains(one.Place)), was);

        static string Path(WordFile file, WordParagraph one) => file.Spots[one.Number - 1].Part.Path;

        static bool IsPlain(WordFile file, WordParagraph one) => one is { Label: null, HasMore: false, Hidden: null, Cell: null } && !HasLink(file, one);

        static string Said(string? label) => label is null ? "none" : $"'{Short(label)}'";

        // All the words with the cells in which they stand. Of notes and boxes nobody asks for their order, and headers are compared over their pages.
        static List<string> Says(WordFile file, List<WordParagraph> all, WordPlace place)
        {
            WordParagraph[] its = [.. all.Where(one => one.Place == place)];
            var (places, made, text) = (Places(its), new List<string>(), new StringBuilder());
            var (last, story, cell) = ((Table: 0, Row: 0, Cell: 0), (XElement?)null, 0);
            for (var i = 0; i < its.Length; i++)
            {
                if (its[i].Text.Length == 0) continue;
                if (place != WordPlace.Body && file.Spots[its[i].Number - 1].Story is var another && another != story)
                {
                    (last, story) = (default, another);
                    Close();
                }
                if (place == WordPlace.Body && places[i] is var now && now != last)
                {
                    // Cells without words are not counted: where the others stand is asked later.
                    cell = (now.Table, now.Row) == (last.Table, last.Row) ? cell + 1 : 1;
                    last = now;
                    text.Append(CultureInfo.InvariantCulture, $"\0{now.Table} {now.Row} {cell}\n");
                }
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

    /// <summary>Whether what is the same in both files has the same headers and footers over and under it.</summary>
    /// <param name="result">This file with the changes.</param>
    /// <param name="ones">Its paragraphs.</param>
    /// <param name="others">Those of the newer file.</param>
    /// <param name="body">Which paragraph of the text is which, where somebody has looked already.</param>
    /// <param name="told">What differs between these two headers has been told of.</param>
    private void Heads(WordFile result, List<WordParagraph> ones, List<WordParagraph> others, List<(WordParagraph, WordParagraph)>? body, HashSet<(string, string)> told)
    {
        if (!Has(ones) && !Has(others)) return;
        var known = new Dictionary<string, int>(StringComparer.Ordinal) { [""] = 0 };
        var (here, there, mine, theirs) = (Sections(result), Sections(after), Says(result, ones, isOld: true), Says(after, others, isOld: false));
        if (body is null)
        {
            WordParagraph[] its = [.. ones.Where(one => one.Place == WordPlace.Body)], those = [.. others.Where(one => one.Place == WordPlace.Body)];
            body = [.. (Same(its, those) ? Enumerable.Range(0, its.Length).Select(at => (Old: at, New: at)) : Pairs(result, its, those, WordPlace.Body, []).Where(pair => pair is { Old: >= 0, New: >= 0 })).Select(pair => (its[pair.Old], those[pair.New]))];
        }
        // Over every stretch the same headers have to follow one another.
        foreach (var (from, to, start, end, _) in Stretches(body, here, there))
            if (!Follow(from, to, start, end))
            {
                Note("Some pages have another header or footer in the other file, and that cannot be put in as a change.");
                return;
            }

        static bool Has(List<WordParagraph> all) => all.Exists(one => one.Place is WordPlace.Header or WordPlace.Footer && IsFull(one));

        bool Follow(int one, int last, int other, int end)
        {
            while (true)
            {
                for (var i = 0; i < here.Of[one].Length; i++)
                    if (mine.GetValueOrDefault(here.Of[one][i]) != theirs.GetValueOrDefault(there.Of[other][i]) && !told.Contains((here.Of[one][i], there.Of[other][i]))) return false;
                (one, other) = (Next(here.Of, mine, one, last), Next(there.Of, theirs, other, end));
                if (one < 0 || other < 0) return one == other;
            }
        }

        // The next section that has something else over or under it.
        static int Next(List<string[]> all, Dictionary<string, int> says, int at, int last)
        {
            for (var next = at + 1; next <= last; next++) if (!all[next].Select(one => says.GetValueOrDefault(one)).SequenceEqual(all[at].Select(one => says.GetValueOrDefault(one)))) return next;
            return -1;
        }

        // What every one of them says, as a number that stands for it.
        Dictionary<string, int> Says(WordFile file, List<WordParagraph> all, bool isOld)
        {
            var says = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in all.Where(one => one.Place is WordPlace.Header or WordPlace.Footer).GroupBy(one => file.Spots[one.Number - 1].Part.Path, StringComparer.OrdinalIgnoreCase))
            {
                var (text, columns, row) = (new StringBuilder(), Columns(file, part), default((int, int)?));
                foreach (var one in part)
                {
                    if (!IsFull(one)) continue;
                    if (one.Cell is { } cell && file.Spots[one.Number - 1].Seat is { } seat)
                    {
                        if (row != (cell.Table, cell.Row)) text.Append("\0row"); // a cross says what the word over it says
                        row = (cell.Table, cell.Row);
                        text.Append(CultureInfo.InvariantCulture, $"\0cell {columns[(cell.Table, seat.Left)]}\0");
                    }
                    if (one.Label is not null) text.Append(one.Label).Append('\0');
                    text.Append(Spaces().Replace(Plain(one.Text), " "));
                    if (one.HasMore || one.Hidden is not null || HasLink(file, one))
                    {
                        var (veils, things, links) = Seen(file, one, isOld);
                        foreach (var (name, _) in things) text.Append('\0').Append(name);
                        if (Array.IndexOf(veils, true) >= 0) text.Append("\0hidden ").Append(Veiled(one.Text, veils)).Append("\0seen ").Append(Bare(one.Text, veils));
                        var letters = links.Count > 0 ? Letters(one.Text) : [];
                        foreach (var link in links) if (link.Goal != WordFile.Goal.Own) text.Append(CultureInfo.InvariantCulture, $"\0link {letters[link.From]} {letters[link.To]} {link.Target}");
                    }
                    text.Append('\n');
                }
                var whole = text.ToString().Trim('\n', ' ');
                if (!known.TryGetValue(whole, out var number)) known.Add(whole, number = known.Count);
                says.Add(part.Key, number);
            }
            return says;
        }

        // For every place at which a cell with something in it begins, which one it is in its table. Cells in which nothing stands may be divided in any way, unless there is only one place, as that of a cross. Then it counts where in the table that is, and for words on the right or in the middle that side.
        static Dictionary<(int, long), int> Columns(WordFile file, IEnumerable<WordParagraph> part)
        {
            var made = new Dictionary<(int, long), int>();
            foreach (var table in part.Where(one => IsFull(one) && one.Cell is not null).Select(one => (one.Cell!.Value.Table, Spot: file.Spots[one.Number - 1])).Where(one => one.Spot.Seat is not null).GroupBy(one => one.Table, one => one.Spot))
            {
                var (count, last, all) = (0, long.MinValue, table.DistinctBy(spot => spot.Seat!.Left).OrderBy(spot => spot.Seat!.Left).ToArray());
                foreach (var seat in all.Select(spot => spot.Seat!))
                {
                    if (last != long.MinValue && seat.Left > last + WordFile.Columns.Hair) count++;
                    made.Add((table.Key, seat.Left), count);
                    last = seat.Left;
                }
                if (count == 0)
                    foreach (var (seat, side) in all.Select(spot => (spot.Seat!, file.Counting.SideOf(spot.Element))))
                        made[(table.Key, seat.Left)] = -1 - (int)Math.Clamp(((side switch { Align.Right => seat.Right, Align.Centre => (seat.Left + seat.Right) / 2, _ => seat.Left }) + WordFile.Columns.Hair) / (2 * WordFile.Columns.Hair), 0, int.MaxValue - 1);
            }
            return made;
        }
    }

    /// <summary>Looks at what is no word, in the paragraphs as they are when the changes are made: whoever hears that two files say the same relies on it.</summary>
    private void Look(IEnumerable<WordParagraph> others, Dictionary<int, WordParagraph> was)
    {
        var cells = new List<(WordFile.Seat Old, WordFile.Seat New, WordParagraph One, Align Here, Align There)>();
        HashSet<int>? kept = null, left = null;
        foreach (var now in others)
        {
            ct.ThrowIfCancellationRequested();
            var isOld = was.TryGetValue(now.Number, out var old);
            var isMade = _comes.TryGetValue(now.Number, out var come) && Plain(come.Text) == Plain(now.Text);
            if (!isMade && (!isOld || now.Text.Length == 0)) continue; // that an empty one is not there has been told
            // Where the changes could not be made, there is only what stood there before.
            var (file, its) = isMade ? (_made ?? before, come!) : (before, old!);
            if ((now.Text.Length > 0 || now.HasMore) && file.Spots[its.Number - 1].Seat is { } mine && after.Spots[now.Number - 1].Seat is { } that)
                cells.Add((mine, that, now, file.Counting.SideOf(file.Spots[its.Number - 1].Element), after.Counting.SideOf(after.Spots[now.Number - 1].Element)));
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
            Count(one.Links, other.Links, runs);
            // A place in the file is the paragraph in which it is, whatever that says, as long as both files have it.
            var (pairs, known) = isMade ? (_comes, kept ??= [.. _comes.Values.Select(one => one.Number)]) : (was, left ??= [.. was.Values.Select(one => one.Number)]);
            var ours = one.Links.ConvertAll(link => (Goal: link.Number > 0 && known.Contains(link.Number) ? ("", false, link.Number) : (link.Target, link.Goal == WordFile.Goal.Outside, 0), link.Target, link.From, link.To));
            var those = other.Links.ConvertAll(link => (Goal: link.Number > 0 && pairs.TryGetValue(link.Number, out var its) ? ("", false, its.Number) : (link.Target, link.Goal == WordFile.Goal.Outside, 0), link.Target, link.From, link.To));
            var (only, newer) = (ours.ExceptBy(those.Select(link => link.Goal), link => link.Goal).ToArray(), those.ExceptBy(ours.Select(link => link.Goal), link => link.Goal).ToArray());
            if (only.Length > 0 && newer.Length > 0)
                Note(only[0].Target == newer[0].Target && !only[0].Goal.Item2 && !newer[0].Goal.Item2 ? $"A link in {name} leads to another place in the other file, which says the same: '{Short(only[0].Target)}'."
                    : $"A link in {name} leads to {Where(only[0], newer[0].Target)}, and in the other file to {Where(newer[0], only[0].Target)}.");
            else if (only.Length > 0) Note($"A link in {name} leads to {Where(only[0])}, and the other file has none there.");
            else if (newer.Length > 0) Note($"In the other file, a link in {name} leads to {Where(newer[0])}, and here there is none.");
            else
            {
                // Where the words are the same, the same ones have to be the link.
                var (here, there) = (ours.ConvertAll(link => (link.Goal, letters[link.From], letters[link.To])), those.ConvertAll(link => (link.Goal, theirs[link.From], theirs[link.To])));
                var moved = isSame ? there.Except(here).Concat(here.Except(there)).Select(link => link.Goal).FirstOrDefault() : ours.Select(link => link.Goal).SequenceEqual(those.Select(link => link.Goal)) ? default : those[0].Goal;
                if (moved != default) Note($"In the other file, something else in {name} is the link to {Where(those.First(link => link.Goal == moved))}.");
            }

            // What is cut off at its end is shown from where it differs from the other one.
            static string Where(((string, bool IsOutside, int) Goal, string Target, int, int) link, string? other = null)
            {
                var text = link.Target;
                if (text != other && other is not null && Short(text) == Short(other))
                {
                    var start = Math.Max(0, text.AsSpan().CommonPrefixLength(other) - 20);
                    text = "…" + text[(start < text.Length && char.IsLowSurrogate(text[start]) ? start + 1 : start)..];
                }
                return (link.Goal.IsOutside ? "" : "the place ") + $"'{Short(text)}'";
            }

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
                if (its.Text == now.Text) return at == there;
                foreach (var (same, from, to, start, end) in runs)
                    if (at >= from && at <= to && there >= start && there <= end && (!same || letters[at] - letters[from] == theirs[there] - theirs[start])) return true;
                return runs.Count == 0;
            }
        }

        if (Aside(cells) is { } aside) Note($"Some cells stand under other columns in the other file, such as the one {(aside.Text.Length > 0 ? $"that says '{Short(aside.Text)}'" : $"of {(was.TryGetValue(aside.Number, out var at) ? $"paragraph {at.Number}" : "a new paragraph")} with something in it that is no text")}.");
    }

    // For every place, how many letters stand before it that people see.
    private static int[] Letters(string text)
    {
        var made = new int[text.Length + 1];
        for (var i = 0; i < text.Length; i++) made[i + 1] = made[i] + (char.IsWhiteSpace(text[i]) && text[i] is not ('\t' or '\n') || text[i] == '\u00AD' ? 0 : 1);
        return made;
    }

    /// <summary>Takes the links away that Word has made itself, as in a list of contents, where only one of the files has some, or one of them does not say where it leads.</summary>
    private static void Count(List<(string Target, WordFile.Goal Goal, int From, int To, int Number)> ours, List<(string Target, WordFile.Goal Goal, int From, int To, int Number)> theirs, List<(bool Same, int From, int To, int Start, int End)> runs)
    {
        if (!ours.Exists(IsOwn) && !theirs.Exists(IsOwn)) return;
        // Where the links stand in the newer text. What is as long as nothing, such as one of only a sign, stands on both sides of its place.
        (int From, int To)[] here = [.. ours.Select(link => Wide(There(link.From, false), link.From == link.To ? There(link.From, false) : There(link.To, true)))], there = [.. theirs.Select(link => Wide(link.From, link.To))];
        var (gone, come) = (Alone(ours, here, theirs, there), Alone(theirs, there, ours, here));
        var (isLeft, isNew) = (gone.Contains(Side.None), come.Contains(Side.None));
        var (i, j) = (0, 0);
        ours.RemoveAll(link => gone[i++] is var side && IsOwn(link) && (side == Side.Silent || side == Side.None && !isNew));
        theirs.RemoveAll(link => come[j++] is var side && IsOwn(link) && (side == Side.Silent || side == Side.None && !isLeft));

        static bool IsOwn((string Target, WordFile.Goal Goal, int From, int To, int Number) link) => link.Goal == WordFile.Goal.Own;

        static (int, int) Wide(int from, int to) => from == to ? (2 * from - 1, 2 * from + 1) : (2 * from, 2 * to);

        int There(int at, bool isEnd)
        {
            var (low, high) = (0, runs.Count - 1); // the last one that begins before this place, or at it
            while (low < high)
            {
                var half = (low + high + 1) / 2;
                if (isEnd ? runs[half].From < at : runs[half].From <= at) low = half;
                else high = half - 1;
            }
            if (runs.Count == 0) return 0;
            var (same, from, _, start, end) = runs[low];
            return same ? Math.Min(end, start + at - from) : isEnd ? end : start;
        }

        static Side[] Alone(List<(string Target, WordFile.Goal Goal, int From, int To, int Number)> links, (int From, int To)[] at, List<(string Target, WordFile.Goal Goal, int From, int To, int Number)> others, (int From, int To)[] places)
        {
            var (all, own, lost) = (new Ranges(places), new Ranges(places.Where((_, i) => IsOwn(others[i]))), new Ranges(places.Where((_, i) => IsOwn(others[i]) && others[i].Target.Length == 0)));
            return [.. links.Select((link, i) => !all.Meet(at[i]) ? IsOwn(link) && link.Target.Length == 0 ? Side.Silent : Side.None : IsOwn(link) && (link.Target.Length == 0 ? own : lost).Meet(at[i]) ? Side.Silent : Side.Both)];
        }
    }

    /// <summary>Whether the other file has a link on the same words: none, one that counts, or one of two that do not say where they lead.</summary>
    private enum Side
    {
        None,
        Both,
        Silent,
    }

    /// <summary>Pieces of a text, of which is known at once whether one of them meets another.</summary>
    private sealed class Ranges(IEnumerable<(int From, int To)> all)
    {
        private readonly int[] _from = [.. all.Select(one => one.From).Order()], _to = [.. all.Select(one => one.To).Order()];

        public bool Meet((int From, int To) one) => Before(_from, one.To) > Before(_to, one.From + 1);

        /// <summary>How many are less than this.</summary>
        private static int Before(int[] all, int than)
        {
            var (low, high) = (0, all.Length);
            while (low < high)
            {
                var half = (low + high) / 2;
                if (all[half] < than) low = half + 1;
                else high = half;
            }
            return low;
        }
    }

    /// <summary>The first cell with something in it that stands under another column. At the same place of the same grid none does. Of the others each has to be in the same order among all cells of its table, and in the same grid also on the same side of those that have not moved and, if it went far, over and under the same others as before. Of words that do not begin where their cell does, its other side counts as well.</summary>
    private static WordParagraph? Aside(List<(WordFile.Seat Old, WordFile.Seat New, WordParagraph One, Align Here, Align There)> cells)
    {
        WordParagraph? first = null;
        foreach (var table in cells.GroupBy(cell => (cell.Old.Columns, cell.New.Columns)))
        {
            var (isSame, known) = (table.Key.Item1.HasGridOf(table.Key.Item2), new SortedDictionary<int, (int Least, int Most)>()); // for a column here, between which ones there its cells stand
            var (spans, done) = ((List<(long From, long To, long Start, long End, int First)>?)null, new Dictionary<(long, long, long, long), bool>());
            foreach (var cell in table) if (IsStill(cell.Old, cell.New, IsAtStart(cell.Here, cell.There))) Know(At(cell.Old), At(cell.New));
            foreach (var (old, now, one, side, other) in table)
            {
                // What goes from the one side of a wide cell to the other stands over and under something else.
                var (isAtStart, isTurned) = (IsAtStart(side, other), (side, other) is (Align.Left, Align.Right) or (Align.Right, Align.Left) && !HasSame(Edge(old, side), Edge(now, other)));
                if (!isTurned && IsStill(old, now, isAtStart)) continue;
                var (here, there) = (At(old), At(now));
                if (!isTurned && here == there && (isSame || isAtStart || Last(old) == Last(now) && !((side, other) is (Align.Centre, Align.Centre) && IsUnderAnother(old, now, one))) && (!isSame || (IsNear(old.Left, now.Left) && (isAtStart || IsNear(old.Right, now.Right)) || HasSame(old, now)) && known.All(its => its.Key == here ? its.Value == (there, there) : its.Key < here ? its.Value.Most < there : its.Value.Least > there))) Know(here, there);
                else
                {
                    if (first is null || one.Number < first.Number) first = one;
                    break;
                }
            }

            bool IsStill(WordFile.Seat old, WordFile.Seat now, bool isAtStart) => isSame && old.Grid == now.Grid && (isAtStart || IsNear(old.Right, now.Right));

            bool HasSame(WordFile.Seat old, WordFile.Seat now)
            {
                if (Spans().Count > 500) return false; // no table that somebody reads has so many
                if (!done.TryGetValue((old.Left, old.Right, now.Left, now.Right), out var has))
                    done.Add((old.Left, old.Right, now.Left, now.Right), has = Spans().TrueForAll(other => Meet(old, other.From, other.To) == Meet(now, other.Start, other.End)));
                return has;
            }

            // In a cell over several columns, an amount or a cross in the middle stands under one of the words above, and a longer word right under the middle of another cell. A line over the whole table belongs to none of them.
            bool IsUnderAnother(WordFile.Seat old, WordFile.Seat now, WordParagraph one)
            {
                var (from, to, isMark) = ((old.Left + old.Right) / 2, (now.Left + now.Right) / 2, one.Text.Any(char.IsDigit) || one.Text.AsSpan().Trim().Length <= 3);
                return Spans().Exists(other => Math.Min(other.From - old.Left, old.Right - other.To) < -WordFile.Columns.Hair)
                    && Spans().Exists(other => IsUnder(other.From, other.To, other.First, from) && !IsUnder(other.Start, other.End, other.First, to))
                    && Spans().Exists(other => !IsUnder(other.From, other.To, other.First, from) && IsUnder(other.Start, other.End, other.First, to));

                bool IsUnder(long left, long right, int first, long place) => isMark ? first < one.Number && place > left && place < right : IsNear((left + right) / 2, place);
            }

            // The places of the cells, each with the first paragraph that stands there.
            List<(long From, long To, long Start, long End, int First)> Spans() => spans ??= [.. table.GroupBy(cell => (cell.Old.Left, cell.Old.Right, cell.New.Left, cell.New.Right), (at, all) => (at.Item1, at.Item2, at.Item3, at.Item4, all.Min(cell => cell.One.Number))).Take(501)];

            void Know(int here, int there) => known[here] = known.TryGetValue(here, out var all) ? (Math.Min(all.Least, there), Math.Max(all.Most, there)) : (there, there);
        }
        return first;

        static int At(WordFile.Seat seat) => seat.Columns.At(seat.Left);

        static int Last(WordFile.Seat seat) => seat.Columns.At(Math.Max(seat.Left, seat.Right - WordFile.Columns.Hair - 1));

        static bool IsAtStart(Align here, Align there) => (here, there) is (Align.Left, Align.Left);

        static WordFile.Seat Edge(WordFile.Seat seat, Align side) => side == Align.Left ? seat with { Right = Math.Min(seat.Right, seat.Left + 2 * WordFile.Columns.Hair) } : seat with { Left = Math.Max(seat.Left, seat.Right - 2 * WordFile.Columns.Hair) };

        static bool IsNear(long one, long other) => Math.Abs(one - other) <= 2 * WordFile.Columns.Hair;

        static bool Meet(WordFile.Seat seat, long from, long to) => Math.Min(seat.Right, to) - Math.Max(seat.Left, from) > WordFile.Columns.Hair;
    }

    private static string Veiled(string text, bool[] veils) => Plain(string.Concat(text.Where((_, at) => veils[at])));

    /// <summary>Some programs write the address of a server alone with a stroke at its end, and others without.</summary>
    private static string Even(string address) => address.EndsWith('/') && address.IndexOf("://", StringComparison.Ordinal) is > 0 and var at && address.AsSpan(at + 3).IndexOfAny('/', '?', '#') == address.Length - at - 4 ? address[..^1] : address;

    private static bool HasLink(WordFile file, WordParagraph one) => (one.Text.Length > 0 || one.HasMore) && Parts(file, one).Exists(part => file.Spots[part.Number - 1].HasLink);

    private static string Bare(string text, bool[] veils) => Plain(string.Concat(text.Where((_, at) => !veils[at])));

    /// <summary>What a formula says and how it is built, however it is divided into pieces. Words have their length before them, so that they never look like the signs around them.</summary>
    private static string Formula(XElement formula)
    {
        var (made, words) = (new StringBuilder(), new StringBuilder());
        Inside(formula);
        Close();
        return made.ToString();

        void Inside(XElement parent)
        {
            var says = parent.Elements().FirstOrDefault(one => one.Name.LocalName == parent.Name.LocalName + "Pr");
            foreach (var one in says?.Elements() ?? [])
                if ((one.Name.LocalName, Value(one)) is ("chr" or "begChr" or "sepChr" or "endChr" or "type" or "pos", var value) && value != Usual(parent.Name.LocalName, one.Name.LocalName)) made.Append(CultureInfo.InvariantCulture, $"{one.Name.LocalName}={value?.Length}:{value} ");
                else if (one.Name.LocalName is "show" or "hideTop" or "hideBot" or "hideLeft" or "hideRight" or "strikeH" or "strikeV" or "strikeBLTR" or "strikeTLBR" && Value(one) is not ("0" or "off" or "false")) made.Append(one.Name.LocalName).Append(' ');
            foreach (var one in parent.Elements())
                switch (one.Name.LocalName)
                {
                    case "r":
                        foreach (var text in one.Elements()) if (text.Name.LocalName == "t") words.Append(text.Value);
                        break;
                    case "ins" or "moveTo":
                        Inside(one);
                        break;
                    case "del" or "moveFrom":
                        break;
                    // Of these Word shows only those that are not hidden and say something.
                    case "deg" or "sub" or "sup" when one.Value.Length == 0 || says?.Elements().FirstOrDefault(its => its.Name.LocalName == one.Name.LocalName + "Hide") is { } hides && Value(hides) is not ("0" or "off" or "false"):
                        break;
                    case var name when !name.EndsWith("Pr", StringComparison.Ordinal):
                        Close();
                        made.Append(name).Append('(');
                        Inside(one);
                        Close();
                        made.Append(')');
                        break;
                }
        }

        static string? Value(XElement one) => (string?)one.Attribute(one.Name.Namespace + "val");

        // What it is when nobody says so (ISO/IEC 29500-1, 22.1.2).
        static string? Usual(string of, string what) => (of, what) switch
        {
            (_, "type") => "bar",
            (_, "pos") => "bot",
            (_, "begChr") => "(",
            (_, "sepChr") => "|",
            (_, "endChr") => ")",
            ("nary", _) => "\u222B",
            ("acc", _) => "\u0302",
            ("groupChr", _) => "\u23DF",
            _ => null,
        };

        void Close()
        {
            if (words.Length > 0) made.Append(words.Length).Append(':').Append(words);
            words.Clear();
        }
    }

    /// <summary>What of a paragraph is hidden, what stands in it besides words, with its place, and where its links lead.</summary>
    private (bool[] Veils, List<(string Name, int At)> Things, List<(string Target, WordFile.Goal Goal, int From, int To, int Number)> Links) Seen(WordFile file, WordParagraph all, bool isOld)
    {
        var (veils, things, links, start) = (new bool[all.Text.Length], new List<(string, int)>(), new List<(string Target, WordFile.Goal Goal, int From, int To, int Number)>(), 0);
        foreach (var one in Parts(file, all))
        {
            var spot = file.Spots[one.Number - 1];
            var look = spot.Element.Element(spot.Element.Name.Namespace + "pPr");
            var phrase = new Phrase(spot.Element, spot.Open);
            // One link may be several, because something else is in it.
            foreach (var (target, goal, from, to, number) in file.Links(spot.Part, phrase))
            {
                var place = number > 0 ? file.Ends[number - 1] : 0;
                var its = goal == WordFile.Goal.Outside ? Even(target) : Spaces().Replace(Plain(target), " ");
                if (links.Count > 0 && links[^1] is var last && last.Target == its && last.Goal == goal && last.Number == place && (start + from <= last.To || string.IsNullOrWhiteSpace(all.Text[last.To..(start + from)]))) links[^1] = last with { To = Math.Max(last.To, start + to) };
                else links.Add((its, goal, start + from, start + to, place));
            }
            foreach (var piece in phrase.Pieces)
            {
                if (one.Hidden is not null && piece.From < piece.To && (one.Hidden.Length == one.Text.Length || file.Counting.IsHidden(piece.Run, look))) veils.AsSpan(start + piece.From, piece.To - piece.From).Fill(true);
                if (piece.Kind == Bit.Thing && piece.Node.Name.LocalName != "br") // where a page ends is a matter of looks
                    things.Add(((file.Counting.IsHidden(piece.Run, look) ? "hidden " : "") + piece.Node.Name.LocalName switch
                    {
                        "sym" => $"{(string?)piece.Node.Attribute(piece.Node.Name.Namespace + "font")} {((string?)piece.Node.Attribute(piece.Node.Name.Namespace + "char"))?.ToUpperInvariant()}",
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
