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
        /// <summary>Whether it stands over others: a heading, a clause, or the name of one in a line of its own.</summary>
        public bool IsOver => Rank < NumberRank || Rank == RowRank && Table < 0;
    }

    private readonly List<int> _noteStarts = []; // and where the last one ends
    private readonly List<string> _heads = []; // the first row of every table
    private List<Mark>? _marks;
    private HashSet<int>? _cuts; // the paragraphs with which a passage begins
    private Mark _mark;
    private bool _isBody, _isTitle;
    private int _bodyEnd, _ends;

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
        var (made, above, marks, line) = (new List<WordPassage>(), new List<Mark>(), _marks!, _isMarkdown ? "\n\n" : "\n");
        for (int first = 0, next; first < marks.Count; first = next)
        {
            _ct.ThrowIfCancellationRequested();
            for (next = first + 1; next < marks.Count && !_cuts!.Contains(marks[next].Paragraph);) next++;
            var (begun, end) = (marks[first], next < marks.Count ? marks[next].At : _bodyEnd);
            if (begun.Rank < NumberRank) Leave(begun.Rank); // what its first block ends stands over it no longer
            var over = Fixed<string>.Of(above.ConvertAll(one => one.Heading!));
            var (from, note, notes) = (begun.At, begun.Notes, next < marks.Count ? marks[next].Notes : _notes.Count);
            var last = Math.Max(begun.Paragraph, (next < marks.Count ? marks[next].Paragraph : _ends) - 1);
            var text = new StringBuilder(begun.Rank == RowRank ? Head(_heads[begun.Table], most) : "");
            var isNext = false;
            // What its own headings say stands over the second part as well.
            for (var i = first; i < next; i++)
                if (marks[i].Rank < NumberRank)
                {
                    Leave(marks[i].Rank);
                    if (marks[i].Heading is not null) above.Add(marks[i]);
                }
            foreach (var part in Pieces(all.AsMemory(from, end - from).TrimEnd(" \n"), most, text.Length))
            {
                if (isNext) Add();
                text.Append(part);
                isNext = true;
            }
            // The notes it refers to, and if there is no room for them, they are passages of their own.
            for (; note < notes; note++)
                foreach (var part in Pieces(all.AsMemory(_noteStarts[note], _noteStarts[note + 1] - _noteStarts[note]).TrimEnd(" \n"), most, 0))
                {
                    if (text.Length + line.Length + part.Length > most) Add();
                    text.Append(text.Length > 0 ? line : "").Append(part);
                }
            Add();

            void Add()
            {
                if (text.ToString() is var its && !string.IsNullOrWhiteSpace(its)) made.Add(new(its, begun.Paragraph + 1, last + 1) { Above = over });
                if (text.Length > 0) over = Fixed<string>.Of(above.ConvertAll(one => one.Heading!));
                text.Clear();
            }
        }
        // Comments about nothing in the text come behind it.
        foreach (var part in Pieces(all.AsMemory(_noteStarts[^1]).Trim(" \n"), most, 0)) made.Add(new(part, made is [.., var end] ? end.Last : 1, made is [.., var its] ? its.Last : 1));
        return made;

        void Leave(int rank)
        {
            while (above.Count > 0 && above[^1].Rank >= rank) above.RemoveAt(above.Count - 1);
        }
    }

    /// <summary>Which block begins the next passage.</summary>
    private int Next(int first, int most)
    {
        var (marks, next) = (_marks!, first + 1);
        var room = most - (marks[first].Rank == RowRank ? Head(_heads[marks[first].Table], most).Length : 0);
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
        return best;

        // Of all from the first one until this one, with their notes.
        int Length(int end)
        {
            var (to, notes) = end < marks.Count ? (marks[end].At, marks[end].Notes) : (_bodyEnd, _notes.Count);
            return to - marks[first].At + _noteStarts[notes] - _noteStarts[marks[first].Notes] + (notes > marks[first].Notes ? 2 : 0);
        }
    }

    /// <summary>What stands over the rows of a table that goes on: the first one, or if that is long, only the signs of one, without which Markdown would see no table.</summary>
    private string Head(string head, int most)
    {
        if (head.Length < most / 4) return head + "\n";
        if (!_isMarkdown) return "";
        var rule = head[(head.LastIndexOf('\n') + 1)..].Trim();
        return rule.Length < most / 8 ? $"{rule.Replace("---", " ", StringComparison.Ordinal)}\n{rule}\n" : "";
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
        var says = Clean(string.Join("", own.Select(its => _file.Paragraphs[its]).Select(its => its.Hidden is null ? its.Raised ?? its.Text : ""))).Replace('\n', ' ').Trim();
        _isTitle = false;
        _mark = new(0, own[0], PlainRank, _notes.Count, -1); // as of one in which all has been struck out
        if (says.Length + label.Length == 0) return;
        var whole = label.Length > 0 && says.Length > 0 ? $"{label} {says}" : label + says;
        var isShort = whole.Length <= MostOfHeading;
        var rank = one.Heading > 0 ? one.Heading : label.Length == 0 && one.Cell is null && isShort && Alone().IsMatch(whole) || whole[0] == '§' ? ClauseRank
            : label.Length > 0 ? NumberRank + Math.Min(_file.Counting.KindOf(_file.Spots[own[^1]].Element).Level, 8) : Counted(says) > 0 ? NumberRank : PlainRank;
        // A clause often has its name in the next line: § 3, and under it Payment.
        if (wasTitle && rank == PlainRank && isShort && whole[^1] is not ('.' or ';' or ':' or ',') && _marks is [.., { Heading: { } heading } title])
        {
            _marks[^1] = title with { Heading = $"{heading} {whole}" };
            rank = RowRank; // so nothing is cut between them
        }
        _isTitle = rank == ClauseRank && Alone().IsMatch(whole);
        _mark = new(0, own[0], rank, _notes.Count, -1, rank < NumberRank && isShort ? whole : null);
    }

    // One word and a number, such as Article 5, Rozdział IV or § 3.
    [GeneratedRegex(@"^(?:§|\p{L}+\.?)\s?(?:\d{1,4}\p{Ll}?|[IVXLC]{1,7})[¹²³⁴-⁹⁰]*\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex Alone();

    /// <summary>A text in parts of at most so many characters, which end where a sentence or a word does. What goes on being struck out or new in the next part is marked there as well.</summary>
    private IEnumerable<string> Pieces(ReadOnlyMemory<char> text, int most, int used)
    {
        var open = ""; // the marks that go on, the outermost first
        for (var from = 0; from < text.Length;)
        {
            var room = most - used - open.Length;
            used = 0;
            if (text.Length - from <= room)
            {
                yield return open + text[from..].ToString();
                yield break;
            }
            var (end, next, mark) = Place(text.Span, from, room - 15, open);
            var part = new StringBuilder(open).Append(text.Span[from..end]);
            for (var i = mark.Length - 3; i >= 0; i -= 3) part.Append(Closer(mark[i + 1]), 2).Append('}');
            yield return part.ToString();
            (from, open) = (next, mark);
        }
    }

    private static char Closer(char opens) => Closes[Ends.IndexOf(opens, StringComparison.Ordinal)];

    // Where a part ends, where the next one begins, and the marks that go on there.
    private (int End, int Next, string Mark) Place(ReadOnlySpan<char> text, int from, int room, string open)
    {
        var (word, sentence, hard) = ((End: -1, Next: -1, Mark: ""), (End: -1, Next: -1, Mark: ""), (End: from + 1, Next: from + 1, Mark: open));
        for (var at = from; at < from + room;)
        {
            var (one, step) = (text[at], 1);
            if (one == '\\' && at + 1 < text.Length && text[at + 1] != '\n') step = 2;
            else if (one == '{' && (_hasChanges || _hasComments) && at + 2 < text.Length && text[at + 1] == text[at + 2] && Ends.Contains(text[at + 1], StringComparison.Ordinal) && open.Length < 15) (step, open) = (3, $"{open}{text.Slice(at, 3)}");
            else if (open.Length > 0 && at + 2 < text.Length && text[at + 2] == '}' && text[at + 1] == one && one == Closer(open[^1])) (step, open) = (3, open[..^3]);
            else if (char.IsHighSurrogate(one)) step = 2;
            else if (one is ' ' or '\n' && at > from)
            {
                // The signs for a new line in a paragraph go with it.
                var (end, next) = (at > from + 1 && one == '\n' && text[at - 1] == '\\' ? at - 1 : at, at);
                while (next < text.Length && text[next] is ' ' or '\n') next++;
                word = (end, next, open);
                if (one == '\n' || text[at - 1] is '.' or ';' or ':' or '?' or '!' or '|') sentence = word;
                step = next - at;
            }
            at += step;
            if (at <= from + room) hard = (at, at, open);
        }
        var found = sentence.End - from >= room / 2 ? sentence : word.End - from >= room / 4 ? word : hard;
        return found.End > from ? found : (Math.Min(from + 1, text.Length), Math.Min(from + 1, text.Length), open);
    }
}
