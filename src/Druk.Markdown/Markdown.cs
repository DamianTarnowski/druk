using System.Globalization;
using System.Text;
using Druk.Marked;

namespace Druk;

/// <summary>Reads Markdown into blocks of a document.</summary>
public static class Markdown
{
    private static readonly Func<int, string> Brackets = number => number.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>
    /// The blocks that a text in Markdown stands for: headings, paragraphs, lists, quotes, code, tables and links as CommonMark and GitHub understand them. Every text is
    /// Markdown, so this never fails. HTML is not understood: its tags are printed as they stand, but for <c>&lt;br&gt;</c>, which ends a line, <c>&lt;sup&gt;</c> and <c>&lt;sub&gt;</c>, and comments, which are
    /// left out. The comment <c>&lt;!-- pagebreak --&gt;</c> between other blocks begins a new page. Notes, <c>[^name]</c>, stand at the foot of the page.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="look">How the blocks look.</param>
    public static IReadOnlyList<Block> Read(string text, MarkdownLook? look = null) => Read(text, look, out _);

    /// <summary>Reads Markdown like <see cref="Read(string, MarkdownLook?)"/>, and tells what of it is not in the blocks.</summary>
    /// <param name="text">The text.</param>
    /// <param name="look">How the blocks look.</param>
    /// <param name="losses">One sentence for every link that is only text, every picture of which there is only its description, every row of a table with cells that were
    /// left out, every formula that could not be set and every note that nothing refers to, with the number of the line. Whoever or whatever wrote the text can mend it.</param>
    public static IReadOnlyList<Block> Read(string text, MarkdownLook? look, out IReadOnlyList<string> losses)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (root, links, notes) = BlockReader.Read(text, extended: true, look?.Formulas is not null);
        var writer = new Writer(look ?? new(), links, notes);
        writer.Prepare(root);
        losses = writer.Losses;
        return writer.All(root);
    }

    /// <summary>
    /// Reads a text in which only emphasis, code, links and the like are Markdown: the words of a heading, a cell of a table, a field of a form. Whatever makes a block at
    /// the beginning of a line, such as <c>#</c>, <c>-</c> or <c>1.</c>, is text here, so <c>2026. That was a year</c> stays as it is.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="look">How it looks.</param>
    /// <param name="losses">One sentence for every link that is only text, every picture of which there is only its description and every formula that could not be set.</param>
    public static IReadOnlyList<Inline> ReadInline(string text, MarkdownLook? look, out IReadOnlyList<string> losses)
    {
        ArgumentNullException.ThrowIfNull(text);
        var writer = new Writer(look ?? new(), [], []);
        losses = writer.Losses;
        return writer.Line(text.Replace('\0', '\uFFFD').ReplaceLineEndings("\n"));
    }

    /// <summary>Reads a text like <see cref="ReadInline(string, MarkdownLook?, out IReadOnlyList{string})"/>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="look">How it looks.</param>
    public static IReadOnlyList<Inline> ReadInline(string text, MarkdownLook? look = null) => ReadInline(text, look, out _);

    private sealed class Writer(MarkdownLook look, Dictionary<string, (string Target, string? Title)> links, Dictionary<string, Node> notes)
    {
        private readonly Dictionary<string, Node> _headings = new(StringComparer.Ordinal); // by the names that links use
        private readonly Dictionary<string, int> _times = new(StringComparer.Ordinal); // how often each of them came
        private readonly HashSet<string> _wanted = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Piece>> _cells = new(StringComparer.Ordinal);
        private readonly Dictionary<Node, string> _names = [];
        private readonly TextStyle?[] _styles = new TextStyle?[24];
        private readonly Dictionary<Node, Footnote> _notes = [];
        private readonly Dictionary<string, Inline?> _others = new(StringComparer.Ordinal); // what names stand for that no note has
        private int _line; // that is being written, or 0 when there is only one
        private bool _inNote;
        private readonly Func<int, string> _bullet = _ => look.Bullet;

        public List<string> Losses { get; } = [];

        private void Lose(string what) => Losses.Add(_line == 0 ? what : FormattableString.Invariant($"Line {_line}: {what}"));

        public List<Inline> Line(string text) => Inlines(Pieces(text));

        private bool Stands(string name)
        {
            if (!_others.TryGetValue(name, out var said)) _others[name] = said = look.Note!(name);
            return said is not null;
        }

        /// <summary>Reads the text of all leaves, to know which headings links lead to.</summary>
        public void Prepare(Node node)
        {
            if (node.Kind is Kind.Paragraph or Kind.Heading) node.Pieces = Pieces(node.Text.ToString());
            foreach (var row in node.Rows) foreach (var cell in row) if (!_cells.ContainsKey(cell)) _cells[cell] = Pieces(cell);
            if (node.Kind == Kind.Heading)
            {
                var name = Name(node.Pieces);
                var times = _times[name] = _times.GetValueOrDefault(name) + 1;
                _headings.TryAdd(times == 1 ? name : FormattableString.Invariant($"{name}-{times - 1}"), node);
            }
            foreach (var kid in node.Kids) Prepare(kid);
            if (node.Kind != Kind.Document) return;
            foreach (var (name, heading) in _headings) if (_wanted.Contains(name)) _names[heading] = look.IdPrefix + name;
        }

        private List<Piece> Pieces(string text)
        {
            var pieces = InlineReader.Read(text, links, notes, extended: true, look.Formulas is not null, look.Note is null ? null : Stands);
            foreach (var piece in pieces) if (piece.Mark == Mark.OpenLink && piece.Value.StartsWith('#')) _wanted.Add(Uri.UnescapeDataString(piece.Value[1..]).ToLowerInvariant());
            return pieces;
        }

        /// <summary>The name GitHub gives a heading: its letters and digits, with hyphens for spaces.</summary>
        private static string Name(List<Piece> pieces)
        {
            var name = new StringBuilder();
            foreach (var piece in pieces)
                if (piece.Mark is Mark.Text or Mark.Code or Mark.Formula or Mark.AloneFormula)
                {
                    foreach (var c in piece.Value) if (char.IsLetterOrDigit(c) || c is '-' or '_' || char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) name.Append(char.ToLowerInvariant(c)); else if (c == ' ') name.Append('-');
                }
                else if (piece.Mark is Mark.SoftBreak or Mark.HardBreak) name.Append('-');
            return name.ToString();
        }

        public List<Block> All(Node root)
        {
            var blocks = Blocks(root);
            foreach (var note in notes.Values)
            {
                if (_notes.ContainsKey(note)) continue;
                _line = note.Start;
                Lose($"Nothing refers to the note '{note.Info}', so it is left out.");
            }
            return blocks;
        }

        private List<Block> Blocks(Node node)
        {
            var blocks = new List<Block>(node.Kids.Count);
            foreach (var kid in node.Kids) if (Make(kid) is { } block) blocks.Add(block);
            return blocks;
        }

        private Block? Make(Node node)
        {
            _line = node.Start;
            switch (node.Kind)
            {
                case Kind.Paragraph:
                    if (node.Pieces.Count == 0) return null;
                    return Picture(node.Pieces) ?? (node.Pieces.Exists(piece => piece.Mark == Mark.AloneFormula) ? Apart(node.Pieces) : new Paragraph(Inlines(node.Pieces)));
                case Kind.Formula:
                    var source = node.Text.ToString().Trim();
                    var opening = node.Info == "$$" ? "$$" : "\\[";
                    if (node.Done == true && source.Length > 0 && Formula(source, opening, alone: true) is { } set) return set.Drawing with { Align = Align.Centre };
                    return new Paragraph(opening + "\n" + source + (node.Done == true ? "\n" + node.Info : ""));
                case Kind.Heading:
                    var level = Math.Clamp(look.FirstLevel, 1, 6) + node.Number - 1;
                    var words = Inlines(node.Pieces);
                    return words.Count == 0 ? null : new Heading(Math.Min(6, level), words) { Id = _names.GetValueOrDefault(node) };
                case Kind.Code when node.Fence is not null && look.Fenced?.Invoke(node.Info, node.Text.ToString()) is { } other:
                    return other;
                case Kind.Code:
                    return new Frame(new Paragraph(Kept(node.Text.ToString().TrimEnd('\n'))) { Style = Letters(look.Code, false, false, false) }) { Background = look.CodeBackground, Padding = look.CodeBackground is null ? new Sides() : new Sides(8, 6) };
                case Kind.Html:
                    if (node.Parent!.Kind == Kind.Document && IsPageBreak(node.Text.ToString())) return new PageBreak();
                    var html = Uncommented(node.Text.ToString()).Trim();
                    return html.Length == 0 ? null : new Paragraph(html);
                case Kind.Break:
                    return new Rule(look.Rule);
                case Kind.Quote:
                    var quoted = Blocks(node);
                    return quoted.Count == 0 ? null : new Frame(new Column([.. quoted]) { Gap = look.Gap, Style = look.Quote }) { LeftBar = look.QuoteBar, Padding = new(10, 2, 0, 2) };
                case Kind.List:
                    return new List([.. node.Kids.Select(Item)])
                    {
                        Marker = Marker(node),
                        Start = node.Ordered ? node.Number : 1,
                        Gap = node.Loose ? look.Gap : Math.Min(2, look.Gap),
                    };
                case Kind.Table:
                    return Table(node);
                default:
                    return null;
            }
        }

        /// <summary>A formula, or null when it has to stay as it was written.</summary>
        private InlineDrawing? Formula(string source, string opening, bool alone)
        {
            if (look.Formulas!(source, alone, out var problem) is { } formula) return formula;
            Lose($"The formula '{opening}{(source.Length > 60 ? source[..60] + "…" : source)}{Closing(opening)}' is printed as it was written. {problem}".TrimEnd());
            return null;
        }

        private static string Closing(string opening) => opening switch { "\\(" => "\\)", "\\[" => "\\]", "$`" => "`$", _ => opening };

        /// <summary>A paragraph in which formulas have lines of their own: they stand between its parts.</summary>
        private Block? Apart(List<Piece> pieces)
        {
            var (blocks, part, depth) = (new List<Block>(), new List<Piece>(), 0);
            foreach (var piece in pieces)
            {
                if (piece.Mark is Mark.OpenEmphasis or Mark.OpenStrong or Mark.OpenStrike or Mark.OpenLink or Mark.OpenImage) depth++;
                else if (piece.Mark is Mark.CloseEmphasis or Mark.CloseStrong or Mark.CloseStrike or Mark.CloseLink or Mark.CloseImage) depth--;
                if (piece.Mark != Mark.AloneFormula || depth > 0) part.Add(piece);
                else if (Formula(piece.Value, piece.Title!, alone: true) is not { } formula) part.Add(new(Mark.Text, piece.Title + piece.Value + Closing(piece.Title!)));
                else
                {
                    Say();
                    blocks.Add(formula.Drawing with { Align = Align.Centre });
                }
            }
            Say();
            return blocks.Count == 1 ? blocks[0] : new Column([.. blocks]) { Gap = look.Gap };

            void Say()
            {
                while (part.Count > 0 && part[0].Mark is Mark.SoftBreak or Mark.HardBreak) part.RemoveAt(0);
                while (part.Count > 0 && part[^1].Mark is Mark.SoftBreak or Mark.HardBreak) part.RemoveAt(part.Count - 1);
                if (part.Count > 0 && part[0].Mark == Mark.Text) part[0] = part[0] with { Value = part[0].Value.TrimStart(' ') };
                if (part.Count > 0 && part[^1].Mark == Mark.Text) part[^1] = part[^1] with { Value = part[^1].Value.TrimEnd(' ') };
                if (part.Count > 0 && Inlines(part) is { Count: > 0 } words) blocks.Add(new Paragraph(words));
                part.Clear();
            }
        }

        private Func<int, string> Marker(Node list)
        {
            var usual = !list.Ordered ? _bullet : list.Mark == ')' ? Brackets : List.Numbers;
            if (!list.Kids.Exists(item => item.Done is not null)) return usual;
            var tasks = list.Kids.ConvertAll(item => item.Done);
            var first = list.Ordered ? list.Number : 1;
            return number =>
            {
                if (number < first || number - first >= tasks.Count || tasks[number - first] is not { } done) return usual(number);
                var box = done ? look.Tasks.Done : look.Tasks.Open;
                return list.Ordered ? $"{usual(number)} {box}" : box;
            };
        }

        private Block Item(Node item)
        {
            var blocks = Blocks(item);
            return blocks.Count switch { 0 => new Paragraph(), 1 => blocks[0], _ => new Column([.. blocks]) { Gap = item.Parent!.Loose ? look.Gap : Math.Min(2, look.Gap) } };
        }

        private Table Table(Node node)
        {
            var line = node.Start;
            foreach (var longer in node.Longer) Losses.Add(FormattableString.Invariant($"Line {longer}: The row has more cells than the table has columns, and the last of them are left out."));
            var table = new Table([.. node.Columns.Select(align => new TableColumn(Width.Auto, align ?? Align.Left))])
            {
                Header = [Row(node.Rows[0])],
                Rows = [.. node.Rows.Skip(1).Select(Row)],
                HeaderLine = new(0.8, Colour.Grey(120)),
                RowLine = new(0.4, Colour.Grey(210)),
            };
            return look.Table?.Invoke(table) ?? table;

            TableRow Row(string[] cells)
            {
                (_line, line) = (line, line + (line == node.Start ? 2 : 1)); // below the header stands the line of dashes
                var row = new List<Cell>(cells.Length + 1);
                foreach (var cell in cells) row.Add(new(cell.Length == 0 ? null : Picture(_cells[cell]) ?? new Paragraph(Inlines(_cells[cell]))));
                if (cells.Length < node.Columns.Length) row.Add(new((Block?)null) { Columns = node.Columns.Length - cells.Length });
                return new([.. row]);
            }
        }

        /// <summary>The picture, when there is nothing but one.</summary>
        private Block? Picture(List<Piece> pieces)
        {
            if (look.Picture is null || pieces.Count < 2 || pieces[0].Mark != Mark.OpenImage || pieces.FindIndex(piece => piece.Mark == Mark.CloseImage) != pieces.Count - 1) return null;
            return look.Picture(pieces[0].Value, About(pieces));
        }

        /// <summary>The words that describe a picture.</summary>
        private static string About(IEnumerable<Piece> pieces) =>
            string.Concat(pieces.Where(piece => piece.Mark is Mark.Text or Mark.Code or Mark.SoftBreak).Select(piece => piece.Mark == Mark.SoftBreak ? " " : piece.Value));

        private List<Inline> Inlines(List<Piece> pieces)
        {
            var (all, inside) = (new List<Inline>(), new List<Inline>());
            var into = all;
            var text = new StringBuilder();
            TextScript? script = null;
            int bold = 0, italic = 0, struck = 0, pictures = 0, links = 0, outer = 0, done = 0;
            string? target = null;
            var tags = Scripts(pieces);
            foreach (var (place, piece) in pieces.Index())
            {
                if (place < done) continue;
                switch (piece.Mark)
                {
                    case Mark.Text: text.Append(piece.Value); break;
                    case Mark.SoftBreak: text.Append(' '); break;
                    case Mark.HardBreak: text.Append('\n'); break;
                    case Mark.Html:
                        if (IsLineBreak(piece.Value)) text.Append('\n');
                        else if (tags?.TryGetValue(place, out var now) == true)
                        {
                            Say();
                            script = now;
                        }
                        else if (!piece.Value.StartsWith("<!--", StringComparison.Ordinal)) text.Append(piece.Value);
                        break;
                    case Mark.Code:
                        Say();
                        if (piece.Value.Length > 0) into.Add(new Text(piece.Value, Letters(look.Code, bold > 0, italic > 0, struck > 0) with { Script = script }));
                        break;
                    case Mark.Formula or Mark.AloneFormula:
                        if (pictures > 0) text.Append(piece.Value);
                        else if (Formula(piece.Value, piece.Title!, piece.Mark == Mark.AloneFormula) is not { } formula) text.Append(piece.Title).Append(piece.Value).Append(Closing(piece.Title!));
                        else
                        {
                            Say();
                            into.Add(formula);
                        }
                        break;
                    case Mark.OpenStrong: Say(); bold++; break;
                    case Mark.CloseStrong: Say(); bold--; break;
                    case Mark.OpenEmphasis: Say(); italic++; break;
                    case Mark.CloseEmphasis: Say(); italic--; break;
                    case Mark.OpenStrike: Say(); struck++; break;
                    case Mark.CloseStrike: Say(); struck--; break;
                    case Mark.Note when pictures == 0:
                        Say();
                        var known = notes.TryGetValue(LinkRules.Folded(piece.Value), out var node);
                        if (_inNote && (known || _others[piece.Value] is Footnote)) text.Append($"[^{piece.Value}]"); // a note cannot stand in another
                        else into.Add(known ? Note(node!) : _others[piece.Value]!);
                        break;
                    case Mark.OpenImage:
                        if (pictures == 0 && look.InlinePicture is { } find)
                        {
                            var (end, depth) = (place, 0);
                            do depth += pieces[end].Mark switch { Mark.OpenImage => 1, Mark.CloseImage => -1, _ => 0 };
                            while (depth > 0 && ++end < pieces.Count);
                            if (find(piece.Value, About(pieces.Take(place..end))) is { } shown)
                            {
                                Say();
                                into.Add(shown);
                                done = end + 1;
                                break;
                            }
                        }
                        if (pictures++ == 0) Lose($"Of the picture '{piece.Value}' there is only its description.");
                        break;
                    case Mark.CloseImage: pictures--; break;
                    case Mark.OpenLink when pictures == 0:
                        Say();
                        links++;
                        if (target is not null) break; // a link in a link is only text
                        target = Reached(piece.Value);
                        if (target is null) Lose($"The link to '{piece.Value}' is only text. Links lead to addresses with http, https, mailto or tel, and to headings of the same text.");
                        else (into, outer) = (inside = [], links);
                        break;
                    case Mark.CloseLink when pictures == 0:
                        Say();
                        if (links-- != outer) break;
                        if (inside.Count > 0) all.Add(new Link(target!, [.. inside]) { Style = look.Link });
                        (into, target, outer) = (all, null, 0);
                        break;
                }
            }
            Say();
            return all;

            void Say()
            {
                if (text.Length == 0) return;
                var which = (bold > 0 ? 1 : 0) + (italic > 0 ? 2 : 0) + (struck > 0 ? 4 : 0) + 8 * (int)(script ?? TextScript.Normal);
                into.Add(new Text(text.ToString(), which == 0 ? null : _styles[which] ??= new() { Bold = bold > 0 ? true : null, Italic = italic > 0 ? true : null, Strike = struck > 0 ? true : null, Script = script }));
                text.Clear();
            }
        }

        /// <summary>The note at the foot of the page, one however many places refer to it. Only text can stand there.</summary>
        private Footnote Note(Node node)
        {
            if (_notes.TryGetValue(node, out var note)) return note;
            var line = _line;
            _inNote = true;
            var content = new List<Inline>();
            Add(node);
            (_inNote, _line) = (false, line);
            return _notes[node] = new(content);

            void Add(Node part)
            {
                _line = part.Start;
                var text = part.Kind switch
                {
                    Kind.Paragraph or Kind.Heading => Inlines(part.Pieces),
                    Kind.Code => [new Text(Kept(part.Text.ToString().TrimEnd('\n')), Letters(look.Code, false, false, false))],
                    _ => null,
                };
                if (part.Kind is Kind.Table or Kind.Html or Kind.Break) Lose("Only text can stand in a note, so this is left out of it.");
                if (text is { Count: > 0 })
                {
                    if (content.Count > 0) content.Add("\n");
                    if (part.Parent is { Kind: Kind.Item } item && item.Kids[0] == part) content.Add(new Text((item.Parent!.Ordered ? "" : look.Bullet) + "\u00A0"));
                    content.AddRange(text);
                }
                foreach (var kid in part.Kids) Add(kid);
            }
        }

        /// <summary>Where a link may lead in a document: to an address, or to a heading of the same text. Others are only text.</summary>
        private string? Reached(string target)
        {
            if (!target.StartsWith('#')) return Link.IsAddress(target) ? target : null;
            return _headings.TryGetValue(Uri.UnescapeDataString(target[1..]).ToLowerInvariant(), out var heading) && _names.TryGetValue(heading, out var name) ? "#" + name : null;
        }

        /// <summary>The look of code, bold or italic only when its typeface is.</summary>
        private static TextStyle Letters(TextStyle code, bool bold, bool italic, bool struck)
        {
            if (struck) code = code with { Strike = code.Strike ?? true };
            if (code.Font is not { } font) return bold || italic ? code with { Bold = code.Bold ?? (bold ? true : null), Italic = code.Italic ?? (italic ? true : null) } : code;
            return code with { Bold = code.Bold ?? (font.Bold is null ? false : bold ? true : null), Italic = code.Italic ?? (font.Italic is null || font.BoldItalic is null ? false : italic ? true : null) };
        }

        /// <summary>Code with spaces that stay where they are.</summary>
        private static string Kept(string code)
        {
            var kept = new StringBuilder(code.Length);
            var column = 0;
            foreach (var c in code)
                if (c == '\t') for (var i = 4 - column % 4; i > 0; i--, column++) kept.Append('\u00A0');
                else
                {
                    kept.Append(c == ' ' && (column == 0 || kept[^1] is ' ' or '\u00A0') ? '\u00A0' : c);
                    column = c == '\n' ? 0 : column + 1;
                }
            return kept.ToString();
        }

        private static bool IsPageBreak(string html) => html.AsSpan().Trim() is var text && text.StartsWith("<!--") && text.EndsWith("-->") && text.Length > 6 && text[4..^3].Trim().Equals("pagebreak", StringComparison.OrdinalIgnoreCase);

        private static bool IsLineBreak(string tag) => tag.StartsWith("<br", StringComparison.OrdinalIgnoreCase) && tag.AsSpan(3).Trim(" \t\n/>").Length == 0;

        /// <summary>
        /// The tags that raise or lower what stands between them, by their places, and how text stands from each on. Nothing when there are none. A tag without its other
        /// half, or with anything else in it, is not among them.
        /// </summary>
        private static Dictionary<int, TextScript?>? Scripts(List<Piece> pieces)
        {
            SortedDictionary<int, TextScript?>? found = null; // a tag that ends something has none
            List<(int Place, TextScript Script)>? open = null;
            foreach (var (place, piece) in pieces.Index())
            {
                if (piece.Mark != Mark.Html || piece.Value.Length is not (5 or 6)) continue;
                switch (piece.Value.ToLowerInvariant())
                {
                    case "<sup>": (open ??= []).Add((place, TextScript.Superscript)); break;
                    case "<sub>": (open ??= []).Add((place, TextScript.Subscript)); break;
                    case "</sup>": Close(TextScript.Superscript); break;
                    case "</sub>": Close(TextScript.Subscript); break;
                }

                void Close(TextScript script)
                {
                    if (open?.FindLastIndex(one => one.Script == script) is not (>= 0 and var which)) return;
                    (found ??= [])[open[which].Place] = script;
                    found[place] = null;
                    open.RemoveRange(which, open.Count - which);
                }
            }
            if (found is null) return null;
            var (now, around) = (new Dictionary<int, TextScript?>(), new Stack<TextScript?>());
            around.Push(null);
            foreach (var (place, script) in found)
            {
                if (script is null) around.Pop();
                else around.Push(script);
                now[place] = around.Peek();
            }
            return now;
        }

        private static string Uncommented(string html)
        {
            var text = new StringBuilder();
            for (var at = 0; ;)
            {
                var start = html.IndexOf("<!--", at, StringComparison.Ordinal);
                text.Append(html, at, (start < 0 ? html.Length : start) - at);
                var end = start < 0 ? -1 : html.IndexOf("-->", start, StringComparison.Ordinal);
                if (end < 0) return text.ToString();
                at = end + 3;
            }
        }
    }
}
