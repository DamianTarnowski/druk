namespace Druk.Charts;

/// <summary>A small line without an axis, for a cell of a table or the end of a sentence: it shows only how something went.</summary>
public sealed record Sparkline : Canvas
{
    /// <summary>Makes a small line, 60 points wide unless told otherwise.</summary>
    /// <param name="values">The numbers. The line is broken where one is <see cref="double.NaN"/>.</param>
    public Sparkline(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        (Values, Width) = (Fixed<double>.Of(values), 60);
    }

    /// <summary>The numbers.</summary>
    public IReadOnlyList<double> Values { get; }

    /// <summary>Its height, in points.</summary>
    public double Height { get; init; } = 12;

    /// <summary>Its colour.</summary>
    public Colour Colour { get; init; } = Colour.Hex("257de0");

    /// <summary>How thick the line is, in points.</summary>
    public double LineWidth { get; init; } = 1;

    /// <inheritdoc/>
    protected override Drawing Draw(CanvasSpace space)
    {
        ArgumentNullException.ThrowIfNull(space);
        if (Values.Count > 20_000) throw space.Refuse("A small line shows 20000 numbers at the most.");
        if (!(Height >= 2 && Height <= 10_000 && LineWidth > 0 && LineWidth <= Height / 2)) throw space.Refuse(FormattableString.Invariant($"A small line {LineWidth} points thick does not go into {Height} points."));
        foreach (var value in Values) if (!(Math.Abs(value) <= Scale.Most) && !double.IsNaN(value)) throw space.Refuse(FormattableString.Invariant($"A number of a small line is {value}."));
        var known = Values.Where(double.IsFinite).ToArray();
        if (known.Length == 0) return new(space.Width, Height) { Description = "" };
        double dot = Math.Min(LineWidth * 1.6, Height / 4), low = known.Min(), high = known.Max(), width = space.Width - 2 * dot, height = Height - 2 * dot;
        if (!(width > 0)) throw space.Refuse("There is no room for a small line.");
        Shape.Point At(int i) => new(dot + (Values.Count == 1 ? width : width * i / (Values.Count - 1)), dot + (high > low ? (high - Values[i]) / (high - low) * height : height / 2));
        var shapes = new List<Shape>();
        var last = 0;
        for (int start = 0, end; start < Values.Count; start = end + 1)
        {
            for (end = start; end < Values.Count && !double.IsNaN(Values[end]); end++) last = end;
            if (end - start > 1) shapes.Add(new Shape.Polyline([.. Enumerable.Range(start, end - start).Select(At)]) { Stroke = new Pen(LineWidth, Colour) { Join = LineJoin.Round, Cap = LineCap.Round } });
            else if (end - start == 1) shapes.Add(new Shape.Ellipse(At(start).X, At(start).Y, Math.Min(LineWidth, dot)) { Fill = Colour });
        }
        shapes.Add(new Shape.Ellipse(At(last).X, At(last).Y, dot) { Fill = Colour });
        var places = Scale.Places(known);
        string Say(double value) => Scale.Write(value, places, space.Language, Math.Max(-low, high) >= 10_000);
        return new(space.Width, Height, shapes) { Description = known.Length <= 12 ? string.Join(", ", known.Select(Say)) : $"{Say(known[0])} \u2013 {Say(known[^1])}" };
    }
}
