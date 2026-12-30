using System.Globalization;
using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>A Polish VAT invoice with everything such a document tends to have. The companies do not exist.</summary>
public static class Invoice
{
    private static readonly Colour Accent = Colour.Hex("#1f5fa8"), Quiet = Colour.Grey(105), Pale = Colour.Hex("#f3f6fa");
    private static readonly NumberFormatInfo Polish = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "\u00A0" }; // not asked of the system, whose answers change

    public sealed record Item(string Name, decimal Quantity, string Unit, decimal Price, int Rate)
    {
        public decimal Net => Math.Round(Quantity * Price, 2);

        public decimal Tax => Math.Round(Net * Rate / 100, 2);
    }

    public static Item[] Items(int count)
    {
        string[] names =
        [
            "Projekt stałej organizacji ruchu wraz z uzgodnieniami", "Znak drogowy A-7 „Ustąp pierwszeństwa przejazdu”, folia II generacji", "Słupek prowadzący U-1a",
            "Montaż oznakowania pionowego", "Malowanie przejścia dla pieszych farbą cienkowarstwową", "Dojazd ekipy montażowej (Łódź – Żyrardów)",
        ];
        return [.. Enumerable.Range(0, count).Select(i => new Item(names[i % names.Length], 1 + i * 7 % 24, i % 3 == 1 ? "szt." : "usł.", 49.99m + 137.35m * (i % 9), i % 5 == 4 ? 8 : 23))];
    }

    public static Document Make(int items = 6)
    {
        var rows = Items(items);
        decimal net = rows.Sum(item => item.Net), tax = rows.Sum(item => item.Tax);

        TextStyle small = new() { Size = 8 }, label = new() { Size = 7.5, Colour = Quiet, LetterSpacing = 0.3 };
        Block Party(string role, string name, string address, string number) => new Column(
            new Paragraph(role.ToUpperInvariant()) { Style = label }, new Paragraph(new Text(name, TextStyle.Strong)), address, $"NIP {number}") { Gap = 1.5 };

        return new()
        {
            Font = Liberation.Sans,
            Title = "Faktura VAT FV/2026/12/0147",
            Author = "Drogowskaz Sp. z o.o.",
            Language = "pl-PL",
            Style = new() { Size = 9.5 },
            Gap = 14,
            Page = new()
            {
                Margins = Mm(16),
                Footer = new Row(
                    new Paragraph("Drogowskaz Sp. z o.o. · KRS 0000000000 · kapitał zakładowy 50 000 zł") { Style = new() { Size = 7.5, Colour = Quiet } },
                    new RowItem(new Paragraph("strona ", new PageNumber(), "/", new PageCount()) { Align = Align.Right, Style = new() { Size = 7.5, Colour = Quiet } }, 60)),
            },
            Body =
            [
                new Row(
                    new Column(
                        new Heading(1, "Faktura VAT") { Style = new() { Size = 22, Colour = Accent } },
                        new Paragraph("nr ", new Text("FV/2026/12/0147", TextStyle.Strong)),
                        new Paragraph("Data wystawienia: 28 grudnia 2026 r.") { Style = small, SpaceBefore = 4 },
                        new Paragraph("Data sprzedaży: 22 grudnia 2026 r.") { Style = small }) { Gap = 2 },
                    new RowItem(new QrCode("https://example.com/faktura/FV-2026-12-0147") { Size = 84 }, 84)),
                new Row(
                    Party("Sprzedawca", "Drogowskaz Sp. z o.o.", "ul. Żółkiewskiego 12/4\n90-001 Łódź", "000-000-00-00"),
                    Party("Nabywca", "Gmina Źródła Dolne", "pl. Świętego Jana 1\n96-300 Źródła Dolne", "111-111-11-11")) { Gap = 24 },
                new Table(22, Width.Share(), new TableColumn(Width.Auto, Align.Right), Width.Auto, new TableColumn(Width.Auto, Align.Right), new TableColumn(Width.Auto, Align.Right), new TableColumn(Width.Auto, Align.Right), new TableColumn(Width.Auto, Align.Right))
                {
                    Header = [new("Lp.", "Nazwa towaru lub usługi", "Ilość", "J.m.", "Cena netto", "Wartość netto", "VAT", "Wartość brutto")],
                    HeaderBackground = Accent,
                    HeaderStyle = new() { Bold = true, Colour = Colour.White, Size = 8 },
                    Style = new() { Size = 8.5 },
                    Padding = new(5, 4),
                    RowLine = new(0.5, Colour.Grey(215)),
                    Outline = new(0.5, Colour.Grey(190)),
                    Stripe = Pale,
                    Rows =
                    [
                        .. rows.Select((item, i) => new TableRow($"{i + 1}", item.Name, item.Quantity.ToString("0.##", Polish), item.Unit, Money(item.Price), Money(item.Net), $"{item.Rate}%", Money(item.Net + item.Tax))),
                        new(new Cell("Razem") { Columns = 5, Align = Align.Right }, Money(net), "", Money(net + tax)) { Style = TextStyle.Strong, LineAbove = new(1, Accent), Background = Colour.White, KeepWithPrevious = true },
                    ],
                },
                new Row(
                    new Table(Width.Share(), new TableColumn(Width.Auto, Align.Right), new TableColumn(Width.Auto, Align.Right), new TableColumn(Width.Auto, Align.Right))
                    {
                        Header = [new("Stawka", "Netto", "VAT", "Brutto")],
                        HeaderLine = new(0.75, Accent),
                        Style = small,
                        KeepTogether = true,
                        Rows = [.. rows.GroupBy(item => item.Rate).OrderDescending(Comparer<IGrouping<int, Item>>.Create((a, b) => a.Key - b.Key)).Select(group => new TableRow($"{group.Key}%", Money(group.Sum(item => item.Net)), Money(group.Sum(item => item.Tax)), Money(group.Sum(item => item.Net + item.Tax))))],
                    },
                    new Frame(new Column(
                        new Paragraph("DO ZAPŁATY") { Style = label },
                        new Paragraph($"{Money(net + tax)} zł") { Style = new() { Size = 19, Bold = true, Colour = Accent } },
                        new Paragraph("Termin: 11 stycznia 2027 r. · przelew") { Style = small }) { Gap = 2 })
                    { Background = Pale, LeftBar = new(3, Accent), Padding = new(12, 9), KeepTogether = true }) { Gap = 24, KeepTogether = true },
                new Paragraph("Rachunek: ", new Text("00 0000 0000 0000 0000 0000 0000", TextStyle.Strong), "\nPytania o fakturę: ",
                    new Link("mailto:faktury@example.com", "faktury@example.com") { Style = new() { Colour = Accent, Underline = true } }) { Style = small },
            ],
        };
    }

    // The no-break space between groups of digits is U+00A0 or U+202F, depending on the version of ICU. Druk's output must not depend on it.
    public static string Money(decimal amount) => amount.ToString("#,0.00", CultureInfo.InvariantCulture).Replace(',', '\u00A0').Replace('.', ',');
}
