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

    private List<(IReadOnlyList<TableRow> Rows, List<Place>[] Places)>? _samples; // of the rows in the footer
    private double[] _behind = []; // how much there is at the most behind the character that the numbers of a column stand with

    public enum Zone { Header, Body, Footer }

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
        var whole = builder.Parent = builder.Under("Table", string.IsNullOrWhiteSpace(table.Description) ? "" : $" /A <</O /Table /Summary {Pdf.PdfFile.TextString(table.Description)}>>");
        // The standard has no header without a body. When there are no rows, those that end the table are the body.
        var parted = table.Rows.Count > 0 ? table.Header.Count > 0 || table.Footer is not null : whole is not null && table.Footer is not null && FooterRows(new(0, 0, true)).Count > 0;
        if (parted && table.Header.Count > 0) builder.Parent = builder.Under("THead");
        var headerGroups = Groups(table.Header, header, edges, headerAround, Zone.Header);
        builder.Parent = whole;
        if (parted && table.Rows.Count > 0) builder.Parent = builder.Under("TBody");
        RowGroup[] groups = [.. Groups(table.Rows, body, edges, around, Zone.Body)];
        builder.Parent = outside;
        var single = headerGroups.Count == 0 ? null : headerGroups.Count == 1 ? headerGroups[0] : Merge(headerGroups);
        return new(new(table, edges, single, table.Footer is null ? null : Footers(edges, whole), whole) { Grouped = groups.Any(group => group.Level > 0) }, groups);
    }

    /// <summary>What makes the footer of a part. It is asked while the document is divided into pages, long after everything around the table has been laid out.</summary>
    private Func<TablePart, (RowGroup, Tag?)?> Footers(double[] edges, Tag? whole)
    {
        var place = builder.Way.ToString();
        (TablePart Part, (RowGroup, Tag?)? Made)? last = null;
        return part =>
        {
            if (last is var (known, made) && known == part) return made;
            var (outside, length, headings) = (builder.Parent, builder.Way.Length, builder.Headings);
            if (length == 0 && place.Length > 0) builder.Way.Enter(place);
            var rows = FooterRows(part);
            var element = whole is not null && part.IsLast && rows.Count > 0 ? new Tag(table.Rows.Count > 0 ? "TFoot" : "TBody", null) : null;
            (builder.Parent, builder.Headings) = (element, -1);
            var found = Groups(rows, Arrange(rows, "footer row"), edges, around.With(table.FooterStyle), Zone.Footer);
            (builder.Parent, builder.Headings) = (outside, headings);
            builder.Way.Back(length);
            if (!part.IsLast) foreach (var group in found) foreach (var cell in group.Cells) cell.Content?.Visit(Unname);
            var footer = found.Count == 0 ? ((RowGroup, Tag?)?)null : (found.Count == 1 ? found[0] : Merge(found), element);
            last = (part, footer);
            return footer;
        };

        // Only the footer that ends the table is part of the document; the others would give its names again.
        static void Unname(Box box)
        {
            if (box.Marks is { } marks) box.Marks = new(null, marks.Width, Way: marks.Way);
        }
    }

    /// <summary>
    /// The rows below the table as if it had just one page, and as if one row were left for the next. There may be other words in the footers of pages in the
    /// middle, but nobody knows where those end before the columns have their widths.
    /// </summary>
    private List<(IReadOnlyList<TableRow> Rows, List<Place>[] Places)> FooterSamples()
    {
        if (table.Footer is null) return [];
        if (_samples is not null) return _samples;
        _samples = [];
        Sample(new(0, table.Rows.Count, true));
        if (table.Rows.Count > 1) Sample(new(0, table.Rows.Count - 1, false));
        return _samples;

        void Sample(TablePart part)
        {
            var rows = FooterRows(part);
            _samples!.Add((rows, Arrange(rows, "footer row")));
        }
    }

    /// <summary>The rows under the last one of the table, and their cells in their places.</summary>
    /// <param name="others">Whether there would be a footer on a page before.</param>
    public (IReadOnlyList<TableRow> Rows, List<Place>[] Places) LastFooter(out bool others)
    {
        var samples = FooterSamples();
        others = samples.Count > 1 && samples[1].Rows.Count > 0;
        return samples.Count > 0 ? samples[0] : ([], []);
    }

    private IReadOnlyList<TableRow> FooterRows(TablePart part)
    {
        var rows = table.Footer!(part) ?? [];
        foreach (var row in rows) CheckLook(row ?? throw Wrong("The footer of a table has a row that is null."));
        return rows;
    }

    private static void CheckLook(TableRow row)
    {
        Check(row.LineAbove?.Width ?? 0, "The thickness of a line");
        if (row.Padding is { } padding) Builder.CheckSides(padding, "The padding of a row");
    }

    /// <summary>The room around what is in a cell: its own, that of its row or that of the table.</summary>
    public Sides Padding(TableRow row, Cell cell) => cell.Padding ?? row.Padding ?? table.Padding;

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
        foreach (var line in new[] { table.RowLine, table.ColumnLine, table.Outline, table.HeaderLine, table.FooterLine, table.TopLine, table.BottomLine }) Check(line?.Width ?? 0, "The thickness of a line");
        foreach (var row in table.Header.Concat(table.Rows)) CheckLook(row ?? throw Wrong("A table has a row that is null."));
    }

    private static RefusedException Wrong(string message) => new(DocumentRejection.WrongTable, message);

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
                if (cell.Padding is { } padding) Builder.CheckSides(padding, "The padding of a cell");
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

    /// <summary>The rows with what the columns say of coming and going said of every cell, so that whoever only reads the table need not know which cell stands in which column.</summary>
    public static IReadOnlyList<TableRow> Signed(Table table, IReadOnlyList<TableRow> rows)
    {
        if (table.Columns.Count > MostColumns || !table.Columns.Any(column => column?.Style?.Change is not null)) return rows;
        var (taken, made) = (new int[table.Columns.Count], new List<TableRow>(rows.Count));
        foreach (var row in rows)
        {
            if (row is null)
            {
                made.Add(null!);
                continue;
            }
            var (column, cells) = (0, new Cell[row.Cells.Count]);
            for (var i = 0; i < cells.Length; i++)
            {
                var cell = row.Cells[i] ?? Empty;
                while (column < taken.Length && taken[column] > 0) column++;
                var change = column < taken.Length && (row.Style?.Change ?? cell.Style?.Change) is null ? table.Columns[column]?.Style?.Change : null;
                cells[i] = change is null ? cell : cell with { Style = (cell.Style ?? new()) with { Change = change } };
                for (var left = Math.Min(Math.Max(cell.Columns, 1), taken.Length - column); left > 0; left--) taken[column++] = Math.Max(cell.Rows, 1);
            }
            made.Add(row with { Cells = cells });
            for (var i = 0; i < taken.Length; i++) if (taken[i] > 0) taken[i]--;
        }
        return made;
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
        var most = new double[table.Columns.Count];
        var known = new Dictionary<(string, TextStyle), double>(); // most of them end alike
        for (var row = 0; row < body.Length; row++)
            foreach (var place in body[row])
                if (Behind(place, CellLook(around, Zone.Body, table.Rows[row], place), known) is { } own)
                {
                    _lacks[(row, place.Column)] = own;
                    most[place.Column] = Math.Max(most[place.Column], own);
                }
        foreach (var (rows, places) in FooterSamples())
            for (var row = 0; row < places.Length; row++)
                foreach (var place in places[row])
                    if (Behind(place, CellLook(around.With(table.FooterStyle), Zone.Footer, rows[row], place), known) is { } own) most[place.Column] = Math.Max(most[place.Column], own);
        foreach (var (place, own) in _lacks) _lacks[place] = most[place.Column] - own;
        _behind = most;
    }

    /// <summary>How far before the edge of its cell a number has the character that its column lines numbers up at, or nothing when it is not one of those numbers.</summary>
    public double? Behind(Zone zone, TableRow row, int number, Place place)
    {
        if (_lacks is null || zone == Zone.Header) return null;
        if (zone == Zone.Body) return _lacks.ContainsKey((number, place.Column)) ? _behind[place.Column] : null;
        return Behind(place, CellLook(around.With(table.FooterStyle), zone, row, place), []) is { } own ? Math.Max(own, _behind[place.Column]) : null;
    }

    /// <summary>How much of a cell stands behind the character that its column lines numbers up at, or nothing when it is not one of those numbers.</summary>
    private double? Behind(Place place, Builder.Around look, Dictionary<(string, TextStyle), double> known)
    {
        if (table.Columns[place.Column].LineUpAt is not { } mark || place.Cell is not { Columns: 1, Align: null, Content: Paragraph { Align: null } text } || Tail(text, mark) is not { } tail) return null;
        if (tail.Length == 0) return 0;
        var only = text.Content is [Text { Style: { } own }] ? new Text(tail, own) : new Text(tail);
        var key = (tail, look.With(text.Style).With(only.Style).Style);
        if (!known.TryGetValue(key, out var width)) known[key] = width = builder.Measure(new Paragraph(only) { Style = text.Style }, look).Most;
        return width;

        static string? Tail(Paragraph paragraph, char mark)
        {
            var text = Builder.Plain(paragraph.Content);
            var at = text.LastIndexOf(mark);
            if (at < 0) at = text.AsSpan().LastIndexOfAnyInRange('0', '9') is >= 0 and var digit ? digit + 1 : -1;
            return at < 0 ? null : text[at..];
        }
    }

    private Need[] MeasureAll(List<Place>[] header, List<Place>[] body)
    {
        LineUp(body);
        var found = new Need[table.Columns.Count];
        var seen = new bool[found.Length];
        var wide = new List<(Place Place, Need Need)>();
        var parts = new List<(Zone Zone, IReadOnlyList<TableRow> Rows, List<Place>[] Places, Builder.Around Look)> { (Zone.Header, table.Header, header, around.With(table.HeaderStyle)), (Zone.Body, table.Rows, body, around) };
        foreach (var (rows, places) in FooterSamples()) parts.Add((Zone.Footer, rows, places, around.With(table.FooterStyle)));
        var known = new Dictionary<(string, TextStyle), double>();
        foreach (var (zone, rows, places, look) in parts)
        {
            for (var row = 0; row < places.Length; row++)
                foreach (var place in places[row])
                {
                    if (place.Cell.Columns == 1 && table.Columns[place.Column].Width.Kind == WidthKind.Points) continue;
                    Enter(zone, row, place.Index);
                    var need = builder.Measure(place.Cell.Content, CellLook(look, zone, rows[row], place));
                    Leave();
                    if (zone == Zone.Body && _lacks?.GetValueOrDefault((row, place.Column)) is > 0 and var lack) need += lack;
                    else if (zone == Zone.Footer && _lacks is not null && Behind(place, CellLook(look, zone, rows[row], place), known) is { } own) need += Math.Max(0, _behind[place.Column] - own);
                    var padding = Padding(rows[row], place.Cell).Across;
                    need = place.Cell.Content is null ? new(0, padding, padding) : need + padding;
                    if (place.Cell.Columns > 1) wide.Add((place, need));
                    else (found[place.Column], seen[place.Column]) = (found[place.Column].Or(need), true);
                }
        }
        for (var i = 0; i < found.Length; i++) if (!seen[i]) found[i] = new(0, table.Padding.Across, table.Padding.Across);
        // A cell over several columns widens them only by what they lack together. Columns of fixed width are what they are.
        foreach (var (place, need) in wide)
        {
            var free = Enumerable.Range(place.Column, place.Cell.Columns).Where(i => table.Columns[i].Width.Kind != WidthKind.Points).ToArray();
            if (free.Length == 0) continue;
            var points = Enumerable.Range(place.Column, place.Cell.Columns).Except(free).Sum(i => table.Columns[i].Width.Value);
            // A column that takes the rest of the room has it for this cell too, so the others stay as narrow as what stands in them.
            var open = Array.FindAll(free, i => table.Columns[i].Width is { Kind: WidthKind.Share, Ceiling: null });
            if (open.Length == 0) open = free;
            Widen(found, free, need.Must - points); // first, because what they get here they need not get again
            var have = Array.ConvertAll(free, i => table.Columns[i].Width.Of(found[i]));
            var lacks = Math.Max(0, need.Least - points - have.Sum(one => one.Least)) / open.Length;
            var likes = Math.Max(0, need.Most - points - have.Sum(one => one.Most)) / open.Length;
            foreach (var i in open)
            {
                var one = table.Columns[i].Width.Of(found[i]);
                found[i] = new(found[i].Must, one.Least + lacks, one.Most + likes);
            }
        }
        return found;
    }

    /// <summary>
    /// Sees to it that some columns are together as wide as a cell over them must have it, and no wider. What is lacking goes to those made for their
    /// contents, if there are any, and otherwise to the shares, which keep their proportions if they can.
    /// </summary>
    private void Widen(Need[] found, int[] columns, double must)
    {
        var have = columns.Sum(Has);
        if (have >= must) return;
        var free = Array.FindAll(columns, i => table.Columns[i].Width.Kind == WidthKind.Auto);
        if (free.Length > 0)
        {
            foreach (var i in free) Raise(i, Has(i) + (must - have) / free.Length);
            return;
        }
        // Those that must have more than their part leave the others less to divide.
        var one = 0.0; // how wide a share of 1 becomes
        for (var (count, rest) = (0, must); columns.Length != count;)
        {
            count = columns.Length;
            one = rest / columns.Sum(i => table.Columns[i].Width.Value);
            rest -= columns.Sum(i => Small(i) ? Has(i) : 0);
            columns = Array.FindAll(columns, i => !Small(i));
        }
        foreach (var i in columns) Raise(i, one * table.Columns[i].Width.Value);

        bool Small(int i) => one * table.Columns[i].Width.Value < Has(i);

        double Has(int i) => Math.Max(table.Columns[i].Width.Floor, found[i].Must);

        void Raise(int i, double to) => found[i] = found[i].Or(new(to, 0, 0));
    }

    private void Enter(Zone zone, int row, int cell)
    {
        builder.Way.Enter(zone switch { Zone.Header => nameof(Table.Header), Zone.Body => nameof(Table.Rows), _ => nameof(Table.Footer) }, row);
        builder.Way.Enter(nameof(TableRow.Cells), cell);
    }

    private void Leave() => builder.Way.Back(builder.Way.Length - 2);

    /// <summary>Checks a row that is the heading of a group.</summary>
    /// <param name="rows">The rows of the table.</param>
    /// <param name="row">Which of them it is.</param>
    /// <param name="tied">Whether a cell belongs to it and to other rows.</param>
    public static void CheckGroup(IReadOnlyList<TableRow> rows, int row, bool tied)
    {
        if (rows[row].GroupLevel is < 0 or > 100) throw Wrong($"Row {row + 1} is the heading of a group of level {rows[row].GroupLevel}. The levels start from 1.");
        if (tied) throw Wrong($"Row {row + 1} is the heading of a group, and a cell over several rows ties it to others.");
    }

    private List<RowGroup> Groups(IReadOnlyList<TableRow> rows, List<Place>[] places, double[] edges, Builder.Around under, Zone zone)
    {
        var known = new Dictionary<(string, TextStyle), double>();
        var groups = new List<RowGroup>();
        var cells = new List<PlacedCell>();
        var part = builder.Parent;
        for (int start = 0, end; start < rows.Count; start = end)
        {
            end = start + 1;
            for (var row = start; row < end; row++)
            {
                foreach (var place in places[row]) end = Math.Max(end, row + place.Cell.Rows);
                if (zone != Zone.Body || rows[row].GroupLevel == 0) continue;
                CheckGroup(rows, row, end - start > 1);
            }
            cells.Clear();
            var looks = new RowLook[end - start];
            for (var row = start; row < end; row++)
            {
                looks[row - start] = new(rows[row].Background ?? zone switch { Zone.Header => table.HeaderBackground, Zone.Footer => table.FooterBackground, _ => row % 2 == 1 ? table.Stripe : null }, rows[row].LineAbove);
                builder.Parent = part;
                var line = builder.Under("TR");
                foreach (var place in places[row])
                {
                    var (column, cell, index) = place;
                    var padding = Padding(rows[row], cell);
                    var room = edges[column + cell.Columns] - edges[column] - padding.Across;
                    Box? content = null;
                    if (line is not null)
                    {
                        builder.Parent = line;
                        builder.Parent = CellTag(cell, zone, column);
                    }
                    if (cell.Content is { } block)
                    {
                        Enter(zone, row, index);
                        var look = CellLook(under, zone, rows[row], place) with { Align = cell.Align ?? table.Columns[column].Align };
                        var lack = 0.0;
                        if (_lacks is not null && (zone == Zone.Body ? _lacks.TryGetValue((row, column), out lack) : zone == Zone.Footer && Behind(place, look, known) is { } own && (lack = Math.Max(0, _behind[column] - own)) >= 0))
                        {
                            look = look with { Align = Align.Right };
                            room -= Math.Min(lack, Math.Max(0, room - builder.Measure(block, look).Least)); // but no number is broken for it
                        }
                        content = builder.Build(block, room, look);
                        Leave();
                    }
                    cells.Add(new(row - start, column, cell.Rows, cell.Columns, content, cell.Background, cell.Vertical, padding));
                }
            }
            var level = zone == Zone.Body ? rows[start].GroupLevel : 0;
            var keep = end < rows.Count && (rows[end - 1].KeepWithNext || rows[end].KeepWithPrevious || level > 0);
            groups.Add(new(RowGroup.TopsFor(cells, end - start), [.. cells], looks, keep) { Begin = start, End = end, Level = level });
        }
        builder.Parent = part;
        return groups;
    }

    /// <summary>The look of a cell: what its column says, then its row, and then the cell itself.</summary>
    private Builder.Around CellLook(Builder.Around look, Zone zone, TableRow row, Place place) =>
        (zone == Zone.Header || table.Columns[place.Column].Style is not { } style ? look : look.With(style)).With(row.Style).With(place.Cell.Style);

    private Tag? CellTag(Cell cell, Zone zone, int column)
    {
        var header = zone == Zone.Header;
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
