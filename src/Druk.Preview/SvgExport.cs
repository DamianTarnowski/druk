using System.Text;

namespace Druk;

/// <summary>Draws the pages of documents as SVG.</summary>
public static class SvgExport
{
    /// <summary>
    /// Draws the pages of the document as SVG pictures that look as the PDF does, for showing them in a browser without a viewer, for thumbnails and for previews.
    /// Letters are shapes, so they look the same on every computer. The same document gives the same bytes everywhere.
    /// </summary>
    /// <param name="document">The document, the same one that <see cref="Document.ToPdf"/> prints.</param>
    /// <param name="options">Which pages, and what is on them.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>
    /// The pages, or the reason there are none, which is the one for which <see cref="Document.ToPdf"/> gives no file. <see cref="Document.Attachments"/> are not looked at. What a document says never causes an exception;
    /// only what you gave it to call can: a <see cref="List.Marker"/>, a <see cref="Table.Footer"/> or a <see cref="Canvas"/> of yours.
    /// </returns>
    public static SvgResult ToSvg(this Document document, SvgOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Svg.SvgPress.Draw(document, options ?? new(), ct);
    }
}

/// <summary>How to draw pages as SVG.</summary>
public sealed record SvgOptions
{
    /// <summary>Which pages to draw, counted from 0 as in any list: <c>..1</c> is only the first, for a thumbnail. All unless set. Pages the document does not have are left out.</summary>
    public Range Pages { get; init; } = ..;

    /// <summary>
    /// Whether the words lie over their letters, where nobody sees them, so that they can be selected, copied and found. Without them a page is smaller, which is enough
    /// for a thumbnail.
    /// </summary>
    public bool Text { get; init; } = true;

    /// <summary>What is behind everything: white paper. With nothing the page lets through what is under it.</summary>
    public Colour? Paper { get; init; } = Colour.White;

    /// <summary>
    /// What the names inside the pictures start with, letters and digits. Pages of one document put into one web page keep out of one another's way by themselves; give
    /// each document its own when there are more. A page is called <c>page-1</c> after it, and that is where links inside the document lead.
    /// </summary>
    public string Prefix { get; init; } = "";

    /// <summary>Character printed in place of one that no font has, as in <see cref="PdfOptions.Replacement"/>.</summary>
    public Rune? Replacement { get; init; }

    /// <summary>The most pages a document may have.</summary>
    public int MaxPages { get; init; } = 10_000;

    /// <summary>The most bytes that all the pictures together may take. A photo is in every page that shows it, so they can be far larger than the PDF.</summary>
    public long MaxBytes { get; init; } = 512 * 1024 * 1024;

    /// <summary>
    /// Draws a thin line around every block, as <see cref="PdfOptions.ShowBlocks"/> does, and lays over it an area of the class <c>druk-block</c> whose title says where in
    /// the document the block is and its <see cref="Block.Id"/>: <c>Body[3].Rows[2].Cells[0] #total</c>.
    /// </summary>
    public bool ShowBlocks { get; init; }
}

/// <summary>A page as an SVG 1.1 picture that needs nothing beside it.</summary>
public sealed class SvgPage
{
    internal SvgPage(int number, double width, double height, byte[] bytes) => (Number, Width, Height, Bytes) = (number, width, height, bytes);

    /// <summary>Which page it is, counted from 1.</summary>
    public int Number { get; }

    /// <summary>Width of the paper in points.</summary>
    public double Width { get; }

    /// <summary>Height of the paper in points.</summary>
    public double Height { get; }

    /// <summary>The file, in UTF-8.</summary>
    public byte[] Bytes { get; }

    /// <summary>The same as text, ready to be put into HTML.</summary>
    public override string ToString() => Encoding.UTF8.GetString(Bytes);
}

/// <summary>Pages drawn as SVG, or the reason there are none.</summary>
public abstract record SvgResult
{
    private SvgResult() { }

    /// <summary>The pages.</summary>
    /// <param name="Pages">Those that were asked for.</param>
    public sealed record Done(IReadOnlyList<SvgPage> Pages) : SvgResult
    {
        /// <summary>How many the whole document has.</summary>
        public int TotalPages { get; init; }

        /// <summary>Characters no font had, drawn as <see cref="SvgOptions.Replacement"/>.</summary>
        public IReadOnlyList<Rune> Replaced { get; init; } = [];
    }

    /// <summary>The document was refused.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(DocumentRejection Reason, string Message) : SvgResult
    {
        /// <summary>Where in the document, for the log, such as <c>Body[4].Rows[17].Cells[3]</c>, when a single place is to blame.</summary>
        public string? Where { get; init; }

        /// <summary>What else is wrong, as far as it was found.</summary>
        public IReadOnlyList<Rejected> Others { get; init; } = [];
    }
}
