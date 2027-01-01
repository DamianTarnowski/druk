using Druk.Layout;
using static Druk.Layout.RefusedException;

namespace Druk.Docx;

internal sealed partial class Flow
{
    private const int MostColumns = 63;

    private static readonly Sides NoSides = new(0);

    private int _tables; // how many tables it is in

    /// <summary>A cell that goes on in the rows below.</summary>
    private readonly record struct Taken(Cell Cell, int Rows, int? Fill, Sides Padding);

    private void Table(Table table, Place place, double before, double after, bool next)
    {
        var builder = new TableBuilder(_builder, table, place.Width, place.Around);
        var (header, body) = builder.Arrange();
        var (foot, footer) = builder.LastFooter(out var others);
        if (header.Length + body.Length + footer.Length == 0)
        {
            _room += before + after;
            return;
        }
        CheckColumns(table.Columns.Count);
        var widths = Widths([.. table.Columns.Select(column => column.Width)], place.Width, () => builder.Widths(header, body));
        BeforeTable(place, before);
        var grid = OpenTable(place.Left, widths, new(Border.Of(table.TopLine ?? table.Outline, _notes), Border.Of(table.Outline, _notes), Border.Of(table.BottomLine ?? table.Outline, _notes), Border.Of(table.Outline, _notes), null),
            Border.Of(table.RowLine, _notes), Border.Of(table.ColumnLine, _notes), table.Padding, names: table.Columns[0].NamesRows, header: header.Length > 0, table.Description);
        if (others) _notes.Add(DocxChangeKind.TableFooter, "The footer of a table stands only at its end, and speaks of the whole table as of one page. Those of the pages before are only in the PDF, because Word does not count what stands on a page.");
        var line = body.Length + footer.Length > 0 ? table.HeaderLine : null;
        var lower = foot.FirstOrDefault()?.LineAbove ?? (footer.Length > 0 ? table.FooterLine : null);
        if (table.Rows.Any(row => row.GroupLevel > 0)) _notes.Add(DocxChangeKind.GroupHeading, "The heading of a group of rows stands only where the group starts. In the PDF it comes back at the top of every page that the group goes on to.");
        builder.LineUp(body);
        Rows(table, builder, TableBuilder.Zone.Header, table.Header, header, grid, place.With(table.HeaderStyle), null, table.Rows.FirstOrDefault()?.LineAbove ?? (body.Length == 0 ? lower : null) ?? line, body.Length + footer.Length > 0 || next);
        Rows(table, builder, TableBuilder.Zone.Body, table.Rows, body, grid, place, header.Length > 0 ? line : null, lower, footer.Length > 0 || next);
        _choices++; // headings in it are not in a list of contents either
        Rows(table, builder, TableBuilder.Zone.Footer, foot, footer, grid, place.With(table.FooterStyle), header.Length + body.Length == 0 ? null : table.FooterLine ?? (body.Length == 0 ? line : null), null, next);
        _choices--;
        CloseTable(after);
    }

    /// <summary>The header, the rows or the footer of a table.</summary>
    /// <param name="table">The table.</param>
    /// <param name="builder">What has laid it out.</param>
    /// <param name="zone">Which of the three.</param>
    /// <param name="rows">The rows.</param>
    /// <param name="places">Their cells in their places.</param>
    /// <param name="grid">Widths of the columns.</param>
    /// <param name="place">What cells take from around them.</param>
    /// <param name="above">The line above the first row, unless it has its own.</param>
    /// <param name="below">The line below the last row.</param>
    /// <param name="next">Whether the last row stays with what follows.</param>
    private void Rows(Table table, TableBuilder builder, TableBuilder.Zone zone, IReadOnlyList<TableRow> rows, List<TableBuilder.Place>[] places, int[] grid, Place place, Line? above, Line? below, bool next)
    {
        var header = zone == TableBuilder.Zone.Header;
        var (name, style) = zone switch
        {
            TableBuilder.Zone.Header => (nameof(Druk.Table.Header), "Table Heading"),
            TableBuilder.Zone.Body => (nameof(Druk.Table.Rows), "Table Text"),
            _ => (nameof(Druk.Table.Footer), "Table Footer"),
        };
        var taken = new Taken[grid.Length];
        var columns = header ? [] : table.Columns.Select(column => column.Style is null ? place : place.With(column.Style)).ToArray();
        // Word gives every cell of a row the largest room above and below that one of them asks for. So all say the smallest, and what is more stands inside.
        // The room above counts where a cell starts, and the one below where it ends.
        var leasts = new double[rows.Count];
        var lowests = new double[rows.Count];
        leasts.AsSpan().Fill(double.PositiveInfinity);
        lowests.AsSpan().Fill(double.PositiveInfinity);
        for (var row = 0; row < rows.Count; row++)
            foreach (var one in places[row])
            {
                var (sides, last) = (builder.Padding(rows[row], one.Cell), row + one.Cell.Rows - 1);
                (leasts[row], lowests[last]) = (Math.Min(leasts[row], sides.Top), Math.Min(lowests[last], sides.Bottom));
            }
        var group = 0; // the row after the last one that a cell reaches into from here
        var reached = 0; // the same for the rows above
        for (var row = 0; row < rows.Count; row++)
        {
            foreach (var one in places[row]) group = Math.Max(group, row + one.Cell.Rows);
            if (zone == TableBuilder.Zone.Body && rows[row].GroupLevel != 0) TableBuilder.CheckGroup(rows, row, group > row + 1 || reached > row);
            reached = group;
            var end = row == rows.Count - 1;
            var keep = end ? next : place.Together || group > row + 1 || rows[row].KeepWithNext || rows[row].GroupLevel > 0 || rows[row + 1].KeepWithPrevious || header;
            var look = place.With(rows[row].Style);
            var behind = rows[row].Background ?? zone switch { TableBuilder.Zone.Header => table.HeaderBackground, TableBuilder.Zone.Footer => table.FooterBackground, _ => row % 2 == 1 ? table.Stripe : null };
            var fill = behind is { } colour ? _notes.Solid(colour) : (int?)null;
            var top = Edge(rows[row].LineAbove ?? (row == 0 ? above : null));
            var bottom = Edge(end ? below : rows[row + 1].LineAbove);
            OpenRow(header, whole: true, 0, look.Around.Style.Change);
            var least = double.IsFinite(leasts[row]) ? leasts[row] : 0;
            var high = places[row].Any(one => one.Cell is { Vertical: VerticalAlign.Stretch, Rows: 1, Content: Druk.Frame }) ? Height(row) : 0;
            var at = 0;
            for (var column = 0; column < grid.Length;)
            {
                if (taken[column] is { Rows: > 0 } higher)
                {
                    taken[column] = higher with { Rows = higher.Rows - 1 };
                    Open(higher.Cell, "continue", new(null, null, higher.Rows == 1 ? bottom : null, null, null), higher.Fill, higher.Padding with { Top = least, Bottom = Below(row, row + higher.Rows - 1) });
                    // Nobody sees this paragraph, and with the height of a line it could make the row higher.
                    Fill(0, next: keep);
                    part.End();
                    column += higher.Cell.Columns;
                    continue;
                }
                var here = places[row][at++];
                var (_, cell, index) = here;
                _path.Add(new(name, row, nameof(TableRow.Cells), index));
                var own = cell.Background is { } mine ? _notes.Solid(mine) : fill;
                var padding = builder.Padding(rows[row], cell);
                Open(cell, cell.Rows > 1 ? "restart" : null, new(top, null, cell.Rows == 1 ? bottom : null, null, null), own, padding with { Top = least, Bottom = Below(row, row + cell.Rows - 1) });
                var around = header || table.Columns[column].Style is null ? look : columns[column].With(rows[row].Style);
                var inside = around.With(cell.Style, cell.Align ?? table.Columns[column].Align).Cell(Sum(column, cell.Columns) / 20.0 - padding.Across, keep);
                if (builder.Behind(zone, rows[row], row, here) is { } tail) inside = LineUp(inside, table.Columns[column].LineUpAt!.Value, tail);
                var content = cell is { Vertical: VerticalAlign.Stretch, Rows: 1, Content: Druk.Frame frame } && high - padding.Down is var room && frame.MinHeight < room ? frame with { MinHeight = room } : cell.Content;
                Cell(content, inside with { Style = shared.Style(style, inside.Around.Style, 0) }, keep, padding.Top - least, padding.Bottom - lowests[row + cell.Rows - 1]);
                part.End();
                _path.RemoveAt(_path.Count - 1);
                if (cell.Rows > 1) taken[column] = new(cell, cell.Rows - 1, own, padding);
                column += cell.Columns;

                void Open(Cell cell, string? merged, Box borders, int? fill, Sides padding) => OpenCell(Sum(column, cell.Columns), cell.Columns, merged, borders, fill, table.Padding, padding, cell.Vertical);
            }
            part.End();
        }

        // Word paints the background of a cell that goes on below as far down as the room in its first row says, so it says no more there than in its last row.
        double Below(int row, int last) => Math.Min(double.IsFinite(lowests[row]) ? lowests[row] : 0, lowests[last]);

        // How high a row is on paper, going by the cells that are all in it.
        double Height(int row)
        {
            double height = 0;
            foreach (var one in places[row])
            {
                if (one.Cell is not { Rows: 1, Content: { } content }) continue;
                var padding = builder.Padding(rows[row], one.Cell);
                var around = header || table.Columns[one.Column].Style is null ? place.With(rows[row].Style) : columns[one.Column].With(rows[row].Style);
                height = Math.Max(height, padding.Down + this.Height(content, around.With(one.Cell.Style, one.Cell.Align ?? table.Columns[one.Column].Align).Cell(Sum(one.Column, one.Cell.Columns) / 20.0 - padding.Across, false)));
            }
            return height;
        }

        int Sum(int from, int count)
        {
            var sum = 0;
            for (var i = from; i < from + count; i++) sum += grid[i];
            return sum;
        }

        // One without thickness is there to say that no line is.
        Border? Edge(Line? line) => line is { Width: 0 } ? new(0, 0, 0) : Border.Of(line, _notes);
    }

    /// <summary>The place for a number that has a character in common with the others of its column, where there is this much room behind it.</summary>
    private Place LineUp(Place cell, char mark, double tail)
    {
        // As Word has it, a number in a cell goes to a decimal tab stop by itself.
        if (mark is ',' or '.' && cell.Width - tail - 0.5 is > 1 and var at) return cell with { Around = cell.Around with { Align = Align.Left }, LineUp = at };
        _notes.Add(DocxChangeKind.LineUp, mark is ',' or '.' ? "Numbers stand at the right edge, because there is no room to line them up." : $"Numbers stand at the right edge and not with '{mark}' one under another. Word lines them up only with a comma or a full stop.");
        return cell with { Around = cell.Around with { Align = Align.Right } };
    }

    private void Row(Row row, Place place, double before, double after, bool next)
    {
        var count = row.Items.Count;
        if (count == 0)
        {
            _room += before + after;
            return;
        }
        CheckColumns(count);
        var gap = Check(row.Gap, nameof(Druk.Row.Gap));
        var widths = Widths([.. row.Items.Select(item => item?.Width ?? Width.Auto)], place.Width - gap * (count - 1), () => _builder.RowWidths(row, place.Width, place.Around));
        // Word has no room between columns, so it stands in the cells, on the right.
        gap = Math.Min(gap, place.Width / count);
        for (var i = 0; i < count - 1; i++) widths[i] += gap;
        BeforeTable(place, before);
        var grid = OpenTable(place.Left, widths, new(null, null, null, null, null), null, null, NoSides);
        OpenRow(header: false, whole: true, 0, place.Around.Style.Change);
        var high = row.Align == VerticalAlign.Stretch ? Height(row, place) : 0;
        next |= place.Together;
        for (var i = 0; i < count; i++)
        {
            _path.Add(new(nameof(Druk.Row.Items), i));
            var room = i < count - 1 ? gap : 0;
            OpenCell(grid[i], 1, null, null, null, NoSides, NoSides with { Right = room }, row.Align);
            var (content, cell) = (row.Items[i]?.Content, place.Cell(widths[i] - room, next));
            if (content is Frame frame && frame.MinHeight < high) content = frame with { MinHeight = high };
            // A last part as wide as its one line of text ends at the right edge. In Word the part is a little wider, or a number in it has fewer digits than there is room for.
            if (i > 0 && i == count - 1 && row.Items[i] is { Width.Kind: WidthKind.Auto } && content is Paragraph { Align: null } line && place.Around.Align == Align.Left && !line.Content.Any(one => one is Leader)
                && widths[i] - _builder.Measure(line, place.Around).Most is var more && more > -0.05 && more < Loose(widths[i]) + 0.05 && Lines(line.Content, place.Around.With(line.Style).Style, widths[i] + 0.05, line.FirstLineIndent) is (_, { Count: 1 })) cell = cell.With(null, Align.Right);
            Cell(content, cell, next);
            part.End();
            _path.RemoveAt(_path.Count - 1);
        }
        part.End();
        CloseTable(after);
    }

    /// <summary>How high a block is on paper, or nothing when it has no room there.</summary>
    private double Height(Block block, Place place)
    {
        try
        {
            return shared.Trial().Build(block, place.Width, place.Around).Height;
        }
        catch (RefusedException refused) when (refused.Reason == DocumentRejection.TooLarge)
        {
            return 0;
        }
    }

    private static void CheckColumns(int count)
    {
        if (count > MostColumns) throw new RefusedException(DocumentRejection.TooLarge, $"There are {count} columns, and Word can have {MostColumns}.");
    }

    /// <summary>
    /// The widths Druk would give the columns on paper. Where words are wider than their columns a PDF is refused, because they would run into one another. Word
    /// divides such words, and whoever edits the file can mend it, so there the columns are made to fit.
    /// </summary>
    private double[] Widths(Width[] asked, double width, Func<double[]> find)
    {
        try
        {
            return Loosen(asked, find(), width);
        }
        catch (RefusedException refused) when (refused.Reason == DocumentRejection.TooLarge)
        {
            _notes.Add(DocxChangeKind.Width, "The columns together are wider than the room there is, and were made narrower.");
            width = Math.Max(asked.Length, width);
            var wants = Array.ConvertAll(asked, one => one.Kind == WidthKind.Points ? Math.Min(one.Value, Lengths.Most) : width / asked.Length);
            var sum = Math.Max(1, wants.Sum());
            return Array.ConvertAll(wants, one => one * width / sum);
        }
    }

    /// <summary>
    /// Druk makes a column that follows its contents exactly as wide as they are. Other programs count a little differently, and a hair too much puts the last
    /// digit of a date on a line of its own, so here such columns are a little wider. The room comes from what is left, or from those that share the rest.
    /// </summary>
    private static double[] Loosen(Width[] asked, double[] widths, double room)
    {
        double wanted = 0, shares = 0, left = Math.Max(0, room - widths.Sum());
        for (var i = 0; i < widths.Length; i++)
            if (asked[i].Kind == WidthKind.Auto) wanted += More(i);
            else if (asked[i].Kind == WidthKind.Share) shares += widths[i];
        if (wanted <= 0) return widths;
        var taken = Math.Min(Math.Max(0, wanted - left), shares / 10);
        var part = Math.Min(1, (left + taken) / wanted);
        return [.. widths.Select((width, i) => asked[i].Kind switch { WidthKind.Auto => width + part * More(i), WidthKind.Share when shares > 0 => width * (1 - taken / shares), _ => width })];

        double More(int i) => Math.Clamp((asked[i].Ceiling ?? double.PositiveInfinity) - widths[i], 0, Loose(widths[i]));
    }

    private static double Loose(double width) => 1 + width / 200;

    /// <summary>Puts a paragraph before a table when there has to be one: for room, or because Word joins two tables that touch.</summary>
    private void BeforeTable(Place place, double before)
    {
        before = Drop(place, before);
        var change = place.Around.Style.Change;
        // What only keeps two tables apart goes with the one that goes.
        if (_last == Written.Table) Fill(_room + before, change: _table is { Kind: ChangeKind.Deleted } ? _table : change is { Kind: ChangeKind.Deleted } ? change : _table ?? change);
        else if (_room + before > 0) Fill(_room + before);
        Settle(end: false);
        _table = change;
    }

    /// <summary>Starts a table and gives the widths of its columns in twentieths of a point.</summary>
    /// <param name="left">How far it stands from the left edge.</param>
    /// <param name="widths">Widths of the columns in points.</param>
    /// <param name="box">The lines around it.</param>
    /// <param name="across">The lines between rows.</param>
    /// <param name="down">The lines between columns.</param>
    /// <param name="padding">Room in the cells.</param>
    /// <param name="names">Whether the first column says what the rows are about.</param>
    /// <param name="header">Whether the first row says what the columns are about.</param>
    /// <param name="description">What is read out of it.</param>
    private int[] OpenTable(double left, double[] widths, Box box, Border? across, Border? down, Sides padding, bool names = false, bool header = false, string? description = null)
    {
        var grid = new int[widths.Length];
        double edge = 0;
        for (var i = 0; i < grid.Length; i++) grid[i] = Math.Max(20, -Lengths.Twips(edge) + Lengths.Twips(edge += widths[i])); // rounded so that the edges stay in place
        part.Start("tbl");
        part.Start("tblPr");
        Twentieths("tblW", grid.Sum());
        if (Lengths.Twips(left) is not 0 and var indent) Twentieths("tblInd", indent);
        if ((box.Top ?? box.Left ?? box.Bottom ?? box.Right ?? across ?? down) is not null)
        {
            part.Start("tblBorders");
            Side("top", box.Top);
            Side("left", box.Left);
            Side("bottom", box.Bottom);
            Side("right", box.Right);
            Side("insideH", across);
            Side("insideV", down);
            part.End();
        }
        part.Start("tblLayout");
        part.With("type", "fixed");
        part.End();
        part.Start("tblCellMar"); // said even when there is no room, because programs have their own idea of what silence means
        Twentieths("top", Lengths.Twips(padding.Top));
        Twentieths("left", Lengths.Twips(padding.Left));
        Twentieths("bottom", Lengths.Twips(padding.Bottom));
        Twentieths("right", Lengths.Twips(padding.Right));
        part.End();
        if (names) // the same twice: as bits for old versions, and in words
        {
            part.Start("tblLook");
            part.With("val", header ? "06A0" : "0680").With("firstRow", header ? 1 : 0).With("lastRow", 0).With("firstColumn", 1).With("lastColumn", 0).With("noHBand", 1).With("noVBand", 1);
            part.End();
        }
        if (!string.IsNullOrWhiteSpace(description)) part.Value("tblDescription", Words.InAttribute(description));
        part.End();
        part.Start("tblGrid");
        foreach (var width in grid)
        {
            part.Start("gridCol");
            part.With("w", width);
            part.End();
        }
        part.End();
        return grid;
    }

    private void CloseTable(double after)
    {
        part.End();
        (_last, _lastBox, _hollow) = (Written.Table, null, false);
        _room += after;
        Forget();
    }

    private void OpenRow(bool header, bool whole, double height, TextChange? change)
    {
        part.Start("tr");
        if (!header && !whole && height <= 0 && change is null) return;
        part.Start("trPr");
        if (whole) part.Empty("cantSplit");
        if (height > 0)
        {
            part.Start("trHeight");
            part.With("val", Lengths.Twips(height)).With("hRule", "atLeast");
            part.End();
        }
        if (header) part.Empty("tblHeader");
        if (change is not null) Track(change, () => { });
        part.End();
    }

    private void OpenCell(int width, int columns, string? merged, Box? borders, int? fill, Sides usual, Sides padding, VerticalAlign align)
    {
        part.Start("tc");
        part.Start("tcPr");
        Twentieths("tcW", width);
        if (columns > 1) part.Value("gridSpan", columns);
        if (merged is not null) part.Value("vMerge", merged);
        if (borders is not null && (borders.Top ?? borders.Bottom) is not null)
        {
            part.Start("tcBorders");
            Side("top", borders.Top);
            Side("bottom", borders.Bottom);
            part.End();
        }
        if (fill is { } colour) Shade(colour);
        if (padding != usual)
        {
            part.Start("tcMar");
            if (padding.Top != usual.Top) Twentieths("top", Lengths.Twips(padding.Top));
            if (padding.Left != usual.Left) Twentieths("left", Lengths.Twips(padding.Left));
            if (padding.Bottom != usual.Bottom) Twentieths("bottom", Lengths.Twips(padding.Bottom));
            if (padding.Right != usual.Right) Twentieths("right", Lengths.Twips(padding.Right));
            part.End();
        }
        if (align is VerticalAlign.Middle or VerticalAlign.Bottom) part.Value("vAlign", align == VerticalAlign.Middle ? "center" : "bottom");
        part.End();
    }

    /// <summary>Writes what stands in a cell, which is a small body of its own.</summary>
    private void Cell(Block? content, Place place, bool next, double above = 0, double below = 0)
    {
        var (around, table) = ((_last, _room, _asked, _lastBox, _hollow), _table);
        (_last, _room, _asked, _lastBox, _hollow) = (Written.Nothing, 0, false, null, false);
        _tables++;
        if (content is not null) Block(content, place, above, below, next, false);
        else if (above + below > 0) (_room, _asked) = (above + below, true);
        Finish(place, next);
        _tables--;
        ((_last, _room, _asked, _lastBox, _hollow), _table) = (around, table);
    }

    private void Twentieths(string name, int value)
    {
        part.Start(name);
        part.With("w", value).With("type", "dxa");
        part.End();
    }

    private void Side(string name, Border? border)
    {
        if (border is not { } line) return;
        part.Start(name);
        if (line.Size == 0) part.With("val", "nil");
        else part.With("val", "single").With("sz", line.Size).With("space", line.Space).With("color", Styles.Hex(line.Colour));
        part.End();
    }

    private void Shade(int colour)
    {
        part.Start("shd");
        part.With("val", "clear").With("color", "auto").With("fill", Styles.Hex(colour));
        part.End();
    }
}
