using System.Globalization;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>
/// Content controls that show data of the file, such as the title in its properties or the number of a contract that a server has put there. Word writes their text anew when it opens the
/// file, so what stands in the text may be out of date (ISO/IEC 29500-1, 17.5.2.6 and 22.5). Only plain text and choices are filled in: a date would need the words of its language.
/// </summary>
internal sealed class Bindings(WordFile file)
{
    private const int MostSteps = 10_000_000, MostOfPath = 2000;
    private const string Core = "{6C3C8BC8-F283-45AE-878A-BAB7291924A1}", Extended = "{6668398D-A668-4E3E-A5EB-62B293D839F1}";

    private readonly Dictionary<(string? Store, string Path, string? Names), string?> _known = [];
    private Dictionary<string, XElement>? _stores;
    private int _steps;

    /// <summary>Gives the controls in a part the text that Word shows.</summary>
    public void Fill(XElement root)
    {
        var w = root.Name.Namespace;
        foreach (var control in root.Descendants(w + "sdt").ToArray())
        {
            if (control.Element(w + "sdtPr") is not { } says || control.Element(w + "sdtContent") is not { } content) continue;
            if (says.Elements().FirstOrDefault(one => one.Name.LocalName == "dataBinding") is not { } bound) continue;
            var choice = says.Elements().FirstOrDefault(one => one.Name.LocalName is "dropDownList" or "comboBox");
            // One that does not say of what kind it is holds plain words as well.
            var plain = says.Element(w + "text");
            if (choice is null && plain is null && says.Elements().Any(one => one.Name.LocalName is "date" or "richText" or "picture" or "checkbox" or "equation" or "citation" or "bibliography" or "group" or "entityPicker" || one.Name.LocalName.StartsWith("docPart", StringComparison.Ordinal) || one.Name.LocalName.StartsWith("repeatingSection", StringComparison.Ordinal))) continue;
            string? Said(string name) => (string?)bound.Attribute(bound.Name.Namespace + name);
            if (Said("xpath") is not { Length: <= MostOfPath } path || Value(Said("storeItemID"), path, Said("prefixMappings")) is not { Length: > 0 } value) continue;
            if (choice?.Elements(w + "listItem").FirstOrDefault(one => (string?)one.Attribute(w + "value") == value) is { } item) value = (string?)item.Attribute(w + "displayText") ?? value;
            Write(content, value, (string?)plain?.Attribute(w + "multiLine") is "1" or "true" or "on");
        }
    }

    private static void Write(XElement content, string value, bool hasLines)
    {
        var w = content.Name.Namespace;
        // Only plain words in one paragraph, as Word writes them. What is marked as a change stays as it is.
        XElement? first = null;
        var (old, paragraphs) = (new System.Text.StringBuilder(), 0);
        foreach (var one in content.Descendants())
            if (one.Name.Namespace != w || one.Name.LocalName is "ins" or "del" or "moveFrom" or "moveTo" or "fldChar" or "fldSimple" or "drawing" or "pict" or "object" or "sdt" or "tbl") return;
            else if (one.Name.LocalName == "p" && ++paragraphs > 1) return;
            else if (one.Name.LocalName == "r") first ??= one;
            else if (one.Name.LocalName == "t") old.Append(one.Value);
            else if (one.Name.LocalName is "br" or "cr") old.Append('\n');
            else if (one.Name.LocalName == "tab" && one.Parent?.Name.LocalName == "r") old.Append('\t');
        // Where there is only one line, Word puts the lines together with nothing between them. A space keeps the last word of one apart from the first of the next.
        value = string.Concat(value.ReplaceLineEndings("\n").Select(one => char.IsControl(one) && one != '\t' && !(hasLines && one == '\n') ? ' ' : one));
        if (first is null || old.ToString() == value || old.ToString().Trim() == value.Trim()) return;
        foreach (var run in content.Descendants(w + "r").Where(one => one != first).ToArray()) run.Remove();
        foreach (var one in first.Elements().Where(one => one.Name.LocalName != "rPr").ToArray()) one.Remove();
        foreach (var (at, line) in value.Split('\n').Index())
        {
            if (at > 0) first.Add(new XElement(w + "br"));
            if (line.Length > 0) first.Add(new XElement(w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line));
        }
    }

    private string? Value(string? store, string path, string? names)
    {
        if (_known.TryGetValue((store, path, names), out var known)) return known;
        string? made = null;
        _stores ??= Stores();
        if (store is not null && _stores.TryGetValue(store, out var root)) made = Find(root, path, Names(names));
        return _known[(store, path, names)] = made;
    }

    private Dictionary<string, XElement> Stores()
    {
        var made = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        void Add(string? id, string path)
        {
            if (id is not null && Root(path) is { } root) made.TryAdd(id, root);
        }

        foreach (var path in file.Related("", "metadata/core-properties")) Add(Core, path);
        foreach (var path in file.Related("", "extended-properties")) Add(Extended, path);
        foreach (var path in file.Related(file.MainPath, "customXml").Take(100))
            foreach (var its in file.Related(path, "customXmlProps").Take(1)) Add(Root(its)?.Attributes().FirstOrDefault(one => one.Name.LocalName == "itemID")?.Value, path);
        return made;
    }

    private XElement? Root(string path)
    {
        try
        {
            return file.Part(path)?.Root;
        }
        catch (UnreadableException)
        {
            return null; // Word opens the file all the same, and leaves the text as it is
        }
    }

    private static Dictionary<string, string> Names(string? mappings)
    {
        // xmlns:ns0='http://…' xmlns:ns1="…"
        var made = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var rest = mappings.AsSpan().Trim(); rest.StartsWith("xmlns:"); rest = rest.TrimStart())
        {
            var equals = rest.IndexOf('=');
            if (equals < 0) break;
            var said = rest[(equals + 1)..].TrimStart();
            if (said is not ['\'' or '"', ..]) break;
            var length = said[1..].IndexOf(said[0]);
            if (length < 0) break;
            made.TryAdd(rest[6..equals].Trim().ToString(), said.Slice(1, length).ToString());
            rest = said[(length + 2)..];
        }
        return made;
    }

    /// <summary>What a path leads to, of the kind that Word writes: names, their number among the same, and perhaps an attribute. For any other, nothing.</summary>
    private string? Find(XElement root, string path, Dictionary<string, string> names)
    {
        var rest = path.AsSpan().Trim();
        XElement? at = null;
        while (rest is ['/', ..])
        {
            rest = rest[1..];
            var end = rest.IndexOfAny('/', '[');
            var name = (end < 0 ? rest : rest[..end]).Trim().ToString();
            rest = end < 0 ? [] : rest[end..];
            if (name is ['@', .. var attribute]) return rest.Length > 0 ? null : at?.Attributes().FirstOrDefault(one => Is(one.Name, attribute, "")) is { IsNamespaceDeclaration: false } its ? its.Value : null;
            if (name == "text()") return rest.Length > 0 ? null : at?.Value;
            if (name.Length == 0) return null;
            var fits = new List<Func<XElement, bool>>();
            var number = 1;
            while (rest is ['[', ..])
            {
                if (Close(rest) is not (> 0 and var close)) return null;
                var says = rest[1..close].Trim();
                rest = rest[(close + 1)..];
                if (int.TryParse(says, NumberStyles.None, CultureInfo.InvariantCulture, out var wanted)) number = wanted;
                else if (number != 1 || !Conditions(says.ToString(), fits)) return null;
            }
            XElement? found = null;
            foreach (var one in at is null ? [root] : at.Elements())
            {
                if (++_steps > MostSteps) return null;
                if (!(name == "*" || Is(one.Name, name, null)) || !fits.TrueForAll(fit => fit(one)) || --number > 0) continue;
                found = one;
                break;
            }
            if (found is null) return null;
            at = found;
        }
        return rest.Length == 0 && at is { HasElements: false } ? at.Value : null;

        bool Is(XName its, string name, string? none)
        {
            var colon = name.IndexOf(':');
            return its.LocalName == name[(colon + 1)..] && its.NamespaceName == (colon < 0 ? none ?? "" : names.GetValueOrDefault(name[..colon]) ?? "\0");
        }

        bool Conditions(string says, List<Func<XElement, bool>> fits)
        {
            foreach (var part in says.Split(" and "))
            {
                var (what, equals) = (part.Trim(), part.Trim().IndexOf('='));
                if (equals < 0 || what[(equals + 1)..].Trim() is not ([('\'' or '"') and var quote, .. var value, var last] and { Length: >= 2 }) || last != quote || value.Contains(quote)) return false;
                switch (what[..equals].Trim())
                {
                    case "name()":
                        fits.Add(one => (one.GetPrefixOfNamespace(one.Name.Namespace) is { Length: > 0 } prefix ? $"{prefix}:{one.Name.LocalName}" : one.Name.LocalName) == value);
                        break;
                    case "local-name()":
                        fits.Add(one => one.Name.LocalName == value);
                        break;
                    case ['@', .. var attribute]:
                        fits.Add(one => one.Attributes().Any(its => Is(its.Name, attribute, "") && its.Value == value));
                        break;
                    default:
                        return false;
                }
            }
            return true;
        }

        // Where a bracket closes, outside of quotation marks.
        static int Close(ReadOnlySpan<char> text)
        {
            var quote = '\0';
            for (var i = 1; i < text.Length; i++)
                if (quote != '\0') quote = text[i] == quote ? '\0' : quote;
                else if (text[i] is '\'' or '"') quote = text[i];
                else if (text[i] == ']') return i;
            return -1;
        }
    }
}
