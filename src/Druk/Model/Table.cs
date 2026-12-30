namespace Druk;

/// <summary>
/// A table. The header comes back on every page the table goes over to, and a row is divided only when it is higher than a page.
/// </summary>
public sealed record Table : Block
{
    /// <summary>Makes a table with these columns.</summary>
    public Table(params IReadOnlyList<TableColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        Columns = columns;
    }

    /// <summary>The columns, from the left.</summary>
    public IReadOnlyList<TableColumn> Columns { get; }

    /// <summary>Rows at the top, repeated on every page.</summary>
    public IReadOnlyList<TableRow> Header { get; init; } = [];

    /// <summary>The rows.</summary>
    public IReadOnlyList<TableRow> Rows { get; init; } = [];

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

    /// <summary>The colour behind the header.</summary>
    public Colour? HeaderBackground { get; init; }

    /// <summary>The look of text in the header. Bold unless set.</summary>
    public TextStyle HeaderStyle { get; init; } = TextStyle.Strong;

    /// <summary>The colour behind every second row.</summary>
    public Colour? Stripe { get; init; }

    /// <summary>The look of text in the table.</summary>
    public TextStyle? Style { get; init; }
}

/// <summary>A column of a <see cref="Table"/>.</summary>
/// <param name="Width">How wide it is.</param>
/// <param name="Align">Where text in it stands.</param>
public sealed record TableColumn(Width Width, Align Align = Align.Left)
{
    /// <summary>A column of this width with text at the left.</summary>
    public static implicit operator TableColumn(Width width) => new(width);

    /// <summary>A column of this many points with text at the left.</summary>
    public static implicit operator TableColumn(double points) => new(points);
}

/// <summary>A row of a <see cref="Table"/>.</summary>
public sealed record TableRow
{
    /// <summary>Makes a row.</summary>
    /// <param name="cells">Strings, blocks or <see cref="Cell"/>, from the left. Together they fill all the columns that cells from above do not reach into.</param>
    public TableRow(params IReadOnlyList<Cell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        Cells = cells;
    }

    /// <summary>The cells, from the left.</summary>
    public IReadOnlyList<Cell> Cells { get; }

    /// <summary>The colour behind the row.</summary>
    public Colour? Background { get; init; }

    /// <summary>The look of text in the row.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>A line above the row, as over a total.</summary>
    public Line? LineAbove { get; init; }

    /// <summary>Never the last row on a page.</summary>
    public bool KeepWithNext { get; init; }

    /// <summary>Never the first row on a page, except the first page of the table. For totals.</summary>
    public bool KeepWithPrevious { get; init; }
}

/// <summary>A cell of a <see cref="Table"/>.</summary>
/// <param name="Content">What stands there, or nothing.</param>
public sealed record Cell(Block? Content)
{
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

    /// <summary>The look of text in the cell.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>A cell with a paragraph.</summary>
    public static implicit operator Cell(string? text) => new(string.IsNullOrEmpty(text) ? null : new Paragraph(text));

    /// <summary>A cell with this block.</summary>
    public static implicit operator Cell(Block content) => new(content);
}
