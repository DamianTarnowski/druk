using System.Globalization;

namespace Druk;

/// <summary>
/// Reads schemas (W3C XML Schema 1.0, and what 1.1 has beyond it is passed over). It wants to know what things are called, what they may hold and which words the schema
/// has for them, and does not check whether a file keeps to it. So nothing is built that could grow beyond the schema itself: a type that holds itself is no matter,
/// and one that may stand a million times is as cheap as one that may stand once.
/// </summary>
internal sealed class SchemaReader
{
    public const int MostNodes = 4_000_000, MostDepth = 256;
    private const long MostWork = 20_000_000;
    private const int SlotWork = 10; // a place in a type takes more memory than time

    private readonly Dictionary<Name, Kind> _types = [];
    private readonly Dictionary<Name, Group> _groups = [];
    private readonly Dictionary<Name, (IReadOnlyList<Element> Own, IReadOnlyList<Name> Others)> _attributeGroups = [];
    private readonly Dictionary<Name, Element> _attributes = [];
    private readonly List<Kind> _all = [];
    private readonly List<(Name Name, Kind Kind, bool Keeps)> _remade = [];
    private long _work;

    public Dictionary<Name, Element> Elements { get; } = [];

    /// <summary>Elements that stand for another one wherever that is allowed.</summary>
    public HashSet<Name> Substitutes { get; } = [];

    public HashSet<string> Spaces { get; } = [];

    /// <summary>Namespaces that the schemas ask for.</summary>
    public HashSet<string> Wanted { get; } = [];

    public void Add(Node schema)
    {
        var space = schema.Attribute("targetNamespace") ?? "";
        Spaces.Add(space);
        var one = new File(this, space, schema.Attribute("elementFormDefault") == "qualified", schema.Attribute("attributeFormDefault") == "qualified");
        foreach (var part in schema.Elements) one.Take(part);
    }

    // ---- one file ----

    private sealed class File(SchemaReader all, string space, bool qualified, bool qualifiedAttributes)
    {
        public void Take(Node part)
        {
            if (part.Name.Space != Tree.Xsd) return;
            var name = new Name(space, part.Attribute("name")?.Trim() ?? "");
            switch (part.Local)
            {
                case "import":
                    all.Wanted.Add(part.Attribute("namespace") ?? "");
                    break;
                case "redefine" or "override": // these win over what they speak of, whichever file came first
                    foreach (var inner in part.Elements)
                        if (inner.Name.Space == Tree.Xsd && inner.Local is "complexType" or "simpleType" && new Name(space, inner.Attribute("name")?.Trim() ?? "") is var other)
                            all._remade.Add((other, inner.Local == "complexType" ? Complex(inner, other.Local) : Simple(inner, other.Local), part.Local == "redefine"));
                        else Take(inner);
                    break;
                case "element":
                    all.Elements.TryAdd(name, Element(part, name));
                    if (part.Attributes.Exists(one => one.Local == "substitutionGroup")) all.Substitutes.Add(name);
                    break;
                case "attribute":
                    all._attributes.TryAdd(name, Element(part, name));
                    break;
                case "complexType":
                    all._types.TryAdd(name, Complex(part, name.Local));
                    break;
                case "simpleType":
                    all._types.TryAdd(name, Simple(part, name.Local));
                    break;
                case "group":
                    if (Particle(part) is { } group) all._groups.TryAdd(name, group);
                    break;
                case "attributeGroup":
                    all._attributeGroups.TryAdd(name, Attributes(part));
                    break;
            }
        }

        private Element Element(Node part, Name name)
        {
            Kind? inline = null;
            foreach (var inner in part.Elements)
                if (inner.Name.Space == Tree.Xsd)
                    inline = inner.Local switch { "complexType" => Complex(inner, null), "simpleType" => Simple(inner, null), _ => inline };
            return new(name, part.Local == "attribute", WordsOf(part) ?? inline?.Words, Reference(part, "type"), inline, null, IsMany(part), part.Attribute("fixed"));
        }

        /// <summary>An element or an attribute inside a type, which may be only the name of one that stands elsewhere.</summary>
        private Element Inner(Node part)
        {
            if (Reference(part, "ref") is { } reference) return new(reference, part.Local == "attribute", WordsOf(part), null, null, reference, IsMany(part), part.Attribute("fixed"));
            var isQualified = part.Attribute("form") is { } form ? form == "qualified" : part.Local == "attribute" ? qualifiedAttributes : qualified;
            return Element(part, new(isQualified ? space : "", part.Attribute("name")?.Trim() ?? ""));
        }

        private Kind Complex(Node part, string? name)
        {
            var (holder, isOpen, extends) = (part, part.Attribute("mixed") is "true" or "1", false);
            foreach (var inner in part.Elements)
                if (inner.Name.Space == Tree.Xsd && inner.Local is "complexContent" or "simpleContent")
                {
                    isOpen |= inner.Attribute("mixed") is "true" or "1";
                    foreach (var way in inner.Elements)
                        if (way.Name.Space == Tree.Xsd && way.Local is "extension" or "restriction") (holder, extends) = (way, way.Local == "extension");
                }
            var (own, groups) = Attributes(holder);
            return Keep(new()
            {
                Name = name, Words = WordsOf(part), BaseName = ReferenceEquals(holder, part) ? null : Reference(holder, "base"), Extends = extends, Content = Particle(holder), OwnAttributes = own, AttributeGroups = groups,
                IsOpen = isOpen || HasAny(holder, 0), OwnValues = Values(holder), OwnPlaces = Places(holder),
            });
        }

        private Kind Simple(Node part, string? name)
        {
            foreach (var way in part.Elements)
            {
                if (way.Name.Space != Tree.Xsd) continue;
                List<Kind> inner = [.. way.Elements.Where(one => one.Name.Space == Tree.Xsd && one.Local == "simpleType").Select(one => Simple(one, null))];
                switch (way.Local)
                {
                    case "restriction":
                        return Keep(new() { Name = name, Words = WordsOf(part), BaseName = Reference(way, "base"), InnerBase = inner.FirstOrDefault(), OwnValues = Values(way), OwnPlaces = Places(way) });
                    case "union":
                        return Keep(new() { Name = name, Words = WordsOf(part), Members = inner, MemberNames = [.. (way.Attributes.Find(one => one.Local == "memberTypes")?.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(one => one.Split(' ', 2)).Select(one => new Name(one[0], one[^1]))] });
                }
            }
            return Keep(new() { Name = name, Words = WordsOf(part) }); // a list, which is written as it is
        }

        private Kind Keep(Kind kind)
        {
            all._all.Add(kind);
            return kind;
        }

        private static List<(string, Words?)> Values(Node way) => [.. way.Elements.Where(one => one.Local == "enumeration").Select(one => (Node.Line(one.Attribute("value") ?? "") ?? "", WordsOf(one)))];

        private static int? Places(Node way) => way["fractionDigits"]?.Attribute("value") is { } said && int.TryParse(said, NumberStyles.None, CultureInfo.InvariantCulture, out var places) ? places : null;

        private (IReadOnlyList<Element>, IReadOnlyList<Name>) Attributes(Node holder) =>
            ([.. holder.Elements.Where(one => one.Name.Space == Tree.Xsd && one.Local == "attribute").Select(Inner)],
             [.. holder.Elements.Where(one => one.Name.Space == Tree.Xsd && one.Local == "attributeGroup").Select(one => Reference(one, "ref")).OfType<Name>()]);

        /// <summary>The sequence, the choice or the group in a type.</summary>
        private Group? Particle(Node holder)
        {
            foreach (var part in holder.Elements)
                if (part.Name.Space == Tree.Xsd && part.Local is "sequence" or "choice" or "all" or "group") return Inside(part);
            return null;
        }

        private Group Inside(Node part)
        {
            if (part.Local == "group") return new(null, false, IsMany(part), Reference(part, "ref") is { } reference ? [reference] : []);
            var parts = new List<object>();
            foreach (var one in part.Elements)
                if (one.Name.Space == Tree.Xsd)
                    if (one.Local == "element") parts.Add(Inner(one));
                    else if (one.Local is "sequence" or "choice" or "all" or "group") parts.Add(Inside(one));
            var words = WordsOf(part);
            return new(words, part.Local == "choice", IsMany(part), parts);
        }

        private static bool HasAny(Node holder, int depth) => depth < MostDepth && holder.Elements.Exists(one => one.Name.Space == Tree.Xsd && (one.Local == "any" || one.Local is "sequence" or "choice" && HasAny(one, depth + 1)));

        private static bool IsMany(Node part) => part.Attribute("maxOccurs") is { } most && most is not ("0" or "1");

        private static Name? Reference(Node part, string local) => part.Attributes.Find(one => one.Local == local)?.Type;

        private static Words? WordsOf(Node part)
        {
            List<(string, string)>? all = null;
            foreach (var note in part.Elements)
                if (note.Local == "annotation" && note.Name.Space == Tree.Xsd)
                    foreach (var one in note.Elements)
                        if (one.Local == "documentation" && one.Said is { } said) (all ??= []).Add((one.Attributes.Find(about => about.Local == "lang")?.Said ?? "", said.Length > 10_000 ? Label.Cut(said, 10_000) : said));
            return all is null ? null : new(all);
        }
    }

    // ---- all files together ----

    /// <summary>Looks up all that types take from one another. Afterwards nothing changes any more. It says no when that is more work than any schema needs.</summary>
    public bool TryFinish()
    {
        foreach (var (name, kind, keeps) in _remade)
        {
            if (keeps && Find(_types, name) is { } made) kind.InnerBase = made; // it is made from the one that it takes the place of
            _types[name] = kind;
        }
        foreach (var kind in _all) Finish(kind, 0);
        return _work < MostWork;
    }

    private bool Spend(long work) => (_work += work) < MostWork;

    /// <summary>What has this name. A schema without a namespace takes that of whoever includes it.</summary>
    private static T? Find<T>(Dictionary<Name, T> all, Name name) where T : class => all.GetValueOrDefault(name) ?? all.GetValueOrDefault(new("", name.Local));

    /// <summary>The declaration that another one speaks of. An element and an attribute may have the same name.</summary>
    private Element? Find(Element element) => element.Reference is { } reference ? Find(element.IsAttribute ? _attributes : Elements, reference) : null;

    public Element? ElementOf(Name name) => Find(Elements, name);

    /// <summary>The type of an element or an attribute.</summary>
    public Kind KindOf(Element element)
    {
        for (var turn = 0; turn < 10 && element.Reference is not null; turn++)
        {
            if (Find(element) is not { } other) return Kind.Unknown;
            element = other;
        }
        return element.Inline ?? (element.TypeName is { } name ? KindOf(name) : null) ?? Kind.Unknown;
    }

    public Kind? KindOf(Name name) => name.Space == Tree.Xsd ? BuiltIn.GetValueOrDefault(name.Local) : Find(_types, name);

    /// <summary>What the schema says about an element, at the place where it is used or else where it is declared.</summary>
    public Words? WordsOf(Element element) => element.Words ?? Find(element)?.Words;

    private static readonly Dictionary<string, Kind> BuiltIn = Make();

    private static Dictionary<string, Kind> Make()
    {
        var all = new Dictionary<string, Kind>();
        void Add(Basis basis, params string[] names)
        {
            foreach (var name in names) all[name] = new() { Name = name, Basis = basis, State = 2, IsOpen = name == "anyType" };
        }
        Add(Basis.Text, "anyType", "anySimpleType", "anyAtomicType", "string", "normalizedString", "token", "language", "Name", "NCName", "NMTOKEN", "NMTOKENS", "ID", "IDREF", "IDREFS", "ENTITY", "ENTITIES", "QName", "NOTATION", "anyURI", "hexBinary",
            "time", "duration", "dayTimeDuration", "yearMonthDuration", "gYear", "gYearMonth", "gMonth", "gMonthDay", "gDay", "float", "double");
        Add(Basis.Decimal, "decimal");
        Add(Basis.Integer, "integer", "long", "int", "short", "byte", "nonNegativeInteger", "positiveInteger", "nonPositiveInteger", "negativeInteger", "unsignedLong", "unsignedInt", "unsignedShort", "unsignedByte");
        Add(Basis.Day, "date");
        Add(Basis.Time, "dateTime", "dateTimeStamp");
        Add(Basis.Truth, "boolean");
        Add(Basis.Bytes, "base64Binary");
        return all;
    }

    private void Finish(Kind kind, int depth)
    {
        if (kind.State != 0 || _work >= MostWork) return; // one that is made from itself is taken without what it cannot have
        if (depth > 300)
        {
            _work = MostWork; // nobody makes types from one another that often, and half of one would lose something quietly
            return;
        }
        kind.State = 1;
        var from = kind.InnerBase ?? (kind.BaseName is { } name ? KindOf(name) : null);
        if (from is not null) Finish(from, depth + 1);
        Kind[] members = [.. kind.Members, .. kind.MemberNames.Select(KindOf).OfType<Kind>()];
        foreach (var member in members) Finish(member, depth + 1);

        // What the value is.
        var source = from ?? (members.Length > 0 && members.All(one => one.Basis == members[0].Basis) ? members[0] : null);
        kind.Basis = source?.Basis ?? Basis.Text;
        kind.Places = kind.OwnPlaces ?? source?.Places;
        kind.IsMoney = source is { IsMoney: true } || kind.Name?.Contains("Kwot", StringComparison.OrdinalIgnoreCase) == true && kind.Basis is Basis.Decimal or Basis.Integer;
        if (kind.OwnValues.Count > 0)
        {
            kind.Values = [];
            foreach (var (value, words) in kind.OwnValues) kind.Values.TryAdd(value, words ?? from?.Values?.GetValueOrDefault(value));
        }
        else if (members.Length > 0)
        {
            foreach (var member in members)
                foreach (var (value, words) in member.Values ?? [])
                    if (Spend(1)) (kind.Values ??= []).TryAdd(value, words);
                    else return;
        }
        else
        {
            kind.Values = from?.Values; // nobody changes it any more
        }

        // What stands in it.
        var kept = kind.Extends || kind.Content is null ? from?.Slots ?? [] : [];
        if (!Spend(SlotWork * (long)kept.Length)) return;
        var slots = new List<Slot>(kept);
        if (kind.Content is not null) Flatten(kind.Content, null, slots, 0);
        if (_work >= MostWork) return;
        if (slots.Count > 0)
        {
            kind.Slots = [.. slots];
            if (!kind.Extends && from is not null) // a type that says less than its base may leave out the words
                for (var i = 0; i < kind.Slots.Length; i++)
                    if (kind.Slots[i].Element is { Words: null } element && from.ByName.TryGetValue(element.Name, out var same)) kind.Slots[i] = kind.Slots[i] with { Element = element with { Words = from.Slots[same[0]].Element.Words } };
            kind.ByName = kind.Slots.Index().GroupBy(one => one.Item.Element.Name, one => one.Index).ToDictionary(one => one.Key, one => one.ToArray());
            kind.ByLocal = kind.ByName.GroupBy(one => one.Key.Local, one => one.Value).ToDictionary(one => one.Key, one => one.Count() == 1 ? one.First() : [.. one.SelectMany(places => places).Order()]);
        }
        if (kind.OwnAttributes.Count + kind.AttributeGroups.Count + (from?.Attributes.Count ?? 0) > 0)
        {
            if (!Spend(SlotWork * (long)(from?.Attributes.Count ?? 0))) return;
            kind.Attributes = [];
            foreach (var one in kind.OwnAttributes) kind.Attributes.TryAdd(one.Name.Local, one);
            foreach (var group in kind.AttributeGroups) Take(group, kind.Attributes, 0);
            foreach (var (local, one) in from?.Attributes ?? []) kind.Attributes.TryAdd(local, one);
        }
        kind.State = 2;
    }

    private void Take(Name name, Dictionary<string, Element> into, int depth)
    {
        if (depth > 20 || !Spend(1) || !_attributeGroups.TryGetValue(name, out var group) && !_attributeGroups.TryGetValue(new("", name.Local), out group) || !Spend(SlotWork * (long)group.Own.Count)) return;
        foreach (var one in group.Own) into.TryAdd(one.Name.Local, one);
        foreach (var other in group.Others) Take(other, into, depth + 1);
    }

    private void Flatten(Group group, Section? within, List<Slot> into, int depth)
    {
        if (depth > 300) return;
        // The words over a choice of one thing out of many say what the choice is about, and are no title over the one that was chosen.
        if (group.Words is not null && !group.IsChoice) within = new(group.Words, within);
        var start = into.Count;
        foreach (var part in group.Parts)
        {
            if (!Spend(part is Element ? SlotWork : 1)) return;
            if (part is Element element) into.Add(new(element, within));
            else if (part is Group inner) Flatten(inner, within, into, depth + 1);
            else if (part is Name name && Find(_groups, name) is { } named) Flatten(named, within, into, depth + 1);
        }
        if (!group.IsMany || !Spend(into.Count - start)) return;
        for (var i = start; i < into.Count; i++)
            if (into[i].End == 0) into[i] = into[i] with { Start = start, End = into.Count };
    }
}
