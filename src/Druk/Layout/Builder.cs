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
        box.KeepWithNext = block.KeepWithNext || block is Heading;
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
                return Text(Shape(paragraph, paragraph.Content, look.Style, keep: false), width, look.Align, Check(paragraph.FirstLineIndent, nameof(Paragraph.FirstLineIndent), 0, width), paragraph.LinesTogether);
            case Heading heading:
                var level = HeadingLook(heading, around);
                var box = Text(Shape(heading, heading.Content, level.Style, keep: false), width, level.Align, 0, 1);
                if (heading.Bookmark) box.Bookmark = (heading.Level, Plain(heading.Content));
                return box;
            case Column column:
                var inside = around.With(column.Style);
                return new ColumnBox([.. column.Blocks.Where(item => item is not null).Select(item => Build(item, width, inside))], Check(column.Gap, nameof(Column.Gap)));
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
                var matrix = QrMatrix.Make(code.Text, code.Correction) ?? throw new RefusedException(PdfRejection.TooMuchForQrCode, $"{code.Text.Length} characters are too many for one QR code.");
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

    private static TextBox Text(TextShape shape, double width, Align align, double indent, int together)
    {
        var lines = shape.Break(width, indent, align == Align.Justify);
        return new(shape, lines, 0, lines.Count, width, align, together);
    }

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
        var widths = Widths([.. row.Items.Select(item => item.Width)], free, i => Measure(row.Items[i].Content, around));
        var parts = new (Box?, double)[row.Items.Count];
        double x = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = (Build(row.Items[i].Content, widths[i], around), x);
            x += widths[i] + row.Gap;
        }
        return new(parts, row.Align);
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
        var indent = Check(list.Indent, nameof(List.Indent));
        if (list.Start > int.MaxValue - list.Items.Count) throw new RefusedException(PdfRejection.WrongNumber, $"A list that starts with {list.Start} runs out of numbers.");
        var items = new Box[list.Items.Count];
        for (var i = 0; i < items.Length; i++)
        {
            var marker = Build(new Paragraph(list.Marker?.Invoke(list.Start + i) ?? "–"), Math.Max(indent, 1), around with { Align = Align.Left });
            items[i] = new ListItemBox(marker, Build(list.Items[i], width - indent, around), indent);
        }
        return new(items, Check(list.Gap, nameof(List.Gap)));
    }

    private (double Width, double Height) PictureSize(Image image, double room)
    {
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
                return Widest(column.Blocks, around.With(column.Style));
            case List list:
                var items = Widest(list.Items, around);
                return (items.Least + list.Indent, items.Most + list.Indent);
            case Frame frame:
                if (frame.Width is { } fixedWidth) return (fixedWidth, fixedWidth);
                var (least, most) = Measure(frame.Content, around.With(frame.Style));
                return (least + Sideways(frame), most + Sideways(frame));
            case Row row:
                var gaps = row.Gap * Math.Max(0, row.Items.Count - 1);
                (double Least, double Most) sum = (gaps, gaps);
                foreach (var item in row.Items)
                {
                    var part = item.Width.Kind == WidthKind.Points ? (item.Width.Value, item.Width.Value) : Measure(item.Content, around);
                    sum = (sum.Least + part.Item1, sum.Most + part.Item2);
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

    private (double Least, double Most) Widest(IReadOnlyList<Block> blocks, Around around)
    {
        (double Least, double Most) widest = (0, 0);
        foreach (var block in blocks)
        {
            var one = Measure(block, around);
            widest = (Math.Max(widest.Least, one.Least), Math.Max(widest.Most, one.Most));
        }
        return widest;
    }

    /// <summary>
    /// Shares out the width. Fixed parts get what they ask for. Parts that follow their contents get what they would like, or when that is too much, something
    /// between that and the least they can do with. Shares divide the rest.
    /// </summary>
    public static double[] Widths(ReadOnlySpan<Width> wanted, double room, Func<int, (double Least, double Most)> measure)
    {
        var widths = new double[wanted.Length];
        var least = new double[wanted.Length];
        double shares = 0, leasts = 0, mosts = 0, sharesLeast = 0, rest = room;
        for (var i = 0; i < widths.Length; i++)
        {
            switch (wanted[i].Kind)
            {
                case WidthKind.Points:
                    rest -= widths[i] = Check(wanted[i].Value, "A width", 0);
                    break;
                case WidthKind.Share:
                    shares += Check(wanted[i].Value, "A share of the width", 0.001, 1_000_000);
                    break;
                default:
                    (least[i], widths[i]) = measure(i);
                    leasts += least[i];
                    mosts += widths[i];
                    break;
            }
        }
        if (rest < -0.01) throw new RefusedException(PdfRejection.TooLarge, FormattableString.Invariant($"Fixed widths add up to {room - rest:0.#} points, and there is room for {room:0.#}."));
        if (mosts > 0 && shares > 0) // the columns that share the rest must still have room for their longest words
            for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Share) sharesLeast += measure(i).Least;
        var forAuto = Math.Max(rest - sharesLeast, Math.Min(leasts, rest * 0.8));
        for (var i = 0; i < widths.Length; i++)
        {
            if (wanted[i].Kind != WidthKind.Auto || mosts <= 0) continue;
            if (mosts > forAuto) widths[i] = leasts > 0 && leasts >= forAuto ? least[i] * forAuto / leasts : least[i] + (widths[i] - least[i]) * (forAuto - leasts) / (mosts - leasts);
            else if (shares == 0) widths[i] *= forAuto / mosts;
        }
        for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Auto) rest -= widths[i];
        for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Share) widths[i] = Math.Max(0, rest) * wanted[i].Value / shares;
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
