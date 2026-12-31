using Druk.Fonts;
using Druk.Pages;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>Files that come from elsewhere, put together page by page: a letter on somebody's letterhead, and a file made of several with a stamp and page numbers.</summary>
public static class Together
{
    private static readonly Colour Ink = Colour.Hex("#1F5C4D"), Red = Colour.Hex("#B3261E");

    /// <summary>The letter on paper with a heading: one sheet for the first page and another for all that follow.</summary>
    public static PagesResult Letterhead() => Pages(Letter.Make() with { Page = Letter.Make().Page with { Margins = new(Mm(25), Mm(38), Mm(22), Mm(28)) } }).With(under: Paper()).ToPdf();

    /// <summary>An invoice, the first pages of a report and a page lying on its side, with a stamp on the first page and numbers on all.</summary>
    public static PagesResult Stamped()
    {
        PdfPages all = [.. Pages(Invoice.Make()), .. Pages(Report.Make())[..2], Pages(Specimen.Make([]))[0].Turned(90)];
        PdfPages stamped = [all[0].With(over: Stamp()), .. all[1..]];
        PdfPages numbered = [.. stamped.Select((page, i) => page.With(over: Number(i + 1, all.Count, page.Size)))];
        return numbered.ToPdf(new() { Title = "Invoice with its enclosures" });
    }

    /// <summary>
    /// What a lawyer hands in with a claim: papers of all sorts with one list of contents, a stamp on every page, and a bookmark for each. When the court takes only
    /// files of a certain size, there are several.
    /// </summary>
    public static BundleResult Enclosures(long? most = null) => new Bundle
    {
        Font = Liberation.Sans,
        Title = "Załączniki do pozwu",
        Language = "pl-PL",
        Words = new()
        {
            Stamp = page => $"Załącznik nr {page.Enclosure}, str. {page.Number} z {page.Count}",
            Contents = "Spis załączników", Number = "Nr", Name = "Załącznik", Pages = "Strony", Part = "Część",
            PartOf = (part, parts) => $"Część {part} z {parts}",
        },
        MaxBytes = most,
        Enclosures =
        [
            new("Regulamin warsztatu, trzecie wydanie, z cennikiem części zamiennych", Pages(Handbook.Make())),
            new("Faktura FV/2026/12/0147", Pages(Invoice.Make(60))),
            new("Odwołanie z 28 grudnia 2026 r.", Pages(Letter.Make())),
            new("Protokół oględzin turbiny", Pages(Inspection.Make())),
            new("Wyciąg z rachunku, skan leżący na boku", Pages(Statement.Make()).Turned(90)),
        ],
    }.ToPdf();

    /// <summary>The paper would come from a file of the company; here it is made on the spot.</summary>
    private static PdfPages Paper()
    {
        var name = new Paragraph(new Text("Kancelaria Pod Lipą", new() { Size = 17, Bold = true, Colour = Ink }));
        var line = new Rule(new(1.2, Ink));
        var foot = new Column(new Rule(new(0.5, Ink)), new Paragraph("ul. Lipowa 1, 96-300 Źródła Dolne  ·  kancelaria@example.com  ·  +48 600 000 000") { Align = Align.Centre }) { Gap = 4, Style = new() { Size = 8, Colour = Ink } };
        return Pages(new()
        {
            Font = Liberation.Sans,
            Page = new() { Margins = new(Mm(25), Mm(12), Mm(22), Mm(10)), FirstHeader = new Column(name, line) { Gap = 6 }, Header = line, Footer = foot },
            Body = [new Spacer(1), new PageBreak(), new Spacer(1)],
        });
    }

    /// <summary>A stamp is a page as well. Its upper left corner comes to the upper left corner of the page below, so its margins say where it goes.</summary>
    private static PdfPage Stamp() => Pages(new()
    {
        Font = Liberation.Sans,
        Page = new() { Margins = new(Mm(120), Mm(190), Mm(20), 0) },
        Body = [new Frame(new Column(new Paragraph(new Text("RECEIVED", new() { Size = 15, Bold = true })), "30 December 2026, no. 4417") { Gap = 2, Style = new() { Size = 9, Colour = Red } }) { Border = new(1.5, Red), Padding = 7 }],
    })[0];

    private static PdfPage Number(int number, int count, PageSize size) => Pages(new()
    {
        Font = Liberation.Sans,
        Page = new() { Width = size.Width, Height = size.Height, Margins = new(20, 20, 14, 8), Footer = new Paragraph($"{number} / {count}") { Align = Align.Right, Style = new() { Size = 8, Colour = Ink } } },
        Body = [new Spacer(1)],
    })[0];

    /// <summary>A document as pages that others can be put together with.</summary>
    private static PdfPages Pages(Document document) => document.ToPdf() is PdfResult.Done made && PdfPages.Open(made.Bytes) is OpenResult.Opened opened ? opened.Pages : throw new InvalidOperationException("The sample itself is wrong.");
}
