using Druk.Charts;
using Druk.Fonts;

namespace Druk.Samples;

/// <summary>A report on a year made of charts. The company and its numbers are made up.</summary>
public static class Charts
{
    private static readonly string[] Months = ["sty", "lut", "mar", "kwi", "maj", "cze", "lip", "sie", "wrz", "paź", "lis", "gru"];
    private static readonly double[] Sold = [312, 298, 341, 356, 330, 287, 264, 301, 398, 447, 421, 389];
    private static readonly Colour Soft = Colour.Hex("666666");

    /// <summary>Makes the document.</summary>
    public static Document Make() => new()
    {
        Font = Liberation.Sans,
        Title = "Rok w liczbach",
        Author = "Młyn Łąkowy",
        Language = "pl",
        Style = new() { Size = 10 },
        Page = new() { Margins = new(51, 40), Footer = new Paragraph("Firma i liczby są zmyślone. Strona ", new PageNumber(), " z ", new PageCount()) { Style = new() { Size = 8, Colour = Soft } } },
        Gap = 16,
        Body =
        [
            new Paragraph("Rok w liczbach") { Style = new() { Size = 22, Bold = true } },
            new Row(
                new RowItem(Under("Sprzedaż najwyższa jesienią", "Tony w miesiącu", new Chart(Months, new Bars("Sprzedaż", Sold) { Highlight = 9 }, new Trend("Plan", [300, 300, 320, 320, 320, 300, 300, 320, 360, 400, 400, 380]) { Dashed = true }) { Height = 138 }), Width.Share(3)),
                new RowItem(Under("Skąd przychód", "Tysiące złotych", new Shares(new("Mąka", 4120), new("Kasze", 1985), new("Otręby", 612), new("Usługi", 304)) { Middle = "7021", Size = 76 }), Width.Share(2))) { Gap = 22 },
            Under("Żyto dogoniło pszenicę", "Cena skupu, zł za tonę", new Chart(Months, new Trend("Pszenica", [905, 918, 932, 927, 910, 884, 846, 822, 815, 828, 841, 850]), new Trend("Żyto", [655, 661, 670, 690, 702, 711, 698, 705, 729, 758, 781, 804])) { Height = 110, Limits = [new("Koszt", 640)] }),
            new Row(
                Under("Kasze rosną w każdym kwartale", "Tony według rodzaju", new Chart(["I kw.", "II kw.", "III kw.", "IV kw."], new Bars("Mąka", [610, 640, 598, 811]), new Bars("Kasze", [220, 251, 270, 318]), new Bars("Otręby", [121, 82, 95, 128])) { Stacked = true, Height = 122, Labels = Labels.All }),
                Under("Wynik na plusie od maja", "Tysiące złotych", new Chart(Months, new Bars("Wynik", [-42, -31, -18, -4, 12, 25, 31, 28, 47, 66, 58, 51])) { Height = 122, Labels = Labels.All, Axis = new() { Hidden = true }, Look = new() { Value = new() { Size = 7 } } })) { Gap = 22 },
            new Row(
                Under("Najwięcej jedzie do piekarni", "Tony w roku", new Chart(["Piekarnie i cukiernie", "Hurtownie", "Sklepy firmowe", "Zakłady przetwórstwa zbóż", "Gastronomia"], new Bars("Odbiorcy", [1840, 1205, 512, 398, 189])) { Sideways = true, Labels = Labels.All, Axis = new() { Hidden = true } }),
                Under("Ceny w skupach", "Zł za tonę i zmiana w ciągu roku", new Table(new(Width.Share()), new(Width.Auto), new(38, Align.Right))
                {
                    RowLine = new(0.5, Colour.Hex("e2e2e2")),
                    Padding = new(0, 4),
                    Style = new() { Size = 9 },
                    Rows =
                    [
                        new("Pszenica", new Sparkline([905, 918, 932, 927, 910, 884, 846, 822, 815, 828, 841, 850]), "850"),
                        new("Żyto", new Sparkline([655, 661, 670, 690, 702, 711, 698, 705, 729, 758, 781, 804]), "804"),
                        new("Owies", new Sparkline([710, 702, 688, 690, 671, 660, 664, 652, 640, 648, 655, 661]), "661"),
                        new("Gryka", new Sparkline([1510, 1540, 1525, 1602, 1650, 1640, 1622, 1590, 1575, 1560, 1548, 1530]), "1530"),
                    ],
                })) { Gap = 22 },
        ],
    };

    private static Column Under(string title, string unit, Block block) =>
        new(new Paragraph(title) { Style = new() { Size = 11.5, Bold = true } }, new Paragraph(unit) { Style = new() { Size = 8.5, Colour = Soft }, SpaceAfter = 6 }, block) { Gap = 1, KeepTogether = true };
}
