using System.Collections.Frozen;

namespace Druk;

/// <summary>Writes documents as Word files.</summary>
public static class DocxExport
{
    /// <summary>
    /// Writes the document as a Word file (.docx) that people go on editing: with styles, numbering, tables, headers and footers of Word. Word divides it into
    /// pages itself, so they may end elsewhere than in the PDF.
    /// </summary>
    /// <param name="document">The document, the same one that <see cref="Document.ToPdf"/> prints.</param>
    /// <param name="options">Names of typefaces and limits.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>
    /// The file with a list of what it shows otherwise than the document asks, or the reason there is none. What a document says never causes an exception; only a
    /// <see cref="List.Marker"/>, a <see cref="Table.Footer"/> or a <see cref="Canvas"/> of yours can.
    /// </returns>
    public static DocxResult ToDocx(this Document document, DocxOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Docx.DocxPress.Write(document, options ?? new(), ct);
    }
}

/// <summary>How to write a Word file.</summary>
public sealed record DocxOptions
{
    /// <summary>
    /// Other names for typefaces, by the names the fonts give themselves: <c>["Liberation Serif"] = "Times New Roman"</c>. A Word file holds only names, and the
    /// letters come from the computer where it is opened.
    /// </summary>
    public IReadOnlyDictionary<string, string> FontNames { get; init; } = FrozenDictionary<string, string>.Empty;

    /// <summary>
    /// What to show on a computer without a typeface, by the name it has in the file. Unless set, Arial, Times New Roman and Courier New stand in for Liberation
    /// Sans, Serif and Mono, whose letters are as wide.
    /// </summary>
    public IReadOnlyDictionary<string, string> Substitutes { get; init; } =
        new Dictionary<string, string> { ["Liberation Sans"] = "Arial", ["Liberation Serif"] = "Times New Roman", ["Liberation Mono"] = "Courier New" }.ToFrozenDictionary();

    /// <summary>
    /// Whether Word goes on marking what people change in the file, so that whoever gets it back sees everything. They can turn it off in Word.
    /// </summary>
    public bool TrackChanges { get; init; }

    /// <summary>A document that holds far more than fits on this many pages is refused.</summary>
    public int MaxPages { get; init; } = 10_000;
}

/// <summary>Why a document was refused. What only paper or a missing letter stands in the way of is written all the same and told in <see cref="DocxResult.Done.Changes"/>.</summary>
public enum DocxRejection
{
    /// <summary>A typeface has no font at all.</summary>
    MissingFont,

    /// <summary>A font turned out to be damaged.</summary>
    DamagedFont,

    /// <summary>The margins leave no room, or there are more columns than Word can have, or the file would be over 2 GB.</summary>
    TooLarge,

    /// <summary>The cells of a table do not fit its columns.</summary>
    WrongTable,

    /// <summary>A link leads nowhere, or two blocks have the same <see cref="Block.Id"/>.</summary>
    WrongLink,

    /// <summary>Something stands where it may not, such as a page number outside a header or footer.</summary>
    Misplaced,

    /// <summary>A size, a width or an opacity that makes no sense.</summary>
    WrongNumber,

    /// <summary>The text is too long for a QR code.</summary>
    TooMuchForQrCode,

    /// <summary>Far more than fits on <see cref="DocxOptions.MaxPages"/>, as when blocks stand in one another again and again.</summary>
    TooMuchWork,

    /// <summary>The text of a barcode has a character this kind of code does not know, a wrong length or a wrong check digit.</summary>
    WrongBarcode,

    /// <summary>A block that draws itself cannot: see <see cref="CanvasSpace.Refuse"/>.</summary>
    CannotDraw,
}

/// <summary>What a Word file shows otherwise than the document asks.</summary>
public enum DocxChangeKind
{
    /// <summary>A character that no file can hold was left out or replaced, or no font of the document has it and Word will look for one.</summary>
    Character,

    /// <summary>A typeface has no bold or italic font, and Word will make one up.</summary>
    Font,

    /// <summary>A colour that can be seen through became the one it makes on white paper.</summary>
    Opacity,

    /// <summary>A size, a thickness or a height beyond what Word can have.</summary>
    Size,

    /// <summary>A height of lines set for a part of a paragraph, where Word has one for all of it.</summary>
    LineHeight,

    /// <summary>More than two lines were to stay together at the end of a page. Word keeps two.</summary>
    LinesTogether,

    /// <summary>The first line of an item of a list was to start further in, or there was no room for that.</summary>
    Indent,

    /// <summary>The corners of a frame are square.</summary>
    RoundedCorners,

    /// <summary>Widths that do not fit were made smaller.</summary>
    Width,

    /// <summary>The numbers of a list, of headings or of notes are plain text, because Word would count them otherwise or cannot count so many.</summary>
    Numbering,

    /// <summary>A watermark lies under the contents instead of over them.</summary>
    Watermark,

    /// <summary>What lies under the pages is left out. Word gets it when it is one picture or one drawing.</summary>
    Background,

    /// <summary>The language is not written as Word knows them, so the file does not say which it is.</summary>
    Language,

    /// <summary>Attached files are not in the Word file.</summary>
    Attachment,

    /// <summary>What fills a line is another character than was asked for, or it ends elsewhere, because the lines of a paragraph share their tab stops.</summary>
    Leader,

    /// <summary>A paragraph is longer than <see cref="Paragraph.MaxLines"/>. All of it is there.</summary>
    MaxLines,

    /// <summary>Numbers stand at the right edge instead of one under another. Word lines them up only with a comma or a full stop.</summary>
    LineUp,

    /// <summary>Words were to be divided in a part of a paragraph, where Word has one answer for all of it.</summary>
    Hyphenation,

    /// <summary>A table has its footer only at its end. On the other pages it is only in the PDF, because Word does not count what stands on a page.</summary>
    TableFooter,

    /// <summary>The heading of a group of rows does not come back at the top of the next page.</summary>
    GroupHeading,

    /// <summary>Which title of a section stands in a header or a footer is found by the rules of Word, which are a little different.</summary>
    RunningTitle,

    /// <summary>Blocks that were to run through columns stand in one, or the line between the columns is another.</summary>
    Columns,

    /// <summary>The margins of some pages change places, because they do so elsewhere in the document.</summary>
    Margins,

    /// <summary>A <see cref="Druk.Comment"/> stands in a header, a footer or a note, where Word has none.</summary>
    Comment,

    /// <summary>The number of pages of a part that starts anew is that of a section of Word, and the part has several.</summary>
    PageCount,
}

/// <summary>Something the file shows otherwise than the document asks.</summary>
/// <param name="Kind">What, for the program.</param>
/// <param name="Message">What, for people.</param>
public sealed record DocxChange(DocxChangeKind Kind, string Message)
{
    /// <summary>The first place in the document, such as <c>Body[4].Rows[17].Cells[3]</c>, if it is about a place.</summary>
    public string? Where { get; init; }

    /// <summary>How many times it came up.</summary>
    public int Count { get; init; } = 1;
}

/// <summary>A finished Word file or the reason there is none.</summary>
public abstract record DocxResult
{
    private DocxResult() { }

    /// <summary>The finished file.</summary>
    /// <param name="Bytes">The file.</param>
    /// <param name="Changes">What it shows otherwise than the document asks, each thing once. Sizes rounded to what Word counts in are not told, nor where pages end.</param>
    public sealed record Done(byte[] Bytes, IReadOnlyList<DocxChange> Changes) : DocxResult;

    /// <summary>The document was refused.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(DocxRejection Reason, string Message) : DocxResult
    {
        /// <summary>Where in the document, for the log, such as <c>Body[4].Rows[17].Cells[3]</c>, when a single place is to blame.</summary>
        public string? Where { get; init; }
    }
}
