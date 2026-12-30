using System.Text;
using Druk.Pdf;
using Druk.Typography;
using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>Prints a document: lays it out, divides it into pages, draws them and writes the file.</summary>
internal sealed class Press
{
    private static readonly TextStyle Plain = new() { Size = 10, Bold = false, Italic = false, Colour = Colour.Black, LineHeight = 1.15, LetterSpacing = 0, Underline = false, Strike = false, Rise = 0 };

    private sealed record Page(PageSetup Setup, Block? Header, Block? Footer, double Top, Box? Body);

    private readonly Document _document;
    private readonly PdfOptions _options;
    private readonly Resources _resources = new();
    private readonly Shaper _shaper;
    private readonly Builder _builder;
    private readonly Builder.Around _around;
    private readonly Effort _effort;
    private int _anyPage = 8888; // headers are measured with a number no shorter than any real one, so that the real ones fit in the same lines

    private Press(Document document, PdfOptions options, CancellationToken ct)
    {
        (_document, _options) = (document, options);
        _effort = new(options.MaxPages, ct);
        _shaper = new(document, _resources, options, _effort);
        _builder = new(document, _shaper, _effort);
        _around = new(Shaper.Combine(document.Style with { Font = document.Style.Font ?? document.Font }, Plain), Align.Left);
    }

    public static PdfResult Print(Document document, PdfOptions options, CancellationToken ct)
    {
        try
        {
            return new Press(document, options, ct).Print(ct);
        }
        catch (RefusedException refusal)
        {
            return new PdfResult.Rejected(refusal.Reason, refusal.Message);
        }
        catch (DamagedFontException damage)
        {
            return new PdfResult.Rejected(PdfRejection.DamagedFont, damage.Message);
        }
    }

    private PdfResult.Done Print(CancellationToken ct)
    {
        var pages = Paginate(ct);
        for (var longest = 9999L; pages.Count > longest; longest = longest * 10 + 9)
        {
            _anyPage = (int)Math.Min(_anyPage * 10L + 8, int.MaxValue);
            _effort.Renew();
            pages = Paginate(ct);
        }
        var file = new PdfFile();
        int catalogue = file.Reserve(), tree = file.Reserve(), resources = file.Reserve();
        var numbers = new int[pages.Count];
        for (var i = 0; i < numbers.Length; i++) numbers[i] = file.Reserve();

        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        var bookmarks = new List<(int Level, string Title, string Target)>();
        var links = new List<(int Page, List<(Sides Area, string Target)> Links, string Dictionary)>();
        for (var i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var page = pages[i];
            var painter = Draw(page, i + 1, pages.Count);
            var content = file.AddStream("", painter.Operations);
            foreach (var (box, top) in painter.Starts)
            {
                var target = $"[{numbers[i]} 0 R /XYZ null {PdfFile.Number(page.Setup.Height - Math.Max(0, top - 6))} null]";
                if (box.Bookmark is { Title.Length: > 0 } bookmark) bookmarks.Add((bookmark.Level, bookmark.Title, target));
                if (box.Id is not { } id) continue;
                if (!places.TryAdd(id, i + 1)) throw new RefusedException(PdfRejection.WrongLink, $"Two blocks have the Id '{id}'.");
                targets[id] = target;
            }
            links.Add((i, painter.Links, $"<</Type /Page /Parent {tree} 0 R /MediaBox [0 0 {PdfFile.Number(page.Setup.Width)} {PdfFile.Number(page.Setup.Height)}] /Resources {resources} 0 R /Contents {content} 0 R" +
                (painter.Transparent ? " /Group <</S /Transparency /CS /DeviceRGB>>" : "")));
        }
        foreach (var (page, areas, dictionary) in links) file.Set(numbers[page], dictionary + Annotations(file, areas, targets, pages[page].Setup.Height) + ">>");
        file.Set(tree, $"<</Type /Pages /Count {numbers.Length} /Kids [{string.Join(' ', numbers.Select(number => $"{number} 0 R"))}]>>");
        _resources.Write(file, resources);

        var root = new StringBuilder($"<</Type /Catalog /Pages {tree} 0 R");
        if (!string.IsNullOrEmpty(_document.Language)) root.Append(" /Lang ").Append(PdfFile.TextString(_document.Language));
        if (!string.IsNullOrEmpty(_document.Title)) root.Append(" /ViewerPreferences <</DisplayDocTitle true>>");
        if (bookmarks.Count > 0) root.Append(" /Outlines ").Append(Outlines(file, bookmarks)).Append(" 0 R /PageMode /UseOutlines");
        if (_options.Standard != PdfStandard.Pdf17)
        {
            var profile = file.AddStream("/N 3", SrgbProfile.Bytes);
            root.Append($" /OutputIntents [<</Type /OutputIntent /S /GTS_PDFA1 /OutputConditionIdentifier (sRGB IEC61966-2.1) /Info (sRGB IEC61966-2.1) /DestOutputProfile {profile} 0 R>>]");
        }
        root.Append(" /Metadata ").Append(file.AddStream("/Type /Metadata /Subtype /XML", Metadata.Xmp(_document, _options.Standard), pack: false)).Append(" 0 R>>");
        file.Set(catalogue, root.ToString());
        return new(file.Finish(catalogue, file.Add(Metadata.Info(_document))), pages.Count, places, [.. _shaper.Replaced]);
    }

    private List<Page> Paginate(CancellationToken ct)
    {
        var pages = new List<Page>();
        var setup = _document.Page;
        for (var from = 0; from <= _document.Body.Count;)
        {
            var to = from;
            while (to < _document.Body.Count && _document.Body[to] is not PageBreak) to++;
            Section(setup, _document.Body.Skip(from).Take(to - from), pages, ct);
            if (to == _document.Body.Count) break;
            setup = ((PageBreak)_document.Body[to]).Page ?? setup;
            from = to + 1;
        }
        return pages;
    }

    private void Section(PageSetup setup, IEnumerable<Block> blocks, List<Page> pages, CancellationToken ct)
    {
        Check(setup.Width, "The width of the paper", 3);
        Check(setup.Height, "The height of the paper", 3);
        Builder.CheckSides(setup.Margins, "The margin of the page");
        Check(setup.Gap, nameof(PageSetup.Gap));
        var width = setup.Width - setup.Margins.Across;
        Box? rest = _builder.Build(new Column([.. blocks]) { Gap = _document.Gap }, width, _around);
        while (rest is not null)
        {
            ct.ThrowIfCancellationRequested();
            if (pages.Count >= _options.MaxPages) throw new RefusedException(PdfRejection.TooManyPages, $"The document has over {_options.MaxPages} pages.");
            var first = pages.Count == 0;
            var (header, footer) = (first ? setup.FirstHeader ?? setup.Header : setup.Header, first ? setup.FirstFooter ?? setup.Footer : setup.Footer);
            var above = Reserve(header, setup, width);
            var room = setup.Height - setup.Margins.Down - above - Reserve(footer, setup, width);
            if (room <= 0) throw new RefusedException(PdfRejection.TooLarge, "Margins, header and footer leave no room on the page.");
            var body = rest;
            if (rest.Height <= room + 0.01) rest = null;
            else
            {
                var cut = rest.Split(room, false) ?? rest.Split(room, true)
                    ?? throw new RefusedException(PdfRejection.TooLarge, FormattableString.Invariant($"Something on page {pages.Count + 1} cannot be divided and is higher than the {room:0} points there are."));
                (body, rest) = (cut.First, cut.Rest);
            }
            pages.Add(new(setup, header, footer, setup.Margins.Top + above, body));
        }
    }

    private double Reserve(Block? block, PageSetup setup, double width)
    {
        if (block is null) return 0;
        _shaper.Page = (_anyPage, _anyPage);
        var height = _builder.Build(block, width, _around).Height;
        _shaper.Page = null;
        return height > 0 ? height + setup.Gap : 0;
    }

    private Painter Draw(Page page, int number, int count)
    {
        var setup = page.Setup;
        var painter = new Painter(_resources, setup.Height);
        var width = setup.Width - setup.Margins.Across;
        if (setup.Watermark is { Over: false } under) DrawWatermark(painter, setup, under);
        _shaper.Page = (number, count);
        if (page.Header is { } header) painter.Place(_builder.Build(header, width, _around), setup.Margins.Left, setup.Margins.Top);
        if (page.Footer is { } footer)
        {
            var box = _builder.Build(footer, width, _around);
            painter.Place(box, setup.Margins.Left, setup.Height - setup.Margins.Bottom - box.Height);
        }
        _shaper.Page = null;
        if (page.Body is { } body) painter.Place(body, setup.Margins.Left, page.Top);
        if (setup.Watermark is { Over: true } over) DrawWatermark(painter, setup, over);
        return painter;
    }

    private void DrawWatermark(Painter painter, PageSetup setup, Watermark watermark)
    {
        var bold = (watermark.Style.Font ?? _around.Style.Font!).Pick(true, watermark.Style.Italic ?? _around.Style.Italic!.Value) is not null;
        var style = watermark.Style.Over(new() { Size = 60, Bold = bold, Colour = Colour.Grey(228), LineHeight = 1 });
        var shape = _shaper.Shape([watermark.Text.ReplaceLineEndings(" ")], Shaper.Combine(style, _around.Style));
        var line = shape.Break(double.PositiveInfinity, 0, false)[0];
        double x = setup.Width / 2, y = setup.Height / 2;
        painter.Turned(x, y, Check(watermark.Angle, "The angle of a watermark", -360, 360), () => shape.Draw(painter, line, Align.Left, x - line.Width / 2, y - line.Height / 2, line.Width));
    }

    private static string Annotations(PdfFile file, List<(Sides Area, string Target)> links, Dictionary<string, string> targets, double height)
    {
        if (links.Count == 0) return "";
        var text = new StringBuilder(" /Annots [");
        foreach (var (area, target) in links)
        {
            string action;
            if (!target.StartsWith('#')) action = $"/A <</S /URI /URI {PdfFile.Literal(target)}>>";
            else if (targets.TryGetValue(target[1..], out var place)) action = "/Dest " + place;
            else throw new RefusedException(PdfRejection.WrongLink, $"A link leads to '{target}', and no block has the Id '{target[1..]}'.");
            text.Append(file.Add($"<</Type /Annot /Subtype /Link /F 4 /Border [0 0 0] /Rect [{PdfFile.Number(area.Left)} {PdfFile.Number(height - area.Bottom)} {PdfFile.Number(area.Right)} {PdfFile.Number(height - area.Top)}] {action}>>")).Append(" 0 R ");
        }
        return text.Append(']').ToString();
    }

    /// <summary>Bookmarks as a tree: each goes under the nearest one before it that is more important.</summary>
    private static int Outlines(PdfFile file, List<(int Level, string Title, string Target)> bookmarks)
    {
        var numbers = new int[bookmarks.Count + 1]; // the root and then the bookmarks
        for (var i = 0; i < numbers.Length; i++) numbers[i] = file.Reserve();
        var parents = new int[numbers.Length];
        var children = new List<int>[numbers.Length];
        for (var i = 0; i < children.Length; i++) children[i] = [];
        for (var i = 1; i < numbers.Length; i++)
        {
            var parent = i - 1;
            while (parent > 0 && bookmarks[parent - 1].Level >= bookmarks[i - 1].Level) parent = parents[parent];
            parents[i] = parent;
            children[parent].Add(i);
        }
        string Kin(int i) => children[i].Count == 0 ? "" : $" /First {numbers[children[i][0]]} 0 R /Last {numbers[children[i][^1]]} 0 R";
        file.Set(numbers[0], $"<</Type /Outlines{Kin(0)} /Count {children[0].Count}>>");
        for (var i = 0; i < numbers.Length; i++)
            for (var j = 0; j < children[i].Count; j++)
            {
                var child = children[i][j];
                var (_, title, target) = bookmarks[child - 1];
                file.Set(numbers[child], $"<</Title {PdfFile.TextString(title)} /Parent {numbers[i]} 0 R /Dest {target}" +
                    (j > 0 ? $" /Prev {numbers[children[i][j - 1]]} 0 R" : "") + (j + 1 < children[i].Count ? $" /Next {numbers[children[i][j + 1]]} 0 R" : "") +
                    Kin(child) + (children[child].Count > 0 ? $" /Count -{children[child].Count}" : "") + ">>");
            }
        return numbers[0];
    }
}
