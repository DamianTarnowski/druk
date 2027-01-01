namespace Druk;

/// <summary>Something that takes up room on the page. A plain string works as one too: it becomes a paragraph.</summary>
public abstract record Block
{
    private protected Block() { }

    /// <summary>
    /// A name that <see cref="Link"/> can lead to and <see cref="PdfResult.Done.Places"/> gives the page of. In a header or a footer it means the first page
    /// where that is printed.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>Empty room above, in points. Left out at the top of a page.</summary>
    public double SpaceBefore { get; init; }

    /// <summary>Empty room below, in points. Left out at the bottom of a page.</summary>
    public double SpaceAfter { get; init; }

    /// <summary>Never the last thing on a page: its last lines go to the next page together with what follows.</summary>
    public bool KeepWithNext { get; init; }

    /// <summary>
    /// How many lines of text, or rows of a table, right above this block have to stand on the same page with it. With 2 a signature is never alone on the last
    /// page: the end of the letter goes with it.
    /// </summary>
    public int LinesBefore { get; init; }

    /// <summary>Moves to the next page rather than being divided, as long as it fits on one page.</summary>
    public bool KeepTogether { get; init; }

    /// <summary>A paragraph in the style around it.</summary>
    public static implicit operator Block(string text) => new Paragraph(text);

    /// <summary>A paragraph with nothing but this.</summary>
    public static implicit operator Block(Inline content) => new Paragraph(content);
}

/// <summary>Text broken into lines.</summary>
public sealed record Paragraph : Block
{
    /// <summary>Makes a paragraph.</summary>
    /// <param name="content">Strings, <see cref="Text"/>, <see cref="Link"/> and the like, one after another.</param>
    public Paragraph(params IReadOnlyList<Inline> content)
    {
        Content = Fixed<Inline>.Of(content);
    }

    /// <summary>What it says.</summary>
    public IReadOnlyList<Inline> Content { get; internal init => field = Fixed<Inline>.Of(value); }

    /// <summary>What differs from the text around it.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>Where lines stand. Left out, it comes from the column of the table, and elsewhere it is the left.</summary>
    public Align? Align { get; init; }

    /// <summary>How far the first line starts from the left edge, in points.</summary>
    public double FirstLineIndent { get; init; }

    /// <summary>The fewest lines that may stay at the bottom of a page or go over to the top of the next one.</summary>
    public int LinesTogether { get; init; } = 2;

    /// <summary>The most lines it may take. What does not fit in them is left out, and an ellipsis says so. Left out, it takes as many as it needs.</summary>
    public int? MaxLines { get; init; }

    /// <summary>
    /// What a paragraph like this is, such as <c>Addressee</c>. In a Word file it is the name of its style, so that whoever goes on editing changes all paragraphs of
    /// that name at once. The style looks like the first of them. In a PDF it changes nothing.
    /// </summary>
    public string? StyleName { get; init; }
}

/// <summary>A heading. It stays with what follows and becomes a bookmark in the file.</summary>
public sealed record Heading : Block
{
    /// <summary>Makes a heading.</summary>
    /// <param name="level">From 1, the most important, to 6.</param>
    /// <param name="content">What it says.</param>
    public Heading(int level, params IReadOnlyList<Inline> content)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, 6);
        (Level, Content) = (level, Fixed<Inline>.Of(content));
    }

    /// <summary>From 1, the most important, to 6.</summary>
    public int Level { get; }

    /// <summary>What it says.</summary>
    public IReadOnlyList<Inline> Content { get; internal init => field = Fixed<Inline>.Of(value); }

    /// <summary>What differs from <see cref="Document.Headings"/>.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>Where lines stand.</summary>
    public Align? Align { get; init; }

    /// <summary>Whether it becomes a bookmark. In headers and footers it never does.</summary>
    public bool Bookmark { get; init; } = true;

    /// <summary>
    /// Whether it is counted, when <see cref="Document.HeadingNumbers"/> numbers its level. Those in headers, in footers and in a <see cref="FirstThatFits"/> never are.
    /// </summary>
    public bool Numbered { get; init; } = true;
}

/// <summary>
/// A list of the headings of the document with the pages they are on, each a link. Headings whose <see cref="Heading.Bookmark"/> is off are not in it, which is how to
/// keep out the one above the list itself.
/// </summary>
public sealed record Contents : Block
{
    /// <summary>How many levels it shows, counted from the most important.</summary>
    public int Levels { get; init; } = 6;

    /// <summary>The look of its lines, the most important level first. Levels without an entry use the last one.</summary>
    public IReadOnlyList<TextStyle> Styles { get; init => field = Fixed<TextStyle>.Of(value); } = Fixed<TextStyle>.Empty;

    /// <summary>How far each level stands from the one above it, in points.</summary>
    public double Indent { get; init; } = 14;

    /// <summary>Room between lines, in points.</summary>
    public double Gap { get; init; } = 3;

    /// <summary>More room above the lines of a level, in points, the most important level first. Levels without an entry have none.</summary>
    public IReadOnlyList<double> LevelGaps { get; init => field = Fixed<double>.Of(value); } = Fixed<double>.Empty;

    /// <summary>What leads from a heading to the number of its page. A space for nothing.</summary>
    public char Leader { get; init; } = '.';
}

/// <summary>
/// One of several ways to print the same thing: the first that fits, or the last when none does. A table of nine columns can be given once in letters of 9 points,
/// once in 8 and once in 7. A variant fits when no word or <see cref="TextStyle.Unbroken"/> text in it is wider than its place.
/// </summary>
public sealed record FirstThatFits : Block
{
    /// <summary>Chooses from these, the best first.</summary>
    public FirstThatFits(params IReadOnlyList<Block> variants)
    {
        Variants = Fixed<Block>.Of(variants);
    }

    /// <summary>The variants, the best first. Headings in them are not in <see cref="Contents"/>.</summary>
    public IReadOnlyList<Block> Variants { get; internal init => field = Fixed<Block>.Of(value); }

    /// <summary>How high it may be, in points, to fit. Left out, only the width counts.</summary>
    public double? MaxHeight { get; init; }
}

/// <summary>Blocks one under another.</summary>
public sealed record Column : Block
{
    /// <summary>Puts blocks one under another.</summary>
    public Column(params IReadOnlyList<Block> blocks)
    {
        Blocks = Fixed<Block>.Of(blocks);
    }

    /// <summary>The blocks, from the top.</summary>
    public IReadOnlyList<Block> Blocks { get; internal init => field = Fixed<Block>.Of(value); }

    /// <summary>Room between them, in points.</summary>
    public double Gap { get; init; }

    /// <summary>The look of text inside, where it says nothing itself.</summary>
    public TextStyle? Style { get; init; }
}

/// <summary>
/// Blocks that run through narrow columns, as in a newspaper: from the bottom of one to the top of the next. On the page on which they end, the columns are about
/// equally high, and what follows stands under them across the whole width.
/// </summary>
public sealed record MultiColumn : Block
{
    /// <summary>Lets blocks run through columns.</summary>
    /// <param name="count">How many columns stand side by side, from 1 to 20.</param>
    /// <param name="blocks">What is in them.</param>
    public MultiColumn(int count, params IReadOnlyList<Block> blocks)
    {
        Count = count;
        Blocks = Fixed<Block>.Of(blocks);
    }

    /// <summary>How many columns stand side by side.</summary>
    public int Count { get; init; }

    /// <summary>The blocks, in their order.</summary>
    public IReadOnlyList<Block> Blocks { get; internal init => field = Fixed<Block>.Of(value); }

    /// <summary>Room between two blocks in a column, in points.</summary>
    public double Gap { get; init; }

    /// <summary>Room between two columns, in points.</summary>
    public double ColumnGap { get; init; } = 18;

    /// <summary>A line between the columns.</summary>
    public Line? Line { get; init; }

    /// <summary>The look of text inside, where it says nothing itself.</summary>
    public TextStyle? Style { get; init; }
}

/// <summary>Blocks side by side. A row is divided between pages only when it is higher than a page.</summary>
public sealed record Row : Block
{
    /// <summary>Puts blocks side by side.</summary>
    public Row(params IReadOnlyList<RowItem> items)
    {
        Items = Fixed<RowItem>.Of(items);
    }

    /// <summary>The parts, from the left.</summary>
    public IReadOnlyList<RowItem> Items { get; internal init => field = Fixed<RowItem>.Of(value); }

    /// <summary>Room between them, in points.</summary>
    public double Gap { get; init; }

    /// <summary>Where lower parts stand next to the highest one.</summary>
    public VerticalAlign Align { get; init; }
}

/// <summary>One part of a <see cref="Row"/>. A plain block takes an equal share of the width.</summary>
/// <param name="Content">What stands there.</param>
/// <param name="Width">How wide it is.</param>
public sealed record RowItem(Block Content, Width Width)
{
    /// <summary>A part with an equal share of the width.</summary>
    public static implicit operator RowItem(Block content) => new(content, Width.Share());

    /// <summary>A paragraph with an equal share of the width.</summary>
    public static implicit operator RowItem(string text) => new(text, Width.Share());

    /// <summary>A paragraph with nothing but this and an equal share of the width.</summary>
    public static implicit operator RowItem(Inline content) => new(content, Width.Share());
}

/// <summary>A block with padding, a background and a border.</summary>
/// <param name="Content">What stands inside.</param>
public sealed record Frame(Block Content) : Block
{
    /// <summary>Room between the border and the contents.</summary>
    public Sides Padding { get; init; }

    /// <summary>The colour behind the contents.</summary>
    public Colour? Background { get; init; }

    /// <summary>A line all the way round.</summary>
    public Line? Border { get; init; }

    /// <summary>A line on the left only, as beside a quotation.</summary>
    public Line? LeftBar { get; init; }

    /// <summary>Radius of rounded corners, in points.</summary>
    public double CornerRadius { get; init; }

    /// <summary>Width in points, or the whole width there is.</summary>
    public double? Width { get; init; }

    /// <summary>The least height in points. When a page ends inside the frame, all its parts together are at least as high.</summary>
    public double MinHeight { get; init; }

    /// <summary>Where a frame narrower than its place stands, and where text inside stands unless it says otherwise.</summary>
    public Align? Align { get; init; }

    /// <summary>The look of text inside, where it says nothing itself.</summary>
    public TextStyle? Style { get; init; }
}

/// <summary>A list with a mark or a number before every item.</summary>
public sealed record List : Block
{
    /// <summary>Makes a list.</summary>
    public List(params IReadOnlyList<Block> items)
    {
        Items = Fixed<Block>.Of(items);
    }

    /// <summary>The items.</summary>
    public IReadOnlyList<Block> Items { get; internal init => field = Fixed<Block>.Of(value); }

    /// <summary>
    /// What stands before an item, given its number, which starts with <see cref="Start"/>. Left out, it is a dash. An exception thrown here comes out of
    /// <see cref="Document.ToPdf"/>, and the same document is the same file only when the answers stay the same.
    /// </summary>
    public Func<int, string>? Marker { get; init; }

    /// <summary>The number of the first item.</summary>
    public int Start { get; init; } = 1;

    /// <summary>
    /// What <see cref="NumberOf"/> calls a point of this list, with <c>{0}</c> for its number: <c>ust. {0}</c>, <c>lit. {0}</c> or <c>({0})</c>. The number is that of
    /// <see cref="Marker"/> without the signs around it, so a for "a)". Left out, it is all that the marker says, without a full stop at its end. What a point stands in is said before
    /// it, with a space between them unless this begins with a full stop, a dash, a stroke or a bracket, as in "3.2(a)", and is left out where the number has it already.
    /// </summary>
    public string? Reference { get; init; }

    /// <summary>How far the items stand from the left edge, in points. When a mark is wider they all stand further.</summary>
    public double Indent { get; init; } = 18;

    /// <summary>Room between items, in points.</summary>
    public double Gap { get; init; } = 3;

    /// <summary>The look of the items and their marks, where they say nothing themselves.</summary>
    public TextStyle? Style { get; init; }

    /// <summary>For <see cref="Marker"/>: 1., 2., 3.</summary>
    public static string Numbers(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";

    /// <summary>For <see cref="Marker"/>: a), b), c), and after z) numbers.</summary>
    public static string Letters(int number) => number is >= 1 and <= 26 ? (char)('a' + number - 1) + ")" : number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
}

/// <summary>A picture on the page.</summary>
/// <param name="Picture">What to show.</param>
public sealed record Image(Picture Picture) : Block
{
    /// <summary>Width in points. With neither width nor height the picture is shown at 96 pixels to an inch, made smaller when there is no room.</summary>
    public double? Width { get; init; }

    /// <summary>Height in points. When only one of the two is given, the other follows from the proportions; with both, the picture fits inside.</summary>
    public double? Height { get; init; }

    /// <summary>Where it stands.</summary>
    public Align? Align { get; init; }

    /// <summary>What it shows, in words, for people who cannot see it. Empty when it says nothing and is there only to look nice. A file that is <see cref="PdfOptions.Accessible"/> needs one or the other.</summary>
    public string? Description { get; init; }
}

/// <summary>A QR code, drawn as shapes, so it stays sharp at any size.</summary>
/// <param name="Text">What it says when read.</param>
public sealed record QrCode(string Text) : Block
{
    /// <summary>Side of the square in points, with the quiet zone.</summary>
    public double Size { get; init; } = 85;

    /// <summary>How much of it may be dirty or torn and still be read.</summary>
    public QrCorrection Correction { get; init; } = QrCorrection.Medium;

    /// <summary>Empty modules around the code. The standard asks for four; readers need them.</summary>
    public int QuietZone { get; init; } = 4;

    /// <summary>What it is for, in words, for people who cannot see it. Left out, it is what the code says.</summary>
    public string? Description { get; init; }

    /// <summary>Colour of the dark modules.</summary>
    public Colour Colour { get; init; } = Colour.Black;

    /// <summary>The colour behind the code and its quiet zone. White unless set, because on a dark page readers find nothing. Null leaves the page as it is.</summary>
    public Colour? Background { get; init; } = Colour.White;

    /// <summary>Where it stands.</summary>
    public Align? Align { get; init; }
}

/// <summary>How much of a QR code can be lost.</summary>
public enum QrCorrection
{
    /// <summary>About 7 in 100.</summary>
    Low,

    /// <summary>About 15 in 100.</summary>
    Medium,

    /// <summary>About 25 in 100.</summary>
    Quartile,

    /// <summary>About 30 in 100.</summary>
    High,
}

/// <summary>A line across.</summary>
/// <param name="Line">Its look.</param>
public sealed record Rule(Line Line) : Block
{
    /// <summary>Length in points, or the whole width there is.</summary>
    public double? Width { get; init; }

    /// <summary>Where a line shorter than its place stands.</summary>
    public Align? Align { get; init; }
}

/// <summary>Empty room. Unlike <see cref="Block.SpaceBefore"/> it stays at the top of a page as well. When a page ends inside it, the rest is left out.</summary>
/// <param name="Height">Height in points.</param>
public sealed record Spacer(double Height) : Block;

/// <summary>Ends the page. It may stand only directly in <see cref="Document.Body"/>. Its <see cref="Block.Id"/> is a name for the next page.</summary>
/// <param name="Page">How the pages from here on look, if they change.</param>
public sealed record PageBreak(PageSetup? Page = null) : Block
{
    /// <summary>
    /// On which side what follows has to begin, such as every chapter of a book on the right. The first page of the file is on the right, unless its number is
    /// even, and then they take turns, also where numbers begin anew. When the next one is on the other side, it stays empty, without a header and a footer, and is counted all the same.
    /// </summary>
    public PageSide? Side { get; init; }

    /// <summary>
    /// Whether what follows is a document of its own, as in a print of many letters in one file: its pages are counted from 1 or from <see cref="PageSetup.FirstNumber"/>,
    /// <see cref="PageCount"/> says how many it has, its first page has the first header and footer again, and headings and notes are counted anew.
    /// A list of contents and the bookmarks are still those of the whole file.
    /// </summary>
    public bool StartsAnew { get; init; }
}

/// <summary>One of the two pages that lie side by side in an open book.</summary>
public enum PageSide
{
    /// <summary>The right one, which has an odd number.</summary>
    Right,

    /// <summary>The left one, which has an even number.</summary>
    Left,
}
