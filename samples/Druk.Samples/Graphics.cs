using System.Globalization;
using Druk.Fonts;
using static Druk.Shape;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>One page with a logo from an SVG file, two charts put together from shapes, and a label with barcodes.</summary>
public static class Graphics
{
    private static readonly Colour Blue = Colour.Hex("257de0"), Orange = Colour.Hex("f47230"), Ink = Colour.Hex("191919"), Soft = Colour.Hex("666666"), Grid = Colour.Hex("e4e4e4"), Leaf = Colour.Hex("1f5a3c");

    private static readonly string[] Months = ["sty", "lut", "mar", "kwi", "maj", "cze", "lip", "sie", "wrz", "paź", "lis", "gru"];

    /// <summary>The kind of file a drawing program writes: a gradient, a style sheet, one shape used many times and a clip.</summary>
    public static Drawing Logo { get; } = Drawing.LoadSvg("""
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 120" width="120" height="120">
          <style>.sail{fill:#fff;fill-opacity:.94} .bar{stroke:#1f5a3c;stroke-width:1.1;fill:none}</style>
          <defs>
            <linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#2f8f5b"/><stop offset="1" stop-color="#1f5a3c"/></linearGradient>
            <radialGradient id="sun" cx=".5" cy=".5" r=".5"><stop offset=".55" stop-color="#ffd166"/><stop offset="1" stop-color="#ffd166" stop-opacity="0"/></radialGradient>
            <clipPath id="round"><circle cx="60" cy="60" r="56"/></clipPath>
            <g id="arm"><path class="sail" d="M2-6h15v-31q-8-3-15-1z"/><path class="bar" d="M0 0V-41M2-13h15M2-20h15M2-27h15M2-34h14M9.500-6v-32"/></g>
          </defs>
          <g clip-path="url(#round)">
            <rect width="120" height="120" fill="url(#sky)"/>
            <circle cx="88" cy="34" r="20" fill="url(#sun)"/>
            <path d="M-5 96c22-12 40-10 62-3s42 6 70-6v40H-5z" fill="#8bc34a"/>
            <path d="M-5 104c30-9 50 1 74 3s38-2 58-8v30H-5z" fill="#5f9e3a"/>
            <path d="M50 58h20l7 46H43z" fill="#fff"/><path d="M47 58q13-17 26 0z" fill="#1f5a3c"/>
            <path d="M55 104V91a5 5 0 0110 0v13z" fill="#1f5a3c"/>
            <g transform="translate(60 56) rotate(24)"><use href="#arm"/><use href="#arm" transform="rotate(90)"/><use href="#arm" transform="rotate(180)"/><use href="#arm" transform="rotate(270)"/><circle r="3.500" fill="#1f5a3c"/></g>
          </g>
          <circle cx="60" cy="60" r="57" fill="none" stroke="#1f5a3c" stroke-width="3"/>
        </svg>
        """u8) with { Width = 54, Description = "Znak Młyna Łąkowego: wiatrak na łące" };

    public static Document Make() => new()
    {
        Font = Liberation.Sans,
        Title = "Młyn Łąkowy w 2026 roku",
        Language = "pl-PL",
        Style = new() { Size = 10, Colour = Ink },
        Gap = 9,
        Page = new() { Margins = Mm(18), Footer = new Row(new Paragraph("Firma i liczby są zmyślone.") { Style = new() { Size = 8, Colour = Soft } }, new RowItem(Logo with { Width = 14 }, Width.Auto)) { Align = VerticalAlign.Middle } },
        Body =
        [
            new Row(new RowItem(Logo, Width.Auto), new Column(new Paragraph("Młyn Łąkowy") { Style = new() { Size = 24, Bold = true, Colour = Leaf } }, new Paragraph("Rok 2026 w dwóch wykresach i na jednej etykiecie") { Style = new() { Colour = Soft } }) { Gap = 1 }) { Gap = 14, Align = VerticalAlign.Middle },
            Title("Sprzedaż mąki najwyższa jesienią", "Tony w miesiącu"),
            Bars([312, 298, 341, 356, 330, 287, 264, 301, 398, 447, 421, 389]),
            Title("Żyto dogoniło pszenicę", "Średnia cena skupu, zł za tonę"),
            Lines([("Pszenica", Blue, [905, 918, 932, 927, 910, 884, 846, 822, 815, 828, 841, 850]), ("Żyto", Orange, [655, 661, 670, 689, 702, 711, 698, 705, 729, 758, 781, 804])]),
            Title("Etykieta zbiorcza", "Karton 12 × 1 kg"),
            new Frame(new Row(
                new RowItem(new Column(
                    new Paragraph("Mąka pszenna typ 500") { Style = new() { Size = 13, Bold = true } },
                    new Paragraph("Partia L26-1204, najlepiej zużyć przed 31.05.2027") { Style = new() { Size = 9, Colour = Soft } },
                    new Barcode("(02)05901234123457(15)270531(37)12(10)L26-1204", BarcodeKind.Gs1128) { ModuleWidth = Mm(0.32), Height = Mm(16), QuietZone = 10, Align = Align.Left, Style = new() { Size = 8 }, Description = "Kod GS1-128 kartonu" }) { Gap = 6 }, Width.Share()),
                new RowItem(new Barcode("590123412345", BarcodeKind.Ean13) { Height = Mm(20), Description = "Kod EAN-13 opakowania" }, Width.Auto)) { Gap = 10, Align = VerticalAlign.Bottom }) { Padding = 12, Border = new(0.8, Leaf), CornerRadius = 6 },
        ],
    };

    private static Column Title(string title, string unit) =>
        new(new Paragraph(title) { Style = new() { Size = 12.5, Bold = true } }, new Paragraph(unit) { Style = new() { Size = 8.5, Colour = Soft } }) { Gap = 1, SpaceBefore = 6, KeepWithNext = true };

    private const double Wide = 493, High = 142, Left = 30, Top = 8, Bottom = 124; // the canvas, and the edges of the plot on it

    private static readonly TextStyle Small = new() { Size = 8, Colour = Soft };

    private static double X(double month) => Left + (Wide - Left) / 12 * (month + 0.5);

    /// <summary>Lines across with their numbers, and the months.</summary>
    private static IEnumerable<Shape> Frame(double from, double to, double step, Func<double, double> y)
    {
        for (var value = from; value <= to; value += step)
        {
            yield return new Shape.Line(Left, y(value), Wide, y(value)) { Stroke = new Pen(0.6, value == from ? Soft : Grid) };
            yield return new Label(value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '\u00A0'), Left - 6, y(value)) { Style = Small, Anchor = Align.Right, Vertical = VerticalAlign.Middle };
        }
        for (var i = 0; i < 12; i++) yield return new Label(Months[i], X(i), Bottom + 6) { Style = Small, Anchor = Align.Centre, Vertical = VerticalAlign.Top };
    }

    private static Drawing Bars(double[] values)
    {
        const double Thick = 20, Most = 500;
        static double Y(double value) => Bottom - (Bottom - Top) * value / Most;
        var best = Array.IndexOf(values, values.Max());
        return new(Wide, High,
        [
            .. Frame(0, Most, 100, Y),
            // Round above and square below, where the bars stand on the line.
            .. values.Select((value, i) => new Shape.Path(Step.Move(X(i) - Thick / 2, Bottom), Step.Line(X(i) - Thick / 2, Y(value) + 3), Step.Curve(X(i) - Thick / 2, Y(value) + 1.3, X(i) - Thick / 2 + 1.3, Y(value), X(i) - Thick / 2 + 3, Y(value)),
                Step.Line(X(i) + Thick / 2 - 3, Y(value)), Step.Curve(X(i) + Thick / 2 - 1.3, Y(value), X(i) + Thick / 2, Y(value) + 1.3, X(i) + Thick / 2, Y(value) + 3), Step.Line(X(i) + Thick / 2, Bottom), Step.Close) { Fill = i == best ? Blue : Colour.Hex("9dc8f7") }),
            new Label($"{values[best]} t", X(best), Y(values[best]) - 4) { Anchor = Align.Centre, Style = new() { Size = 9, Bold = true } },
        ]) { Description = "Wykres słupkowy: sprzedaż mąki w kolejnych miesiącach, od 264 ton w lipcu do 447 ton w październiku" };
    }

    private static Drawing Lines((string Name, Colour Colour, double[] Values)[] series)
    {
        const double From = 600, To = 1000;
        static double Y(double value) => Bottom - (Bottom - Top) * (value - From) / (To - From);
        return new(Wide, High,
        [
            .. Frame(From, To, 100, Y),
            .. series.SelectMany(one => (Shape[])
            [
                new Shape.Path([Step.Move(X(0), Bottom), .. one.Values.Select((value, i) => Step.Line(X(i), Y(value))), Step.Line(X(11), Bottom), Step.Close]) { Fill = new Paint.Linear(0, Top, 0, Bottom, new Paint.Stop(0, one.Colour with { Opacity = 0.16 }), new Paint.Stop(1, one.Colour with { Opacity = 0 })) },
                new Polyline([.. one.Values.Select((value, i) => new Point(X(i), Y(value)))]) { Stroke = new Pen(1.6, one.Colour) { Join = LineJoin.Round, Cap = LineCap.Round } },
                new Ellipse(X(11), Y(one.Values[^1]), 3.4, 3.4) { Fill = one.Colour, Stroke = new Pen(1.4, Colour.White) },
                new Label($"{one.Name}", X(0), Y(one.Values[0]) - 7) { Style = new() { Size = 9, Bold = true } },
                new Label($"{one.Values[^1]}", Wide, Y(one.Values[^1])) { Anchor = Align.Right, Vertical = VerticalAlign.Middle, Style = new() { Size = 9, Bold = true } },
            ]),
        ]) { Description = "Wykres liniowy: cena pszenicy spadła w ciągu roku z 905 do 850 zł za tonę, a żyta wzrosła z 655 do 804 zł" };
    }
}
