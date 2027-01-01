using Druk.Layout;

namespace Druk.Versions;

/// <summary>
/// Makes a document out of another one by going through all that is in it. What stays as it is remains the same object, and one object that stands in many places is
/// looked at once, so the work never grows beyond what the document takes in memory.
/// </summary>
internal abstract class Rewriter
{
    private readonly Dictionary<object, object?> _known = new(ReferenceEqualityComparer.Instance);
    private int _depth;

    public Document Write(Document document) => document with
    {
        Style = Style(document.Style ?? new()) ?? new(),
        Body = Blocks(document.Body),
        Page = Setup(document.Page),
    };

    /// <summary>Whether something with this style stays at all.</summary>
    protected virtual bool Keeps(TextChange? change) => true;

    /// <summary>Another one that does the same and remembers nothing. Footers of tables are made while the document is printed, maybe several times at once.</summary>
    protected abstract Rewriter Anew();

    /// <summary>What becomes of a style. One that says nothing any more is none.</summary>
    protected virtual TextStyle? Style(TextStyle? style) => style;

    protected virtual TextChange? Change(TextChange? change) => change;

    /// <summary>Puts what becomes of a piece of text, if anything, behind the others.</summary>
    protected virtual void Add(Inline inline, List<Inline> to)
    {
        var made = Inside(inline);
        if (made is not Link { Content.Count: 0 } || ReferenceEquals(made, inline)) to.Add(made); // a link in which nothing is left goes with it
    }

    /// <summary>What becomes of a block, or nothing when it goes.</summary>
    public virtual Block? Block(Block? block)
    {
        if (block is null || _depth >= Builder.Deepest) return block; // too deep is refused when it is laid out
        if (_known.TryGetValue(block, out var known)) return (Block?)known;
        _depth++;
        var made = Keeps(Builder.ChangeOf(block)) ? Make(block) : null;
        _depth--;
        _known[block] = made;
        return made;
    }

    private Block Make(Block block)
    {
        switch (block)
        {
            case Paragraph paragraph:
                return Style(paragraph.Style) is var own && Inlines(paragraph.Content) is var words && Same(own, paragraph.Style) && Same(words, paragraph.Content) ? block : paragraph with { Content = words, Style = own };
            case Heading heading:
                return Style(heading.Style) is var level && Inlines(heading.Content) is var title && Same(level, heading.Style) && Same(title, heading.Content) ? block : heading with { Content = title, Style = level };
            case Column column:
                return Style(column.Style) is var one && Blocks(column.Blocks) is var under && Same(one, column.Style) && Same(under, column.Blocks) ? block : column with { Blocks = under, Style = one };
            case MultiColumn columns:
                return Style(columns.Style) is var many && Blocks(columns.Blocks) is var beside && Same(many, columns.Style) && Same(beside, columns.Blocks) ? block : columns with { Blocks = beside, Style = many };
            case List list:
                return Style(list.Style) is var items && Blocks(list.Items) is var all && Same(items, list.Style) && Same(all, list.Items) ? block : list with { Items = all, Style = items };
            case FirstThatFits choice:
                return Blocks(choice.Variants) is var variants && Same(variants, choice.Variants) ? block : choice with { Variants = variants.Count == 0 ? [new Column()] : variants };
            case Frame frame:
                return Style(frame.Style) is var framed && Block(frame.Content) is var content && Same(framed, frame.Style) && Same(content, frame.Content) ? block : frame with { Content = content ?? new Column(), Style = framed };
            case Row row:
                return Map(row.Items, item => item is null || Block(item.Content) is var part && Same(part, item.Content) ? item! : item with { Content = part ?? new Column() }) is var parts && Same(parts, row.Items) ? block : row with { Items = parts };
            case Table table:
                return Rows(table);
            default:
                return block;
        }
    }

    private Block Rows(Table table)
    {
        if (table.Columns.Any(column => column?.Style?.Change is { } change && !ReferenceEquals(Change(change), change)))
        {
            // What a column says of its cells is said of each of them, because no column goes: its header and its width stay.
            var (its, foot) = (table, table.Footer);
            table = table with
            {
                Columns = [.. table.Columns.Select(column => column?.Style?.Change is null ? column! : column with { Style = column.Style with { Change = null } })],
                Rows = TableBuilder.Signed(its, table.Rows),
                Footer = foot is null ? null : part => TableBuilder.Signed(its, foot(part) ?? []),
            };
        }
        var (header, rows, _) = (Rows(table.Header, out _), Rows(table.Rows, out var kept), 0);
        var style = Style(table.Style);
        var (over, below) = (Style(table.HeaderStyle), Style(table.FooterStyle));
        if (table.Footer is null && Same(header, table.Header) && Same(rows, table.Rows) && Same(style, table.Style) && Same(over, table.HeaderStyle) && Same(below, table.FooterStyle)) return table;
        var footer = table.Footer;
        return table with
        {
            Header = header,
            Rows = rows,
            Style = style,
            HeaderStyle = over ?? new(),
            FooterStyle = below ?? new(),
            Footer = footer is null ? null : part => Anew().Rows(footer(kept is null ? part : new(Place(part.First), Place(part.End), part.IsLast)), out _),
        };

        // The rows that are gone belong to the part before them, except at the very end.
        int Place(int row) => row >= kept.Length ? table.Rows.Count : row <= 0 ? 0 : kept[row];
    }

    /// <summary>The rows that stay.</summary>
    /// <param name="rows">All rows.</param>
    /// <param name="kept">Where each of them stood, or nothing when all stay.</param>
    public IReadOnlyList<TableRow> Rows(IReadOnlyList<TableRow> rows, out int[]? kept)
    {
        var stays = new List<int>(rows.Count);
        var made = new List<TableRow>(rows.Count);
        var same = true;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row is not null && !Keeps(row.Style?.Change)) continue;
            stays.Add(i);
            made.Add(row is null ? null! : Row(row));
            same &= ReferenceEquals(made[^1], row);
        }
        kept = made.Count == rows.Count ? null : [.. stays];
        return same && kept is null ? rows : Fixed<TableRow>.Of(made);
    }

    protected virtual TableRow Row(TableRow row)
    {
        if (_known.TryGetValue(row, out var known)) return (TableRow)known!;
        var style = Style(row.Style);
        var cells = Map(row.Cells, cell =>
        {
            if (cell is null) return cell!;
            if (!Keeps(cell.Style?.Change)) return cell with { Content = null, Style = null };
            return Style(cell.Style) is var own && Block(cell.Content) is var content && Same(own, cell.Style) && Same(content, cell.Content) ? cell : cell with { Content = content, Style = own };
        });
        var made = Same(style, row.Style) && Same(cells, row.Cells) ? row : row with { Cells = cells, Style = style };
        _known[row] = made;
        return made;
    }

    private PageSetup Setup(PageSetup? setup)
    {
        if (setup is null) return null!;
        if (_known.TryGetValue(setup, out var known)) return (PageSetup)known!;
        Block?[] before = [setup.Header, setup.Footer, setup.FirstHeader, setup.FirstFooter, setup.EvenHeader, setup.EvenFooter, setup.Background, setup.FirstBackground];
        var after = Array.ConvertAll(before, Block);
        var made = before.AsSpan().SequenceEqual(after, ReferenceEqualityComparer.Instance) ? setup : setup with
        {
            Header = after[0],
            Footer = after[1],
            FirstHeader = after[2],
            FirstFooter = after[3],
            EvenHeader = after[4],
            EvenFooter = after[5],
            Background = after[6],
            FirstBackground = after[7],
        };
        _known[setup] = made;
        return made;
    }

    public IReadOnlyList<Block> Blocks(IReadOnlyList<Block> blocks)
    {
        var made = new List<Block>(blocks.Count);
        var same = true;
        foreach (var block in blocks)
        {
            var one = block is PageBreak { Page: { } page } turn && Setup(page) is var setup && !ReferenceEquals(setup, page) ? turn with { Page = setup } : Block(block);
            same &= ReferenceEquals(one, block);
            if (one is not null || block is null) made.Add(one!);
        }
        return same ? blocks : Fixed<Block>.Of(made);
    }

    public IReadOnlyList<Inline> Inlines(IReadOnlyList<Inline> content)
    {
        if (++_depth > 2 * Builder.Deepest)
        {
            _depth--;
            return content;
        }
        var made = new List<Inline>(content.Count);
        foreach (var inline in content)
            if (inline is null) made.Add(inline!);
            else if (Keeps(ChangeOf(inline))) Add(inline, made);
        _depth--;
        var same = made.Count == content.Count;
        for (var i = 0; same && i < made.Count; i++) same = ReferenceEquals(made[i], content[i]);
        return same ? content : Fixed<Inline>.Of(Join(made));
    }

    /// <summary>Makes one piece of neighbours that look the same, as they were before somebody marked a part of them.</summary>
    private static List<Inline> Join(List<Inline> pieces)
    {
        var joined = new List<Inline>(pieces.Count);
        for (int from = 0, to; from < pieces.Count; from = to)
        {
            to = from + 1;
            if (pieces[from] is not Text first)
            {
                joined.Add(pieces[from]);
                continue;
            }
            while (to < pieces.Count && pieces[to] is Text next && next.Style == first.Style) to++;
            joined.Add(to == from + 1 ? first : new Text(string.Concat(pieces[from..to].Select(piece => ((Text)piece).Value)), first.Style));
        }
        return joined;
    }

    protected Inline Inside(Inline inline)
    {
        if (inline is Text text) return Same(Style(text.Style), text.Style) ? text : text with { Style = Style(text.Style) };
        if (inline is not (Link or Footnote)) return inline switch
        {
            PageNumber one => Same(Style(one.Style), one.Style) ? one : one with { Style = Style(one.Style) },
            PageCount one => Same(Style(one.Style), one.Style) ? one : one with { Style = Style(one.Style) },
            PageOf one => Same(Style(one.Style), one.Style) ? one : one with { Style = Style(one.Style) },
            NumberOf one => Same(Style(one.Style), one.Style) ? one : one with { Style = Style(one.Style) },
            RunningTitle one => Same(Style(one.Style), one.Style) ? one : one with { Style = Style(one.Style) },
            Leader one => Same(Style(one.Style), one.Style) ? one : one with { Style = Style(one.Style) },
            Blank one => Same(Style(one.Style), one.Style) ? one : one with { Style = Style(one.Style) },
            InlineDrawing one => Same(Change(one.Change), one.Change) ? one : one with { Change = Change(one.Change) },
            InlineImage one => Same(Change(one.Change), one.Change) ? one : one with { Change = Change(one.Change) },
            _ => inline,
        };
        // The same note in two places has to stay one note.
        if (_known.TryGetValue(inline, out var known)) return (Inline)known!;
        Inline made = inline;
        if (inline is Link link)
        {
            var (style, content) = (Style(link.Style), Inlines(link.Content));
            if (!Same(style, link.Style) || !Same(content, link.Content)) made = link with { Style = style, Content = content };
        }
        else if (inline is Footnote note)
        {
            var (change, content) = (Change(note.Change), Inlines(note.Content));
            if (!Same(change, note.Change) || !Same(content, note.Content)) made = note with { Change = change, Content = content };
        }
        _known[inline] = made;
        return made;
    }

    protected static TextStyle? StyleOf(Inline inline) => inline switch
    {
        Text one => one.Style,
        Link one => one.Style,
        PageNumber one => one.Style,
        PageCount one => one.Style,
        PageOf one => one.Style,
        NumberOf one => one.Style,
        RunningTitle one => one.Style,
        Leader one => one.Style,
        Blank one => one.Style,
        _ => null,
    };

    private static TextChange? ChangeOf(Inline inline) => inline switch { Footnote note => note.Change, InlineDrawing drawing => drawing.Change, InlineImage image => image.Change, _ => StyleOf(inline)?.Change };

    private static bool Same(object? one, object? other) => ReferenceEquals(one, other);

    private static IReadOnlyList<T> Map<T>(IReadOnlyList<T> items, Func<T, T> map) where T : class?
    {
        T[]? made = null;
        for (var i = 0; i < items.Count; i++)
        {
            var one = map(items[i]);
            if (made is null && !ReferenceEquals(one, items[i])) made = [.. items];
            made?[i] = one;
        }
        return made is null ? items : Fixed<T>.Of(made);
    }
}

/// <summary>Accepts or rejects all changes: takes out what goes, and the marks from what stays.</summary>
internal sealed class Settler(ChangeKind goes) : Rewriter
{
    private static readonly TextStyle Nothing = new();

    protected override Rewriter Anew() => new Settler(goes);

    protected override bool Keeps(TextChange? change) => change?.Kind != goes;

    protected override TextStyle? Style(TextStyle? style) => style?.Change is null ? style : style with { Change = null } is var plain && plain == Nothing ? null : plain;

    protected override TextChange? Change(TextChange? change) => null;
}

/// <summary>Puts something where there are blanks.</summary>
internal sealed class Filler(Func<string, Inline?> value) : Rewriter
{
    protected override Rewriter Anew() => new Filler(value);

    protected override void Add(Inline inline, List<Inline> to)
    {
        if (inline is not Blank blank || value(blank.Name) is not { } found || found is Text { Value: null }) base.Add(inline, to);
        else to.Add(found is Text text && blank.Style is { } style ? text with { Style = text.Style?.Over(style) ?? style } : found);
    }
}

/// <summary>Finds the names of the blanks. What it makes is thrown away.</summary>
internal sealed class Finder : Rewriter
{
    private const int Most = 10_000;

    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly HashSet<Table> _asked = new(ReferenceEqualityComparer.Instance);
    private int _depth; // of tables in the footers of others

    public List<string> Names { get; } = [];

    protected override Rewriter Anew() => new Finder();

    protected override void Add(Inline inline, List<Inline> to)
    {
        if (inline is Blank blank && _known.Add(blank.Name)) Names.Add(blank.Name);
        base.Add(inline, to);
    }

    public override Block? Block(Block? block)
    {
        base.Block(block);
        // A footer may make a table with a footer, and that one another, each time anew.
        if (block is not Table { Footer: { } footer } table || _depth >= Layout.Builder.Deepest || _asked.Count >= Most || !_asked.Add(table)) return block;
        _depth++;
        // It may say something else on the first page, on those in the middle and on the last one.
        var (all, half) = (table.Rows.Count, table.Rows.Count / 2);
        if (all > 1) Rows(footer(new(0, half, false)), out _);
        if (all > 2) Rows(footer(new(half, all - 1, false)), out _);
        if (all > 1) Rows(footer(new(half, all, true)), out _);
        Rows(footer(new(0, all, true)), out _);
        _depth--;
        return block;
    }
}
