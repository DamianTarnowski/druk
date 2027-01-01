using System.Text;
using System.Xml;

namespace Druk.Vector;

/// <summary>The file cannot be a drawing. Caught in <see cref="Drawing.TryLoadSvg"/>, never seen outside the library.</summary>
internal sealed class WrongSvgException(string message) : Exception(message);

/// <summary>An element of an SVG file.</summary>
internal sealed class SvgNode(string name, SvgNode? parent)
{
    public string Name => name;

    public SvgNode? Parent => parent;

    public Dictionary<string, string> Attributes { get; } = [];

    public List<SvgNode> Children { get; } = [];

    /// <summary>What a style sheet says.</summary>
    public StringBuilder? Text { get; init; }

    /// <summary>Whether what is written in it is seen.</summary>
    public bool HasWords { get; } = name == "text" || parent is { HasWords: true };

    /// <summary>Some of what is written in an element with words, as a child without a name of its own.</summary>
    public string? Words { get; init; }

    /// <summary>The outline of a path or of a row of points, read once however many times it is used.</summary>
    public Shape.Figure? Figure { get; set; }

    /// <summary>What the style sheets say about it, worked out once.</summary>
    public Dictionary<string, string>? Looks { get; set; }

    public string? this[string attribute] => Attributes.GetValueOrDefault(attribute);

    /// <summary>For people: the element with its name, if it has one.</summary>
    public override string ToString() => this["id"] is { Length: > 0 and <= 100 } id ? $"<{name} id=\"{id}\">" : $"<{name}>";
}

/// <summary>Reads an SVG file into elements, with a limit for everything, and has them turned into a drawing.</summary>
internal static class SvgFile
{
    public const int MostBytes = 16 * 1024 * 1024, MostElements = 100_000, Deepest = 100;

    public const string Space = "http://www.w3.org/2000/svg";

    private const string LinkSpace = "http://www.w3.org/1999/xlink";

    public static Drawing Read(ReadOnlySpan<byte> file, ICollection<string>? leftOut)
    {
        if (file.Length > MostBytes) throw new WrongSvgException("The SVG file is over 16 MB.");
        if (file is [0x1F, 0x8B, ..]) throw new WrongSvgException("The SVG file is compressed (.svgz). Unpack it first.");
        var gaps = new Gaps(leftOut);
        try
        {
            return new SvgReader(Parse(file.ToArray(), gaps), gaps).Read();
        }
        catch (XmlException wrong)
        {
            throw new WrongSvgException($"The SVG file is not well-formed: {wrong.Message}");
        }
    }

    private static SvgNode Parse(byte[] file, Gaps gaps)
    {
        // A document type is passed over, not read: old programs write one, and with it a file could ask for others or grow without end.
        using var reader = XmlReader.Create(new MemoryStream(file, false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true, MaxCharactersInDocument = 2 * MostBytes });
        SvgNode? root = null, here = null;
        var (count, depth) = (0, 0);
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    if (++count > MostElements) throw new WrongSvgException("The SVG file has over 100,000 elements.");
                    var empty = reader.IsEmptyElement;
                    if (here is null)
                    {
                        if (reader.LocalName != "svg" || reader.NamespaceURI is not (Space or "")) throw new WrongSvgException("Not an SVG file.");
                    }
                    else if (reader.NamespaceURI is not (Space or ""))
                    {
                        Pass(reader); // the notes a drawing program keeps for itself
                        continue;
                    }
                    if (++depth > Deepest) throw new WrongSvgException($"The SVG file has elements inside elements over {Deepest} deep.");
                    var name = reader.LocalName;
                    var node = new SvgNode(name, here) { Text = name == "style" ? new() : null };
                    while (reader.MoveToNextAttribute())
                        if (reader.NamespaceURI.Length == 0) node.Attributes[reader.LocalName] = reader.Value;
                        else if (reader.NamespaceURI == LinkSpace && reader.LocalName == "href") node.Attributes.TryAdd("href", reader.Value);
                        else if (reader.Name == "xml:space") node.Attributes["xml:space"] = reader.Value;
                    here?.Children.Add(node);
                    root ??= node;
                    if (name is "script" or "animate" or "animateTransform" or "animateMotion" or "animateColor" or "set" or "handler" or "listener" or "discard") gaps.Add(node.ToString());
                    foreach (var attribute in node.Attributes.Keys) if (attribute.StartsWith("on", StringComparison.Ordinal)) gaps.Add($"{node}: {attribute}");
                    if (empty) depth--;
                    else here = node;
                    break;
                case XmlNodeType.EndElement:
                    here = here!.Parent;
                    depth--;
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    here?.Text?.Append(reader.Value);
                    if (here is not { HasWords: true }) break;
                    if (++count > MostElements) throw new WrongSvgException("The SVG file has over 100,000 elements.");
                    here.Children.Add(new("#text", here) { Words = reader.Value });
                    break;
            }
        }
        return root ?? throw new WrongSvgException("Not an SVG file.");
    }

    /// <summary>Goes to the end of the element, however deep it is.</summary>
    private static void Pass(XmlReader reader)
    {
        if (reader.IsEmptyElement) return;
        for (var open = 1; open > 0 && reader.Read();)
            if (reader.NodeType == XmlNodeType.EndElement) open--;
            else if (reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement) open++;
    }
}

/// <summary>What Druk does not draw: a reason to refuse the file, or an entry in the list the program gave.</summary>
internal sealed class Gaps(ICollection<string>? list)
{
    private const int Most = 1000; // nobody reads more of them

    private readonly HashSet<string> _said = []; // the same thing may be come across many times

    public void Add(string what)
    {
        if (list is null) throw new WrongSvgException($"The SVG file has {what}, which Druk does not draw.");
        if (_said.Count < Most && _said.Add(what)) list.Add(what);
    }

    public void Wrong(string what)
    {
        if (list is null) throw new WrongSvgException($"The SVG file has a mistake: {what}.");
        if (_said.Count < Most && _said.Add(what)) list.Add(what);
    }
}
