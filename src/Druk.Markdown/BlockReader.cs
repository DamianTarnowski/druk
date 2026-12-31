using System.Text;

namespace Druk.Marked;

/// <summary>Finds the blocks in Markdown, line by line, as the appendix of CommonMark 0.31.2 describes.</summary>
internal sealed class BlockReader
{
    /// <summary>How deep quotes and lists may stand in one another. What goes deeper is text.</summary>
    private const int Deepest = 20;

    private const int MostColumns = 100;

    private readonly bool _extended, _formulas; // with what GitHub adds, and with formulas
    private readonly string _text;
    private int _rest; // where the next line begins in the text
    private readonly int[] _unended = new int[2]; // up to which line no formula ends, for the two ways to begin one
    private readonly Node _root = new(Kind.Document, null);
    private Node _tip;
    private string _line = "";
    private int _at; // the next character
    private int _column; // and the column it stands in
    private bool _partly; // whether a tab has been used up only in part
    private int _next, _nextColumn, _indent; // the next character that is not a space
    private bool _blank;
    private int _depth;
    private int _number; // of the line

    private BlockReader(string text, bool extended, bool formulas) => (_text, _extended, _formulas, _tip) = (text, extended, formulas, _root);

    /// <summary>What the names of links stand for.</summary>
    public Dictionary<string, (string Target, string? Title)> Links { get; } = new(StringComparer.Ordinal);

    /// <summary>The notes by their names.</summary>
    public Dictionary<string, Node> Notes { get; } = new(StringComparer.Ordinal);

    public static (Node Root, Dictionary<string, (string Target, string? Title)> Links, Dictionary<string, Node> Notes) Read(string text, bool extended, bool formulas = false)
    {
        var reader = new BlockReader(text, extended, formulas);
        for (var start = 0; start < text.Length;)
        {
            var end = text.AsSpan(start).IndexOfAny('\r', '\n');
            var line = end < 0 ? text[start..] : text.Substring(start, end);
            start = end < 0 ? text.Length : start + end + (text[start + end] == '\r' && start + end + 1 < text.Length && text[start + end + 1] == '\n' ? 2 : 1);
            reader._rest = start;
            reader.Take(line.Replace('\0', '�'));
        }
        while (reader._tip != reader._root) reader.Close(reader._tip);
        reader.Close(reader._root);
        return (reader._root, reader.Links, reader.Notes);
    }

    private void Look()
    {
        (_next, _nextColumn) = (_at, _column);
        for (; _next < _line.Length; _next++)
            if (_line[_next] == ' ') _nextColumn++;
            else if (_line[_next] == '\t') _nextColumn += 4 - _nextColumn % 4;
            else break;
        _blank = _next >= _line.Length;
        _indent = _nextColumn - _column;
    }

    /// <summary>Goes on by so many characters, or by so many columns, in which a tab may be used up in part.</summary>
    private void Skip(int count, bool columns = false)
    {
        while (count > 0 && _at < _line.Length)
            if (_line[_at] == '\t')
            {
                var wide = 4 - _column % 4;
                if (columns)
                {
                    _partly = wide > count;
                    var by = Math.Min(wide, count);
                    _column += by;
                    if (!_partly) _at++;
                    count -= by;
                }
                else
                {
                    (_partly, _column) = (false, _column + wide);
                    _at++;
                    count--;
                }
            }
            else
            {
                _partly = false;
                _at++;
                _column++;
                count--;
            }
    }

    private void SkipSpaces()
    {
        (_at, _column, _partly) = (_next, _nextColumn, false);
        Look();
    }

    private bool IsEmpty(int from) => !_line.AsSpan(from).ContainsAnyExcept(' ', '\t');

    private bool SpaceAt(int at) => at < _line.Length && _line[at] is ' ' or '\t';

    private void Take(string line)
    {
        (_line, _at, _column, _partly) = (line, 0, 0, false);
        _number++;
        Look();
        // First, which of the open blocks go on in this line.
        var container = _root;
        _depth = 0;
        while (container.Kids.Count > 0 && container.Kids[^1] is { Open: true } last)
        {
            Look();
            var goes = GoesOn(last);
            if (goes is null) return; // the line was the end of code
            if (goes == false) break;
            container = last;
            if (container.Kind is Kind.Quote or Kind.Item or Kind.Note) _depth++;
        }
        var matched = container;
        // Then, which blocks begin in it.
        var leaf = container.Kind is Kind.Code or Kind.Html or Kind.Formula;
        while (!leaf)
        {
            Look();
            if (Begin(ref container, matched) is not { } begun) break;
            matched = begun.Closed ? container : matched;
            leaf = begun.Leaf;
            if (begun.Done) return;
        }
        Look();
        // What is left is text.
        if (matched != _tip && !_blank && _tip.Kind == Kind.Paragraph && container == matched)
        {
            AddLine(_tip); // a paragraph goes on even when its quote or list does not say so
            return;
        }
        CloseBelow(matched);
        if (container.Kind is Kind.Code or Kind.Html or Kind.Formula)
        {
            AddLine(container);
            if (container.Kind == Kind.Html && container.HtmlKind is >= 1 and <= 5 && HtmlRules.Ends(container.HtmlKind, _line.AsSpan(Math.Min(_at, _line.Length)))) Close(container);
        }
        else if (container.Kind == Kind.Table) Row(container);
        else if (container.Kind == Kind.Paragraph) { if (!_blank) AddLine(container); }
        else if (!_blank)
        {
            var paragraph = Add(Kind.Paragraph, container);
            SkipSpaces();
            AddLine(paragraph);
        }
    }

    private void CloseBelow(Node keep)
    {
        while (_tip != keep) Close(_tip);
    }

    /// <summary>Whether an open block goes on in this line. Null when the line was its end and there is nothing left in it.</summary>
    private bool? GoesOn(Node node)
    {
        switch (node.Kind)
        {
            case Kind.List: return true;
            case Kind.Quote:
                if (_indent > 3 || _blank || _line[_next] != '>') return false;
                SkipSpaces();
                Skip(1);
                if (SpaceAt(_at)) Skip(1, columns: true);
                node.End = _number;
                return true;
            case Kind.Item:
                if (_blank)
                {
                    if (node.Kids.Count == 0) return false; // an item may begin with one empty line, not with two
                    SkipSpaces();
                    return true;
                }
                if (_indent < node.Indent) return false;
                Skip(node.Indent, columns: true);
                return true;
            case Kind.Note:
                if (_indent >= 4) Skip(4, columns: true);
                else if (_blank) SkipSpaces();
                else return false;
                return true;
            case Kind.Code when node.Fence is { } fence:
                if (_indent <= 3 && !_blank && _line[_next] == fence.Mark && Run(_next) is var length && length >= fence.Length && IsEmpty(_next + length))
                {
                    node.End = _number;
                    Close(node);
                    return null;
                }
                for (var i = fence.Indent; i > 0 && SpaceAt(_at); i--) Skip(1, columns: true);
                return true;
            case Kind.Code:
                if (_indent >= 4) Skip(4, columns: true);
                else if (_blank) SkipSpaces();
                else return false;
                return true;
            case Kind.Formula:
                if (_blank) return false;
                if (_line.IndexOf(node.Info, _next, StringComparison.Ordinal) is >= 0 and var ends)
                {
                    // A full stop after a formula belongs to it.
                    node.Text.Append(_line, _next, ends - _next).Append(_line.AsSpan(ends + 2).Trim());
                    (node.End, node.Done) = (_number, true);
                    Close(node);
                    return null;
                }
                return true;
            case Kind.Html: return !_blank || node.HtmlKind < 6;
            case Kind.Paragraph: return !_blank;
            case Kind.Table: return !_blank;
            default: return false;
        }
    }

    private int Run(int from)
    {
        var to = from;
        while (to < _line.Length && _line[to] == _line[from]) to++;
        return to - from;
    }

    private readonly record struct Begun(bool Closed, bool Leaf, bool Done);

    /// <summary>Begins a block, if one begins here.</summary>
    private Begun? Begin(ref Node container, Node matched)
    {
        if (_indent >= 4)
        {
            if (_blank || _tip.Kind == Kind.Paragraph || container.Kind is Kind.Paragraph or Kind.Table) return null;
            Skip(4, columns: true);
            CloseBelow(matched);
            container = Add(Kind.Code, container);
            return new(true, true, false);
        }
        if (_blank) return null;
        var first = _line[_next];
        if (first == '>' && _depth < Deepest)
        {
            SkipSpaces();
            Skip(1);
            if (SpaceAt(_at)) Skip(1, columns: true);
            CloseBelow(matched);
            container = Add(Kind.Quote, container);
            _depth++;
            return new(true, false, false);
        }
        if (_extended && first == '[' && _depth < Deepest && NoteName() is { } name)
        {
            SkipSpaces();
            Skip(name.Length + 4); // [^name]:
            Look();
            SkipSpaces();
            CloseBelow(matched);
            container = Add(Kind.Note, container);
            container.Info = name;
            Notes.TryAdd(LinkRules.Folded(name), container);
            _depth++;
            return new(true, false, false);
        }
        if (first == '#' && Run(_next) is <= 6 and var level && (_next + level == _line.Length || SpaceAt(_next + level)))
        {
            var text = _line.AsSpan(_next + level).Trim(" \t");
            var end = text.TrimEnd('#');
            if (end.Length == 0 || end.Length < text.Length && end[^1] is ' ' or '\t') text = end.TrimEnd(" \t");
            CloseBelow(matched);
            var heading = Add(Kind.Heading, container);
            heading.Number = level;
            heading.Text.Append(text);
            Close(heading);
            return new(true, true, true);
        }
        if (first is '`' or '~' && Run(_next) is >= 3 and var fence && !(first == '`' && _line.IndexOf('`', _next + fence) >= 0))
        {
            CloseBelow(matched);
            var code = Add(Kind.Code, container);
            code.Fence = (first, fence, _indent);
            code.Info = Characters.Plain(_line[(_next + fence)..].Trim(' ', '\t'));
            return new(true, true, true);
        }
        if (_formulas && first is '$' or '\\' && FormulaEnd() is { } ending)
        {
            CloseBelow(matched);
            var formula = Add(Kind.Formula, container);
            formula.Info = ending;
            formula.Text.Append(_line, _next + 2, _line.Length - _next - 2).Append('\n');
            return new(true, true, true);
        }
        if (first == '<' && HtmlRules.Begins(_line.AsSpan(_next), container.Kind != Kind.Paragraph && !(_tip.Kind == Kind.Paragraph && _tip != container)) is > 0 and var html)
        {
            CloseBelow(matched);
            container = Add(Kind.Html, container);
            container.HtmlKind = html;
            return new(true, true, false);
        }
        if (container.Kind == Kind.Paragraph && first is '=' or '-' && IsEmpty(_next + Run(_next)))
        {
            CloseBelow(matched);
            TakeLinks(container);
            if (container.Text.Length > 0)
            {
                container.Kind = Kind.Heading;
                container.Number = first == '=' ? 1 : 2;
                container.End = _number;
                Close(container);
                return new(true, true, true);
            }
        }
        if (_extended && container.Kind == Kind.Paragraph && first is '|' or '-' or ':' && Columns(_line.AsSpan(_next)) is { } columns)
        {
            var start = container.LastLine;
            var header = Cells(container.Text.ToString(start, container.Text.Length - start), MostColumns);
            if (header.Count == columns.Length)
            {
                CloseBelow(matched);
                var above = container.Parent!;
                if (start > 0)
                {
                    container.Text.Length = start - 1;
                    Close(container);
                }
                else
                {
                    above.Kids.RemoveAt(above.Kids.Count - 1);
                    _tip = above;
                }
                var table = Add(Kind.Table, above);
                table.Columns = columns;
                table.Rows.Add([.. header]);
                table.Start--; // with the header
                return new(true, true, true);
            }
        }
        if (IsBreak())
        {
            CloseBelow(matched);
            Close(Add(Kind.Break, container));
            return new(true, true, true);
        }
        if (_depth < Deepest && ReadMark(container) is { } mark)
        {
            CloseBelow(matched);
            var list = container;
            if (container.Kind != Kind.List || container.Mark != mark.Mark || container.Ordered != mark.Ordered)
            {
                list = Add(Kind.List, container);
                (list.Mark, list.Ordered, list.Number) = (mark.Mark, mark.Ordered, mark.Number);
            }
            container = Add(Kind.Item, list);
            container.Indent = mark.Indent;
            _depth++;
            return new(true, false, false);
        }
        return null;
    }

    /// <summary>
    /// What ends the formula that begins here and goes on in other lines, when it does end before the next empty line and nothing but a full stop or a comma stands behind.
    /// Lines are looked at once, however many formulas seem to begin in them.
    /// </summary>
    private string? FormulaEnd()
    {
        var rest = _line.AsSpan(_next);
        var (end, which) = rest.StartsWith("$$") && !rest.StartsWith("$$$") ? ("$$", 0) : rest.StartsWith("\\[") ? ("\\]", 1) : ("", 0);
        if (end.Length == 0 || rest[2..].Contains(end, StringComparison.Ordinal) || _number < _unended[which]) return null;
        var number = _number;
        for (var from = _rest; from < _text.Length;)
        {
            var length = _text.AsSpan(from).IndexOfAny('\r', '\n');
            var line = length < 0 ? _text.AsSpan(from) : _text.AsSpan(from, length);
            number++;
            if (line.TrimStart(" \t>").IsEmpty) break;
            if (line.IndexOf(end, StringComparison.Ordinal) is >= 0 and var at)
            {
                if (IsMark(line[(at + 2)..].Trim())) return end;
                break;
            }
            from += length < 0 ? line.Length : length + (_text[from + length] == '\r' && from + length + 1 < _text.Length && _text[from + length + 1] == '\n' ? 2 : 1);
        }
        _unended[which] = number;
        return null;

        static bool IsMark(ReadOnlySpan<char> tail) => tail.IsEmpty || tail is ['.' or ',' or ';' or ':'];
    }

    /// <summary>The name of the note that begins here: <c>[^name]: text</c>.</summary>
    private string? NoteName()
    {
        if (!_line.AsSpan(_next).StartsWith("[^")) return null;
        var from = _next + 2;
        var length = _line.AsSpan(from).IndexOfAny("] \t");
        return length > 0 && from + length + 1 < _line.Length && _line[from + length] == ']' && _line[from + length + 1] == ':' ? _line.Substring(from, length) : null;
    }

    private bool IsBreak()
    {
        var mark = _line[_next];
        if (mark is not ('*' or '-' or '_')) return false;
        var count = 0;
        for (var i = _next; i < _line.Length; i++)
            if (_line[i] == mark) count++;
            else if (_line[i] is not (' ' or '\t')) return false;
        return count >= 3;
    }

    private (char Mark, bool Ordered, int Number, int Indent)? ReadMark(Node container)
    {
        var (after, number, ordered) = (_next, 1, false);
        if (_line[after] is '*' or '+' or '-') after++;
        else
        {
            while (after < _line.Length && char.IsAsciiDigit(_line[after])) after++;
            if (after == _next || after - _next > 9 || after == _line.Length || _line[after] is not ('.' or ')')) return null;
            (number, ordered) = (int.Parse(_line.AsSpan(_next, after - _next), System.Globalization.CultureInfo.InvariantCulture), true);
            after++;
        }
        if (after < _line.Length && !SpaceAt(after)) return null;
        // In the middle of a paragraph only a list that cannot be a number at the start of a line by chance.
        if (container.Kind == Kind.Paragraph && (IsEmpty(after) || ordered && number != 1)) return null;
        var mark = _line[after - 1];
        var (before, wide) = (_indent, after - _next);
        SkipSpaces();
        Skip(wide);
        Look();
        var spaces = _blank || _indent > 4 ? 1 : _indent; // with more of them the item begins with code
        Skip(spaces, columns: true);
        return (mark, ordered, number, before + wide + spaces);
    }

    private Node Add(Kind kind, Node parent)
    {
        while (!CanHold(parent.Kind, kind))
        {
            Close(parent);
            parent = parent.Parent!;
        }
        var node = new Node(kind, parent) { Start = _number, End = _number };
        parent.Kids.Add(node);
        return _tip = node;
    }

    private static bool CanHold(Kind parent, Kind kid) => parent switch
    {
        Kind.Document or Kind.Quote or Kind.Item or Kind.Note => kid != Kind.Item,
        Kind.List => kid == Kind.Item,
        _ => false,
    };

    private void AddLine(Node node)
    {
        if (node.Kind == Kind.Paragraph) SkipSpaces();
        node.LastLine = node.Text.Length;
        if (_partly)
        {
            _at++; // the rest of a tab
            node.Text.Append(' ', 4 - _column % 4);
        }
        node.Text.Append(_line, Math.Min(_at, _line.Length), Math.Max(0, _line.Length - _at));
        node.Text.Append('\n');
        if (_blank && node is { Kind: Kind.Code, Fence: null }) return;
        (node.End, node.Filled) = (_number, node.Text.Length);
    }

    private void Close(Node node)
    {
        node.Open = false;
        if (_tip == node) _tip = node.Parent ?? node;
        switch (node.Kind)
        {
            case Kind.Paragraph:
                if (_extended && node.Parent is { Kind: Kind.Item } item && item.Kids[0] == node && item.Start == node.Start) TakeBox(node.Text, item);
                TakeLinks(node);
                break;
            case Kind.Code when node.Fence is null:
                node.Text.Length = node.Filled; // empty lines at the end do not belong to it
                break;
            case Kind.List:
                node.Loose = IsLoose(node);
                break;
        }
        if (node.Kids.Count > 0) node.End = Math.Max(node.End, node.Kids[^1].End);
    }

    /// <summary>Whether there is an empty line between two items, or between two blocks right in one of them.</summary>
    private static bool IsLoose(Node list) => Apart(list.Kids) || list.Kids.Exists(item => Apart(item.Kids));

    private static bool Apart(List<Node> nodes)
    {
        for (var i = 1; i < nodes.Count; i++) if (nodes[i].Start > nodes[i - 1].End + 1) return true;
        return false;
    }

    /// <summary>Takes what names of links stand for from the start of a paragraph.</summary>
    private void TakeLinks(Node paragraph)
    {
        if (paragraph.Text.Length == 0) return;
        if (paragraph.Text[0] != '[')
        {
            Trim(paragraph.Text);
            return;
        }
        var text = paragraph.Text.ToString();
        var at = 0;
        while (at < text.Length && text[at] == '[' && LinkRules.Definition(text, at) is { } found)
        {
            Links.TryAdd(found.Name, (found.Target, found.Title));
            at = found.End;
        }
        paragraph.Text.Remove(0, at);
        Trim(paragraph.Text);
    }

    /// <summary>Takes the brackets that say whether something is done: <c>[ ]</c> or <c>[x]</c> with a space after them.</summary>
    private static void TakeBox(StringBuilder text, Node item)
    {
        if (text.Length < 4 || text[0] != '[' || text[1] is not (' ' or 'x' or 'X') || text[2] != ']' || text[3] is not (' ' or '\t')) return;
        var words = 4;
        while (words < text.Length && text[words] is ' ' or '\t') words++;
        item.Done = text[1] != ' ';
        text.Remove(0, words);
    }

    private static void Trim(StringBuilder text)
    {
        while (text.Length > 0 && text[^1] is ' ' or '\t' or '\n') text.Length--;
    }

    private void Row(Node table)
    {
        var cells = Cells(_line.AsSpan(_next), table.Columns.Length);
        if (cells.Count > table.Columns.Length)
        {
            cells.RemoveAt(table.Columns.Length);
            table.Longer.Add(_number);
        }
        table.Rows.Add([.. cells]);
        table.End = _number;
    }

    /// <summary>The columns of a table from the line of dashes under its header.</summary>
    private static Align?[]? Columns(ReadOnlySpan<char> line)
    {
        var text = line.Trim(" \t");
        if (text.IndexOf('|') < 0 && text.IndexOf(':') < 0 || text.ContainsAnyExcept("|-: \t")) return null;
        var cells = Cells(text, MostColumns);
        if (cells.Count is 0 or > MostColumns) return null;
        var columns = new Align?[cells.Count];
        for (var i = 0; i < columns.Length; i++)
        {
            var cell = cells[i];
            bool left = cell.StartsWith(':'), right = cell.Length > 1 && cell.EndsWith(':');
            var dashes = cell.AsSpan((left ? 1 : 0)..^(right ? 1 : 0));
            if (dashes.Length == 0 || dashes.ContainsAnyExcept('-')) return null;
            columns[i] = (left, right) switch { (true, true) => Align.Centre, (false, true) => Align.Right, (true, false) => Align.Left, _ => null };
        }
        return columns;
    }

    /// <summary>The cells of a row, and one more when there are more than so many. A bar after a backslash belongs to the text, even in code.</summary>
    private static List<string> Cells(ReadOnlySpan<char> line, int most)
    {
        var text = line.Trim(" \t\n");
        var cells = new List<string>();
        if (text is "|") return cells;
        if (text.StartsWith("|")) text = text[1..];
        var cell = new StringBuilder();
        var open = true;
        for (var i = 0; i < text.Length && cells.Count <= most; i++)
        {
            open = true;
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '|') cell.Append(text[++i]);
            else if (text[i] == '\\' && i + 1 < text.Length) cell.Append(text[i]).Append(text[++i]);
            else if (text[i] == '|')
            {
                cells.Add(cell.ToString().Trim(' ', '\t'));
                cell.Clear();
                open = false;
            }
            else cell.Append(text[i]);
        }
        if (open) cells.Add(cell.ToString().Trim(' ', '\t'));
        return cells;
    }
}
