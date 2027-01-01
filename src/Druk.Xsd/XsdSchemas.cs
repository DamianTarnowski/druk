namespace Druk;

/// <summary>
/// The schemas (XSD) that official XML files are made by, ready for any number of files and threads. <see cref="Read"/> takes the schemas, and <see cref="Open"/> a file made
/// by them, which then becomes a <see cref="Document"/> under the words that the schemas have for everything in it. Nothing is fetched from anywhere: what a schema
/// imports has to be given along with it. Keep one for as long as the program runs; reading schemas takes longer than reading a file.
/// </summary>
public sealed class XsdSchemas
{
    /// <summary>The most bytes that all schemas together may have.</summary>
    public static int MaxSchemaBytes => 64_000_000;

    /// <summary>The longest file that is read, in bytes. A financial statement holds its notes as files of their own, so it may be long.</summary>
    public static int MaxBytes => 100_000_000;

    /// <summary>How deep elements may stand in one another, and how many of them and of their attributes there may be.</summary>
    private const int MostDepth = 100, MostNodes = 3_000_000;

    private readonly SchemaReader _schemas;

    private XsdSchemas(SchemaReader schemas)
    {
        _schemas = schemas;
        Missing = Fixed<string>.Of([.. schemas.Wanted.Where(one => !schemas.Spaces.Contains(one) && one.Length > 0 && one != "http://www.w3.org/2000/09/xmldsig#" && one != "http://www.w3.org/XML/1998/namespace").Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Namespaces that the schemas import and that were not among them. Files can be read all the same, but what comes from there is shown by its bare name and listed in
    /// <see cref="XsdResult.Done.Unknown"/>.
    /// </summary>
    public IReadOnlyList<string> Missing { get; }

    /// <summary>Reads the schema of a file and all that it imports or includes, in any order. A damaged one is refused and never causes an exception.</summary>
    /// <param name="files">The files, byte by byte. Where they come from and what they are called does not matter: they find one another by their namespaces.</param>
    public static XsdSchemasResult Read(params IReadOnlyList<byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        XsdSchemasResult.Rejected Refuse(int file, XsdRejection reason, string message, string? where = null) => new(reason, message) { File = file, Where = where };
        var reader = new SchemaReader();
        var (bytes, nodes) = (0L, 0);
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            ArgumentNullException.ThrowIfNull(file, nameof(files));
            if ((bytes += file.Length) > MaxSchemaBytes) return Refuse(i, XsdRejection.TooLarge, $"The schemas have more than {MaxSchemaBytes} bytes together.");
            if (!Tree.TryRead(file, SchemaReader.MostNodes - nodes, SchemaReader.MostDepth, true, out var root, out var count, out var trouble)) return Refuse(i, trouble.Reason, trouble.Message, trouble.Where);
            nodes += count;
            if (root.Name != new Name(Tree.Xsd, "schema")) return Refuse(i, XsdRejection.UnknownKind, $"This is no schema: it begins with {XsdResult.Short(root.Local)}.");
            reader.Add(root);
        }
        if (reader.Elements.Count == 0) return Refuse(0, XsdRejection.UnknownKind, "No schema declares an element that a file could begin with.");
        return reader.TryFinish() ? new XsdSchemasResult.Done(new(reader)) : Refuse(0, XsdRejection.TooLarge, "The types are made from one another in so many ways that it would take too long to follow them.");
    }

    /// <summary>
    /// Reads a file made by these schemas. A damaged or hostile one is refused and never causes an exception. It is not validated: what does not fit is shown all the same,
    /// under its own name, and listed in <see cref="XsdResult.Done.Unknown"/>.
    /// </summary>
    /// <param name="xml">The file, byte by byte.</param>
    public XsdResult Open(ReadOnlySpan<byte> xml)
    {
        if (xml.Length > MaxBytes) return new XsdResult.Rejected(XsdRejection.TooLarge, $"The file has {xml.Length} bytes, and more than {MaxBytes} are not read.");
        var bytes = xml.ToArray();
        if (!Tree.TryRead(bytes, MostNodes, MostDepth, false, out var root, out var count, out var trouble)) return new XsdResult.Rejected(trouble.Reason, trouble.Message) { Where = trouble.Where };
        var (file, signatures) = (root, Signature.Of(root));
        while (Signature.Is(file)) // one that holds what was signed, and not the other way round; when several people sign, one holds the other
        {
            var objects = file.Elements.Where(one => one.Local == "Object").ToArray();
            var held = objects.SelectMany(one => one.Elements).Where(one => !Signature.IsAbout(one)).ToArray();
            if ((Array.Find(held, one => !Signature.Is(one) && _schemas.ElementOf(one.Name) is not null) ?? Array.Find(held, Signature.Is)) is { } inner) file = inner;
            // Many programs put the file into the signature as it is, in Base64. It is shorter than what it stands in, so this ends.
            else if (objects.Where(one => one.IsLeaf).Select(Packed).FirstOrDefault(one => one.Root is not null) is { Root: { } packed } found)
            {
                (file, count) = (packed, found.Count);
                signatures.AddRange(Signature.Of(packed).Take(Signature.Most - signatures.Count));
            }
            else break;
        }
        if (Signature.Is(file) && _schemas.ElementOf(file.Name) is null)
            return new XsdResult.Rejected(XsdRejection.UnknownKind, "The file is a signature, and holds nothing that the schemas declare. Either it stands beside the file that was signed, or that is of another kind.");
        if (_schemas.ElementOf(file.Name) is not { } element)
            return new XsdResult.Rejected(XsdRejection.UnknownKind, $"The file begins with {XsdResult.Short(file.Local)}{(file.Name.Space.Length > 0 ? $" of {XsdResult.Short(file.Name.Space)}" : "")}, which none of the schemas declares. It was made by another one, or by another version.");
        Know(file, element);
        return new XsdResult.Done(this, file, count, signatures, bytes);
    }

    private static (Node? Root, int Count) Packed(Node node)
    {
        try
        {
            return Tree.TryRead(Convert.FromBase64String(node.Text), MostNodes, MostDepth, false, out var root, out var count, out _) ? (root, count) : default;
        }
        catch (FormatException)
        {
            return default;
        }
    }

    /// <summary>What the schema says about an element or an attribute.</summary>
    internal Words? WordsOf(Element element) => _schemas.WordsOf(element);

    // ---- finding everything in the schema ----

    private void Know(Node node, Element element, bool isStrange = false)
    {
        node.Known = element;
        node.Kind = node.Type is { } named && _schemas.KindOf(named) is { } said ? said : _schemas.KindOf(element);
        Inside(node, isStrange);
    }

    private void Inside(Node node, bool isStrange)
    {
        var kind = node.Kind ?? Kind.Unknown;
        foreach (var attribute in node.Attributes)
            if (kind.Attributes.TryGetValue(attribute.Local, out var declared)) (attribute.Known, attribute.Kind) = (declared, _schemas.KindOf(declared));
            else attribute.IsStrange = !isStrange && !kind.IsOpen;
        var last = -1;
        foreach (var part in node.Elements)
        {
            if ((!Signature.Is(part) || kind.ByName.ContainsKey(part.Name)) && kind.Next(part.Name, last) is var place and >= 0)
            {
                var slot = kind.Slots[last = place];
                part.Within = slot.Within;
                Know(part, slot.Element, isStrange);
                continue;
            }
            // Whatever is inside something strange is strange with it, and is not told again.
            var other = _schemas.Elements.GetValueOrDefault(part.Name);
            part.IsStrange = !isStrange && !kind.IsOpen && !(other is not null && _schemas.Substitutes.Contains(part.Name)) && !Signature.Is(part);
            if (other is not null) Know(part, other, isStrange || part.IsStrange);
            else if (!Signature.Is(part)) Inside(part, isStrange || part.IsStrange);
        }
    }
}

/// <summary>What <see cref="XsdSchemas.Read"/> made of the schemas, or why it made nothing.</summary>
public abstract record XsdSchemasResult
{
    private XsdSchemasResult() { }

    /// <summary>The schemas were read.</summary>
    /// <param name="Schemas">All of them together, ready for files.</param>
    public sealed record Done(XsdSchemas Schemas) : XsdSchemasResult;

    /// <summary>One of them was refused.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(XsdRejection Reason, string Message) : XsdSchemasResult
    {
        /// <summary>Which file it was, counted from 0 in the order they were given.</summary>
        public int File { get; init; }

        /// <summary>The line in it, where that is known.</summary>
        public string? Where { get; init; }
    }
}
