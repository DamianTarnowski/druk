using System.Collections;
using System.Runtime.CompilerServices;

namespace Druk.Pages;

/// <summary>How to open a file.</summary>
public sealed record OpenOptions
{
    /// <summary>The password of the reader or of the owner. A file that everybody may read but not change opens without one.</summary>
    public string? Password { get; init; }

    /// <summary>Without the password, because text like this ends up in logs.</summary>
    public override string ToString() => $"{nameof(OpenOptions)} {{ {nameof(Password)} = {(Password is null ? "null" : "***")} }}";
}

/// <summary>What the new file says about itself.</summary>
public sealed record PagesOptions
{
    /// <summary>Title, shown in the window of the reader. Without one it shows the name of the file.</summary>
    public string? Title { get; init; }
}

/// <summary>The size of a page as one sees it, cropped and turned, in points.</summary>
/// <param name="Width">From left to right.</param>
/// <param name="Height">From top to bottom.</param>
public readonly record struct PageSize(double Width, double Height);

/// <summary>
/// Pages of PDF files, from one or from many. A list that never changes: taking some of them, turning them or putting a stamp on them gives new ones, and
/// nothing is copied until <see cref="ToPdf"/>. Lists are put together as any others: <c>PdfPages all = [.. invoice, .. scan[2..5], letter[0].Turned(90)];</c>.
/// The same pages give the same bytes on every machine. They may be used from several threads at once.
/// </summary>
[CollectionBuilder(typeof(PdfPages), nameof(Of))]
public sealed class PdfPages : IReadOnlyList<PdfPage>
{
    private readonly PdfPage[] _pages;

    private PdfPages(PdfPage[] pages) => _pages = pages;

    /// <summary>How many there are.</summary>
    public int Count => _pages.Length;

    /// <summary>A page, counted from 0.</summary>
    public PdfPage this[int index] => _pages[index];

    /// <summary>Some of them in a row: <c>pages[2..5]</c>.</summary>
    public PdfPages this[Range range] => new(_pages[range]);

    /// <summary>
    /// Opens a PDF. Files that programs and people have damaged open as well, as long as pages can be found in them. What a file holds never causes an
    /// exception.
    /// </summary>
    /// <param name="file">The file. It is not copied, so leave it as it is while its pages are in use.</param>
    /// <param name="options">The password.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>Its pages, or the reason there are none.</returns>
    public static OpenResult Open(ReadOnlyMemory<byte> file, OpenOptions? options = null, CancellationToken ct = default)
    {
        try
        {
            var source = Source.Open(file, options?.Password, new(Work.For(file.Length), ct));
            var pages = new PdfPage[source.Pages.Count];
            for (var i = 0; i < pages.Length; i++) pages[i] = new(source, i);
            return new OpenResult.Opened(new(pages)) { Repaired = source.Repaired, Encrypted = source.IsLocked, Restricted = source.Restricted };
        }
        catch (StoppedException stopped)
        {
            return new OpenResult.Rejected(stopped.Reason, stopped.Message);
        }
        catch (Layout.RefusedException) // a buffer cannot hold more than 2 GB
        {
            return new OpenResult.Rejected(PagesRejection.TooMuchWork, "The file has data that open up to over 2 GB.");
        }
    }

    /// <summary>These pages as a list. It is what a collection expression calls.</summary>
    public static PdfPages Of(params ReadOnlySpan<PdfPage> pages)
    {
        foreach (var page in pages) ArgumentNullException.ThrowIfNull(page, nameof(pages));
        return new(pages.ToArray());
    }

    /// <summary>A single page as a list.</summary>
    public static implicit operator PdfPages(PdfPage page) => Of(page);

    /// <summary>The pages of several files, one file after another.</summary>
    public static PdfPages Join(params IEnumerable<PdfPages> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return [.. files.SelectMany(file => file)];
    }

    /// <summary>All pages turned, see <see cref="PdfPage.Turned"/>.</summary>
    public PdfPages Turned(int degrees) => [.. _pages.Select(page => page.Turned(degrees))];

    /// <summary>
    /// Every page with others on top of it or beneath it, see <see cref="PdfPage.With"/>: the first with the first, the second with the second. When there are
    /// fewer of them, the last one serves all pages that are left. So one stamp goes on every page, a letterhead of two sheets has its second one from page 2 on,
    /// and page numbers come from a document with as many pages.
    /// </summary>
    /// <param name="over">Drawn over the pages, such as a stamp or page numbers.</param>
    /// <param name="under">Drawn under the pages, such as a letterhead.</param>
    public PdfPages With(PdfPages? over = null, PdfPages? under = null)
    {
        return new([.. _pages.Select((page, i) => page.With(Pick(over, i), Pick(under, i)))]);

        static PdfPage? Pick(PdfPages? pages, int index) => pages is { Count: > 0 } ? pages[Math.Min(index, pages.Count - 1)] : null;
    }

    /// <summary>
    /// Writes the pages as a new PDF, with the links and bookmarks between them. It is plain PDF 1.7, whatever the files were: see <see cref="PagesLoss"/> for what
    /// stays behind.
    /// </summary>
    /// <param name="options">What the file says about itself.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>The file, or the reason there is none.</returns>
    public PagesResult ToPdf(PagesOptions? options = null, CancellationToken ct = default)
    {
        if (Count == 0) return new PagesResult.Rejected(PagesRejection.NoPages, "There are no pages to write.");
        try
        {
            return new Binder(_pages, ct).Bind(options ?? new());
        }
        catch (StoppedException stopped)
        {
            return new PagesResult.Rejected(stopped.Reason, stopped.Message);
        }
        catch (Layout.RefusedException refused) // by the part of Druk that writes files
        {
            return new PagesResult.Rejected(PagesRejection.TooLarge, refused.Message);
        }
    }

    /// <inheritdoc/>
    public IEnumerator<PdfPage> GetEnumerator() => ((IEnumerable<PdfPage>)_pages).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A page of a PDF file, perhaps turned or with others on it.</summary>
public sealed class PdfPage
{
    /// <summary>A page over or under another one, how that one was turned when it came there, and how much larger the first is drawn than it is.</summary>
    internal readonly record struct Layer(PdfPage Page, int Turn, double Scale = 1);

    internal PdfPage(Source source, int index) : this(source, index, source.Pages[index].Turn, [], []) { }

    private PdfPage(Source source, int index, int turn, Layer[] under, Layer[] over)
    {
        (Source, Index, Turn, Under, Over) = (source, index, turn, under, over);
        var (crop, unit) = (Leaf.Crop, Leaf.Unit);
        Size = Turn % 180 == 0 ? new(crop.Width * unit, crop.Height * unit) : new(crop.Height * unit, crop.Width * unit);
        Depth = 1 + under.Concat(over).Select(layer => layer.Page.Depth).DefaultIfEmpty().Max();
    }

    internal Source Source { get; }

    internal int Index { get; }

    internal Leaf Leaf => Source.Pages[Index];

    internal int Turn { get; }

    /// <summary>What is drawn before the page itself, the lowest first.</summary>
    internal Layer[] Under { get; }

    /// <summary>What is drawn after it, the lowest first.</summary>
    internal Layer[] Over { get; }

    /// <summary>How many pages lie in one another here.</summary>
    internal int Depth { get; }

    /// <summary>Adds the files it comes from, with those of the pages that lie on it.</summary>
    internal void Files(HashSet<Source> files, HashSet<PdfPage> met)
    {
        if (!met.Add(this)) return;
        files.Add(Source);
        foreach (var layer in Under) layer.Page.Files(files, met);
        foreach (var layer in Over) layer.Page.Files(files, met);
    }

    /// <summary>Its size as one sees it.</summary>
    public PageSize Size { get; }

    /// <summary>The page turned with the clock, along with everything on it.</summary>
    /// <param name="degrees">A multiple of 90, less than 0 for turning it the other way.</param>
    /// <exception cref="ArgumentOutOfRangeException">It is not a multiple of 90.</exception>
    public PdfPage Turned(int degrees)
    {
        if (degrees % 90 != 0) throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "A page can be turned only by a multiple of 90 degrees.");
        return new(Source, Index, (Turn + degrees % 360 + 360) % 360, Under, Over);
    }

    /// <summary>
    /// The page with another one on top of it or beneath it. The upper left corners of both, as one sees them, come together, and nothing is enlarged or made
    /// smaller, so a stamp is best made for the <see cref="Size"/> of its page. Links of the other page work; its notes and fields become part of the picture.
    /// Beneath a page that paints its whole paper white, as scans do, nothing can be seen.
    /// </summary>
    /// <param name="over">Drawn over everything that is there.</param>
    /// <param name="under">Drawn under everything that is there.</param>
    /// <exception cref="ArgumentException">Over a hundred pages lie in one another.</exception>
    public PdfPage With(PdfPage? over = null, PdfPage? under = null)
    {
        if (Math.Max(over?.Depth ?? 0, under?.Depth ?? 0) > 100) throw new ArgumentException("Over a hundred pages lie in one another.");
        return new(Source, Index, Turn, under is null ? Under : [new(under, Turn), .. Under], over is null ? Over : [.. Over, new(over, Turn)]);
    }

    /// <summary>The page with another one over it that is drawn larger or smaller than it is.</summary>
    internal PdfPage Stamped(PdfPage over, double scale) => new(Source, Index, Turn, Under, [.. Over, new(over, Turn, scale)]);
}
