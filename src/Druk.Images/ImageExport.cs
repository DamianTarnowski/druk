using System.Text;
using Druk.Pixels;

namespace Druk;

/// <summary>Draws the pages of documents as pictures.</summary>
public static class ImageExport
{
    /// <summary>
    /// Draws the pages of the document as PNG pictures that look as the PDF does: for thumbnails, for previews where nothing can show a PDF, and for a language model to
    /// look at what it has written. The same document gives the same bytes everywhere.
    /// </summary>
    /// <param name="document">The document, the same one that <see cref="Document.ToPdf"/> prints.</param>
    /// <param name="options">How large, and which pages.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>
    /// The pages, or the reason there are none, which is the one for which <see cref="Document.ToPdf"/> gives no file, or that the pictures would be too large.
    /// <see cref="Document.Attachments"/> are not looked at. What a document says never causes an exception; only what you gave it to call can: a <see cref="List.Marker"/>,
    /// a <see cref="Table.Footer"/> or a <see cref="Canvas"/> of yours.
    /// </returns>
    public static ImageResult ToImages(this Document document, ImageOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return ImagePress.Draw(document, options ?? new(), ct);
    }

    /// <summary>
    /// Draws the first page alone, small. Of a long document only the beginning is laid out, unless the first page says something that depends on all of it, such as how
    /// many pages there are. So a mistake further on is not found here, and <see cref="ImageResult.Done.Count"/> may be unknown.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="width">Width of the picture in pixels.</param>
    /// <param name="ct">Stops the work.</param>
    public static ImageResult ToThumbnail(this Document document, int width = 300, CancellationToken ct = default) => document.ToThumbnail(new ImageOptions { Width = width }, ct);

    /// <inheritdoc cref="ToThumbnail(Document, int, CancellationToken)"/>
    /// <param name="document">The document.</param>
    /// <param name="options">How large, and on what. <see cref="ImageOptions.Pages"/> does not matter: it is the first one.</param>
    /// <param name="ct">Stops the work.</param>
    public static ImageResult ToThumbnail(this Document document, ImageOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(options);
        return ImagePress.First(document, options, ct);
    }
}

/// <summary>How to draw pages as pictures.</summary>
public sealed record ImageOptions
{
    /// <summary>
    /// Width of every picture in pixels; the height follows from the paper. Left out, <see cref="Dpi"/> says how large they are. On an A4 page small print can be read from
    /// about 1000, and 300 is enough for a thumbnail.
    /// </summary>
    public int? Width { get; init; }

    /// <summary>Pixels to an inch, when there is no <see cref="Width"/>. With 144 an A4 page is 1191 pixels wide.</summary>
    public double Dpi { get; init; } = 144;

    /// <summary>Which pages to draw, counted from 0 as in any list: <c>..3</c> are the first three. All unless set. Pages the document does not have are left out.</summary>
    public Range Pages { get; init; } = ..;

    /// <summary>What is behind everything: white paper. With nothing the picture lets through what is under it.</summary>
    public Colour? Paper { get; init; } = Colour.White;

    /// <summary>
    /// Whether <see cref="PageImage.Pixels"/> are kept, for writing a JPEG or a WebP file with another library. They take four bytes each, so pages need far more memory. A
    /// PNG file is then made only when somebody asks for it.
    /// </summary>
    public bool KeepPixels { get; init; }

    /// <summary>Character printed in place of one that no font has, as in <see cref="PdfOptions.Replacement"/>.</summary>
    public Rune? Replacement { get; init; }

    /// <summary>The most pages a document may have.</summary>
    public int MaxPages { get; init; } = 10_000;

    /// <summary>The most pixels one page may have. More are refused as <see cref="PdfRejection.TooLarge"/>.</summary>
    public int MaxPixelsPerPage { get; init; } = 40_000_000;

    /// <summary>The most pixels all pages together may have. More are refused as <see cref="PdfRejection.TooLarge"/>, before the first of them is drawn.</summary>
    public long MaxPixels { get; init; } = 1_000_000_000;
}

/// <summary>A page as a picture.</summary>
public sealed class PageImage
{
    private readonly byte[] _pixels;
    private byte[]? _png;

    internal PageImage(int number, int width, int height, byte[]? png, byte[] pixels) => (Number, Width, Height, _png, _pixels) = (number, width, height, png, pixels);

    /// <summary>Which page it is, counted from 1.</summary>
    public int Number { get; }

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    /// <summary>The page as a PNG file.</summary>
    public byte[] Png => _png ??= PngWriter.Write(Width, Height, _pixels);

    /// <summary>
    /// Red, green, blue and opacity of every pixel, a byte each, in sRGB, row by row from the top. Colours are as bright as they are, whatever the opacity. Nothing unless
    /// <see cref="ImageOptions.KeepPixels"/> was set.
    /// </summary>
    public ReadOnlyMemory<byte> Pixels => _pixels;
}

/// <summary>Pages drawn as pictures, or the reason there are none.</summary>
public abstract record ImageResult
{
    private ImageResult() { }

    /// <summary>The pages.</summary>
    /// <param name="Pages">Those that were asked for.</param>
    /// <param name="Count">How many the whole document has, or nothing when a thumbnail was made without laying out the rest.</param>
    /// <param name="Replaced">Characters no font had, drawn as <see cref="ImageOptions.Replacement"/>.</param>
    public sealed record Done(IReadOnlyList<PageImage> Pages, int? Count, IReadOnlyList<Rune> Replaced) : ImageResult;

    /// <summary>The document was refused.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(PdfRejection Reason, string Message) : ImageResult
    {
        /// <summary>Where in the document, for the log, such as <c>Body[4].Rows[17].Cells[3]</c>, when a single place is to blame.</summary>
        public string? Where { get; init; }

        /// <summary>What else is wrong, as far as it was found.</summary>
        public IReadOnlyList<Rejected> Others { get; init; } = [];
    }
}
