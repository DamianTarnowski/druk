using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>Every kind of block and every setting once, on a few pages. For the judges rather than for beauty.</summary>
public static class Specimen
{
    public static Document Make(params ReadOnlySpan<Picture> pictures)
    {
        var line = new Line(0.75, Colour.Hex("#444"));
        var shown = pictures.ToArray();
        const string Filler = "Zażółć gęślą jaźń, a potem pchnij w tę łódź jeża lub ośm skrzyń fig. ";
        return new()
        {
            Font = Liberation.Sans,
            Title = "Druk – karta próbna (zażółć gęślą jaźń)",
            Author = "Druk",
            Subject = "Wszystkie bloki",
            Keywords = "pdf, próba",
            Language = "pl-PL",
            Created = new(2026, 12, 30, 12, 0, 0, TimeSpan.FromHours(1)),
            Page = new() { Watermark = new("PRÓBA"), Footer = new Paragraph("Strona ", new PageNumber(), " z ", new PageCount()) { Align = Align.Centre } },
            Body =
            [
                new Heading(1, "Karta próbna"),
                new Paragraph("Tekst zwykły, ", new Text("gruby", TextStyle.Strong), ", ", new Text("pochyły", TextStyle.Emphasis), ", ", new Text("gruby pochyły", new() { Bold = true, Italic = true }), ", ", new Text("szeryfowy", new() { Font = Liberation.Serif }), ", ",
                    new Text("maszynowy", new() { Font = Liberation.Mono }), ", ", new Text("podkreślony", new() { Underline = true }), ", ", new Text("skreślony", new() { Strike = true }), ", ", new Text("kolorowy", new() { Colour = Colour.Hex("#b3261e") }), ", ",
                    new Text("półprzezroczysty", new() { Colour = new(0, 0, 0, 0.4) }), ", ", new Text("większy", new() { Size = 16 }), ", x", new Text("2", new() { Size = 6.5, Rise = 4 }), ", H", new Text("2", new() { Size = 6.5, Rise = -2 }), "O i ", new Text("rozstrzelony", new() { LetterSpacing = 2 }), "."),
                new Paragraph("Odnośniki: ", new Link("https://example.com/a?b=1&c=(2)", "strona"), ", ", new Link("mailto:x@example.com"), ", ", new Link("#tabela", "tabela niżej"), ".") { Style = new() { Colour = Colour.Hex("#1f5fa8") } },
                new Paragraph(Filler + Filler + Filler + Filler) { Align = Align.Justify, FirstLineIndent = 18 },
                new Paragraph(Filler + Filler) { Align = Align.Centre },
                new Paragraph(Filler + Filler) { Align = Align.Right },
                new Paragraph("AVAW Ty. Te To LT P. „Wy” – kerning; nie\u00ADza\u00ADpo\u00ADmi\u00ADnaj\u00ADka\u00ADmi można dzielić tylko w miękkich łącznikach, a numeru PL00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000 nie ma gdzie.") { Align = Align.Justify },
                new Rule(line),
                new Heading(2, "Ramki i wiersze"),
                new Row(
                    new Frame("Zaokrąglona ramka z tłem i obramowaniem.") { Padding = 8, CornerRadius = 8, Background = Colour.Hex("#e8f1fb"), Border = new(1, Colour.Hex("#1f5fa8")) },
                    new Frame("Pasek z boku, jak przy cytacie.") { Padding = new(8, 4), LeftBar = new(3, Colour.Hex("#b3261e")) },
                    new RowItem(new QrCode("https://example.com/próba") { Size = 70, Correction = QrCorrection.High }, 70),
                    new RowItem(new QrCode("123456789012") { Size = 40 }, 40)) { Gap = 10, Align = VerticalAlign.Middle },
                new Frame(new Paragraph("Ramka węższa od strony") { Align = Align.Centre }) { Width = Cm(6), Align = Align.Centre, Border = line, Padding = 4 },
                new List("Pierwszy punkt.", new Column("Drugi punkt z listą w środku:", new List("a", "b") { Marker = List.Letters }) { Gap = 3 }, "Trzeci punkt.") { Marker = List.Numbers },
                .. shown.Length == 0 ? (Block[])[] : [new Heading(2, "Obrazy"), new Row([.. shown.Select(picture => new RowItem(new Image(picture) { Height = 60, Description = $"Obraz {picture.Width} na {picture.Height} pikseli" }, Width.Share()))]) { Gap = 6 }],
                new Heading(2, "Tabela z łączeniem komórek") { Id = "tabela" },
                new Table(new TableColumn(Width.Share()), new TableColumn(Width.Share(), Align.Right), new TableColumn(Width.Share(), Align.Right), new TableColumn(Width.Auto, Align.Centre))
                {
                    Header = [new(new Cell("Miasto") { Rows = 2, Vertical = VerticalAlign.Middle }, new Cell("Mieszkańcy") { Columns = 2, Align = Align.Centre }, new Cell("Uwagi") { Rows = 2, Vertical = VerticalAlign.Bottom }), new("2016", "2026")],
                    HeaderBackground = Colour.Grey(230), Outline = line, RowLine = line, ColumnLine = line,
                    Rows =
                    [
                        new("Łódź", "696 503", "645 693", new Cell("spada w obu\nmiastach") { Rows = 2, Vertical = VerticalAlign.Middle, Background = Colour.Hex("#fff4d6") }),
                        new("Żyrardów", "40 896", "37 800"),
                        new(new Cell("wiersz przez całą tabelę") { Columns = 4, Align = Align.Centre }),
                        .. Enumerable.Range(1, 60).Select(i => new TableRow($"Wiersz {i}", $"{i * 1000}", $"{i * 990}", "")),
                    ],
                },
                new PageBreak(PageSetup.A5.Turned() with { Margins = 30 }),
                new Heading(1, "Inny papier"),
                "Ta strona jest w formacie A5 i leży.",
            ],
        };
    }
}
