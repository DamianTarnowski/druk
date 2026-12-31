using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>An offer with a cover: a drawing under the whole first page, and a bar along the edge of the others.</summary>
public static class Proposal
{
    private static readonly Colour Deep = Colour.Hex("0b3550"), Sea = Colour.Hex("128277"), Sun = Colour.Hex("f2a541"), Pale = Colour.Hex("eef5f4"), Soft = Colour.Hex("5b6b75");

    /// <summary>Drawn for A4 in millimetres. On other paper it covers the page as well, and what is too much is cut off.</summary>
    private static Drawing Cover { get; } = new(210, 297,
    [
        new Shape.Path(Shape.Step.Move(0, 0), Shape.Step.Line(210, 0), Shape.Step.Line(210, 150), Shape.Step.Line(0, 206), Shape.Step.Close) { Fill = new Paint.Linear(0, 0, 210, 190, new(0, Deep), new(1, Sea)) },
        new Shape.Path(Shape.Step.Move(0, 206), Shape.Step.Line(210, 150), Shape.Step.Line(210, 154), Shape.Step.Line(0, 212), Shape.Step.Close) { Fill = Sun },
        .. Enumerable.Range(0, 5).Select(i => (Shape)new Shape.Ellipse(178, 34, 16 + i * 15) { Stroke = new Pen(0.5, Colour.White with { Opacity = 0.28 - i * 0.05 }) }),
        new Shape.Ellipse(178, 34, 7) { Fill = Sun },
    ]);

    private static Drawing Bar { get; } = new(5, 297, new Shape.Rectangle(0, 0, 5, 297) { Fill = new Paint.Linear(0, 0, 0, 297, new(0, Deep), new(1, Sea)) }, new Shape.Rectangle(0, 18, 5, 14) { Fill = Sun }) { Width = Mm(5) };

    public static Document Make()
    {
        (string Name, string When, string Net)[] parts = [("Survey of the roof and the wiring", "January", "1,150.00"), ("64 panels, 440 W each, and their frames", "February", "9,472.00"), ("Two inverters and a battery of 20 kWh", "February", "11,980.00"), ("Work, scaffolding and connection to the grid", "March", "7,300.00")];
        return new()
        {
            Font = Liberation.Sans, Title = "Solar roof for the Northgate library", Author = "Signpost Ltd", Language = "en-GB", Style = new() { Size = 10, LineHeight = 1.35 }, Gap = 9,
            Headings = [new() { Size = 30, Colour = Colour.White, LineHeight = 1.1 }, new() { Size = 15, Colour = Deep }], HeadingSpaces = [new(0), new(Mm(4), 2)],
            Page = new()
            {
                Margins = new(Mm(24), Mm(20)), FirstBackground = Cover, Background = Bar, FirstFooter = new Column(),
                Footer = new Paragraph("Signpost Ltd, 12 Mill Lane, York", new Leader(' '), new PageNumber(), " / ", new PageCount()) { Style = new() { Size = 8, Colour = Soft } },
            },
            Body =
            [
                new Spacer(Mm(34)),
                new Paragraph("OFFER 2026/118") { Style = new() { Size = 11, Bold = true, Colour = Sun, LetterSpacing = 1.5 } },
                new Heading(1, "Solar roof for\nthe Northgate library"),
                new Paragraph("64 panels, a battery and ten years of care") { Style = new() { Size = 13, Colour = Colour.White } },
                new Row(Said("Prepared for", "Northgate Town Council\n3 Market Square, Northgate"), Said("Prepared by", "Anna Example, Signpost Ltd\n12 Mill Lane, York"), Said("Valid until", "31 January 2027")) { Gap = 14, SpaceBefore = Mm(118) },
                new PageBreak(),

                new Heading(2, "What the roof will do"),
                new Paragraph("The library uses 31 MWh of electricity a year, most of it by day, when the sun shines on the southern half of its roof. Panels there cover nearly all of what the building needs from April to September and a third of it in winter. What is left over in summer goes to the grid and pays for the lights of the reading room in December.") { Align = Align.Justify },
                new Row(Fact("28.2 kW", "at noon in June"), Fact("26 MWh", "in an average year"), Fact("8 years", "until it has paid for itself")) { Gap = 10, SpaceBefore = 4, SpaceAfter = 4 },
                new Heading(2, "Work and prices"),
                new Table(Width.Share(), new(Width.Auto), new(Width.Auto, Align.Right))
                {
                    Padding = new(8, 6), HeaderBackground = Deep, HeaderStyle = new() { Bold = true, Colour = Colour.White }, RowLine = new(0.5, Colour.Grey(215)), Stripe = Pale,
                    Header = [new("What", "When", "Net, £")],
                    Rows = [.. parts.Select(part => new TableRow(part.Name, part.When, part.Net)), new TableRow(new Cell("Together") { Columns = 2 }, "29,902.00") { Style = TextStyle.Strong, LineAbove = new(1, Deep), KeepWithPrevious = true }],
                },
                new Heading(2, "What we need from you"),
                new List("A key to the roof hatch for the two days of the survey.", "The bills of the last twelve months, so that the battery is neither too small nor too large.", "Consent of the conservation officer. We write the application, you sign it.") { Marker = List.Numbers },
                new Frame(new Paragraph(new Text("Care for ten years is in the price. ", TextStyle.Strong), "Once a year we clean the panels and measure each of them. A part that fails is replaced within five working days.")) { Background = Pale, LeftBar = new(3, Sea), Padding = new(12, 9), SpaceBefore = 6 },
            ],
        };

        static Block Said(string label, string text) => new Column(new Paragraph(label) { Style = new() { Size = 8, Colour = Soft } }, new Paragraph(text) { Style = new() { Size = 10, Colour = Deep } }) { Gap = 2 };

        static Block Fact(string number, string text) => new Frame(new Column(new Paragraph(number) { Style = new() { Size = 20, Bold = true, Colour = Sea } }, new Paragraph(text) { Style = new() { Size = 9, Colour = Soft } })) { Background = Pale, CornerRadius = 6, Padding = 12 };
    }
}
