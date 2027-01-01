namespace Druk;

/// <summary>Part of a paragraph. A plain string works as one too.</summary>
public abstract record Inline
{
    private protected Inline() { }

    /// <summary>Plain text in the style of the paragraph.</summary>
    public static implicit operator Inline(string text) => new Text(text);
}

/// <summary>
/// A piece of text. <c>\n</c> starts a new line. A no-break space (U+00A0) holds two words together, and at a soft hyphen (U+00AD) a word may be divided.
/// </summary>
/// <param name="Value">The text.</param>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record Text(string Value, TextStyle? Style = null) : Inline;

/// <summary>Text that opens something when clicked.</summary>
public sealed record Link : Inline
{
    /// <summary>Makes a link.</summary>
    /// <param name="target">An address such as <c>https://example.com</c> or <c>mailto:me@example.com</c>, or <c>#</c> and the <see cref="Block.Id"/> of a block in this document.</param>
    /// <param name="content">What it says. Left out, it shows the address.</param>
    public Link(string target, params IReadOnlyList<Inline> content)
    {
        ArgumentNullException.ThrowIfNull(target);
        (Target, Content) = (target, Fixed<Inline>.Of(content is { Count: 0 } ? [target] : content));
    }

    /// <summary>
    /// Whether a document may link to this address: it starts with <c>http:</c>, <c>https:</c>, <c>mailto:</c> or <c>tel:</c> and is written as such addresses
    /// are. A document with any other is refused, so ask first about one that a user typed.
    /// </summary>
    public static bool IsAddress(string? text) => text is not null && Pdf.Address.Clean(text) is not null;

    /// <summary>Where it leads.</summary>
    public string Target { get; }

    /// <summary>What it says.</summary>
    public IReadOnlyList<Inline> Content { get; internal init => field = Fixed<Inline>.Of(value); }

    /// <summary>What differs from the paragraph.</summary>
    public TextStyle? Style { get; init; }
}

/// <summary>The number of the page, written and counted as <see cref="PageSetup.Numbers"/> and <see cref="PageSetup.FirstNumber"/> say. Works in headers and footers.</summary>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record PageNumber(TextStyle? Style = null) : Inline;

/// <summary>How many pages there are in the whole document, or in this part of it where a <see cref="PageBreak"/> <see cref="PageBreak.StartsAnew"/>. Works in headers and footers.</summary>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record PageCount(TextStyle? Style = null) : Inline;

/// <summary>The number of the page on which a block starts, as in "see page 12". The document is laid out again until all the numbers are true.</summary>
/// <param name="Id">The <see cref="Block.Id"/> of the block.</param>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record PageOf(string Id, TextStyle? Style = null) : Inline;

/// <summary>
/// A note at the bottom of the page. Where it stands in the text there is only its number, raised, and a click on that leads to the note. Notes are counted through the
/// document; the same object in two places is one note with one number, and two objects are two notes, also when <c>==</c> calls them equal because they say the same. A note too long for its page goes on at the bottom of the next one. Works in the body of the
/// document.
/// </summary>
public sealed record Footnote : Inline
{
    /// <summary>Makes a note.</summary>
    /// <param name="content">What it says.</param>
    public Footnote(params IReadOnlyList<Inline> content)
    {
        Content = Fixed<Inline>.Of(content);
    }

    /// <summary>What it says.</summary>
    public IReadOnlyList<Inline> Content { get; internal init => field = Fixed<Inline>.Of(value); }

    /// <summary>A sign of its own, such as <c>*</c>. A note that has one is not counted.</summary>
    public string? Mark { get; init; }

    /// <summary>Whether the note is new or gone since another version of the document. Unless given, it goes with the text around it.</summary>
    public TextChange? Change { get; init; }
}

/// <summary>
/// A place that is still to be filled in, such as a date or an amount nobody has given yet. The page shows its name in brackets; in a Word file it is a field to type
/// into. <see cref="Document.Blanks"/> tells which ones are left, <see cref="Document.Fill(IReadOnlyDictionary{string, string})"/> puts something there, and a document with one of them is refused as
/// <see cref="PdfOptions.Final"/>.
/// </summary>
/// <param name="Name">What belongs there, such as <c>date of the hearing</c>. All blanks with one name are filled in together.</param>
/// <param name="Style">What differs from the paragraph. It holds for what is put there as well.</param>
public sealed record Blank(string Name, TextStyle? Style = null) : Inline
{
    /// <summary>What stands there meanwhile, such as a row of dots. Left out, it is the name in brackets.</summary>
    public string? Text { get; init; }

    internal string Shown => string.IsNullOrEmpty(Text) ? $"[{Name}]" : Text;
}

/// <summary>
/// The number of a heading or of a point of a list, as in "see section 2.3" or "the sum of § 3 ust. 2 pkt 1". It is always the one that stands there. A full stop at its end
/// is left out.
/// </summary>
/// <param name="Id">
/// The <see cref="Block.Id"/> of the heading, whose level has to be among <see cref="Document.HeadingNumbers"/>, or of the point: of the block that is the point, or of one
/// inside it. <see cref="List.Reference"/> says what a point is called.
/// </param>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record NumberOf(string Id, TextStyle? Style = null) : Inline
{
    /// <summary>How much is said of where a point is. For a heading it makes no difference.</summary>
    public NumberPath Path { get; init; }
}

/// <summary>How much <see cref="NumberOf"/> says of where a point of a list is.</summary>
public enum NumberPath
{
    /// <summary>
    /// What somebody needs who reads it there: "ust. 2" in the same section, "§ 3 ust. 2" in another one. Where a page repeats something, as in a header, it is all of it.
    /// </summary>
    FromHere,

    /// <summary>All of it, from the heading on: "§ 3 ust. 2 pkt 1".</summary>
    Whole,

    /// <summary>Only the point itself: "pkt 1".</summary>
    Own,
}

/// <summary>
/// The heading that the page is about: the first of its level on the page, or else the last one before, as long as no more important heading has come since, there or on
/// this page. Works in headers and footers. Headings whose <see cref="Heading.Bookmark"/> is off do not count.
/// </summary>
/// <param name="Level">The level of the heading, from 1 to 6.</param>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record RunningTitle(int Level = 1, TextStyle? Style = null) : Inline
{
    /// <summary>Whether it is the last heading of its level on the page rather than the first. A dictionary has the first word of a page on the left and the last one on the right.</summary>
    public bool Last { get; init; }
}

/// <summary>
/// A drawing that stands in a line of text like a letter: an icon, a formula, a small chart. It is as large as <see cref="Drawing.Width"/> and
/// <see cref="Drawing.Height"/> say, or else as its canvas, and the line makes room for it.
/// </summary>
/// <param name="Drawing">The drawing. Its <see cref="Drawing.Align"/> says nothing here.</param>
/// <param name="Depth">How far it reaches below the line on which the letters stand, in points. With 0 it stands on that line.</param>
public sealed record InlineDrawing(Drawing Drawing, double Depth = 0) : Inline
{
    /// <summary>
    /// The size of the text it was drawn for, in points. In text of another size, such as a heading or a note, it is made larger or smaller together with that text.
    /// Unless given, it is always as large as it was drawn.
    /// </summary>
    public double? TextSize { get; init; }

    /// <summary>Whether it is new or gone since another version of the document. Unless given, it goes with the text around it.</summary>
    public TextChange? Change { get; init; }
}

/// <summary>
/// A picture that stands in a line of text like a letter: the logo of a company, a scanned signature, a photo of a button. The line makes room for it. It is as large as
/// <see cref="Width"/> and <see cref="Height"/> say, or else shown at 96 pixels to an inch. What is drawn from shapes stays sharp as an <see cref="InlineDrawing"/>.
/// </summary>
/// <param name="Picture">What to show.</param>
/// <param name="Depth">How far it reaches below the line on which the letters stand, in points. With 0 it stands on that line.</param>
public sealed record InlineImage(Picture Picture, double Depth = 0) : Inline
{
    /// <summary>Width in points.</summary>
    public double? Width { get; init; }

    /// <summary>Height in points. When only one of the two is given, the other follows from the proportions; with both, the picture fits inside.</summary>
    public double? Height { get; init; }

    /// <summary>
    /// What it shows, in words, for people who cannot see it. Empty when it says nothing and is there only to look nice. A file that is
    /// <see cref="PdfOptions.Accessible"/> needs one or the other.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// The size of the text it was measured for, in points. In text of another size it is made larger or smaller together with that text. Unless given, it is always as
    /// large as it says.
    /// </summary>
    public double? TextSize { get; init; }

    /// <summary>Whether it is new or gone since another version of the document. Unless given, it goes with the text around it.</summary>
    public TextChange? Change { get; init; }

    internal Image Alone => new(Picture) { Width = Width, Height = Height, Description = Description };
}

/// <summary>
/// Takes all the room that is left in its line and fills it with a character: dots up to a page number, or a line to sign on. What stands after it ends at the right
/// edge. With a space nothing is seen but a gap, or with <see cref="TextStyle.Underline"/> a line.
/// </summary>
/// <param name="Mark">The character.</param>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record Leader(char Mark = '.', TextStyle? Style = null) : Inline;
