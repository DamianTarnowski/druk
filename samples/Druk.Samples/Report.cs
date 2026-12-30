using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>A long report: chapters with bookmarks, text, a contents list with links, and tables that go on over many pages.</summary>
public static class Report
{
    public static readonly IReadOnlyList<string> Towns = ["Bełchatów", "Częstochowa", "Gdańsk", "Jastrzębie-Zdrój", "Kędzierzyn-Koźle", "Łódź", "Świnoujście", "Wałbrzych", "Zduńska Wola", "Żyrardów"];

    public static string[] Row(int chapter, int i) =>
        [$"{chapter * 1000 + i}", $"{1 + i % 28:00}.{1 + i % 12:00}.2026", $"{Towns[i % 10]} – {Towns[(i * 7 + chapter) % 10]}, ładunek {i % 17 + 1} t", $"{60 + i * 37 % 480}", $"{900 + i * 113 % 7000},00 zł"];

    public static Document Make(int chapters = 20, int rows = 330)
    {
        var body = new List<Block> { new Heading(1, "Raport roczny") { Style = new() { Size = 28 }, Bookmark = false }, "Dane w tym raporcie są zmyślone i służą do pomiarów.", new Heading(2, "Spis treści") { Bookmark = false } };
        body.AddRange(Enumerable.Range(1, chapters).Select(chapter => new Paragraph(new Link($"#r{chapter}", $"{chapter}. Oddział {Towns[chapter % Towns.Count]}"))));
        for (var chapter = 1; chapter <= chapters; chapter++)
        {
            body.Add(new PageBreak());
            body.Add(new Heading(1, $"{chapter}. Oddział {Towns[chapter % Towns.Count]}") { Id = $"r{chapter}" });
            for (var i = 0; i < 4; i++)
                body.Add(new Paragraph("W minionym roku oddział obsłużył więcej zleceń niż rok wcześniej, a średni czas od przyjęcia zlecenia do jego zamknięcia skrócił się o ponad dwa dni. ",
                    new Text("Najwięcej zyskały trasy nocne.", TextStyle.Emphasis), " Koszty paliwa wzrosły w tym czasie o 7%, co w całości pokryła lepsza organizacja przejazdów i mniejsza liczba pustych przebiegów.") { Align = Align.Justify });
            body.Add(new Heading(2, "Zlecenia"));
            body.Add(new Table(new TableColumn(Width.Auto, Align.Right), Width.Auto, Width.Share(), new TableColumn(Width.Auto, Align.Right), new TableColumn(Width.Auto, Align.Right))
            {
                Header = [new("Nr", "Data", "Trasa", "Kilometry", "Wartość")],
                HeaderBackground = Colour.Grey(235),
                RowLine = new(0.4, Colour.Grey(210)),
                Rows = [.. Enumerable.Range(1, rows).Select(i => new TableRow([.. Row(chapter, i).Select(text => (Cell)text)]))],
            });
        }
        return new()
        {
            Font = Liberation.Sans,
            Title = "Raport roczny",
            Language = "pl-PL",
            Style = new() { Size = 9.5 },
            Page = new() { Margins = Mm(18), Header = new Paragraph("Raport roczny") { Style = new() { Size = 8, Colour = Colour.Grey(110) } }, Footer = new Paragraph("Strona ", new PageNumber(), " z ", new PageCount()) { Align = Align.Right, Style = new() { Size = 8 } } },
            Body = body,
        };
    }
}
