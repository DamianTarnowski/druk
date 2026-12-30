using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>Puts cells in their places, finds the widths of the columns and the heights of the rows.</summary>
internal sealed class TableBuilder(Builder builder, Table table, double width, Builder.Around around)
{
    private const int MostColumns = 1000;

    /// <summary>A cell with the first column it takes, and its place among the cells of its row as they were given.</summary>
    internal readonly record struct Place(int Column, Cell Cell, int Index);

    private static readonly Cell Empty = new((Block?)null);

    /// <summary>By how much a cell ends before the edge of its column, so that its number stands under the others.</summary>
    private Dictionary<(int Row, int Column), double>? _lacks;

    private double[]? _tails; // the most that is behind that character in each column

    /// <summary>The cells in their places.</summary>
    public (List<Place>[] Header, List<Place>[] Body) Arrange()
    {
        CheckLooks();
        return (Arrange(table.Header, "header row"), Arrange(table.Rows, "row"));
    }

    /// <summary>The widths of the columns.</summary>
    public double[] Widths(List<Place>[] header, List<Place>[] body) => Builder.Widths([.. table.Columns.Select(column => column.Width)], width, Measurer(header, body));

    public TableBox Build()
    {
        var (header, body) = Arrange();
        var widths = Widths(header, body);
        var edges = new double[widths.Length + 1];
        for (var i = 0; i < widths.Length; i++) edges[i + 1] = edges[i] + widths[i];

        LineUp(body);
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
        var (header, body) = Arrange();
        return Builder.Together([.. table.Columns.Select(column => column.Width)], Measurer(header, body));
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

    /// <summary>Finds how much is behind the character that the numbers of a column stand with, and what each lacks of the most.</summary>
    public void LineUp(List<Place>[] body)
    {
        if (_lacks is not null || !table.Columns.Any(column => column.LineUpAt is not null)) return;
        _lacks = [];
        var most = _tails = new double[table.Columns.Count];
        var known = new Dictionary<(string, TextStyle), double>(); // most of them end alike
        for (var row = 0; row < body.Length; row++)
            foreach (var place in body[row])
                if (table.Columns[place.Column].LineUpAt is { } mark && place.Cell is { Columns: 1, Align: null, Content: Paragraph { Align: null } text } && Tail(text, mark) is { } tail)
                {
                    var look = CellLook(around, false, row, place);
                    var only = text.Content is [Text { Style: { } own }] ? new Text(tail, own) : new Text(tail);
                    var key = (tail, look.With(text.Style).With(only.Style).Style);
                    if (tail.Length > 0 && !known.ContainsKey(key)) known[key] = builder.Measure(new Paragraph(only) { Style = text.Style }, look).Most;
                    _lacks[(row, place.Column)] = tail.Length > 0 ? known[key] : 0;
                    most[place.Column] = Math.Max(most[place.Column], _lacks[(row, place.Column)]);
                }
        foreach (var (place, own) in _lacks) _lacks[place] = most[place.Column] - own;

        static string? Tail(Paragraph paragraph, char mark)
        {
            var text = Builder.Plain(paragraph.Content);
            var at = text.LastIndexOf(mark);
            if (at < 0) at = text.AsSpan().LastIndexOfAnyInRange('0', '9') is >= 0 and var digit ? digit + 1 : -1;
            return at < 0 ? null : text[at..];
        }
    }

    /// <summary>How far from the edge of its cell the character stands that this number has in common with others, or nothing when the cell is not one of them.</summary>
    public double? Tail(int row, int column) => _lacks?.ContainsKey((row, column)) == true ? _tails![column] : null;

    private Need[] MeasureAll(List<Place>[] header, List<Place>[] body)
    {
        LineUp(body);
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
                    Enter(part == 0, row, place.Index);
                    var need = builder.Measure(place.Cell.Content, CellLook(look, part == 0, row, place));
                    Leave();
                    if (part == 1 && _lacks?.GetValueOrDefault((row, place.Column)) is > 0 and var lack) need += lack;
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

    private void Enter(bool header, int row, int cell)
    {
        builder.Way.Enter(header ? nameof(Table.Header) : nameof(Table.Rows), row);
        builder.Way.Enter(nameof(TableRow.Cells), cell);
    }

    private void Leave() => builder.Way.Back(builder.Way.Length - 2);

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
                foreach (var place in places[row])
                {
                    var (column, cell, index) = place;
                    var room = edges[column + cell.Columns] - edges[column] - table.Padding.Across;
                    Box? content = null;
                    if (line is not null)
                    {
                        builder.Parent = line;
                        builder.Parent = CellTag(cell, header, column);
                    }
                    if (cell.Content is { } block)
                    {
                        Enter(header, row, index);
                        var look = CellLook(under, header, row, place) with { Align = cell.Align ?? table.Columns[column].Align };
                        if (!header && _lacks is not null && _lacks.TryGetValue((row, column), out var lack))
                        {
                            look = look with { Align = Align.Right };
                            room -= Math.Min(lack, Math.Max(0, room - builder.Measure(block, look).Least)); // but no number is broken for it
                        }
                        content = builder.Build(block, room, look);
                        Leave();
                    }
                    cells.Add(new(row - start, column, cell.Rows, cell.Columns, content, cell.Background, cell.Vertical));
                }
            }
            var keep = end < rows.Count && (rows[end - 1].KeepWithNext || rows[end].KeepWithPrevious);
            groups.Add(new(RowGroup.TopsFor(cells, end - start, table.Padding), [.. cells], looks, keep));
        }
        builder.Parent = part;
        return groups;
    }

    /// <summary>The look of a cell: what its column says, then its row, and then the cell itself.</summary>
    private Builder.Around CellLook(Builder.Around look, bool header, int row, Place place) =>
        (header || table.Columns[place.Column].Style is not { } style ? look : look.With(style)).With((header ? table.Header : table.Rows)[row].Style).With(place.Cell.Style);

    private Tag? CellTag(Cell cell, bool header, int column)
    {
        var names = !header && table.Columns[column].NamesRows && cell.Columns < table.Columns.Count; // over the whole row it names nothing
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
