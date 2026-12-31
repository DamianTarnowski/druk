using Druk.Codes;

namespace Druk.Layout;

/// <summary>Two parts of a box that a page ends in the middle of.</summary>
internal readonly record struct Cut(Box First, Box Rest);

/// <summary>What is known about a box that somebody points to or asks for. Most boxes have none of it.</summary>
/// <param name="Id">Its name.</param>
/// <param name="Width">How wide its place is.</param>
/// <param name="Bookmark">Its entry in the list of bookmarks.</param>
/// <param name="Heading">Which of the headings of the document it is, counted from 1, or 0.</param>
/// <param name="GoesOn">Whether it is not the beginning of the block, which is on a page before.</param>
/// <param name="Note">Which of the notes of the document it is, counted from 1, or 0.</param>
/// <param name="Way">Where in the document it is, such as <c>Body[4]</c>. Only when a line is drawn around every block.</param>
internal sealed record Marks(string? Id, double Width, (int Level, string Title)? Bookmark = null, int Heading = 0, bool GoesOn = false, int Note = 0, string? Way = null);

/// <summary>Something with its size already known: a block that has been laid out for a certain width.</summary>
internal abstract class Box
{
    private double? _least;

    public double Height { get; protected init; }

    /// <summary>The height it needs when the empty room at its end is left out, because the page ends there.</summary>
    public double Least => _least ??= LeastHeight();

    /// <summary>How far it stands from the left edge of its place.</summary>
    public double Shift { get; init; }

    public double Before { get; set; }

    public double After { get; set; }

    public bool KeepWithNext { get; set; }

    /// <summary>Not to be divided as long as it fits on a page.</summary>
    public bool Solid { get; set; }

    /// <summary>How many lines right above it have to stay with it.</summary>
    public int LinesBefore { get; set; }

    public Marks? Marks { get; set; }

    /// <summary>Its name, unless it is only the rest of a block that has begun already.</summary>
    public string? Id => Marks is { GoesOn: false, Id: var id } ? id : null;

    /// <summary>The element of the structure that its text or picture belongs to. Without one it is the one around it.</summary>
    public Tag? Tag { get; set; }

    public abstract void Draw(Painter painter, double x, double y);

    /// <summary>Shows this box and all in it, in the order of the document.</summary>
    public virtual void Visit(Action<Box> see) => see(this);

    /// <summary>
    /// Divides the box so that the first part is no higher than <paramref name="room"/>. Null means that it has to go to the next page whole. With
    /// <paramref name="force"/> there is no better page to go to, so only what cannot be divided at all stays whole.
    /// </summary>
    public Cut? Split(double room, bool force) =>
        room <= 0 || Solid && !force ? null : Finish(Divide(room, false) ?? (force ? Divide(room, true) : null)); // even then, first a place where nothing suffers

    /// <summary>Whether there is nothing left to print, so that no page has to be started for it.</summary>
    public virtual bool Nothing => false;

    /// <summary>Whether what follows can do without it: there is nothing to print, and nobody asked for the room it takes.</summary>
    public bool Idle => Nothing && Least <= 0;

    /// <summary>Takes the shortest possible part off the end, to go along with what follows.</summary>
    /// <param name="lines">How many lines there have to be in it at least.</param>
    public Cut? SplitEnd(int lines = 1) => Solid ? null : Finish(DivideEnd(lines));

    /// <summary>How far from the top the letters of its first line stand, when it begins with a line of text.</summary>
    public virtual double? Baseline => null;

    /// <summary>How many lines of text, rows of a table or pictures there are one under another, counted no further than this.</summary>
    public virtual int Lines(int most) => 0;

    /// <summary>The same with less empty room at its end, so that it is no higher than this. It never gets lower than <see cref="Least"/>.</summary>
    public Box Shorten(double height)
    {
        if (Least >= Height || height >= Height) return this;
        return InPlace(Shortened(Math.Max(height, Least)));
    }

    /// <summary>The same as high as this, when it is a frame and lower. Its end is seen, and next to others it should end where they do.</summary>
    public Box Stretch(double height) => height > Height + 0.001 && Stretched(height) is { } box ? InPlace(box) : this;

    private Box InPlace(Box box)
    {
        (box.Before, box.After, box.KeepWithNext, box.LinesBefore, box.Solid, box.Marks, box.Tag) = (Before, After, KeepWithNext, LinesBefore, Solid, Marks, Tag);
        return box;
    }

    protected virtual Box? Stretched(double height) => null;

    protected virtual double LeastHeight() => Height;

    /// <summary>Only asked for when <see cref="Least"/> is less than the height, and never for less than that.</summary>
    protected virtual Box Shortened(double height) => this;

    protected virtual Cut? Divide(double room, bool force) => null;

    protected virtual Cut? DivideEnd(int lines) => null;

    private Cut? Finish(Cut? cut)
    {
        if (cut is not { } parts) return null;
        (parts.First.Before, parts.First.LinesBefore, parts.First.Marks, parts.First.Solid, parts.First.Tag) = (Before, LinesBefore, Marks, Solid, Tag);
        (parts.Rest.After, parts.Rest.KeepWithNext, parts.Rest.Solid, parts.Rest.Tag) = (After, KeepWithNext, Solid, Tag);
        if (Marks is not null) parts.Rest.Marks = Marks.GoesOn ? Marks : new(Marks.Id, Marks.Width, GoesOn: true, Way: Marks.Way);
        return cut;
    }
}

internal sealed class TextBox : Box
{
    private readonly TextShape _shape;
    private readonly TextShape.Line[] _lines;
    private readonly int _start, _end, _together;
    private readonly double _width;
    private readonly Align _align;
    private double[]? _tops; // of every line of the paragraph, and the end of the last; made when it is first divided

    public TextBox(TextShape shape, TextShape.Line[] lines, double width, Align align, int together)
    {
        (_shape, _lines, _end, _width, _align, _together) = (shape, lines, lines.Length, width, align, together);
        double height = 0;
        foreach (var line in lines) height += line.Height;
        Height = height;
    }

    private TextBox(TextBox whole, int start, int end)
    {
        (_shape, _lines, _start, _end, _width, _align, _together, _tops) = (whole._shape, whole._lines, start, end, whole._width, whole._align, whole._together, whole._tops);
        (Height, Shift) = (_tops![end] - _tops[start], whole.Shift);
    }

    public override void Draw(Painter painter, double x, double y)
    {
        for (var i = _start; i < _end; i++)
        {
            _shape.Draw(painter, _lines[i], _align, x, y, _width);
            y += _lines[i].Height;
        }
    }

    protected override Cut? Divide(double room, bool force)
    {
        var fits = _start;
        for (double used = 0; fits < _end && used + _lines[fits].Height <= room; fits++) used += _lines[fits].Height;
        if (!force) fits = Math.Min(fits, _end - _together);
        return fits - _start < (force ? 1 : _together) || fits == _end ? null : At(fits);
    }

    protected override Cut? DivideEnd(int lines) => Math.Max(lines, _together) is var end && _end - _start >= end + _together ? At(_end - end) : null;

    public override int Lines(int most) => Math.Min(most, _end - _start);

    public override double? Baseline => _start < _end ? _lines[_start].Above : null;

    /// <summary>Finds the notes whose numbers stand in it.</summary>
    public void FindNotes(List<int> found, HashSet<int> known)
    {
        if (!_shape.HasNotes) return;
        for (var i = _start; i < _end; i++) _shape.FindNotes(_lines[i], found, known);
    }

    private Cut At(int line)
    {
        if (_tops is null)
        {
            _tops = new double[_lines.Length + 1];
            for (var i = 0; i < _lines.Length; i++) _tops[i + 1] = _tops[i] + _lines[i].Height;
        }
        return new(new TextBox(this, _start, line), new TextBox(this, line, _end));
    }
}

/// <summary>Boxes one under another.</summary>
internal sealed class ColumnBox : Box
{
    private readonly Parts<Box> _parts;
    private readonly double _gap;
    private readonly double[] _tops; // of every box in the full list, as if it were never divided
    private readonly int _wants; // the most lines any box wants to have before it
    private readonly (int Seen, int Needed) _ends; // from the first place on the full list has nothing to print, from the second on it is idle

    public ColumnBox(Box[] boxes, double gap) : this(new(boxes, 0, boxes.Length), gap, Tops(boxes, gap), Ends(boxes), boxes.Length == 0 ? 0 : boxes.Max(box => box.LinesBefore)) { }

    private ColumnBox(Parts<Box> parts, double gap, double[] tops, (int Seen, int Needed) ends, int wants)
    {
        (_parts, _gap, _tops, _ends, _wants) = (parts, gap, tops, ends, wants);
        var (start, end) = parts.Whole;
        double height = 0;
        if (parts.First is { } first) height += first.Height + (parts.Count > 1 ? Between(first, parts[1]) : 0);
        if (end > start) height += tops[end - 1] + parts.All[end - 1].Height - tops[start];
        if (parts.Last is { } last) height += last.Height + (end > start ? Between(parts.All[end - 1], last) : 0);
        Height = height;
    }

    public override bool Nothing => Id is null && Printing == 0;

    public override double? Baseline => _parts.Count > 0 ? _parts[0].Baseline : null;

    /// <summary>One box alone, such as the variant that was chosen, is what is seen of it.</summary>
    protected override Box? Stretched(double height) => _parts.Count == 1 && _parts[0].Stretch(height) is var box && !ReferenceEquals(box, _parts[0]) ? new ColumnBox([box], _gap) { Shift = Shift } : null;

    /// <summary>Whether the last box wants to stay with whatever comes after this column.</summary>
    public bool EndKeeps => Printing is > 0 and var count && _parts[count - 1].KeepWithNext;

    /// <summary>How many lines from above this column its first box wants to have with it.</summary>
    public int StartWants
    {
        get
        {
            for (var i = 0; i < _parts.Count; i++) if (!_parts[i].Nothing) return _parts[i].LinesBefore;
            return 0;
        }
    }

    public override int Lines(int most)
    {
        var lines = 0;
        for (var i = 0; i < _parts.Count && lines < most; i++) lines += _parts[i].Lines(most - lines);
        return lines;
    }

    /// <summary>How many boxes there are up to the last one that prints something.</summary>
    private int Printing
    {
        get
        {
            var count = Without(_ends.Seen);
            while (count > 0 && _parts[count - 1].Nothing) count--;
            return count;
        }
    }

    /// <summary>How many there are up to the last one that is not idle.</summary>
    private int Needed
    {
        get
        {
            var count = Without(_ends.Needed);
            while (count > 0 && _parts[count - 1].Idle) count--;
            return count;
        }
    }

    /// <summary>How many boxes there are, without those that stand in the full list from this place on.</summary>
    private int Without(int place)
    {
        var (start, end) = _parts.Whole;
        return _parts.Last is null ? _parts.Count - Math.Max(0, end - Math.Max(start, place)) : _parts.Count;
    }

    private static (int Seen, int Needed) Ends(Box[] boxes)
    {
        var needed = boxes.Length;
        while (needed > 0 && boxes[needed - 1].Idle) needed--;
        var seen = needed;
        while (seen > 0 && boxes[seen - 1].Nothing) seen--;
        return (seen, needed);
    }

    private static double[] Tops(Box[] boxes, double gap)
    {
        var tops = new double[boxes.Length];
        for (var i = 1; i < boxes.Length; i++) tops[i] = tops[i - 1] + boxes[i - 1].Height + boxes[i - 1].After + gap + boxes[i].Before;
        return tops;
    }

    private double Between(Box above, Box below) => above.After + _gap + below.Before;

    /// <summary>How far below the top of this column a box starts.</summary>
    private double Top(int index)
    {
        if (index == 0) return 0;
        if (_parts.Last is { } last && index == _parts.Count - 1) return Height - last.Height;
        var start = _parts.Whole.Start;
        return _parts.First is { } first ? first.Height + Between(first, _parts.All[start]) + _tops[start + index - 1] - _tops[start] : _tops[start + index] - _tops[start];
    }

    protected override double LeastHeight() => Needed is > 0 and var count ? Top(count - 1) + _parts[count - 1].Least : 0;

    protected override Box Shortened(double height)
    {
        var count = Needed;
        if (count == 0) return Part(_parts.Before(0));
        double room = height - Top(count - 1);
        return Part(_parts[count - 1] is var last && last.Height <= room ? _parts.Before(count) : _parts.Before(count - 1, last.Shorten(room)));
    }

    public override void Visit(Action<Box> see)
    {
        see(this);
        for (var i = 0; i < _parts.Count; i++) _parts[i].Visit(see);
    }

    public override void Draw(Painter painter, double x, double y)
    {
        for (var i = 0; i < _parts.Count; i++)
        {
            if (i > 0) y += Between(_parts[i - 1], _parts[i]);
            painter.Place(_parts[i], x, y);
            y += _parts[i].Height;
        }
    }

    protected override Cut? Divide(double room, bool force)
    {
        double y = 0;
        for (var i = 0; i < _parts.Count; i++)
        {
            var box = _parts[i];
            if (i > 0) y += Between(_parts[i - 1], box);
            if (y + box.Height <= room)
            {
                y += box.Height;
                continue;
            }
            if (room > y && y + box.Least <= room) // the page ends in the empty room at the end of it
            {
                var shorter = Part(_parts.Before(i, box.Shorten(room - y)));
                return EndBefore(i + 1, shorter) ?? (force ? new(shorter, Part(_parts.After(i + 1))) : null);
            }
            if (box.Split(room - y, force && i == 0) is { } cut)
            {
                // What follows may want more lines with it than would be left on the next page.
                if (Wanted(i + 1) is > 0 and var lines && cut.Rest.Lines(lines) < lines) return (box.SplitEnd(lines) is { } less && less.First.Height <= cut.First.Height ? At(i, less) : EndBefore(i)) ?? (force ? At(i, cut) : null);
                return At(i, cut);
            }
            if (EndBefore(i) is { } before) return before;
            if (!force) return null;
            // Everything here wants to stay together and does not fit on a page, so it cannot have its way.
            if (i > 0 && box.Split(room - y, true) is { } forced) return At(i, forced);
            return i > 0 ? new(Part(_parts.Before(i)), Part(_parts.After(i))) : null;
        }
        return null;
    }

    protected override Cut? DivideEnd(int lines)
    {
        var last = Printing - 1; // empty room alone is no company
        if (last < 0) return null;
        return _parts[last].SplitEnd(lines) is { } cut ? At(last, cut) : EndBefore(last, null, lines - _parts[last].Lines(lines));
    }

    /// <summary>How many lines from above a box have to go to the next page with it, so that every box from there on has as many before it as it wants.</summary>
    private int Wanted(int index)
    {
        var (lines, wanted) = (0, 0);
        for (; index < _parts.Count && lines < _wants; index++)
        {
            if (_parts[index].Nothing) continue;
            wanted = Math.Max(wanted, _parts[index].LinesBefore - lines);
            lines += _parts[index].Lines(_wants - lines);
        }
        return wanted;
    }

    /// <summary>
    /// Ends the page before a box, or further up when what stands there wants to stay with the next one, be there empty room between them or not. Null when all
    /// of it wants that.
    /// </summary>
    /// <param name="index">Which box.</param>
    /// <param name="above">What the page holds when it ends right there, if that is not simply all the boxes above.</param>
    /// <param name="lines">How many lines more have to go with the box.</param>
    private Cut? EndBefore(int index, ColumnBox? above = null, int lines = 0)
    {
        var at = index;
        lines = Math.Max(lines, Wanted(index));
        for (var i = index; i > 0; i--)
        {
            var box = _parts[i - 1];
            if (box.KeepWithNext || lines > 0 && !box.Nothing)
            {
                if (box.SplitEnd(Math.Max(1, lines)) is { } end) return At(i - 1, end);
                at = i - 1;
                lines = Math.Max(lines - box.Lines(Math.Max(0, lines)), box.LinesBefore);
            }
            else if (!box.Nothing) break;
        }
        return at == 0 ? null : new(at == index && above is not null ? above : Part(_parts.Before(at)), Part(_parts.After(at)));
    }

    private Cut At(int index, Cut cut) => new(Part(_parts.Before(index, cut.First)), Part(_parts.After(index + 1, cut.Rest.Idle ? null : cut.Rest)));

    private ColumnBox Part(Parts<Box> parts) => new(parts, _gap, _tops, _ends, _wants) { Shift = Shift };
}

/// <summary>Boxes that run through columns side by side.</summary>
internal sealed class MultiColumnBox : Box
{
    /// <summary>What would be higher than this goes on on the next page anyway, so nobody looks for the best height of it.</summary>
    private const double Highest = 14_400;

    private readonly Look _look;
    private readonly Box? _content; // what is still to be divided; none in a part that is finished
    private readonly Box?[] _columns;

    /// <param name="Count">How many columns.</param>
    /// <param name="Step">How far one starts from the next.</param>
    /// <param name="Gap">The room between them.</param>
    /// <param name="Line">The line between them.</param>
    /// <param name="Effort">Counts the work.</param>
    public sealed record Look(int Count, double Step, double Gap, Line? Line, Effort Effort);

    public MultiColumnBox(Look look, Box content)
    {
        (_look, _content, _columns) = (look, content, [content]);
        Height = content.Height / look.Count;
        if (Height > Highest) return;
        Height = content.Height;
        // As low as possible, and still nothing is left over or stands where it should not.
        double low = 0, high = Height;
        while (look.Count > 1 && high - low > 0.01)
        {
            var middle = (low + high) / 2;
            look.Effort.Add(Effort.Block);
            if (Fill(middle, false) is { Left: null } found) (_columns, Height, high) = (found.Columns, Tallest(found.Columns), Tallest(found.Columns));
            else low = middle;
        }
    }

    private MultiColumnBox(Look look, Box?[] columns) => (_look, _columns, Height) = (look, columns, Tallest(columns));

    private static double Tallest(Box?[] columns) => columns.Max(column => column?.Height ?? 0);

    public override bool Nothing => Id is null && Array.TrueForAll(_columns, column => column is null or { Nothing: true });

    public override void Visit(Action<Box> see)
    {
        see(this);
        foreach (var column in _columns) column?.Visit(see);
    }

    public override int Lines(int most) => _columns[0]?.Lines(most) ?? 0;

    public override void Draw(Painter painter, double x, double y)
    {
        for (var i = 0; i < _columns.Length; i++)
        {
            if (_columns[i] is not { } column) continue;
            if (i > 0 && _look.Line is { } line) painter.Rectangle(x + i * _look.Step - (_look.Gap + line.Width) / 2, y, line.Width, Height, line.Colour);
            painter.Place(column, x + i * _look.Step, y);
        }
    }

    protected override Cut? Divide(double room, bool force) =>
        _content is null || Fill(room, force) is not { } found ? null : new(new MultiColumnBox(_look, found.Columns) { Shift = Shift }, found.Left is null ? new SpaceBox(0) : new MultiColumnBox(_look, found.Left) { Shift = Shift });

    protected override Cut? DivideEnd(int lines) =>
        _content?.SplitEnd(lines) is { } cut ? new(new MultiColumnBox(_look, cut.First) { Shift = Shift }, new MultiColumnBox(_look, cut.Rest) { Shift = Shift }) : null;

    /// <summary>Fills columns of a height one after another. Null when not even the first has anything in it.</summary>
    private (Box?[] Columns, Box? Left)? Fill(double room, bool force)
    {
        var columns = new Box?[_look.Count];
        var rest = _content;
        for (var i = 0; i < columns.Length && rest is not null; i++)
        {
            if (rest.Height <= room) (columns[i], rest) = (rest, null);
            else if (rest.Least <= room) (columns[i], rest) = (rest.Shorten(room), null);
            else if (rest.Split(room, force) is { } cut) (columns[i], rest) = (cut.First, cut.Rest.Idle ? null : cut.Rest);
            else break;
        }
        return columns[0] is null ? null : (columns, rest);
    }
}

/// <summary>Boxes side by side.</summary>
internal sealed class RowBox : Box
{
    private readonly (Box? Box, double X)[] _parts;
    private readonly VerticalAlign _align;

    public RowBox((Box? Box, double X)[] parts, VerticalAlign align)
    {
        (_parts, _align) = (parts, align);
        Height = parts.Length == 0 ? 0 : parts.Max(part => part.Box?.Height ?? 0);
    }

    public override void Visit(Action<Box> see)
    {
        see(this);
        foreach (var (box, _) in _parts) box?.Visit(see);
    }

    public override void Draw(Painter painter, double x, double y)
    {
        foreach (var (box, left) in _parts) if (box is not null) painter.Place(_align == VerticalAlign.Stretch ? box.Stretch(Height) : box, x + left, y + Lower(_align, Height - box.Height));
    }

    public override bool Nothing => Id is null && _parts.All(part => part.Box is null or { Nothing: true });

    public override int Lines(int most) => _parts.Length == 0 ? 0 : _parts.Max(part => part.Box?.Lines(most) ?? 0);

    protected override double LeastHeight() => _parts.Length == 0 ? 0 : _parts.Max(part => part.Box?.Least ?? 0);

    protected override Box Shortened(double height) =>
        new RowBox([.. _parts.Select(part => (part.Box is { } box && box.Height > height ? box.Shorten(height) : part.Box, part.X))], _align) { Shift = Shift };

    /// <summary>Where things stand in the two halves of a row that was divided.</summary>
    public static VerticalAlign Divided(VerticalAlign align) => align == VerticalAlign.Stretch ? align : VerticalAlign.Top;

    public static double Lower(VerticalAlign align, double spare) => align switch { VerticalAlign.Middle => spare / 2, VerticalAlign.Bottom => spare, _ => 0 };

    protected override Cut? Divide(double room, bool force)
    {
        if (!force) return null;
        var first = new (Box?, double)[_parts.Length];
        var rest = new (Box?, double)[_parts.Length];
        var any = false;
        for (var i = 0; i < _parts.Length; i++)
        {
            var (box, x) = _parts[i];
            var (above, below) = Halves(box, room);
            any |= above is not null;
            (first[i], rest[i]) = ((above, x), (below, x));
        }
        return any ? new(new RowBox(first, Divided(_align)) { Shift = Shift }, new RowBox(rest, Divided(_align)) { Shift = Shift }) : null;
    }

    public static (Box? Above, Box? Below) Halves(Box? box, double room) =>
        box is null ? (null, null) : box.Height <= room ? (box, null) : box.Least <= room ? (box.Shorten(room), null) : box.Split(room, true) is { } cut ? (cut.First, cut.Rest) : (null, box);
}

/// <summary>A box inside padding, on a background, with a border.</summary>
internal sealed class FrameBox : Box
{
    private readonly Frame _frame;
    private readonly Box _inside;
    private readonly double _width, _minimum;
    private readonly bool _openTop, _openBottom;

    public FrameBox(Frame frame, Box inside, double width) : this(frame, inside, width, frame.MinHeight, false, false) { }

    private FrameBox(Frame frame, Box inside, double width, double minimum, bool openTop, bool openBottom)
    {
        (_frame, _inside, _width, _minimum, _openTop, _openBottom) = (frame, inside, width, minimum, openTop, openBottom);
        Height = Math.Max(Top + inside.Height + Bottom, minimum);
    }

    public override bool Nothing => Id is null && _frame is { Background: null, Border: null, LeftBar: null } && _inside.Nothing;

    /// <summary>Whether the height that was asked for is more than the content needs.</summary>
    private bool Roomy => _minimum > Top + _inside.Least + Bottom;

    private double Edge => _frame.Border?.Width ?? 0;

    private double Top => _openTop ? 0 : _frame.Padding.Top + Edge;

    private double Bottom => _openBottom ? 0 : _frame.Padding.Bottom + Edge;

    public override void Visit(Action<Box> see)
    {
        see(this);
        _inside.Visit(see);
    }

    public override void Draw(Painter painter, double x, double y)
    {
        painter.Panel(x, y, _width, Height, _frame.CornerRadius, _frame.Background, _frame.Border, _openTop, _openBottom);
        if (_frame.LeftBar is { } bar) painter.Rectangle(x, y, bar.Width, Height, bar.Colour);
        painter.Place(_inside, x + _frame.Padding.Left + Edge + (_frame.LeftBar?.Width ?? 0), y + Top);
    }

    protected override double LeastHeight() => Math.Max(Top + _inside.Least + Bottom, _minimum);

    protected override Box Shortened(double height) => Part(Shorter(height - Top - Bottom), height, _openTop, _openBottom);

    protected override Box Stretched(double height) => Part(_inside, height, _openTop, _openBottom);

    protected override Cut? Divide(double room, bool force)
    {
        if (Roomy && !force) return null; // a page of its own is better than two halves with little in them
        var inside = room - Top;
        if (_inside.Least > inside) return Halves(_inside.Split(inside, force), Roomy ? room : 0, room);
        if (Roomy) return new(Part(Shorter(inside), room, _openTop, true), Part(new SpaceBox(0), _minimum - room, true, _openBottom));
        // Only the padding at the bottom does not fit.
        return Halves(_inside.SplitEnd()) ?? (force ? Halves(_inside.Split(_inside.Least - 0.01, true), 0, room) : null);
    }

    protected override Cut? DivideEnd(int lines) => Roomy ? null : Halves(_inside.SplitEnd(lines));

    public override int Lines(int most) => _inside.Lines(most);

    public override double? Baseline => Top + _inside.Baseline;

    /// <summary>Two frames for two parts of the content. What the first lacks of the height that was asked for goes to the second.</summary>
    private Cut? Halves(Cut? cut, double height = 0, double room = 0)
    {
        if (cut is not { } parts) return null;
        // Columns can hold all of it after all when they may end where they should not. Then there is nothing for a second frame.
        if (parts.Rest.Idle && Part(parts.First, _minimum, _openTop, _openBottom) is var whole && whole.Height <= room) return new(whole, new SpaceBox(0));
        var first = Part(parts.First, height, _openTop, true);
        return new(first, Part(parts.Rest, _minimum - first.Height, true, _openBottom));
    }

    private Box Shorter(double room) => _inside.Height > room ? _inside.Shorten(room) : _inside;

    private FrameBox Part(Box inside, double minimum, bool openTop, bool openBottom) => new(_frame, inside, _width, minimum, openTop, openBottom) { Shift = Shift };
}

internal sealed class PictureBox : Box, IPicture
{
    public double Across => _width;

    private readonly Picture _picture;
    private readonly double _width;

    public PictureBox(Picture picture, double width, double height) => (_picture, _width, Height) = (picture, width, height);

    public override int Lines(int most) => 1;

    public override void Draw(Painter painter, double x, double y) => painter.Picture(_picture, x, y, _width, Height);
}

internal sealed class CodeBox : Box, IPicture
{
    public double Across => _look.Size;

    private readonly QrMatrix _code;
    private readonly QrCode _look;

    public CodeBox(QrMatrix code, QrCode look) => (_code, _look, Height) = (code, look, look.Size);

    public override int Lines(int most) => 1;

    public override void Draw(Painter painter, double x, double y) => painter.Code(_code, x, y, _look.Size, _look.QuietZone, _look.Colour, _look.Background);
}

/// <summary>Something that is no text and has a width of its own.</summary>
internal interface IPicture
{
    double Across { get; }
}

/// <summary>A picture that is new or gone since another version of the document. A bar beside it says so, and one that is gone is crossed out.</summary>
internal sealed class ChangedBox : Box
{
    private readonly Box _picture;
    private readonly Colour _colour;
    private readonly bool _gone;

    public ChangedBox(Box picture, Colour colour, bool gone) => (_picture, _colour, _gone, Height) = (picture, colour, gone, picture.Height);

    public override int Lines(int most) => 1;

    public override void Visit(Action<Box> see)
    {
        see(this);
        _picture.Visit(see);
    }

    public override void Draw(Painter painter, double x, double y)
    {
        painter.Place(_picture, x, y);
        var (left, width) = (x + _picture.Shift, ((IPicture)_picture).Across);
        painter.Rectangle(left - 6, y, 2, Height, _colour);
        if (_gone) painter.Stroke(left, y + Height, left + width, y, new(1.5, _colour));
    }
}

/// <summary>A note at the bottom of a page, or a part of one.</summary>
internal sealed class NoteBox : Box
{
    private readonly Box _inside;
    private readonly bool[] _drawn; // one for all boxes of this note: whether all of it has been printed

    public NoteBox(int number, Box inside, bool[] drawn) => (Number, _inside, _drawn, Height) = (number, inside, drawn, inside.Height);

    /// <summary>Which of the notes of the document it is.</summary>
    public int Number { get; }

    public override void Draw(Painter painter, double x, double y)
    {
        painter.Note(Number, _drawn[0], _inside, x, y);
        // It ends here, so whatever comes later is the same note once more.
        if (!_parted) _drawn[0] = true;
    }

    private bool _parted;

    protected override Cut? Divide(double room, bool force) => _inside.Split(room, force) is { } cut ? new(new NoteBox(Number, cut.First, _drawn) { _parted = true }, new NoteBox(Number, cut.Rest, _drawn)) : null;
}

/// <summary>The notes of a page under a short line.</summary>
internal sealed class NotesBox : Box
{
    /// <summary>What it takes besides the notes: room, the line and room again.</summary>
    public const double Around = 6 + Thick + 4;

    private const double Thick = 0.5;

    private readonly Box _notes;
    private readonly double _line;

    public NotesBox(Box notes, double width) => (_notes, _line, Height) = (notes, Math.Min(width / 3, 144), Around + notes.Height);

    public override void Draw(Painter painter, double x, double y)
    {
        painter.Rectangle(x, y + 6, _line, Thick, Colour.Grey(120));
        painter.Place(_notes, x, y + Around);
    }
}

internal sealed class RuleBox : Box
{
    private readonly Line _line;
    private readonly double _width;

    public RuleBox(Line line, double width) => (_line, _width, Height) = (line, width, line.Width);

    public override void Draw(Painter painter, double x, double y) => painter.Rectangle(x, y, _width, _line.Width, _line.Colour);
}

/// <summary>Empty room. When a page ends in it, the rest of it is gone. When a page ends before it, it stays.</summary>
internal sealed class SpaceBox : Box
{
    public SpaceBox(double height) => Height = height;

    public override bool Nothing => Id is null;

    public override void Draw(Painter painter, double x, double y) { }

    protected override double LeastHeight() => 0;

    protected override Box Shortened(double height) => new SpaceBox(Math.Max(0, height));
}
