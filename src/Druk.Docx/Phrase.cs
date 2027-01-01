using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>What a piece of a run is.</summary>
internal enum Bit
{
    /// <summary>Text that is seen.</summary>
    Text,

    /// <summary>A picture, the mark of a note or anything else that is no text and that people see.</summary>
    Thing,

    /// <summary>Something that nobody sees, and that stays when the text around it goes.</summary>
    Mark,

    /// <summary>A part of a field that is not its result.</summary>
    Code,
}

/// <summary>A piece of a run.</summary>
/// <param name="Run">The run.</param>
/// <param name="Node">The element in it.</param>
/// <param name="From">Where it begins in the text of the paragraph.</param>
/// <param name="To">Where it ends there.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Field">Which field of the paragraph it belongs to, or -1.</param>
/// <param name="Lock">Why it cannot be changed, if it cannot.</param>
internal readonly record struct Piece(XElement Run, XElement Node, int From, int To, Bit Kind, int Field, string? Lock);

/// <summary>What stands in a paragraph, in the order of the file: words that stay, came or are gone, things that are no text, and where comments begin and end.</summary>
/// <param name="From">Where in the text it begins.</param>
/// <param name="To">Where it ends, which is the same place for all that is not in the text.</param>
/// <param name="Run">The run it stands in, if it does.</param>
/// <param name="Node">What it is.</param>
/// <param name="Kind">Whether it came or went.</param>
/// <param name="Author">Who has done so.</param>
/// <param name="Gone">The words that are gone.</param>
/// <param name="Field">The field that begins there.</param>
internal readonly record struct Sight(int From, int To, XElement? Run, XElement Node, ChangeKind? Kind, string? Author, string? Gone = null, Field? Field = null);

/// <summary>A field, such as a reference or a date: Word writes its text anew whenever it likes.</summary>
/// <param name="Simple">The element, for a field that is one.</param>
internal sealed partial class Field(XElement? Simple)
{
    public XElement? Element { get; } = Simple;

    public StringBuilder Code { get; } = new();

    public int From { get; set; }

    public int To { get; set; }

    /// <summary>Where it leads, if it is a link out of the file.</summary>
    public string? Target => Said(Leading());

    /// <summary>The name of the place in the file, or in the other one, to which it leads.</summary>
    public string? Place => IsLink().IsMatch(Code.ToString()) ? Said(Within()) : null;

    private string? Said(Regex what) => what.Match(Code.ToString()) is { Success: true } said ? Regex.Replace(said.Groups[1].Value + said.Groups[2].Value, @"\\(.)", "$1", RegexOptions.CultureInvariant) : null;

    [GeneratedRegex("""^\s*HYPERLINK\s+(?:"((?:[^"\\]|\\.)+)"|([^\s"\\]\S*))""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Leading();

    [GeneratedRegex("""\s\\l\s+(?:"((?:[^"\\]|\\.)+)"|([^\s"\\]\S*))""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Within();

    [GeneratedRegex("""^\s*HYPERLINK\s""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsLink();

    /// <summary>Whether its text is changed only together with it. What a link shows and what somebody has typed into a form stays as it is written.</summary>
    public bool IsWhole => Code.ToString().AsSpan().Trim() is var code && !code.StartsWith("HYPERLINK", StringComparison.OrdinalIgnoreCase) && !code.StartsWith("FORMTEXT", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The text of one paragraph and what every piece of it was made from.</summary>
internal sealed class Phrase
{
    private readonly StringBuilder _text = new(), _before = new();
    private readonly XNamespace _w;
    private const int MostOpen = 100;

    /// <summary>Instead of the fields that began before a paragraph, where there are some that never end or never began. Word passes over those, and so no field goes on in another paragraph.</summary>
    public static readonly IReadOnlyList<bool> Loose = new bool[1];

    private static readonly Field Elsewhere = new(null); // stands for all that began in other paragraphs

    private readonly List<(Field Field, bool Result)> _open = [], _gone = []; // the second ones are marked as deleted
    private readonly HashSet<XElement>? _lone;
    private int _within;
    private string? _lock;
    private (string? Author, DateTime? Time)? _came, _went;

    /// <param name="paragraph">The paragraph.</param>
    /// <param name="open">For the fields that began in a paragraph before it, whether their result has begun.</param>
    public Phrase(XElement paragraph, IReadOnlyList<bool> open)
    {
        _w = paragraph.Name.Namespace;
        if (ReferenceEquals(open, Loose)) _lone = Lone(paragraph);
        else foreach (var result in open) _open.Add((Elsewhere, result));
        _within = _open.Count;
        IsInField = _open.Count > 0;
        Read(paragraph, 0);
        if (Fields.Count > 0 && _open.Exists(one => one.Field != Elsewhere)) IsInField = true;
        Open = _lone is not null ? Loose : _open.Count == 0 ? [] : _open.Count == open.Count && _open.Select(one => one.Result).SequenceEqual(open) ? open : [.. _open.Select(one => one.Result)];
        (Text, Before) = (_text.ToString(), _before.ToString());
    }

    public string Text { get; }

    public string Before { get; }

    public List<Piece> Pieces { get; } = [];

    public List<Field> Fields { get; } = [];

    /// <summary>The links that are no fields: the name under which the part knows the address, that of the place in this file or in that one, and what one clicks on.</summary>
    public List<(string? Id, string? Place, int From, int To)> Links { get; } = [];

    /// <summary>Whether something in it leads elsewhere.</summary>
    public bool HasLink => Links.Count > 0 || Fields.Exists(one => one.Target is not null || one.Place is not null);

    /// <summary>Whether it is a part of a field that goes over several paragraphs, such as a table of contents.</summary>
    public bool IsInField { get; }

    /// <summary>For the fields that go on after it, whether their result has begun.</summary>
    public IReadOnlyList<bool> Open { get; }

    /// <summary>What came and went in it.</summary>
    public List<(ChangeKind Kind, StringBuilder Text, string? Author, DateTime? Time)> Changes { get; } = [];

    /// <summary>All that people see in it, in the order of the file.</summary>
    public List<Sight> Sights { get; } = [];

    /// <summary>The runs with digits or a sign before one in what it said before the changes, and where in <see cref="Before"/> they stand.</summary>
    public List<(XElement Run, int From, int To)> Earlier { get; } = [];

    /// <summary>Where comments begin and end.</summary>
    public List<(string Id, int At, bool Begins)> Comments { get; } = [];

    /// <summary>Whether it has a formula that is no text of Word.</summary>
    public bool HasFormula { get; private set; }

    /// <summary>Whether it has a box to tick of the old kind, which is no text either.</summary>
    public bool HasBox { get; private set; }

    /// <summary>Whether something stands in it that people see and that is not in its text: a picture, a box to tick, or a field that says something only by its code.</summary>
    public bool HasMore => HasBox || Pieces.Exists(piece => piece.Kind == Bit.Thing)
        || Sights.Exists(its => its is { Field: { } made, Kind: not ChangeKind.Deleted } && made.To <= made.From && Formulas.Of(made.Code.ToString()) is { Length: > 0 });

    private static UnreadableException TooDeep() => new(WordRejection.Damaged, $"In the text over {MostOpen} fields stand in one another.");

    private bool IsSeen => _open.TrueForAll(one => one.Result) && (_went is null || _gone.TrueForAll(one => one.Result));

    /// <summary>Whether every field in a text that has begun also ends there.</summary>
    public static bool IsEven(XElement story)
    {
        var open = 0;
        foreach (var one in Marks(story)) if ((open += one.Begins ? 1 : -1) < 0) return false;
        return open == 0;
    }

    /// <summary>The marks of fields in a paragraph that belong to no field.</summary>
    private static HashSet<XElement> Lone(XElement paragraph)
    {
        var (lone, open) = (new HashSet<XElement>(), new Stack<XElement>());
        foreach (var (mark, begins) in Marks(paragraph))
            if (begins) open.Push(mark);
            else if (!open.TryPop(out _)) lone.Add(mark);
        lone.UnionWith(open);
        return lone;
    }

    // Boxes are texts of their own, and what is marked as deleted has fields of its own.
    private static IEnumerable<(XElement Mark, bool Begins)> Marks(XElement around)
    {
        var w = around.Name.Namespace;
        foreach (var one in around.Descendants(w + "fldChar"))
            if ((string?)one.Attribute(w + "fldCharType") is ("begin" or "end") and var kind && !one.Ancestors().TakeWhile(up => up != around).Any(up => up.Name.LocalName is "txbxContent" or "del" or "moveFrom")) yield return (one, kind == "begin");
    }

    /// <summary>What Word shows of a thing that stands there once for newer and once for older programs.</summary>
    public static XElement? Shown(XElement alternatives) => alternatives.Elements().FirstOrDefault(one => one.Name.LocalName == "Choice"
        && ((string?)one.Attribute("Requires") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).All(name => one.GetNamespaceOfPrefix(name)?.NamespaceName is { } its && (its.StartsWith("http://schemas.microsoft.com/office/", StringComparison.Ordinal) || its.StartsWith("http://schemas.openxmlformats.org/", StringComparison.Ordinal))))
        ?? alternatives.Elements().FirstOrDefault(one => one.Name.LocalName == "Fallback");

    /// <summary>A paragraph to work on. It still knows the vocabularies that are named around it, because what Word shows of a thing may depend on them.</summary>
    public static XElement Copy(XElement paragraph)
    {
        var made = new XElement(paragraph);
        foreach (var name in paragraph.Ancestors().SelectMany(one => one.Attributes()).Where(one => one.IsNamespaceDeclaration))
            if (made.Attribute(name.Name) is null) made.SetAttributeValue(name.Name, name.Value);
        return made;
    }

    /// <summary>Why nobody changes what stands there in that way.</summary>
    public const string Twice = "It stands there twice, for newer and for older programs.";

    private void Read(XElement parent, int depth)
    {
        foreach (var one in parent.Elements())
        {
            if (one.Name.Namespace != _w)
            {
                if (one.Name.LocalName is "oMath" or "oMathPara")
                {
                    Meet(null, one);
                    if (_went is not null) continue;
                    HasFormula = true;
                    Pieces.Add(new(one, one, _text.Length, _text.Length, Bit.Thing, FieldNow, _lock ?? "A formula stands there, and it cannot be taken out as a change."));
                }
                else if (one.Name.LocalName == "AlternateContent" && Shown(one) is { } shown)
                {
                    var kept = _lock;
                    _lock ??= Twice;
                    Read(shown, depth + 1);
                    _lock = kept;
                }
                continue;
            }
            switch (one.Name.LocalName)
            {
                case "r":
                    Run(one);
                    break;
                case "ins" or "moveTo":
                    var came = _came;
                    _came = Signed(one);
                    Read(one, depth + 1);
                    _came = came;
                    break;
                case "del" or "moveFrom":
                    var went = _went;
                    _went = Signed(one);
                    Read(one, depth + 1);
                    _went = went;
                    break;
                case "fldSimple":
                    if (_open.Count >= MostOpen) throw TooDeep();
                    var simple = new Field(one) { From = _text.Length };
                    simple.Code.Append((string?)one.Attribute(_w + "instr"));
                    if (_open.Count == 0) Fields.Add(simple);
                    Meet(one.Element(_w + "r"), one, simple);
                    _open.Add((simple, true));
                    Read(one, depth + 1);
                    _open.Remove((simple, true));
                    simple.To = _text.Length;
                    break;
                case "sdt":
                    var before = _lock;
                    _lock ??= LockOf(one);
                    if (one.Element(_w + "sdtContent") is { } content) Read(content, depth + 1);
                    _lock = before;
                    break;
                case "hyperlink" or "smartTag" or "customXml" or "dir" or "bdo":
                    var (start, pieces) = (_text.Length, Pieces.Count);
                    Read(one, depth + 1);
                    if (one.Name.LocalName == "hyperlink" && (_text.Length > start || Pieces.Skip(pieces).Any(piece => piece.Kind == Bit.Thing))
                        && (one.Attributes().FirstOrDefault(its => its.Name.LocalName == "id" && its.Name.NamespaceName.EndsWith("/relationships", StringComparison.Ordinal))?.Value, (string?)one.Attribute(_w + "anchor")) is var (address, place) && (address ?? place) is not null)
                        Links.Add((address, place, start, _text.Length));
                    break;
                case "commentRangeStart" or "commentRangeEnd" when (string?)one.Attribute(_w + "id") is { } id:
                    Comments.Add((id, _text.Length, one.Name.LocalName == "commentRangeStart"));
                    Sights.Add(new(_text.Length, _text.Length, null, one, null, null));
                    break;
            }
        }
    }

    /// <summary>Whether a content control holds plain text or one thing: a date, a choice, a picture. Word opens no file with the mark of a comment or a second paragraph in one of these.</summary>
    public static bool IsPlain(XElement control) =>
        SaysOf(control).Any(one => one.Name.LocalName is "text" or "date" or "dropDownList" or "comboBox" or "picture" or "checkbox");

    /// <summary>What a content control says of itself.</summary>
    private static IEnumerable<XElement> SaysOf(XElement control) => Meant(control).FirstOrDefault(one => one.Name == control.Name.Namespace + "sdtPr") is { } says ? Meant(says) : [];

    /// <summary>What stands in an element, with what newer programs take instead of what stands there for older ones.</summary>
    private static IEnumerable<XElement> Meant(XElement says, int depth = 0) => says.Elements().SelectMany(one =>
        one.Name.LocalName != "AlternateContent" ? [one] : depth < 5 && Shown(one) is { } shown ? Meant(shown, depth + 1) : []);

    /// <summary>Whether something is switched on that is either there or not.</summary>
    public static bool Is(XElement? says) => says is not null && (string?)says.Attribute(says.Name.Namespace + "val") is null or "1" or "true" or "on";

    /// <summary>Why nobody may write into a content control, if nobody may.</summary>
    public static string? LockOf(XElement control)
    {
        var w = control.Name.Namespace;
        var says = SaysOf(control).ToList();
        if ((string?)says.Find(one => one.Name == w + "lock")?.Attribute(w + "val") is "contentLocked" or "sdtContentLocked") return "It is locked by whoever made the file.";
        // Word 2013 has one of its own for what older ones do not know. Of a part that repeats, the words between its fields are not from there.
        if (says.Exists(one => one.Name.LocalName == "dataBinding") && !says.Exists(one => one.Name.LocalName == "repeatingSection")) return "Word takes this text from the data of the file, and would write the old one again.";
        return says.Exists(one => one.Name.LocalName is "dropDownList" or "comboBox" or "date" or "checkbox" or "picture" or "citation") ? "It is a field to choose from, such as a date or a list." : null;
    }

    private (string?, DateTime?) Signed(XElement change) => ((string?)change.Attribute(_w + "author"), WordFile.Time((string?)change.Attribute(_w + "date")));

    private void Run(XElement run)
    {
        foreach (var node in run.Elements())
        {
            if (node.Name.Namespace != _w)
            {
                Add(run, node, Bit.Thing); // such as a drawing with another one for older programs
                continue;
            }
            switch (node.Name.LocalName)
            {
                case "rPr":
                    break;
                case "t" or "delText":
                    Say(run, node, Written(node));
                    break;
                case "tab" or "ptab":
                    Say(run, node, "\t");
                    break;
                case "br" when (string?)node.Attribute(_w + "type") is null or "textWrapping":
                case "cr":
                    Say(run, node, "\n");
                    break;
                case "noBreakHyphen":
                    Say(run, node, "\u2011");
                    break;
                case "softHyphen":
                    Say(run, node, "\u00AD");
                    break;
                case "fldChar" when _lone?.Contains(node) == true:
                    Add(run, node, Bit.Mark);
                    break;
                case "fldChar" when _went is not null:
                    // A field that is gone has begun and ended for itself, and the text that stays does not feel it.
                    switch ((string?)node.Attribute(_w + "fldCharType"))
                    {
                        case "begin":
                            if (_gone.Count >= MostOpen) throw TooDeep();
                            _gone.Add((Elsewhere, false));
                            break;
                        case "separate":
                            if (_gone.Count > 0) _gone[^1] = (Elsewhere, true);
                            break;
                        default:
                            if (_gone.Count > 0) _gone.RemoveAt(_gone.Count - 1);
                            break;
                    }
                    break;
                case "fldChar":
                    if (node.Element(_w + "ffData")?.Element(_w + "checkBox") is not null) HasBox = true;
                    switch ((string?)node.Attribute(_w + "fldCharType"))
                    {
                        case "begin":
                            if (_open.Count >= MostOpen) throw TooDeep();
                            var field = new Field(null) { From = _text.Length };
                            Meet(run, node, field);
                            if (_open.Count == 0) Fields.Add(field);
                            _open.Add((field, false));
                            Add(run, node, Bit.Code);
                            break;
                        case "separate":
                            if (_open.Count > 0) _open[^1] = (_open[^1].Field, true);
                            Add(run, node, Bit.Code);
                            break;
                        default:
                            Add(run, node, Bit.Code);
                            if (_open.Count == 0) break;
                            if (_open.Count > _within) _open[^1].Field.To = _text.Length;
                            _open.RemoveAt(_open.Count - 1);
                            break;
                    }
                    break;
                case "instrText" or "delInstrText":
                    if (_open.Count > _within && _went is null) _open[^1].Field.Code.Append(node.Value);
                    Add(run, node, Bit.Code);
                    break;
                case "commentReference":
                    Sights.Add(new(_text.Length, _text.Length, run, node, null, null));
                    Add(run, node, Bit.Mark);
                    break;
                case "lastRenderedPageBreak" or "annotationRef" or "footnoteRef" or "endnoteRef" or "separator" or "continuationSeparator":
                    Add(run, node, Bit.Mark);
                    break;
                default:
                    Add(run, node, Bit.Thing);
                    break;
            }
        }
    }

    // Word leaves out spaces at the ends unless it is told to keep them, and takes the end of a line for a space.
    private static string Written(XElement node)
    {
        var text = node.Value;
        if ((string?)node.Attribute(XNamespace.Xml + "space") != "preserve") text = text.Trim(' ', '\t', '\r', '\n');
        return text.AsSpan().ContainsAny('\t', '\r', '\n') ? text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') : text;
    }

    private void Say(XElement run, XElement node, string text)
    {
        if (!IsSeen)
        {
            Add(run, node, Bit.Code);
            return;
        }
        if (text.Length > 0) Sights.Add(new(_text.Length, _went is null ? _text.Length + text.Length : _text.Length, run, node, Hand.Kind, Hand.Author, _went is null ? null : text));
        if (_went is null)
        {
            Pieces.Add(new(run, node, _text.Length, _text.Length + text.Length, Bit.Text, FieldNow, _lock));
            _text.Append(text);
        }
        if (_came is null)
        {
            if (text.AsSpan().ContainsAnyInRange('0', '9') || text.AsSpan().TrimEnd("-\u2212\u2013").Length < text.Length) Earlier.Add((run, _before.Length, _before.Length + text.Length));
            _before.Append(text);
        }
        if (_went is { } went) Tell(ChangeKind.Deleted, text, went);
        else if (_came is { } came) Tell(ChangeKind.Inserted, text, came);
    }

    // What stands side by side, by the same hand and at the same time, is one change.
    private void Tell(ChangeKind kind, string text, (string? Author, DateTime? Time) who)
    {
        var from = kind == ChangeKind.Inserted ? _text.Length - text.Length : _text.Length;
        if (Changes.Count == 0 || from != _end || (Changes[^1].Kind, Changes[^1].Author, Changes[^1].Time) != (kind, who.Author, who.Time))
            Changes.Add((kind, new(), who.Author, who.Time));
        Changes[^1].Text.Append(text);
        _end = _text.Length;
    }

    private int _end = -1; // of the last change

    private int FieldNow => _open.Count > _within ? Fields.Count - 1 : -1;

    private void Add(XElement run, XElement node, Bit kind)
    {
        if (kind == Bit.Thing) Meet(run, node);
        if (_went is null) Pieces.Add(new(run, node, _text.Length, _text.Length, kind, FieldNow, _lock));
    }

    private (ChangeKind? Kind, string? Author) Hand => _went is { } went ? (ChangeKind.Deleted, went.Author) : _came is { } came ? (ChangeKind.Inserted, came.Author) : (null, null);

    private void Meet(XElement? run, XElement node, Field? field = null)
    {
        if (IsSeen) Sights.Add(new(_text.Length, _text.Length, run, node, Hand.Kind, Hand.Author, null, field));
    }
}
