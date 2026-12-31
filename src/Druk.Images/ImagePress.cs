using Druk.Layout;
using Druk.Typography;

namespace Druk.Pixels;

using Area = Druk.Vector.Area;

/// <summary>Draws a document whose pages are laid out already, and keeps what they share: letters and pictures.</summary>
internal sealed class ImagePress
{
    private const int Largest = 30_000; // pixels along a side

    private readonly Drawn _drawn;
    private readonly ImageOptions _options;
    private readonly Effort _effort;

    private ImagePress(Drawn drawn, ImageOptions options, Effort effort)
    {
        (_drawn, _options, _effort) = (drawn, options, effort);
        (Fonts, Pictures, Opacities, Drawings) = drawn.Resources.All;
        Letters = new(effort);
    }

    public FontUse[] Fonts { get; }

    public Picture[] Pictures { get; }

    public double[] Opacities { get; }

    public Form[] Drawings { get; }

    public Letters Letters { get; }

    private readonly Dictionary<(Picture, int, int), Bitmap> _bitmaps = [];
    private long _held; // pixels of all of them

    /// <summary>A picture as large as it has to be, or somewhat larger. One that comes back on every page is read once.</summary>
    public Bitmap Bitmap(Picture picture, double wide, double high)
    {
        const long Most = 32_000_000;
        var key = (picture, (int)Math.Min(1e9, Math.Ceiling(wide)), (int)Math.Min(1e9, Math.Ceiling(high)));
        if (_bitmaps.TryGetValue(key, out var known)) return known;
        if (_held > Most)
        {
            _bitmaps.Clear();
            _held = 0;
        }
        var made = Pixels.Bitmap.Read(picture, key.Item2, key.Item3, _effort);
        _held += made.Pixels.Length;
        return _bitmaps[key] = made;
    }

    public static ImageResult Draw(Document document, ImageOptions options, CancellationToken ct)
    {
        var drawn = new Drawn();
        // Files inside a PDF have no place in a picture, so nobody asks whether they are right.
        var result = Press.Print(document with { Attachments = [] }, new() { MaxPages = options.MaxPages, Replacement = options.Replacement }, ct, drawn);
        if (result is not PdfResult.Done done) return Say((PdfResult.Rejected)result);
        try
        {
            return new ImageResult.Done(Paint(drawn, options, options.Pages, ct), drawn.Sheets.Count, done.Replaced);
        }
        catch (RefusedException refusal)
        {
            return new ImageResult.Rejected(refusal.Reason, refusal.Message) { Where = refusal.Where };
        }
        catch (DamagedFontException damage)
        {
            return new ImageResult.Rejected(PdfRejection.DamagedFont, damage.Message);
        }

        static ImageResult.Rejected Say(PdfResult.Rejected refusal) => new(refusal.Reason, refusal.Message) { Where = refusal.Where, Others = [.. refusal.Others.Select(Say)] };
    }

    /// <summary>The first page alone. As much of the document is laid out as it takes for the page to be what it is in the whole of it.</summary>
    public static ImageResult First(Document document, ImageOptions options, CancellationToken ct) => Draw(document, options with { Pages = ..1 }, ct);

    private static PageImage[] Paint(Drawn drawn, ImageOptions options, Range pages, CancellationToken ct)
    {
        if (options.Paper is { } paper) RefusedException.Check(paper.Opacity, "The opacity of the paper", 0, 1);
        int count = drawn.Sheets.Count, from = Math.Clamp(pages.Start.GetOffset(count), 0, count), to = Math.Clamp(pages.End.GetOffset(count), from, count);
        var sizes = new (int Width, int Height)[to - from];
        long all = 0;
        for (var i = 0; i < sizes.Length; i++)
        {
            var (width, height) = sizes[i] = Size(drawn.Sheets[from + i].Setup, options);
            var pixels = (long)width * height;
            all += pixels;
            if (pixels > options.MaxPixelsPerPage || width > Largest || height > Largest)
                throw new RefusedException(PdfRejection.TooLarge, $"Page {from + i + 1} would have {width} x {height} pixels. A page may have {options.MaxPixelsPerPage} of them ({nameof(ImageOptions)}.{nameof(ImageOptions.MaxPixelsPerPage)}) and {Largest} along a side.");
            if (all > options.MaxPixels) throw new RefusedException(PdfRejection.TooLarge, $"The pages have over {options.MaxPixels} pixels together. Draw fewer of them at once, or allow more with {nameof(ImageOptions)}.{nameof(ImageOptions.MaxPixels)}.");
        }

        // Each pixel may be painted over some two hundred times, on average, and a small picture somewhat more often.
        var effort = new Effort((int)Math.Min(int.MaxValue, 2000 + all / 1000), ct);
        var press = new ImagePress(drawn, options, effort);
        var made = new PageImage[sizes.Length];
        uint[] kept = [];
        for (var i = 0; i < made.Length; i++) made[i] = press.Paint(from + i, sizes[i].Width, sizes[i].Height, effort, ref kept);
        return made;
    }

    private static (int Width, int Height) Size(PageSetup setup, ImageOptions options)
    {
        double width = options.Width is { } wanted ? RefusedException.Check(wanted, nameof(ImageOptions.Width), 1, Largest) : setup.Width * RefusedException.Check(options.Dpi, nameof(ImageOptions.Dpi), 1, 10_000) / 72;
        var height = width / setup.Width * setup.Height;
        return (Whole(width), Whole(height));

        static int Whole(double size) => (int)Math.Clamp(Math.Floor(size + 0.5), 1, 1_000_000);
    }

    private PageImage Paint(int page, int width, int height, Effort effort, ref uint[] pixels)
    {
        if (pixels.Length != width * height) pixels = new uint[width * height];
        var paper = _options.Paper is { } colour ? Ink.Of(colour, Ink.Opacity(colour.Opacity)) : 0;
        pixels.AsSpan().Fill(paper);
        var (sheet, setup) = (_drawn.Sheets[page], _drawn.Sheets[page].Setup);
        double across = width / setup.Width, down = height / setup.Height;
        try
        {
            new PagePainter(this, effort, Math.Max(64_000_000, 4L * width * height)).Paint(sheet.Operations, new(new(0, 0, width, height), pixels), new(across, 0, 0, -down, 0, down * Rounding(setup.Height)));
        }
        catch (RefusedException refusal) when (refusal.Reason == PdfRejection.TooMuchWork)
        {
            throw new RefusedException(PdfRejection.TooMuchWork, $"There is far too much to paint on page {page + 1}.");
        }
        if (paper >> 24 < 255) Ink.Brighten(pixels);
        return _options.KeepPixels ? new(page + 1, width, height, null, Ink.Bytes(pixels)) : new(page + 1, width, height, PngWriter.Write(width, height, pixels), []);

        static double Rounding(double height) => Pdf.Rounding.To(height, 2); // as the file says it
    }
}
