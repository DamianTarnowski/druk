using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>A settlement in Polish in two versions, compared: what the other side changed, a remark on it, and what is still to be filled in.</summary>
public static class Agreement
{
    private static readonly DateTimeOffset Sent = new(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(1));

    /// <summary>The second version with the first one still in it.</summary>
    public static Document Make() => Second().ChangesSince(First(), "Kancelaria Przykładowa", Sent).Document;

    public static Document First() => Write(
        "Dłużnik uznaje dług wobec Wierzyciela z tytułu niezapłaconych faktur za dostawy mąki w kwocie 48 600,00 zł wraz z odsetkami ustawowymi za opóźnienie.",
        [
            "Dłużnik zapłaci należność w trzech ratach, na rachunek bankowy Wierzyciela wskazany na fakturach.",
            "Za dzień zapłaty uważa się dzień uznania rachunku Wierzyciela.",
            "Wierzyciel może przenieść wierzytelność na osobę trzecią bez zgody Dłużnika.",
            new Paragraph("Opóźnienie w zapłacie którejkolwiek raty o więcej niż 7 dni powoduje, że cała pozostała należność staje się natychmiast wymagalna.") { Id = "opoznienie" },
        ],
        [("I", new DateOnly(2027, 1, 15), 16_200), ("II", new DateOnly(2027, 2, 15), 16_200), ("III", new DateOnly(2027, 3, 15), 16_200)],
        Interest,
        "Spory rozstrzyga sąd właściwy dla siedziby Wierzyciela.");

    public static Document Second() => Write(
        "Dłużnik uznaje dług wobec Wierzyciela z tytułu niezapłaconych faktur za dostawy mąki w kwocie 45 000,00 zł.",
        [
            "Dłużnik zapłaci należność w czterech ratach, na rachunek bankowy Wierzyciela wskazany na fakturach.",
            "Za dzień zapłaty uważa się dzień uznania rachunku Wierzyciela.",
            new Paragraph("Opóźnienie w zapłacie którejkolwiek raty o więcej niż ", new Text("30 dni", new()
            {
                Comment = new("Proponowaliśmy 7 dni. Do rozważenia 14 dni jako kompromis.") { Author = "Anna Przykładowa", Time = Sent.AddHours(3) },
            }), " powoduje, że cała pozostała należność staje się natychmiast wymagalna.") { Id = "opoznienie" },
            "Dłużnik może spłacić całość wcześniej i nie ponosi z tego tytułu żadnych kosztów.",
        ],
        [("I", new DateOnly(2027, 1, 29), 11_250), ("II", new DateOnly(2027, 2, 15), 11_250), ("III", new DateOnly(2027, 3, 15), 11_250), ("IV", new DateOnly(2027, 4, 15), 11_250)],
        Interest,
        "Spory rozstrzyga sąd właściwy dla siedziby Dłużnika.");

    /// <summary>The number of the clause it speaks of is not the same in the two versions, and nobody has to think of that.</summary>
    private static IReadOnlyList<Inline> Interest => ["Wierzyciel zrzeka się odsetek w całości, jeżeli wszystkie raty zostaną zapłacone w terminie. Nie dotyczy to przypadku opisanego w ", new NumberOf("opoznienie"), "."];

    private static Document Write(string debt, Block[] terms, (string Name, DateOnly Day, decimal Sum)[] parts, IReadOnlyList<Inline> interest, string court) => new()
    {
        Font = Liberation.Serif,
        Title = "Ugoda w sprawie zapłaty",
        Author = "Kancelaria Przykładowa",
        Language = "pl-PL",
        Style = new() { Size = 11, LineHeight = 1.2 },
        Gap = 7,
        Headings = [new() { Size = 16, Bold = true }, new() { Size = 11, Bold = true }],
        HeadingNumbers = ["", "§ {2}."],
        HeadingSpaces = [new(0, 6), new(9, 0)],
        Page = new()
        {
            Margins = new(Mm(25), Mm(20), Mm(25), Mm(18)),
            Footer = new Paragraph("Strona ", new PageNumber(), " z ", new PageCount()) { Align = Align.Centre, Style = new() { Size = 9 } },
        },
        Body =
        [
            new Heading(1, "Ugoda w sprawie zapłaty") { Align = Align.Centre, Numbered = false },
            Text("zawarta ", new Blank("data podpisania"), " w Źródłach Dolnych między Młynem Łąkowym sp. z o.o. z siedzibą w Źródłach Dolnych, KRS ", new Blank("KRS wierzyciela"),
                ", zwanym dalej Wierzycielem, a Piekarnią Pod Kasztanem sp. z o.o. z siedzibą w Nowej Wsi, zwaną dalej Dłużnikiem, o następującej treści:"),
            new Heading(2, "Uznanie długu"),
            Text(debt),
            new Heading(2, "Zasady spłaty") { Id = "splata" },
            new List([.. terms.Select(term => term is Paragraph one ? one with { Align = Align.Justify } : term)]) { Marker = List.Numbers, Reference = "ust. {0}", Gap = 5, Indent = 20 },
            new Table(new(Width.Auto, Align.Centre), new(Width.Share()), new(Width.Auto, Align.Right))
            {
                Header = [new("Rata", "Termin płatności", "Kwota")],
                Rows = [.. parts.Select(part => new TableRow(part.Name, $"{part.Day:dd.MM.yyyy} r.", Money(part.Sum)))],
                Footer = part => [new("", "Razem", Money(parts[part.SoFar].Sum(one => one.Sum)))],
                FooterStyle = TextStyle.Strong,
                Padding = new(8, 4),
                HeaderLine = new(0.8, Colour.Black),
                RowLine = new(0.4, Colour.Grey(190)),
                FooterLine = new(0.8, Colour.Black),
                SpaceBefore = 3,
                SpaceAfter = 3,
            },
            new Heading(2, "Odsetki"),
            Text(interest),
            new Heading(2, "Postanowienia końcowe"),
            Text(court, " Zmiana terminów określonych w ", new NumberOf("splata"), " wymaga formy pisemnej pod rygorem nieważności."),
            Text("Ugodę sporządzono w dwóch jednobrzmiących egzemplarzach, po jednym dla każdej ze stron."),
            new Row(Sign("Wierzyciel"), Sign("Dłużnik")) { Gap = 60, SpaceBefore = 40, KeepTogether = true },
        ],
    };

    private static Paragraph Text(params IReadOnlyList<Inline> content) => new(content) { Align = Align.Justify };

    private static string Money(decimal sum) => sum.ToString("#,0.00", new System.Globalization.CultureInfo("pl-PL")) + " zł";

    private static Paragraph Sign(string who) => new(new Leader(), "\n", who) { Align = Align.Centre, Style = new() { Size = 9.5 } };
}
