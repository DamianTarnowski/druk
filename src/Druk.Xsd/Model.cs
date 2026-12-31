namespace Druk;

/// <summary>What somebody wrote about a part of the schema, in one or several languages.</summary>
internal sealed record Words(IReadOnlyList<(string Language, string Text)> All)
{
    /// <summary>What is said in this language, or else in the first one there is.</summary>
    public string In(string language)
    {
        var wanted = All.Any(one => one.Language.StartsWith(language, StringComparison.OrdinalIgnoreCase)) ? language : All[0].Language;
        return All.Count == 1 ? All[0].Text : string.Join(' ', All.Where(one => one.Language.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).Select(one => one.Text));
    }
}

/// <summary>An element or an attribute as a schema declares it.</summary>
internal sealed record Element(Name Name, Words? Words, Name? TypeName, Kind? Inline, Name? Reference, bool IsMany, string? Fixed);

/// <summary>A sequence or a choice of a schema.</summary>
internal sealed record Group(Words? Words, bool IsChoice, IReadOnlyList<object> Parts); // Element, Group or, for a named group, its Name

/// <summary>A sequence with words of its own over what stands in it, such as "1. Income from work", and the one around it.</summary>
internal sealed class Section(Words words, Section? above)
{
    public Words Words => words;

    public Section? Above => above;
}

/// <summary>A place in the contents of a type: the element, and the closest section around it.</summary>
internal readonly record struct Slot(Element Element, Section? Within);

/// <summary>What a value is made of, as far as it matters for writing it.</summary>
internal enum Basis
{
    Text, Decimal, Integer, Day, Time, Truth, Bytes,
}

/// <summary>A type of a schema. What others say about it, its base and the groups it uses, is looked up once by <see cref="SchemaReader"/>.</summary>
internal sealed class Kind
{
    public static readonly Kind Unknown = new();

    // ---- as the schema has it ----

    public string? Name { get; init; }

    public Words? Words { get; init; }

    public Name? BaseName { get; init; }

    public Kind? InnerBase { get; init; }

    /// <summary>Whether it adds to its base. Otherwise it says again what stays of it.</summary>
    public bool Extends { get; init; }

    public Group? Content { get; init; }

    public IReadOnlyList<Element> OwnAttributes { get; init; } = [];

    public IReadOnlyList<Name> AttributeGroups { get; init; } = [];

    public IReadOnlyList<Kind> Members { get; init; } = [];

    public IReadOnlyList<Name> MemberNames { get; init; } = [];

    public IReadOnlyList<(string Value, Words? Words)> OwnValues { get; init; } = [];

    public int? OwnPlaces { get; init; }

    /// <summary>Whether text may stand between its elements, or anything at all.</summary>
    public bool IsOpen { get; init; }

    // ---- with all that it takes from others ----

    public Basis Basis { get; set; }

    /// <summary>How many decimal places a number may have, when the schema says so.</summary>
    public int? Places { get; set; }

    /// <summary>Whether it is an amount of money by its name, or that of a type it was made from.</summary>
    public bool IsMoney { get; set; }

    /// <summary>The values it allows, with the words for them, or nothing when it allows any.</summary>
    public Dictionary<string, Words?>? Values { get; set; }

    public Slot[] Slots { get; set; } = [];

    /// <summary>The slots by the name of the element. One name may stand in several places.</summary>
    public Dictionary<string, int[]> ByName { get; set; } = [];

    public Dictionary<string, Element> Attributes { get; set; } = [];

    /// <summary>0 before it was looked at, 1 while it is, 2 after that.</summary>
    public int State { get; set; }

    /// <summary>Whether 1 is the only value, so that it is a mark which is there or not.</summary>
    public bool IsMark => Values is { Count: 1 } && Values.ContainsKey("1");
}
