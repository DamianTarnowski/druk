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
internal sealed class RowGroup
{
    private readonly double[] _heights;
    private readonly PlacedCell[] _cells;
    private readonly RowLook[] _looks;

    public RowGroup(double[] heights, PlacedCell[] cells, RowLook[] looks, bool keepWithNext)
    {
        (_heights, _cells, _looks, KeepWithNext) = (heights, cells, looks, keepWithNext);
        Height = heights.Sum();
    }

    public double Height { get; }

    public bool KeepWithNext { get; }

    public ReadOnlySpan<double> Heights => _heights;

    public ReadOnlySpan<PlacedCell> Cells => _cells;

    public ReadOnlySpan<RowLook> Looks => _looks;

    /// <summary>Divides rows too high for a page. Null when not even a line fits.</summary>
    public (RowGroup First, RowGroup After)? Split(double room, Sides padding)
    {
        var row = 0;
        double top = 0;
        while (row < _heights.Length - 1 && top + _heights[row] <= room) top += _heights[row++];
        var first = new List<PlacedCell>();
        var rest = new List<PlacedCell>();
        var any = row > 0;
        double left = 0;
        foreach (var cell in _cells)
        {
            if (cell.Row + cell.Rows <= row) first.Add(cell);
            else if (cell.Row > row) rest.Add(cell with { Row = cell.Row - row });
            else
            {
                double cellTop = 0;
                for (var i = 0; i < cell.Row; i++) cellTop += _heights[i];
                var (above, below) = RowBox.Halves(cell.Content, room - cellTop - padding.Down);
                any |= above is not null;
                first.Add(cell with { Rows = row - cell.Row + 1, Content = above, Vertical = VerticalAlign.Top });
                var tail = cell with { Row = 0, Rows = cell.Row + cell.Rows - row, Content = below, Vertical = VerticalAlign.Top };
                rest.Add(tail);
                var later = 0.0;
                for (var i = row + 1; i < cell.Row + cell.Rows; i++) later += _heights[i];
                if (below is not null) left = Math.Max(left, tail.Needs(padding) - later);
            }
        }
        if (!any) return null;
        return (new([.. _heights.AsSpan(0, row), room - top], [.. first], [.. _looks.AsSpan(0, row + 1)], false),
            new([left, .. _heights.AsSpan(row + 1)], [.. rest], [_looks[row] with { LineAbove = null }, .. _looks.AsSpan(row + 1)], KeepWithNext));
    }
}

/// <summary>What all parts of one table share.</summary>
/// <param name="Table">The table as it was asked for.</param>
/// <param name="Edges">Left edges of the columns, and at the end the right edge of the last one.</param>
/// <param name="Header">The rows that come back on every page.</param>
internal sealed record TableLook(Table Table, double[] Edges, RowGroup? Header);

internal sealed class TableBox : Box
{
    private readonly TableLook _look;
    private readonly Parts<RowGroup> _groups;
    private readonly double[] _tops; // of every group in the full list, and the end of the last

    public TableBox(TableLook look, RowGroup[] groups) : this(look, new(groups, 0, groups.Length), Tops(groups)) { }

    private TableBox(TableLook look, Parts<RowGroup> groups, double[] tops)
    {
        (_look, _groups, _tops) = (look, groups, tops);
        var (start, end) = groups.Whole;
        Height = HeaderHeight + (groups.First?.Height ?? 0) + tops[end] - tops[start] + (groups.Last?.Height ?? 0);
    }

    private double HeaderHeight => _look.Header?.Height ?? 0;

    private static double[] Tops(RowGroup[] groups)
    {
        var tops = new double[groups.Length + 1];
        for (var i = 0; i < groups.Length; i++) tops[i + 1] = tops[i] + groups[i].Height;
        return tops;
    }

    protected override Cut? Divide(double room, bool force)
    {
        var y = HeaderHeight;
        var fits = 0;
        while (fits < _groups.Count && y + _groups[fits].Height <= room) y += _groups[fits++].Height;
        if (fits == _groups.Count) return null;
        var at = fits;
        while (at > 0 && _groups[at - 1].KeepWithNext) at--;
        if (at == 0 && force) at = fits;
        if (at > 0) return new(Part(_groups.Before(at)), Part(_groups.After(at)));
        return force && _groups[0].Split(room - HeaderHeight, _look.Table.Padding) is { } cut ? new(Part(_groups.Before(0, cut.First)), Part(_groups.After(1, cut.After))) : null;
    }

    protected override Cut? DivideEnd()
    {
        var at = _groups.Count - 1;
        while (at > 0 && _groups[at - 1].KeepWithNext) at--;
        return at > 0 ? new(Part(_groups.Before(at)), Part(_groups.After(at))) : null;
    }

    private TableBox Part(Parts<RowGroup> groups) => new(_look, groups, _tops) { Shift = Shift };

    public override void Draw(Painter painter, double x, double y)
    {
        var table = _look.Table;
        double[] edges = _look.Edges;
        double width = edges[^1], top = y;
        var columns = edges.Length - 1;
        var across = new List<(double Y, double From, double To, Line Line)>();
        var down = new List<(double X, double From, double To, Line Line)>();
        var count = _groups.Count + (_look.Header is null ? 0 : 1);
        for (var i = 0; i < count; i++)
        {
            var header = _look.Header is not null && i == 0;
            var group = header ? _look.Header! : _groups[i - (_look.Header is null ? 0 : 1)];
            var tops = new double[group.Heights.Length + 1];
            tops[0] = y;
            for (var row = 0; row < group.Heights.Length; row++)
            {
                tops[row + 1] = tops[row] + group.Heights[row];
                if (group.Looks[row].Background is { } behind) painter.Rectangle(x, tops[row], width, group.Heights[row], behind);
            }
            foreach (var cell in group.Cells)
            {
                double left = edges[cell.Column], right = edges[cell.Column + cell.Columns], cellTop = tops[cell.Row], bottom = tops[cell.Row + cell.Rows];
                if (cell.Background is { } behind) painter.Rectangle(x + left, cellTop, right - left, bottom - cellTop, behind);
                var lastRow = cell.Row + cell.Rows == group.Heights.Length;
                if (table.RowLine is { } rowLine && !(lastRow && i == count - 1) && !(header && lastRow && table.HeaderLine is not null)) Join(across, bottom, left, right, rowLine);
                if (table.ColumnLine is { } columnLine && cell.Column + cell.Columns < columns) down.Add((right, cellTop, bottom, columnLine));
            }
            for (var row = 0; row < group.Heights.Length; row++)
                if (group.Looks[row].LineAbove is { } above && (i > 0 || row > 0))
                {
                    across.RemoveAll(line => Math.Abs(line.Y - tops[row]) < 0.001);
                    across.Add((tops[row], 0, width, above));
                }
            if (header && table.HeaderLine is { } under) across.Add((tops[^1], 0, width, under));
            y = tops[^1];
        }
        foreach (var (lineY, from, to, line) in across) painter.Stroke(x + from, lineY, x + to, lineY, line);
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
        for (var i = _look.Header is null ? 0 : -1; i < _groups.Count; i++)
        {
            var group = i < 0 ? _look.Header! : _groups[i];
            foreach (var cell in group.Cells)
            {
                if (cell.Content is not { } content) continue;
                double top = y, height = 0;
                for (var row = 0; row < cell.Row + cell.Rows; row++)
                    if (row < cell.Row) top += group.Heights[row];
                    else height += group.Heights[row];
                painter.Place(content, x + _look.Edges[cell.Column] + padding.Left, top + padding.Top + RowBox.Lower(cell.Vertical, height - cell.Needs(padding)));
            }
            y += group.Height;
        }
    }
}
