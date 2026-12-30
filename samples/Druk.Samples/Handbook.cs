using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>A handbook: a list of contents with the numbers of pages, places in the text that point to others, a price list and lines to sign on.</summary>
public static class Handbook
{
    private static readonly Colour Ink = Colour.Hex("#1F3A5F"), Pale = Colour.Hex("#EEF2F7");

    public static Document Make() => new()
    {
        Font = Liberation.Sans,
        Title = "Workshop handbook",
        Language = "en-GB",
        Style = new() { Size = 10, LineHeight = 1.25 },
        Headings = [new() { Size = 17, Bold = true, Colour = Ink }, new() { Size = 12.5, Bold = true, Colour = Ink }],
        Gap = 8,
        Page = new()
        {
            Margins = Mm(22),
            Header = new Paragraph("Workshop handbook", new Leader(' '), "Third edition") { Style = new() { Size = 8, Colour = Colour.Grey(110) } },
            Footer = new Paragraph(new PageNumber()) { Align = Align.Centre, Style = new() { Size = 8 } },
            FirstHeader = new Column(),
        },
        Body =
        [
            new Paragraph("Workshop handbook") { Style = new() { Size = 30, Bold = true, Colour = Ink }, SpaceBefore = Mm(30) },
            new Paragraph("How we look after the machines, the people and the paperwork") { Style = new() { Size = 13, Colour = Colour.Grey(90) }, SpaceAfter = Mm(14) },
            new Heading(2, "Contents") { Bookmark = false },
            new Contents { Styles = [new() { Bold = true }, new() { Colour = Colour.Grey(60) }], Gap = 4 },
            new PageBreak(),
            new Heading(1, "Before you start") { Id = "start" },
            Text("Everybody who works here has read this handbook and signed the last page of it, which is page ", "sign", ". Prices of spare parts stand on page ", "prices", " and change every spring."),
            new Heading(2, "What to wear"),
            Text("Goggles, always. Gloves only at machines without turning parts. Long hair goes under a cap, and rings stay at home."),
            new Heading(2, "Whom to ask"),
            Text("The person on duty has a yellow badge. When nobody has one, stop the machine and wait."),
            new PageBreak(),
            new Heading(1, "Machines") { Id = "machines" },
            new Heading(2, "The lathe"),
            Text("Switch it on only when the guard is down. The first cut is never deeper than half a millimetre."),
            new Heading(2, "The saw"),
            Text("Read “What to wear” on page ", "start", " once more before you touch it."),
            new Heading(2, "Spare parts") { Id = "prices" },
            new Table(new TableColumn(Width.Auto) { NamesRows = true }, new TableColumn(Width.Share()), new TableColumn(Width.Auto, Align.Right) { Style = new() { Unbroken = true } })
            {
                Header = [new("Number", "Part", "Price")],
                HeaderBackground = Pale,
                RowLine = new(0.4, Colour.Grey(205)),
                Rows =
                [
                    new("A-104", "Drive belt for the lathe", "18.40 EUR"),
                    new("A-117", new Paragraph("Blade for the saw, 254 mm across, 80 teeth, for hardwood, plywood and boards covered on both sides; keep it dry, and send it away to be sharpened twice a year at the most") { MaxLines = 2 }, "1 064.00 EUR"),
                    new("B-020", "Goggles, one size", "6.90 EUR"),
                ],
            },
            new PageBreak(),
            new Heading(1, "Signatures") { Id = "sign" },
            Text("I have read this handbook and know where the first aid kit hangs."),
            new Column(new Paragraph("Name ", new Leader('.')), new Paragraph("Date ", new Leader('.'), " Signature ", new Leader('.'))) { Gap = 22, SpaceBefore = 26 },
        ],
    };

    /// <summary>Text in which every second piece is the Id of a block to name the page of.</summary>
    private static Paragraph Text(params string[] pieces) => new([.. pieces.Select((piece, i) => i % 2 == 0 ? (Inline)piece : new Link("#" + piece, new PageOf(piece)))]) { Align = Align.Justify };
}
