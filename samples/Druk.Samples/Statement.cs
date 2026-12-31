using System.Globalization;
using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>
/// A statement of account: its rows are grouped by months, whose names come back where a month goes on to the next page. Every page of the table ends with what is
/// carried forward, and the last one with the total. Long words of the notes are divided.
/// </summary>
public static class Statement
{
    private static readonly Colour Ink = Colour.Hex("#14453D"), Pale = Colour.Hex("#EAF2F0");

    private static readonly (string Text, decimal Amount)[] Kinds =
    [
        ("Rent of the workshop", -1450m), ("Repair of a lathe, order 311", 2380.5m), ("Electricity", -412.37m), ("Fittings and bolts", -86.2m), ("Welding of a gate, order 318", 940m),
        ("Insurance", -219m), ("Sale of offcuts", 64.75m), ("Paint, 40 litres of primer", -355.99m), ("Balustrade for a school, order 325", 5120m), ("Bank charges", -4.5m),
    ];

    private static string Money(decimal amount) => amount.ToString("#,##0.00;−#,##0.00", CultureInfo.InvariantCulture);

    public static Document Make()
    {
        const decimal Opening = 3274.18m;
        var entries = Enumerable.Range(0, 92).Select(i => (Date: new DateOnly(2026, 10, 1).AddDays(i), Kinds[i * 7 % 10].Text, Amount: decimal.Round(Kinds[i * 7 % 10].Amount * (100 + i % 9) / 100, 2))).ToArray();
        // A row for every entry and one above each month. The footer is told which rows stand on a page, so the amounts are kept row by row, with nothing for a month.
        var rows = new List<TableRow>();
        var amounts = new List<decimal>();
        var balance = Opening;
        foreach (var month in entries.GroupBy(entry => entry.Date.Month))
        {
            rows.Add(new(new Cell(month.First().Date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)) { Columns = 2 }, Money(month.Sum(entry => entry.Amount)), "") { GroupLevel = 1, Background = Pale, Style = new() { Bold = true, Colour = Ink } });
            amounts.Add(0);
            foreach (var (date, text, amount) in month)
            {
                rows.Add(new(date.ToString("d MMM", CultureInfo.InvariantCulture), text, Money(amount), Money(balance += amount)));
                amounts.Add(amount);
            }
        }
        decimal Sum(Range part) => amounts[part].Sum();
        return new()
        {
            Font = Liberation.Sans,
            Title = "Statement of account",
            Language = "en-GB",
            Style = new() { Size = 9.5, Hyphenation = Hyphenations.EnglishBritish },
            Headings = [new() { Size = 20, Colour = Ink }, new() { Size = 12, Colour = Ink }],
            Gap = 8,
            Page = new() { Margins = Mm(20), Footer = new Paragraph("Signpost Ltd, 12 Mill Lane, York", new Leader(' '), "Page ", new PageNumber(), " of ", new PageCount()) { Style = new() { Size = 8, Colour = Colour.Grey(110) } } },
            Body =
            [
                new Heading(1, "Statement of account"),
                new Paragraph($"1 October to 31 December 2026, in pounds. Opening balance: {Money(Opening)}."),
                new Table(new(Width.Auto), Width.Share(), new(Width.Auto) { LineUpAt = '.' }, new(Width.Auto) { LineUpAt = '.', Style = new() { Colour = Colour.Grey(90) } })
                {
                    Header = [new("Date", "What for", new("Amount") { Align = Align.Right }, new("Balance") { Align = Align.Right })],
                    HeaderBackground = Ink,
                    HeaderStyle = new() { Bold = true, Colour = Colour.White },
                    RowLine = new(0.4, Colour.Grey(215)),
                    Rows = rows,
                    FooterLine = new(1, Ink),
                    FooterBackground = Pale,
                    Footer = part =>
                    [
                        new("", "This page", Money(Sum(part.Rows)), "") { Style = new() { Bold = false } },
                        new("", part.IsLast ? "Closing balance" : "Carried forward", Money(Sum(part.SoFar)), Money(Opening + Sum(part.SoFar))),
                    ],
                },
                new Heading(2, "Notes") { LinesBefore = 2 },
                new Row(
                    new Paragraph("Transactions are listed in chronological order. Payments received electronically after the administrative deadline are recorded on the following working day, irrespective of the instructions accompanying them.") { Align = Align.Justify },
                    new Paragraph("Misunderstandings concerning individual transactions should be communicated immediately, preferably in correspondence, together with the documentation substantiating the disagreement.") { Align = Align.Justify }) { Gap = 16 },
            ],
        };
    }
}
