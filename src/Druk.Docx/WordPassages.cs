using System.Text;
using System.Text.RegularExpressions;

namespace Druk.Docx;

/// <summary>Cuts the text of a Word file into passages.</summary>
internal sealed partial class WordText
{
    // How good a place it is to begin a passage; less is better. Headings are 1 to 9, and a number in a list is 20 and its level.
    private const int ClauseRank = 10, NumberRank = 20, PlainRank = 30, RowRank = 40;

    private const int MostOfHeading = 150;

    /// <summary>Where a block of the text begins.</summary>
    /// <param name="At">Its place in the text.</param>
    /// <param name="Paragraph">The first of its paragraphs, from 0.</param>
    /// <param name="Rank">How good a place it is to begin a passage.</param>
    /// <param name="Notes">How many notes had been referred to before it.</param>
    /// <param name="Table">Which table it is a row of, or -1.</param>
    /// <param name="Heading">What it says, if it stands over others.</param>
    private readonly record struct Mark(int At, int Paragraph, int Rank, int Notes, int Table, string? Heading = null)
    {
        /// <summary>The first and the last of its paragraphs of which a word is in the text.</summary>
        public (int First, int Last) From { get; init; }

        /// <summary>The box of text in which it stands, or 0.</summary>
        public int Box { get; init; }

        /// <summary>Of a row: where the text of each cell begins and ends.</summary>
        public List<(int From, int To)>? Cells { get; init; }

        /// <summary>Of several paragraphs that are one: where the words of each begin and end.</summary>
        public List<(int Paragraph, int From, int To)>? Joints { get; init; }

        /// <summary>Whether it stands over others: a heading, a clause, or the name of one in a line of its own.</summary>
        public bool IsOver => Rank < NumberRank || Rank == RowRank && Table < 0;
    }

    private const int Least = 40; // characters for which it is worth beginning a cell

    private readonly List<int> _noteStarts = []; // and where the last one ends
    private readonly List<string> _heads = []; // the first row of every table
    private List<Mark>? _marks;
    private HashSet<int>? _cuts; // the paragraphs with which a passage begins
    private Mark _mark;
    private bool _isBody, _isTitle;
    private int _bodyEnd, _box;
    private (int First, int Last) _source, _rowSource; // of what has just been written

    /// <summary>The text in passages of at most so many characters.</summary>
    public static List<WordPassage> Cut(WordFile file, int most, WordTextOptions options, CancellationToken ct)
    {
        // Once to see where it can be cut, and once more so that each passage begins as if nothing stood before it: a list in the middle of which it begins is one of its own there.
        var first = new WordText(file, options, ct) { _marks = [] };
        _ = first.Write();
        if (first._marks.Count == 0) return [];
        var cuts = new HashSet<int>();
        for (var at = 0; at < first._marks.Count; at = first.Next(at, most)) cuts.Add(first._marks[at].Paragraph);
        return new WordText(file, options, ct) { _marks = [], _cuts = cuts }.Passages(most);
    }

    private List<WordPassage> Passages(int most)
    {
        var all = Write();
        // What stands over the words: the headings of the text, and behind them those of the box in which the words stand.
        var (made, above, marks, line) = (new List<WordPassage>(), new List<Mark>(), _marks!, _isMarkdown ? "\n\n" : "\n");
        var names = _notes.Index().ToDictionary(one => one.Item.Name, one => one.Index, StringComparer.Ordinal);
        for (int first = 0, next; first < marks.Count; first = next)
        {
            _ct.ThrowIfCancellationRequested();
            for (next = first + 1; next < marks.Count && !_cuts!.Contains(marks[next].Paragraph);) next++;
            // The first row of a table says nothing alone, and the next passage begins with it anyway.
            if (next == first + 1 && next < marks.Count && marks[first] is { Table: >= 0, Rank: not RowRank } && marks[next] is { Rank: RowRank } row && row.Notes == marks[first].Notes && HeadOf(row, most).Length > _heads[row.Table].Length) continue;
            var (begun, end, stop, seen) = (marks[first], next < marks.Count ? marks[next].At : _bodyEnd, next, first); // seen: of which marks it is known what stands over the words
            var (from, to, over) = (begun.At, begun.At, Over(begun.At));
            var due = Enumerable.Range(begun.Notes, (next < marks.Count ? marks[next].Notes : _notes.Count) - begun.Notes).ToHashSet();
            var (words, head) = (all.AsMemory(from, end - from).TrimEnd(" \n"), HeadOf(begun, most));
            // A row for which there is no room, perhaps with the heading over its table.
            List<(int At, int End, int Length)> Notes(ReadOnlyMemory<char> its) => [.. Called(its.Span).Where(one => due.Contains(one.Note)).Select(one => (one.At, one.End, NoteOf(one.Note).Length + line.Length))];
            var mine = Notes(words);
            // Where the words stand that refer to a note: one that is a passage of its own has the numbers of their paragraph and of no other.
            var calls = new Dictionary<int, (int From, int To)>();
            foreach (var one in Called(words.Span)) calls.TryAdd(one.Note, (begun.At + one.At, begun.At + one.End));
            var parts = marks[next - 1].Table >= 0 && (next == first + 1 || begun.Rank != RowRank) && (begun.Rank == RowRank ? head.Length + HeadNotes(begun, most) : 0) + words.Length + mine.Sum(one => one.Length <= most / 2 ? one.Length : 0) > most ? Rows(marks[next - 1], all, from, end, most, Notes) : null;
            var text = new StringBuilder(parts is null && begun.Rank == RowRank ? head : "");
            var isNext = false;
            foreach (var (part, begin, behind) in parts ?? Pieces(words, most, text.Length, mine))
            {
                if (isNext) Add();
                (from, to, isNext) = (begun.At + begin, begun.At + behind, true);
                over = Over(from);
                text.Append(part);
                // The notes it refers to, and those for which there is no room behind it.
                var late = new List<int>();
                var (here, free) = (new List<int>(), most - text.Length);
                foreach (var (_, _, note) in Called(part).OrderBy(one => NoteOf(one.Note).Length)) // a long one must not take the room that is kept for the others
                    if (!due.Remove(note)) continue;
                    else if (free < line.Length + NoteOf(note).Length) late.Add(note);
                    else
                    {
                        here.Add(note);
                        free -= line.Length + NoteOf(note).Length;
                    }
                // Those of a first row that stands there once more, as long as there is room.
                if (head.Length > 0)
                    foreach (var (_, _, note) in Called(text.ToString()))
                        if (!here.Contains(note) && !late.Contains(note) && NoteOf(note).Length <= most / 2 && free >= line.Length + NoteOf(note).Length)
                        {
                            here.Add(note);
                            free -= line.Length + NoteOf(note).Length;
                        }
                foreach (var note in here.Order()) text.Append(line).Append(NoteOf(note));
                foreach (var note in late.Order()) Say(note);
            }
            foreach (var note in due.Order()) Say(note);
            Add();
            Over(int.MaxValue);

            void Say(int note)
            {
                var (at, behind) = calls.GetValueOrDefault(note, (from, to));
                foreach (var (part, _, _) in Pieces(NoteOf(note), most, 0))
                {
                    if (text.Length + line.Length + part.Length > most) Add();
                    (from, to) = text.Length == 0 ? (at, behind) : (Math.Min(from, at), Math.Max(to, behind));
                    text.Append(text.Length > 0 ? line : "").Append(part);
                }
            }

            void Add()
            {
                var (low, high) = (int.MaxValue, 0);
                for (var i = At(from + 1); i <= At(to); i++)
                {
                    // Of paragraphs that are one, only those of which a word stands in this passage: whoever changes something there must not find the same words in another one.
                    var (least, last) = marks[i].From;
                    if (marks[i].Joints is { } joints && (First(joints, one => one.To > from), First(joints, one => one.From >= to)) is var (begins, ends) && begins < ends) (least, last) = (joints[begins].Paragraph, joints[ends - 1].Paragraph);
                    (low, high) = (Math.Min(low, least), Math.Max(high, last));
                }
                if (text.ToString() is var its && !string.IsNullOrWhiteSpace(its)) made.Add(new(its, low + 1, high + 1) { Above = over });
                text.Clear();
            }

            // The first one of which something is true that is true of all behind it.
            static int First(List<(int Paragraph, int From, int To)> all, Predicate<(int Paragraph, int From, int To)> isPast)
            {
                var (low, high) = (0, all.Count);
                while (low < high) if (isPast(all[(low + high) / 2])) high = (low + high) / 2; else low = (low + high) / 2 + 1;
                return low;
            }

            // The last one of its marks before a place.
            int At(int place)
            {
                var (low, high) = (first, stop - 1);
                while (low < high) if (marks[(low + high + 1) / 2].At < place) low = (low + high + 1) / 2; else high = (low + high + 1) / 2 - 1;
                return low;
            }

            // The headings over what begins at a place.
            IReadOnlyList<string> Over(int place)
            {
                for (; seen < stop && marks[seen].At < place; seen++)
                {
                    Leave(marks[seen]);
                    if (marks[seen] is { Rank: < NumberRank, Heading: not null }) above.Add(marks[seen]);
                }
                if (seen < stop && marks[seen].At == place) Leave(marks[seen]); // what it ends stands over it no longer
                return Fixed<string>.Of(above.ConvertAll(one => one.Heading!));
            }
        }
        // Comments about nothing in the text come behind it.
        foreach (var (part, _, _) in Pieces(all.AsMemory(_noteStarts[^1]).Trim(" \n"), most, 0)) made.Add(new(part, made is [.., var end] ? end.Last : 1, made is [.., var its] ? its.Last : 1));
        return made;

        void Leave(Mark next)
        {
            while (above.Count > 0 && above[^1].Box != 0 && above[^1].Box != next.Box) above.RemoveAt(above.Count - 1);
            if (next.Rank < NumberRank) while (above.Count > 0 && above[^1].Box == next.Box && above[^1].Rank >= next.Rank) above.RemoveAt(above.Count - 1);
        }

        ReadOnlyMemory<char> NoteOf(int note) => all.AsMemory(_noteStarts[note], _noteStarts[note + 1] - _noteStarts[note]).TrimEnd(" \n");

        // The marks of notes in a text. One that somebody has typed has a backslash before it.
        List<(int At, int End, int Note)> Called(ReadOnlySpan<char> text)
        {
            var found = new List<(int, int, int)>();
            for (var at = 0; at + 3 < text.Length; at++)
                if (text[at] == '\\') at++;
                else if (text[at] == '[' && text[at + 1] == '^' && text[(at + 2)..Math.Min(at + 40, text.Length)].IndexOf(']') is > 0 and var length && names.TryGetValue(text.Slice(at + 2, length).ToString(), out var note)) found.Add((at, at + length + 3, note));
            return found;
        }
    }

    /// <summary>A row that is longer than a passage, as several that have the same columns: what there was no room for goes on in the next one, under its column. Short cells at the beginning say what the row is about, so they stand in each.</summary>
    /// <param name="row">The row.</param>
    /// <param name="all">The whole text.</param>
    /// <param name="from">Where the passage begins, with a heading or with the row itself.</param>
    /// <param name="end">Where the row ends.</param>
    /// <param name="most">How many characters a passage may have.</param>
    /// <param name="notes">Where the marks of notes stand in a text that have not been said yet, and how much room each note takes.</param>
    private IEnumerable<(string Text, int From, int To)>? Rows(Mark row, string all, int from, int end, int most, Func<ReadOnlyMemory<char>, List<(int At, int End, int Length)>> notes)
    {
        if (row.Cells is not { Count: > 1 } its) return null;
        var (cells, lead, head) = (its.ConvertAll(one => all.AsMemory(one.From..one.To)), all[from..row.At], HeadOf(row, most));
        var (room, same) = (most - head.Length - (row.Rank == RowRank ? HeadNotes(row, most) : 0) - 3 * cells.Count - 1, 0);
        // Those of the first row say nothing about its others.
        for (var width = 0; row.Rank == RowRank && same < cells.Count - 1 && (width += cells[same].Length) <= room / 4;) same++;
        if (room - cells.Take(same).Sum(one => one.Length) < Least) same = 0;
        room -= cells.Take(same).Sum(one => one.Length);
        return room - lead.Length < Least ? null : Made();

        IEnumerable<(string, int, int)> Made()
        {
            var (now, left, begin) = (new string[cells.Count], room - lead.Length, 0);
            foreach (var cell in cells.Take(same)) Keep(notes(cell), Least);
            for (var column = same; column < now.Length; column++)
            {
                var its = notes(cells[column]);
                if (cells[column].Length + its.Sum(one => one.Length <= room / 2 ? one.Length : 0) > left && (cells[column].Length <= room && column > same || left < Math.Max(room / 4, Least))) yield return Whole();
                foreach (var (part, begins, ends) in Pieces(cells[column], room, room - left, its))
                {
                    if (now[column] is not null) yield return Whole();
                    now[column] = part;
                    left -= part.Length;
                    Keep(its.Where(one => one.At >= begins && one.At < ends), 0);
                }
            }
            yield return Whole();

            // Room for the notes, which stand behind the row.
            void Keep(IEnumerable<(int At, int End, int Length)> some, int least)
            {
                foreach (var one in some) if (left - one.Length >= least) left -= one.Length;
            }

            (string, int, int) Whole()
            {
                for (var column = 0; column < same; column++) now[column] = cells[column].ToString();
                var whole = (begin == 0 ? lead : "") + head + (_isMarkdown ? $"| {string.Join(" | ", now)} |" : string.Join(" | ", now).TrimEnd(' '));
                var its = (whole, begin, end - from);
                Array.Clear(now);
                (left, begin) = (room, row.At - from);
                return its;
            }
        }
    }

    /// <summary>Which block begins the next passage.</summary>
    private int Next(int first, int most)
    {
        var (marks, next) = (_marks!, first + 1);
        var room = most - (marks[first].Rank == RowRank ? HeadOf(marks[first], most).Length + HeadNotes(marks[first], most) : 0);
        while (next < marks.Count && Length(next + 1) <= room) next++;
        if (next >= marks.Count) return marks.Count;
        var best = next;
        for (var at = next - 1; at > first && (Length(at) >= most / 2 || marks[at].Rank < NumberRank && Length(at) >= most / 4); at--)
            if (marks[at].Rank < marks[best].Rank) best = at;
        // No heading stands at the end. One with nothing but a long text under it takes that along, which is cut in the middle then.
        var text = first;
        while (text < marks.Count && marks[text].IsOver) text++;
        if (text >= best) return Math.Min(text + 1, marks.Count);
        while (marks[best - 1].IsOver) best--;
        // Nor does the first row of a table, with the heading over it.
        if (best - 1 > first && marks[best] is { Rank: RowRank, Table: >= 0 } && marks[best - 1] is { Table: >= 0, Rank: not RowRank })
        {
            var before = best - 1;
            while (before > first && marks[before - 1].IsOver) before--;
            if (before > first) best = before;
        }
        return best;

        // Of all from the first one until this one, with their notes.
        int Length(int end)
        {
            var (to, notes) = end < marks.Count ? (marks[end].At, marks[end].Notes) : (_bodyEnd, _notes.Count);
            return to - marks[first].At + _noteStarts[notes] - _noteStarts[marks[first].Notes] + (notes > marks[first].Notes ? 2 : 0);
        }
    }

    /// <summary>What stands over the rows of a table that goes on: the first one, or if that is long, only the signs of one, without which Markdown would see no table.</summary>
    private string HeadOf(Mark row, int most)
    {
        if (row.Table < 0) return "";
        var head = _heads[row.Table];
        if (row.Rank == RowRank && head.Length < most / 2) return head + "\n"; // without it nobody knows what a number in the last column counts
        if (!_isMarkdown) return "";
        var rule = head[(head.LastIndexOf('\n') + 1)..].Trim();
        return rule.Length < most / 8 ? $"{rule.Replace("---", " ", StringComparison.Ordinal)}\n{rule}\n" : "";
    }

    private Dictionary<int, (int From, int To)>? _headNotes; // by table, which notes the row has that stands over the others

    /// <summary>How much room the notes of that first row take, which are said once more with it, such as that prices are without tax. Long ones have to do with what is left.</summary>
    private int HeadNotes(Mark row, int most)
    {
        if (_headNotes is null)
        {
            _headNotes = [];
            for (var i = 0; i < _marks!.Count; i++)
                if (_marks[i] is { Table: >= 0, Rank: not RowRank } top) _headNotes.TryAdd(top.Table, (top.Notes, i + 1 < _marks.Count ? _marks[i + 1].Notes : _notes.Count));
        }
        if (row.Table < 0 || _heads[row.Table].Length >= most / 2 || !_headNotes.TryGetValue(row.Table, out var its) || its.From == its.To) return 0;
        var length = _noteStarts[its.To] - _noteStarts[its.From] + 2 * (its.To - its.From);
        return length <= most / 3 ? length : 0;
    }

    private bool _isOver; // while the words of a heading are read for the passages under it

    /// <summary>What people read in paragraphs that are one, as in the text, but without marks of ours. Formulas and signs belong to it: a rate of 1½% is not one of 1%.</summary>
    private string Seen(List<int> own)
    {
        if (own.Count == 1 && _file.Paragraphs[own[0]] is { Hidden: null, HasMore: false } one && !(one.Raised ?? one.Text).AsSpan().ContainsAnyInRange('\uF020', '\uF0FF')) return _file.Spots[own[0]] is { IsCovered: false, IsGone: false } ? one.Raised ?? one.Text : "";
        _isOver = true;
        var text = Said(own, Start.Nothing, " ", false);
        _isOver = false;
        return text;
    }

    /// <summary>Remembers what the next block is.</summary>
    private void Meet(List<int> own, string label)
    {
        if (_cuts is not null && own.Exists(_cuts.Contains))
        {
            _items.Clear();
            _last = Sort.Nothing;
        }
        var (one, wasTitle) = (_file.Paragraphs[own[^1]], _isTitle);
        var says = Clean(Seen(own)).Replace('\n', ' ').Trim();
        _isTitle = false;
        _mark = new(0, own[0], PlainRank, _notes.Count, -1); // as of one in which all has been struck out
        if (says.Length + label.Length == 0) return;
        var whole = label.Length > 0 && says.Length > 0 ? $"{label} {says}" : label + says;
        var isShort = whole.Length <= MostOfHeading;
        var rank = one.Heading > 0 ? one.Heading : label.Length == 0 && one.Cell is null && isShort && Alone().IsMatch(whole) || whole[0] == '§' && (label.Length > 0 || IsClause(whole, isShort)) ? ClauseRank
            : whole[0] == '§' ? NumberRank
            : label.Length > 0 ? NumberRank + Math.Min(_file.Counting.KindOf(_file.Spots[own[^1]].Element).Level, 8) : Counted(says) > 0 ? NumberRank : PlainRank;
        // A clause often has its name in the next line: § 3, and under it Payment.
        if (wasTitle && rank == PlainRank && isShort && whole[^1] is not ('.' or ';' or ':' or ',') && _marks is [.., { Heading: { } heading } title])
        {
            _marks[^1] = title with { Heading = $"{heading} {whole}" };
            rank = RowRank; // so nothing is cut between them
        }
        _isTitle = rank == ClauseRank && Alone().IsMatch(whole);
        if (rank == ClauseRank && whole[0] == '§') _clause = NumberOf(whole, out _);
        _mark = new(0, own[0], rank, _notes.Count, -1, rank < NumberRank && isShort ? whole : null);
    }

    private int _clause; // the number of the last one that began with §

    // Whether a clause begins with what somebody has typed. A whole sentence may only speak of one: § 2 of this agreement applies.
    private bool IsClause(string whole, bool isShort)
    {
        var number = NumberOf(whole, out var rest);
        if (isShort && (rest.Length == 0 || whole[^1] is not ('.' or ';' or ':' or ','))) return true;
        if (rest.Length > 0 && (char.IsLower(rest[0]) || IsOfAnother(rest))) return false;
        return number == 1 || number == _clause + 1 || isShort && rest.Count(' ') < (whole[^1] == ':' ? 6 : 3);
    }

    private static readonly string[] Verbs = ["ają", "eją", "ują", "uszą", "ogą", "ędą", "owinny"]; // wymagają, muszą, mogą, będą, powinny

    /// <summary>Whether a sentence goes on as one about a clause of something: § 1 Umowy nie ma zastosowania. But § 1 Umowy ramowe zawiera się na piśmie is about agreements, for the word is the same.</summary>
    private static bool IsOfAnother(ReadOnlySpan<char> rest)
    {
        var word = rest[..Letters(rest)];
        if (word is "Regulaminu" or "Kodeksu" or "Statutu" or "Załącznika" or "Aneksu" or "Konstytucji" or "Ordynacji" or "Niniejszej" or "Niniejszego" or "Abs" or "Satz" or "BGB" or "HGB" or "ZPO" or "StGB" or "UStG" or "EStG") return true;
        if (word is not ("Umowy" or "Ustawy" or "Uchwały" or "Porozumienia" or "Rozporządzenia")) return false;
        rest = rest[word.Length..];
        // About several ones when a word in the plural comes next, or when the sentence says what several ones do: Umowy najmu wymagają formy pisemnej. In § 5 Umowy Strony zmieniają it is others who do it.
        var wasNot = false;
        for (var at = 0; at < 10; at++)
        {
            rest = rest.TrimStart(" \u00A0");
            var next = rest[..Letters(rest)];
            if (next.Length == 0 || next is "Strony" or "Strona") return true;
            if (next is "są" || Plural(next)) return false;
            if (at == 0 && next is not "nie" && (next.EndsWith('ą') || next.EndsWith('e') && !next.EndsWith("je", StringComparison.Ordinal))) return false;
            if (wasNot && next.EndsWith('ą')) return false; // Umowy nie tracą ważności, but: § 5 Umowy nie może
            wasNot = at == 0 && next is "nie";
            rest = rest[next.Length..];
            if (next is "zawiera" or "sporządza" or "zawrzeć" && rest.StartsWith(" się ", StringComparison.Ordinal)) return false;
        }
        return true;

        static bool Plural(ReadOnlySpan<char> verb)
        {
            foreach (var end in Verbs) if (verb.EndsWith(end, StringComparison.Ordinal)) return true;
            return false;
        }

        static int Letters(ReadOnlySpan<char> text)
        {
            var end = 0;
            while (end < text.Length && char.IsLetter(text[end])) end++;
            return end;
        }
    }

    private static int NumberOf(string whole, out ReadOnlySpan<char> rest)
    {
        var said = whole.AsSpan(1).TrimStart(" \u00A0");
        var length = said.IndexOfAnyExceptInRange('0', '9') is >= 0 and var end ? end : said.Length;
        rest = said[length..].TrimStart(".) \u00A0");
        return int.TryParse(said[..length], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : 0;
    }

    // One word and a number, such as Article 5, Rozdział IV or § 3.
    [GeneratedRegex(@"^(?:§|\p{L}+\.?)\s?(?:\d{1,4}\p{Ll}?|[IVXLC]{1,7})[¹²³⁴-⁹⁰]*\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex Alone();

    /// <summary>A text in parts of at most so many characters, which end where a sentence or a word does. What goes on being struck out or new in the next part is marked there as well.</summary>
    /// <param name="text">The text.</param>
    /// <param name="most">How many characters a part may have.</param>
    /// <param name="used">How many of them the first one has already.</param>
    /// <param name="notes">Where the marks of notes stand in it, and how much room each note takes, which goes with the part that refers to it.</param>
    private IEnumerable<(string Text, int From, int To)> Pieces(ReadOnlyMemory<char> text, int most, int used, List<(int At, int End, int Length)>? notes = null)
    {
        var called = 0;
        var open = ""; // the marks that go on, the outermost first
        for (var from = 0; from < text.Length;)
        {
            var room = Room(from, most - used - open.Length);
            used = 0;
            if (text.Length - from <= room)
            {
                yield return (open + text[from..].ToString(), from, text.Length);
                yield break;
            }
            var (end, next, mark) = Place(text.Span, from, room - 15, open);
            var part = new StringBuilder(open).Append(text.Span[from..end]);
            for (var i = mark.Length - 3; i >= 0; i -= 3) part.Append(Closer(mark[i + 1]), 2).Append('}');
            yield return (part.ToString(), from, end);
            (from, open) = (next, mark);
        }

        // What is left for the words when the notes they refer to stand behind them. A long note stands alone.
        int Room(int from, int room)
        {
            if (notes is null) return room;
            while (called < notes.Count && notes[called].At < from) called++;
            if (text.Length - from <= room && text.Length - from + notes.Skip(called).Sum(one => one.Length <= room / 2 ? one.Length : 0) <= room) return room;
            var left = room;
            for (var i = called; i < notes.Count && notes[i].At < from + left; i++)
                if (notes[i].Length > room / 2) continue;
                else if (left - notes[i].Length >= Math.Max(notes[i].End - from + 15, room / 4)) left -= notes[i].Length; // and not so much that no words are left
                else if (notes[i].At - from >= room / 4) return Math.Min(left, notes[i].At - from);
            return left;
        }
    }

    // Whether a sentence ends before a space. After "art.", "ul." and "Ltd. 5" it goes on.
    private static bool IsEnd(ReadOnlySpan<char> text, int space, int next)
    {
        if (text[space - 1] is ';' or ':' or '?' or '!' or '|') return true;
        if (text[space - 1] != '.' || next < text.Length && (char.IsLower(text[next]) || char.IsAsciiDigit(text[next]))) return false;
        var at = space - 2;
        while (at >= 0 && space - at < 5 && char.IsLetter(text[at])) at--;
        return space - 2 - at is 0 or > 2;
    }

    private static char Closer(char opens) => Closes[Ends.IndexOf(opens, StringComparison.Ordinal)];

    // Where a part ends, where the next one begins, and the marks that go on there.
    private (int End, int Next, string Mark) Place(ReadOnlySpan<char> text, int from, int room, string open)
    {
        var (word, sentence, hard) = ((End: -1, Next: -1, Mark: ""), (End: -1, Next: -1, Mark: ""), (End: from + 1, Next: from + 1, Mark: open));
        for (var at = from; at < from + room;)
        {
            var (one, step) = (text[at], 1);
            if (one == '\\' && at + 1 < text.Length && text[at + 1] is > ' ' and < '\u007F' && !char.IsAsciiLetterOrDigit(text[at + 1])) step = 2;
            else if (one == '{' && (_hasChanges || _hasComments) && at + 2 < text.Length && text[at + 1] == text[at + 2] && Ends.Contains(text[at + 1], StringComparison.Ordinal) && open.Length < 15) (step, open) = (3, $"{open}{text.Slice(at, 3)}");
            else if (open.Length > 0 && at + 2 < text.Length && text[at + 2] == '}' && text[at + 1] == one && one == Closer(open[^1])) (step, open) = (3, open[..^3]);
            else if (char.IsHighSurrogate(one)) step = 2;
            else if (one is ' ' or '\n' && at > from)
            {
                // The signs for a new line in a paragraph go with it.
                var (end, next) = (at > from + 1 && one == '\n' && text[at - 1] == '\\' ? at - 1 : at, at);
                while (next < text.Length && text[next] is ' ' or '\n') next++;
                // The mark of a note belongs to what stands before it, also behind a space.
                if (next + 1 >= text.Length || text[next] != '[' || text[next + 1] != '^') word = (end, next, open);
                if (word.End == end && (one == '\n' || IsEnd(text, at, next))) sentence = word;
                step = next - at;
            }
            at += step;
            if (at <= from + room) hard = (at, at, open);
        }
        // Many spaces in a row, as in forms, are passed in one go, however little stands before them.
        while (hard.Next < text.Length && text[hard.Next] is ' ' or '\n') hard.Next++;
        var found = sentence.Next - from >= room / 2 ? sentence : word.Next - from >= room / 4 ? word : hard;
        return found.End > from ? found : (Math.Min(from + 1, text.Length), Math.Min(from + 1, text.Length), open);
    }
}
