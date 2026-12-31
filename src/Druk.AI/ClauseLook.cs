namespace Druk;

/// <summary>
/// How the sections and clauses of a contract are counted that a model writes, and what its texts call them. The model gives clauses short names and refers to them as
/// <c>[[payment]]</c>; the numbers are Druk's own, so they are right after every change.
/// </summary>
/// <param name="Heading">The number of a section, with <c>{0}</c> for the number itself: <c>§ {0}</c>, <c>{0}.</c>, or <c>Article {0:I}</c> with a Roman one, as in <see cref="HeadingNumber"/>.</param>
/// <param name="Levels">The clauses of a section, the points under a clause and so on, from the outermost level. One to six.</param>
public sealed record ClauseLook(string Heading, params IReadOnlyList<ClauseLevel> Levels)
{
    /// <summary>The number of a section, with <c>{0}</c> for the number itself.</summary>
    /// <exception cref="ArgumentException">There is no <c>{0}</c> in it, or something else in braces.</exception>
    public string Heading { get; init => field = Checked(value); } = Checked(Heading);

    /// <summary>The clauses of a section, the points under a clause and so on, from the outermost level.</summary>
    /// <exception cref="ArgumentException">There are none, or more than six.</exception>
    public IReadOnlyList<ClauseLevel> Levels { get; init => field = Checked(value); } = Checked(Levels);

    /// <summary>How much a reference says of where a clause is. Unless set, "ust. 2" in the same section and "§ 3 ust. 2" in another one.</summary>
    public NumberPath Path { get; init; }

    /// <summary>As in Polish contracts: § 1, under it 1., 1) and a). A text says "§ 3 ust. 2 pkt 1 lit. a".</summary>
    public static ClauseLook Polish { get; } = new("§ {0}", new ClauseLevel(List.Numbers, "ust. {0}"), new ClauseLevel(number => Written(number, '1') + ")", "pkt {0}"), new ClauseLevel(List.Letters, "lit. {0}"));

    /// <summary>As in many English contracts: 1., under it 1.1, (a) and (i). A text says "3.2(a)", also in the same section, and the model writes the word clause before it.</summary>
    public static ClauseLook English { get; } = new("{0}.", new ClauseLevel((section, number) => (section is { } its ? Written(its, '1') + "." : "") + Written(number, '1') + (section is null ? "." : "")),
        new ClauseLevel(number => $"({Written(number, 'a')})"), new ClauseLevel(number => $"({Written(number, 'i')})"))
    {
        Path = NumberPath.Whole,
    };

    private static string Written(int number, char kind) => Layout.Chapters.Write(number, kind);

    /// <summary>The number of a section as a document has it, where the title is a heading of the first level.</summary>
    internal string Format => Heading.Replace("{0", "{2", StringComparison.Ordinal);

    /// <summary>What stands before the clauses of a level in a section.</summary>
    internal Func<int, string> Marker(int level, int? section)
    {
        var marker = Levels[Math.Min(level, Levels.Count) - 1].Marker;
        return number => marker(section, number);
    }

    /// <summary>The number of a section as it is printed.</summary>
    internal string Number(int number)
    {
        var (at, end) = (Heading.IndexOf('{', StringComparison.Ordinal), Heading.IndexOf('}', StringComparison.Ordinal));
        return Heading[..at] + Layout.Chapters.Write(number, end - at == 2 ? '1' : Heading[end - 1]) + Heading[(end + 1)..];
    }

    private static string Checked(string heading)
    {
        ArgumentNullException.ThrowIfNull(heading);
        var at = heading.IndexOf('{', StringComparison.Ordinal);
        var end = at < 0 ? -1 : heading.IndexOf('}', at);
        if (end < 0 || heading[(at + 1)..end] is not { } inside || inside[0..Math.Min(1, inside.Length)] != "0" || Layout.Chapters.Place("1" + inside[1..]) is null || heading.AsSpan(0, at).Contains('}') || heading.AsSpan(end + 1).IndexOfAny('{', '}') >= 0)
            throw new ArgumentException($"There has to be one {{0}} in '{heading}', where the number belongs.");
        return heading;
    }

    private static ClauseLevel[] Checked(IReadOnlyList<ClauseLevel> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (levels.Count is 0 or > 6) throw new ArgumentException("There have to be one to six levels of clauses.");
        foreach (var level in levels) ArgumentNullException.ThrowIfNull(level, nameof(levels));
        return [.. levels];
    }
}

/// <summary>One level of the clauses in a <see cref="ClauseLook"/>.</summary>
/// <param name="Marker">What stands before a clause, made from the number of its section, if that has one, and its own.</param>
/// <param name="Reference">What a text calls it, as in <see cref="List.Reference"/>: <c>ust. {0}</c>. Left out, it is what stands before the clause.</param>
public sealed record ClauseLevel(Func<int?, int, string> Marker, string? Reference = null)
{
    /// <summary>A level whose clauses do not say the number of the section, as in <see cref="List.Marker"/>.</summary>
    /// <param name="marker">What stands before a clause, made from its number, such as <see cref="List.Letters"/>.</param>
    /// <param name="reference">What a text calls it.</param>
    public ClauseLevel(Func<int, string> marker, string? reference = null) : this(marker is null ? null! : (_, number) => marker(number), reference)
    {
    }

    /// <summary>What stands before a clause, made from the number of its section, if that has one, and its own.</summary>
    public Func<int?, int, string> Marker { get; init => field = value ?? throw new ArgumentNullException(nameof(value)); } = Marker ?? throw new ArgumentNullException(nameof(Marker));

    /// <summary>What a text calls it, with <c>{0}</c> for the number.</summary>
    /// <exception cref="ArgumentException">There is no <c>{0}</c> in it.</exception>
    public string? Reference { get; init => field = Checked(value); } = Checked(Reference);

    private static string? Checked(string? reference) => reference is null || reference.Contains("{0}", StringComparison.Ordinal) ? reference : throw new ArgumentException($"There has to be a {{0}} in '{reference}', where the number belongs.");
}
