using Druk.Codes;

namespace Druk.Layout;

/// <summary>Two parts of a box that a page ends in the middle of.</summary>
internal readonly record struct Cut(Box First, Box Rest);

/// <summary>Something with its size already known: a block that has been laid out for a certain width.</summary>
internal abstract class Box
{
    public double Height { get; protected init; }

    /// <summary>How far it stands from the left edge of its place.</summary>
    public double Shift { get; init; }

    public double Before { get; set; }

    public double After { get; set; }

    public bool KeepWithNext { get; set; }

    /// <summary>Not to be divided as long as it fits on a page.</summary>
    public bool Solid { get; set; }

    public string? Id { get; set; }

    public (int Level, string Title)? Bookmark { get; set; }

    public abstract void Draw(Painter painter, double x, double y);

    /// <summary>
    /// Divides the box so that the first part is no higher than <paramref name="room"/>. Null means that it has to go to the next page whole. With
    /// <paramref name="force"/> there is no better page to go to, so only what cannot be divided at all stays whole.
    /// </summary>
    public Cut? Split(double room, bool force) =>
        room <= 0 || Solid && !force ? null : Finish(Divide(room, false) ?? (force ? Divide(room, true) : null)); // even then, first a place where nothing suffers

    /// <summary>Whether there is nothing left to print, so that no page has to be started for it.</summary>
    public virtual bool Nothing => false;

    /// <summary>Takes the shortest possible part off the end, to go along with what follows.</summary>
    public Cut? SplitEnd() => Solid ? null : Finish(DivideEnd());

    protected virtual Cut? Divide(double room, bool force) => null;

    protected virtual Cut? DivideEnd() => null;

    private Cut? Finish(Cut? cut)
    {
        if (cut is not { } parts) return null;
        (parts.First.Before, parts.First.Id, parts.First.Bookmark, parts.First.Solid) = (Before, Id, Bookmark, Solid);
        (parts.Rest.After, parts.Rest.KeepWithNext, parts.Rest.Solid) = (After, KeepWithNext, Solid);
        return cut;
    }
}

internal sealed class TextBox : Box
{
    private readonly TextShape _shape;
    private readonly List<TextShape.Line> _lines;
    private readonly int _start, _end, _together;
    private readonly double _width;
    private readonly Align _align;
    private double[]? _tops; // of every line of the paragraph, and the end of the last; made when it is first divided

    public TextBox(TextShape shape, List<TextShape.Line> lines, double width, Align align, int together)
    {
        (_shape, _lines, _end, _width, _align, _together) = (shape, lines, lines.Count, width, align, together);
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

    protected override Cut? DivideEnd() => _end - _start >= 2 * _together ? At(_end - _together) : null;

    private Cut At(int line)
    {
        if (_tops is null)
        {
            _tops = new double[_lines.Count + 1];
            for (var i = 0; i < _lines.Count; i++) _tops[i + 1] = _tops[i] + _lines[i].Height;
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

    public ColumnBox(Box[] boxes, double gap) : this(new(boxes, 0, boxes.Length), gap, Tops(boxes, gap)) { }

    private ColumnBox(Parts<Box> parts, double gap, double[] tops)
    {
        (_parts, _gap, _tops) = (parts, gap, tops);
        var (start, end) = parts.Whole;
        double height = 0;
        if (parts.First is { } first) height += first.Height + (parts.Count > 1 ? Between(first, parts[1]) : 0);
        if (end > start) height += tops[end - 1] + parts.All[end - 1].Height - tops[start];
        if (parts.Last is { } last) height += last.Height + (end > start ? Between(parts.All[end - 1], last) : 0);
        Height = height;
    }

    public override bool Nothing
    {
        get
        {
            for (var i = 0; i < _parts.Count; i++) if (!_parts[i].Nothing) return false;
            return Id is null;
        }
    }

    /// <summary>Whether the last box wants to stay with whatever comes after this column.</summary>
    public bool EndKeeps => _parts.Count > 0 && _parts[_parts.Count - 1].KeepWithNext;

    private static double[] Tops(Box[] boxes, double gap)
    {
        var tops = new double[boxes.Length];
        for (var i = 1; i < boxes.Length; i++) tops[i] = tops[i - 1] + boxes[i - 1].Height + boxes[i - 1].After + gap + boxes[i].Before;
        return tops;
    }

    private double Between(Box above, Box below) => above.After + _gap + below.Before;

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
            if (box.Split(room - y, force && i == 0) is { } cut) return At(i, cut);
            var at = i;
            while (at > 0 && _parts[at - 1].KeepWithNext)
            {
                if (_parts[at - 1].SplitEnd() is { } end) return At(at - 1, end);
                at--;
            }
            if (at > 0) return new(Part(_parts.Before(at)), Part(_parts.After(at)));
            if (!force) return null;
            // Everything here wants to stay together and does not fit on a page, so it cannot have its way.
            if (i > 0 && box.Split(room - y, true) is { } forced) return At(i, forced);
            return i > 0 ? new(Part(_parts.Before(i)), Part(_parts.After(i))) : null;
        }
        return null;
    }

    protected override Cut? DivideEnd()
    {
        var at = _parts.Count - 1;
        if (at < 0) return null;
        if (_parts[at].SplitEnd() is { } cut) return At(at, cut);
        for (; at > 0 && _parts[at - 1].KeepWithNext; at--) if (_parts[at - 1].SplitEnd() is { } end) return At(at - 1, end);
        return at > 0 ? new(Part(_parts.Before(at)), Part(_parts.After(at))) : null;
    }

    private Cut At(int index, Cut cut) => new(Part(_parts.Before(index, cut.First)), Part(_parts.After(index + 1, cut.Rest)));

    private ColumnBox Part(Parts<Box> parts) => new(parts, _gap, _tops) { Shift = Shift };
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

    public override void Draw(Painter painter, double x, double y)
    {
        foreach (var (box, left) in _parts) if (box is not null) painter.Place(box, x + left, y + Lower(_align, Height - box.Height));
    }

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
        return any ? new(new RowBox(first, VerticalAlign.Top) { Shift = Shift }, new RowBox(rest, VerticalAlign.Top) { Shift = Shift }) : null;
    }

    public static (Box? Above, Box? Below) Halves(Box? box, double room) =>
        box is null ? (null, null) : box.Height <= room ? (box, null) : box.Split(room, true) is { } cut ? (cut.First, cut.Rest) : (null, box);
}

/// <summary>A box inside padding, on a background, with a border.</summary>
internal sealed class FrameBox : Box
{
    private readonly Frame _frame;
    private readonly Box _inside;
    private readonly double _width;
    private readonly bool _openTop, _openBottom;

    public FrameBox(Frame frame, Box inside, double width, bool openTop = false, bool openBottom = false)
    {
        (_frame, _inside, _width, _openTop, _openBottom) = (frame, inside, width, openTop, openBottom);
        Height = Top + inside.Height + Bottom;
        if (!openTop && !openBottom) Height = Math.Max(Height, frame.MinHeight);
    }

    private double Edge => _frame.Border?.Width ?? 0;

    private double Top => _openTop ? 0 : _frame.Padding.Top + Edge;

    private double Bottom => _openBottom ? 0 : _frame.Padding.Bottom + Edge;

    public override void Draw(Painter painter, double x, double y)
    {
        painter.Panel(x, y, _width, Height, _frame.CornerRadius, _frame.Background, _frame.Border, _openTop, _openBottom);
        if (_frame.LeftBar is { } bar) painter.Rectangle(x, y, bar.Width, Height, bar.Colour);
        painter.Place(_inside, x + _frame.Padding.Left + Edge + (_frame.LeftBar?.Width ?? 0), y + Top);
    }

    protected override Cut? Divide(double room, bool force)
    {
        room -= Top;
        if (_inside.Height > room) return Halves(_inside.Split(room, force));
        // Only the padding at the bottom, or the height that was asked for, does not fit.
        var cut = _frame.MinHeight < Height ? Halves(_inside.SplitEnd()) : null;
        return cut ?? (force ? Halves(_inside.Split(_inside.Height - 0.01, true)) : null);
    }

    protected override Cut? DivideEnd() => Halves(_inside.SplitEnd());

    private Cut? Halves(Cut? cut) => cut is not { } parts ? null
        : new(new FrameBox(_frame, parts.First, _width, _openTop, true) { Shift = Shift }, new FrameBox(_frame, parts.Rest, _width, true, _openBottom) { Shift = Shift });
}

internal sealed class PictureBox : Box
{
    private readonly Picture _picture;
    private readonly double _width;

    public PictureBox(Picture picture, double width, double height) => (_picture, _width, Height) = (picture, width, height);

    public override void Draw(Painter painter, double x, double y) => painter.Picture(_picture, x, y, _width, Height);
}

internal sealed class CodeBox : Box
{
    private readonly QrMatrix _code;
    private readonly QrCode _look;

    public CodeBox(QrMatrix code, QrCode look) => (_code, _look, Height) = (code, look, look.Size);

    public override void Draw(Painter painter, double x, double y) => painter.Code(_code, x, y, _look.Size, _look.QuietZone, _look.Colour, _look.Background);
}

internal sealed class RuleBox : Box
{
    private readonly Line _line;
    private readonly double _width;

    public RuleBox(Line line, double width) => (_line, _width, Height) = (line, width, line.Width);

    public override void Draw(Painter painter, double x, double y) => painter.Rectangle(x, y, _width, _line.Width, _line.Colour);
}

/// <summary>Empty room. When a page ends in it, the rest of it is gone.</summary>
internal sealed class SpaceBox : Box
{
    public SpaceBox(double height) => Height = height;

    public override bool Nothing => Id is null;

    public override void Draw(Painter painter, double x, double y) { }

    protected override Cut? Divide(double room, bool force) => new(new SpaceBox(room), new SpaceBox(0));
}
