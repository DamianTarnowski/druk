namespace Druk;

/// <summary>What somebody wrote about a part of the schema, in one or several languages.</summary>
internal sealed record Words(IReadOnlyList<(string Language, string Text)> All)
{
    /// <summary>What is said in this language, or else in the first one there is.</summary>
    public string In(string language)
    {
        if (All.Count == 1) return All[0].Text;
        var wanted = All.Any(one => Is(one.Language, language)) ? language : All[0].Language;
        return string.Join(' ', All.Where(one => Is(one.Language, wanted)).Select(one => one.Text));
    }

    /// <summary>Whether en-GB is en. What has no language is none of them.</summary>
    private static bool Is(string one, string wanted) => one.Equals(wanted, StringComparison.OrdinalIgnoreCase) || wanted.Length > 0 && one.Length > wanted.Length && one[wanted.Length] == '-' && one.StartsWith(wanted, StringComparison.OrdinalIgnoreCase);
}

/// <summary>An element or an attribute as a schema declares it.</summary>
internal sealed record Element(Name Name, bool IsAttribute, Words? Words, Name? TypeName, Kind? Inline, Name? Reference, bool IsMany, string? Fixed);

/// <summary>A sequence or a choice of a schema.</summary>
internal sealed record Group(Words? Words, bool IsChoice, bool IsMany, IReadOnlyList<object> Parts); // Element, Group or, for a named group, its Name

/// <summary>A sequence with words of its own over what stands in it, such as "1. Income from work", and the one around it.</summary>
internal sealed class Section(Words words, Section? above)
{
    public Words Words => words;

    public Section? Above => above;
}

/// <summary>A place in the contents of a type: the element, and the closest section around it.</summary>
internal readonly record struct Slot(Element Element, Section? Within)
{
    /// <summary>The first place of the closest group around it that may come again and again. </summary>
    public int Start { get; init; }

    /// <summary>The place behind that group, or 0 when there is none.</summary>
    public int End { get; init; }
}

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

    public Kind? InnerBase { get; set; }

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
    public Dictionary<Name, int[]> ByName { get; set; } = [];

    /// <summary>The same without the namespace, for files that do not keep to it.</summary>
    public Dictionary<string, int[]> ByLocal { get; set; } = [];

    /// <summary>
    /// The place of an element that follows the one at another place. A name that stands in several places of a type means the next of them, because a file keeps the order,
    /// unless the last one, or a group around it, may come again.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="after">The place of the one before it, or -1.</param>
    /// <returns>The place, or -1 when there is none.</returns>
    public int Next(Name name, int after)
    {
        if (!ByName.TryGetValue(name, out var places) && !ByLocal.TryGetValue(name.Local, out places)) return -1;
        if (places.Length == 1) return places[0];
        if (after >= 0)
        {
            var last = Slots[after];
            var isSame = Array.BinarySearch(places, after) >= 0;
            if (isSame && last.Element.IsMany) return after;
            if (last.End > 0)
            {
                if (From(after + 1) is var next and >= 0 && next < last.End) return next;
                if (From(last.Start) is var again and >= 0 && again <= after) return again;
            }
            if (From(after + 1) is var later and >= 0) return later;
            if (isSame) return after; // more often than the schema allows
        }
        return places[0];

        int From(int place)
        {
            var at = Array.BinarySearch(places, place);
            return at >= 0 ? place : ~at < places.Length ? places[~at] : -1;
        }
    }

    public Dictionary<string, Element> Attributes { get; set; } = [];

    /// <summary>0 before it was looked at, 1 while it is, 2 after that.</summary>
    public int State { get; set; }

    /// <summary>Whether 1 is the only value, so that it is a mark which is there or not.</summary>
    public bool IsMark => Values is { Count: 1 } && Values.ContainsKey("1");
}
