namespace Druk;

/// <summary>What kind of PDF to write.</summary>
public enum PdfStandard
{
    /// <summary>Plain PDF 1.7.</summary>
    Pdf17,

    /// <summary>PDF/A-2b (ISO 19005-2), for archives: looks the same in fifty years.</summary>
    PdfA2b,

    /// <summary>PDF/A-2u: as PDF/A-2b, and all text can be found and copied.</summary>
    PdfA2u,

    /// <summary>PDF/A-3b (ISO 19005-3): as PDF/A-2b, and any files may be attached.</summary>
    PdfA3b,

    /// <summary>PDF/A-3u: as PDF/A-2u, and any files may be attached.</summary>
    PdfA3u,

    /// <summary>PDF/A-2a: as PDF/A-2u, with everything <see cref="PdfOptions.Accessible"/> brings.</summary>
    PdfA2a,

    /// <summary>PDF/A-3a: as PDF/A-3u, with everything <see cref="PdfOptions.Accessible"/> brings.</summary>
    PdfA3a,
}

/// <summary>How to write the file.</summary>
public sealed record PdfOptions
{
    /// <summary>The kind of PDF.</summary>
    public PdfStandard Standard { get; init; }

    /// <summary>
    /// Whether the file says what everything in it is - headings, paragraphs, lists, tables with their header cells, links and pictures - in the order to read
    /// them, so that people who cannot see the page can hear it and find their way (PDF/UA-1, ISO 14289-1). The document then needs a <see cref="Document.Title"/>,
    /// a <see cref="Document.Language"/> and a description of every picture; without them it is refused as <see cref="DocumentRejection.NotAccessible"/>. Headers,
    /// footers and watermarks are not read, so nothing should be said only there. PDF/A-2a and 3a always have it.
    /// </summary>
    public bool Accessible { get; init; }

    internal bool IsAccessible => Accessible || Standard is PdfStandard.PdfA2a or PdfStandard.PdfA3a;

    /// <summary>
    /// Character printed in place of one that no font has. Left out, such a document is refused, so that a name never loses a letter without anybody knowing.
    /// What was replaced is in <see cref="PdfResult.Done.Replaced"/>.
    /// </summary>
    public System.Text.Rune? Replacement { get; init; }

    /// <summary>The most pages a document may have.</summary>
    public int MaxPages { get; init; } = 10_000;

    /// <summary>
    /// Whether this is the version that goes out. Then a document is refused as <see cref="DocumentRejection.NotFinal"/> while a <see cref="Blank"/> in it is not filled in
    /// or a <see cref="TextChange"/> or a <see cref="Comment"/> is left.
    /// </summary>
    public bool Final { get; init; }

    /// <summary>Draws a thin line around every block, to see while a template is being made why the page looks as it does.</summary>
    public bool ShowBlocks { get; init; }

    /// <summary>Whether the reader opens the file with the list of its bookmarks beside the page.</summary>
    public bool ShowBookmarks { get; init; }

    /// <summary>
    /// Without this password nobody opens the file: it is encrypted with AES-256, which every program of the last ten years reads. A short password can be guessed by a
    /// machine that tries them all; twelve letters picked by chance cannot. PDF/A does not allow one.
    /// </summary>
    public string? Password { get; init; }

    /// <summary>Everything but the password, so that it does not get into a log.</summary>
    public override string ToString() =>
        $"{nameof(PdfOptions)} {{ {nameof(Standard)} = {Standard}, {nameof(Accessible)} = {Accessible}, {nameof(Replacement)} = {Replacement}, {nameof(MaxPages)} = {MaxPages}, {nameof(Final)} = {Final}, {nameof(ShowBlocks)} = {ShowBlocks}, {nameof(ShowBookmarks)} = {ShowBookmarks}, {nameof(Password)} = {(Password is null ? "" : "***")} }}";
}

/// <summary>Why a document was refused, by whatever was to print, draw or write it. Word looks for letters and divides pages itself, so what only paper stands in the way of is no reason there.</summary>
public enum DocumentRejection
{
    /// <summary>No font has one of the characters.</summary>
    MissingCharacter,

    /// <summary>A typeface has no bold or italic font, and the text asks for it, or there is no typeface at all.</summary>
    MissingFont,

    /// <summary>A font turned out to be damaged.</summary>
    DamagedFont,

    /// <summary>Something that cannot be divided is higher or wider than the page has room for, or the file or a picture would be larger than it may be.</summary>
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

    /// <summary>More pages than <see cref="PdfOptions.MaxPages"/>.</summary>
    TooManyPages,

    /// <summary>Far more to lay out than fits on <see cref="PdfOptions.MaxPages"/>, as when blocks stand in one another again and again.</summary>
    TooMuchWork,

    /// <summary>An attached file has no proper name or type, two have the same name, or the kind of PDF does not allow it.</summary>
    WrongAttachment,

    /// <summary>The text of a barcode has a character this kind of code does not know, a wrong length or a wrong check digit.</summary>
    WrongBarcode,

    /// <summary>A block that draws itself, such as a chart, cannot be drawn as it is. See <see cref="CanvasSpace.Refuse"/>.</summary>
    CannotDraw,

    /// <summary>The <see cref="PdfOptions.Password"/> is empty, too long or hard to type, or the kind of PDF does not allow one.</summary>
    WrongPassword,

    /// <summary>The text has letters that Druk cannot set, whatever font there is: they run from right to left, as in Hebrew, or change beside one another, as in Arabic and Hindi.</summary>
    UnknownScript,

    /// <summary>Something is missing that people who cannot see the page need: a title, a language or what a picture shows. Only when the file is to be <see cref="PdfOptions.Accessible"/>.</summary>
    NotAccessible,

    /// <summary>Something is left that belongs to work on the document: a <see cref="Blank"/>, a <see cref="TextChange"/> or a <see cref="Comment"/>. Only when it is to be <see cref="PdfOptions.Final"/>.</summary>
    NotFinal,
}

/// <summary>Where something stands on the paper, in points from the left and the top edge.</summary>
/// <param name="Page">The page, counted from 1.</param>
/// <param name="Left">How far from the left edge of the paper it starts.</param>
/// <param name="Top">How far from the top edge of the paper it starts.</param>
/// <param name="Width">How wide its place is. What is in it may be narrower.</param>
/// <param name="Height">How high it is.</param>
public readonly record struct Area(int Page, double Left, double Top, double Width, double Height);

/// <summary>A finished PDF or the reason there is none. A document that cannot be printed is an ordinary outcome here, not an exception.</summary>
public abstract record PdfResult
{
    private PdfResult() { }

    /// <summary>The finished PDF.</summary>
    /// <param name="Bytes">The file.</param>
    /// <param name="Pages">How many pages it has.</param>
    public sealed record Done(byte[] Bytes, int Pages) : PdfResult
    {
        /// <summary>The page, counted from 1, on which each block with an <see cref="Block.Id"/> starts.</summary>
        public IReadOnlyDictionary<string, int> Places { get; init; } = new Dictionary<string, int>();

        /// <summary>Characters no font had, printed as <see cref="PdfOptions.Replacement"/>.</summary>
        public IReadOnlyList<System.Text.Rune> Replaced { get; init; } = [];

        /// <summary>
        /// Where each block with an <see cref="Block.Id"/> stands: one area on every page it reaches, in their order. With it a test can say that the total is on
        /// the page of the last item, and a program can put a stamp or a signature where the document left room for it.
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyList<Area>> Areas { get; init; } = new Dictionary<string, IReadOnlyList<Area>>();

        /// <summary>
        /// Where text was left out because a paragraph had more than its <see cref="Paragraph.MaxLines"/>, such as <c>Body[4].Rows[17].Cells[3]</c>. With it a test can say
        /// that no name was cut, and a program can write to the log that one was.
        /// </summary>
        public IReadOnlyList<string> Shortened { get; init; } = [];
    }

    /// <summary>The document was refused.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(DocumentRejection Reason, string Message) : PdfResult
    {
        /// <summary>
        /// Where in the document, for the log, such as <c>Body[4].Rows[17].Cells[3]</c>. The way ends at the last list, and there is none when no single block is
        /// to blame.
        /// </summary>
        public string? Where { get; init; }

        /// <summary>What else is wrong, as far as it was found: a block with a mistake is passed over and the others are looked at, until there are about twenty mistakes.</summary>
        public IReadOnlyList<Rejected> Others { get; init; } = Fixed<Rejected>.Empty;
    }
}
