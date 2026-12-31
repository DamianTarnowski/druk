namespace Druk;

/// <summary>
/// How the headings of one level are numbered. In the format <c>{1}</c> stands for the number of the heading of level 1, <c>{2}</c> of level 2 and so on, as in
/// <c>{1}.{2}</c>. A colon and a sign say how it is written: <c>{1:I}</c> and <c>{1:i}</c> in Roman numerals, <c>{1:A}</c> and <c>{1:a}</c> in letters. The rest stays as
/// it is, as in <c>Chapter {1}.</c>
/// </summary>
/// <param name="Format">What stands before the words of the heading.</param>
public sealed record HeadingNumber(string Format)
{
    /// <summary>Whether it starts from 1 again after a more important heading. In contracts, sections are often counted through all the chapters.</summary>
    public bool Restarts { get; init; } = true;

    /// <summary>A format, and counting from 1 again after a more important heading.</summary>
    public static implicit operator HeadingNumber(string format) => new(format);
}

/// <summary>The room around headings of one level.</summary>
/// <param name="Before">Above, in points. Left out at the top of a page.</param>
/// <param name="After">Below, in points.</param>
public sealed record HeadingSpace(double Before, double After = 0);
