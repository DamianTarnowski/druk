namespace Druk.Layout;

/// <summary>How much width something needs, in points. Each is at least as large as the one before it.</summary>
internal readonly record struct Need
{
    public Need(double must, double least, double most) => (Must, Least, Most) = (must, Math.Max(must, least), Math.Max(Math.Max(must, least), most));

    /// <summary>With less it cannot be printed at all: the widest letter, or a code that must not shrink.</summary>
    public double Must { get; }

    /// <summary>With less, words are cut: the longest of them.</summary>
    public double Least { get; }

    /// <summary>What it would like best: no line broken but where the text says so.</summary>
    public double Most { get; }

    public static Need operator +(Need one, Need other) => new(one.Must + other.Must, one.Least + other.Least, one.Most + other.Most);

    public static Need operator +(Need one, double more) => new(one.Must + more, one.Least + more, one.Most + more);

    /// <summary>What two things need that stand one under the other.</summary>
    public Need Or(Need other) => new(Math.Max(Must, other.Must), Math.Max(Least, other.Least), Math.Max(Most, other.Most));
}
