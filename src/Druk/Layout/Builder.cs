using Druk.Codes;
using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>Lays blocks out for the width they have: turns what was asked for into boxes with places and sizes.</summary>
internal sealed class Builder(Document document, Shaper shaper, Effort effort)
{
    private const int Deepest = 64;

    private readonly TextStyle[] _headings = [.. document.Headings];
    private readonly Dictionary<Block, (TextStyle Style, (int, int)? Page, TextShape Shape)> _measured = new(ReferenceEqualityComparer.Instance);
    private int _depth;

    /// <summary>What a block takes from around it.</summary>
    /// <param name="Style">The look of text, complete.</param>
    /// <param name="Align">Where lines stand unless they say otherwise.</param>
    public readonly record struct Around(TextStyle Style, Align Align)
    {
        public Around With(TextStyle? style, Align? align = null) => new(Shaper.Combine(style, Style), align ?? Align);
    }

    public Effort Effort => effort;

    public Box Build(Block? block, double width, Around around)
    {
        effort.Add(Effort.Block);
        if (block is null) return new SpaceBox(0);
        if (++_depth > Deepest) throw new RefusedException(PdfRejection.Misplaced, $"Blocks stand inside blocks over {Deepest} deep.");
        if (!(width > 0) && width > -0.01 && Measure(block, around).Least <= 0) width = 0.01; // nothing to see there, as in a column of empty cells
        if (!(width > 0)) throw new RefusedException(PdfRejection.TooLarge, $"No width is left for a {block.GetType().Name.ToLowerInvariant()}. Margins, padding, gaps or fixed widths take it all.");
        var box = Make(block, width, around);
        box.Before = Check(block.SpaceBefore, nameof(Block.SpaceBefore));
        box.After = Check(block.SpaceAfter, nameof(Block.SpaceAfter));
        box.KeepWithNext = block.KeepWithNext || block is Heading || box is ColumnBox { EndKeeps: true };
        box.Solid = block.KeepTogether || block is Heading;
        box.Id = block.Id;
        _depth--;
        return box;
    }

    private Box Make(Block block, double width, Around around)
    {
        switch (block)
        {
            case Paragraph paragraph:
                var look = around.With(paragraph.Style, paragraph.Align);
                Check(paragraph.LinesTogether, nameof(Paragraph.LinesTogether), 1, 1000);
                return Lines(Shape(paragraph, paragraph.Content, look.Style, keep: false), width, look.Align, Check(paragraph.FirstLineIndent, nameof(Paragraph.FirstLineIndent), 0, width), paragraph.LinesTogether);
            case Heading heading:
                var level = HeadingLook(heading, around);
                var box = Lines(Shape(heading, heading.Content, level.Style, keep: false), width, level.Align, 0, 1);
                if (heading.Bookmark) box.Bookmark = (heading.Level, Plain(heading.Content));
                return box;
            case Column column:
                return Stack(column.Blocks, nameof(Column.Blocks), 0, column.Blocks.Count, width, around.With(column.Style), Check(column.Gap, nameof(Column.Gap)));
            case Row row:
                return MakeRow(row, width, around);
            case Frame frame:
                return MakeFrame(frame, width, around);
            case List list:
                return MakeList(list, width, around);
            case Table table:
                return new TableBuilder(this, table, width, around.With(table.Style)).Build();
            case Image image:
                var (pictureWidth, pictureHeight) = PictureSize(image, width);
                return new PictureBox(image.Picture, pictureWidth, pictureHeight) { Shift = Shift(image.Align ?? around.Align, width - pictureWidth) };
            case QrCode code:
                Check(code.Size, "The size of a QR code", 1, width + 0.01);
                Check(code.QuietZone, nameof(QrCode.QuietZone), 0, 40);
                if (!Enum.IsDefined(code.Correction)) throw new RefusedException(PdfRejection.WrongNumber, $"There is no correction {code.Correction} of QR codes.");
                var text = code.Text ?? "";
                for (var i = 0; i < text.Length; i++)
                    if (char.IsSurrogatePair(text, i)) i++;
                    else if (char.IsSurrogate(text[i])) throw new RefusedException(PdfRejection.MissingCharacter, "The text of a QR code has half of a character in it.");
                var matrix = QrMatrix.Make(text, code.Correction) ?? throw new RefusedException(PdfRejection.TooMuchForQrCode, $"{text.Length} characters are too many for one QR code.");
                effort.Add(matrix.Size * matrix.Size / 8);
                return new CodeBox(matrix, code) { Shift = Shift(code.Align ?? around.Align, width - code.Size) };
            case Rule rule:
                var length = Math.Min(Check(rule.Width ?? width, "The length of a rule"), width);
                Check(rule.Line.Width, "The thickness of a line");
                return new RuleBox(rule.Line, length) { Shift = Shift(rule.Align ?? around.Align, width - length) };
            case Spacer spacer:
                return new SpaceBox(Check(spacer.Height, "The height of a spacer"));
            case PageBreak:
                throw new RefusedException(PdfRejection.Misplaced, "A page break may stand only directly in the body of the document.");
            default:
                throw new RefusedException(PdfRejection.Misplaced, $"Druk does not know {block.GetType().Name}.");
        }
    }

    /// <summary>The glyphs of a block. What was needed to find the width of a column is kept until the block itself is laid out.</summary>
    private TextShape Shape(Block block, IReadOnlyList<Inline> content, TextStyle style, bool keep)
    {
        var known = _measured.TryGetValue(block, out var found) && found.Style == style && found.Page == shaper.Page;
        var shape = known ? found.Shape : shaper.Shape(content, style);
        if (!keep) _measured.Remove(block);
        else if (!known) _measured[block] = (style, shaper.Page, shape);
        return shape;
    }

    /// <summary>Some blocks of a list one under another.</summary>
    public ColumnBox Stack(IReadOnlyList<Block> blocks, string name, int from, int to, double width, Around around, double gap)
    {
        var boxes = new List<Box>(to - from);
        for (var i = from; i < to; i++)
            try
            {
                if (blocks[i] is { } block) boxes.Add(Build(block, width, around));
            }
            catch (RefusedException refused) when (refused.In($"{name}[{i}]")) { }
        return new([.. boxes], gap);
    }

    private static TextBox Lines(TextShape shape, double width, Align align, double indent, int together) => new(shape, shape.Break(width, indent, align == Align.Justify), width, align, together);

    private static double Shift(Align align, double spare) => align switch { Align.Centre => spare / 2, Align.Right => spare, _ => 0 };

    private Around HeadingLook(Heading heading, Around around)
    {
        var look = _headings.Length == 0 ? around : around.With(_headings[Math.Min(heading.Level, _headings.Length) - 1]);
        return look.With(heading.Style, heading.Align);
    }

    private static string Plain(IReadOnlyList<Inline> content) =>
        string.Concat(content.Select(inline => inline switch { Text text => text.Value, Link link => Plain(link.Content), _ => "" })).Replace('\n', ' ').Replace("\u00AD", "").Trim();

    private RowBox MakeRow(Row row, double width, Around around)
    {
        var free = width - Check(row.Gap, nameof(Row.Gap)) * Math.Max(0, row.Items.Count - 1);
        var widths = Widths([.. row.Items.Select(item => item?.Width ?? Width.Auto)], free, i => MeasureItem(row, i, around));
        var parts = new (Box?, double)[row.Items.Count];
        double x = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            try
            {
                parts[i] = (Build(row.Items[i]?.Content, widths[i], around), x);
            }
            catch (RefusedException refused) when (refused.In($"{nameof(Row.Items)}[{i}]")) { }
            x += widths[i] + row.Gap;
        }
        return new(parts, row.Align);
    }

    private (double Least, double Most) MeasureItem(Row row, int index, Around around)
    {
        try
        {
            return Measure(row.Items[index]?.Content, around);
        }
        catch (RefusedException refused) when (refused.In($"{nameof(Row.Items)}[{index}]"))
        {
            throw;
        }
    }

    private FrameBox MakeFrame(Frame frame, double width, Around around)
    {
        var own = Math.Min(Check(frame.Width ?? width, "The width of a frame"), width);
        Check(frame.CornerRadius, nameof(Frame.CornerRadius));
        Check(frame.MinHeight, nameof(Frame.MinHeight));
        var inside = Build(frame.Content, own - Sideways(frame), around.With(frame.Style, frame.Align));
        return new(frame, inside, own) { Shift = Shift(frame.Align ?? around.Align, width - own) };
    }

    private static double Sideways(Frame frame)
    {
        CheckSides(frame.Padding, "The padding of a frame");
        return frame.Padding.Across + 2 * Check(frame.Border?.Width ?? 0, "The border of a frame") + Check(frame.LeftBar?.Width ?? 0, "The bar beside a frame");
    }

    public static void CheckSides(Sides sides, string what)
    {
        Check(sides.Left, what);
        Check(sides.Top, what);
        Check(sides.Right, what);
        Check(sides.Bottom, what);
    }

    private ColumnBox MakeList(List list, double width, Around around)
    {
        around = around.With(list.Style);
        var (marks, indent) = Marks(list, around);
        var items = new Box[marks.Length];
        for (var i = 0; i < items.Length; i++)
            try
            {
                items[i] = new ListItemBox(Build(marks[i], Math.Max(indent, 0.01), around with { Align = Align.Left }), Build(list.Items[i], width - indent, around), indent);
            }
            catch (RefusedException refused) when (refused.In($"{nameof(List.Items)}[{i}]")) { }
        return new(items, Check(list.Gap, nameof(List.Gap)));
    }

    /// <summary>What stands before the items, and how far those stand from the edge: as far as was asked for, or more when a mark needs it.</summary>
    private (Paragraph[] Marks, double Indent) Marks(List list, Around around)
    {
        var indent = Check(list.Indent, nameof(List.Indent));
        if (list.Start > int.MaxValue - list.Items.Count) throw new RefusedException(PdfRejection.WrongNumber, $"A list that starts with {list.Start} runs out of numbers.");
        var marks = new Paragraph[list.Items.Count];
        for (var i = 0; i < marks.Length; i++)
        {
            marks[i] = new(list.Marker?.Invoke(list.Start + i) ?? "–");
            if (Measure(marks[i], around).Most is var wide and > 0) indent = Math.Max(indent, wide + around.Style.Size!.Value * 0.3);
        }
        return (marks, indent);
    }

    private (double Width, double Height) PictureSize(Image image, double room)
    {
        if (image.Picture is null) throw new RefusedException(PdfRejection.Misplaced, "An image has no picture.");
        double wide = image.Picture.Width, high = image.Picture.Height;
        if (image.Width is { } width) Check(width, "The width of a picture", 0.1);
        if (image.Height is { } height) Check(height, "The height of a picture", 0.1);
        var scale = (image.Width, image.Height) switch
        {
            ({ } w, { } h) => Math.Min(w / wide, h / high),
            ({ } w, null) => w / wide,
            (null, { } h) => h / high,
            _ => 0.75, // 96 pixels to an inch
        };
        scale = Math.Min(scale, room / wide);
        return (wide * scale, high * scale);
    }

    /// <summary>The least width a block can do with, and the width it would like best.</summary>
    public (double Least, double Most) Measure(Block? block, Around around)
    {
        effort.Add(Effort.Block);
        if (block is null) return (0, 0);
        if (++_depth > Deepest) throw new RefusedException(PdfRejection.Misplaced, $"Blocks stand inside blocks over {Deepest} deep.");
        var (least, most) = MeasureInside(block, around);
        _depth--;
        return (Check(least, "The width of a block", 0, double.MaxValue), Check(most, "The width of a block", 0, double.MaxValue));
    }

    private (double Least, double Most) MeasureInside(Block block, Around around)
    {
        switch (block)
        {
            case Paragraph paragraph:
                return Shape(paragraph, paragraph.Content, around.With(paragraph.Style).Style, keep: true).Widths(paragraph.FirstLineIndent);
            case Heading heading:
                return Shape(heading, heading.Content, HeadingLook(heading, around).Style, keep: true).Widths(0);
            case Column column:
                return Widest(column.Blocks, nameof(Column.Blocks), around.With(column.Style));
            case List list:
                var inside = around.With(list.Style);
                var items = Widest(list.Items, nameof(List.Items), inside);
                var indent = Marks(list, inside).Indent;
                return (items.Least + indent, items.Most + indent);
            case Frame frame:
                if (frame.Width is { } fixedWidth) return (fixedWidth, fixedWidth);
                var (least, most) = Measure(frame.Content, around.With(frame.Style));
                return (least + Sideways(frame), most + Sideways(frame));
            case Row row:
                var gaps = row.Gap * Math.Max(0, row.Items.Count - 1);
                (double Least, double Most) sum = (gaps, gaps);
                for (var i = 0; i < row.Items.Count; i++)
                {
                    var wide = row.Items[i]?.Width ?? Width.Auto;
                    var part = wide.Of(wide.Kind == WidthKind.Points ? default : MeasureItem(row, i, around));
                    sum = (sum.Least + part.Least, sum.Most + part.Most);
                }
                return sum;
            case Table table:
                return new TableBuilder(this, table, 0, around.With(table.Style)).Measure();
            case Image image:
                var width = PictureSize(image, double.PositiveInfinity).Width;
                return image.Width is null && image.Height is null ? (Math.Min(width, 24), width) : (width, width);
            case QrCode code:
                return (code.Size, code.Size);
            case Rule rule:
                return (rule.Width ?? 0, rule.Width ?? 0);
            default:
                return (0, 0);
        }
    }

    private (double Least, double Most) Widest(IReadOnlyList<Block> blocks, string name, Around around)
    {
        (double Least, double Most) widest = (0, 0);
        for (var i = 0; i < blocks.Count; i++)
            try
            {
                var one = Measure(blocks[i], around);
                widest = (Math.Max(widest.Least, one.Least), Math.Max(widest.Most, one.Most));
            }
            catch (RefusedException refused) when (refused.In($"{name}[{i}]")) { }
        return widest;
    }

    /// <summary>Shares out the room between parts that stand side by side.</summary>
    /// <param name="wanted">What each asked for.</param>
    /// <param name="room">The room for all of them.</param>
    /// <param name="measure">Width of the longest word of a part, and the width with no line broken.</param>
    public static double[] Widths(ReadOnlySpan<Width> wanted, double room, Func<int, (double Least, double Most)> measure)
    {
        var widths = new double[wanted.Length];
        var least = new double[wanted.Length];
        double floors = 0, leasts = 0, mosts = 0, shares = 0, shareFloors = 0, shareLeasts = 0, rest = room;
        for (var i = 0; i < widths.Length; i++)
        {
            var floor = Check(wanted[i].Floor, "The least width");
            switch (wanted[i].Kind)
            {
                case WidthKind.Points:
                    rest -= widths[i] = Check(wanted[i].Value, "A width", 0);
                    break;
                case WidthKind.Share:
                    shares += Check(wanted[i].Value, "A share of the width", 0.001, 1_000_000);
                    shareFloors += floor;
                    break;
                default:
                    (least[i], widths[i]) = wanted[i].Of(measure(i));
                    floors += floor;
                    leasts += least[i];
                    mosts += widths[i];
                    break;
            }
        }
        if (rest - floors - shareFloors < -0.01) throw new RefusedException(PdfRejection.TooLarge, FormattableString.Invariant($"Fixed widths add up to {room - rest + floors + shareFloors:0.#} points, and there is room for {room:0.#}."));
        if (mosts > 0)
        {
            // The parts that share the rest must still have room for their longest words, and they keep their proportions.
            for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Share) shareLeasts = Math.Max(shareLeasts, wanted[i].Of(measure(i)).Least / wanted[i].Value * shares);
            // When not all words fit whatever is done, those of the shares are the ones to be cut: the others are mostly numbers.
            var forAuto = Math.Clamp(Math.Max(rest - shareLeasts, Math.Min(leasts, rest * 0.9)), floors, Math.Max(floors, rest - shareFloors));
            for (var i = 0; i < widths.Length; i++)
            {
                if (wanted[i].Kind != WidthKind.Auto) continue;
                if (leasts > forAuto) widths[i] = wanted[i].Floor + (least[i] - wanted[i].Floor) * (forAuto - floors) / (leasts - floors);
                else if (mosts > forAuto) widths[i] = least[i] + (widths[i] - least[i]) * (forAuto - leasts) / (mosts - leasts);
                else if (shares == 0) widths[i] *= forAuto / mosts;
            }
            for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Auto) rest -= widths[i];
        }
        // A share smaller than it may be takes what it must, and the others divide what is left.
        for (var again = shares > 0; again;)
        {
            again = false;
            for (var i = 0; i < widths.Length; i++)
            {
                if (wanted[i].Kind != WidthKind.Share || widths[i] > 0 || rest * wanted[i].Value / shares >= wanted[i].Floor) continue;
                widths[i] = wanted[i].Floor;
                (rest, shares, again) = (rest - widths[i], shares - wanted[i].Value, true);
            }
        }
        for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Share && widths[i] == 0) widths[i] = Math.Max(0, rest) * wanted[i].Value / shares;
        return widths;
    }
}

/// <summary>An item of a list with its mark, which stays on the page where the item starts.</summary>
internal sealed class ListItemBox : Box
{
    private readonly Box? _marker;
    private readonly Box _content;
    private readonly double _indent;

    public ListItemBox(Box? marker, Box content, double indent)
    {
        (_marker, _content, _indent) = (marker, content, indent);
        Height = Math.Max(marker?.Height ?? 0, content.Height);
        (Before, After, KeepWithNext) = (content.Before, content.After, content.KeepWithNext);
    }

    public override void Draw(Painter painter, double x, double y)
    {
        if (_marker is not null) painter.Place(_marker, x, y);
        painter.Place(_content, x + _indent, y);
    }

    protected override Cut? Divide(double room, bool force)
    {
        if (_marker is null || _marker.Height <= room) return Halves(_content.Split(room, force));
        if (!force) return null;
        var (markAbove, markBelow) = RowBox.Halves(_marker, room);
        var (above, below) = RowBox.Halves(_content, room);
        if (markAbove is null && above is null) return null;
        return new(new ListItemBox(markAbove, above ?? new SpaceBox(0), _indent), new ListItemBox(markBelow, below ?? new SpaceBox(0), _indent));
    }

    protected override Cut? DivideEnd() => Halves(_content.SplitEnd());

    private Cut? Halves(Cut? cut) => cut is { } parts ? new(new ListItemBox(_marker, parts.First, _indent), new ListItemBox(null, parts.Rest, _indent)) : null;
}
