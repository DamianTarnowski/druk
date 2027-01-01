using Druk.Codes;
using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>Lays blocks out for the width they have: turns what was asked for into boxes with places and sizes.</summary>
internal sealed partial class Builder(Document document, Shaper shaper, Effort effort)
{
    public const int Deepest = 64;

    private readonly TextStyle[] _headings = [.. document.Headings];
    private readonly Dictionary<Block, (TextStyle Style, OnPage? Page, string? Number, TextShape Shape)> _measured = new(ReferenceEqualityComparer.Instance);
    private readonly List<TextShape.Line> _lines = []; // of one text after another

    /// <summary>Where a text was cut off after its <see cref="Paragraph.MaxLines"/>.</summary>
    public List<string> Shortened { get; } = [];
    private readonly Stack<int> _above = []; // levels of the headings that the next one may stand under
    private int _depth;

    /// <summary>What a block takes from around it.</summary>
    /// <param name="Style">The look of text, complete.</param>
    /// <param name="Align">Where lines stand unless they say otherwise.</param>
    public readonly record struct Around(TextStyle Style, Align Align)
    {
        public Around With(TextStyle? style, Align? align = null) => new(Shaper.Combine(style, Style), align ?? Align);
    }

    public Effort Effort => effort;

    /// <summary>Where the block is that is being laid out.</summary>
    public Way Way => shaper.Way;

    /// <summary>
    /// The mistakes found so far. A block with one is left out and the work goes on, so that whoever wrote the document hears of all of them at once. Null when the
    /// first mistake is to end it.
    /// </summary>
    public List<RefusedException>? Mistakes { get; set; }

    /// <summary>What went wrong while blocks were only measured. It goes wrong again when they are laid out, where it counts; this is for when it does not.</summary>
    public RefusedException? Doubt { get; private set; }

    /// <summary>Whether the work goes on after a mistake: there are not too many yet, and it is not the work itself that is too much.</summary>
    private bool GoesOn(RefusedException refused)
    {
        const int Most = 20;
        refused.In(Way.ToString());
        return Mistakes?.Count < Most && refused.Reason != DocumentRejection.TooMuchWork;
    }

    /// <summary>The element of the structure that blocks laid out now belong to, or nothing when they are not to be read.</summary>
    public Tag? Parent { get; set; }

    /// <summary>Whether every block has to know how wide its place is, because a line is drawn around it.</summary>
    public bool ShowBlocks { get; init; }

    /// <summary>How many headings of the body have been laid out, or less than 0 in headers and footers, where they do not count.</summary>
    public int Headings { get; set; } = -1;

    /// <summary>Gets ready to lay the same document out once more.</summary>
    public void Restart()
    {
        _measured.Clear();
        _above.Clear();
        _notes.Clear();
        _drawn.Clear();
    }

    /// <summary>What a heading is called when the list of contents points to it. No block can have such an Id.</summary>
    public static string NameOf(int heading) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"\0{heading}");

    /// <summary>What a note is called when its number points to it.</summary>
    public static string NameOfNote(int note) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"\0n{note}");

    /// <summary>How wide the page is on which blocks are laid out now, because that is how wide their notes are.</summary>
    public double NoteWidth { get; set; }

    private readonly Dictionary<(int, double), NoteBox> _notes = [];
    private readonly Dictionary<int, bool[]> _drawn = []; // of every note
    private bool _inColumns;

    /// <summary>A note as it stands at the bottom of a page.</summary>
    public NoteBox Note(int number, double width)
    {
        if (_notes.TryGetValue((number, width), out var known)) return known;
        var (note, mark, change) = shaper.Chapters.Note(number);
        var style = Shaper.Marked(change, Shaper.Combine(document.NoteStyle, Shaper.Combine((document.Style ?? new()) with { Font = document.Style?.Font ?? document.Font }, Press.Plain)));
        TextShape shape;
        shaper.InNote = true;
        try
        {
            shape = shaper.Shape([new Text(mark, Shaper.Raised(style)), "\u00A0", .. note.Content], style);
        }
        finally
        {
            shaper.InNote = false;
        }
        if (!_drawn.TryGetValue(number, out var drawn)) _drawn[number] = drawn = [false];
        return _notes[(number, width)] = new(number, Lines(shape, width, Align.Left, 0, 2, null), drawn) { Marks = new(null, width, Note: number) };
    }

    /// <summary>A new element inside the present one.</summary>
    public Tag? Under(string kind, string about = "", bool takesText = false) => Parent is null ? null : new(kind, Parent, about) { TakesText = takesText };

    /// <summary>Lets go of what was measured and never laid out.</summary>
    public void Forget() => _measured.Clear();

    public Box Build(Block? block, double width, Around around)
    {
        effort.Add(Effort.Block);
        if (block is null) return new SpaceBox(0);
        if (_depth >= Deepest) throw new RefusedException(DocumentRejection.Misplaced, $"Blocks stand inside blocks over {Deepest} deep.");
        _depth++;
        if (!(width > 0) && width > -0.01 && Measure(block, around).Least <= 0) width = 0.01; // nothing to see there, as in a column of empty cells
        if (!(width > 0)) throw new RefusedException(DocumentRejection.TooLarge, $"No width is left for a {block.GetType().Name.ToLowerInvariant()}. Margins, padding, gaps or fixed widths take it all.");
        Box box;
        var (length, depth, parent) = (Way.Length, _depth, Parent);
        try
        {
            box = Make(block, width, around);
            if (box is IPicture && around.Style.Change is { } change) box = shaper.Changed(box, change.Kind, around.Style);
            (box.Before, box.After) = CheckedRoom(document, block);
        }
        catch (RefusedException refused) when (GoesOn(refused))
        {
            Mistakes!.Add(refused);
            Way.Back(length);
            (_depth, Parent) = (depth - 1, parent);
            return new SpaceBox(0);
        }
        box.KeepWithNext = block.KeepWithNext || block is Heading || box is ColumnBox { EndKeeps: true };
        Check(block.LinesBefore, nameof(Block.LinesBefore), 0, 1000);
        box.LinesBefore = Math.Max(block.LinesBefore, box is ColumnBox start ? start.StartWants : 0);
        box.Solid = block.KeepTogether || block is Heading;
        if (block.Id is not null || ShowBlocks) box.Marks = (box.Marks ?? new(null, width)) with { Id = block.Id, Way = ShowBlocks ? Way.ToString() : null };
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
                Check(paragraph.MaxLines ?? 1, nameof(Paragraph.MaxLines), 1, int.MaxValue);
                return Lines(Shape(paragraph, paragraph.Content, look.Style, keep: false), width, look.Align, Check(paragraph.FirstLineIndent, nameof(Paragraph.FirstLineIndent), 0, width), paragraph.LinesTogether, Parent is { TakesText: true } ? Parent : Under("P"), paragraph.MaxLines);
            case Heading heading:
                var level = HeadingLook(heading, around);
                if (Headings >= 0) Headings++;
                var number = shaper.Chapters.Number(Headings);
                var shape = Shape(heading, Numbered(heading, number, level.Style), level.Style, keep: false, number);
                var box = Lines(shape, width, level.Align, 0, 1, shape.HasInk ? UnderHeadings(heading.Level) : Under("P")); // nobody hears an empty heading, so the ones under it may not count on it
                box.Marks = new(null, width, heading.Bookmark && level.Style.Change?.Kind != ChangeKind.Deleted ? (heading.Level, shaper.Chapters.Title(heading, number)) : null, Math.Max(0, Headings));
                return box;
            case Contents contents:
                return MakeContents(contents, width, around);
            case FirstThatFits choice:
                return Choose(choice, width, around);
            case Column column:
                return Stack(column.Blocks, nameof(Column.Blocks), 0, column.Blocks.Count, width, around.With(column.Style), Check(column.Gap, nameof(Column.Gap)));
            case Row row:
                return MakeRow(row, width, around);
            case MultiColumn columns:
                return MakeColumns(columns, width, around);
            case Frame frame:
                return MakeFrame(frame, width, around);
            case List list:
                return MakeList(list, width, around);
            case Table table:
                return new TableBuilder(this, table, width, around.With(table.Style)).Build();
            case Image image:
                var (pictureWidth, pictureHeight) = PictureSize(image, width);
                return new PictureBox(image.Picture, pictureWidth, pictureHeight) { Shift = Shift(image.Align ?? around.Align, width - pictureWidth), Tag = Figure(image.Description) };
            case QrCode code:
                Check(code.Size, "The size of a QR code", 1, width + 0.01);
                Check(code.QuietZone, nameof(QrCode.QuietZone), 0, 40);
                if (!Enum.IsDefined(code.Correction)) throw new RefusedException(DocumentRejection.WrongNumber, $"There is no correction {code.Correction} of QR codes.");
                var text = code.Text ?? "";
                for (var i = 0; i < text.Length; i++)
                    if (char.IsSurrogatePair(text, i)) i++;
                    else if (char.IsSurrogate(text[i])) throw new RefusedException(DocumentRejection.MissingCharacter, "The text of a QR code has half of a character in it.");
                var matrix = QrMatrix.Make(text, code.Correction) ?? throw new RefusedException(DocumentRejection.TooMuchForQrCode, $"{text.Length} characters are too many for one QR code.");
                effort.Add(matrix.Size * matrix.Size / 8);
                return new CodeBox(matrix, code) { Shift = Shift(code.Align ?? around.Align, width - code.Size), Tag = Figure(code.Description ?? text) };
            case Drawing drawing:
                return MakeDrawing(drawing, width, around);
            case Canvas canvas:
                return MakeDrawing(Sketch(canvas, width, around), width, around);
            case Barcode barcode:
                return MakeBarcode(barcode, width, around);
            case Rule rule:
                var length = Math.Min(Check(rule.Width ?? width, "The length of a rule"), width);
                Check(rule.Line.Width, "The thickness of a line");
                return new RuleBox(rule.Line, length) { Shift = Shift(rule.Align ?? around.Align, width - length) };
            case Spacer spacer:
                return new SpaceBox(Check(spacer.Height, "The height of a spacer"));
            case PageBreak:
                throw new RefusedException(DocumentRejection.Misplaced, "A page break may stand only directly in the body of the document.");
            default:
                throw new RefusedException(DocumentRejection.Misplaced, $"Druk does not know {block.GetType().Name}.");
        }
    }

    /// <summary>The glyphs of a block. What was needed to find the width of a column is kept until the block itself is laid out.</summary>
    private TextShape Shape(Block block, IReadOnlyList<Inline> content, TextStyle style, bool keep, string? number = null)
    {
        var known = _measured.TryGetValue(block, out var found) && found.Style == style && found.Page == shaper.Page && found.Number == number;
        var shape = known ? found.Shape : shaper.Shape(content, style, block is Paragraph { MaxLines: not null });
        if (!keep)
        {
            _measured.Remove(block);
            if (shape.HasNotes) LayNotes(shape); // now, because here it is known where a mistake in them is
        }
        else if (!known) _measured[block] = (style, shaper.Page, number, shape);
        return shape;
    }

    private void LayNotes(TextShape shape)
    {
        var notes = new List<int>();
        foreach (ref readonly var run in shape.Runs) if (run.Lead is { Note: > 0 and var note }) notes.Add(note);
        foreach (var note in notes) Note(note, NoteWidth);
    }

    /// <summary>Some blocks of a list one under another.</summary>
    public ColumnBox Stack(IReadOnlyList<Block> blocks, string name, int from, int to, double width, Around around, double gap)
    {
        var boxes = new List<Box>(to - from);
        var length = Way.Length;
        for (var i = from; i < to; i++)
        {
            if (blocks[i] is not { } block) continue;
            Way.Enter(name, i);
            boxes.Add(Build(block, width, around));
            Way.Back(length);
        }
        return new([.. boxes], gap);
    }

    private TextBox Lines(TextShape shape, double width, Align align, double indent, int together, Tag? tag, int? most = null)
    {
        shape.Break(width, indent, align == Align.Justify, _lines);
        if (_lines.Count > most)
        {
            shape.Limit(_lines, most.Value, width);
            Shortened.Add(Way.ToString());
        }
        return new(shape, [.. _lines], width, align, together) { Tag = tag };
    }

    private static double Shift(Align align, double spare) => align switch { Align.Centre => spare / 2, Align.Right => spare, _ => 0 };

    /// <summary>The room above and below a block, its own or that of all the headings of its level.</summary>
    public static (double Before, double After) Room(Document document, Block block)
    {
        var (before, after) = (block.SpaceBefore, block.SpaceAfter);
        if (block is not Heading { Level: >= 1 and var level } || document.HeadingSpaces is not { Count: > 0 and var count } spaces || spaces[Math.Min(level, count) - 1] is not { } space) return (before, after);
        return (before != 0 ? before : space.Before, after != 0 ? after : space.After);
    }

    public static (double Before, double After) CheckedRoom(Document document, Block block)
    {
        var (before, after) = Room(document, block);
        return (Check(before, nameof(Block.SpaceBefore)), Check(after, nameof(Block.SpaceAfter)));
    }

    public Around HeadingLook(Heading heading, Around around)
    {
        var look = _headings.Length == 0 ? around : around.With(_headings[Math.Min(heading.Level, _headings.Length) - 1]);
        return look.With(heading.Style, heading.Align);
    }

    /// <summary>What a heading says, with its number in front. One space that does not break is between them, wider than others.</summary>
    public static IReadOnlyList<Inline> Numbered(Heading heading, string? number, TextStyle style) =>
        string.IsNullOrEmpty(number) ? heading.Content : [new Text(number), new Text("\u00A0", new() { LetterSpacing = style.LetterSpacing + style.Size * 0.25 }), .. heading.Content];

    /// <summary>
    /// The element of a heading. Levels in it never leave one out, because people jump from one to the next: a heading counts as one below the nearest more
    /// important one before it, as in the bookmarks.
    /// </summary>
    private Tag? UnderHeadings(int level)
    {
        if (Parent is null) return null;
        while (_above.Count > 0 && _above.Peek() >= level) _above.Pop();
        _above.Push(level);
        return Under("H" + (char)('0' + _above.Count));
    }

    /// <summary>The element of a picture, or none when it is there only to look nice.</summary>
    private Tag? Figure(string? description)
    {
        if (Parent is null) return null;
        CheckDescription(description);
        return string.IsNullOrWhiteSpace(description) ? Tag.Decoration : Under("Figure", $" /Alt {Pdf.PdfFile.TextString(description)}");
    }

    public static void CheckDescription(string? description)
    {
        if (description is null)
            throw new RefusedException(DocumentRejection.NotAccessible, $"A picture has no {nameof(Image.Description)}, so somebody who cannot see it would not know what it shows. Set it, or make it empty when the picture says nothing.");
    }

    /// <summary>The words of a piece of text. Links that stand too deep in one another say nothing, and are refused when they are laid out.</summary>
    /// <param name="content">The text.</param>
    /// <param name="number">What a reference to a heading or a point says. Without it, such a reference says nothing.</param>
    public static string Plain(IReadOnlyList<Inline> content, Func<NumberOf, string?>? number = null)
    {
        return Words(content, 0).Replace('\n', ' ').Replace("\u00AD", "").Trim();

        // What is marked as gone says nothing, and a link that is gone takes all in it along.
        string Words(IReadOnlyList<Inline> content, int depth) => depth > Shaper.Deepest ? "" : string.Concat(content.Select(inline => inline switch
        {
            _ when ChangeOf(inline)?.Kind == ChangeKind.Deleted => "",
            Link link => Words(link.Content, depth + 1),
            Text text => text.Value,
            Blank blank => blank.Shown,
            NumberOf asked => number?.Invoke(asked),
            InlineDrawing shown => shown.Drawing?.Description,
            InlineImage shown => shown.Description,
            _ => "",
        }));
    }

    private static TextChange? ChangeOf(Inline? inline) => inline switch
    {
        Text text => text.Style?.Change,
        Link link => link.Style?.Change,
        Blank blank => blank.Style?.Change,
        NumberOf number => number.Style?.Change,
        InlineDrawing drawing => drawing.Change,
        InlineImage image => image.Change,
        _ => null,
    };

    public static void CheckVariants(FirstThatFits choice)
    {
        Check(choice.MaxHeight ?? 1, nameof(FirstThatFits.MaxHeight));
        if (choice.Variants.Count == 0 || choice.Variants.Contains(null!)) throw new RefusedException(DocumentRejection.Misplaced, "There is nothing to choose the first that fits from.");
    }

    /// <summary>Lays out one variant after another until one fits. The last one stays, whether it does or not.</summary>
    private ColumnBox Choose(FirstThatFits choice, double width, Around around)
    {
        CheckVariants(choice);
        var (length, headings, shortened) = (Way.Length, Headings, Shortened.Count);
        Headings = -1; // nobody knows beforehand which of them will be printed, so a list of contents cannot count on them
        for (var i = 0; ; i++)
        {
            var last = i == choice.Variants.Count - 1;
            Way.Enter(nameof(FirstThatFits.Variants), i);
            if (last || Measure(choice.Variants[i], around).Least <= width + 0.01)
            {
                var elements = Parent?.Kids.Count ?? 0;
                var box = Build(choice.Variants[i], width, around);
                if (last || choice.MaxHeight is not { } most || box.Height <= most + 0.01)
                {
                    Headings = headings;
                    Way.Back(length);
                    return new([box], 0);
                }
                Parent?.Forget(elements);
                Shortened.RemoveRange(shortened, Shortened.Count - shortened);
            }
            Way.Back(length);
        }
    }

    private ColumnBox MakeContents(Contents contents, double width, Around around)
    {
        var entries = Entries(contents);
        var boxes = new Box[entries.Length];
        var outside = Parent;
        var whole = entries.Length == 0 ? null : Under("TOC");
        for (var i = 0; i < boxes.Length; i++)
        {
            Parent = whole;
            Parent = Under("TOCI");
            Parent = Under("Reference", takesText: true);
            boxes[i] = Build(entries[i], width, around with { Align = Align.Left });
        }
        Parent = outside;
        return new(boxes, Check(contents.Gap, nameof(Contents.Gap)));
    }

    /// <summary>The headings that a list of contents shows, and the level of the most important one in the document.</summary>
    public (int First, List<(int Number, int Level, string Text)> Headings) Listed(Contents contents)
    {
        Check(contents.Levels, nameof(Contents.Levels), 1, 1000);
        Check(contents.Indent, nameof(Contents.Indent));
        var all = shaper.Chapters.Listed;
        var first = all.Count == 0 ? 1 : all.Min(heading => heading.Level);
        return (first, all.FindAll(heading => heading.Level - first < contents.Levels));
    }

    /// <summary>The lines of a list of contents.</summary>
    private Frame[] Entries(Contents contents)
    {
        var (first, headings) = Listed(contents);
        return [.. headings.Select(heading => new Frame(
            new Paragraph(new Link("#" + NameOf(heading.Number), heading.Text, new Leader(contents.Leader), new PageOf(NameOf(heading.Number))))
            {
                Style = contents.Styles.Count == 0 ? null : contents.Styles[Math.Min(heading.Level - first, contents.Styles.Count - 1)],
            }) { Padding = new(contents.Indent * (heading.Level - first), 0, 0, 0), SpaceBefore = LevelGap(contents, heading.Level - first) })];
    }

    /// <summary>The room above a line of a list of contents.</summary>
    public static double LevelGap(Contents contents, int level) => level < contents.LevelGaps.Count ? Check(contents.LevelGaps[level], nameof(Contents.LevelGaps)) : 0;

    public static int CheckCount(MultiColumn columns)
    {
        Check(columns.ColumnGap, nameof(MultiColumn.ColumnGap));
        Check(columns.Line?.Width ?? 0, "The thickness of a line");
        return (int)Check(columns.Count, nameof(MultiColumn.Count), 1, 20);
    }

    private MultiColumnBox MakeColumns(MultiColumn columns, double width, Around around)
    {
        // Every column would try many heights for the columns in it, and they would for theirs.
        if (_inColumns) throw new RefusedException(DocumentRejection.Misplaced, "Columns stand in other columns.");
        var step = (width + columns.ColumnGap) / CheckCount(columns);
        if (step - columns.ColumnGap <= 0) throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"{columns.Count} columns and the room between them do not fit in {width:0.##} points."));
        _inColumns = true;
        try
        {
            return new(new(columns.Count, step, columns.ColumnGap, columns.Line, effort), Stack(columns.Blocks, nameof(MultiColumn.Blocks), 0, columns.Blocks.Count, step - columns.ColumnGap, around.With(columns.Style), Check(columns.Gap, nameof(MultiColumn.Gap))));
        }
        finally
        {
            _inColumns = false;
        }
    }

    private RowBox MakeRow(Row row, double width, Around around)
    {
        var widths = RowWidths(row, width, around);
        var parts = new (Box?, double)[row.Items.Count];
        double x = 0;
        var length = Way.Length;
        for (var i = 0; i < parts.Length; i++)
        {
            Way.Enter(nameof(Row.Items), i);
            parts[i] = (Build(row.Items[i]?.Content, widths[i], around), x);
            Way.Back(length);
            x += widths[i] + row.Gap;
        }
        return new(parts, row.Align);
    }

    /// <summary>The widths of the parts of a row, without the room between them.</summary>
    public double[] RowWidths(Row row, double width, Around around)
    {
        var free = width - Check(row.Gap, nameof(Row.Gap)) * Math.Max(0, row.Items.Count - 1);
        return Widths([.. row.Items.Select(item => item?.Width ?? Width.Auto)], free, i => MeasureItem(row, i, around));
    }

    private Need MeasureItem(Row row, int index, Around around)
    {
        var length = Way.Length;
        Way.Enter(nameof(Row.Items), index);
        var need = Measure(row.Items[index]?.Content, around);
        Way.Back(length);
        return need;
    }

    private FrameBox MakeFrame(Frame frame, double width, Around around)
    {
        var own = Math.Min(Check(frame.Width ?? width, "The width of a frame"), width);
        Check(frame.CornerRadius, nameof(Frame.CornerRadius));
        Check(frame.MinHeight, nameof(Frame.MinHeight));
        var inside = Build(frame.Content, own - Sideways(frame), around.With(frame.Style, frame.Align));
        return new(frame, inside, own) { Shift = Shift(frame.Align ?? around.Align, width - own) };
    }

    public static double Sideways(Frame frame)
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
        var outside = Parent;
        var length = Way.Length;
        var whole = marks.Length == 0 ? null : Under("L", $" /A <</O /List /ListNumbering /{Numbering(marks)}>>");
        for (var i = 0; i < items.Length; i++)
        {
            Way.Enter(nameof(List.Items), i);
            Parent = whole;
            var item = Parent = Under("LI");
            Parent = Under("Lbl", takesText: true);
            var mark = Build(marks[i], Math.Max(indent, 0.01), around with { Align = Align.Left });
            Parent = item;
            Parent = Under("LBody", takesText: list.Items[i] is Paragraph);
            items[i] = new ListItemBox(mark, Build(list.Items[i], width - indent, around), indent);
            Way.Back(length);
        }
        Parent = outside;
        return new(items, Check(list.Gap, nameof(List.Gap)));
    }

    /// <summary>What the marks count with, as the standard calls it, judged by the first of them.</summary>
    private static string Numbering(Paragraph[] marks)
    {
        var (first, second) = (Core(0), Core(1));
        return first switch
        {
            "" => Plain(marks[0].Content) switch
            {
                "" => "None",
                "○" or "◦" or "o" => "Circle",
                "■" or "□" or "▪" or "▫" => "Square",
                _ => "Disc",
            },
            _ when first.All(char.IsAsciiDigit) => "Decimal",
            "i" when second is "" or "ii" => "LowerRoman",
            "I" when second is "" or "II" => "UpperRoman",
            [>= 'a' and <= 'z'] => "LowerAlpha",
            [>= 'A' and <= 'Z'] => "UpperAlpha",
            _ => "None",
        };

        string Core(int index) => index < marks.Length ? string.Concat(Plain(marks[index].Content).Where(char.IsLetterOrDigit)) : "";
    }

    /// <summary>What stands before the items, and how far those stand from the edge: as far as was asked for, or more when a mark needs it.</summary>
    public (Paragraph[] Marks, double Indent) Marks(List list, Around around)
    {
        var indent = Check(list.Indent, nameof(List.Indent));
        if ((long)list.Start + list.Items.Count - 1 > int.MaxValue) throw new RefusedException(DocumentRejection.WrongNumber, $"A list that starts with {list.Start} runs out of numbers.");
        var marks = new Paragraph[list.Items.Count];
        var numbers = list.Marker is null || shaper.Plainly ? null : Count(list, around.Style.Change);
        for (var i = 0; i < marks.Length; i++)
        {
            marks[i] = new(list.Marker?.Invoke(list.Start + (numbers is null ? i : numbers[i])) ?? "–") { Style = numbers is not null && ChangeOf(list.Items[i]) is { } change ? new() { Change = change } : null };
            if (Measure(marks[i], around).Most is var wide and > 0) indent = Math.Max(indent, wide + around.Style.Size!.Value * 0.3);
        }
        return (marks, indent);
    }

    /// <summary>
    /// How far from the start each item of a list counts, when some came or went since another version: one that is gone has the number it had, and the others have
    /// those of the new version. Nothing when there are none.
    /// </summary>
    public static int[]? Count(List list, TextChange? around)
    {
        int[]? numbers = null;
        int before = 0, now = 0;
        for (var i = 0; i < list.Items.Count; i++)
        {
            var kind = (ChangeOf(list.Items[i]) ?? around)?.Kind;
            if (kind is not null) numbers ??= [.. Enumerable.Range(0, list.Items.Count)];
            numbers?[i] = kind == ChangeKind.Deleted ? before : now;
            if (kind != ChangeKind.Inserted) before++;
            if (kind != ChangeKind.Deleted) now++;
        }
        return numbers;
    }

    /// <summary>Whether a whole block came or went. Text around it may say so as well.</summary>
    public static TextChange? ChangeOf(Block? block) => (block switch
    {
        Paragraph paragraph => paragraph.Style,
        Heading heading => heading.Style,
        Column column => column.Style,
        MultiColumn columns => columns.Style,
        List list => list.Style,
        Frame frame => frame.Style,
        Table table => table.Style,
        _ => null,
    })?.Change;

    public static (double Width, double Height) PictureSize(Image image, double room)
    {
        if (image.Picture is null) throw new RefusedException(DocumentRejection.Misplaced, "An image has no picture.");
        return Fit(image.Picture.Width, image.Picture.Height, image.Width, image.Height, 0.75, room, "a picture"); // 96 pixels to an inch
    }

    /// <summary>How wide a picture or a drawing without a size of its own has to be to cover the paper, and where its left top corner is then.</summary>
    public static (double Width, double Left, double Top)? Cover(Block block, double width, double height)
    {
        var (wide, high) = block switch
        {
            Image { Width: null, Height: null, Picture: { } picture } => (picture.Width, picture.Height),
            Drawing { Width: null, Height: null } drawing => (Check(drawing.CanvasWidth, "The width of a canvas", 0.01, 1_000_000), Check(drawing.CanvasHeight, "The height of a canvas", 0.01, 1_000_000)),
            _ => (0.0, 0.0),
        };
        if (!(wide > 0 && high > 0)) return null;
        var across = Math.Max(width, height * wide / high);
        return (across, (width - across) / 2, (height - across * high / wide) / 2);
    }

    /// <summary>Lays out what lies under a whole page.</summary>
    public (Box Box, double Left, double Top) Under(Block block, double width, double height, Around around)
    {
        try
        {
            if (Cover(block, width, height) is var (across, left, top))
                return (Build(block switch { Image image => image with { Width = across, Align = Align.Left }, Drawing drawing => drawing with { Width = across, Align = Align.Left }, _ => block }, across, around), left, top);
            var box = Build(block, width, around);
            return box.Height <= height + 0.01 ? (box, 0, 0) : throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"What lies under the page is {box.Height:0.#} points high, and the paper {height:0.#}."));
        }
        catch (RefusedException refused) when (refused.In(Way.ToString())) { throw; }
    }

    /// <summary>The size on the page of something with proportions of its own.</summary>
    private static (double Width, double Height) Fit(double wide, double high, double? width, double? height, double otherwise, double room, string what)
    {
        if (width is { } across) Check(across, $"The width of {what}", 0.1);
        if (height is { } down) Check(down, $"The height of {what}", 0.1);
        var scale = (width, height) switch
        {
            ({ } w, { } h) => Math.Min(w / wide, h / high),
            ({ } w, null) => w / wide,
            (null, { } h) => h / high,
            _ => otherwise,
        };
        scale = Math.Min(scale, room / wide);
        return (wide * scale, high * scale);
    }

    /// <summary>How much width a block needs.</summary>
    public Need Measure(Block? block, Around around)
    {
        effort.Add(Effort.Block);
        if (block is null) return default;
        if (_depth >= Deepest) throw new RefusedException(DocumentRejection.Misplaced, $"Blocks stand inside blocks over {Deepest} deep.");
        var (length, depth) = (Way.Length, _depth++);
        Need need;
        try
        {
            need = MeasureInside(block, around);
        }
        catch (RefusedException refused) when (GoesOn(refused))
        {
            Doubt ??= refused;
            Way.Back(length);
            _depth = depth;
            return default;
        }
        _depth--;
        return new(Check(need.Must, "The width of a block", 0, double.MaxValue), Check(need.Least, "The width of a block", 0, double.MaxValue), Check(need.Most, "The width of a block", 0, double.MaxValue));
    }

    /// <summary>Its own method, because a lambda in <see cref="MeasureInside"/> would make an object for every block.</summary>
    private Need MeasureRow(Row row, Around around) =>
        Together([.. row.Items.Select(item => item?.Width ?? Width.Auto)], i => MeasureItem(row, i, around)) + row.Gap * Math.Max(0, row.Items.Count - 1);

    private Need MeasureInside(Block block, Around around)
    {
        switch (block)
        {
            case Paragraph paragraph:
                var shape = Shape(paragraph, paragraph.Content, around.With(paragraph.Style).Style, keep: true);
                return paragraph.MaxLines is { } lines ? shape.Widths(paragraph.FirstLineIndent, lines) : shape.Widths(paragraph.FirstLineIndent);
            case Heading heading:
                var (style, counted) = (HeadingLook(heading, around).Style, Headings < 0 ? null : shaper.Chapters.Number(heading));
                return Shape(heading, Numbered(heading, counted, style), style, keep: true, counted).Widths(0);
            case FirstThatFits choice:
                CheckVariants(choice);
                Need widest = Measure(choice.Variants[0], around), least = widest;
                for (var i = 1; i < choice.Variants.Count; i++)
                {
                    var need = Measure(choice.Variants[i], around);
                    least = new(Math.Min(least.Must, need.Must), Math.Min(least.Least, need.Least), widest.Most);
                }
                return least;
            case Contents contents:
                return Widest(Entries(contents), nameof(Contents), around);
            case Column column:
                return Widest(column.Blocks, nameof(Column.Blocks), around.With(column.Style));
            case List list:
                var inside = around.With(list.Style);
                return Widest(list.Items, nameof(List.Items), inside) + Marks(list, inside).Indent;
            case Frame frame:
                var framed = Measure(frame.Content, around.With(frame.Style)) + Sideways(frame);
                return frame.Width is { } own ? new(Math.Min(own, framed.Must), own, own) : framed;
            case Row row:
                return MeasureRow(row, around);
            case MultiColumn columns:
                var narrow = Widest(columns.Blocks, nameof(MultiColumn.Blocks), around.With(columns.Style));
                var (times, between) = (CheckCount(columns), columns.ColumnGap * (columns.Count - 1));
                return new(narrow.Must * times + between, narrow.Least * times + between, narrow.Most * times + between);
            case Table table:
                return new TableBuilder(this, table, 0, around.With(table.Style)).Measure();
            case Image image:
                var width = PictureSize(image, double.PositiveInfinity).Width;
                return new(Math.Min(width, 1), image.Width is null && image.Height is null ? Math.Min(width, 24) : width, width); // it is made smaller when it has to be
            case QrCode code:
                return new(code.Size, code.Size, code.Size);
            case Drawing drawing:
                return MeasureDrawing(drawing);
            case Canvas canvas:
                return canvas.Width is { } wide ? new(wide, wide, wide) : new(1, 24, 200);
            case Barcode barcode:
                var bars = ReadBarcode(barcode).Width;
                return new(bars, bars, bars);
            case Rule rule:
                return new(Math.Min(rule.Width ?? 0, 1), rule.Width ?? 0, rule.Width ?? 0);
            default:
                return default;
        }
    }

    private Need Widest(IReadOnlyList<Block> blocks, string name, Around around)
    {
        Need widest = default;
        var length = Way.Length;
        for (var i = 0; i < blocks.Count; i++)
        {
            Way.Enter(name, i);
            widest = widest.Or(Measure(blocks[i], around));
            Way.Back(length);
        }
        return widest;
    }

    /// <summary>How much width parts that stand side by side need together.</summary>
    /// <param name="wanted">What each asked for.</param>
    /// <param name="measure">What a part needs. Not asked about those of fixed width.</param>
    public static Need Together(ReadOnlySpan<Width> wanted, Func<int, Need> measure)
    {
        Need sum = default;
        for (var i = 0; i < wanted.Length; i++) sum += wanted[i].Of(wanted[i].Kind == WidthKind.Points ? default : measure(i));
        return sum;
    }

    /// <summary>Shares out the room between parts that stand side by side.</summary>
    /// <param name="wanted">What each asked for.</param>
    /// <param name="room">The room for all of them.</param>
    /// <param name="measure">What a part needs. Asked only when it matters.</param>
    public static double[] Widths(ReadOnlySpan<Width> wanted, double room, Func<int, Need> measure)
    {
        var widths = new double[wanted.Length];
        double[] least = new double[wanted.Length], must = new double[wanted.Length];
        var several = 0; // shares
        double floors = 0, musts = 0, leasts = 0, mosts = 0, shares = 0, shareFloors = 0, shareMusts = 0, one = 0, rest = room;
        for (var i = 0; i < widths.Length; i++)
        {
            var floor = Check(wanted[i].Floor, "The least width");
            Check(wanted[i].Ceiling ?? 0, "The most width");
            switch (wanted[i].Kind)
            {
                case WidthKind.Points:
                    rest -= widths[i] = Check(wanted[i].Value, "A width", 0);
                    break;
                case WidthKind.Share:
                    shares += Check(wanted[i].Value, "A share of the width", 0.001, 1_000_000);
                    shareFloors += floor;
                    several++;
                    break;
                default:
                    var need = wanted[i].Of(measure(i));
                    (must[i], least[i], widths[i]) = (need.Must, need.Least, need.Most);
                    floors += floor;
                    musts += must[i];
                    leasts += least[i];
                    mosts += widths[i];
                    break;
            }
        }
        if (rest - floors - shareFloors < -0.01) throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"Fixed widths add up to {room - rest + floors + shareFloors:0.#} points, and there is room for {room:0.#}."));
        if (mosts > 0 || several > 1)
            for (var i = 0; i < widths.Length; i++)
            {
                if (wanted[i].Kind != WidthKind.Share) continue;
                var contents = measure(i);
                (must[i], least[i]) = (wanted[i].Of(contents).Must, wanted[i].Of(contents).Least);
                shareMusts += must[i];
                one = Math.Max(one, least[i] / wanted[i].Value);
            }
        // When not even this fits, something will be refused in its place, where it can be said what.
        if (musts + shareMusts > rest + 0.01)
        {
            for (var i = 0; i < widths.Length; i++) must[i] = wanted[i].Floor;
            (musts, shareMusts) = (floors, shareFloors);
        }
        if (mosts > 0)
        {
            // The parts that share the rest must still have room for their longest words, and they keep their proportions if they can.
            var shareLeasts = one * shares;
            foreach (var width in wanted) if (width is { Kind: WidthKind.Share, Ceiling: not null }) shareLeasts -= Math.Max(0, one * width.Value - width.Nearest(one * width.Value)); // what it may not take
            // When not all words fit whatever is done, those of the shares are the ones to be cut: the others are mostly numbers.
            var forAuto = Math.Clamp(Math.Max(rest - shareLeasts, Math.Min(leasts, rest * 0.9)), musts, Math.Max(musts, rest - shareMusts));
            var growth = shares == 0 && mosts <= forAuto ? Growth(wanted, widths, forAuto, mosts) : 1;
            for (var i = 0; i < widths.Length; i++)
            {
                if (wanted[i].Kind != WidthKind.Auto) continue;
                var most = Math.Max(widths[i], wanted[i].Ceiling ?? double.PositiveInfinity);
                if (leasts > forAuto) widths[i] = must[i] + (least[i] - must[i]) * (forAuto - musts) / (leasts - musts);
                else if (mosts > forAuto) widths[i] = least[i] + (widths[i] - least[i]) * (forAuto - leasts) / (mosts - leasts);
                else if (shares == 0) widths[i] = Math.Min(widths[i] * growth, most);
            }
            for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Auto) rest -= widths[i];
        }
        // A share grows for a word or a number that does not fit, as long as the others have room for theirs. When there is not enough for all, the longest are cut.
        var low = new double[widths.Length];
        double lows = 0;
        for (var i = 0; i < widths.Length; i++) if (wanted[i].Kind == WidthKind.Share) lows += low[i] = several > 1 ? least[i] : wanted[i].Floor;
        for (var cut = 0; lows > rest + 0.001 && cut < widths.Length; cut++)
        {
            var longest = -1;
            for (var i = 0; i < widths.Length; i++)
                if (wanted[i].Kind == WidthKind.Share && low[i] > must[i] && (longest < 0 || low[i] > low[longest])) longest = i;
            if (longest < 0) break;
            lows += must[longest] - low[longest];
            low[longest] = must[longest];
        }
        // A share smaller or larger than it may be takes what it may, and the others divide what is left. When both happen, those go first that together change
        // more, because what they take or leave can bring the others back to where they may be.
        var settled = new bool[widths.Length];
        for (var again = shares > 0; again;)
        {
            double change = 0, left = rest, parts = shares;
            for (var i = 0; i < widths.Length; i++) if (Open(i, wanted)) change += Nearest(i, wanted) - Part(i, wanted);
            again = false;
            for (var i = 0; i < widths.Length; i++)
            {
                if (!Open(i, wanted) || Part(i, wanted) is var part && Nearest(i, wanted) is var nearest && (change >= 0 ? nearest <= part : nearest >= part)) continue;
                (widths[i], settled[i], again) = (nearest, true, true);
                (left, parts) = (left - nearest, parts - wanted[i].Value);
            }
            (rest, shares) = (left, parts);
        }
        for (var i = 0; i < widths.Length; i++) if (Open(i, wanted)) widths[i] = Math.Max(0, Part(i, wanted));
        return widths;

        bool Open(int i, ReadOnlySpan<Width> wanted) => wanted[i].Kind == WidthKind.Share && !settled[i];
        double Part(int i, ReadOnlySpan<Width> wanted) => rest * wanted[i].Value / shares;
        double Nearest(int i, ReadOnlySpan<Width> wanted) => Math.Max(low[i], wanted[i].Nearest(Part(i, wanted)));
    }

    /// <summary>How many times wider parts become that follow their contents when there is more room than they ask for. Those that may not leave it to the others.</summary>
    private static double Growth(ReadOnlySpan<Width> wanted, double[] widths, double room, double all)
    {
        var times = room / all;
        for (var round = 0; round < widths.Length; round++)
        {
            double left = room, growing = 0;
            for (var i = 0; i < widths.Length; i++)
            {
                if (wanted[i].Kind != WidthKind.Auto) continue;
                if (wanted[i].Ceiling is { } most && widths[i] * times > most) left -= Math.Max(widths[i], most);
                else growing += widths[i];
            }
            var next = growing > 0 ? left / growing : double.MaxValue;
            if (next <= times) break;
            times = next;
        }
        return times;
    }
}

/// <summary>An item of a list with its mark, which stays on the page where the item starts.</summary>
internal sealed class ListItemBox : Box
{
    private readonly Box? _marker;
    private readonly Box _content;
    private readonly double _indent, _lower;

    public ListItemBox(Box? marker, Box content, double indent)
    {
        (_marker, _content, _indent) = (marker, content, indent);
        _lower = Math.Max(0, content.Baseline - marker?.Baseline ?? 0); // it stands on the first line of the item, however high that is
        Height = Math.Max(Marked, content.Height);
        (Before, After, KeepWithNext) = (content.Before, content.After, content.KeepWithNext);
    }

    /// <summary>The height that the mark needs.</summary>
    private double Marked => _marker is null ? 0 : _lower + _marker.Height;

    public override double? Baseline => _content.Baseline;

    public override void Visit(Action<Box> see)
    {
        see(this);
        _content.Visit(see);
    }

    public override void Draw(Painter painter, double x, double y)
    {
        if (_marker is not null) painter.Place(_marker, x, y + _lower);
        painter.Place(_content, x + _indent, y);
    }

    public override bool Nothing => Id is null && _marker is null && _content.Nothing;

    protected override double LeastHeight() => Math.Max(Marked, _content.Least);

    protected override Box Shortened(double height) => new ListItemBox(_marker, _content.Shorten(height), _indent) { Shift = Shift };

    protected override Cut? Divide(double room, bool force)
    {
        if (Marked <= room) return Halves(_content.Split(room, force));
        if (!force) return null;
        var (markAbove, markBelow) = RowBox.Halves(_marker, room);
        var (above, below) = RowBox.Halves(_content, room);
        if (markAbove is null && (above is null || above.Idle)) return null; // or the mark would go from page to page
        return new(new ListItemBox(markAbove, above ?? new SpaceBox(0), _indent), new ListItemBox(markBelow, below ?? new SpaceBox(0), _indent));
    }

    protected override Cut? DivideEnd(int lines) => Halves(_content.SplitEnd(lines));

    public override int Lines(int most) => Math.Min(most, Math.Max(1, _content.Lines(most)));

    private Cut? Halves(Cut? cut) => cut is { } parts ? new(new ListItemBox(_marker, parts.First, _indent), new ListItemBox(null, parts.Rest, _indent)) : null;
}
