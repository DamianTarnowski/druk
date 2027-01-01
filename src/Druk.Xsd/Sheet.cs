using System.Text;

namespace Druk;

/// <summary>
/// Sets a file for people to read. What is taken out of the tree for the page is remembered, so in the end it is known what was not, and nothing is lost without a word:
/// neither something that the schema does not know nor something that this code forgot.
/// </summary>
internal sealed partial class Sheet
{
    private const char Nbsp = '\u00A0';
    private const int DeepestIndent = 6, LongestLabel = 260, LongestTitle = 170, LongestHead = 64, LongText = 170;
    private static readonly Colour Grey = Colour.Grey(95), Pale = Colour.Grey(245), Thin = Colour.Grey(214);
    private static readonly TextStyle Tiny = new() { Size = 6, Colour = Grey }, Fine = new() { Size = 7, Colour = Grey };

    private readonly XsdResult.Done _done;
    private readonly XsdLook _look;
    private readonly bool[] _shown;
    private readonly Dictionary<Element, Label> _labels = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<(string[] Path, XsdField Field)>> _fields = [];
    private readonly List<(string Code, string Text)> _notes = [];
    private readonly HashSet<(string, string)> _noted = [], _marked = [];
    private readonly List<string> _marks = []; // what the schema fixes, said once at the end
    private readonly List<(Node Node, string? Name, byte[] Bytes)> _files = [];
    private readonly Node _main;
    private readonly List<Node> _beside = [];
    private readonly string _title;
    private readonly string? _subtitle, _subject;

    public Sheet(XsdResult.Done done, XsdLook look)
    {
        (_done, _look, _shown) = (done, look, new bool[done.Count]);
        foreach (var (key, field) in look.Fields)
        {
            var path = key.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (path.Length == 0 || field is null) continue;
            if (!_fields.TryGetValue(path[^1], out var same)) _fields[path[^1]] = same = [];
            same.Add((path, field));
        }
        foreach (var same in _fields.Values) same.Sort((one, other) => other.Path.Length - one.Path.Length);

        // An envelope or two with nothing beside what they hold is no part of the document.
        var main = done.Root;
        while (true)
        {
            var inside = main.Elements.Where(one => !Signature.Is(one)).ToList();
            if (main.HasText) break;
            if (inside.Find(one => one.Local == "TrescDokumentu") is { IsLeaf: false } held)
            {
                _beside.AddRange(inside.Where(one => !ReferenceEquals(one, held) && !IsEmpty(one)));
                main = held;
            }
            else if (inside.Count == 1 && !inside[0].IsLeaf) main = inside[0];
            else break;
        }
        _main = main;

        var code = Find(main, "KodFormularza") ?? Find(main, "KodSprawozdania");
        var words = Words(main) is { } said ? Label.Calm(said.Text) : null;
        var (title, subtitle) = code is null ? (null, null) : Ministry.Title(code.Attribute("kodSystemowy") is { } system && !system.StartsWith("SprFin", StringComparison.Ordinal) ? system : code.Said ?? "");
        _title = look.Title ?? (string.IsNullOrEmpty(title) ? Label.Cut(words ?? Label.Named(main.Local), LongestTitle) : title);
        _subtitle = look.Subtitle ?? subtitle ?? (code is not null && words != _title ? words : null);
        var left = 3000;
        _subject = Subject(main, 0, ref left) ?? Subject(done.Root, 0, ref left);
    }

    private bool IsPolish => _look.Language == XsdLanguage.Polish;

    private string Say(string polish, string english) => IsPolish ? polish : english;

    /// <summary>The code of the form, in the header of the file or right in it.</summary>
    private static Node? Find(Node main, string name) => main["Naglowek"]?[name] ?? main[name];

    private Label? Words(Node node) => node.Known is { } known && _done.Schemas.WordsOf(known) is not null ? LabelOf(node) : null;

    /// <summary>Whom the file is about: the first name of a company or a person in it.</summary>
    private static string? Subject(Node node, int depth, ref int left)
    {
        if ((node["PelnaNazwa"] ?? node["NazwaFirmy"])?.Said is { } company) return company;
        if (node["Nazwisko"]?.Said is { } last) return (node["ImiePierwsze"] ?? node["Imie"])?.Said is { } first ? $"{first} {last}" : last;
        if (depth < 7)
            foreach (var part in node.Elements)
                if (--left < 0) return null;
                else if (Subject(part, depth + 1, ref left) is { } found) return found;
        return null;
    }

    // ---- the document ----

    public Document Document(FontFamily font)
    {
        var body = Blocks();
        var attached = new List<Attachment>();
        if (_look.AttachXml) attached.Add(new(FileName(_title) + ".xml", "text/xml", _done.Xml) { Role = AttachmentRole.Source, Description = _title });
        if (_look.AttachFiles)
        {
            var taken = attached.Select(one => one.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var number = 1;
            foreach (var (_, called, bytes) in _files)
            {
                var name = FileName(called ?? "");
                while (!taken.Add(name)) name = $"{++number}-{FileName(called ?? "")}";
                attached.Add(new(name, Media(name), bytes) { Role = AttachmentRole.Supplement, Description = Label.Cut(called ?? name, 200) });
            }
        }
        return new()
        {
            Font = font,
            Title = _subject is null ? _title : $"{_title} · {_subject}",
            Author = _subject,
            Language = IsPolish ? "pl" : "en",
            Style = new() { Size = 9 },
            Gap = 9,
            Body = body,
            Attachments = attached,
            Page = new()
            {
                Margins = new(Units.Mm(16), Units.Mm(14), Units.Mm(16), Units.Mm(12)),
                Footer = new Row(
                    new Paragraph(_subject is null ? _title : $"{_title} · {_subject}") { Style = Fine, MaxLines = 1 },
                    new RowItem(new Paragraph(Say("Strona", "Page") + " ", new PageNumber(), "/", new PageCount()) { Align = Align.Right, Style = Fine }, 80)) { Gap = 12 },
            },
        };
    }

    /// <summary>A name that every system can save, made of the letters, digits, dots and dashes of the one there is.</summary>
    private static string FileName(string name)
    {
        var text = new StringBuilder();
        foreach (var letter in name.AsSpan(name.LastIndexOfAny(['/', '\\']) + 1))
            if (text.Length < 100) text.Append(char.IsLetterOrDigit(letter) || letter is '-' or '_' or '.' ? letter : '-');
        var made = text.ToString().Trim('.', '-');
        return made.Length > 0 ? made : "plik";
    }

    private static string Media(string name) => name[(name.LastIndexOf('.') + 1)..].ToLowerInvariant() switch
    {
        "pdf" => "application/pdf", "xml" or "xsd" => "text/xml", "txt" => "text/plain", "csv" => "text/csv", "jpg" or "jpeg" => "image/jpeg", "png" => "image/png", "tif" or "tiff" => "image/tiff",
        "doc" => "application/msword", "xls" => "application/vnd.ms-excel", "rtf" => "application/rtf", "zip" => "application/zip", "odt" => "application/vnd.oasis.opendocument.text",
        "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", _ => "application/octet-stream",
    };

    public IReadOnlyList<Block> Blocks()
    {
        var flow = new Flow(this);
        var around = new List<Node>(); // what is said of the envelopes
        for (var node = _main; node is not null; node = node.Parent)
        {
            _shown[node.Number] = !node.HasText || node == _main;
            if (node != _main) around.InsertRange(0, node.Attributes.Where(one => FieldOf(one) is not { Hidden: true } && !IsMark(one)));
        }
        var parts = Parts(_main);
        var header = parts.Find(one => one.Local == "Naglowek" && !one.IsLeaf);
        var top = new Flow(this);
        if (header is not null)
        {
            _shown[header.Number] = true;
            Contents(header, top, 1, 0);
            parts.Remove(header);
        }
        List<Block> head = [new Heading(1, _title) { Style = new() { Size = _title.Length > 60 ? 14 : 20, Colour = _look.Accent } }];
        if (_subtitle is not null) head.Add(new Paragraph(_subtitle) { Style = new() { Size = 9, Colour = Grey } });
        var facts = top.Blocks();
        var title = new Column([.. head, .. facts.Count > 0 ? [new Spacer(2), .. facts] : Array.Empty<Block>()]) { Gap = 4 };
        flow.Add(_look.Logo is null ? title : new Row(title, new(_look.Logo, _look.LogoWidth)) { Gap = 20 });

        Contents(_main, flow, 1, 0, parts);
        if (_beside.Count + around.Count > 0)
        {
            flow.Add(Section(Say("Dane dokumentu elektronicznego", "About the electronic document"), 2));
            foreach (var attribute in around) Fact(flow, attribute, 0, Value(attribute));
            foreach (var node in _beside)
            {
                _shown[node.Number] = true;
                Contents(node, flow, 2, 0);
            }
        }
        Signed(flow);
        if (_look.ShowNotes && _notes.Count > 0)
        {
            flow.Add(Section(Say("Pełne opisy pól", "The whole words of the fields"), 2));
            flow.Add(new Table(Width.Auto.AtMost(110), Width.Share())
            {
                Rows = [.. _notes.Select(note => new TableRow(new Paragraph(note.Code) { Style = new() { Bold = true } }, new Paragraph(note.Text)))], Style = new() { Size = 7 }, Padding = new(0, 1.5, 8, 1.5),
            });
        }
        if (_marks.Count > 0) flow.Add(new Paragraph($"{Say("Oznaczenia w pliku", "Marks in the file")}: {string.Join(" · ", _marks)}") { Style = Fine });
        return Fixed<Block>.Of(flow.Blocks());
    }

    private void Signed(Flow flow)
    {
        foreach (var one in _done.Signatures)
        {
            var who = one.Signer ?? Say("nie wiadomo kto", "nobody knows who");
            var when = one.Said is null ? Say("bez daty", "without a time") : Time(one.Said);
            flow.Add(new Frame(new Column(
                new Paragraph(new Text(Say("Podpis elektroniczny w pliku: ", "Electronic signature in the file: ")), new Text(who, TextStyle.Strong), new Text($", {when}")),
                new Paragraph(Say("Podpisujący i czas według samego pliku. Podpisu nie sprawdzono.", "Signer and time as the file itself has them. The signature was not verified.")) { Style = Fine }) { Gap = 2 })
            { Background = Pale, LeftBar = new(3, _look.Accent), Padding = new(8, 5), KeepTogether = true });
        }
    }

    private Heading Section(string text, int level) => level <= 2
        ? new(2, text) { Style = new() { Size = 11, Bold = true, Colour = _look.Accent }, SpaceBefore = 5 }
        : new(3, text) { Style = new() { Size = 9.5, Bold = true, Colour = _look.Accent }, SpaceBefore = 2 };

    // ---- what is not there ----

    public XsdResult.Found Find()
    {
        Blocks();
        List<XsdUnshown> unknown = [], unshown = [];
        var files = _files.ToDictionary(file => file.Node.Number, _ => "");
        Walk(_done.Root, [], unknown, unshown, files);
        return new(_title, Fixed<XsdUnshown>.Of(unknown), Fixed<XsdUnshown>.Of(unshown), Fixed<XsdFile>.Of([.. _files.Select(file => new XsdFile(file.Name, files[file.Node.Number], file.Bytes))]));
    }

    private void Walk(Node node, List<(string Name, int Number)> way, List<XsdUnshown> unknown, List<XsdUnshown> unshown, Dictionary<int, string> files)
    {
        if (files.ContainsKey(node.Number)) files[node.Number] = Where(way);
        foreach (var attribute in node.Attributes)
        {
            way.Add(("@" + attribute.Local, 0));
            if (attribute.IsStrange) unknown.Add(new(Where(way), Short(attribute.Text)));
            if (!_shown[attribute.Number] && attribute.HasText) unshown.Add(new(Where(way), Short(attribute.Text)));
            way.RemoveAt(way.Count - 1);
        }
        if (!_shown[node.Number] && node.HasText) unshown.Add(new(way.Count > 0 ? Where(way) : Where([(node.Local, 0)]), Short(node.Text)));
        Dictionary<Name, int>? all = null, seen = null;
        if (node.Elements.Count > 1)
        {
            (all, seen) = ([], []);
            foreach (var part in node.Elements) all[part.Name] = all.GetValueOrDefault(part.Name) + 1;
        }
        foreach (var part in node.Elements)
        {
            if (Signature.Is(part)) continue;
            way.Add((part.Local, all is not null && all[part.Name] > 1 ? seen![part.Name] = seen.GetValueOrDefault(part.Name) + 1 : 0));
            if (part.IsStrange) unknown.Add(new(Where(way), Short(All(part))));
            Walk(part, way, unknown, unshown, files);
            way.RemoveAt(way.Count - 1);
        }
    }

    /// <summary>The way to an element in words, made only for what is told. A name may be as long as the file and have a million elements below it, so of a long way there is only the end.</summary>
    private static string Where(List<(string Name, int Number)> way)
    {
        const int Most = 1000;
        var text = "";
        for (var i = way.Count - 1; i >= 0 && text.Length <= Most; i--)
        {
            var (name, number) = way[i];
            text = (name.Length > Most ? name[^(Most + 1)..] : name) + (number > 0 ? $"[{number}]" : "") + (text.Length > 0 ? "/" : "") + text;
        }
        return text.Length <= Most ? text : "…" + text[^(char.IsLowSurrogate(text[^Most]) ? Most - 1 : Most)..];
    }

    private static string Short(string text) => Node.Line(text) is not { } line ? "" : line.Length <= 1000 ? line : line[..(char.IsHighSurrogate(line[999]) ? 999 : 1000)] + "…";

    private static string All(Node node)
    {
        var text = new StringBuilder();
        Add(node);
        return text.ToString();

        void Add(Node one)
        {
            if (text.Length > 4000) return;
            text.Append(one.Text.Length > 4000 ? one.Text[..4000] : one.Text).Append(' ');
            foreach (var part in one.Elements) Add(part);
        }
    }

    // ---- what the caller wants of single fields ----

    private XsdField? FieldOf(Node node)
    {
        if (_fields.Count == 0 || !_fields.TryGetValue(node.IsAttribute ? "@" + node.Local : node.Local, out var same)) return null;
        foreach (var (path, field) in same)
        {
            var (at, left) = (node.Parent, path.Length - 1);
            while (left > 0 && at is not null && at.Local == path[left - 1]) (at, left) = (at.Parent, left - 1);
            if (left == 0) return field;
        }
        return null;
    }

    /// <summary>The elements in one, without those that are to be left out, in the order that is wanted. Signatures are told of elsewhere.</summary>
    private List<Node> Parts(Node node)
    {
        var parts = new List<Node>(node.Elements.Count);
        var ordered = false;
        foreach (var part in node.Elements)
        {
            if (Signature.Is(part)) continue;
            var field = FieldOf(part);
            if (field is { Hidden: true }) continue;
            ordered |= field is { Order: not 0 };
            parts.Add(part);
        }
        return ordered ? [.. parts.OrderBy(part => FieldOf(part)?.Order ?? 0)] : parts;
    }

    private static bool IsEmpty(Node node) => !node.HasText && node.Attributes.TrueForAll(one => !one.HasText) && node.Elements.TrueForAll(IsEmpty);
}
