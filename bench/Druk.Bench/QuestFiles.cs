using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Item = Druk.Samples.Invoice.Item;

namespace Bench;

/// <summary>The same contents laid out with QuestPDF, without the QR code, which it does not draw itself.</summary>
internal static class QuestFiles
{
    static QuestFiles()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        foreach (var style in new[] { "Regular", "Bold", "Italic" }) FontManager.RegisterFontFromStream(DrukFiles.Font("LiberationSans-" + style));
    }

    public static byte[] Invoice()
    {
        var rows = Druk.Samples.Invoice.Items(30);
        return QuestPDF.Fluent.Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(16, Unit.Millimetre);
            page.DefaultTextStyle(style => style.FontFamily("Liberation Sans").FontSize(9.5f));
            page.Content().Column(column =>
            {
                column.Spacing(14);
                column.Item().Text("Faktura VAT").FontSize(22).Bold().FontColor("#1f5fa8");
                column.Item().Text("nr FV/2026/12/0147\nData wystawienia: 28 grudnia 2026 r.\nData sprzedaży: 22 grudnia 2026 r.").FontSize(8);
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text("SPRZEDAWCA\nDrogowskaz Sp. z o.o.\nul. Żółkiewskiego 12/4\n90-001 Łódź\nNIP 000-000-00-00");
                    row.RelativeItem().Text("NABYWCA\nGmina Źródła Dolne\npl. Świętego Jana 1\n96-300 Źródła Dolne\nNIP 111-111-11-11");
                });
                column.Item().Border(0.5f).BorderColor("#bebebe").Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(22);
                        columns.RelativeColumn();
                        foreach (var width in new[] { 32, 28, 52, 58, 32, 62 }) columns.ConstantColumn(width);
                    });
                    table.Header(header =>
                    {
                        foreach (var title in new[] { "Lp.", "Nazwa towaru lub usługi", "Ilość", "J.m.", "Cena netto", "Wartość netto", "VAT", "Wartość brutto" })
                            header.Cell().Background("#1f5fa8").PaddingHorizontal(5).PaddingVertical(4).Text(title).FontSize(8).Bold().FontColor(QuestPDF.Helpers.Colors.White);
                    });
                    for (var i = 0; i < rows.Length; i++)
                    {
                        var item = rows[i];
                        var background = i % 2 == 1 ? "#f3f6fa" : "#ffffff";
                        string[] texts = [$"{i + 1}", item.Name, $"{item.Quantity}", item.Unit, Druk.Samples.Invoice.Money(item.Price), Druk.Samples.Invoice.Money(item.Net), $"{item.Rate}%", Druk.Samples.Invoice.Money(item.Net + item.Tax)];
                        for (var c = 0; c < texts.Length; c++)
                        {
                            var cell = table.Cell().Background(background).BorderBottom(0.5f).BorderColor("#d7d7d7").PaddingHorizontal(5).PaddingVertical(4);
                            (c is 2 or > 3 ? cell.AlignRight() : cell).Text(texts[c]).FontSize(8.5f);
                        }
                    }
                });
                column.Item().Text($"DO ZAPŁATY {Druk.Samples.Invoice.Money(rows.Sum((Item item) => item.Net + item.Tax))} zł").FontSize(19).Bold();
            });
            page.Footer().AlignRight().Text(text =>
            {
                text.Span("strona ");
                text.CurrentPageNumber();
                text.Span("/");
                text.TotalPages();
            });
        })).GeneratePdf();
    }

    public static byte[] Report() => QuestPDF.Fluent.Document.Create(document =>
    {
        document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(18, Unit.Millimetre);
            page.DefaultTextStyle(style => style.FontFamily("Liberation Sans").FontSize(9.5f));
            page.Header().PaddingBottom(12).Text("Raport roczny").FontSize(8);
            page.Footer().PaddingTop(12).AlignRight().Text(text =>
            {
                text.Span("Strona ");
                text.CurrentPageNumber();
                text.Span(" z ");
                text.TotalPages();
            });
            page.Content().Column(column =>
            {
                column.Spacing(6);
                column.Item().Text("Raport roczny").FontSize(28).Bold();
                for (var chapter = 1; chapter <= 20; chapter++) column.Item().SectionLink($"r{chapter}").Text($"{chapter}. Oddział {Druk.Samples.Report.Towns[chapter % 10]}");
                for (var chapter = 1; chapter <= 20; chapter++)
                {
                    column.Item().PageBreak();
                    column.Item().Section($"r{chapter}").Text($"{chapter}. Oddział {Druk.Samples.Report.Towns[chapter % 10]}").FontSize(18).Bold();
                    for (var i = 0; i < 4; i++)
                        column.Item().Text(text =>
                        {
                            text.Justify();
                            text.Span("W minionym roku oddział obsłużył więcej zleceń niż rok wcześniej, a średni czas od przyjęcia zlecenia do jego zamknięcia skrócił się o ponad dwa dni. ");
                            text.Span("Najwięcej zyskały trasy nocne.").Italic();
                            text.Span(" Koszty paliwa wzrosły w tym czasie o 7%, co w całości pokryła lepsza organizacja przejazdów i mniejsza liczba pustych przebiegów.");
                        });
                    column.Item().Text("Zlecenia").FontSize(14).Bold();
                    var number = chapter;
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(34);
                            columns.ConstantColumn(58);
                            columns.RelativeColumn();
                            columns.ConstantColumn(52);
                            columns.ConstantColumn(60);
                        });
                        table.Header(header =>
                        {
                            foreach (var title in new[] { "Nr", "Data", "Trasa", "Kilometry", "Wartość" }) header.Cell().Background("#ebebeb").PaddingHorizontal(4).PaddingVertical(3).Text(title).Bold();
                        });
                        for (var i = 1; i <= 330; i++)
                        {
                            var texts = Druk.Samples.Report.Row(number, i);
                            for (var c = 0; c < 5; c++)
                            {
                                var cell = table.Cell().BorderBottom(0.4f).BorderColor("#d2d2d2").PaddingHorizontal(4).PaddingVertical(3);
                                (c is 0 or > 2 ? cell.AlignRight() : cell).Text(texts[c]);
                            }
                        }
                    });
                }
            });
        });
    }).GeneratePdf();
}
