using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>Puts cells in their places, finds the widths of the columns and the heights of the rows.</summary>
internal sealed class TableBuilder(Builder builder, Table table, double width, Builder.Around around)
{
    private const int MostColumns = 1000;

    private sealed record Place(int Row, int Column, Cell Cell);

    public TableBox Build()
    {
        CheckLooks();
        var header = Arrange(table.Header, "header row");
        var body = Arrange(table.Rows, "row");
        var widths = Builder.Widths([.. table.Columns.Select(column => column.Width)], width, Measurer(header, body));
        var edges = new double[widths.Length + 1];
        for (var i = 0; i < widths.Length; i++) edges[i + 1] = edges[i] + widths[i];

        var headerAround = around.With(table.HeaderStyle);
        var headerGroups = Groups(table.Header, header, edges, headerAround, header: true);
        var single = headerGroups.Count == 0 ? null : headerGroups.Count == 1 ? headerGroups[0] : Merge(headerGroups);
        return new(new(table, edges, single), [.. Groups(table.Rows, body, edges, around, header: false)]);
    }

    public (double Least, double Most) Measure()
    {
        CheckLooks();
        var measure = Measurer(Arrange(table.Header, "header row"), Arrange(table.Rows, "row"));
        double least = 0, most = 0;
        for (var i = 0; i < table.Columns.Count; i++)
        {
            var one = table.Columns[i].Width is { Kind: WidthKind.Points, Value: var points } ? (points, points) : measure(i);
            (least, most) = (least + one.Item1, most + one.Item2);
        }
        return (least, most);
    }

    private void CheckLooks()
    {
        if (table.Columns.Count is 0 or > MostColumns) throw Wrong($"A table needs from 1 to {MostColumns} columns and has {table.Columns.Count}.");
        Builder.CheckSides(table.Padding, "The padding of a table");
        foreach (var line in new[] { table.RowLine, table.ColumnLine, table.Outline, table.HeaderLine }) Check(line?.Width ?? 0, "The thickness of a line");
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
            foreach (var cell in rows[row].Cells)
            {
                while (column < columns && taken[column] > 0) column++;
                if (cell.Columns < 1 || cell.Rows < 1) throw Wrong($"In {name} {row + 1} a cell takes {cell.Columns} columns and {cell.Rows} rows.");
                if (cell.Rows > rows.Count - row) throw Wrong($"In {name} {row + 1} a cell reaches below the last row.");
                if (cell.Columns > columns - column) throw Wrong($"The cells of {name} {row + 1} do not fit in {columns} columns.");
                for (var i = column; i < column + cell.Columns; i++) if (taken[i] > 0) throw Wrong($"In {name} {row + 1} a cell runs into one from a row above.");
                places[row].Add(new(row, column, cell));
                for (var i = 0; i < cell.Columns; i++) taken[column++] = cell.Rows;
            }
            while (column < columns && taken[column] > 0) column++;
            if (column < columns) throw Wrong($"The cells of {name} {row + 1} fill {column} of {columns} columns.");
            for (var i = 0; i < columns; i++) taken[i]--;
        }
        return places;
    }

    private Func<int, (double, double)> Measurer(List<Place>[] header, List<Place>[] body)
    {
        (double Least, double Most)[]? found = null;
        return column =>
        {
            found ??= MeasureAll(header, body);
            return found[column];
        };
    }

    private (double Least, double Most)[] MeasureAll(List<Place>[] header, List<Place>[] body)
    {
        var found = new (double Least, double Most)[table.Columns.Count];
        Array.Fill(found, (table.Padding.Across, table.Padding.Across));
        var wide = new List<(Place Place, double Least, double Most)>();
        for (var part = 0; part < 2; part++)
        {
            var (places, rows, look) = part == 0 ? (header, table.Header, around.With(table.HeaderStyle)) : (body, table.Rows, around);
            for (var row = 0; row < places.Length; row++)
                foreach (var place in places[row])
                {
                    if (place.Cell.Columns == 1 && table.Columns[place.Column].Width.Kind == WidthKind.Points) continue;
                    var (least, most) = builder.Measure(place.Cell.Content, look.With(rows[row].Style).With(place.Cell.Style));
                    (least, most) = (least + table.Padding.Across, most + table.Padding.Across);
                    if (place.Cell.Columns > 1) wide.Add((place, least, most));
                    else found[place.Column] = (Math.Max(found[place.Column].Least, least), Math.Max(found[place.Column].Most, most));
                }
        }
        // A cell over several columns widens them only by what they lack together. Columns of fixed width are what they are.
        foreach (var (place, least, most) in wide)
        {
            var free = Enumerable.Range(place.Column, place.Cell.Columns).Where(i => table.Columns[i].Width.Kind != WidthKind.Points).ToArray();
            if (free.Length == 0) continue;
            var points = Enumerable.Range(place.Column, place.Cell.Columns).Except(free).Sum(i => table.Columns[i].Width.Value);
            var lacks = Math.Max(0, least - points - free.Sum(i => found[i].Least)) / free.Length;
            var likes = Math.Max(0, most - points - free.Sum(i => found[i].Most)) / free.Length;
            foreach (var i in free) found[i] = (found[i].Least + lacks, Math.Max(found[i].Most + likes, found[i].Least + lacks));
        }
        return found;
    }

    private List<RowGroup> Groups(IReadOnlyList<TableRow> rows, List<Place>[] places, double[] edges, Builder.Around under, bool header)
    {
        var groups = new List<RowGroup>();
        for (int start = 0, end; start < rows.Count; start = end)
        {
            end = start + 1;
            for (var row = start; row < end; row++) foreach (var place in places[row]) end = Math.Max(end, row + place.Cell.Rows);
            var cells = new List<PlacedCell>();
            var looks = new RowLook[end - start];
            for (var row = start; row < end; row++)
            {
                looks[row - start] = new(rows[row].Background ?? (header ? table.HeaderBackground : row % 2 == 1 ? table.Stripe : null), rows[row].LineAbove);
                var look = under.With(rows[row].Style);
                foreach (var (_, column, cell) in places[row])
                {
                    var room = edges[column + cell.Columns] - edges[column] - table.Padding.Across;
                    var content = cell.Content is { } block ? builder.Build(block, room, look.With(cell.Style, cell.Align ?? table.Columns[column].Align)) : null;
                    cells.Add(new(row - start, column, cell.Rows, cell.Columns, content, cell.Background, cell.Vertical));
                }
            }
            var keep = end < rows.Count && (rows[end - 1].KeepWithNext || rows[end].KeepWithPrevious);
            groups.Add(new(Heights(cells, end - start), [.. cells], looks, keep));
        }
        return groups;
    }

    private double[] Heights(List<PlacedCell> cells, int rows)
    {
        var heights = new double[rows];
        foreach (var cell in cells) if (cell.Rows == 1) heights[cell.Row] = Math.Max(heights[cell.Row], cell.Needs(table.Padding));
        foreach (var cell in cells.Where(cell => cell.Rows > 1).OrderBy(cell => cell.Row + cell.Rows))
        {
            double have = 0;
            for (var i = cell.Row; i < cell.Row + cell.Rows; i++) have += heights[i];
            heights[cell.Row + cell.Rows - 1] += Math.Max(0, cell.Needs(table.Padding) - have);
        }
        return heights;
    }

    private static RowGroup Merge(List<RowGroup> groups)
    {
        var heights = new List<double>();
        var cells = new List<PlacedCell>();
        var looks = new List<RowLook>();
        foreach (var group in groups)
        {
            foreach (var cell in group.Cells) cells.Add(cell with { Row = cell.Row + heights.Count });
            heights.AddRange(group.Heights);
            looks.AddRange(group.Looks);
        }
        return new([.. heights], [.. cells], [.. looks], false);
    }
}
