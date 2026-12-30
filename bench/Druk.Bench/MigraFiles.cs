using MigraDoc.DocumentObjectModel;
using Table = MigraDoc.DocumentObjectModel.Tables.Table;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace Bench;

/// <summary>The same contents laid out with MigraDoc, without the QR code, which it does not draw itself.</summary>
internal static class MigraFiles
{
    private sealed class Resolver : IFontResolver
    {
        public byte[] GetFont(string name)
        {
            using var stream = DrukFiles.Font(name);
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            return data;
        }

        public FontResolverInfo ResolveTypeface(string family, bool bold, bool italic) => new("LiberationSans-" + (bold ? "Bold" : italic ? "Italic" : "Regular"));
    }

    static MigraFiles() => GlobalFontSettings.FontResolver = new Resolver();

    private static (MigraDoc.DocumentObjectModel.Document Document, Section Section) Start(double margin)
    {
        var document = new MigraDoc.DocumentObjectModel.Document();
        document.Styles[StyleNames.Normal]!.Font.Name = "Liberation Sans";
        document.Styles[StyleNames.Normal]!.Font.Size = 9.5;
        var section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromMillimeter(margin);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromMillimeter(margin + 8);
        var footer = section.Footers.Primary.AddParagraph("Strona ");
        footer.Format.Alignment = ParagraphAlignment.Right;
        footer.AddPageField();
        footer.AddText(" z ");
        footer.AddNumPagesField();
        return (document, section);
    }

    private static byte[] Render(MigraDoc.DocumentObjectModel.Document document)
    {
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream);
        return stream.ToArray();
    }

    private static Table AddTable(Section section, double[] widths, string[] titles, Func<int, bool> right, Color background, Color ink)
    {
        var table = section.AddTable();
        table.TopPadding = table.BottomPadding = 3;
        table.LeftPadding = table.RightPadding = 4;
        for (var c = 0; c < widths.Length; c++) table.AddColumn(widths[c]).Format.Alignment = right(c) ? ParagraphAlignment.Right : ParagraphAlignment.Left;
        table.Borders.Bottom.Width = 0.4;
        table.Borders.Bottom.Color = new(210, 210, 210);
        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Shading.Color = background;
        header.Format.Font.Bold = true;
        header.Format.Font.Color = ink;
        for (var c = 0; c < titles.Length; c++) header.Cells[c].AddParagraph(titles[c]);
        return table;
    }

    public static byte[] Invoice()
    {
        var (document, section) = Start(16);
        var rows = Druk.Samples.Invoice.Items(30);
        var title = section.AddParagraph("Faktura VAT");
        title.Format.Font.Size = 22;
        title.Format.Font.Bold = true;
        title.Format.Font.Color = new(31, 95, 168);
        section.AddParagraph("nr FV/2026/12/0147\nData wystawienia: 28 grudnia 2026 r.\nData sprzedaży: 22 grudnia 2026 r.").Format.SpaceAfter = 14;
        var parties = section.AddTable();
        parties.AddColumn(252);
        parties.AddColumn(252);
        var party = parties.AddRow();
        party.Cells[0].AddParagraph("SPRZEDAWCA\nDrogowskaz Sp. z o.o.\nul. Żółkiewskiego 12/4\n90-001 Łódź\nNIP 000-000-00-00");
        party.Cells[1].AddParagraph("NABYWCA\nGmina Źródła Dolne\npl. Świętego Jana 1\n96-300 Źródła Dolne\nNIP 111-111-11-11");
        section.AddParagraph().Format.SpaceAfter = 10;
        var table = AddTable(section, [24, 206, 34, 30, 52, 60, 36, 62], ["Lp.", "Nazwa towaru lub usługi", "Ilość", "J.m.", "Cena netto", "Wartość netto", "VAT", "Wartość brutto"], c => c is 2 or > 3, new(31, 95, 168), Colors.White);
        table.Format.Font.Size = 8.5;
        for (var i = 0; i < rows.Length; i++)
        {
            var item = rows[i];
            var row = table.AddRow();
            if (i % 2 == 1) row.Shading.Color = new(243, 246, 250);
            string[] texts = [$"{i + 1}", item.Name, $"{item.Quantity}", item.Unit, Druk.Samples.Invoice.Money(item.Price), Druk.Samples.Invoice.Money(item.Net), $"{item.Rate}%", Druk.Samples.Invoice.Money(item.Net + item.Tax)];
            for (var c = 0; c < texts.Length; c++) row.Cells[c].AddParagraph(texts[c]);
        }
        var total = section.AddParagraph($"DO ZAPŁATY {Druk.Samples.Invoice.Money(rows.Sum(item => item.Net + item.Tax))} zł");
        total.Format.SpaceBefore = 14;
        total.Format.Font.Size = 19;
        total.Format.Font.Bold = true;
        return Render(document);
    }

    public static byte[] Report()
    {
        var (document, section) = Start(18);
        section.Headers.Primary.AddParagraph("Raport roczny").Format.Font.Size = 8;
        var title = section.AddParagraph("Raport roczny");
        title.Format.Font.Size = 28;
        title.Format.Font.Bold = true;
        for (var chapter = 1; chapter <= 20; chapter++) section.AddParagraph().AddHyperlink($"r{chapter}", HyperlinkType.Local).AddText($"{chapter}. Oddział {Druk.Samples.Report.Towns[chapter % 10]}");
        for (var chapter = 1; chapter <= 20; chapter++)
        {
            section.AddPageBreak();
            var heading = section.AddParagraph($"{chapter}. Oddział {Druk.Samples.Report.Towns[chapter % 10]}");
            heading.AddBookmark($"r{chapter}");
            heading.Format.Font.Size = 18;
            heading.Format.Font.Bold = true;
            heading.Format.OutlineLevel = OutlineLevel.Level1;
            for (var i = 0; i < 4; i++)
            {
                var paragraph = section.AddParagraph("W minionym roku oddział obsłużył więcej zleceń niż rok wcześniej, a średni czas od przyjęcia zlecenia do jego zamknięcia skrócił się o ponad dwa dni. ");
                paragraph.AddFormattedText("Najwięcej zyskały trasy nocne.", TextFormat.Italic);
                paragraph.AddText(" Koszty paliwa wzrosły w tym czasie o 7%, co w całości pokryła lepsza organizacja przejazdów i mniejsza liczba pustych przebiegów.");
                paragraph.Format.Alignment = ParagraphAlignment.Justify;
                paragraph.Format.SpaceAfter = 6;
            }
            var orders = section.AddParagraph("Zlecenia");
            orders.Format.Font.Size = 14;
            orders.Format.Font.Bold = true;
            orders.Format.SpaceAfter = 6;
            var table = AddTable(section, [36, 60, 287, 54, 56], ["Nr", "Data", "Trasa", "Kilometry", "Wartość"], c => c is 0 or > 2, new(235, 235, 235), Colors.Black);
            for (var i = 1; i <= 330; i++)
            {
                var row = table.AddRow();
                var texts = Druk.Samples.Report.Row(chapter, i);
                for (var c = 0; c < 5; c++) row.Cells[c].AddParagraph(texts[c]);
            }
        }
        return Render(document);
    }
}
