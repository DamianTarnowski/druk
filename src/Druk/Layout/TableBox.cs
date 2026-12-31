namespace Druk.Layout;

/// <summary>A cell whose place in the table is known.</summary>
internal sealed record PlacedCell(int Row, int Column, int Rows, int Columns, Box? Content, Colour? Background, VerticalAlign Vertical)
{
    /// <summary>The height it needs.</summary>
    public double Needs(Sides padding) => (Content?.Height ?? 0) + padding.Down;
}

/// <summary>What a whole row brings besides its cells.</summary>
internal readonly record struct RowLook(Colour? Background, Line? LineAbove);

/// <summary>Rows that cells reaching over several of them tie together; most often just one.</summary>
/// <param name="tops">Where every row starts, and at the end where the last one ends.</param>
/// <param name="cells">The cells, with their places counted from the first of these rows.</param>
/// <param name="looks">One for every row.</param>
/// <param name="keepWithNext">Whether a page may not end after these rows.</param>
internal sealed class RowGroup(double[] tops, PlacedCell[] cells, RowLook[] looks, bool keepWithNext)
{
    /// <summary>The rows of the table that start in it: from this one up to <see cref="End"/>. The first may have started on the page before, and then it is not one of them.</summary>
    public int Begin { get; init; }

    public int End { get; init; }

    /// <summary>Of which level the group is that this row is the heading of, or 0.</summary>
    public int Level { get; init; }

    /// <summary>Whether it is only a part of a row, which would say nothing on the next page.</summary>
    public bool Parted { get; init; }

    private readonly PlacedCell[] _cells = cells;
    private readonly RowLook[] _looks = looks;

    /// <summary>Rows as high as their cells need. What a cell over several rows lacks goes to the last of them.</summary>
    public static double[] TopsFor(List<PlacedCell> cells, int rows, Sides padding)
    {
        var tops = new double[rows + 1];
        var wide = false;
        foreach (var cell in cells)
            if (cell.Rows == 1) tops[cell.Row + 1] = Math.Max(tops[cell.Row + 1], cell.Needs(padding));
            else wide = true;
        if (!wide)
        {
            for (var row = 1; row < rows; row++) tops[row + 1] += tops[row];
            return tops;
        }
        var ending = cells.Where(cell => cell.Rows > 1).ToLookup(cell => cell.Row + cell.Rows);
        for (var row = 0; row < rows; row++)
        {
            tops[row + 1] += tops[row];
            foreach (var cell in ending[row + 1]) tops[row + 1] = Math.Max(tops[row + 1], tops[cell.Row] + cell.Needs(padding));
        }
        return tops;
    }

    public double Height => tops[^1];

    public bool KeepWithNext => keepWithNext;

    public int Rows => tops.Length - 1;

    public ReadOnlySpan<double> Tops => tops;

    public ReadOnlySpan<PlacedCell> Cells => _cells;

    public ReadOnlySpan<RowLook> Looks => _looks;

    /// <summary>The height they need when the empty room at the end of the last row is left out.</summary>
    public double Least(Sides padding)
    {
        var least = tops[^2];
        foreach (var cell in _cells) if (cell.Row + cell.Rows == Rows) least = Math.Max(least, tops[cell.Row] + (cell.Content?.Least ?? 0) + padding.Down);
        return least;
    }

    /// <summary>The same with less empty room at the end.</summary>
    public RowGroup Shorten(double height, Sides padding)
    {
        var cells = Array.ConvertAll(_cells, cell =>
        {
            var room = height - tops[cell.Row] - padding.Down;
            return cell.Row + cell.Rows == Rows && cell.Content is { } content && content.Height > room ? cell with { Content = content.Shorten(room) } : cell;
        });
        return new([.. tops.AsSpan(0, Rows), height], cells, _looks, KeepWithNext) { Begin = Begin, End = End, Level = Level, Parted = Parted };
    }

    /// <summary>
    /// Divides rows too high for a page, through the cells that reach over several. A row in which the page ends goes to the next one whole, unless it is too
    /// high for that as well. Null when not even a line fits.
    /// </summary>
    public (RowGroup First, RowGroup After)? Split(double room, Sides padding)
    {
        var row = 0;
        while (row < Rows - 1 && tops[row + 1] <= room) row++;
        var top = tops[row];
        // Every cell is divided only once here: one inside another would double the work with each level.
        var halves = new (Box? Above, Box? Below)[_cells.Length];
        var within = top > 0 ? Fits() : Try(cell => cell.Row == row, room);
        if (!within && row == 0) return null;
        var end = within || top <= 0 ? room : top;
        var reaching = Try(cell => cell.Row < row && cell.Row + cell.Rows > row, end);
        if (!within && top <= 0) // rows of no height would leave the page empty, so the cut goes through the cells that reach further down
        {
            if (!reaching) return null;
            within = true;
        }

        var first = new List<PlacedCell>();
        var rest = new List<PlacedCell>();
        for (var i = 0; i < _cells.Length; i++)
        {
            var cell = _cells[i];
            if (cell.Row + cell.Rows <= row) first.Add(cell);
            else if (cell.Row > row || cell.Row == row && !within) rest.Add(cell with { Row = cell.Row - row });
            else
            {
                first.Add(cell with { Rows = row - cell.Row + (within ? 1 : 0), Content = halves[i].Above, Vertical = RowBox.Divided(cell.Vertical) });
                rest.Add(cell with { Row = 0, Rows = cell.Row + cell.Rows - row, Content = halves[i].Below, Vertical = RowBox.Divided(cell.Vertical) });
            }
        }
        var looks = _looks.AsSpan(row).ToArray();
        if (within) looks[0] = looks[0] with { LineAbove = null };
        var middle = Math.Max(Begin, End - Rows + row + (within ? 1 : 0));
        return (new(within ? [.. tops.AsSpan(0, row + 1), room] : tops[..(row + 1)], [.. first], _looks[..(within ? row + 1 : row)], false) { Begin = Begin, End = middle, Level = Level, Parted = true },
            new(TopsFor(rest, looks.Length, padding), [.. rest], looks, KeepWithNext) { Begin = middle, End = End, Level = Level, Parted = true });

        // Whether the page may end inside the row, although it could end above it: when nothing that starts in the row suffers.
        bool Fits()
        {
            var space = room - top - padding.Down;
            if (space < 0) return false;
            for (var i = 0; i < _cells.Length; i++)
            {
                if (_cells[i].Row != row || _cells[i].Content is not { } content) continue;
                if (content.Least <= space) halves[i] = RowBox.Halves(content, space);
                else if (_cells[i].Needs(padding) > room && content.Split(space, false) is { } cut) halves[i] = (cut.First, cut.Rest);
                else return false;
            }
            return true;
        }

        bool Try(Func<PlacedCell, bool> which, double bottom)
        {
            var any = false;
            for (var i = 0; i < _cells.Length; i++)
            {
                if (!which(_cells[i])) continue;
                halves[i] = RowBox.Halves(_cells[i].Content, bottom - tops[_cells[i].Row] - padding.Down);
                any |= halves[i].Above is not null;
            }
            return any;
        }
    }
}

/// <summary>What all parts of one table share.</summary>
/// <param name="Table">The table as it was asked for.</param>
/// <param name="Edges">Left edges of the columns, and at the end the right edge of the last one.</param>
/// <param name="Header">The rows that come back on every page.</param>
/// <param name="Footer">Makes the rows below a part of the table, and the element they belong to when they are to be read.</param>
/// <param name="Tag">The element of the table.</param>
internal sealed record TableLook(Table Table, double[] Edges, RowGroup? Header, Func<TablePart, (RowGroup Rows, Tag? Tag)?>? Footer, Tag? Tag)
{
    /// <summary>Whether the header has been drawn already, so that from now on it only comes back.</summary>
    public bool Shown { get; set; }

    /// <summary>Whether some rows are headings of groups.</summary>
    public bool Grouped { get; init; }
}

internal sealed class TableBox : Box
{
    private readonly TableLook _look;
    private readonly Parts<RowGroup> _groups;
    private readonly RowGroup[] _open; // the headings of the groups that began on a page before
    private readonly RowGroup[] _again; // those of them that come back here: all, unless there is no room
    private readonly double[] _tops; // of every group in the full list, and the end of the last
    private readonly bool _ends; // whether the table ends here
    private readonly RowGroup? _footer;
    private readonly Tag? _footerTag;

    public TableBox(TableLook look, RowGroup[] groups) : this(look, new(groups, 0, groups.Length), Tops(groups), true, []) { }

    private TableBox(TableLook look, Parts<RowGroup> groups, double[] tops, bool ends, RowGroup[] open, bool bare = false)
    {
        (_look, _groups, _tops, _ends, _open, _again) = (look, groups, tops, ends, open, bare ? [] : open);
        if (look.Footer?.Invoke(PartOf(groups, ends)) is var (footer, tag)) (_footer, _footerTag) = (footer, tag);
        var (start, end) = groups.Whole;
        Height = HeaderHeight + (groups.First?.Height ?? 0) + tops[end] - tops[start] + (groups.Last?.Height ?? 0) + FooterHeight;
    }

    private static TablePart PartOf(Parts<RowGroup> groups, bool ends) => groups.Count == 0 ? new(0, 0, ends) : new(groups[0].Begin, groups[groups.Count - 1].End, ends);

    private double HeaderHeight
    {
        get
        {
            var height = _look.Header?.Height ?? 0;
            foreach (var heading in _again) height += heading.Height;
            return height;
        }
    }

    private double FooterHeight => _footer?.Height ?? 0;

    private static double[] Tops(RowGroup[] groups)
    {
        var tops = new double[groups.Length + 1];
        for (var i = 0; i < groups.Length; i++) tops[i + 1] = tops[i] + groups[i].Height;
        return tops;
    }

    protected override Cut? Divide(double room, bool force)
    {
        if (!force || _again.Length == 0) return DivideBelow(room, force);
        // Rows matter more than headings that come back: those are left out before a row is divided for them.
        var without = new TableBox(_look, _groups, _tops, _ends, _open, bare: true) { Shift = Shift };
        if (without.Height <= room) return new(without, new ColumnBox([], 0));
        return without.DivideBelow(room, false) ?? DivideBelow(room, true) ?? without.DivideBelow(room, true);
    }

    private Cut? DivideBelow(double room, bool force)
    {
        if (_look.Footer is null || _groups.Count == 0) return DivideRows(room, force);
        // How high the footer is may depend on the rows above it, and how many of those there are on how high it is. Below one row it may be higher than below
        // several, so when that leaves no room it is tried without.
        var one = _look.Footer(PartOf(_groups.Before(1), false))?.Rows.Height ?? 0;
        return DivideAbove(one, room, force) ?? (one > 0 ? DivideAbove(0, room, force) : null);
    }

    /// <summary>Divides the table above a footer that is thought to be so high.</summary>
    private Cut? DivideAbove(double taken, double room, bool force)
    {
        for (var i = 0; i < 6; i++)
        {
            if (taken >= room || DivideRows(room - taken, force) is not { } cut) return null;
            var needed = ((TableBox)cut.First).FooterHeight;
            if (needed <= taken + 0.001) return cut;
            taken = needed;
        }
        throw new RefusedException(PdfRejection.TooLarge, "The footer of a table gets higher with every row it is told of.");
    }

    /// <param name="room">How high the header and the rows may be together.</param>
    /// <param name="force">Whether a row may be divided.</param>
    private Cut? DivideRows(double room, bool force)
    {
        var padding = _look.Table.Padding;
        var y = HeaderHeight;
        var fits = 0;
        while (fits < _groups.Count && y + _groups[fits].Height <= room) y += _groups[fits++].Height;
        if (fits == _groups.Count)
        {
            // All rows fit, but not with the footer that ends the table.
            if (_look.Footer is null || fits == 0) return null;
            if (fits == 1) return force && _groups[0].Split(_groups[0].Least(padding) - 0.01, padding) is { } two ? Halves(_groups.Before(0, two.First), _groups.After(1, two.After)) : null;
            y -= _groups[--fits].Height;
        }
        var shorter = fits + 1 < _groups.Count && y + _groups[fits].Least(padding) <= room ? _groups[fits].Shorten(room - y, padding) : null; // the page ends in the empty room at the end of it
        var end = shorter is null ? fits : fits + 1;
        var at = end;
        while (at > 0 && _groups[at - 1].KeepWithNext) at--;
        if (at == 0 && force) at = end;
        if (at > fits) return Halves(_groups.Before(fits, shorter), _groups.After(at));
        if (at > 0) return Halves(_groups.Before(at), _groups.After(at));
        return force && _groups[0].Split(room - HeaderHeight, padding) is { } cut ? Halves(_groups.Before(0, cut.First), _groups.After(1, cut.After)) : null;
    }

    public override int Lines(int most)
    {
        var rows = 0;
        for (var i = 0; i < _groups.Count && rows < most; i++) rows += _groups[i].Rows;
        return Math.Min(most, rows);
    }

    protected override Cut? DivideEnd(int lines)
    {
        var at = _groups.Count - 1;
        for (var rows = at < 0 ? 0 : _groups[at].Rows; rows < lines && at > 0; rows += _groups[at].Rows) at--;
        for (var i = 0; i < 8; i++)
        {
            while (at > 0 && _groups[at - 1].KeepWithNext) at--;
            if (at <= 0) return null;
            // The footer of a page in the middle may be higher than the one at the end.
            if (Halves(_groups.Before(at), _groups.After(at)) is var cut && cut.First.Height <= Height) return cut;
            at--;
        }
        return null;
    }

    protected override double LeastHeight() => _groups.Count == 0 || _footer is not null ? Height : Height - _groups[_groups.Count - 1].Height + _groups[_groups.Count - 1].Least(_look.Table.Padding);

    protected override Box Shortened(double height)
    {
        var last = _groups[_groups.Count - 1];
        return Part(_groups.Before(_groups.Count - 1, last.Shorten(height - Height + last.Height, _look.Table.Padding)), _ends);
    }

    public override void Visit(Action<Box> see)
    {
        see(this);
        if (_look.Header is { } header) foreach (var cell in header.Cells) cell.Content?.Visit(see);
        foreach (var heading in _again) foreach (var cell in heading.Cells) cell.Content?.Visit(see);
        for (var i = 0; i < _groups.Count; i++) foreach (var cell in _groups[i].Cells) cell.Content?.Visit(see);
        if (_footer is not null) foreach (var cell in _footer.Cells) cell.Content?.Visit(see);
    }

    private Cut Halves(Parts<RowGroup> above, Parts<RowGroup> below) => new(Part(above, false), new TableBox(_look, below, _tops, _ends, _look.Grouped ? GoingOn(above, below) : []) { Shift = Shift });

    private TableBox Part(Parts<RowGroup> groups, bool ends) => new(_look, groups, _tops, ends, _open, bare: _again.Length == 0) { Shift = Shift };

    /// <summary>The headings of the groups that do not end with these rows.</summary>
    private RowGroup[] GoingOn(Parts<RowGroup> above, Parts<RowGroup> below)
    {
        var open = _open.ToList();
        for (var i = 0; i < above.Count; i++) See(above[i]);
        if (below.Count > 0) See(below[0]);
        if (open.Count > 0 && below.Count > 0 && open[^1] == below[0]) open.RemoveAt(open.Count - 1);
        return [.. open];

        void See(RowGroup row)
        {
            if (row.Level == 0) return;
            while (open.Count > 0 && open[^1].Level >= row.Level) open.RemoveAt(open.Count - 1);
            if (!row.Parted) open.Add(row);
        }
    }

    public override void Draw(Painter painter, double x, double y)
    {
        var table = _look.Table;
        double[] edges = _look.Edges;
        double width = edges[^1], top = y;
        var columns = edges.Length - 1;
        var across = new List<(double Y, double From, double To, Line Line)>();
        var above = new List<(double Y, double From, double To, Line Line)>(); // asked for by single rows, instead of those between all rows
        var down = new List<(double X, double From, double To, Line Line)>();
        var start = _look.Header is null ? 0 : 1;
        var body = start + _again.Length + _groups.Count;
        var count = body + (_footer is null ? 0 : 1);
        for (var i = 0; i < count; i++)
        {
            var header = _look.Header is not null && i == 0;
            var group = Group(i);
            var next = i + 1 < count ? Group(i + 1) : null;
            var drawn = header && table.HeaderLine is not null || i + 1 == body && table.FooterLine is not null; // the line under the last row has a look of its own
            var tops = group.Tops;
            for (var row = 0; row < group.Rows; row++)
                if (group.Looks[row].Background is { } behind) painter.Rectangle(x, y + tops[row], width, tops[row + 1] - tops[row], behind);
            foreach (var cell in group.Cells)
            {
                double left = edges[cell.Column], right = edges[cell.Column + cell.Columns], cellTop = y + tops[cell.Row], bottom = y + tops[cell.Row + cell.Rows];
                if (cell.Background is { } behind) painter.Rectangle(x + left, cellTop, right - left, bottom - cellTop, behind);
                var lastRow = cell.Row + cell.Rows == group.Rows;
                if (group.Looks[cell.Row].LineAbove is { } own) Join(above, cellTop, left, right, own);
                var under = lastRow ? next?.Looks[0].LineAbove : group.Looks[cell.Row + cell.Rows].LineAbove;
                if (table.RowLine is { } rowLine && under is null && !(lastRow && (next is null || drawn))) Join(across, bottom, left, right, rowLine);
                if (table.ColumnLine is { } columnLine && cell.Column + cell.Columns < columns) down.Add((right, cellTop, bottom, columnLine));
            }
            if (header && table.HeaderLine is { } headerLine) across.Add((y + tops[^1], 0, width, headerLine));
            if (i + 1 == body && next is not null && table.FooterLine is { } footerLine) across.Add((y + tops[^1], 0, width, footerLine));
            y += tops[^1];
        }
        if (count > 0 && table.TopLine is { } topLine) across.Add((top, 0, width, topLine));
        if (count > 0 && table.BottomLine is { } bottomLine) across.Add((y, 0, width, bottomLine));
        foreach (var (lineY, from, to, line) in across.Concat(above)) painter.Stroke(x + from, lineY, x + to, lineY, line);
        down.Sort((a, b) => (a.X, a.From).CompareTo((b.X, b.From)));
        for (var i = 0; i < down.Count; i++)
        {
            var (lineX, from, to, line) = down[i];
            while (i + 1 < down.Count && down[i + 1].X == lineX && Math.Abs(down[i + 1].From - to) < 0.001) to = down[++i].To;
            painter.Stroke(x + lineX, from, x + lineX, to, line);
        }
        if (table.Outline is { } outline)
        {
            // Centred on the edge, like the lines inside.
            var half = outline.Width / 2;
            painter.Panel(x - half, top - half, width + outline.Width, y - top + outline.Width, 0, null, outline, false, false);
        }
        DrawContents(painter, x, top);

        RowGroup Group(int index) => index == body ? _footer! : index < start ? _look.Header! : index - start is var row && row < _again.Length ? _again[row] : _groups[row - _again.Length];
    }

    /// <summary>Joins a piece of line with the one before when they meet, so a line across the table is one line in the file.</summary>
    private static void Join(List<(double Y, double From, double To, Line Line)> lines, double y, double from, double to, Line line)
    {
        if (lines.Count > 0 && lines[^1] is var last && Math.Abs(last.Y - y) < 0.001 && Math.Abs(last.To - from) < 0.001 && last.Line == line) lines[^1] = last with { To = to };
        else lines.Add((y, from, to, line));
    }

    private void DrawContents(Painter painter, double x, double y)
    {
        var padding = _look.Table.Padding;
        if (_look.Header is { } header)
        {
            if (_look.Shown) painter.Aside(Painter.Repeated, () => DrawContents(header));
            else DrawContents(header);
            _look.Shown = true;
        }
        if (_again.Length > 0) painter.Aside(Painter.Repeated, () => Array.ForEach(_again, DrawContents));
        for (var i = 0; i < _groups.Count; i++) DrawContents(_groups[i]);
        if (_footer is not null && !_ends) painter.Aside(Painter.Repeated, () => DrawContents(_footer));
        else if (_footer is not null)
        {
            if (_footerTag is { Parent: null }) _look.Tag!.Adopt(_footerTag); // once, though a table in the header of another is drawn on every page
            DrawContents(_footer);
        }

        void DrawContents(RowGroup group)
        {
            foreach (var cell in group.Cells)
            {
                if (cell.Content is not { } content) continue;
                var top = group.Tops[cell.Row];
                var height = group.Tops[cell.Row + cell.Rows] - top;
                painter.Place(cell.Vertical == VerticalAlign.Stretch ? content.Stretch(height - padding.Down) : content, x + _look.Edges[cell.Column] + padding.Left, y + top + padding.Top + RowBox.Lower(cell.Vertical, height - cell.Needs(padding)));
            }
            y += group.Height;
        }
    }
}
