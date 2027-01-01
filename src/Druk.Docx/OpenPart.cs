using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>
/// An XML file of a Word file that somebody else has made: the text as it stands there, the elements in it, and where in the text every paragraph and every row of a table is.
/// Only what changes is written anew, and all around it stays letter by letter.
/// </summary>
internal sealed class OpenPart
{
    private const int Longest = 100_000_000, Deepest = 400;

    private readonly byte[] _mark; // of the byte order, if there is one
    private readonly Encoding _encoding;
    private readonly Dictionary<XElement, (int From, int To)> _places = [];
    private readonly int _most;

    /// <param name="path">Its name in the archive.</param>
    /// <param name="bytes">What is in it.</param>
    /// <param name="paragraphs">Whether anybody asks for <see cref="Place"/>.</param>
    /// <param name="most">How many elements there may be.</param>
    public OpenPart(string path, byte[] bytes, bool paragraphs, int most)
    {
        (Path, _most) = (path, most);
        // Word files are in UTF-8 or UTF-16 and in nothing else (ISO/IEC 29500-2).
        (_encoding, _mark) = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (new UTF8Encoding(false, true), bytes[..3]),
            [0xFF, 0xFE, ..] => (new UnicodeEncoding(false, false, true), bytes[..2]),
            [0xFE, 0xFF, ..] => (new UnicodeEncoding(true, false, true), bytes[..2]),
            [(byte)'<', 0, ..] => (new UnicodeEncoding(false, false, true), []),
            [0, (byte)'<', ..] => (new UnicodeEncoding(true, false, true), []),
            _ => ((Encoding)new UTF8Encoding(false, true), (byte[])[]),
        };
        try
        {
            Text = _encoding.GetString(bytes.AsSpan(_mark.Length));
            var places = Walk(paragraphs);
            using var reader = Reader();
            Root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
            if (places is null) return;
            var at = 0;
            foreach (var paragraph in Root.DescendantsAndSelf().Where(one => IsPlace(one.Name.LocalName))) _places[paragraph] = places[at++];
        }
        catch (Exception problem) when (problem is XmlException or DecoderFallbackException)
        {
            throw new UnreadableException(WordRejection.Damaged, $"'{path}' in the file is damaged: {problem.Message}");
        }
    }

    /// <summary>What of the file has to do with words that were moved away.</summary>
    /// <param name="Places">The paragraphs and rows.</param>
    /// <param name="Ranges">The beginnings and ends of the places from where they were moved.</param>
    private sealed record Moves(Dictionary<XElement, (int Before, int Behind)> Places, HashSet<XElement> Ranges);

    private volatile Moves? _moves; // whole from the beginning, because several threads may ask at once

    public string Path { get; }

    /// <summary>All of it, without the mark of the byte order.</summary>
    public string Text { get; }

    public XElement Root { get; }

    /// <summary>
    /// How many ranges from which words have been moved away are open where a paragraph or a row begins, and where it ends. Who accepts the changes in Word takes out all that stands
    /// in such a range, whoever wrote it. One that never ends is none.
    /// </summary>
    public (int Before, int Behind) Moved(XElement element) => All().Places.GetValueOrDefault(element);

    private Moves All()
    {
        if (_moves is { } known) return known;
        var (places, ranges) = (new Dictionary<XElement, (int Before, int Behind)>(), new HashSet<XElement>());
        if (Text.Contains("moveFromRangeEnd", StringComparison.Ordinal))
        {
            var begun = new Dictionary<string, XElement>();
            foreach (var one in Root.Descendants().Where(IsRange))
                if ((string?)one.Attribute(one.Name.Namespace + "id") is not { } id) continue;
                else if (one.Name.LocalName == "moveFromRangeStart") begun.TryAdd(id, one);
                else if (begun.Remove(id, out var first)) ranges.UnionWith([first, one]);
            var open = 0;
            for (var (at, isNew) = (Root, true); ;)
            {
                if (isNew)
                {
                    open += Step(ranges, at);
                    if (open > 0 && at.Name.LocalName is "p" or "tr") places[at] = (open, 0);
                    if (at.Elements().FirstOrDefault() is { } child)
                    {
                        at = child;
                        continue;
                    }
                }
                if (at.Name.LocalName is "p" or "tr" && (open > 0 || places.ContainsKey(at))) places[at] = (places.GetValueOrDefault(at).Before, open);
                if (at == Root) break;
                isNew = at.ElementsAfterSelf().FirstOrDefault() is not null;
                at = isNew ? at.ElementsAfterSelf().First() : at.Parent!;
            }
        }
        return _moves = new(places, ranges);
    }

    /// <summary>The elements in a paragraph that are lost when somebody accepts the changes, because they stand where words have been moved away.</summary>
    /// <param name="paragraph">The paragraph as it stands in the file.</param>
    /// <param name="now">The same one with something new in it, but with the same marks of ranges in the same order.</param>
    public IEnumerable<XElement> Lost(XElement paragraph, XElement now)
    {
        var open = Moved(paragraph).Before;
        var ranges = All().Ranges;
        if (ranges.Count == 0) yield break;
        var steps = new Queue<int>(paragraph.Descendants().Where(IsRange).Select(one => Step(ranges, one)));
        foreach (var one in now.Descendants())
        {
            if (IsRange(one) && steps.TryDequeue(out var step)) open += step;
            if (open > 0) yield return one;
        }
    }

    private static bool IsRange(XElement one) => one.Name.LocalName is "moveFromRangeStart" or "moveFromRangeEnd";

    private static int Step(HashSet<XElement> ranges, XElement one) => !ranges.Contains(one) ? 0 : one.Name.LocalName == "moveFromRangeStart" ? 1 : -1;

    /// <summary>How many elements it has.</summary>
    public int Elements { get; private set; }

    private XmlReader Reader() => XmlReader.Create(new StringReader(Text), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Longest });

    private static bool IsPlace(string name) => name is "p" or "tr" or "trPr" or "tblPrEx" or "num" or "abstractNum" or "showingPlcHdr";

    /// <summary>Where a paragraph, a row, what is said about a row, a list, a kind of lists or the sign of a hint stands in <see cref="Text"/>.</summary>
    public (int From, int To) Place(XElement element) => _places[element];

    /// <summary>Where what is in it begins.</summary>
    public int Inside(XElement element) => End(Text, _places[element].From + 1);

    // Behind the bracket that ends a tag. In the value of an attribute there may be others.
    private static int End(string text, int at)
    {
        for (var quote = '\0'; ; at++)
            if (quote != 0) quote = text[at] == quote ? '\0' : quote;
            else if (text[at] is '"' or '\'') quote = text[at];
            else if (text[at] == '>') return at + 1;
    }

    /// <summary>Goes through it once before anything is made of it, because what stands in one another very deeply would be too much for whoever walks through it.</summary>
    private List<(int From, int To)>? Walk(bool paragraphs)
    {
        using var reader = Reader();
        var lines = (IXmlLineInfo)reader;
        var (starts, places, open) = (paragraphs ? Lines() : null, paragraphs ? new List<(int From, int To)>() : null, new Stack<int>());
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && ++Elements > _most) throw new UnreadableException(WordRejection.TooLarge, "There are more elements in it than in any file that people write.");
            if (reader.Depth > Deepest) throw new UnreadableException(WordRejection.Damaged, $"In '{Path}' over {Deepest} elements stand in one another.");
            if (places is null || reader.NodeType is not (XmlNodeType.Element or XmlNodeType.EndElement) || !IsPlace(reader.LocalName)) continue;
            var name = starts![lines.LineNumber - 1] + lines.LinePosition - 1;
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (name < 1 || Text[name - 1] != '<') throw Lost();
                if (!reader.IsEmptyElement) open.Push(places.Count);
                places.Add((name - 1, reader.IsEmptyElement ? End(Text, name) : 0));
            }
            else
            {
                if (name < 2 || Text[name - 1] != '/' || Text[name - 2] != '<') throw Lost();
                var place = open.Pop();
                places[place] = (places[place].From, End(Text, name));
            }
        }
        return places;

        UnreadableException Lost() => new(WordRejection.Damaged, $"'{Path}' in the file is written in a way that cannot be followed.");

        List<int> Lines()
        {
            List<int> starts = [0];
            for (var i = 0; i < Text.Length; i++)
                if (Text[i] == '\n' || Text[i] == '\r' && (i + 1 == Text.Length || Text[i + 1] != '\n')) starts.Add(i + 1);
            return starts;
        }
    }

    /// <summary>The whole file with other text in some places.</summary>
    /// <param name="others">The places, in any order, none in another one, and what comes there. At a place without a length it is put in.</param>
    public byte[] With(IEnumerable<(int From, int To, string Text)> others)
    {
        var made = new StringBuilder(Text.Length + 1024);
        var at = 0;
        foreach (var (from, to, text) in others.OrderBy(one => one.From).ThenBy(one => one.To))
        {
            made.Append(Text, at, from - at).Append(text);
            at = to;
        }
        made.Append(Text, at, Text.Length - at);
        return [.. _mark, .. _encoding.GetBytes(made.ToString())];
    }

    /// <summary>An element as it is written at this place, where the names of the vocabularies are known already.</summary>
    public static string Write(XElement element, XElement around)
    {
        // What stands around it says which vocabularies there are, so it is written inside of an element that says the same.
        var frame = new XElement("x");
        foreach (var name in around.AncestorsAndSelf().Reverse().SelectMany(one => one.Attributes()).Where(one => one.IsNamespaceDeclaration)) frame.SetAttributeValue(name.Name, name.Value);
        if (frame.Attribute("xmlns") is not null) frame.Name = XName.Get("x", frame.Attribute("xmlns")!.Value);
        frame.Add(element);
        var made = new StringBuilder();
        using (var writer = XmlWriter.Create(made, new() { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize, NewLineChars = "\n", NamespaceHandling = NamespaceHandling.OmitDuplicates, CheckCharacters = true }))
            frame.WriteTo(writer);
        var text = made.ToString();
        return text[End(text, 0)..text.LastIndexOf("</", StringComparison.Ordinal)];
    }
}
