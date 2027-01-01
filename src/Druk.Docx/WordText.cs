using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>Writes what a Word file says as one text.</summary>
internal sealed partial class WordText
{
    private const string Ends = "+-=>~", Closes = "+-=<~";

    /// <summary>What a text may begin.</summary>
    private enum Start
    {
        Nothing,
        Item, // of a list, whose sign or number stands there already
        Paragraph,
    }

    /// <summary>What stood there last, which tells whether a line has to be left empty.</summary>
    private enum Sort
    {
        Nothing,
        Text,
        Item,
        Row,
    }

    /// <summary>A piece of a paragraph, in the order of the file.</summary>
    /// <param name="Step">What it is made from.</param>
    /// <param name="Text">What it says, if that is not in the text of the paragraph.</param>
    /// <param name="IsOwn">Whether its signs are ours, and not those of the file.</param>
    /// <param name="IsNumber">Whether it may be a number that is none with the one before it.</param>
    private readonly record struct Part(Sight Step, string? Text, bool IsOwn, bool IsNumber)
    {
        public bool IsRemark => Step.Node.Name.LocalName is "commentRangeStart" or "commentRangeEnd" or "commentReference";
    }

    private readonly WordFile _file;
    private readonly bool _isMarkdown, _hasChanges, _hasComments;
    private readonly CancellationToken _ct;
    private readonly XNamespace _w;
    private readonly StringBuilder _to = new();
    private readonly XElement[][] _cells; // in which each paragraph stands, the outermost first
    private readonly Dictionary<(WordPlace Place, string Id), (int From, int To)> _bodies = [];
    private readonly Dictionary<(WordPlace Place, string Id), string> _names = [];
    private readonly List<(string Name, int From, int To)> _notes = []; // as somebody meets them who reads the text
    private readonly HashSet<string> _said = new(StringComparer.Ordinal); // comments
    private readonly List<(int Level, int Indent, string? Mark)> _items = []; // the lists that are open, where their text begins, and the number of the last one in them
    private int _footnotes, _endnotes, _own;
    private long _blanks; // cells that no file has, and that may be written still
    private Sort _last;
    private string _margin = "", _gap = "";
    private bool _isBegun;

    public WordText(WordFile file, WordTextOptions options, CancellationToken ct)
    {
        (_file, _ct, _w) = (file, ct, file.Document.Root.Name.Namespace);
        (_isMarkdown, _hasChanges, _hasComments) = (options.Markdown, options.Changes, options.Comments);
        _cells = new XElement[file.Spots.Count][];
        _blanks = 10_000 + 10L * _cells.Length;
        (WordPlace, string)? note = null;
        for (var i = 0; i < _cells.Length; i++)
        {
            var (spot, one) = (file.Spots[i], file.Paragraphs[i]);
            _cells[i] = one.Cell is null && one.Place != WordPlace.TextBox ? [] : [.. spot.Element.Ancestors(_w + "tc").Reverse()];
            if (one.Place is WordPlace.Footnote or WordPlace.Endnote && (string?)spot.Story.Attribute(_w + "id") is { } id) note = (one.Place, id);
            else if (one.Place != WordPlace.TextBox) note = null;
            if (note is { } its) _bodies[its] = (_bodies.TryGetValue(its, out var known) ? known.From : i, i + 1);
        }
    }

    public string Write()
    {
        var end = 0;
        while (end < _cells.Length && ReferenceEquals(_file.Spots[end].Part, _file.Document)) end++;
        _isBody = _marks is not null;
        Blocks(0, end, 0);
        (_isBody, _bodyEnd) = (false, _to.Length);
        for (var i = 0; i < _notes.Count; i++) // no note refers to another one, but nobody knows what a file holds
        {
            var (name, from, to) = _notes[i];
            _items.Clear();
            Begin(Sort.Text);
            _noteStarts.Add(_to.Length);
            _to.Append("[^").Append(name).Append("]: ");
            (_isBegun, _margin) = (true, _isMarkdown ? "    " : "");
            Blocks(from, to, 0);
            (_isBegun, _margin) = (false, "");
        }
        _noteStarts.Add(_to.Length);
        if (_hasComments)
            foreach (var (id, _) in _file.Remarks.OrderBy(one => one.Value.Time).ThenBy(one => one.Key, StringComparer.Ordinal)) // those that are about nothing in the text
                if (Remark(id) is { } remark)
                {
                    Begin(Sort.Text);
                    _to.Append(remark);
                }
        return _to.ToString();
    }

    /// <summary>Goes to where the next block begins.</summary>
    private void Begin(Sort sort, bool isClose = false)
    {
        if (_isBegun && !(_isMarkdown && sort == Sort.Row))
        {
            (_isBegun, _last) = (false, sort);
            return;
        }
        _isBegun = false;
        if (_to.Length > 0) _to.Append(_isMarkdown && !isClose ? "\n\n" : "\n").Append(_margin);
        _last = sort;
        if (_isBody) _marks!.Add(_mark with { At = _to.Length, From = _source, Box = _box });
    }

    private void Blocks(int from, int to, int level)
    {
        for (var at = from; at < to;)
            if (_cells[at].Length <= level) at = Paragraph(at, to, level);
            else
            {
                var (table, end) = (TableOf(at, level), at + 1);
                while (end < to && _cells[end].Length > level && TableOf(end, level) == table) end++;
                Table(at, end, level);
                at = end;
            }
    }

    private XElement RowOf(int at, int level) => _cells[at][level].Ancestors(_w + "tr").First();

    private XElement TableOf(int at, int level) => _cells[at][level].Ancestors(_w + "tbl").First();

    /// <summary>The paragraphs that are one when what is marked as deleted is gone, and the boxes that hang on them.</summary>
    /// <returns>The last one of them, and where the text goes on.</returns>
    private (List<int> Own, List<(int From, int To)> Boxes, int Next) Together(int at, int to)
    {
        var (own, boxes, next, story, depth) = (new List<int> { at }, new List<(int, int)>(), at + 1, _file.Spots[at].Story, _file.Spots[at].Depth);
        while (true)
        {
            // One after another, each with those that stand in it.
            while (next < to && _file.Spots[next].Depth > depth)
            {
                var (from, box) = (next, _file.Spots[next].Story);
                while (next < to && (_file.Spots[next].Depth > depth + 1 || _file.Spots[next].Story == box)) next++;
                boxes.Add((from, next));
            }
            if (_hasChanges || next >= to || !_file.Paragraphs[own[^1]].JoinsNext || _file.Spots[next].Story != story) return (own, boxes, next);
            own.Add(next++);
        }
    }

    private int Paragraph(int at, int to, int level)
    {
        _ct.ThrowIfCancellationRequested();
        var (own, boxes, next) = Together(at, to);
        var one = _file.Paragraphs[own[^1]]; // what remains of them is the end of the last one
        var label = Clean(one.Label ?? "").Trim();
        if (_isBody) Meet(own, label);
        if (!_isMarkdown)
        {
            var words = Said(own, Start.Nothing, "\n", false);
            if (label.Length > 0 || words.Length > 0)
            {
                Begin(Sort.Text);
                _to.Append(Guarded(label, Start.Nothing)).Append(label.Length > 0 && words.Length > 0 ? " " : "").Append(words);
                Joint();
            }
        }
        else if (one.Heading > 0)
        {
            var words = Said(own, Start.Nothing, " ", false);
            if (label.Length > 0 || words.Length > 0)
            {
                _items.Clear();
                Begin(Sort.Text);
                _to.Append('#', Math.Min(one.Heading, 6)).Append(' ').Append(Guarded(label, Start.Nothing)).Append(label.Length > 0 && words.Length > 0 ? " " : "").Append(words);
                Joint();
            }
        }
        else Item(own, label);
        foreach (var (from, end) in boxes)
        {
            (var outer, _box) = (_box, from + 1);
            Blocks(from, end, level);
            _box = outer;
        }
        return next;
    }

    /// <summary>A paragraph in Markdown, which may be one of a list. What Word writes before it, or somebody has typed there, is what a reader sees, whatever Markdown would count.</summary>
    private void Item(List<int> own, string label)
    {
        var (place, isSign) = label.Length > 0 ? _file.Counting.KindOf(_file.Spots[own[^1]].Element) : default;
        var isNumber = !isSign && Counted(label) == label.Length && label.Length > 0;
        var (indent, before) = (0, default(string));
        if (label.Length > 0)
            while (_items.Count > 0 && _items[^1].Level >= place)
            {
                before = _items[^1].Mark; // it stands as far in as this one will, whatever its level
                _items.RemoveAt(_items.Count - 1);
            }
        if (label.Length > 0 && _items.Count > 0) indent = _items[^1].Indent;
        var inside = indent + (isSign ? 2 : isNumber ? label.Length + 1 : 0);
        var text = Said(own, label.Length == 0 ? Start.Paragraph : isSign || isNumber ? Start.Item : Start.Nothing, "\\\n" + _margin + new string(' ', inside), false);
        if (label.Length == 0 && Counted(text) is > 0 and var typed && typed < text.Length)
        {
            (label, text, isNumber) = (text[..typed], text[(typed + 1)..], true); // somebody has typed it
            before = _last == Sort.Item && _items.Count > 0 ? _items[0].Mark : null;
            inside = typed + 1;
            _items.Clear();
        }
        if (label.Length == 0 && text.Length == 0) return;
        if (label.Length == 0) _items.Clear();
        // Where the numbers do not go on, Markdown would count on by itself, so there it is no list.
        var isList = isSign || isNumber && (before is null || before[^1] != label[^1] || int.Parse(before.AsSpan(0, before.Length - 1), CultureInfo.InvariantCulture) + 1 == int.Parse(label.AsSpan(0, label.Length - 1), CultureInfo.InvariantCulture));
        if (!isList) inside = indent;
        // A list in another one that begins with another number than one would be read as text, were there no empty line.
        Begin(isList ? Sort.Item : Sort.Text, isList && _last == Sort.Item && (indent <= _open || isSign || label is "1." or "1)"));
        _to.Append(' ', indent).Append(!isNumber ? isSign ? "-" : Guarded(label, Start.Paragraph) : isList ? label : label.Insert(label.Length - 1, "\\"));
        if (label.Length > 0 && text.Length > 0) _to.Append(' ');
        _to.Append(text);
        Joint();
        _open = indent;
        if (label.Length > 0) _items.Add((place, inside, isNumber && isList ? label : null));
    }

    private int _open; // how far in the last item stood

    /// <summary>How long the number of a list is with which a text begins, as Markdown knows it, or 0.</summary>
    private static int Numbered(ReadOnlySpan<char> text)
    {
        var digits = text.IndexOfAnyExceptInRange('0', '9') is >= 0 and var found ? found : text.Length;
        return digits is > 0 and <= 9 && digits < text.Length && text[digits] is '.' or ')' && (digits + 1 == text.Length || text[digits + 1] is ' ' or '\t') ? digits + 1 : 0;
    }

    /// <summary>The same for a number that Markdown would write in the same way. It makes 5 of 05.</summary>
    private static int Counted(ReadOnlySpan<char> text) => Numbered(text) is var length && length > 2 && text[0] == '0' ? 0 : length;

    private void Table(int from, int to, int level)
    {
        // Its rows, and in each the first paragraph of every cell.
        var rows = new List<List<int>>();
        XElement? row = null;
        for (var i = from; i < to; i++)
        {
            if (i > from && _cells[i][level] == _cells[i - 1][level]) continue;
            var its = RowOf(i, level);
            if (its != row) rows.Add([]);
            row = its;
            rows[^1].Add(i);
        }
        var starts = rows.SelectMany(one => one).ToArray(); // and where each of them ends
        var at = 0;
        // A table of one column is only a frame around text.
        if (rows.TrueForAll(one => one.Count == 1))
        {
            foreach (var start in starts) Blocks(start, End(), level + 1);
            return;
        }
        _items.Clear();
        var (width, isFirst, table) = (0, true, _heads.Count);
        if (_isMarkdown)
        {
            foreach (var one in rows) width = Math.Max(width, one.Count);
            foreach (var i in starts) width = Math.Max(width, ColumnOf(i) + 1);
            at = 0;
        }
        foreach (var cells in rows)
        {
            _ct.ThrowIfCancellationRequested();
            var (before, last, last2, column, isEmpty, marks) = (_to.Length, _last, _isBegun, 0, true, _marks?.Count ?? 0);
            if (_isBody) _mark = new(0, cells[0], isFirst ? PlainRank : RowRank, _notes.Count, table);
            Begin(Sort.Row, !isFirst);
            var begun = _to.Length;
            if (_isMarkdown) _to.Append("| ");
            var its = _cuts is null ? null : new List<(int, int)>();
            _rowSource = (-1, -1);
            foreach (var start in cells)
            {
                for (var place = ColumnOf(start, at); column < place && _blanks > 0; column++, _blanks--)
                {
                    if (!_isMarkdown && column > 0) _to.Append(" | ");
                    its?.Add((_to.Length, _to.Length));
                    if (_isMarkdown) _to.Append("| ");
                }
                if (!_isMarkdown && column > 0) _to.Append(" | ");
                (_gap, var length) = ("", _to.Length);
                Flat(start, End(), level + 1);
                isEmpty &= _to.Length == length;
                its?.Add((length, _to.Length));
                if (_isMarkdown) _to.Append(_to.Length == length ? "| " : " | ");
                column++;
            }
            if (isEmpty)
            {
                _to.Length = before;
                (_last, _isBegun) = (last, last2);
                if (_isBody) _marks!.RemoveRange(marks, _marks.Count - marks);
                continue;
            }
            if (_isBody) _marks![^1] = _marks[^1] with { From = _rowSource, Cells = its };
            if (!_isMarkdown)
            {
                if (isFirst && _isBody) _heads.Add(_to.ToString(begun, _to.Length - begun));
                isFirst = false;
                continue;
            }
            if (isFirst) for (; column < width; column++) _to.Append("| ");
            _to.Length--;
            if (isFirst) _to.Append('\n').Append(_margin).Append('|').Insert(_to.Length, "---|", width);
            if (isFirst && _isBody) _heads.Add(_to.ToString(begun, _to.Length - begun));
            isFirst = false;
        }

        int End() => ++at < starts.Length ? starts[at] : to;

        // Where a cell stands in the table: one that is as wide as three counts for three.
        int ColumnOf(int start, int? next = null)
        {
            var end = (next ?? at++) + 1;
            for (var i = (end < starts.Length ? starts[end] : to) - 1; i >= start; i--)
                if (_cells[i].Length == level + 1 && _file.Spots[i].Seat is { } seat) return seat.Columns.At(seat.Left);
            return 0;
        }
    }

    /// <summary>What stands in a cell, in one line.</summary>
    private void Flat(int from, int to, int level)
    {
        var apart = _isMarkdown ? "<br>" : " ";
        for (var at = from; at < to;)
        {
            if (_cells[at].Length <= level)
            {
                _ct.ThrowIfCancellationRequested();
                var (own, boxes, next) = Together(at, to);
                var label = Clean(_file.Paragraphs[own[^1]].Label ?? "").Trim();
                var text = Said(own, Start.Nothing, apart, true);
                if (label.Length > 0 || text.Length > 0)
                {
                    _to.Append(_gap).Append(Guarded(label, Start.Nothing, true)).Append(label.Length > 0 && text.Length > 0 ? " " : "").Append(text);
                    _gap = apart;
                    _rowSource = (_rowSource.First < 0 ? _source.First : _rowSource.First, _source.Last);
                }
                foreach (var (start, end) in boxes) Flat(start, end, level);
                at = next;
                continue;
            }
            // A table in a cell.
            var (table, row) = (TableOf(at, level), RowOf(at, level));
            while (at < to && _cells[at].Length > level && TableOf(at, level) == table)
            {
                var (cell, end, length) = (_cells[at][level], at + 1, _to.Length);
                while (end < to && _cells[end].Length > level && _cells[end][level] == cell) end++;
                if (RowOf(at, level) is var its && its != row) (row, _gap) = (its, _gap.Length > 0 ? apart : "");
                Flat(at, end, level + 1);
                if (_to.Length > length) _gap = ", ";
                at = end;
            }
            if (_gap.Length > 0) _gap = apart;
        }
    }

    /// <summary>The words of paragraphs that are one.</summary>
    /// <param name="own">The paragraphs.</param>
    /// <param name="starts">Whether they begin a line.</param>
    /// <param name="line">What the end of a line in them becomes.</param>
    /// <param name="inCell">Whether they stand in a table.</param>
    private string Said(List<int> own, Start starts, string line, bool inCell)
    {
        (_source, _joints) = ((own[^1], own[^1]), null);
        if (own.Count == 1) return Said(own[0], starts, line, inCell).Trim(' ', '\t');
        var made = new StringBuilder();
        (_isJoined, _waits) = (true, 0);
        var joints = new List<(int Paragraph, int From, int To)>();
        var wasNumber = false;
        foreach (var one in own)
        {
            // Nothing but blanks before it is as good as nothing.
            (_edges, _follows) = (default, joints.Count > 0);
            var words = Said(one, joints.Count == 0 ? starts : Start.Nothing, line, inCell);
            if (words.Length == 0) continue;
            if ((wasNumber || _edges.First) && Things.IsOneNumber(made, words)) made.Append(' ');
            var (from, to) = (0, words.AsSpan().TrimEnd().Length);
            while (from < to && (char.IsWhiteSpace(words[from]) || words.AsSpan(from).StartsWith(line))) from += char.IsWhiteSpace(words[from]) ? 1 : line.Length;
            if (from < to) joints.Add((one, made.Length + from, made.Length + to));
            made.Append(words);
            wasNumber = _edges.Last;
        }
        _isJoined = false;
        var all = made.ToString();
        var end = all.AsSpan().TrimEnd(" \t").Length;
        if (joints.Count > 0) _source = (joints[0].Paragraph, joints[^1].Paragraph);
        // Counted from the end, because something may still be taken away at the beginning, such as the number of a list.
        _joints = joints.ConvertAll(one => (one.Paragraph, end - one.From, end - one.To));
        return all.Trim(' ', '\t');
    }

    private List<(int Paragraph, int From, int To)>? _joints; // where the words of each of several paragraphs that are one stand, as the way to the end

    /// <summary>Remembers which part of the block that has just been written comes from which paragraph.</summary>
    private void Joint()
    {
        if (_isBody && _joints is { Count: > 1 } its) _marks![^1] = _marks[^1] with { Joints = its.ConvertAll(one => (one.Paragraph, _to.Length - one.From, _to.Length - one.To)) };
    }

    private bool _isJoined, _follows; // with another paragraph, so that something comes behind its end, and whether words that can be seen stand before it
    private int _waits; // how many ends of lines stand at the end of it, which count as soon as something comes in the next one
    private (bool First, bool Last) _edges; // whether a paragraph begins and ends with a number that is no text, such as a formula with a half

    private string Said(int number, Start starts, string line, bool inCell)
    {
        var (spot, one) = (_file.Spots[number], _file.Paragraphs[number]);
        var (hasChanges, hasComments) = (_hasChanges && !_isOver, _hasComments && !_isOver);
        if (one.Text.Length == 0 && !one.HasMore && !hasChanges && !hasComments && !spot.Element.Descendants().Any(its => its.Name.LocalName is "fldChar" or "fldSimple")) return "";
        if (spot.IsCovered) return ""; // by a merged cell, of which Word shows only the first
        var phrase = new Phrase(spot.Element, spot.Open);
        // With all that stands around it, such as a row, also when it has only a note or a box to tick. Where only its end is gone, what is in it stays.
        var isGone = spot.IsGone && !one.JoinsNext;
        if (isGone && !hasChanges && phrase.Sights.Any(its => its.Kind != ChangeKind.Deleted)) return "";
        var says = spot.Element.Element(_w + "pPr");

        // Every sign stays where it is, so that all places in the text hold.
        var signs = (_file.Counting.Raise(phrase, says) ?? phrase.Text).ToCharArray();
        var hidden = one.Hidden is null ? null : new bool[signs.Length];
        foreach (var piece in phrase.Pieces)
        {
            if (piece.Kind != Bit.Text || piece.From == piece.To) continue;
            if (hidden is not null && _file.Counting.IsHidden(piece.Run, says)) hidden.AsSpan(piece.From..piece.To).Fill(true);
            Show(signs.AsSpan(piece.From..piece.To), piece.Run);
        }

        // What there is to see, in the order of the file.
        var (parts, inserted) = (new List<Part>(), 0);
        foreach (var its in phrase.Sights)
        {
            var step = isGone && its.Kind != ChangeKind.Deleted ? its with { Kind = ChangeKind.Deleted, Author = null } : hasChanges ? its : its with { Kind = its.Kind == ChangeKind.Inserted ? null : its.Kind };
            if (step.Kind == ChangeKind.Deleted && !hasChanges) continue;
            if (step.Kind == ChangeKind.Inserted) inserted += step.To - step.From;
            if (new Part(step, null, false, false) is { IsRemark: true } remark)
            {
                if (hasComments) parts.Add(remark);
            }
            else if (step.Run is { } run && _file.Counting.IsHidden(run, says)) continue;
            else if (step.Gone is { } gone)
            {
                var words = gone.ToCharArray();
                _file.Counting.Raise(words, step.Run!, says);
                Show(words, step.Run!);
                if (new string(words).Replace('\n', ' ').Replace("\u00AD", "", StringComparison.Ordinal) is { Length: > 0 } went) parts.Add(new(step, went, false, false));
            }
            else if (step.To > step.From) parts.Add(new(step, null, false, false));
            else if (Thing(step, inCell) is { Text.Length: > 0 } thing) parts.Add(new(step, thing.Text, thing.IsOwn, thing.IsNumber));
        }

        // One after the other, with what of it is not said by the file itself.
        var made = new StringBuilder(signs.Length + 16);
        var own = new List<(int From, int To)>();
        var (waits, wasNumber, hand, about, next) = (0, false, default((ChangeKind Kind, string? Author)?), hasComments ? About(parts) : [], 0); // and where the next one is that is no comment
        if (_isJoined) waits = _waits;
        var (isSeen, blanks) = (_isJoined && _follows, new StringBuilder()); // whether there is anything to see yet, and the blanks behind the end of a line, which count as little as it does when nothing comes
        for (var i = 0; i < parts.Count; i++)
        {
            var (step, text, isOwn, isNumber) = parts[i];
            if (parts[i].IsRemark)
            {
                var opens = about.GetValueOrDefault(i);
                var said = opens > 0 ? "{==" : (opens < 0 ? "==}" : "") + (step.Node.Name.LocalName != "commentRangeStart" && (string?)step.Node.Attribute(_w + "id") is { } id ? Remark(id, inCell) : "");
                if (said.Length == 0) continue;
                // A change that does not go on ends before it, with the name of whoever made it.
                if (next <= i) for (next = i + 1; next < parts.Count && parts[next].IsRemark;) next++;
                if (hand is { } open && (next == parts.Count || HandOf(next) != hand)) End(open, true);
                Own(said);
                continue;
            }
            if (HandOf(i) is var its && its != hand)
            {
                // Whose it is stands behind a change, and behind the last one of several that touch.
                if (hand is { } before) End(before, its is not { } other || other.Author != before.Author);
                if (its is { } begins) Own(begins.Kind == ChangeKind.Inserted ? "{++" : "{--");
                hand = its;
            }
            if (isOwn)
            {
                Own(text!);
                continue;
            }
            var words = text ?? new string(signs, step.From, step.To - step.From);
            var start = made.Length;
            for (var at = 0; at < words.Length; at++)
            {
                if (text is null && (hidden is not null && hidden[step.From + at] || words[at] == '\u00AD')) continue;
                if (words[at] == '\n')
                {
                    if (isSeen) waits++;
                    blanks.Clear();
                    continue;
                }
                if (char.IsWhiteSpace(words[at]))
                {
                    (waits > 0 ? blanks : made).Append(inCell && words[at] == '\t' ? ' ' : words[at]);
                    continue;
                }
                Break();
                isSeen = true;
                if (made.Length == start && (isNumber || wasNumber) && Things.IsOneNumber(made, words.AsSpan(at))) Own(" "); // one, and a formula with a half
                made.Append(words[at]);
            }
            if (made.Length == start) continue;
            _edges = (start == 0 ? isNumber : _edges.First, wasNumber = isNumber);
        }
        if (hand is { } last) End(last, true);
        if (hasChanges && !isGone && says?.Element(_w + "rPr") is { } end)
        {
            if (one.JoinsNext && phrase.Text.Length > 0) Own("{--¶--}");
            if ((end.Element(_w + "ins") ?? end.Element(_w + "moveTo")) is not null && inserted < signs.Length) Own("{++¶++}");
        }
        _waits = waits;
        return _isOver ? made.ToString() : Guarded(made.ToString(), starts, inCell, own);

        (ChangeKind Kind, string? Author)? HandOf(int part) => parts[part].Step is { Kind: { } kind, Author: var author } ? (kind, author) : null;

        void End((ChangeKind Kind, string? Author) change, bool isLast)
        {
            Own(change.Kind == ChangeKind.Inserted ? "++}" : "--}");
            if (isLast && Words.Short(Clean(change.Author ?? "").Trim(), MostOfName) is { Length: > 0 } name) Own($"{{>>{Guarded(name, Start.Nothing, inCell)}<<}}");
            hand = null;
        }

        void Own(string text)
        {
            Break();
            own.Add((made.Length, made.Length + text.Length));
            made.Append(text);
            (wasNumber, isSeen) = (false, true);
        }

        // The end of a line counts only when something comes behind it.
        void Break()
        {
            for (waits = Math.Min(waits, 50); waits > 0; waits--)
            {
                own.Add((made.Length, made.Length + line.Length));
                made.Append(line);
            }
            made.Append(blanks);
            blanks.Clear();
        }
    }

    private const int MostOfName = 300; // Word itself stops at 255

    /// <summary>Between which pieces the words stand that a comment is about: 1 where they begin and -1 where they end. Only where its signs cross no others, and not for a whole paragraph.</summary>
    private Dictionary<int, int> About(List<Part> parts)
    {
        var (made, open, ends) = (new Dictionary<int, int>(), new Dictionary<string, int>(StringComparer.Ordinal), -1);
        // How many pieces with something to see there are before each, and with which one the change began that it stands in.
        var (seen, begins) = (new int[parts.Count + 1], new int[parts.Count]);
        for (int i = 0, last = -1; i < parts.Count; i++)
        {
            seen[i + 1] = seen[i] + (parts[i].IsRemark ? 0 : 1);
            if (parts[i].IsRemark) continue;
            var isSame = last >= 0 && parts[i].Step.Kind is not null && (parts[i].Step.Kind, parts[i].Step.Author) == (parts[last].Step.Kind, parts[last].Step.Author);
            begins[i] = isSame ? begins[last] : i;
            last = i;
        }
        for (var i = 0; i < parts.Count; i++)
        {
            if (!parts[i].IsRemark || (string?)parts[i].Step.Node.Attribute(_w + "id") is not { } id) continue;
            if (parts[i].Step.Node.Name.LocalName == "commentRangeStart") open.TryAdd(id, i);
            else if (parts[i].Step.Node.Name.LocalName == "commentRangeEnd" && open.Remove(id, out var from) && from > ends && _file.Remarks.ContainsKey(id) && !_said.Contains(id)
                && seen[i] > seen[from] && seen[i] - seen[from] < seen[^1] && IsWhole(from, i))
            {
                (made[from], made[i], ends) = (1, -1, i);
            }
        }
        return made;

        // Whether no change goes over one of its ends, unless it goes over both.
        bool IsWhole(int from, int to)
        {
            var (first, last) = (Near(from, 1), Near(to, -1));
            var (before, behind) = (Near(from, -1), Near(to, 1));
            var (cutsFirst, cutsLast) = (before >= 0 && begins[before] == begins[first], behind < parts.Count && begins[behind] == begins[last]);
            return !cutsFirst && !cutsLast || cutsFirst && cutsLast && begins[first] == begins[last];
        }

        int Near(int at, int step)
        {
            for (at += step; at >= 0 && at < parts.Count && parts[at].IsRemark;) at += step;
            return at;
        }
    }

    /// <summary>What a comment says, if it has not been said yet.</summary>
    private string? Remark(string id, bool inCell = false)
    {
        if (!_file.Remarks.TryGetValue(id, out var comment) || !_said.Add(id)) return null;
        var author = Clean(comment.Author ?? "").Trim();
        return $"{{>>{Guarded((author.Length > 0 ? author + ": " : "") + Clean(comment.Text).Replace('\n', ' ').Trim(), Start.Nothing, inCell)}<<}}";
    }

    /// <summary>What people see that is no text.</summary>
    private (string Text, bool IsOwn, bool IsNumber)? Thing(in Sight step, bool inCell)
    {
        var node = step.Node;
        switch (node.Name.LocalName)
        {
            case "footnoteReference" or "endnoteReference" or "drawing" or "pict" or "object" or "AlternateContent" when _isOver:
                return null;
            case "footnoteReference" or "endnoteReference" when (string?)node.Attribute(_w + "id") is { } id:
                return Note(node.Name.LocalName == "footnoteReference" ? WordPlace.Footnote : WordPlace.Endnote, id, (string?)node.Attribute(_w + "customMarkFollows") is "1" or "true" or "on") is { } mark ? (mark, true, false) : null;
            case "drawing" or "pict" or "object" or "AlternateContent":
                var shown = node.Name.LocalName == "AlternateContent" ? Phrase.Shown(node) : node;
                var said = shown?.Descendants().Where(one => one.Name.LocalName is "docPr" or "shape" or "rect" or "imagedata").Select(one => (string?)one.Attribute("descr") ?? (string?)one.Attribute("alt")).FirstOrDefault(one => !string.IsNullOrWhiteSpace(one));
                if (said is null) return null;
                said = Guarded(Clean(said).Replace('\n', ' ').Trim(), Start.Nothing, inCell);
                if (said.StartsWith('^')) said = "\\" + said; // or it would be the mark of a note
                return (_isMarkdown ? $"![{Closed(said)}]()" : $"[{said}]", true, false);
            default:
                return Things.Say(step, _file.Counting) is var (text, isNumber) ? (Clean(text).Replace('\n', ' '), false, isNumber) : null;
        }
    }

    /// <summary>What it says in a paragraph that is no text there, such as a formula or the mark of a note, in the order of the file.</summary>
    /// <param name="phrase">The paragraph.</param>
    /// <param name="says">What is said of it.</param>
    /// <param name="hasNotes">Whether the marks of notes are asked for, which are known only when all has been read.</param>
    public List<(int At, XElement Node, string Words, bool IsNumber)> Between(Phrase phrase, XElement? says, bool hasNotes)
    {
        if (hasNotes && !_isRead) Write();
        _isRead |= hasNotes;
        var made = new List<(int, XElement, string, bool)>();
        foreach (var step in phrase.Sights)
            if (step.From == step.To && step.Gone is null && step.Kind != ChangeKind.Deleted && !new Part(step, null, false, false).IsRemark && !(step.Run is { } run && _file.Counting.IsHidden(run, says))
                && (hasNotes || step.Node.Name.LocalName is not ("footnoteReference" or "endnoteReference")) && Thing(step, false) is { Text.Length: > 0 } thing) made.Add((step.From, step.Node, thing.Text, thing.IsNumber));
        return made;
    }

    private bool _isRead;

    // No bracket in it ends what stands in brackets.
    private static string Closed(string text)
    {
        var made = new StringBuilder(text.Length + 4);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length) made.Append(text[i++]);
            else if (text[i] is '[' or ']') made.Append('\\');
            made.Append(text[i]);
        }
        return made.ToString();
    }

    /// <summary>The mark of a note, which is counted from the first one on.</summary>
    private string? Note(WordPlace place, string id, bool isOwn)
    {
        if (!_bodies.TryGetValue((place, id), out var body)) return null;
        if (!_names.TryGetValue((place, id), out var name))
        {
            name = isOwn ? ++_own == 1 ? "*" : $"*{_own}" : place == WordPlace.Footnote ? (++_footnotes).ToString(CultureInfo.InvariantCulture) : Marks.Write("lowerRoman", ++_endnotes) ?? $"e{_endnotes}";
            _names.Add((place, id), name);
            _notes.Add((name, body.From, body.To));
        }
        return $"[^{name}]";
    }

    /// <summary>Signs as a reader knows them: those of fonts that have pictures for letters, and ordinary spaces and hyphens, by which a search finds words.</summary>
    private void Show(Span<char> signs, XElement run)
    {
        string? font = null;
        for (var i = 0; i < signs.Length; i++)
            signs[i] = signs[i] switch
            {
                >= '\uF020' and <= '\uF0FF' and var sign => Symbols.Of(font ??= FontOf(run) ?? "", sign),
                var other => Plain(other),
            };

        string? FontOf(XElement run) => run.Element(_w + "rPr")?.Element(_w + "rFonts") is { } fonts ? (string?)fonts.Attribute(_w + "ascii") ?? (string?)fonts.Attribute(_w + "hAnsi") : null;
    }

    private static char Plain(char sign) => sign switch
    {
        '\u00A0' or '\u2007' or '\u202F' or '\u2028' or '\u2029' => ' ',
        '\u2011' => '-',
        '\n' or '\t' => sign,
        _ => char.IsControl(sign) ? ' ' : sign,
    };

    private static string Clean(string text)
    {
        foreach (var one in text)
            if (Plain(one) != one || one is '\u00AD' or '\t') return string.Create(text.Length, text, (to, from) => { for (var i = 0; i < to.Length; i++) to[i] = from[i] is '\t' ? ' ' : Plain(from[i]); }).Replace("\u00AD", "", StringComparison.Ordinal);
        return text;
    }

    /// <summary>A text with a backslash before every sign that would mean something else than itself.</summary>
    /// <param name="text">The text.</param>
    /// <param name="starts">What it may begin.</param>
    /// <param name="inCell">Whether it stands in a table.</param>
    /// <param name="own">What of it is ours and stays as it is, in its order. Without it, the text is put between others, so nobody knows what stands beside it.</param>
    private string Guarded(string text, Start starts, bool inCell = false, List<(int From, int To)>? own = null)
    {
        var guard = Guard(text, starts, inCell, own is not { Count: 0 }, own is null || _isJoined);
        if (guard is not null) foreach (var (from, to) in own ?? []) guard.AsSpan(from..to).Clear();
        if (!_isMarkdown) guard = Slashes(text, guard, own);
        if (guard is null) return text;
        var made = new StringBuilder(text.Length + 8);
        // Markdown takes one backslash away, and what then stands there has to look other than a change all the same.
        for (var i = 0; i < text.Length; i++) made.Append(!guard[i] ? "" : _isMarkdown && text[i] is '{' or '}' ? @"\\\" : @"\").Append(text[i]);
        return made.ToString();
    }

    /// <summary>Backslashes that somebody has typed, such as at the end of the name of a folder, right before a sign of ours or before one of the backslashes that come in here. Each gets another one, or it would seem to belong to what follows.</summary>
    private static bool[]? Slashes(string text, bool[]? guard, List<(int From, int To)>? own)
    {
        var next = 0;
        for (var i = text.IndexOf('\\'); i >= 0; i = text.IndexOf('\\', i))
        {
            var from = i;
            while (i < text.Length && text[i] == '\\') i++;
            while (own is not null && next < own.Count && own[next].From < i) next++;
            if (i < text.Length ? guard?[i] == true || own is not null && next < own.Count && own[next].From == i && !char.IsWhiteSpace(text[i]) : own is null) (guard ??= new bool[text.Length]).AsSpan(from..i).Fill(true);
            if (i == text.Length) break;
        }
        return guard;
    }

    private bool[]? Guard(ReadOnlySpan<char> text, Start starts, bool inCell, bool hasMarks, bool isOpen)
    {
        bool[]? made = null;
        // Where something is put beside it, its first or last sign may become a part of more.
        for (var i = text.IndexOf('['); i >= 0 && i < text.Length; i++)
            if (text[i] == '[' && (i + 1 == text.Length ? isOpen : text[i + 1] == '^')) (made ??= new bool[text.Length])[i] = true;
        if (_hasChanges || _hasComments)
            for (var i = text.IndexOfAny('{', '}'); i >= 0 && i < text.Length; i++)
                if (text[i] == '{' && (i + 1 == text.Length ? isOpen : Ends.Contains(text[i + 1], StringComparison.Ordinal) && (i + 2 == text.Length ? isOpen : text[i + 1] == text[i + 2]))
                    || text[i] == '}' && (i == 0 ? isOpen : Closes.Contains(text[i - 1], StringComparison.Ordinal) && (i == 1 ? isOpen : text[i - 1] == text[i - 2])))
                    (made ??= new bool[text.Length])[i] = true;
        if (!_isMarkdown || !text.ContainsAny(Special)) return made;
        made ??= new bool[text.Length];
        var waves = text.Count('~') > 1;
        var (isStart, closes, entity) = (starts != Start.Nothing, text.IndexOf("]:") >= 0, -2);
        for (var i = 0; i < text.Length; i++)
        {
            if (isStart && Numbered(text[i..]) is > 0 and var number)
            {
                var isLater = i > 0 || Counted(text[i..]) == 0;
                i += number - 1;
                made[i] = isLater; // in a later line of a paragraph it would begin a list
                isStart = !isLater;
                continue;
            }
            var next = i + 1 < text.Length ? text[i + 1] : '\n';
            switch (text[i])
            {
                case '\\' when next == '\n' || char.IsAscii(next) && (char.IsPunctuation(next) || char.IsSymbol(next)):
                case '`':
                case '~' when waves:
                case '|' when inCell:
                case '<' when char.IsAsciiLetter(next) || next is '/' or '!' or '?':
                case '[' when isStart && closes || next == '^':
                case ']' when next is '(' or '[':
                case '>' when isStart:
                    made[i] = true;
                    break;
                case '&' when next == '#' || char.IsAsciiLetter(next):
                    if (entity != -1 && entity < i) entity = text[i..].IndexOf(';') is >= 0 and var far ? i + far : -1;
                    made[i] = entity > i + 1 && entity - i < 40 && !text[(next == '#' ? i + 2 : i + 1)..entity].ContainsAnyExcept(Names);
                    break;
                case '#' when isStart && text[i..] is var rest && rest.IndexOfAnyExcept('#') is var many && (many is < 0 or <= 6) && (many < 0 || rest[many] is ' ' or '\t' or '\n'):
                case '#' when i == text.Length - 1: // a heading may end with signs that are none of its words
                    made[i] = true;
                    break;
                case '-' or '=' or '_' or '*' or '+' when isStart:
                    // A line of nothing but these would be one that is drawn. What somebody has typed as a list stays one, but minus five is no list.
                    var end = text[i..].IndexOf('\n') is >= 0 and var found ? i + found : text.Length;
                    made[i] = next is ' ' or '\t' && (text[i] is '*' or '+' || starts != Start.Paragraph || text[..i].Contains('\n') || !char.IsLetter(text[i..].TrimStart("- \t") is { Length: > 0 } words ? words[0] : ' ')) || text[i..end].TrimEnd(" \t").IndexOfAnyExcept(text[i], ' ', '\t') < 0;
                    break;
            }
            isStart = text[i] == '\n' && !inCell || isStart && text[i] is ' ' or '\t';
        }
        Emphasis(text, '*', made, hasMarks);
        Emphasis(text, '_', made, hasMarks);
        return made;
    }

    private static readonly System.Buffers.SearchValues<char> Names = System.Buffers.SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"); // of signs, such as &copy;
    private static readonly System.Buffers.SearchValues<char> Special = System.Buffers.SearchValues.Create("\\`~|<[]>&#-=_*+.)");

    // Stars and low lines mean something only when one that can begin comes before one that can end (CommonMark, 6.2).
    private static void Emphasis(ReadOnlySpan<char> text, char sign, bool[] made, bool hasMarks)
    {
        var (begun, needed) = (false, false);
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = text.IndexOf(sign); i >= 0 && i < text.Length; i++)
            {
                if (text[i] != sign) continue;
                var from = i;
                while (i + 1 < text.Length && text[i + 1] == sign) i++;
                // A backslash stands before the end of a line, and perhaps before the first of them.
                var (before, after) = (pass == 0 && made[from] ? '\\' : from > 0 ? text[from - 1] : ' ', i + 1 == text.Length ? ' ' : text[i + 1] == '\n' ? '\\' : text[i + 1]);
                if (sign == '_' && char.IsLetterOrDigit(before) && char.IsLetterOrDigit(after)) continue;
                if (pass == 1) made.AsSpan(from..(i + 1)).Fill(true);
                else
                {
                    var (opens, ends) = (!char.IsWhiteSpace(after) && (!IsMark(after) || char.IsWhiteSpace(before) || IsMark(before)), !char.IsWhiteSpace(before) && (!IsMark(before) || char.IsWhiteSpace(after) || IsMark(after)));
                    needed |= hasMarks || begun && ends;
                    begun |= opens;
                }
            }
            if (!needed) return;
        }

        static bool IsMark(char one) => char.IsPunctuation(one) || char.IsSymbol(one);
    }
}
