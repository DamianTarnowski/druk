using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>Writes what a Word file says as one text.</summary>
internal sealed class WordText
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

    /// <summary>Signs around words, such as those of a change.</summary>
    private sealed record Span(int From, int To, string Open, string Close);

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
        Blocks(0, end, 0);
        for (var i = 0; i < _notes.Count; i++) // no note refers to another one, but nobody knows what a file holds
        {
            var (name, from, to) = _notes[i];
            _items.Clear();
            Begin(Sort.Text);
            _to.Append("[^").Append(name).Append("]: ");
            (_isBegun, _margin) = (true, _isMarkdown ? "    " : "");
            Blocks(from, to, 0);
            (_isBegun, _margin) = (false, "");
        }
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
        var (own, boxes, next, story) = (new List<int> { at }, new List<(int, int)>(), at + 1, _file.Spots[at].Story);
        while (true)
        {
            var from = next;
            while (next < to && _file.Paragraphs[next].Place == WordPlace.TextBox && _file.Spots[next].Story != story) next++;
            if (next > from) boxes.Add((from, next));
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
        if (!_isMarkdown)
        {
            var words = Said(own, Start.Nothing, "\n", false);
            if (label.Length > 0 || words.Length > 0)
            {
                Begin(Sort.Text);
                _to.Append(Guarded(label, Start.Nothing)).Append(label.Length > 0 && words.Length > 0 ? " " : "").Append(words);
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
            }
        }
        else Item(own, label);
        foreach (var (from, end) in boxes) Blocks(from, end, level);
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
        var (width, isFirst) = (0, true);
        if (_isMarkdown)
        {
            foreach (var one in rows) width = Math.Max(width, one.Count);
            foreach (var i in starts) width = Math.Max(width, ColumnOf(i) + 1);
            at = 0;
        }
        foreach (var cells in rows)
        {
            _ct.ThrowIfCancellationRequested();
            var (before, last, last2, column, isEmpty) = (_to.Length, _last, _isBegun, 0, true);
            Begin(Sort.Row, !isFirst);
            if (_isMarkdown) _to.Append("| ");
            foreach (var start in cells)
            {
                if (_isMarkdown)
                    for (var its = ColumnOf(start, at); column < its && _blanks > 0; column++, _blanks--) _to.Append("| ");
                else if (column > 0) _to.Append(" | ");
                (_gap, var length) = ("", _to.Length);
                Flat(start, End(), level + 1);
                isEmpty &= _to.Length == length;
                if (_isMarkdown) _to.Append(_to.Length == length ? "| " : " | ");
                column++;
            }
            if (isEmpty)
            {
                _to.Length = before;
                (_last, _isBegun) = (last, last2);
                continue;
            }
            if (!_isMarkdown) continue;
            if (isFirst) for (; column < width; column++) _to.Append("| ");
            _to.Length--;
            if (isFirst) _to.Append('\n').Append(_margin).Append('|').Insert(_to.Length, "---|", width);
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
        if (own.Count == 1) return Said(own[0], starts, line, inCell).Trim(' ', '\t');
        var made = new StringBuilder();
        _isJoined = true;
        foreach (var one in own) made.Append(Said(one, made.Length == 0 ? starts : Start.Nothing, line, inCell));
        _isJoined = false;
        return made.ToString().Trim(' ', '\t');
    }

    private bool _isJoined; // with another paragraph, so that something comes behind its end

    private string Said(int number, Start starts, string line, bool inCell)
    {
        var (spot, one) = (_file.Spots[number], _file.Paragraphs[number]);
        if (one.Text.Length == 0 && !one.HasMore && !_hasChanges && !_hasComments && !spot.Element.Descendants().Any(its => its.Name.LocalName is "fldChar" or "fldSimple")) return "";
        if (spot.IsCovered) return ""; // by a merged cell, of which Word shows only the first
        var phrase = new Phrase(spot.Element, spot.Open);
        var isGone = spot.IsGone && phrase.Text.Length > 0; // with all that stands around it
        if (isGone && !_hasChanges) return "";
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

        var (spans, points) = (new List<Span>(), new List<(int At, string Text)>());
        if (isGone) spans.Add(new(0, signs.Length, "{--", "--}"));
        else
        {
            if (_hasChanges) Changed();
            for (var i = 0; i < phrase.Pieces.Count; i++)
                if (phrase.Pieces[i] is { Kind: not Bit.Text } piece && !_file.Counting.IsHidden(piece.Run, says) && Thing(piece.Node, inCell) is { Length: > 0 } thing)
                    points.Add((piece.From, _hasChanges && phrase.NewThings.TryGetValue(i, out var author) && !spans.Exists(span => span.From < piece.From && span.To > piece.From) ? $"{{++{thing}++}}{Whose(author)}" : thing));
            // Fields that the file has no words for, though Word shows some.
            var last = -1;
            foreach (var piece in phrase.Pieces)
                if (piece.Kind == Bit.Code && piece.Field > last)
                {
                    last = piece.Field;
                    if (!_file.Counting.IsHidden(piece.Run, says)) Shown(phrase.Fields[last]);
                }
            foreach (var field in phrase.Fields) if (field.Element is not null) Shown(field);
            if (_hasComments) Commented();
        }

        void Shown(Field field)
        {
            if (field.From == field.To && Formulas.Of(field.Code.ToString()) is { } its && Clean(its).Replace('\n', ' ').Trim() is { Length: > 0 } seen) points.Add((field.From, Guarded(seen, Start.Nothing, inCell)));
        }

        // All that will stand there, with what of it is not said by the file itself.
        var made = new StringBuilder(signs.Length + 16);
        var own = new List<(int From, int To)>();
        var (at, waits) = (0, 0);
        if (spans.Count + points.Count > 0)
        {
            var marks = new List<(int At, int Rank, int Inner, int Order, string Text)>();
            for (var i = 0; i < spans.Count; i++)
            {
                marks.Add((spans[i].To, 0, -spans[i].From, -i, spans[i].Close));
                marks.Add((spans[i].From, 2, -spans[i].To, i, spans[i].Open));
            }
            for (var i = 0; i < points.Count; i++) marks.Add((points[i].At, 1, 0, i, points[i].Text));
            marks.Sort();
            foreach (var mark in marks)
            {
                Words(mark.At);
                Break();
                if (made.Length > 0 && char.IsAsciiDigit(made[^1]) && char.IsAsciiDigit(mark.Text[0])) Own(" "); // one, and a formula with a half
                Own(mark.Text);
            }
        }
        Words(signs.Length);
        return Guarded(made.ToString(), starts, inCell, own);

        void Own(string text)
        {
            own.Add((made.Length, made.Length + text.Length));
            made.Append(text);
        }

        void Words(int to)
        {
            for (; at < to; at++)
            {
                if (hidden is not null && hidden[at] || signs[at] == '\u00AD') continue;
                if (signs[at] == '\n')
                {
                    if (made.Length > 0) waits++;
                    continue;
                }
                Break();
                if (char.IsAsciiDigit(signs[at]) && own.Count > 0 && own[^1].To == made.Length && char.IsAsciiDigit(made[^1])) Own(" ");
                made.Append(inCell && signs[at] == '\t' ? ' ' : signs[at]);
            }
        }

        // The end of a line counts only when something comes behind it.
        void Break()
        {
            for (waits = Math.Min(waits, 50); waits > 0; waits--) Own(line);
        }

        void Changed()
        {
            var (inserted, runs, isSaid) = (0, 0, false); // whether one of those that touch says something
            for (var i = 0; i < phrase.Changes.Count; i++)
            {
                var (kind, text, author, _) = phrase.Changes[i];
                var from = phrase.Places[i];
                var to = kind == ChangeKind.Inserted ? from + text.Length : from;
                // Whose it is stands behind a change, and behind the last one of several that touch.
                var isLast = i + 1 == phrase.Changes.Count || phrase.Changes[i + 1].Author != author || phrase.Changes[i + 1].Kind == kind || phrase.Places[i + 1] != to;
                var who = "";
                if (isLast && Clean(author ?? "").Trim() is { Length: > 0 } name) who = Whose(name);
                if (kind == ChangeKind.Inserted)
                {
                    inserted += text.Length;
                    isSaid = !isLast;
                    spans.Add(new(from, to, "{++", "++}" + who));
                    continue;
                }
                var gone = new StringBuilder(text.Length);
                for (; runs < phrase.Gone.Count && phrase.Gone[runs].Change == i; runs++)
                {
                    var (_, run, words) = phrase.Gone[runs];
                    if (_file.Counting.IsHidden(run, says)) continue;
                    var its = words.ToCharArray();
                    _file.Counting.Raise(its, run, says);
                    Show(its, run);
                    gone.Append(its);
                }
                var was = Guarded(gone.Replace('\n', ' ').Replace("\u00AD", "").ToString(), Start.Nothing, inCell);
                isSaid |= was.Length > 0;
                if (isSaid) points.Add((from, was.Length > 0 ? "{--" + was + "--}" + who : who));
                isSaid &= !isLast;
            }
            foreach (var (place, run, node, author) in phrase.GoneThings)
                if (!_file.Counting.IsHidden(run, says) && Thing(node, inCell) is { Length: > 0 } went) points.Add((place, $"{{--{went}--}}{Whose(author)}"));
            if (says?.Element(_w + "rPr") is not { } end) return;
            if (one.JoinsNext && phrase.Text.Length > 0) points.Add((signs.Length, "{--¶--}"));
            if ((end.Element(_w + "ins") ?? end.Element(_w + "moveTo")) is not null && inserted < signs.Length) points.Add((signs.Length, "{++¶++}"));
        }

        string Whose(string? author) => Clean(author ?? "").Trim() is { Length: > 0 } name ? $"{{>>{Guarded(name, Start.Nothing, inCell)}<<}}" : "";

        void Commented()
        {
            var open = new Dictionary<string, int>(StringComparer.Ordinal);
            var changes = spans.Count;
            foreach (var (id, place, begins) in phrase.Comments)
                if (begins) open.TryAdd(id, place);
                else if (Remark(id, inCell) is { } remark)
                {
                    if (open.TryGetValue(id, out var from) && from < place && !(from == 0 && place == signs.Length) && IsFree(from, place)) spans.Add(new(from, place, "{==", "==}" + remark));
                    else points.Add((place, remark));
                }
            foreach (var piece in phrase.Pieces)
                if (piece.Node.Name == _w + "commentReference" && (string?)piece.Node.Attribute(_w + "id") is { } its && Remark(its, inCell) is { } alone) points.Add((piece.From, alone));

            // Words are marked as those that a comment is about when its signs cross no others.
            bool IsFree(int from, int to)
            {
                if (spans.Count > 100) return false;
                for (var i = 0; i < spans.Count; i++)
                    if (spans[i] is var span && span.To > from && span.From < to && (i >= changes || !(span.From <= from && span.To >= to || span.From >= from && span.To <= to))) return false;
                return true;
            }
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
    private string? Thing(XElement node, bool inCell)
    {
        switch (node.Name.LocalName)
        {
            case "footnoteReference" or "endnoteReference" when (string?)node.Attribute(_w + "id") is { } id:
                return Note(node.Name.LocalName == "footnoteReference" ? WordPlace.Footnote : WordPlace.Endnote, id, (string?)node.Attribute(_w + "customMarkFollows") is "1" or "true" or "on");
            case "sym" when int.TryParse((string?)node.Attribute(_w + "char"), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var sign) && sign is > ' ' and < 0x10000 and not (>= 0xD800 and < 0xE000):
                return Guarded(Symbols.Of((string?)node.Attribute(_w + "font"), (char)sign).ToString(), Start.Nothing, inCell);
            case "fldChar" when node.Element(_w + "ffData")?.Element(_w + "checkBox") is { } box:
                return Phrase.Is(box.Element(_w + "checked") ?? box.Element(_w + "default")) ? "☒" : "☐";
            case "ruby": // how Chinese and Japanese signs are read stands above them, and behind them in a line
                string Inside(string name) => Clean(string.Concat(node.Elements(_w + name).Descendants(_w + "t").Where(one => one.Parent is { } run && !_file.Counting.IsHidden(run, null)).Select(one => one.Value))).Replace('\n', ' ');
                var (signs, sound) = (Inside("rubyBase"), Inside("rt"));
                return Guarded(sound.Length > 0 ? $"{signs}({sound})" : signs, Start.Nothing, inCell);
            case "oMath" or "oMathPara":
                return Guarded(Clean(Formulas.Of(node)).Replace('\n', ' ').Trim(), Start.Nothing, inCell);
            case "drawing" or "pict" or "object" or "AlternateContent":
                var shown = node.Name.LocalName == "AlternateContent" ? Phrase.Shown(node) : node;
                var said = shown?.Descendants().Where(one => one.Name.LocalName is "docPr" or "shape" or "rect" or "imagedata").Select(one => (string?)one.Attribute("descr") ?? (string?)one.Attribute("alt")).FirstOrDefault(one => !string.IsNullOrWhiteSpace(one));
                if (said is null) return null;
                said = Clean(said).Replace('\n', ' ').Trim();
                return _isMarkdown ? $"![{Closed(Guarded(said, Start.Nothing, inCell))}]()" : $"[{Guarded(said, Start.Nothing)}]";
            default:
                return null;
        }
    }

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
        if (Guard(text, starts, inCell, own is not { Count: 0 }, own is null || _isJoined) is not { } guard) return text;
        foreach (var (from, to) in own ?? []) guard.AsSpan(from..to).Clear();
        var made = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++) made.Append(guard[i] ? "\\" : "").Append(text[i]);
        return made.ToString();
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
