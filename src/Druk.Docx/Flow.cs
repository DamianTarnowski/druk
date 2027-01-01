using Druk.Layout;
using static Druk.Layout.RefusedException;

namespace Druk.Docx;

/// <summary>What a block takes from around it.</summary>
/// <param name="Around">The look of text and where lines stand.</param>
/// <param name="Style">The style of paragraphs here.</param>
/// <param name="Width">Room from edge to edge, in points.</param>
/// <param name="Height">The highest that something in one piece may be.</param>
internal readonly record struct Place(Builder.Around Around, ParagraphStyle Style, double Width, double Height)
{
    /// <summary>How far the room starts from the left edge of the page or the cell.</summary>
    public double Left { get; init; }

    /// <summary>How far it ends from the right edge.</summary>
    public double Right { get; init; }

    /// <summary>How many lists it stands in.</summary>
    public int Lists { get; init; }

    /// <summary>Whether all of it has to stay on one page.</summary>
    public bool Together { get; init; }

    /// <summary>Whether it is in a cell, where a paragraph that stays with the next one takes its whole row to the next page.</summary>
    public bool InCell { get; init; }

    /// <summary>For a cell with a number: where the character stands that all numbers of the column have one under another.</summary>
    public double? LineUp { get; init; }

    /// <summary>The frame around the paragraphs here.</summary>
    public Box? Box { get; init; }

    public Place With(TextStyle? style, Align? align = null) => this with { Around = Around.With(style, align) };

    /// <summary>The same place, narrower on both sides.</summary>
    public Place Inside(double left, double right) => this with { Left = Left + left, Right = Right + right, Width = Math.Max(1, Width - left - right) };

    /// <summary>A cell of this width inside.</summary>
    public Place Cell(double width, bool next) => this with { Left = 0, Right = 0, Width = Math.Max(1, width), Together = next, InCell = true, Box = null };
}

/// <summary>Lines and colour around paragraphs. Neighbours with an equal one stand in one frame, which is why there has to be something between two frames.</summary>
/// <param name="Top">The line above.</param>
/// <param name="Left">The line on the left.</param>
/// <param name="Bottom">The line below.</param>
/// <param name="Right">The line on the right.</param>
/// <param name="Fill">The colour behind.</param>
internal sealed record Box(Border? Top, Border? Left, Border? Bottom, Border? Right, int? Fill);

/// <summary>A line of a border.</summary>
/// <param name="Size">Thickness in eighths of a point.</param>
/// <param name="Colour">Its colour.</param>
/// <param name="Space">Room between it and the text, in whole points.</param>
internal readonly record struct Border(int Size, int Colour, int Space)
{
    public const double Thickest = 12;

    public static Border? Of(Line? line, Notes notes, double space = 0)
    {
        if (line is not { } asked || Check(asked.Width, "The thickness of a line") <= 0) return null;
        if (asked.Width > Thickest) notes.Add(DocxChangeKind.Size, "A line of a border is thicker than 12 points, the most that Word can have.");
        return new((int)Math.Clamp(Math.Round(asked.Width * 8, MidpointRounding.AwayFromZero), 2, 8 * Thickest), notes.Solid(asked.Colour), Points(space));
    }

    public static int Points(double space) => (int)Math.Round(space, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Writes blocks one after another into the body, a header or a footer. In a Word file room between blocks belongs to paragraphs, and a paragraph has to stand
/// between two tables and after the last one, so this keeps in mind what has been written and what the next paragraph has to bring.
/// </summary>
/// <param name="shared">What all parts of the file have in common.</param>
/// <param name="part">Where to write.</param>
/// <param name="footer">Whether this is a footer or a header, or null for the body.</param>
internal sealed partial class Flow(Shared shared, Part part, bool? footer)
{
    private const int Deepest = 64;

    private enum Written { Nothing, Paragraph, Table }

    /// <summary>What stands before the first paragraph of an item: a number that Word counts, or text.</summary>
    /// <param name="Number">The number of the list in the file.</param>
    /// <param name="Level">Its level there.</param>
    /// <param name="Text">The mark in words.</param>
    /// <param name="Look">The look of the mark.</param>
    /// <param name="Indent">How much further than the mark the text stands.</param>
    private sealed record Mark(int? Number, int Level, string Text, TextStyle Look, double Indent);

    private readonly Notes _notes = shared.Notes;
    private readonly Builder _builder = shared.Builder;
    private readonly List<Step> _path = shared.Path;
    private readonly List<string> _names = []; // bookmarks for the next paragraph

    private int _depth;
    private int _choices;  // how many blocks it is in that are one of several
    private int _headings; // passed so far, counted as the list of contents counts them
    private Written _last; // in this cell, or in the body when not in a table
    private double _room;  // what the next paragraph has to leave above itself
    private bool _asked;   // whether that room has to be there even when no paragraph comes
    private Box? _lastBox;
    /// <summary>The height of a paragraph that is there only because Word needs one: the least a line can have, so that it takes no room from the others.</summary>
    private const double Hair = 0.05;

    private bool _hollow; // the last thing is a paragraph with nothing but a line, straight after a table
    private bool _newPage;
    private Action? _section; // writes the settings of the section into its last paragraph
    private Mark? _mark;
    private Watermark? _watermark;
    private (Block Block, double Width, double Height)? _behind; // what lies under the page
    private bool _columns;   // whether the section itself has the columns that come next

    /// <summary>Puts a bookmark into the next paragraph.</summary>
    public void Name(string id)
    {
        if (shared.Say(id, footer is null ? null : part.Path)) _names.Add(shared.Bookmark(id));
    }

    /// <summary>Writes the blocks from one change of paper to the next.</summary>
    /// <param name="body">The body of the document.</param>
    /// <param name="from">The first block.</param>
    /// <param name="to">After the last block.</param>
    /// <param name="place">The page.</param>
    /// <param name="gap">Room between blocks.</param>
    /// <param name="settings">Writes the settings of the section, when another section follows.</param>
    /// <param name="before">Room above the first block, when the section goes on where another one ended.</param>
    /// <param name="after">Room below the last one, when another section goes on there.</param>
    /// <param name="columns">Whether the only block is one with columns, and the section has them.</param>
    public void Section(IReadOnlyList<Block> body, int from, int to, Place place, double gap, Action? settings, double before = 0, double after = 0, bool columns = false)
    {
        (_last, _room, _asked, _lastBox, _section, _columns) = (Written.Nothing, 0, false, null, settings, columns);
        if (from == to && before + after > 0)
        {
            Fill(before + after, last: settings is not null);
            return;
        }
        Stack(body, nameof(Document.Body), from, to, place, before, after, gap, next: false, last: true);
        if (settings is null) Finish(place, false);
        else
        {
            if (_section is not null) Fill(_asked ? _room : 0, last: true); // nobody has taken it
            Settle(end: true);
        }
    }

    /// <summary>Writes a header or a footer, with the room between it and the text.</summary>
    public void Edge(Block? block, Place place, double gap, Watermark? watermark, (Block Block, double Width, double Height)? under)
    {
        shared.Shaper.Page = new("88", 88, new string[2 * OnPage.Levels]);
        (_watermark, _behind) = (watermark, under);
        if ((watermark is not null || under is not null) && (block is null || StartsWithTable(block))) Fill(0);
        if (block is not null) Block(block, place, footer == true ? gap : 0, footer == true ? 0 : gap, false, false);
        if (_last == Written.Nothing && !_asked) Fill(0);
        Finish(place, false);
        shared.Shaper.Page = null;
    }

    /// <summary>Ends a cell or the whole part: a paragraph has to be the last thing there, and what was promised to one that never came gets one.</summary>
    private void Finish(Place place, bool next)
    {
        // An empty paragraph between a table and the end of a cell is not there for Word, neither its height nor its lines. Before another one it is.
        // In a cell that comes or goes it does so too: Word keeps a row that has anything else in it.
        var change = place.Around.Style.Change;
        if (_tables > 0 && _hollow) Fill(_room, change: change);
        else if (_tables > 0 && _last == Written.Table && _room > Hair)
        {
            Fill(_room - Hair, change: change);
            Fill(0, change: change);
        }
        else if (_asked || _newPage || _names.Count > 0 || _last == Written.Table) Fill(_room, change: change);
        else if (_last == Written.Nothing) Paragraph(place, new() { Next = next }, [], place.Around.Style);
        (_room, _asked) = (0, false);
        Settle(end: _tables == 0 || change is null);
    }

    /// <summary>An empty paragraph of this height and no more, for places where Word needs one and the document has none.</summary>
    private void Fill(double height, bool last = false, bool next = false, TextChange? change = null)
    {
        height = Math.Max(Hair, height);
        if (height >= _room) (_room, _asked) = (0, false); // it is the room itself
        var (room, asked, mark) = (_room, _asked, _mark);
        (_room, _mark) = (0, null);
        Open(shared.Styles.Normal, new() { Exact = height, Last = last, Next = next, Change = change }, default);
        Close();
        (_room, _asked, _mark) = (room, asked, mark);
    }

    /// <summary>Writes a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="place">Where it stands.</param>
    /// <param name="before">Room above it, its own included.</param>
    /// <param name="after">Room below it, its own included.</param>
    /// <param name="next">Whether its end stays with what follows.</param>
    /// <param name="last">Whether nothing follows in the section.</param>
    private void Block(Block block, Place place, double before, double after, bool next, bool last)
    {
        shared.Effort.Add(Effort.Block);
        if (++_depth > Deepest) throw new RefusedException(DocumentRejection.Misplaced, $"Blocks stand inside blocks over {Deepest} deep.");
        Builder.CheckedRoom(shared.Document, block);
        if (Check(block.LinesBefore, nameof(Druk.Block.LinesBefore), 0, 1000) > 2) _notes.Add(DocxChangeKind.LinesTogether, "More than two lines were to go to the next page together with what stands under them. Word takes two.");
        if (block.Id is { } id) Name(id);
        next |= block.KeepWithNext;
        if (block.KeepTogether) place = place with { Together = true };
        var look = new Look { Before = before, After = after, Next = next, Whole = place.Together, Last = last, Change = place.Around.Style.Change };
        switch (block)
        {
            case Paragraph paragraph:
                Paragraph(paragraph, place, look);
                break;
            case Heading heading:
                var level = _builder.HeadingLook(heading, place.Around);
                var listed = heading.Bookmark && footer is null;
                (look.Align, look.Level) = (level.Align, listed ? heading.Level : 10);
                string? number = null;
                if (footer is null && _choices == 0)
                {
                    shared.Passed = ++_headings;
                    if (shared.Lists && listed) _names.Add(Shared.BookmarkOf(_headings));
                    if (shared.Shaper.Chapters.Lasting.Bookmark(_headings) is { } asked) _names.Add(Shared.BookmarkOf(asked, "Ref"));
                    number = (shared.Outline is null ? shared.Shaper.Chapters.Lasting : shared.Shaper.Chapters).Number(_headings);
                }
                var content = heading.Content;
                if (number is { Length: > 0 } && shared.Outline is null)
                {
                    content = Builder.Numbered(heading, number, level.Style);
                    _notes.Add(DocxChangeKind.Numbering, "The numbers of headings are plain text, because Word would count or write them otherwise.");
                }
                else if (shared.Outline?.Has(heading.Level) == true && (number is not null) != listed) look.Counted = number is null ? 0 : heading.Level;
                Paragraph(place with { Style = shared.Heading(heading.Level, listed) }, look, content, level.Style);
                break;
            case Contents contents:
                Contents(contents, place, look);
                break;
            case FirstThatFits choice:
                Choice(choice, place, before, after, next, last);
                break;
            case Column column:
                Stack(column.Blocks, nameof(Column.Blocks), 0, column.Blocks.Count, place.With(column.Style), before, after, Check(column.Gap, nameof(Column.Gap)), next, last);
                break;
            case MultiColumn columns:
                if (Builder.CheckCount(columns) > 1 && !_columns) _notes.Add(DocxChangeKind.Columns, "What was to run through columns stands in one, because in Word only whole parts of the text can have columns, and not what is in a table, a frame, a list or other columns.");
                _columns = false;
                Stack(columns.Blocks, nameof(MultiColumn.Blocks), 0, columns.Blocks.Count, place.With(columns.Style), before, after, Check(columns.Gap, nameof(MultiColumn.Gap)), next, last);
                break;
            case List list:
                List(list, place.With(list.Style), before, after, next, last);
                break;
            case Frame frame:
                Frame(frame, place, before, after, next, last);
                break;
            case Row row:
                Row(row, place, before, after, next);
                break;
            case Table table:
                Table(table, place.With(table.Style), before, after, next);
                break;
            case Image image:
                Image(image, place, look);
                break;
            case QrCode code:
                Code(code, place, look);
                break;
            case Drawing drawing:
                Drawing(drawing, place, look);
                break;
            case Canvas canvas:
                Drawing(_builder.Sketch(canvas, place.Width, place.Around), place, look);
                break;
            case Barcode code:
                Code(code, place, look);
                break;
            case Rule rule:
                Rule(rule, place, look);
                break;
            case Spacer spacer:
                _room += before + Check(spacer.Height, "The height of a spacer") + after;
                _asked = true;
                break;
            case PageBreak:
                throw new RefusedException(DocumentRejection.Misplaced, "A page break may stand only directly in the body of the document.");
            default:
                throw new RefusedException(DocumentRejection.Misplaced, $"Druk does not know {block.GetType().Name}.");
        }
        _depth--;
    }

    /// <summary>Some blocks of a list one under another.</summary>
    private void Stack(IReadOnlyList<Block> blocks, string name, int from, int to, Place place, double before, double after, double gap, bool next, bool last)
    {
        shared.Effort.Add(to - from);
        var at = Following(from);
        if (at == to) _room += before + after;
        for (var above = before; at < to;)
        {
            _path.Add(new(name, at));
            var (block, following) = (blocks[at], Following(at + 1));
            if (block is PageBreak page && footer is null && _depth == 0)
            {
                if (_newPage) Fill(0); // a page with nothing on it
                (_newPage, _room, _asked, above) = (true, 0, false, 0);
                if (page.Id is { } id) Name(id);
            }
            else
            {
                // Room above the first block and below the last one is left out, as at the edges of a page. A table has none of its own, so what stands before it
                // brings the room for both.
                var table = following < to && StartsWithTable(blocks[following]);
                var room = shared.Room(block);
                var under = following == to ? 0 : shared.Room(blocks[following]).Before;
                var below = following == to ? after : gap + room.After + (table ? under : 0);
                Block(block, place, above, below, following == to ? next : place.Together || WantsLines(blocks[following]), last && following == to);
                above = table ? 0 : under;
            }
            _path.RemoveAt(_path.Count - 1);
            at = following;
        }

        int Following(int index)
        {
            while (index < to && blocks[index] is null) index++;
            return index;
        }
    }

    /// <summary>Whether what stands above a block is to go to the next page with it.</summary>
    private static bool WantsLines(Block block)
    {
        for (var i = 0; i < Deepest; i++)
        {
            if (block.LinesBefore > 0) return true;
            if (block is not Column column || column.Blocks.FirstOrDefault(one => one is not null) is not { } first) return false;
            block = first;
        }
        return false;
    }

    private static bool StartsWithTable(Block block)
    {
        for (var i = 0; i < Deepest; i++)
            switch (block)
            {
                case Druk.Table or Druk.Row:
                    return true;
                case Frame frame:
                    return !IsText(frame);
                case Column column when column.Blocks.FirstOrDefault(one => one is not null) is { } first:
                    block = first;
                    break;
                case MultiColumn columns when columns.Blocks.FirstOrDefault(one => one is not null) is { } first:
                    block = first;
                    break;
                case FirstThatFits { Variants: [{ } variant, ..] }: // whichever it will be, they mostly start alike
                    block = variant;
                    break;
                default:
                    return false;
            }
        return false;
    }

    private void Paragraph(Paragraph paragraph, Place place, Look look)
    {
        var around = place.Around.With(paragraph.Style, paragraph.Align);
        if (Check(paragraph.LinesTogether, nameof(Druk.Paragraph.LinesTogether), 1, 1000) > 2) _notes.Add(DocxChangeKind.LinesTogether, "More than two lines were to stay together where a page ends. Word keeps two.");
        (look.Align, look.Widows) = (around.Align, paragraph.LinesTogether > 1);
        look.First = Check(paragraph.FirstLineIndent, nameof(Druk.Paragraph.FirstLineIndent));
        if (look.First > 0 && (_mark is not null || look.First > place.Width))
        {
            _notes.Add(DocxChangeKind.Indent, _mark is not null ? "The first line of an item of a list does not start further in." : "The first line of a paragraph does not start further in, because there is no room for it.");
            look.First = 0;
        }
        var content = paragraph.Content;
        if (paragraph.MaxLines is { } most && Lines(content, around.Style, place.Width, look.First) is var (_, lines) && lines.Count > Check(most, nameof(Druk.Paragraph.MaxLines), 1, int.MaxValue))
        {
            // A header that grows pushes the text of every page down, and nobody edits it to read the rest.
            if (footer is not null && Shortened(content, around.Style, place.Width, look.First, most) is { } cut) content = cut;
            else _notes.Add(DocxChangeKind.MaxLines, "A paragraph is longer than it may be, and all of it is there. Word does not cut text off.");
        }
        if (paragraph.StyleName is { Length: > 0 } name && shared.Own(name, around.Style, look, Lengths.Twips(paragraph.SpaceBefore)) is { } own) place = place with { Style = own };
        Paragraph(place, look, content, around.Style);
    }

    /// <summary>As much of a text as fits in so many lines with an ellipsis behind it, or nothing when that is not even a letter.</summary>
    private Inline[]? Shortened(IReadOnlyList<Inline> content, TextStyle style, double width, double first, int most)
    {
        int fits = 0, over = content.Sum(Length);
        while (over - fits > 1)
        {
            var middle = fits + (over - fits) / 2;
            if (Lines(Start(middle), style, width, first) is var (_, lines) && lines.Count <= most) fits = middle;
            else over = middle;
        }
        return fits == 0 ? null : Start(fits);

        static int Length(Inline? inline) => inline switch { Text text => text.Value?.Length ?? 0, null => 0, _ => 1 };

        Inline[] Start(int length)
        {
            var start = new List<Inline>();
            foreach (var inline in content)
            {
                if (length <= 0) break;
                if (inline is Text { Value: { } said } text && said.Length >= length) start.Add(text with { Value = said[..(char.IsHighSurrogate(said[length - 1]) ? length - 1 : length)] });
                else if (inline is not null) start.Add(inline);
                length -= Length(inline);
            }
            // No room before the ellipsis, also when it is the end of the text before.
            while (start.Count > 0 && start[^1] is Text last)
            {
                start.RemoveAt(start.Count - 1);
                if (last.Value?.TrimEnd() is not { Length: > 0 } seen) continue;
                start.Add(last with { Value = seen });
                break;
            }
            start.Add(new Text("…", (start.LastOrDefault() as Text)?.Style));
            return [.. start];
        }
    }

    /// <summary>The lines a text has on paper, or nothing when it has no room there.</summary>
    private (TextShape Shape, List<TextShape.Line> Lines)? Lines(IReadOnlyList<Inline> content, TextStyle style, double width, double first)
    {
        try
        {
            var shape = shared.Shaper.Shape(content, style);
            return (shape, shape.Break(width, first, even: false));
        }
        catch (RefusedException refused) when (refused.Reason == DocumentRejection.TooLarge)
        {
            return null;
        }
    }

    /// <summary>Writes the variant that Druk would print.</summary>
    private void Choice(FirstThatFits choice, Place place, double before, double after, bool next, bool last)
    {
        Builder.CheckVariants(choice);
        for (var i = 0; ; i++)
        {
            _path.Add(new(nameof(FirstThatFits.Variants), i));
            var chosen = i == choice.Variants.Count - 1 || Fits(choice.Variants[i]);
            if (chosen)
            {
                _choices++;
                Block(choice.Variants[i], place, before, after, next, last);
                _choices--;
            }
            _path.RemoveAt(_path.Count - 1);
            if (chosen) return;
        }

        bool Fits(Block variant)
        {
            var trial = shared.Trial();
            try
            {
                return trial.Measure(variant, place.Around).Least <= place.Width + 0.01 && (choice.MaxHeight is not { } most || trial.Build(variant, place.Width, place.Around).Height <= most + 0.01);
            }
            catch (RefusedException refused) when (refused.Reason == DocumentRejection.TooLarge)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Writes a list of contents as Word has them: a field with the finished lines in it, which Word makes anew when it is asked to. It looks for headings by their
    /// styles and gives the lines the styles <c>toc 1</c> to <c>toc 6</c>.
    /// </summary>
    private void Contents(Contents contents, Place place, Look look)
    {
        var (first, headings) = _builder.Listed(contents);
        var gap = Check(contents.Gap, nameof(Druk.Contents.Gap));
        look.Before = Drop(place, look.Before);
        if (headings.Count == 0)
        {
            _room += look.Before + look.After;
            return;
        }
        var leader = Leader(contents.Leader);
        var end = Lengths.Twips(place.Left + place.Width);
        for (var i = 0; i < headings.Count; i++)
        {
            shared.Effort.Add(Effort.Block);
            var (number, level, text) = headings[i];
            var style = contents.Styles.Count == 0 ? place.Around.Style : place.With(contents.Styles[Math.Min(level - first, contents.Styles.Count - 1)]).Around.Style;
            var line = place.Inside(contents.Indent * (level - first), 0);
            var entry = new Entry(Lengths.Twips(line.Left), end, leader);
            line = line with { Style = shared.Entry(level, style, gap, entry) };
            _pieces.Clear();
            var target = Shared.BookmarkOf(number);
            _pieces.Add(new(text, style, target) { IsInside = true });
            _pieces.Add(new(" ", style, target) { IsInside = true, Leads = true });
            var (page, code) = Number(Builder.NameOf(number), target);
            _pieces.Add(new(page, style, target) { IsInside = true, Field = code + " \\h" });
            var last = i == headings.Count - 1;
            Write(line, new() { Before = i == 0 ? look.Before : Builder.LevelGap(contents, level - first), After = last ? 0 : gap, Next = look.Next && last || look.Whole, Whole = look.Whole, Tabs = line.Style.Entry == entry ? [] : [("right", end, leader)] }, style,
                i == 0 ? () => Turn("begin", $"TOC \\o \"{first}-{Math.Min(9L, (long)first + contents.Levels - 1)}\" \\h \\z \\u") : null);
        }
        // The field ends in a paragraph of its own, as in Word, or the last line would lose its style when the list is made anew.
        look.Exact = Hair;
        look.Before = 0;
        Open(shared.Styles.Normal, look, place);
        Turn("end", null);
        Close();
    }

    private void List(List list, Place place, double before, double after, bool next, bool last)
    {
        var gap = Check(list.Gap, nameof(Druk.List.Gap));
        var (marks, indent) = _builder.Marks(list, place.Around);
        Forget();
        before = Drop(place, before);
        if (marks.Length == 0)
        {
            _room += before + after;
            return;
        }
        var texts = Array.ConvertAll(marks, mark => ((Text)mark.Content[0]).Value ?? "");
        var style = shared.Style("List Paragraph", place.Around.Style, Lengths.Twips(gap));
        int? number = null;
        if (Marks.Find(texts, list.Start) is { } kind)
        {
            number = shared.Numbers.Add(kind, list.Start, place.Lists, Lengths.Twips(place.Left), Lengths.Twips(indent), shared.Letters(place.Around.Style), style.Letters);
            if (number is null) _notes.Add(DocxChangeKind.Numbering, "There are more lists than Word can number, so the marks of the rest are text.");
        }
        // Nobody counts these anew when changes are accepted, so they are those of the new version.
        if (number is null && list.Marker is { } marker && Builder.Count(list, place.Around.Style.Change) is { } counts) texts = Array.ConvertAll(counts, count => marker(list.Start + count) ?? "–");
        var inside = place.Inside(indent, 0) with { Style = style, Lists = place.Lists + 1 };
        for (var i = 0; i < marks.Length; i++)
        {
            _path.Add(new(nameof(Druk.List.Items), i));
            var (item, end) = (list.Items[i], i == marks.Length - 1);
            _mark = number is null && texts[i].Length == 0 ? null : new(number, Math.Min(place.Lists, Numbers.Levels - 1), texts[i], Shaper.Marked(Builder.ChangeOf(item), place.Around.Style), indent);
            if (footer is null && _choices == 0 && shared.Shaper.Chapters.Lasting.Bookmark(list, i) is { } asked && shared.Point(asked)) _names.Add(Shared.BookmarkOf(asked, "Ref"));
            var room = item is null ? default : shared.Room(item);
            var above = i == 0 ? before : room.Before;
            var below = end ? after : gap + room.After;
            if (item is not null) Block(item, inside, above, below, end ? next : place.Together, last && end);
            else _room += above + below;
            // Nothing in it has taken the mark.
            if (_mark is not null) Paragraph(inside, new() { Next = end ? next : place.Together, Last = last && end }, [], place.Around.Style);
            _path.RemoveAt(_path.Count - 1);
        }
    }

    /// <summary>
    /// Gives a waiting mark a line of its own, before something that has no place for it: a table, a line across, or a list inside the item with marks of its
    /// own. What is left of the room above is the answer.
    /// </summary>
    private double Drop(Place place, double before)
    {
        if (_mark is null) return before;
        Paragraph(place, new() { Before = before }, [], place.Around.Style);
        return 0;
    }

    /// <summary>Lets go of what was measured, unless it will be asked for again inside a table.</summary>
    private void Forget()
    {
        if (_tables == 0) _builder.Forget();
    }

    private static double Shift(Align align, double spare) => align switch { Align.Centre => spare / 2, Align.Right => spare, _ => 0 };
}
