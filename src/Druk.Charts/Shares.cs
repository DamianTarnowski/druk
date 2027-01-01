using Druk.Pdf;

namespace Druk.Charts;

/// <summary>
/// How one whole is divided: a ring, and beside it the name, the amount and the percentage of every part. Where there is no room beside it they stand below.
/// <code>
/// new Shares(new("Flour", 447), new("Groats", 212), new("Bran", 96)) { Middle = "755 t" }
/// </code>
/// </summary>
public sealed record Shares : Canvas
{
    /// <summary>Makes a ring.</summary>
    /// <param name="parts">The parts, in the order in which they go around from the top. Largest first is easiest to read.</param>
    public Shares(params IReadOnlyList<Part> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        Parts = Fixed<Part>.Of(parts);
    }

    /// <summary>The parts.</summary>
    public IReadOnlyList<Part> Parts { get; }

    /// <summary>How wide and high the ring is, in points.</summary>
    public double Size { get; init; } = 110;

    /// <summary>Words inside the ring, such as the sum. <c>\n</c> starts a new line. They are made smaller when they need it.</summary>
    public string? Middle { get; init; }

    /// <summary>Leaves the amounts out and the percentages in.</summary>
    public bool OnlyPercent { get; init; }

    /// <summary>Leaves the percentages out, for amounts that are percentages themselves and would be there twice, once rounded.</summary>
    public bool OnlyAmounts { get; init; }

    /// <summary>Writes the amounts. Unless set they look like the numbers of a <see cref="Chart"/>.</summary>
    public Func<double, string>? Format { get; init; }

    /// <summary>Colours and letters.</summary>
    public Look Look { get; init => field = value ?? new(); } = new();

    /// <inheritdoc/>
    protected override Drawing Draw(CanvasSpace space)
    {
        ArgumentNullException.ThrowIfNull(space);
        if (Parts.Count is 0 or > 1000) throw space.Refuse($"A ring has {Parts.Count} parts; it can show from 1 to 1000.");
        if (!(Size >= 20 && Size <= 10_000)) throw space.Refuse(FormattableString.Invariant($"A ring is {Size} points wide; it has to be from 20 to 10000."));
        var sum = 0.0;
        for (var i = 0; i < Parts.Count; i++)
        {
            var part = Parts[i] ?? throw space.Refuse("A ring has a part that is null.");
            if (!(part.Value >= 0 && part.Value <= Scale.Most)) throw space.Refuse(FormattableString.Invariant($"The part '{part.Name}' is {part.Value}. A part of a whole is never less than nothing."));
            if (part.Colour is null && i >= Look.Colours.Count) throw space.Refuse($"The look of a chart has {Look.Colours.Count} colours, and '{part.Name}' would need another. Join the smallest parts into one.");
            sum += part.Value;
        }
        if (!(sum > 0)) throw space.Refuse("All parts of a ring are zero, so there is nothing to divide.");

        var percents = Percents([.. Parts.Select(part => part.Value / sum * 100)]);
        var places = Scale.Places(Parts.Select(part => part.Value));
        var largest = Parts.Max(part => part.Value);
        var amounts = Parts.Select(part => OnlyPercent ? "" : Format is { } format ? format(part.Value) ?? "" : Scale.Write(part.Value, places, space.Language, largest >= 10_000)).ToArray();
        if (OnlyAmounts) (amounts, percents) = (Array.ConvertAll(amounts, _ => ""), amounts); // they stand where the percentages would

        TextStyle plain = Look.Value with { Bold = false }, small = Look.Small with { Size = Look.Value.Size };
        double names = Parts.Max(part => space.Measure(part.Name ?? "", plain)), most = amounts.Max(amount => space.Measure(amount, small)), percent = percents.Max(text => space.Measure(text, Look.Value));
        const double Key = 12, Apart = 14;
        var wide = Key + names + (most > 0 ? Apart + most : 0) + Apart + percent;
        var row = space.CapHeight(Look.Value) * 2.6;
        var list = row * Parts.Count;
        var beside = Size + 20 + wide <= space.Width;
        if (!beside && !(Math.Max(Size, wide) <= space.Width)) throw space.Refuse(FormattableString.Invariant($"A ring of {Size:0.#} points or the names of its parts need {Math.Max(Size, wide):0} points, and there is room for {space.Width:0}. Make the ring smaller or the names shorter."));
        var left = beside ? Size + 20 : 0;
        if (!beside) wide = Math.Min(space.Width, Math.Max(wide, Size * 2));
        var height = beside ? Math.Max(Size, list) : Size + 10 + list;
        var shapes = new List<Shape>();
        double x = beside ? Size / 2 : wide / 2, y = beside ? height / 2 : Size / 2, outer = Size / 2, inner = outer * 0.62, turn = 0;
        if (!beside && x < outer) x = outer;
        for (var i = 0; i < Parts.Count; i++)
        {
            var colour = Parts[i].Colour ?? Look.Colours[i];
            var share = Parts[i].Value / sum;
            if (share > 0) shapes.Add(Ring.Piece(x, y, outer, inner, turn, share, colour));
            turn += share;
            var middle = (beside ? (height - list) / 2 : Size + 10) + (i + 0.5) * row;
            shapes.Add(new Shape.Rectangle(left, middle - 3.5, 7, 7) { CornerRadius = 1.5, Fill = colour });
            shapes.Add(new Shape.Label(Parts[i].Name ?? "", left + Key, middle) { Style = plain, Vertical = VerticalAlign.Middle });
            if (amounts[i].Length > 0) shapes.Add(new Shape.Label(amounts[i], left + wide - percent - Apart, middle) { Style = small, Anchor = Druk.Align.Right, Vertical = VerticalAlign.Middle });
            shapes.Add(new Shape.Label(percents[i], left + wide, middle) { Style = Look.Value, Anchor = Druk.Align.Right, Vertical = VerticalAlign.Middle });
        }
        if (!string.IsNullOrEmpty(Middle))
        {
            var lines = Middle.ReplaceLineEndings("\n").Split('\n');
            var style = Look.Value with { Size = Size * 0.13 };
            // Lines above and below the middle have less room, because the ring is round there.
            var fits = lines.Select((line, i) => space.Measure(line, style) is var length && Math.Abs(i - (lines.Length - 1) / 2.0) * 1.25 + 0.4 is var far ? inner * 0.92 / Math.Sqrt(length * length / 4 + far * far * style.Size!.Value * style.Size.Value) : 1).Min();
            if (fits * style.Size < Math.Min(5, Size * 0.13)) throw space.Refuse($"'{Middle}' does not fit inside the ring. Make the ring larger, or divide the words into lines.");
            if (fits < 1) style = style with { Size = Math.Floor(style.Size!.Value * fits * 100) / 100 };
            for (var i = 0; i < lines.Length; i++) shapes.Add(new Shape.Label(lines[i], x, y + (i - (lines.Length - 1) / 2.0) * 1.25 * style.Size!.Value) { Style = style, Anchor = Druk.Align.Centre, Vertical = VerticalAlign.Middle });
        }
        var words = string.Join(", ", Parts.Select((part, i) => string.Join(' ', new[] { part.Name, amounts[i], percents[i] }.Where(word => !string.IsNullOrEmpty(word)))));
        return new(Math.Max(left + wide, Size), height, shapes) { Description = string.IsNullOrEmpty(Middle) ? words : $"{Middle.ReplaceLineEndings(" ")}: {words}" };
    }

    /// <summary>Whole percentages that make a hundred together: those that lost most by rounding down get one more.</summary>
    internal static string[] Percents(double[] exact)
    {
        var whole = Array.ConvertAll(exact, value => (int)Math.Floor(value + 1e-9));
        foreach (var i in Enumerable.Range(0, exact.Length).OrderByDescending(i => exact[i] - whole[i]).Take(Math.Max(0, 100 - whole.Sum()))) whole[i]++;
        return [.. whole.Select((value, i) => value == 0 && exact[i] > 0 ? "<1%" : FormattableString.Invariant($"{value}%"))];
    }
}

/// <summary>One part of a whole.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Value">How much of it there is.</param>
public sealed record Part(string Name, double Value)
{
    /// <summary>Its colour. Unless set, the one that <see cref="Look.Colours"/> has at the place of this part.</summary>
    public Colour? Colour { get; init; }
}

internal static class Ring
{
    /// <summary>A piece of a ring, with half of a thin gap at either end.</summary>
    /// <param name="x">The middle of the ring.</param>
    /// <param name="y">The middle of the ring.</param>
    /// <param name="outer">The radius outside.</param>
    /// <param name="inner">The radius inside.</param>
    /// <param name="from">Where it starts, in parts of the way around, clockwise from the top.</param>
    /// <param name="share">How much of the way around it takes.</param>
    /// <param name="colour">Its colour.</param>
    public static Shape Piece(double x, double y, double outer, double inner, double from, double share, Colour colour)
    {
        if (share > 0.99999) return new Shape.Path([.. Arc(x, y, outer, 0, 1, true), Shape.Step.Close, .. Arc(x, y, inner, 0, 1, true), Shape.Step.Close]) { Fill = colour, EvenOdd = true };
        // The same gap inside and outside, so a smaller angle outside. A piece narrower than the gap keeps a third of itself.
        double Trim(double radius) => Math.Min(0.6 / (radius * 2 * Math.PI), share / 3);
        double far = Trim(outer), near = Trim(inner);
        return new Shape.Path([.. Arc(x, y, outer, from + far, from + share - far, true), .. Arc(x, y, inner, from + share - near, from + near, false), Shape.Step.Close]) { Fill = colour };
    }

    private static List<Shape.Step> Arc(double x, double y, double radius, double from, double to, bool starts)
    {
        var steps = new List<Shape.Step>();
        var parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) * 4 - 1e-9));
        var sweep = (to - from) * 2 * Math.PI / parts;
        var handle = Rounding.To(4.0 / 3 * Math.Tan(sweep / 4), 9) * radius;
        var (sin, cos) = At(0);
        steps.Add(starts ? Shape.Step.Move(x + radius * sin, y - radius * cos) : Shape.Step.Line(x + radius * sin, y - radius * cos));
        for (var i = 1; i <= parts; i++)
        {
            var (nextSin, nextCos) = At(i);
            steps.Add(Shape.Step.Curve(x + radius * sin + handle * cos, y - radius * cos + handle * sin, x + radius * nextSin - handle * nextCos, y - radius * nextCos - handle * nextSin, x + radius * nextSin, y - radius * nextCos));
            (sin, cos) = (nextSin, nextCos);
        }
        return steps;

        // Sine and cosine may differ in the last digit from one processor to another.
        (double Sin, double Cos) At(int i) => Math.SinCos(from * 2 * Math.PI + sweep * i) is var (s, c) ? (Rounding.To(s, 9), Rounding.To(c, 9)) : default;
    }
}
