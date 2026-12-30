using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>A formal letter in Polish, justified, over two pages.</summary>
public static class Letter
{
    public static Document Make() => new()
    {
        Font = Liberation.Serif,
        Title = "Odwołanie od decyzji",
        Language = "pl-PL",
        Style = new() { Size = 11.5, LineHeight = 1.2 },
        Gap = 9,
        Page = new()
        {
            Margins = new(Mm(25), Mm(22), Mm(22), Mm(18)),
            Header = new Column(new Paragraph("Znak sprawy: GN.6620.147.2026") { Align = Align.Right, Style = new() { Size = 9, Colour = Colour.Grey(90) } }, new Rule(new(0.5, Colour.Grey(170)))) { Gap = 3 },
            FirstHeader = new Column(),
            Footer = new Paragraph("Strona ", new PageNumber(), " z ", new PageCount()) { Align = Align.Centre, Style = new() { Size = 9 } },
        },
        Body =
        [
            new Paragraph("Źródła Dolne, 28 grudnia 2026 r.") { Align = Align.Right },
            new Column(new Paragraph(new Text("Janina Przykładowa", TextStyle.Strong)), "ul. Łąkowa 7 m. 3", "96-300 Źródła Dolne") { Gap = 1 },
            new Row(new RowItem(new Spacer(1), Width.Share()), new RowItem(new Column(new Paragraph(new Text("Samorządowe Kolegium Odwoławcze", TextStyle.Strong)), "za pośrednictwem", "Wójta Gminy Źródła Dolne", "pl. Świętego Jana 1, 96-300 Źródła Dolne") { Gap = 1 }, Cm(8.4))) { SpaceBefore = 8 },
            new Heading(1, "Odwołanie\nod decyzji z 9 grudnia 2026 r., znak GN.6620.147.2026") { Align = Align.Centre, Style = new() { Size = 13.5 }, SpaceBefore = 14, SpaceAfter = 6 },
            Body("Działając w imieniu własnym, na podstawie art. 127 § 1 i 2 oraz art. 129 § 1 i 2 Kodeksu postępowania administracyjnego wnoszę odwołanie od decyzji Wójta Gminy Źródła Dolne z 9 grudnia 2026 r., doręczonej mi w dniu 14 grudnia 2026 r., i zarzucam jej:"),
            new List(
                Body("naruszenie art. 7, art. 77 § 1 i art. 80 k.p.a. przez niewyjaśnienie, w jakich okolicznościach w ewidencji gruntów wpisano powierzchnię 1 234 m², choć z operatu z 3 maja 1998 r. wynika 1 324 m²;"),
                Body("naruszenie art. 107 § 3 k.p.a. przez brak w uzasadnieniu decyzji wskazania dowodów, na których organ się oparł, oraz przyczyn, z powodu których innym dowodom odmówił wiarygodności;"),
                Body("naruszenie art. 10 § 1 k.p.a. przez niezawiadomienie mnie o możliwości wypowiedzenia się co do zebranych dowodów przed wydaniem decyzji.")) { Marker = List.Numbers, Gap = 5, Indent = 20 },
            new Heading(2, "Uzasadnienie") { Align = Align.Centre, Style = new() { Size = 12 }, SpaceBefore = 8 },
            .. Enumerable.Range(0, 3).SelectMany(_ => (Block[])
            [
                Body("Jestem właścicielką działki nr 218/4 w obrębie Źródła Dolne. Działkę nabyłam w 1998 r. za kwotę 48 500 zł, a jej granice zostały wtedy wznowione i utrwalone znakami, które do dzisiaj stoją w terenie. O tym, że powierzchnia w ewidencji różni się od powierzchni z operatu, dowiedziałam się z zawiadomienia o wymiarze podatku od nieruchomości."),
                Body("Organ nie odniósł się do operatu ani do szkicu granicznego, które dołączyłam do wniosku. W uzasadnieniu decyzji napisał tylko, że „dane ewidencyjne są zgodne z zasobem”, a więc powtórzył to, co miał sprawdzić. Takie uzasadnienie nie pozwala ocenić, z jakich powodów organ uznał jedne dokumenty za ważniejsze od innych."),
            ]),
            Body("W tym stanie rzeczy wnoszę o uchylenie zaskarżonej decyzji w całości i przekazanie sprawy do ponownego rozpatrzenia organowi pierwszej instancji."),
            new Column(new Paragraph("................................................") , new Paragraph("Janina Przykładowa")) { SpaceBefore = 36, KeepTogether = true, Style = new() { Size = 11 } },
            new Column(new Paragraph(new Text("Załączniki:", TextStyle.Strong)) { KeepWithNext = true }, new List("odpis odwołania,", "kopia operatu z 3 maja 1998 r.") { Marker = List.Numbers }) { Style = new() { Size = 10 } },
        ],
    };

    private static Paragraph Body(string text) => new(text) { Align = Align.Justify };
}
