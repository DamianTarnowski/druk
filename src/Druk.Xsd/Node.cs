using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Xml;

namespace Druk;

/// <summary>A name with the namespace it belongs to.</summary>
internal readonly record struct Name(string Space, string Local);

/// <summary>An element of a file, or an attribute. A file may be a schema or something made by one.</summary>
internal sealed class Node(Name name, int number, bool isAttribute)
{
    private static readonly List<Node> None = [];

    private string _text = "";
    private StringBuilder? _more;

    public Name Name => name;

    public string Local => name.Local;

    /// <summary>Which it is in the whole file, counted from 0, so that whoever goes through the tree can remember what was seen.</summary>
    public int Number => number;

    public bool IsAttribute => isAttribute;

    public List<Node> Attributes { get; private set; } = None;

    public List<Node> Elements { get; private set; } = None;

    public Node? Parent { get; private set; }

    public bool IsLeaf => Elements.Count == 0;

    /// <summary>The type that the file itself names for it (<c>xsi:type</c>).</summary>
    public Name? Type { get; set; }

    // ---- what the schema says about it, set once after reading ----

    /// <summary>Its declaration, or nothing when the schema does not know it.</summary>
    public Element? Known { get; set; }

    /// <summary>Its type.</summary>
    public Kind? Kind { get; set; }

    /// <summary>The part of the schema with words of its own that it stands in, such as "1. Income from work".</summary>
    public Section? Within { get; set; }

    /// <summary>Whether the schema has no place for it here.</summary>
    public bool IsStrange { get; set; }

    public string Text => _text;

    public void Add(Node part)
    {
        part.Parent = this;
        if (part.IsAttribute)
        {
            if (ReferenceEquals(Attributes, None)) Attributes = [];
            Attributes.Add(part);
        }
        else
        {
            if (ReferenceEquals(Elements, None)) Elements = [];
            Elements.Add(part);
        }
    }

    /// <summary>Adds text. A file may have it in very many pieces, so they are not put together one by one but by <see cref="Close"/>.</summary>
    public void Write(string piece)
    {
        if (_text.Length == 0 && _more is null) _text = piece;
        else (_more ??= new(_text)).Append(piece);
    }

    /// <summary>Adds the room between two pieces of text, which is no room between elements.</summary>
    public void Space(string room)
    {
        if (_text.Length > 0 && IsLeaf) Write(room);
    }

    /// <summary>Nothing is added after this, so that any number of threads can read it.</summary>
    public void Close()
    {
        if (_more is null) return;
        _text = _more.ToString();
        _more = null;
    }

    /// <summary>The first element of this name, whatever its namespace.</summary>
    public Node? this[string local]
    {
        get
        {
            foreach (var part in Elements)
                if (part.Local == local) return part;
            return null;
        }
    }

    /// <summary>What the attribute of this name says.</summary>
    public string? Attribute(string local)
    {
        foreach (var part in Attributes)
            if (part.Local == local && part.Name.Space.Length == 0) return part.Said;
        return null;
    }

    /// <summary>What it says, on one line, or nothing.</summary>
    public string? Said => Line(_text);

    public bool HasText => !string.IsNullOrWhiteSpace(_text);

    /// <summary>Text with one space wherever there was any room.</summary>
    public static string? Line(string text)
    {
        var span = text.AsSpan().Trim();
        if (span.IsEmpty) return null;
        var tight = span.Length == text.Length;
        for (var i = 0; tight && i < text.Length; i++) tight = text[i] is not ('\n' or '\r' or '\t') && (text[i] != ' ' || text[i + 1] != ' ');
        return tight ? text : string.Join(' ', text.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } line ? line : null;
    }
}

/// <summary>Why a file could not be read as XML.</summary>
internal sealed record Trouble(XsdRejection Reason, string Message, string? Where);

/// <summary>Reads XML into a tree, with a limit for everything that a stranger can make large.</summary>
internal static class Tree
{
    public const string Xsi = "http://www.w3.org/2001/XMLSchema-instance", Xsd = "http://www.w3.org/2001/XMLSchema";

    /// <summary>The longest name of a namespace that is kept whole. One may be as long as the file and stand in it once for any number of elements.</summary>
    private const int LongestSpace = 300;

    /// <param name="xml">The file.</param>
    /// <param name="mostNodes">How many elements and attributes there may be.</param>
    /// <param name="mostDepth">How deep they may stand in one another.</param>
    /// <param name="isSchema">Whether it is a schema: then the text of documentation is taken together, and the names in it are looked up.</param>
    /// <param name="root">The tree.</param>
    /// <param name="count">How many elements and attributes there are.</param>
    /// <param name="trouble">Why there is no tree.</param>
    public static bool TryRead(byte[] xml, int mostNodes, int mostDepth, bool isSchema, [NotNullWhen(true)] out Node? root, out int count, [NotNullWhen(false)] out Trouble? trouble)
    {
        (root, count, trouble) = (null, 0, null);
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(xml, false), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true });
            var open = new Stack<Node>();
            var spaces = new Dictionary<object, string>(ReferenceEqualityComparer.Instance); // the reader gives the same object for the same name
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        if (open.Count >= mostDepth || count >= mostNodes) return Large(out root, out trouble, mostNodes, mostDepth);
                        var node = new Node(new(Space(reader.NamespaceURI), reader.LocalName), count++, false);
                        if (open.TryPeek(out var parent)) parent.Add(node);
                        root ??= node;
                        var (closed, isWords) = (reader.IsEmptyElement, isSchema && reader.LocalName == "documentation" && reader.NamespaceURI == Xsd);
                        while (reader.MoveToNextAttribute())
                        {
                            if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/") continue;
                            if (reader.NamespaceURI == Xsi)
                            {
                                if (reader.LocalName == "type") node.Type = Named(reader.Value);
                                if (reader.LocalName is "type" or "nil" or "schemaLocation" or "noNamespaceSchemaLocation") continue; // they speak of the schema
                            }
                            if (count >= mostNodes) return Large(out root, out trouble, mostNodes, mostDepth);
                            var value = reader.Value;
                            var attribute = new Node(new(Space(reader.NamespaceURI), reader.LocalName), count++, true);
                            if (isSchema && reader.NamespaceURI.Length == 0 && reader.LocalName is "type" or "base" or "ref" or "itemType" or "substitutionGroup") attribute.Type = Named(value);
                            attribute.Write(isSchema && reader.LocalName == "memberTypes" ? string.Join('\n', value.Split((char[])[' ', '\n', '\r', '\t'], 1000, StringSplitOptions.RemoveEmptyEntries).Select(one => Named(one)).Select(one => $"{one.Space} {one.Local}")) : value);
                            node.Add(attribute);
                        }
                        reader.MoveToElement();
                        if (closed) break;
                        if (!isWords) open.Push(node);
                        else if (Words(reader, mostDepth - open.Count, mostNodes, ref count) is { } words) node.Write(words);
                        else return Large(out root, out trouble, mostNodes, mostDepth);
                        break;
                    case XmlNodeType.EndElement:
                        open.Pop().Close();
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA:
                        open.Peek().Write(reader.Value);
                        break;
                    case XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                        if (open.TryPeek(out var around)) around.Space(reader.Value);
                        break;
                }
            }

            string Space(string space)
            {
                if (space.Length <= LongestSpace) return space;
                if (!spaces.TryGetValue(space, out var cut)) spaces[space] = cut = space[..LongestSpace] + "…";
                return cut;
            }

            Name Named(string text)
            {
                text = text.Trim();
                var colon = text.IndexOf(':');
                return new(Space(reader.LookupNamespace(colon < 0 ? "" : text[..colon]) ?? ""), text[(colon + 1)..]);
            }
        }
        catch (XmlException wrong)
        {
            root = null;
            var where = wrong.LineNumber > 0 ? $"line {wrong.LineNumber}, character {wrong.LinePosition}" : null;
            trouble = xml.AsSpan().IndexOf("<!DOCTYPE"u8) >= 0
                ? new(XsdRejection.NotAllowed, "The file has a document type definition (DOCTYPE). It can be used to attack a program, so it is not read.", where)
                : new(XsdRejection.NotXml, "The file is damaged or it is not XML.", where);
            return false;
        }
        if (root is not null) return true;
        trouble = new(XsdRejection.NotXml, "The file is empty.", null);
        return false;
    }

    /// <summary>All text up to the end of the element, with the elements in it, which are there only for the look. Nothing when they are too many or too deep.</summary>
    private static string? Words(XmlReader reader, int mostDepth, int mostNodes, ref int count)
    {
        var text = new StringBuilder();
        for (var depth = 1; depth > 0 && reader.Read();)
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (count++ >= mostNodes || depth >= mostDepth) return null;
                depth += reader.IsEmptyElement ? 0 : 1;
            }
            else if (reader.NodeType == XmlNodeType.EndElement) depth--;
            else if (reader.HasValue) text.Append(reader.Value);
        return text.ToString();
    }

    private static bool Large(out Node? root, out Trouble trouble, int mostNodes, int mostDepth)
    {
        root = null;
        trouble = new(XsdRejection.TooLarge, $"Elements stand more than {mostDepth} deep in one another, or there are more than {mostNodes} of them.", null);
        return false;
    }
}
