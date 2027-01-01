namespace Druk.Charts;

/// <summary>Colours and letters of charts.</summary>
public sealed record Look
{
    /// <summary>
    /// The colours of series, in the order in which they are given out. Any two that stand side by side in it differ enough for people who do not tell red from
    /// green. When there are more series than colours the chart is refused: nobody could tell them apart.
    /// </summary>
    public IReadOnlyList<Colour> Colours { get; init => field = value is null ? Usual : Fixed<Colour>.Of(value); } = Usual;

    /// <summary>The thin lines behind the bars.</summary>
    public Colour Grid { get; init; } = Colour.Hex("e2e2e2");

    /// <summary>The line on which bars stand, and lines of a <see cref="Limit"/>.</summary>
    public Colour Base { get; init; } = Colour.Hex("666666");

    /// <summary>The colour of the paper, around the dots at the ends of lines.</summary>
    public Colour Paper { get; init; } = Colour.White;

    /// <summary>What differs from the text around in names and in the numbers of the axis.</summary>
    public TextStyle Small { get; init => field = value ?? new(); } = new() { Size = 8, Colour = Colour.Hex("666666") };

    /// <summary>What differs from the text around in the values that are written beside what shows them.</summary>
    public TextStyle Value { get; init => field = value ?? new(); } = new() { Size = 8.5, Bold = true };

    /// <summary>How thick a bar is at the most, in points.</summary>
    public double BarWidth { get; init; } = 18;

    /// <summary>How thick lines are, in points.</summary>
    public double LineWidth { get; init; } = 1.6;

    private static readonly Fixed<Colour> Usual = Fixed<Colour>.Of((ReadOnlySpan<Colour>)[Colour.Hex("257de0"), Colour.Hex("f47230"), Colour.Hex("00b894"), Colour.Hex("f2a600"), Colour.Hex("ee7fac"), Colour.Hex("008a17"), Colour.Hex("6a4ce2"), Colour.Hex("ec4647")]);
}
