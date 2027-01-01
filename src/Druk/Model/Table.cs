namespace Druk;

/// <summary>
/// A table. The header comes back on every page the table goes over to, and a row is divided only when it is higher than a page.
/// </summary>
public sealed record Table : Block
{
    /// <summary>Makes a table with these columns.</summary>
    public Table(params IReadOnlyList<TableColumn> columns)
    {
        Columns = Fixed<TableColumn>.Of(columns);
    }

    /// <summary>The columns, from the left.</summary>
    public IReadOnlyList<TableColumn> Columns { get; internal init => field = Fixed<TableColumn>.Of(value); }

    /// <summary>Rows at the top, repeated on every page.</summary>
    public IReadOnlyList<TableRow> Header { get; init => field = Fixed<TableRow>.Of(value); } = Fixed<TableRow>.Empty;

    /// <summary>The rows.</summary>
    public IReadOnlyList<TableRow> Rows { get; init => field = Fixed<TableRow>.Of(value); } = Fixed<TableRow>.Empty;

    /// <summary>
    /// Makes the rows at the bottom of every page the table is on, such as the sum of the page, what is carried from the pages before and the total. It is told which
    /// rows are on the page, and may give others for the last one:
    /// <code>
    /// Footer = part => [new(part.IsLast ? "Total" : "Carried forward", Money(items.Take(part.SoFar).Sum(item => item.Price)))]
    /// </code>
    /// It is called several times for a page, so it must give the same for the same part.
    /// </summary>
    public Func<TablePart, IReadOnlyList<TableRow>>? Footer { get; init; }

    /// <summary>Room around the contents of a cell.</summary>
    public Sides Padding { get; init; } = new(4, 3);

    /// <summary>Lines between rows.</summary>
    public Line? RowLine { get; init; }

    /// <summary>Lines between columns.</summary>
    public Line? ColumnLine { get; init; }

    /// <summary>A line around the table.</summary>
    public Line? Outline { get; init; }

    /// <summary>A line under the header.</summary>
    public Line? HeaderLine { get; init; }

    /// <summary>A line above the footer.</summary>
    public Line? FooterLine { get; init; }

    /// <summary>A line above the table, and again at the top of every page it goes over to.</summary>
    public Line? TopLine { get; init; }

    /// <summary>A line below the table, and below the part of it on every page.</summary>
    public Line? BottomLine { get; init; }

    /// <summary>The colour behind the header.</summary>
    public Colour? HeaderBackground { get; init; }

    /// <summary>The look of text in the header. Bold unless set.</summary>
    public TextStyle HeaderStyle { get; init; } = TextStyle.Strong;

    /// <summary>The colour behind the footer.</summary>
    public Colour? FooterBackground { get; init; }

    /// <summary>The look of text in the footer. Bold unless set.</summary>
    public TextStyle FooterStyle { get; init; } = TextStyle.Strong;

    /// <summary>The colour behind every second row.</summary>
    public Colour? Stripe { get; init; }

    /// <summary>The look of text in the table.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>
    /// What the table is about and how it is made up, for those who have it read out. It is not printed. Only files with <see cref="PdfOptions.Accessible"/> have it, and Word files.
    /// </summary>
    public string? Description { get; init; }
}

/// <summary>A column of a <see cref="Table"/>.</summary>
/// <param name="Width">How wide it is.</param>
/// <param name="Align">Where text in it stands.</param>
public sealed record TableColumn(Width Width, Align Align = Align.Left)
{
    /// <summary>Whether its cells say what their rows are about, as a column of names does. It changes nothing on the page; in a file that is <see cref="PdfOptions.Accessible"/> they are read together with the other cells of the row.</summary>
    public bool NamesRows { get; init; }

    /// <summary>
    /// The character that numbers below the header stand with one under another, such as a decimal comma: 12 over 3,5 over 0,125. A number without it ends where it
    /// would stand, and what follows the number, such as a unit, comes after that. It is looked for in cells of plain text that set no <see cref="Cell.Align"/>.
    /// </summary>
    public char? LineUpAt { get; init; }

    /// <summary>The look of text in its cells below the header, where the row and the cell say nothing else.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>A column of this width with text at the left.</summary>
    public static implicit operator TableColumn(Width width) => new(width);

    /// <summary>A column of this many points with text at the left.</summary>
    public static implicit operator TableColumn(double points) => new(points);
}

/// <summary>A row of a <see cref="Table"/>.</summary>
public sealed record TableRow
{
    /// <summary>Makes a row.</summary>
    /// <param name="cells">Strings, blocks or <see cref="Cell"/>, from the left; null is an empty one. Together they fill all the columns that cells from above do not reach into.</param>
    public TableRow(params IReadOnlyList<Cell?> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        for (var i = 0; i < cells.Count; i++)
            if (cells[i] is null)
            {
                Cells = Fixed<Cell>.Of([.. cells.Select(cell => cell ?? Cell.Empty)]);
                return;
            }
        Cells = Fixed<Cell>.Of(cells!);
    }

    /// <summary>The cells, from the left.</summary>
    public IReadOnlyList<Cell> Cells { get; internal init => field = Fixed<Cell>.Of(value); }

    /// <summary>The colour behind the row.</summary>
    public Colour? Background { get; init; }

    /// <summary>The look of text in the row.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>Room between the edges of the cells and what is in them, if not as in the table.</summary>
    public Sides? Padding { get => (Sides?)_padding; init => _padding = value; }

    private readonly object? _padding; // few have one, and a reference is a fifth of its size

    /// <summary>A line above the row, as over a total.</summary>
    public Line? LineAbove { get; init; }

    /// <summary>
    /// Makes the row the heading of a group: of all the rows under it up to the next one with the same number or a smaller one. 1 is for groups, 2 for the parts of a group,
    /// and so on; 0 is a plain row. A heading is never the last row on a page, and comes back at the top of every page that its group goes on to.
    /// </summary>
    public int GroupLevel { get; init; }

    /// <summary>Never the last row on a page.</summary>
    public bool KeepWithNext { get; init; }

    /// <summary>Never the first row on a page, except the first page of the table. For totals.</summary>
    public bool KeepWithPrevious { get; init; }
}

/// <summary>A cell of a <see cref="Table"/>.</summary>
/// <param name="Content">What stands there, or nothing.</param>
public sealed record Cell(Block? Content)
{
    internal static Cell Empty { get; } = new((Block?)null);

    /// <summary>How many columns it takes.</summary>
    public int Columns { get; init; } = 1;

    /// <summary>How many rows it takes.</summary>
    public int Rows { get; init; } = 1;

    /// <summary>Where text in it stands, if not as in the column.</summary>
    public Align? Align { get; init; }

    /// <summary>Where contents lower than the row stand.</summary>
    public VerticalAlign Vertical { get; init; }

    /// <summary>The colour behind the cell.</summary>
    public Colour? Background { get; init; }

    /// <summary>Room between the edges of the cell and what is in it, if not as in the row. 0 for a picture that fills the cell.</summary>
    public Sides? Padding { get => (Sides?)_padding; init => _padding = value; }

    private readonly object? _padding; // few have one, and a reference is a fifth of its size

    /// <summary>The look of text in the cell.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>A cell with a paragraph.</summary>
    public static implicit operator Cell(string? text) => new(string.IsNullOrEmpty(text) ? null : new Paragraph(text));

    /// <summary>A cell with this block.</summary>
    public static implicit operator Cell(Block content) => new(content);

    /// <summary>A cell with a paragraph that has nothing but this in it.</summary>
    public static implicit operator Cell(Inline content) => new(content);
}
