using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>Puts cells in their places, finds the widths of the columns and the heights of the rows.</summary>
internal sealed class TableBuilder(Builder builder, Table table, double width, Builder.Around around)
{
    private const int MostColumns = 1000;

    /// <summary>A cell with the first column it takes, and its place among the cells of its row as they were given.</summary>
    private readonly record struct Place(int Column, Cell Cell, int Index);

    private static readonly Cell Empty = new((Block?)null);

    public TableBox Build()
    {
        CheckLooks();
        var header = Arrange(table.Header, "header row");
        var body = Arrange(table.Rows, "row");
        var widths = Builder.Widths([.. table.Columns.Select(column => column.Width)], width, Measurer(header, body));
        var edges = new double[widths.Length + 1];
        for (var i = 0; i < widths.Length; i++) edges[i + 1] = edges[i] + widths[i];

        var headerAround = around.With(table.HeaderStyle);
        var outside = builder.Parent;
        var whole = builder.Parent = builder.Under("Table");
        var parted = table.Header.Count > 0 && table.Rows.Count > 0; // the standard has no header without a body
        if (parted) builder.Parent = builder.Under("THead");
        var headerGroups = Groups(table.Header, header, edges, headerAround, header: true);
        builder.Parent = whole;
        if (parted) builder.Parent = builder.Under("TBody");
        RowGroup[] groups = [.. Groups(table.Rows, body, edges, around, header: false)];
        builder.Parent = outside;
        var single = headerGroups.Count == 0 ? null : headerGroups.Count == 1 ? headerGroups[0] : Merge(headerGroups);
        return new(new(table, edges, single), groups);
    }

    public Need Measure()
    {
        CheckLooks();
        return Builder.Together([.. table.Columns.Select(column => column.Width)], Measurer(Arrange(table.Header, "header row"), Arrange(table.Rows, "row")));
    }

    private void CheckLooks()
    {
        if (table.Columns.Count is 0 or > MostColumns) throw Wrong($"A table needs from 1 to {MostColumns} columns and has {table.Columns.Count}.");
        if (table.Columns.Contains(null!)) throw Wrong("A table has a column that is null.");
        Builder.CheckSides(table.Padding, "The padding of a table");
        foreach (var line in new[] { table.RowLine, table.ColumnLine, table.Outline, table.HeaderLine, table.TopLine, table.BottomLine }) Check(line?.Width ?? 0, "The thickness of a line");
        foreach (var row in table.Header.Concat(table.Rows)) Check((row ?? throw Wrong("A table has a row that is null.")).LineAbove?.Width ?? 0, "The thickness of a line");
    }

    private static RefusedException Wrong(string message) => new(PdfRejection.WrongTable, message);

    /// <summary>Gives every cell its column, passing over the places that cells from higher rows reach into.</summary>
    private List<Place>[] Arrange(IReadOnlyList<TableRow> rows, string name)
    {
        var columns = table.Columns.Count;
        var taken = new int[columns]; // how many more rows each column is taken for
        var places = new List<Place>[rows.Count];
        for (var row = 0; row < rows.Count; row++)
        {
            places[row] = new(rows[row].Cells.Count);
            var column = 0;
            for (var index = 0; index < rows[row].Cells.Count; index++)
            {
                var cell = rows[row].Cells[index] ?? Empty;
                builder.Effort.Add(Effort.Cell);
                while (column < columns && taken[column] > 0) column++;
                if (cell.Columns < 1 || cell.Rows < 1) throw Wrong($"In {name} {row + 1} a cell takes {cell.Columns} columns and {cell.Rows} rows.");
                if (cell.Rows > rows.Count - row) throw Wrong($"In {name} {row + 1} a cell reaches below the last row.");
                if (cell.Columns > columns - column) throw Wrong($"The cells of {name} {row + 1} do not fit in {columns} columns.");
                for (var i = column; i < column + cell.Columns; i++) if (taken[i] > 0) throw Wrong($"In {name} {row + 1} a cell runs into one from a row above.");
                places[row].Add(new(column, cell, index));
                for (var i = 0; i < cell.Columns; i++) taken[column++] = cell.Rows;
            }
            while (column < columns && taken[column] > 0) column++;
            if (column < columns) throw Wrong($"The cells of {name} {row + 1} fill {column} of {columns} columns.");
            for (var i = 0; i < columns; i++) taken[i]--;
        }
        return places;
    }

    private Func<int, Need> Measurer(List<Place>[] header, List<Place>[] body)
    {
        Need[]? found = null;
        return column =>
        {
            found ??= MeasureAll(header, body);
            return found[column];
        };
    }

    private Need[] MeasureAll(List<Place>[] header, List<Place>[] body)
    {
        var found = new Need[table.Columns.Count];
        Array.Fill(found, new(0, table.Padding.Across, table.Padding.Across));
        var wide = new List<(Place Place, Need Need)>();
        for (var part = 0; part < 2; part++)
        {
            var (places, rows, look) = part == 0 ? (header, table.Header, around.With(table.HeaderStyle)) : (body, table.Rows, around);
            for (var row = 0; row < places.Length; row++)
                foreach (var place in places[row])
                {
                    if (place.Cell.Columns == 1 && table.Columns[place.Column].Width.Kind == WidthKind.Points) continue;
                    Need need;
                    try
                    {
                        need = builder.Measure(place.Cell.Content, ColumnLook(look, part == 0, place.Column).With(rows[row].Style).With(place.Cell.Style));
                    }
                    catch (RefusedException refused) when (refused.In(Step(part == 0, row, place.Index)))
                    {
                        throw;
                    }
                    need = place.Cell.Content is null ? new(0, table.Padding.Across, table.Padding.Across) : need + table.Padding.Across;
                    if (place.Cell.Columns > 1) wide.Add((place, need));
                    else found[place.Column] = found[place.Column].Or(need);
                }
        }
        // A cell over several columns widens them only by what they lack together. Columns of fixed width are what they are.
        foreach (var (place, need) in wide)
        {
            var free = Enumerable.Range(place.Column, place.Cell.Columns).Where(i => table.Columns[i].Width.Kind != WidthKind.Points).ToArray();
            if (free.Length == 0) continue;
            var points = Enumerable.Range(place.Column, place.Cell.Columns).Except(free).Sum(i => table.Columns[i].Width.Value);
            var lacks = Math.Max(0, need.Least - points - free.Sum(i => found[i].Least)) / free.Length;
            var likes = Math.Max(0, need.Most - points - free.Sum(i => found[i].Most)) / free.Length;
            foreach (var i in free) found[i] = new(found[i].Must, found[i].Least + lacks, found[i].Most + likes);
            Widen(found, free, need.Must - points);
        }
        return found;
    }

    /// <summary>
    /// Sees to it that some columns are together as wide as a cell over them must have it, and no wider. What is lacking goes to those made for their
    /// contents, if there are any. Shares cannot grow one by one, only in proportion.
    /// </summary>
    private void Widen(Need[] found, int[] columns, double must)
    {
        double one = 0, have = 0; // how wide a share of 1 is already, and all of these columns
        for (var i = 0; i < found.Length; i++)
            if (table.Columns[i].Width is { Kind: WidthKind.Share } width && found[i].Must > width.Floor) one = Math.Max(one, found[i].Must / width.Value);
        foreach (var i in columns) have += Has(i);
        if (have >= must) return;
        var free = Array.FindAll(columns, i => table.Columns[i].Width.Kind == WidthKind.Auto);
        if (free.Length > 0)
        {
            foreach (var i in free) Raise(i, Has(i) + (must - have) / free.Length);
            return;
        }
        // Those whose own least width is more than their part leave the others less to divide.
        for (var (count, rest) = (0, must); columns.Length != count;)
        {
            count = columns.Length;
            one = rest / columns.Sum(i => table.Columns[i].Width.Value);
            rest -= columns.Sum(i => Small(i) ? table.Columns[i].Width.Floor : 0);
            columns = Array.FindAll(columns, i => !Small(i));
        }
        foreach (var i in columns) Raise(i, one * table.Columns[i].Width.Value);

        bool Small(int i) => one * table.Columns[i].Width.Value < table.Columns[i].Width.Floor;

        double Has(int i) => Math.Max(table.Columns[i].Width.Floor, table.Columns[i].Width is { Kind: WidthKind.Share } width ? one * width.Value : found[i].Must);

        void Raise(int i, double to) => found[i] = found[i].Or(new(to, 0, 0));
    }

    private static string Step(bool header, int row, int cell) => $"{(header ? nameof(Table.Header) : nameof(Table.Rows))}[{row}].{nameof(TableRow.Cells)}[{cell}]";

    private List<RowGroup> Groups(IReadOnlyList<TableRow> rows, List<Place>[] places, double[] edges, Builder.Around under, bool header)
    {
        var groups = new List<RowGroup>();
        var cells = new List<PlacedCell>();
        var part = builder.Parent;
        for (int start = 0, end; start < rows.Count; start = end)
        {
            end = start + 1;
            for (var row = start; row < end; row++) foreach (var place in places[row]) end = Math.Max(end, row + place.Cell.Rows);
            cells.Clear();
            var looks = new RowLook[end - start];
            for (var row = start; row < end; row++)
            {
                looks[row - start] = new(rows[row].Background ?? (header ? table.HeaderBackground : row % 2 == 1 ? table.Stripe : null), rows[row].LineAbove);
                builder.Parent = part;
                var line = builder.Under("TR");
                foreach (var (column, cell, index) in places[row])
                {
                    var room = edges[column + cell.Columns] - edges[column] - table.Padding.Across;
                    Box? content = null;
                    if (line is not null)
                    {
                        builder.Parent = line;
                        builder.Parent = CellTag(cell, header, column);
                    }
                    try
                    {
                        if (cell.Content is { } block) content = builder.Build(block, room, ColumnLook(under, header, column).With(rows[row].Style).With(cell.Style, cell.Align ?? table.Columns[column].Align));
                    }
                    catch (RefusedException refused) when (refused.In(Step(header, row, index))) { }
                    cells.Add(new(row - start, column, cell.Rows, cell.Columns, content, cell.Background, cell.Vertical));
                }
            }
            var keep = end < rows.Count && (rows[end - 1].KeepWithNext || rows[end].KeepWithPrevious);
            groups.Add(new(RowGroup.TopsFor(cells, end - start, table.Padding), [.. cells], looks, keep));
        }
        builder.Parent = part;
        return groups;
    }

    /// <summary>The look of a cell before its row and the cell itself have their say.</summary>
    private Builder.Around ColumnLook(Builder.Around look, bool header, int column) => header || table.Columns[column].Style is not { } style ? look : look.With(style);

    private Tag? CellTag(Cell cell, bool header, int column)
    {
        var names = !header && table.Columns[column].NamesRows;
        var about = (header, names) switch { (true, _) => " /Scope /Column", (_, true) => " /Scope /Row", _ => "" };
        if (cell.Columns > 1) about += FormattableString.Invariant($" /ColSpan {cell.Columns}");
        if (cell.Rows > 1) about += FormattableString.Invariant($" /RowSpan {cell.Rows}");
        return builder.Under(header || names ? "TH" : "TD", about.Length == 0 ? "" : $" /A <</O /Table{about}>>", takesText: cell.Content is Paragraph);
    }

    private static RowGroup Merge(List<RowGroup> groups)
    {
        var tops = new List<double> { 0 };
        var cells = new List<PlacedCell>();
        var looks = new List<RowLook>();
        foreach (var group in groups)
        {
            foreach (var cell in group.Cells) cells.Add(cell with { Row = cell.Row + tops.Count - 1 });
            var above = tops[^1];
            foreach (var top in group.Tops[1..]) tops.Add(above + top);
            looks.AddRange(group.Looks);
        }
        return new([.. tops], [.. cells], [.. looks], false);
    }
}
