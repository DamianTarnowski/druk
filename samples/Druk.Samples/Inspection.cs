using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>The report of a yearly inspection: icons and small charts in lines of text, and numbers of notes in letters.</summary>
public static class Inspection
{
    private static readonly Colour Good = Colour.Hex("2e7d32"), Bad = Colour.Hex("c62828"), Ink = Colour.Hex("1b3a57"), Soft = Colour.Hex("5f6b76");

    private static readonly Drawing
        Tick = Sign(Good, "in order", new Shape.Path(Shape.Step.Move(6, 12.5), Shape.Step.Line(10, 16.5), Shape.Step.Line(18, 7.5))),
        Cross = Sign(Bad, "not in order", new Shape.Path(Shape.Step.Move(8, 8), Shape.Step.Line(16, 16), Shape.Step.Move(16, 8), Shape.Step.Line(8, 16)));

    private static readonly (string Name, double[] Loads, double Most, string? Note)[] Parts =
    [
        ("Main bearing", [31, 33, 32, 36, 35, 38, 41, 40], 60, null),
        ("Brake, upwind", [12, 14, 13, 18, 22, 27, 33, 39], 35, "Pads worn down to 2 mm. New ones were ordered on the day of the inspection."),
        ("Yaw drive", [22, 21, 23, 22, 24, 23, 22, 23], 45, null),
        ("Tower bolts, ring 3", [48, 47, 49, 50, 48, 49, 51, 50], 80, null),
    ];

    private static Drawing Sign(Colour colour, string meaning, Shape.Path mark) => new(24, 24,
        new Shape.Ellipse(12, 12, 11, 11) { Fill = colour }, mark with { Stroke = new Pen(2.6, Colour.White) { Cap = LineCap.Round, Join = LineJoin.Round } }) { Height = 9, Description = meaning };

    /// <summary>The loads of eight quarters as bars, the last one in the colour of what it means.</summary>
    private static Drawing Trend(double[] loads, double most) => new(47, 10, [.. loads.Select((load, i) =>
        (Shape)new Shape.Rectangle(i * 6, 10 - load / most * 8, 5, load / most * 8) { Fill = i < loads.Length - 1 ? Colour.Hex("9fb3c8") : load > most ? Bad : Good })])
        { Description = $"from {loads[0]} to {loads[^1]} kN, with {most} allowed" };

    private static InlineDrawing In(Drawing sign) => new(sign, 1.3);

    public static Document Make() => new()
    {
        Font = Liberation.Sans, Title = "Inspection of turbine 7", Language = "en-GB", Style = new() { Size = 9.5, LineHeight = 1.25 },
        Headings = [new() { Size = 19, Colour = Ink }, new() { Size = 12, Colour = Ink }], HeadingSpaces = [new(0), new(Mm(4))],
        Page = new() { Margins = Mm(22), Numbers = NumberStyle.LowerRoman, FirstNumber = 4, Footer = new Paragraph("Turbine 7, yearly inspection", new Leader(' '), new PageNumber()) { Style = new() { Size = 8, Colour = Soft } } },
        Body =
        [
            new Heading(1, "Inspection of turbine 7"),
            new Paragraph("Wind farm Low Moor, 14 October 2026. ", In(Tick), " means that a part is in order, and ", In(Cross), " that it has to be mended before the turbine runs again."),
            new Heading(2, In(Cross), " Not to be started"),
            new Paragraph("Three of four parts are in order. The swept area is 5,027 m", new Text("2", TextStyle.Superscript), ", and the load on the brake grew from quarter to quarter ", new InlineDrawing(Trend(Parts[1].Loads, Parts[1].Most), 0.5), " until it was over what is allowed.") { Align = Align.Justify },
            new Table(Width.Share(), Width.Auto, new(Width.Auto) { LineUpAt = '.' }, new(Width.Auto) { LineUpAt = '.' }, Width.Auto)
            {
                Header = [new("Part", "Two years", "Now, kN", "Most, kN", "State")], RowLine = new(0.4, Colour.Grey(205)), Padding = 5,
                Rows = [.. Parts.Select(part => new TableRow(part.Name, new Cell(new Paragraph(new InlineDrawing(Trend(part.Loads, part.Most), 0.5))), $"{part.Loads[^1]}.0", $"{part.Most}.0",
                    new Cell(new Paragraph(part.Loads[^1] > part.Most ? [In(Cross), " mend", new Footnote(part.Note!)] : [In(Tick), " fine"]))))],
            },
            new Heading(2, "What was done"),
            new List(new Paragraph(In(Tick), " oil changed, 38 l"), new Paragraph(In(Tick), " bolts of ring 3 tightened to 780 Nm"), new Paragraph(In(Cross), " brake pads: waiting for delivery")),
        ],
    };
}
