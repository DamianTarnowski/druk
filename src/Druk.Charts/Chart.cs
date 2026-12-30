namespace Druk.Charts;

/// <summary>
/// Bars, lines, or both together over one axis. The axis ends on round numbers, labels are set in the font of the document, and the names of series stand where
/// they are needed: beside the ends of lines, or above the chart when there are several kinds of bars. With another <see cref="Look"/> it can be
/// dressed differently.
/// <code>
/// new Chart(["Jan", "Feb", "Mar"], new Bars("Sales", [310, 298, 342]), new Trend("Plan", [300, 310, 320]))
/// </code>
/// What cannot be read is refused rather than printed: names that do not fit, bars on an axis that does not start at zero, more series than colours.
/// </summary>
public sealed record Chart : Canvas
{
    /// <summary>Makes a chart.</summary>
    /// <param name="names">What the values belong to: months, places, products. One for every value of a series.</param>
    /// <param name="series">The numbers. Later ones lie over earlier ones, and lines always over bars.</param>
    public Chart(IReadOnlyList<string> names, params IReadOnlyList<Series> series)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(series);
        (Names, Series) = ([.. names], [.. series]);
    }

    /// <summary>What the values belong to.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The numbers.</summary>
    public IReadOnlyList<Series> Series { get; }

    /// <summary>Height of all of it in points. Unless set it is 150, and with <see cref="Sideways"/> as much as the bars need.</summary>
    public double? Height { get; init; }

    /// <summary>Whether bars of one name stand on one another, so that together they show the sum.</summary>
    public bool Stacked { get; init; }

    /// <summary>Whether the bars lie, with their names on the left. That is the way for long names. There can be no lines then.</summary>
    public bool Sideways { get; init; }

    /// <summary>The axis with the numbers.</summary>
    public Axis Axis { get; init; } = new();

    /// <summary>Lines across the whole chart, such as a target or an average, each with its name and value.</summary>
    public IReadOnlyList<Limit> Limits { get; init; } = [];

    /// <summary>Which values are written beside what shows them.</summary>
    public Labels Labels { get; init; } = Labels.Key;

    /// <summary>Colours and letters.</summary>
    public Look Look { get; init; } = new();

    /// <inheritdoc/>
    protected override Drawing Draw(CanvasSpace space)
    {
        ArgumentNullException.ThrowIfNull(space);
        return new Plot(this, space).Draw();
    }
}

/// <summary>Numbers that belong together, one for every name of the chart. Either <see cref="Bars"/> or a <see cref="Trend"/>.</summary>
/// <param name="Name">What the numbers are.</param>
/// <param name="Values">The numbers. <see cref="double.NaN"/> stands for one that is not known.</param>
public abstract record Series(string Name, IReadOnlyList<double> Values)
{
    /// <summary>Its colour. Unless set, the one that <see cref="Look.Colours"/> has at the place of this series.</summary>
    public Colour? Colour { get; init; }
}

/// <summary>Bars from zero to the values.</summary>
/// <param name="Name">What the numbers are.</param>
/// <param name="Values">The numbers. <see cref="double.NaN"/> stands for one that is not known.</param>
public sealed record Bars(string Name, IReadOnlyList<double> Values) : Series(Name, Values)
{
    /// <summary>The place of the bar the chart is about, counted from 0. The others are paler then, and this one has its value written on it.</summary>
    public int? Highlight { get; init; }
}

/// <summary>A line through the values, for what changes over time.</summary>
/// <param name="Name">What the numbers are.</param>
/// <param name="Values">The numbers. The line is broken where one is <see cref="double.NaN"/>.</param>
public sealed record Trend(string Name, IReadOnlyList<double> Values) : Series(Name, Values)
{
    /// <summary>Whether the room below the line is lightly filled. The axis starts at zero then, unless <see cref="Axis.From"/> says otherwise.</summary>
    public bool Filled { get; init; }

    /// <summary>Whether the line is dashed, as is usual for a plan or a forecast.</summary>
    public bool Dashed { get; init; }
}

/// <summary>A line across the whole chart.</summary>
/// <param name="Name">What it is, such as a target.</param>
/// <param name="Value">Where it lies.</param>
public sealed record Limit(string Name, double Value);

/// <summary>The axis with the numbers. Whatever is not set follows from the values.</summary>
public sealed record Axis
{
    /// <summary>Where it starts. With bars it cannot be above zero, because then their lengths would say something else than their values.</summary>
    public double? From { get; init; }

    /// <summary>Where it ends.</summary>
    public double? To { get; init; }

    /// <summary>How far its numbers are apart.</summary>
    public double? Step { get; init; }

    /// <summary>Leaves out the numbers and the thin lines. The values should then be written with <see cref="Labels.All"/>.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// Writes the numbers of the axis and the values. Unless set, they have as many decimal places as they need, spaces between thousands, and a comma or a point
    /// as is usual in the language of the text around.
    /// </summary>
    public Func<double, string>? Format { get; init; }
}

/// <summary>Which values are written beside what shows them.</summary>
public enum Labels
{
    /// <summary>The ones that matter: at the highest or the highlighted bar, and at the ends of lines.</summary>
    Key,

    /// <summary>None. Lines still have their names beside them.</summary>
    None,

    /// <summary>At every bar, and at the ends of lines. When bars are stacked it is their sum.</summary>
    All,
}
