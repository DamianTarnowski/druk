using Druk.Docx;
using Druk.Layout;
using Druk.Pdf;
using Druk.Typography;

namespace Druk.Svg;

/// <summary>
/// Draws a document whose pages are laid out already: each page when it is asked for, and fonts and pictures only once for all of them. For one thread at a time.
/// </summary>
internal sealed class SvgPress
{
    private readonly Drawn _drawn;
    private readonly SvgOptions _options;
    private readonly Dictionary<Font, GlyphPaths> _paths = [];
    private readonly Dictionary<Picture, (byte[] Bytes, string Kind)> _pictures = [];

    public SvgPress(Drawn drawn, Document document, SvgOptions options)
    {
        (_drawn, _options) = (drawn, options);
        (Title, Language) = (Metadata.Clean(document.Title).ReplaceLineEndings(" "), LineRules.IsLanguage(document.Language ?? "") ? document.Language! : "");
        (Fonts, Pictures, Opacities, Drawings) = drawn.Resources.All;
        Prefix = string.Concat((options.Prefix ?? "").Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'));
    }

    public string Title { get; }

    /// <summary>The language of the document, or nothing when it does not say or it is none.</summary>
    public string Language { get; }

    public string Prefix { get; }

    public int Count => _drawn.Sheets.Count;

    public IReadOnlyList<Sheet> Sheets => _drawn.Sheets;

    public SvgOptions Options => _options;

    public FontUse[] Fonts { get; }

    public Picture[] Pictures { get; }

    public double[] Opacities { get; }

    public Form[] Drawings { get; }

    /// <summary>The page, counted from 1, to which a link inside the document leads.</summary>
    public int PageOf(string target) => _drawn.Targets.GetValueOrDefault(target) + 1;

    public byte[] Outline(FontUse use, ushort slot)
    {
        if (!_paths.TryGetValue(use.Font, out var paths)) _paths[use.Font] = paths = new(use.Font);
        return paths.Of(use.Glyph(slot));
    }

    public (byte[] Bytes, string Kind) File(Picture picture)
    {
        if (!_pictures.TryGetValue(picture, out var file)) _pictures[picture] = file = PictureFile.Of(picture);
        return file;
    }

    /// <summary>One page, counted from 0.</summary>
    /// <param name="page">Which.</param>
    /// <param name="most">How many bytes it may take.</param>
    /// <param name="ct">Stops the work.</param>
    public byte[] Page(int page, long most, CancellationToken ct) => new SvgSheet(this, _drawn.Sheets[page], page + 1, most, ct).Draw();

    public static SvgResult Draw(Document document, SvgOptions options, CancellationToken ct)
    {
        var drawn = new Drawn();
        // Files inside a PDF have no place in a picture, so nobody asks whether they are right.
        var result = Press.Print(document with { Attachments = [] }, new() { MaxPages = options.MaxPages, Replacement = options.Replacement, ShowBlocks = options.ShowBlocks }, ct, drawn);
        if (result is not PdfResult.Done done) return Say((PdfResult.Rejected)result);
        try
        {
            if (options.Paper is { } paper) RefusedException.Check(paper.Opacity, "The opacity of the paper", 0, 1);
            var press = new SvgPress(drawn, document, options);
            var from = Math.Clamp(options.Pages.Start.GetOffset(press.Count), 0, press.Count);
            var to = Math.Clamp(options.Pages.End.GetOffset(press.Count), from, press.Count);
            var pages = new SvgPage[to - from];
            var left = options.MaxBytes;
            for (var i = 0; i < pages.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var setup = drawn.Sheets[from + i].Setup;
                pages[i] = new(from + i + 1, setup.Width, setup.Height, press.Page(from + i, left, ct));
                left -= pages[i].Bytes.Length;
            }
            return new SvgResult.Done(pages) { TotalPages = press.Count, Replaced = done.Replaced };
        }
        catch (RefusedException refusal)
        {
            return new SvgResult.Rejected(refusal.Reason, refusal.Message) { Where = refusal.Where };
        }
        catch (DamagedFontException damage)
        {
            return new SvgResult.Rejected(DocumentRejection.DamagedFont, damage.Message);
        }

        static SvgResult.Rejected Say(PdfResult.Rejected refusal) => new(refusal.Reason, refusal.Message) { Where = refusal.Where, Others = [.. refusal.Others.Select(Say)] };
    }
}
