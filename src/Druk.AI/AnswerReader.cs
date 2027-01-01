using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Druk.Charts;
using Druk.Layout;
using Druk.Typography;

namespace Druk.AI;

/// <summary>Makes a document of the answer of a model. One is used for one answer.</summary>
/// <param name="look">How the document looks, and what the model may refer to.</param>
/// <param name="named">Another name for a path in the JSON, when the model has not written it itself.</param>
internal sealed partial class AnswerReader(DocumentLook look, Func<string, string>? named = null)
{
    private const int MostText = 20_000_000, MostBlocks = 10_000, MostCells = 500_000, MostColumns = 50, MostTogether = 16;

    private static readonly string[] Usual = ["heading", "paragraph", "list", "table", "facts", "callout", "quote", "code", "chart", "qr", "signatures", "page_break", "sources"];

    private string[] Kinds => look.Clauses is null ? Usual : [.. Usual, "clauses"];

    private readonly Findings _findings = new();
    private readonly Places _places = new();
    private readonly List<Block> _body = [];
    private readonly Dictionary<string, (string Path, string Text)> _notes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Footnote?> _made = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _sources = new(StringComparer.OrdinalIgnoreCase); // their numbers
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DocumentSource> _given = (look.Sources ?? []).ToDictionary(source => source.Id, StringComparer.OrdinalIgnoreCase);
    private readonly bool _isGiven = look.Sources is not null; // and not the business of the model
    private readonly List<DocumentSource> _cited = []; // those of them that a text refers to, in the order of their numbers
    private readonly List<DocumentCitation> _citations = [];
    private readonly HashSet<(string Path, string Id)> _told = [];
    private readonly HashSet<string> _covered = []; // texts with a reference of any kind
    private readonly List<string> _telling = []; // the paths of texts that ought to have a source
    private (int At, Fields Fields)? _listed; // where the list of given sources goes, which is written when all of them are known
    private readonly double _size = look.Size is >= 5 and <= 40 ? look.Size : 10.5;
    private string _language = "en";
    private string _text = ""; // the path of the text that is being read
    private string? _note; // the path of the note that is being read
    private int _cells, _charts;
    private MarkdownLook? _words;
    private InlineDrawing?[]? _boxes;

    private Colour Pale => new(Mix(look.Accent.Red), Mix(look.Accent.Green), Mix(look.Accent.Blue));

    private TextStyle Small => new() { Size = _size * 0.86, Colour = Colour.Grey(95) };

    private static byte Mix(byte part) => (byte)(255 - (255 - part) / 12);

    public DocumentJsonResult Read(string answer)
    {
        using var json = Open(answer, "blocks", _findings, out var refused);
        return json is null ? refused! : Make(json.RootElement);
    }

    /// <summary>The object in an answer.</summary>
    /// <param name="answer">The answer, maybe with words or a fence around the object.</param>
    /// <param name="main">The property that tells such an object from another one.</param>
    /// <param name="findings">What is worth to be said about it.</param>
    /// <param name="refused">Why there is none.</param>
    public static JsonDocument? Open(string answer, string main, Findings findings, out DocumentJsonResult.Rejected? refused)
    {
        refused = null;
        if (answer.Length > MostText) return No($"The answer is longer than {MostText} characters. Write a shorter document.", out refused);
        var start = Start(answer);
        if (start < 0) return No("There is no JSON object in the answer. Answer with one object as the schema describes it, and nothing else.", out refused);
        var bytes = Encoding.UTF8.GetBytes(answer[start..]);
        JsonDocument json;
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, AllowMultipleValues = true });
            json = JsonDocument.ParseValue(ref reader);
            var rest = Encoding.UTF8.GetString(bytes.AsSpan((int)reader.BytesConsumed)).Trim(" \t\r\n`".ToCharArray());
            if (rest.Contains('{') && rest.Contains($"\"{main}\"", StringComparison.Ordinal)) findings.Wrong("$", "There are several JSON objects in the answer, and only one can be printed. Put everything into one.");
            else if (rest.Length > 0 || answer.AsSpan(0, start).ContainsAnyExcept(" \t\r\n\uFEFF`jsonJSON")) findings.Notice("$", "The words around the JSON are left out.");
        }
        catch (JsonException wrong)
        {
            // It tells the line and the byte in it, counted from 0.
            var ended = wrong.BytePositionInLine is { } at && wrong.LineNumber is { } line && Encoding.UTF8.GetString(bytes) is var whole && whole.AsSpan().Count('\n') <= line && at >= Encoding.UTF8.GetByteCount(whole.AsSpan(whole.LastIndexOf('\n') + 1).TrimEnd("` \r\n")) - 1;
            return No(ended ? "The JSON stops in the middle, most likely because the answer got too long. Write the whole object again, shorter if need be."
                : string.Create(CultureInfo.InvariantCulture, $"This is not valid JSON: {Reason(wrong)} It goes wrong in line {(wrong.LineNumber ?? 0) + 1} of the object, near byte {(wrong.BytePositionInLine ?? 0) + 1}."), out refused);
        }
        return json;

        static JsonDocument? No(string message, out DocumentJsonResult.Rejected? refused)
        {
            refused = new([new("$", message)]);
            return null;
        }
    }

    private static string Reason(JsonException wrong)
    {
        var end = wrong.Message.IndexOf(" LineNumber", StringComparison.Ordinal);
        return end < 0 ? wrong.Message : wrong.Message[..end];
    }

    /// <summary>Where the object begins: at the first brace, but behind a fence when there is one, because words before it may have braces too.</summary>
    private static int Start(string answer)
    {
        var first = answer.IndexOf('{');
        if (first < 0 || answer.AsSpan(0, first).Trim().IsEmpty) return first;
        // One inside the object stands in a text, where no line ends.
        return Fence().Match(answer) is { Success: true } fence && answer.IndexOf('{', fence.Index) is >= 0 and var fenced ? fenced : first;
    }

    [GeneratedRegex(@"^[ \t]*```json", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    private DocumentJsonResult Make(JsonElement root)
    {
        if (Fields.Of(root, "$", _findings, ["title", "subtitle", "language", "author", "date", "blocks", "notes"]) is not { } fields) return new DocumentJsonResult.Rejected(Named(_findings.Problems));
        var title = fields.Line("title");
        if (title.Length == 0) _findings.Wrong("$.title", "The document needs a title.");
        _language = fields.Line("language").Replace('_', '-');
        if (_language.Length == 0) _findings.Wrong("$.language", "Say in what language the document is, such as en-GB or pl.");
        else if (!LineRules.IsLanguage(_language)) _findings.Wrong("$.language", $"'{Fields.Cut(_language)}' is not a language. Write a BCP 47 tag, such as en-GB or pl.");
        _words = new() { Code = look.Code, Link = new() { Colour = look.Accent }, Note = Refer };

        var blocks = fields.Some("blocks").Take(MostBlocks + 1).ToArray();
        if (blocks.Length > MostBlocks) _findings.Wrong("$.blocks", $"There are more than {MostBlocks} blocks. Write a shorter document.");
        // Texts refer to what comes later, so the names come first.
        foreach (var (note, path) in fields.List("notes"))
            if (Fields.Of(note, path, _findings, ["id", "text"]) is { } one && Id(one) is { } id)
                if (_given.ContainsKey(id)) _findings.Wrong(path + ".id", $"The id '{Fields.Cut(id)}' is that of a source, so no text could refer to this note. Give the note another one.");
                else if (!_notes.TryAdd(id, (path + ".text", one.Needed("text")))) _findings.Wrong(path + ".id", Twice(id, _notes[id].Path[..^5]));
        var places = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // of the sources
        foreach (var (block, path) in blocks)
            if (block.ValueKind == JsonValueKind.Object && Property(block, "type") is { ValueKind: JsonValueKind.String } type && Is(type, "sources") && Property(block, "items") is { } items && items.ValueKind == JsonValueKind.Array)
                foreach (var (item, at) in items.EnumerateArray().Select((item, at) => (item, at)))
                {
                    if (Property(item, "id") is not { } said) continue; // told when the block is made
                    var place = string.Create(CultureInfo.InvariantCulture, $"{path}.items[{at}].id");
                    if (Bare(Fields.Said(said, place, new())) is not { Length: > 0 } id) continue;
                    if (_isGiven)
                    {
                        if (!_given.ContainsKey(id)) _findings.Wrong(place, $"There is no source '{Fields.Cut(id)}'. {Sources()}");
                        continue;
                    }
                    if (_notes.TryGetValue(id, out var note)) _findings.Wrong(place, Twice(id, note.Path[..^5]));
                    else if (!_sources.TryAdd(id, _sources.Count + 1)) _findings.Wrong(place, Twice(id, places[id]));
                    else places[id] = place[..^3];
                }

        if (look.Clauses is not null) Find(blocks);

        Begin(title, fields);
        foreach (var (block, path) in blocks)
        {
            if (_findings.Full) break;
            Add(block, path);
        }
        if (_body[^1] is PageBreak) _body.RemoveAt(_body.Count - 1);
        if (_isGiven) List();
        foreach (var (id, (path, _)) in _notes)
            if (!_used.Contains(id)) _findings.Wrong(path[..^5], $"No text refers to this note, so nobody would see it. Write [^{Fields.Cut(id)}] in the text it belongs to, or leave it out.");
        if (_findings.Problems.Count > 0) return new DocumentJsonResult.Rejected(Named(_findings.Problems));
        _places.Named = named;
        return new DocumentJsonResult.Done(Whole(title, fields), Named(_findings.Notices))
        {
            Json = root.GetRawText(),
            Places = _places,
            Citations = _citations,
            Uncited = !_isGiven ? [] : [.. _telling.Distinct().Where(path => !_covered.Contains(path))],
        };
    }

    private IReadOnlyList<DocumentProblem> Named(List<DocumentProblem> found) => named is null ? found : [.. found.Select(problem => problem with { Path = named(problem.Path) })];

    private static string Twice(string id, string other) => $"The id '{Fields.Cut(id)}' stands in {other} as well. If both say the same, leave one of the two out. Otherwise give this one another id.";

    private static JsonElement? Property(JsonElement element, string name)
    {
        try
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;
        }
        catch (InvalidOperationException) // the name of another one has half of a character in it
        {
            return null;
        }
    }

    private static bool Is(JsonElement type, string kind)
    {
        try
        {
            return string.Equals(type.GetString()?.Trim(), kind, StringComparison.OrdinalIgnoreCase);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private string? Id(Fields fields)
    {
        if (Bare(fields.Line("id")) is { Length: > 0 and <= 150 } id && id.AsSpan().IndexOfAny("[]\\`") < 0) return id;
        _findings.Wrong(fields.Path + ".id", "There has to be a short name, such as s1, that texts refer to as [^s1].");
        return null;
    }

    /// <summary>An id without the marks that belong only into the text.</summary>
    internal static string Bare(string id)
    {
        var bare = string.Join(' ', id.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (bare.StartsWith('[') && bare.EndsWith(']')) bare = bare[1..^1];
        return bare.TrimStart('^').Trim();
    }

    /// <summary>The number of the source, or the note, that stands for <c>[^name]</c>.</summary>
    private Inline? Refer(string name)
    {
        var id = Bare(name);
        if (_given.TryGetValue(id, out var given))
        {
            if (_sources.TryAdd(id, _sources.Count + 1)) _cited.Add(given);
            if (_told.Add((_text, given.Id))) _citations.Add(new(_text, given));
        }
        _covered.Add(_text);
        if (_sources.TryGetValue(id, out var number)) return new Link(Name(number), string.Create(CultureInfo.InvariantCulture, $"[{number}]")) { Style = new() { Colour = look.Accent } };
        if (!_notes.TryGetValue(id, out var note))
        {
            _findings.Wrong(_text, _isGiven ? $"The text refers to [^{Fields.Cut(name)}], and there is no source and no note with this id. {Sources()} When none of them says it, do not say it either."
                : $"The text refers to [^{Fields.Cut(name)}], and there is no source and no note with this id. Add one, or take the reference out.");
            return null;
        }
        if (_note is not null)
        {
            _findings.Wrong(_text, $"A note cannot refer to another note, as this one does to [^{Fields.Cut(name)}].");
            return null;
        }
        _used.Add(id);
        _places.Note(_text, note.Path, note.Text);
        if (_made.TryGetValue(id, out var made)) return made;
        var before = _text;
        _note = note.Path;
        made = new Footnote(Words(note.Text, note.Path));
        (_note, _text) = (null, before);
        return _made[id] = made;
    }

    /// <summary>The sources there are, for a model that has named another one.</summary>
    private string Sources() => _given.Count == 0 ? "There are no sources at all." : $"There are only these: {string.Join(", ", _given.Values.Take(60).Select(source => source.Id))}{(_given.Count > 60 ? " and others that you were given" : "")}.";

    private static string Name(int source) => string.Create(CultureInfo.InvariantCulture, $"#source-{source}");

    /// <summary>A text with its Markdown. The ends of its lines stay where they are.</summary>
    private IReadOnlyList<Inline> Words(string text, string path)
    {
        _text = path;
        text = text.ReplaceLineEndings("\n").Trim();
        if (text.Length > 5 && Beginning().Match(text) is { Success: true } wrong)
            _findings.Wrong(path, wrong.Groups[1].Success ? "There is a heading in the text. Make it a block of the type heading." : wrong.Groups[2].Success ? ListInside : wrong.Groups[3].Success ? "There is a table in the text. Make it a block of the type table." : "There are lines of code in the text. Make them a block of the type code, without the fences.");
        var said = Markdown.ReadInline(text.Replace("\\\n", "\n", StringComparison.Ordinal).Replace("\n", "  \n", StringComparison.Ordinal), _words, out var losses);
        foreach (var loss in losses) _findings.Wrong(path, loss.Replace(", and to headings of the same text", "", StringComparison.Ordinal));
        var made = Blanked(said, path);
        // Marks such as * and _ have divided it, so it is no blank, and nobody would ever fill it in.
        if (text.Contains("{{", StringComparison.Ordinal) && Missing().IsMatch(Letters(made))) _findings.Wrong(path, "Write the name of what is missing in plain words between {{ and }}, without Markdown.");
        made = Numbered(made, path);
        if (look.Clauses is not null && text.Contains("[[", StringComparison.Ordinal) && Reference().IsMatch(Letters(made))) _findings.Wrong(path, "Write the id of a clause between [[ and ]] as it is, without Markdown.");
        return Referred(Boxed(made));

        string Letters(IReadOnlyList<Inline> words) => string.Concat(words.Select(one => one is Link link ? Letters(link.Content) : one is Text { Value: var value } letters ? IsCode(letters) ? "`" : value : ""));
    }

    private bool IsCode(Text text) => text.Style is { } style && (style.Font is not null || style.Colour == look.Code.Colour && look.Code.Colour is not null);

    /// <summary>Words in one line without Markdown, but with what is still missing.</summary>
    private IReadOnlyList<Inline> Line(string text, string path) => Blanked([new Text(text)], path);

    /// <summary>Puts blanks where the model has written what is missing, as in <c>{{date of signing}}</c>. In code braces are braces.</summary>
    private IReadOnlyList<Inline> Blanked(IReadOnlyList<Inline> said, string path, int depth = 0)
    {
        if (depth > 8 || !said.Any(one => one is Text { Value: var value } && value.Contains("{{", StringComparison.Ordinal) || one is Link)) return said;
        var words = new List<Inline>(said.Count);
        foreach (var one in said)
        {
            if (one is Link link)
            {
                var inside = Blanked(link.Content, path, depth + 1);
                words.Add(ReferenceEquals(inside, link.Content) ? link : new Link(link.Target, inside) { Style = link.Style });
                continue;
            }
            if (one is not Text text || IsCode(text))
            {
                words.Add(one);
                continue;
            }
            var from = 0;
            foreach (var found in Missing().EnumerateMatches(text.Value))
            {
                if (found.Index > from) words.Add(text with { Value = text.Value[from..found.Index] });
                if (Blank(text.Value.Substring(found.Index + 2, found.Length - 4), path) is { } name) words.Add(new Blank(name, text.Style));
                from = found.Index + found.Length;
            }
            if (from < text.Value.Length) words.Add(from == 0 ? text : text with { Value = text.Value[from..] });
        }
        return words;
    }

    /// <summary>The name of a blank as the program knows it.</summary>
    private string? Blank(string said, string path)
    {
        var name = string.Join(' ', said.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length is 0 or > 100) _findings.Wrong(path, "Between {{ and }} there have to be a few words that say what is missing, such as {{date of signing}}.");
        else if (look.Blanks is null) return name;
        else if (look.Blanks.FirstOrDefault(one => string.Equals(one, name, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
        else _findings.Wrong(path, $"Nobody can fill in {{{{{Fields.Cut(name)}}}}}. " + (look.Blanks.Count == 0 ? "Write the sentence without it." : $"There are only these: {string.Join(", ", look.Blanks.Take(60).Select(one => $"{{{{{one}}}}}"))}. Use one of them, or write the sentence without it."));
        return null;
    }

    [GeneratedRegex(@"\{\{[^{}]*\}\}")]
    private static partial Regex Missing();

    /// <summary>Tells that something cannot wait to be filled in.</summary>
    private void Now(string text, string path)
    {
        if (Missing().IsMatch(text)) _findings.Wrong(path, "This cannot be filled in later. Write it now, or leave the whole block out.");
    }

    /// <summary>For the metadata, which nobody fills in.</summary>
    private static string Bare(string text, string instead) => Missing().Replace(text, instead).Trim();

    /// <summary>Boxes to tick, which models put into contracts and forms. Few typefaces have them, so they are drawn when this one has not.</summary>
    private IReadOnlyList<Inline> Boxed(IReadOnlyList<Inline> said)
    {
        const string Boxes = "☐☑☒";
        if (!said.Any(one => one is Text text && text.Value.AsSpan().ContainsAny(Boxes))) return said;
        _boxes ??= [.. Boxes.Select(box => look.Fallback.Prepend(look.Font).Any(family => Has(family, box)) ? null : Box(box))];
        var words = new List<Inline>();
        foreach (var one in said)
        {
            if (one is not Text { Style.Font: null } and not Text { Style: null })
            {
                words.Add(one);
                continue;
            }
            var text = (Text)one;
            var from = 0;
            for (var i = 0; i < text.Value.Length; i++)
            {
                if (Boxes.IndexOf(text.Value[i], StringComparison.Ordinal) is var which && (which < 0 || _boxes[which] is null)) continue;
                if (i > from) words.Add(text with { Value = text.Value[from..i] });
                words.Add(_boxes[which]!);
                from = i + 1;
            }
            if (from < text.Value.Length) words.Add(from == 0 ? text : text with { Value = text.Value[from..] });
        }
        return words;

        static bool Has(FontFamily family, char box)
        {
            try
            {
                return family.Regular.Has(new(box));
            }
            catch (DamagedFontException)
            {
                return false;
            }
        }

        static InlineDrawing Box(char box)
        {
            var pen = new Line(0.8, Colour.Black);
            Shape square = new Shape.Rectangle(0.9, 0.4, 7.2, 7.2) { Stroke = pen };
            Shape[] inside = box switch
            {
                '☑' => [new Shape.Polyline(new(2.6, 4.2), new(4.1, 5.8), new(6.6, 2.2)) { Stroke = pen with { Width = 1 } }],
                '☒' => [new Shape.Line(2.6, 2.1, 6.4, 5.9) { Stroke = pen }, new Shape.Line(6.4, 2.1, 2.6, 5.9) { Stroke = pen }],
                _ => [],
            };
            return new(new Drawing(9, 8, [square, .. inside]) { Description = box.ToString() }, 0.6) { TextSize = 10 };
        }
    }

    /// <summary>
    /// Models put a space or a new line before <c>[^1]</c>, and then the raised number stands alone at the beginning of a line. It belongs to the word before it. Numbers of two notes that
    /// follow each other would look like one.
    /// </summary>
    private static IReadOnlyList<Inline> Referred(IReadOnlyList<Inline> said)
    {
        if (!said.Any(Refers)) return said;
        var words = new List<Inline>(said.Count);
        foreach (var one in said)
        {
            if (Refers(one))
            {
                while (words.Count > 0 && words[^1] is Text before && before.Style?.Font is null && before.Value.AsSpan().TrimEnd().Length is var length && length < before.Value.Length)
                {
                    words.RemoveAt(words.Count - 1);
                    if (length == 0 && words.Count == 0) break;
                    if (one is not Footnote) // a number in brackets is as high as the words, so a space stays, but no line ends there
                    {
                        words.Add(before with { Value = before.Value[..length] + "\u00A0" });
                        break;
                    }
                    if (length > 0) words.Add(before with { Value = before.Value[..length] });
                }
                if (one is Footnote && words.Count > 0 && words[^1] is Footnote) words.Add(new Text(",\u202F", TextStyle.Superscript));
            }
            words.Add(one);
        }
        return words;

        static bool Refers(Inline one) => one is Footnote || one is Link link && link.Target.StartsWith("#source-", StringComparison.Ordinal);
    }

    /// <summary>Code as it is, in the frame that Druk.Markdown gives it.</summary>
    private Frame? Verbatim(Fields? fields, string where)
    {
        if (fields is null) return null;
        _places.Add(where, fields.Path + ".text");
        var text = fields.Needed("text").ReplaceLineEndings("\n").Trim('\n');
        var fence = new string('`', Math.Max(3, Values.Longest(text, '`') + 1));
        return Markdown.Read($"{fence}\n{text}\n{fence}", _words! with { Code = look.Code with { Size = look.Code.Size ?? _size * 0.88 } }) is [Frame frame] ? frame : null;
    }

    /// <summary>What a model writes when it forgets that there are blocks for it: a heading, two points of a list one after another, a table, a fence.</summary>
    [GeneratedRegex(@"^[ ]{0,3}(?:(#{1,6}[ ])|((?:[-*+]|[0-9]{1,3}[.)])[ ][^\n]*\n[ ]*(?:[-*+]|[0-9]{1,3}[.)])[ ])|(\|[^\n]*\|[ ]*\n[ ]*\|[ ]*:?-)|```)", RegexOptions.Multiline)]
    private static partial Regex Beginning();

    private const string ListInside = "There is a list in the text. Make it a block of the type list.";

    /// <summary>Two points with an empty line between them. Numbers may stand before the paragraphs of a contract, so they do not count.</summary>
    [GeneratedRegex(@"^[ ]{0,3}[-*+][ ][^\n]*\n[ \t]*\n\s*[-*+][ ]", RegexOptions.Multiline)]
    private static partial Regex Points();

    /// <summary>The title, with what belongs to it.</summary>
    private void Begin(string title, Fields fields)
    {
        var (subtitle, author, date) = (fields.Line("subtitle"), fields.Line("author"), fields.Line("date"));
        var day = date.Length == 0 ? "" : Missing().IsMatch(date) ? date : Values.Date(date, _language);
        if (day is null) _findings.Wrong("$.date", $"'{Fields.Cut(date)}' is not a date. Write it as YYYY-MM-DD, or leave it empty.");
        var blocks = new List<Block> { new Heading(1, Line(title, "$.title")) };
        var before = look.Logo is null ? "Body[0]" : "Body[0].Items[0]";
        _places.Add(before, "$.title");
        if (subtitle.Length > 0)
        {
            _places.Add($"{before}.Blocks[{blocks.Count}]", "$.subtitle");
            blocks.Add(new Paragraph(Line(subtitle, "$.subtitle")) { Style = new() { Size = _size * 1.25, Colour = Colour.Grey(80) } });
        }
        if (author.Length > 0 || day is { Length: > 0 })
        {
            _places.Add($"{before}.Blocks[{blocks.Count}]", author.Length > 0 ? "$.author" : "$.date");
            blocks.Add(new Paragraph(author.Length == 0 ? Line(day!, "$.date") : day is not { Length: > 0 } ? Line(author, "$.author")
                : Missing().IsMatch(day) ? [.. Line(author + "  ·  ", "$.author"), .. Line(day, "$.date")] : Line($"{author}  ·  {day}", "$.author")) { Style = Small });
        }
        if (look.ShowOrigin && look.Origin != DocumentOrigin.Unspecified) blocks.Add(AINotice.For(look.Origin, _language, look.AISystem) with { SpaceBefore = 4 });
        var all = new Column([.. blocks]) { Gap = _size * 0.35 };
        _body.Add(look.Logo is { } logo ? new Row(new RowItem(all, Width.Share()), new RowItem(logo, Width.Auto)) { Gap = 20, SpaceAfter = _size * 0.6 } : all with { SpaceAfter = _size * 0.6 });
    }

    private void Add(JsonElement element, string path)
    {
        if (Property(element, "type") is not { ValueKind: JsonValueKind.String } type)
        {
            _findings.Wrong(path, $"A block is an object with a type, which is one of: {string.Join(", ", Kinds)}.");
            return;
        }
        var kind = Fields.Said(type, path + ".type", _findings).Trim().ToLowerInvariant();
        Fields? Own(params ReadOnlySpan<string> known) => Fields.Of(element, path, _findings, ["type", .. known]);
        var wrong = _findings.Problems.Count;
        var where = string.Create(CultureInfo.InvariantCulture, $"Body[{_body.Count}]");
        _places.Add(where, path);
        Block? block = kind switch
        {
            "heading" => Heading(look.Clauses is null ? Own("level", "text") : Own("id", "level", "unnumbered", "text"), where),
            "paragraph" => Paragraph(Own("text"), where),
            "list" => List(Own("style", "items"), where),
            "clauses" when look.Clauses is not null => Clauses(Own("items"), where),
            "table" => Table(Own("title", "columns", "rows", "total_label"), where),
            "facts" => Facts(Own("items"), where),
            "callout" => Callout(Own("tone", "title", "text"), where),
            "quote" => Quote(Own("text", "by"), where),
            "code" => Verbatim(Own("text"), where),
            "chart" => Chart(Own("kind", "title", "description", "unit", "names", "series"), where),
            "qr" => Qr(Own("content", "text"), where),
            "signatures" => Signatures(Own("people"), where),
            "page_break" => Own() is null ? null : new PageBreak(),
            "sources" => _isGiven ? Later(Own("title", "items"), path) : Sources(Own("title", "items"), where),
            _ => null,
        };
        if (block is PageBreak && (_body.Count == 1 || _body[^1] is PageBreak)) return; // the page would have only the title on it, or nothing
        if (block is not null) _body.Add(block is Druk.Table or Frame or FirstThatFits || kind is "table" or "chart" ? block with { SpaceAfter = _size * 0.3 } : block);
        else if (Array.IndexOf(Kinds, kind) >= 0)
        {
            // Most often it has been told already, and for some blocks before anything was printed: twice the same id of a source is found first of all.
            if (_findings.Problems.Count == wrong && !_findings.Problems.Exists(problem => problem.Path.StartsWith(path + ".", StringComparison.Ordinal))) _findings.Wrong(path, "Nothing of the block can be printed. Mend it, or leave it out.");
        }
        else if (_findings.Problems.Count == wrong) _findings.Wrong(path + ".type", $"There is no block of the type '{Fields.Cut(kind)}'. It is one of: {string.Join(", ", Kinds)}.");
    }

    private Heading? Heading(Fields? fields, string where)
    {
        if (fields is null) return null;
        var heading = Section(fields, new(fields.Whole("level", 1, 1, 5) + 1)); // the title is the first level
        _places.Add(where, fields.Path + ".text");
        return heading with { Content = Words(fields.Needed("text"), fields.Path + ".text") };
    }

    private Block? Paragraph(Fields? fields, string where)
    {
        if (fields is null) return null;
        _places.Add(where, fields.Path + ".text");
        return Paragraphs(fields.Needed("text"), fields.Path + ".text");
    }

    /// <summary>A text whose empty lines divide it into paragraphs.</summary>
    private Block Paragraphs(string text, string path)
    {
        text = text.ReplaceLineEndings("\n").Trim();
        _telling.Add(path);
        if (Points().IsMatch(text))
        {
            _findings.Wrong(path, ListInside);
            return new Paragraph();
        }
        var parts = EmptyLine().Split(text);
        if (parts.Length == 1) return new Paragraph(Words(parts[0], path));
        return new Column([.. parts.Select(part => (Block)new Paragraph(Words(part, path)))]) { Gap = _size * 0.75 };
    }

    [GeneratedRegex(@"\n[ \t]*\n\s*")]
    private static partial Regex EmptyLine();

    private Block? List(Fields? fields, string where)
    {
        if (fields is null) return null;
        var style = fields.Choice("style", "bullets", "bullets", "numbers", "letters");
        var items = new List<(int Level, Block Block, string Path)>();
        foreach (var (item, path) in fields.Some("items"))
        {
            if (_findings.Full) return null;
            if (item.ValueKind == JsonValueKind.String)
            {
                items.Add((1, Paragraphs(Fields.Said(item, path, _findings), path), path));
                continue;
            }
            if (Fields.Of(item, path, _findings, ["text", "level"]) is not { } one) continue;
            var level = one.Whole("level", 1, 1, 6);
            if (items.Count == 0 ? level > 1 : level > items[^1].Level + 1) _findings.Wrong(path + ".level", items.Count == 0 ? "The first point of a list has the level 1." : $"A point of level {level} has to stand under one of level {level - 1}.");
            items.Add((level, Paragraphs(one.Needed("text"), path + ".text"), path + ".text"));
        }
        // Numbers and letters take turns, so that nobody has to ask which 1. is meant.
        return items.Count == 0 ? null : Nested(items, where, level => style == "bullets" ? level % 2 == 1 ? Dot : Dash : style == "numbers" == (level % 2 == 1) ? Druk.List.Numbers : Druk.List.Letters);
    }

    /// <summary>Makes a list with lists in it of items that say how deep they are.</summary>
    private List Nested(List<(int Level, Block Block, string Path)> items, string where, Func<int, Func<int, string>> marker)
    {
        var at = 0;
        return Level(1, where);

        List Level(int level, string place)
        {
            var points = new List<Block>();
            while (at < items.Count && items[at].Level >= level)
            {
                var (_, block, path) = items[at++];
                var here = string.Create(CultureInfo.InvariantCulture, $"{place}.Items[{points.Count}]");
                _places.Add(here, path);
                if (at >= items.Count || items[at].Level <= level)
                {
                    points.Add(block);
                    continue;
                }
                points.Add(new Column(block, Level(level + 1, here + ".Blocks[1]")) { Gap = 3 });
            }
            return new List([.. points]) { Marker = marker(level), Indent = _size * 1.5, Gap = _size * 0.35 };
        }
    }

    private static readonly Func<int, string> Dot = _ => "•", Dash = _ => "–";

    private sealed record Kept(string Path, string Header, string Kind, string Unit, Align Align, bool Sum, bool Apart = false);

    private Block? Table(Fields? fields, string where)
    {
        if (fields is null) return null;
        var title = fields.Text("title");
        var columns = new List<Kept>();
        foreach (var (column, path) in fields.Some("columns"))
        {
            if (columns.Count == MostColumns)
            {
                _findings.Wrong(path, $"A table has at most {MostColumns} columns, and few pages have room for more than ten.");
                return null;
            }
            if (column.ValueKind == JsonValueKind.String)
            {
                columns.Add(new(path, Fields.Said(column, path, _findings), "text", "", Align.Left, false));
                continue;
            }
            if (Fields.Of(column, path, _findings, ["header", "type", "unit", "align", "sum"]) is not { } one) return null;
            var kind = one.Choice("type", "text", "text", "number", "amount", "date");
            var align = one.Choice("align", "auto", "auto", "left", "center", "centre", "right") switch { "left" => Align.Left, "center" or "centre" => Align.Centre, "right" => Align.Right, _ => kind is "number" or "amount" ? Align.Right : Align.Left };
            columns.Add(new(path + ".header", one.Line("header"), kind, one.Line("unit"), align, one.Is("sum")));
            Now(columns[^1].Unit, path + ".unit");
            if (columns[^1].Sum && kind is "text" or "date") _findings.Wrong(path + ".sum", $"A column of the type {kind} cannot be summed. Make it a number or an amount, or set sum to false.");
        }
        if (columns.Count == 0) return null;

        var (rows, sums) = (new List<TableRow>(), new decimal[columns.Count]);
        var written = new List<(Cell[] Cells, decimal?[] Numbers)>();
        var last = Array.Empty<decimal?>();
        string lastWords = "", lastPath = "";
        foreach (var (row, path) in fields.List("rows"))
        {
            if (_findings.Full) return null;
            if (row.ValueKind != JsonValueKind.Array)
            {
                _findings.Wrong(path, $"A row is a list of cells, and there is {Fields.Kind(row)}.");
                continue;
            }
            if (row.GetArrayLength() != columns.Count)
            {
                _findings.Wrong(path, $"The row has {row.GetArrayLength()} cells, and the table has {columns.Count} columns. Give every column one cell, and an empty string where there is nothing.");
                continue;
            }
            if ((_cells += columns.Count) > MostCells)
            {
                _findings.Wrong(path, $"The tables have more than {MostCells} cells together. Write a shorter document.");
                return null;
            }
            var (cells, numbers) = (new Cell[columns.Count], new decimal?[columns.Count]);
            var at = 0;
            foreach (var cell in row.EnumerateArray())
            {
                var place = string.Create(CultureInfo.InvariantCulture, $"{path}[{at}]");
                var text = Fields.Said(cell, place, _findings);
                if (at == 0) lastWords = text;
                cells[at] = Cell(text, columns[at], place, out numbers[at]);
                if (numbers[at] is { } number && columns[at].Sum) Sum(ref sums[at], number, place);
                if (columns[at].Sum && Missing().IsMatch(text)) _findings.Wrong(place, "A number that is missing cannot be added up. Set sum to false for this column, or leave the cell empty.");
                at++;
            }
            written.Add((cells, numbers));
            (last, lastPath) = (numbers, path);
        }
        for (var i = 0; i < columns.Count; i++)
        {
            // When one number of a column has its thousands apart, they all have.
            if (columns[i].Sum || written.Exists(row => row.Numbers[i] is { } number && Math.Abs(number) >= 10_000)) columns[i] = columns[i] with { Apart = true };
            foreach (var (cells, numbers) in written) if (numbers[i] is { } number) cells[i] = Write(number, columns[i]);
        }
        foreach (var (cells, _) in written) rows.Add(new(cells));
        if (rows.Count == 0) _findings.Wrong(fields.Path + ".rows", "The table has no rows. Add some, or leave the table out.");

        var label = fields.Text("total_label");
        TableRow? total = null; // with words that go over several columns
        var (words, after) = (0, 0); // where they stand
        if (columns.Exists(column => column.Sum))
        {
            // Models like to add the sums themselves as well, and then they would be there twice, the second time doubled.
            if ((rows.Count > 1 && Total().IsMatch(lastWords) || rows.Count > 2 && lastWords.Trim().Equals(label.Trim(), StringComparison.OrdinalIgnoreCase)) && columns.Index().All(one => !one.Item.Sum || last[one.Index] is { } said && sums[one.Index] == 2 * said))
                _findings.Wrong(lastPath, "The last row is the sum of the others. Leave it out: the program adds a row with the sums itself.");
            words = columns.FindIndex(column => !column.Sum);
            if (words < 0 && label.Trim().Length > 0) _findings.Notice(fields.Path + ".total_label", "Every column has a sum, so there is no place for these words, and they are left out.");
            // The words go on to the next sum, so that a narrow column of numbers in front of the names stays narrow.
            after = words < 0 ? 0 : columns.FindIndex(words, column => column.Sum) is >= 0 and var next ? next : columns.Count;
            var said = words >= 0 && label.Trim().Length > 0 ? new Cell(new Paragraph(Words(label, fields.Path + ".total_label"))) { Align = Align.Left } : null;
            var cells = new Cell[columns.Count];
            for (var i = 0; i < cells.Length; i++) cells[i] = columns[i].Sum ? Write(sums[i], columns[i]) : i == words && said is not null ? said : new Cell(null);
            rows.Add(Sums(cells));
            if (said is not null && after - words > 1) total = Sums([.. cells[..words], said with { Columns = after - words }, .. cells[after..]]);

            TableRow Sums(Cell[] inside) => new(inside) { Style = TextStyle.Strong, LineAbove = new(0.8, look.Accent), KeepWithPrevious = true };
        }
        else if (label.Trim().Length > 0) _findings.Wrong(fields.Path + ".total_label", "There are words for a row of sums, and no column has sum set to true. Set it where the numbers are to be added up, or leave the words empty.");

        var headers = columns.Select(column => new Cell(new Paragraph([.. Words(column.Header, column.Path), .. Unit(column)]))).ToArray();
        for (var i = 0; i < columns.Count; i++) if (columns[i].Kind == "text" && rows.TrueForAll(row => row.Cells[i].Content is null)) columns[i] = columns[i] with { Align = Align.Left }; // to be filled in by hand
        const double Side = 5;
        // A table that fits on a page is not divided, and of a longer one more than a row stands below its header.
        var small = rows.Count <= MostTogether;
        if (!small) for (var i = 0; i < 2; i++) rows[i] = rows[i] with { KeepWithNext = true };
        var mark = Values.Mark(_language);
        Block table(double size)
        {
            var printed = rows;
            Width[]? widths = null;
            if (total is not null)
            {
                // Only where one of the columns below the words can take what they need. Among columns as narrow as their contents they would push the others together.
                widths = Divided(columns, headers, [.. rows[..^1], new([.. rows[^1].Cells.Select((cell, i) => i == words ? new Cell(null) : cell)]) { Style = TextStyle.Strong }], size, Side);
                if (widths[words..after].Any(width => width.Kind == WidthKind.Share)) printed = [.. rows[..^1], total with { KeepWithNext = rows[^1].KeepWithNext }];
                else widths = null;
            }
            widths ??= Divided(columns, headers, rows, size, Side);
            return new Table([.. columns.Select((column, i) => new TableColumn(widths[i], column.Align) { LineUpAt = column.Kind is "number" or "amount" && column.Align == Align.Right ? mark : null, NamesRows = i == 0 && column.Kind == "text" && columns.Count > 1 })])
            {
                Header = [new(headers)],
                Rows = printed,
                Style = new() { Size = size },
                Padding = new(Side, 3.5),
                HeaderBackground = Pale,
                HeaderLine = new(0.8, look.Accent),
                RowLine = new(0.4, Colour.Grey(215)),
                BottomLine = new(0.8, look.Accent),
                KeepTogether = small,
            };
        }

        var usual = _size * 0.93;
        var inside = where;
        Block block = columns.Count < 5 ? table(usual) : new FirstThatFits(table(usual), table(usual * 0.88), table(usual * 0.76), table(usual * 0.66));
        if (title.Trim().Length > 0)
        {
            _places.Add(where + ".Blocks[0]", fields.Path + ".title");
            block = Titled(Words(title, fields.Path + ".title"), block) with { KeepTogether = small };
            inside += ".Blocks[1]";
        }
        if (columns.Count >= 5) inside += ".Variants[?]";
        _places.Add(inside + ".Header[?].Cells[*]", fields.Path + ".columns[*].header");
        _places.Add(inside + ".Rows[*]", fields.Path + ".rows[*]");
        _places.Add(inside + ".Rows[*].Cells[*]", fields.Path + ".rows[*][*]");
        _places.Add(string.Create(CultureInfo.InvariantCulture, $"{inside}.Rows[{fields.List("rows").Count()}].Cells[?]"), fields.Path + ".total_label");
        return block;
    }

    /// <summary>
    /// The widths of the columns. Numbers, dates and short words are as wide as they are. Longer texts divide the rest by how much they say, so that none is several times as high as the one
    /// beside it, but none gets less than its longest word needs. Columns without a word are to be filled in by hand, and get as much as an average one.
    /// </summary>
    private Width[] Divided(List<Kept> columns, Cell[] headers, List<TableRow> rows, double size, double side)
    {
        const int Read = 200; // rows; the rest will be much the same
        const double Least = 60; // points to write something into
        var count = columns.Count;
        var (whole, word, usual) = (new double[count], new double[count], new double[count]);
        for (var i = 0; i < count; i++)
        {
            Take(headers[i], i, bold: true);
            var (sum, some) = (0.0, 0);
            foreach (var row in rows.Take(Read))
            {
                var width = Take(row.Cells[i], i, bold: false);
                if (width <= 0) continue;
                sum += width * width;
                some++;
            }
            usual[i] = some == 0 ? 0 : Math.Sqrt(sum / some); // long ones count for more, because they make the rows high
        }
        var page = look.Page ?? new();
        var room = Math.Max(50, page.Width - page.Margins.Left - page.Margins.Right);
        var texts = Enumerable.Range(0, count).Where(i => columns[i].Kind == "text").ToArray();
        var empty = Enumerable.Range(0, count).Where(i => usual[i] == 0 && rows.TrueForAll(row => row.Cells[i].Content is null)).ToArray();
        var widths = new Width[count];
        Array.Fill(widths, Width.Auto);
        foreach (var i in empty) widths[i] = Width.Share().AtLeast(Math.Min(Least, room / count));
        var rest = room - Enumerable.Range(0, count).Except(texts).Sum(i => whole[i]);
        rest = Math.Max(rest, room * 0.3); // the names of columns with numbers may be broken
        if (whole.Sum() <= room)
        {
            // Everything stands in one line, and the widest text takes what is left over, so that the table is as wide as the page.
            if (empty.Length == 0 && texts.Length > 0) widths[texts.MaxBy(i => whole[i])] = Width.Share();
            return widths;
        }
        var longer = texts.Except(empty).Where(i => whole[i] > rest * 0.2).ToList();
        if (longer.Count == 0 && empty.Length == 0 && texts.Length > 0) longer.Add(texts.MaxBy(i => whole[i]));
        if (longer.Count == 0) return widths;
        var (parts, floors) = (new double[count], new double[count]);
        var most = longer.Max(i => usual[i]);
        foreach (var i in longer) (parts[i], floors[i]) = (most > 0 ? Math.Max(usual[i] / most, 0.2) : 1, word[i]);
        var average = longer.Average(i => parts[i]);
        foreach (var i in empty) (parts[i], floors[i]) = (average, Math.Max(Least, word[i]));
        var free = rest - texts.Where(i => parts[i] == 0).Sum(i => whole[i]);
        // Words that do not fit all together are divided, or the table is made smaller.
        var scale = columns.Count < 5 ? Math.Min(1, Math.Max(20, free) / Math.Max(1, floors.Sum())) : 1;
        for (var i = 0; i < count; i++) if (parts[i] > 0) widths[i] = Width.Share(parts[i]).AtLeast(scale < 1 ? Math.Floor(floors[i] * scale) : Math.Ceiling(floors[i]));
        return widths;

        double Take(Cell cell, int column, bool bold)
        {
            if (cell.Content is null) return 0;
            var text = Builder.Plain((cell.Content as Paragraph)?.Content ?? []);
            if (text.Length > 1000) text = text[..1000]; // it is far from one line anyway
            var width = Long(text, size, bold) + 2 * side;
            foreach (var part in text.Split(' ')) word[column] = Math.Max(word[column], Long(part, size, bold) + 2 * side);
            whole[column] = Math.Max(whole[column], width);
            return width;
        }
    }

    /// <summary>How long some words are in one line, near enough to divide a page by.</summary>
    private double Long(string text, double size, bool bold)
    {
        var font = (bold ? look.Font.Bold : null) ?? look.Font.Regular;
        try
        {
            long sum = 0;
            foreach (var rune in text.EnumerateRunes()) sum += font.Glyph(rune.Value) is not 0 and var glyph ? font.Advance(glyph) : font.UnitsPerEm;
            return sum * size / font.UnitsPerEm;
        }
        catch (DamagedFontException) // it is refused when the document is printed
        {
            return text.Length * size / 2;
        }
    }

    /// <summary>What the last row begins with when it has the sums.</summary>
    [GeneratedRegex(@"^\W*(grand total|total|sum|razem|suma|łącznie|ogółem|summe|gesamt|insgesamt|totale?|celkem|spolu)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Total();

    private void Sum(ref decimal sum, decimal number, string path)
    {
        try
        {
            var next = sum + number;
            if (next - sum != number) throw new OverflowException(); // the last places would be lost
            sum = next;
        }
        catch (OverflowException)
        {
            _findings.Wrong(path, "The numbers of this column are too large to add up.");
        }
    }

    /// <summary>Whether a unit stands in some words by itself, and not as a letter of another word.</summary>
    private static bool Says(string words, string unit)
    {
        for (var at = 0; (at = words.IndexOf(unit, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
            if ((at == 0 || !char.IsLetterOrDigit(words[at - 1]) || !char.IsLetterOrDigit(unit[0])) && (at + unit.Length == words.Length || !char.IsLetterOrDigit(words[at + unit.Length]) || !char.IsLetterOrDigit(unit[^1]))) return true;
        return false;
    }

    private static List<Inline> Unit(Kept column)
    {
        var there = column.Unit.Length == 0 || column.Unit is "%" or "‰" && column.Kind is "number" or "amount" || Says(column.Header, column.Unit);
        return there ? [] : [new Text($" ({column.Unit})", new() { Bold = false })];
    }

    private Cell Cell(string text, Kept column, string path, out decimal? number)
    {
        number = null;
        if (string.IsNullOrWhiteSpace(text)) return new((Block?)null);
        if (column.Kind == "text") return new(new Paragraph(Words(text, path)));
        // Words such as n/a or a dash say no number, and are printed as they are.
        if (!text.AsSpan().ContainsAnyInRange('0', '9') || Missing().Match(text) is { Success: true } blank && blank.Length == text.Trim().Length) return new(new Paragraph(Words(text, path)));
        if (column.Kind == "date")
        {
            if (Values.Date(text, _language) is { } day) return day;
            _findings.Wrong(path, $"'{Fields.Cut(text)}' is not a date. Write it as YYYY-MM-DD, or make the type of the column text.");
            return "";
        }
        number = Values.Number(text, column.Unit);
        if (number is not null) return ""; // it is written when all of them are known
        _findings.Wrong(path, $"'{Fields.Cut(text)}' is not a number that can be read in only one way. Write it with digits and a decimal point only, such as 1234.50, and put the unit into the unit of the column. For anything else make the type of the column text.");
        return "";
    }

    /// <summary>A number as it stands in its column. Four digits that nobody adds up and that have no unit may be a year, so they stay together.</summary>
    private string Write(decimal value, Kept column) => Values.Write(value, _language, column.Kind == "amount" ? 2 : 0, column.Kind == "amount" || column.Apart || column.Unit.Length > 0 ? 4 : 5) + (column.Unit is "%" or "‰" ? Values.Before(column.Unit, _language) : "");

    private Column Titled(IReadOnlyList<Inline> title, Block block) => new(new Paragraph(title) { Style = TextStyle.Strong, KeepWithNext = true }, block) { Gap = _size * 0.4 };

    private Table? Facts(Fields? fields, string where)
    {
        if (fields is null) return null;
        var rows = new List<TableRow>();
        foreach (var (item, path) in fields.Some("items"))
        {
            if (_findings.Full) return null;
            if (Fields.Of(item, path, _findings, ["name", "text"]) is not { } one) continue;
            rows.Add(new(new Cell(new Paragraph(Words(one.Text("name").TrimEnd().TrimEnd(':'), path + ".name"))) { Style = new() { Colour = Colour.Grey(95) } }, new Cell(Paragraphs(one.Text("text"), path + ".text"))));
        }
        _places.Add(where + ".Rows[*].Cells[0]", fields.Path + ".items[*].name");
        _places.Add(where + ".Rows[*].Cells[1]", fields.Path + ".items[*].text");
        return rows.Count == 0 ? null : new Table(new TableColumn(Width.Auto) { NamesRows = true }, new(Width.Share())) { Rows = rows, Padding = new(0, 2.5, 14, 2.5) };
    }

    private Frame? Callout(Fields? fields, string where)
    {
        if (fields is null) return null;
        var (bar, ink, back) = fields.Choice("tone", "note", "note", "success", "warning", "critical") switch
        {
            "success" => (Colour.Hex("#2E8B57"), Colour.Hex("#1F6B41"), Colour.Hex("#EEF7F1")),
            "warning" => (Colour.Hex("#E0A100"), Colour.Hex("#7A5200"), Colour.Hex("#FDF6E7")),
            "critical" => (Colour.Hex("#C0392B"), Colour.Hex("#A32A1D"), Colour.Hex("#FCEFED")),
            _ => (look.Accent, look.Accent, Pale),
        };
        var title = fields.Text("title");
        var blocks = new List<Block>();
        if (title.Trim().Length > 0)
        {
            _places.Add(where + ".Blocks[0]", fields.Path + ".title");
            blocks.Add(new Paragraph(Words(title, fields.Path + ".title")) { Style = new() { Bold = true, Colour = ink }, KeepWithNext = true });
        }
        _places.Add(string.Create(CultureInfo.InvariantCulture, $"{where}.Blocks[{blocks.Count}]"), fields.Path + ".text");
        blocks.Add(Paragraphs(fields.Needed("text"), fields.Path + ".text"));
        return new(new Column([.. blocks]) { Gap = _size * 0.25 }) { LeftBar = new(3, bar), Background = back, Padding = new(12, 8, 12, 9) };
    }

    private Frame? Quote(Fields? fields, string where)
    {
        if (fields is null) return null;
        var by = fields.Text("by");
        var blocks = new List<Block> { Paragraphs(fields.Needed("text"), fields.Path + ".text") };
        _places.Add(where + ".Blocks[0]", fields.Path + ".text");
        if (by.Trim().Length > 0)
        {
            _places.Add(where + ".Blocks[1]", fields.Path + ".by");
            blocks.Add(new Paragraph(["— ", .. Words(by, fields.Path + ".by")]) { Style = Small });
        }
        return new(new Column([.. blocks]) { Gap = _size * 0.35 }) { LeftBar = new(2, Colour.Grey(195)), Padding = new(12, 2, 12, 2), Style = new() { Colour = Colour.Grey(60) } };
    }

    private Block? Chart(Fields? fields, string where)
    {
        if (fields is null) return null;
        var kind = fields.Choice("kind", "bars", "bars", "stacked_bars", "horizontal_bars", "line", "area", "shares");
        var (title, unit, description) = (fields.Text("title"), fields.Line("unit"), fields.Line("description"));
        var names = fields.Some("names").Select(one => Fields.Said(one.Value, one.Path, _findings).Trim()).ToArray();
        foreach (var name in names) Now(name, fields.Path + ".names");
        Now(unit, fields.Path + ".unit");
        Now(description, fields.Path + ".description");
        var series = new List<(string Name, double[] Values)>();
        foreach (var (one, path) in fields.Some("series"))
        {
            if (_findings.Full) return null;
            if (series.Count == 8)
            {
                _findings.Wrong(fields.Path + ".series", "A chart shows at most eight series, because nobody could tell more colours apart. Join the smallest ones, or use a table.");
                return null;
            }
            if (Fields.Of(one, path, _findings, ["name", "values"]) is not { } own) continue;
            var values = own.List("values").Select(value => Known(value.Value, value.Path, unit)).ToArray();
            if (values.Length != names.Length) _findings.Wrong(path + ".values", $"There are {values.Length} values and {names.Length} names. Give one value for every name, and null for one that is not known.");
            series.Add((own.Line("name"), values));
            Now(series[^1].Name, path + ".name");
        }
        // One series of bars or parts has its name nowhere in the chart.
        var titlePath = fields.Path + ".title";
        if (title.Trim().Length == 0 && series.Count == 1) (title, titlePath) = (series[0].Name, fields.Path + ".series[0].name");
        if (names.Length > 1000)
        {
            _findings.Wrong(fields.Path + ".names", "A chart shows at most 1000 names.");
            return null;
        }
        if (kind == "shares" && series.Count > 1) _findings.Wrong(fields.Path + ".series", "A chart of shares divides one whole, so it takes one series.");
        if (series.Count == 0 || names.Length == 0 || series.Exists(one => one.Values.Length != names.Length) || kind == "shares" && series.Count > 1) return null;
        if (series.TrueForAll(one => Array.TrueForAll(one.Values, value => double.IsNaN(value) || kind == "shares" && value == 0)))
        {
            _findings.Wrong(fields.Path + ".series", kind == "shares" ? "There is nothing to share out: no value is above zero. Leave the chart out." : "The chart has no number at all. Leave it out.");
            return null;
        }

        var colours = new Druk.Charts.Look { Small = new() { Size = _size * 0.78, Colour = Colour.Grey(95) }, Value = new() { Size = _size * 0.8, Bold = true } };
        colours = colours with { Colours = [look.Accent, .. colours.Colours.Where(colour => Far(colour, look.Accent)).Take(7)] };
        var grouped = series.Exists(one => Array.Exists(one.Values, value => Math.Abs(value) >= 9999.995)) ? 4 : 5;
        string format(double value) => Values.Write(value, _language, grouped) + Values.Before(unit, _language);
        // The numbers of the parts stand one below another, so all have as many decimal places as the longest of them.
        string share(double value) => Values.Write(value, _language, grouped, series[0].Values.Max(one => Values.Write(double.IsNaN(one) ? 0 : one, "en") is var text && text.IndexOf('.') is >= 0 and var point ? text.Length - point - 1 : 0)) + Values.Before(unit, _language);
        var heard = description.Length > 0 ? description : title.Trim().Length > 0 ? Builder.Plain(Markdown.ReadInline(title)) : string.Join(", ", series.Select(one => one.Name).Where(name => name.Length > 0).DefaultIfEmpty(kind));
        Block block;
        if (kind == "shares")
        {
            for (var i = 0; i < names.Length; i++)
                if (!(series[0].Values[i] >= 0)) _findings.Wrong(string.Create(CultureInfo.InvariantCulture, $"{fields.Path}.series[0].values[{i}]"), "A share of a whole is a number that is not below zero.");
            if (names.Length > 8) _findings.Wrong(fields.Path + ".names", "A chart of shares shows at most eight parts, because nobody could tell more colours apart. Join the smallest ones.");
            block = new Shares([.. names.Select((name, i) => new Part(name, series[0].Values[i]))]) { Look = colours, Format = share, Description = heard, OnlyAmounts = unit == "%" };
        }
        else
        {
            block = Drawn(new Chart(names, [.. series.Select(one => (Series)(kind switch { "line" => new Trend(one.Name, one.Values), "area" => new Trend(one.Name, one.Values) { Filled = true }, _ => new Bars(one.Name, one.Values) }))])
            {
                Stacked = kind == "stacked_bars", Sideways = kind == "horizontal_bars", Look = colours, Format = format, Description = heard,
            }, fields.Path);
        }
        if (title.Trim().Length == 0 && unit.Length == 0) return block;
        _places.Add(where + ".Blocks[0]", titlePath);
        var words = Words(title, titlePath);
        return title.Trim().Length == 0 ? block : Titled(unit is "" or "%" || Says(title, unit) ? words : [.. words, new Text($" ({unit})", new() { Bold = false })], block);

        static bool Far(Colour one, Colour other) => Math.Abs(one.Red - other.Red) + Math.Abs(one.Green - other.Green) + Math.Abs(one.Blue - other.Blue) > 90;
    }

    /// <summary>
    /// The chart with as many values written on it as there is room for, and lying on its side when its names are too long to stand under bars. Each way is tried on the paper of the
    /// document. When none works, the model hears of it now.
    /// </summary>
    private Chart Drawn(Chart chart, string path)
    {
        const int Most = 300; // charts to try out; after so many the layout is asked only once, in the end
        if (++_charts > Most) return chart;
        PdfResult.Rejected? first = null;
        var few = !chart.Stacked && chart.Names.Count * chart.Series.Count <= 8;
        foreach (var way in (ReadOnlySpan<Chart>)[.. few ? (ReadOnlySpan<Chart>)[chart with { Labels = Labels.All }] : [], chart, chart with { Labels = Labels.None }, .. chart.Series[0] is Bars && !chart.Sideways ? (ReadOnlySpan<Chart>)[chart with { Sideways = true }] : []])
        {
            var tried = new Document { Font = look.Font, Fallback = look.Fallback, Language = _language, Style = new() { Size = _size, LineHeight = 1.2 }, Page = (look.Page ?? new()) with { Header = null, Footer = null, Background = null }, Body = [way] }.ToPdf();
            if (tried is not PdfResult.Rejected { Reason: DocumentRejection.CannotDraw } refused) return way;
            first = way.Labels == Labels.Key ? refused : first ?? refused;
        }
        _findings.Wrong(path, Places.Say(first!));
        return chart;
    }

    /// <summary>A number of a chart, or none.</summary>
    private double Known(JsonElement value, string path, string unit)
    {
        if (value.ValueKind == JsonValueKind.Null) return double.NaN;
        const double Most = 1e15;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && Math.Abs(number) <= Most) return number;
        if (value.ValueKind == JsonValueKind.String && Fields.Said(value, path, _findings) is var text)
        {
            if (string.IsNullOrWhiteSpace(text)) return double.NaN;
            if (Values.Number(text, unit) is { } said && Math.Abs(said) <= (decimal)Most) return (double)said;
        }
        _findings.Wrong(path, "There has to be a number of at most fifteen digits, or null when it is not known.");
        return double.NaN;
    }

    private Block? Qr(Fields? fields, string where)
    {
        if (fields is null) return null;
        var (content, text) = (fields.Needed("content").Trim(), fields.Text("text"));
        Now(content, fields.Path + ".content");
        _places.Add(where, fields.Path + ".content");
        var plain = Builder.Plain(Markdown.ReadInline(text));
        var code = new QrCode(content) { Description = plain.Length > 0 ? $"{plain}: {content}" : content, Size = 80 };
        if (text.Trim().Length == 0) return code;
        _places.Add(where + ".Items[1]", fields.Path + ".text");
        return new Row(new RowItem(code, Width.Auto), new RowItem(new Paragraph(Words(text, fields.Path + ".text")), Width.Share())) { Gap = 10, Align = VerticalAlign.Middle };
    }

    private Column? Signatures(Fields? fields, string where)
    {
        if (fields is null) return null;
        const int Beside = 3;
        var people = new List<Block>();
        foreach (var (person, path) in fields.Some("people"))
        {
            if (_findings.Full) return null;
            if (people.Count == 60)
            {
                _findings.Wrong(path, "At most 60 people can sign.");
                return null;
            }
            if (Fields.Of(person, path, _findings, ["name", "role"]) is not { } one) continue;
            var (name, role) = (Words(Named("name"), path + ".name"), Words(Named("role"), path + ".role"));
            string Named(string field)
            {
                // A line is drawn anyway, and one made of characters below it would look like a second.
                var said = one.Text(field);
                if (said.AsSpan().ContainsAnyExcept("_.\u2026-\u2013\u2014 \u00A0") || said.Trim().Length < 3) return said;
                _findings.Notice($"{path}.{field}", "Druk draws the line to sign on, so this one is left out.");
                return "";
            }
            people.Add(new Column(new Spacer(_size * 2.9), new Rule(new(0.6, Colour.Grey(120))), new Paragraph(name), new Paragraph(role) { Style = Small }) { Gap = 3 });
            _places.Add(string.Create(CultureInfo.InvariantCulture, $"{where}.Blocks[{(people.Count - 1) / Beside}].Items[{(people.Count - 1) % Beside}]"), path);
        }
        if (people.Count == 0) return null;
        var across = Math.Min(Beside, Math.Max(2, people.Count));
        return new([.. people.Chunk(across).Select(some => (Block)new Row([.. some.Concat(Enumerable.Repeat<Block>(new Spacer(0), across - some.Length)).Select(one => new RowItem(one, Width.Share()))]) { Gap = 28 })]) { Gap = _size, KeepTogether = true, LinesBefore = _body.Count > 1 && _body[^1] is not PageBreak ? 2 : 0 };
    }

    /// <summary>Keeps the place for the list of given sources until it is known which of them the texts refer to.</summary>
    private Column? Later(Fields? fields, string path)
    {
        if (fields is null) return null;
        if (_listed is not null)
        {
            _findings.Wrong(path, "There is a list of sources already. One is enough: the program puts every source into it that a text refers to.");
            return null;
        }
        _listed = (_body.Count, fields);
        return new Column();
    }

    /// <summary>Writes the list of the given sources that texts refer to: where the model wants it, or at the end.</summary>
    private void List()
    {
        if (_listed is not var (at, fields))
        {
            if (_cited.Count == 0) return;
            var name = _language.Split('-')[0].ToLowerInvariant() switch
            {
                "en" or "fr" => "Sources", "pl" => "Źródła", "de" => "Quellen", "es" => "Fuentes", "it" => "Fonti", "pt" => "Fontes", "nl" => "Bronnen", "cs" => "Zdroje", "sk" => "Zdroje", "uk" => "Джерела", "lt" => "Šaltiniai",
                _ => null,
            };
            _body.Add(name is null ? All() : new Column(new Heading(2, name), All()) { Gap = _size * 0.5, SpaceBefore = _size });
            return;
        }
        if (_cited.Count == 0)
        {
            _findings.Wrong(fields.Path, "The list would be empty, because no text refers to a source. Write [^id] behind what a source says, or leave this block out.");
            return;
        }
        var title = fields.Text("title");
        _places.Add(string.Create(CultureInfo.InvariantCulture, $"Body[{at}].Blocks[0]"), fields.Path + ".title");
        _body[at] = title.Trim().Length == 0 ? All() : new Column(new Heading(2, Words(title, fields.Path + ".title")), All()) { Gap = _size * 0.5, SpaceBefore = _size };

        List All() => Listed([.. _cited.Select((source, i) => Entry(i + 1, [new Text(source.Title)], source.Details is { Length: > 0 } details ? [new Text(details)] : [], source.Address ?? ""))], 1);
    }

    private Paragraph Entry(int number, IReadOnlyList<Inline> title, IReadOnlyList<Inline> details, string address)
    {
        var words = new List<Inline>(title);
        if (details.Count > 0)
        {
            if (words.Count > 0) words.Add(". ");
            words.AddRange(details);
        }
        if (address.Length > 0)
        {
            if (words.Count > 0) words.Add("\n");
            words.Add(new Link(address) { Style = new() { Colour = look.Accent, Size = _size * 0.82 } });
        }
        return new Paragraph([.. words]) { Id = Name(number)[1..] };
    }

    private List Listed(Block[] items, int first) =>
        new(items) { Marker = number => string.Create(CultureInfo.InvariantCulture, $"[{number}]"), Start = first, Indent = _size * 2, Gap = _size * 0.45, Style = new() { Size = _size * 0.92 } };

    private Block? Sources(Fields? fields, string where)
    {
        if (fields is null) return null;
        var (title, items, first) = (fields.Text("title"), new List<Block>(), 0);
        foreach (var (item, path) in fields.Some("items"))
        {
            if (_findings.Full) return null;
            if (Fields.Of(item, path, _findings, ["id", "title", "url", "details"]) is not { } one || Id(one) is not { } id || !_sources.TryGetValue(id, out var number)) continue;
            if (items.Count == 0) first = number;
            var (name, address, details) = (one.Text("title"), one.Text("url").Trim(), one.Text("details"));
            if (address.Length > 0 && !(Link.IsAddress(address) && address.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
            {
                _findings.Wrong(path + ".url", $"'{Fields.Cut(address)}' is not an address on the web. It has to begin with https:// or http://, or be empty.");
                address = "";
            }
            if (name.Trim().Length == 0 && address.Length == 0) _findings.Wrong(path + ".title", "A source needs a title or an address.");
            _places.Add(string.Create(CultureInfo.InvariantCulture, $"{where}.Blocks[1].Items[{items.Count}]"), path);
            _places.Add(string.Create(CultureInfo.InvariantCulture, $"{where}.Items[{items.Count}]"), path);
            items.Add(Entry(number, Words(name, path + ".title"), details.Trim().Length > 0 ? Words(details, path + ".details") : [], address));
        }
        if (items.Count == 0) return null;
        var list = Listed([.. items], first);
        if (title.Trim().Length == 0) return list;
        _places.Add(where + ".Blocks[0]", fields.Path + ".title");
        return new Column(new Heading(2, Words(title, fields.Path + ".title")), list) { Gap = _size * 0.5, SpaceBefore = _size };
    }

    private Document Whole(string title, Fields fields)
    {
        var small = Small;
        var page = look.Page ?? new();
        return new()
        {
            Font = look.Font,
            Fallback = look.Fallback,
            Title = Bare(title, "…"),
            Subject = Bare(fields.Line("subtitle"), "…") is { Length: > 0 } subject ? subject : null,
            Author = fields.Line("author") is { Length: > 0 } author && !Missing().IsMatch(author) ? author : null,
            Language = _language,
            Origin = look.Origin,
            AISystem = look.AISystem,
            Style = new() { Size = _size, LineHeight = 1.2 },
            NoteStyle = new() { Size = _size * 0.8 },
            Headings =
            [
                new() { Size = _size * 2.1, Bold = true, Colour = look.Accent, LineHeight = 1.05 }, new() { Size = _size * 1.45, Bold = true, Colour = look.Accent }, new() { Size = _size * 1.2, Bold = true, Colour = look.Accent }, new() { Bold = true },
            ],
            HeadingSpaces = [new(0), new(_size), new(_size * 0.6), new(_size * 0.3)],
            HeadingNumbers = look.Clauses is { } clauses ? ["", clauses.Format] : [],
            Gap = _size * 0.75,
            Page = page.Footer is not null ? page : page with
            {
                Footer = new Row(new RowItem(new Paragraph(Line(title, "$.title")) { MaxLines = 1 }, Width.Share()), new RowItem(new Paragraph(new PageNumber(), " / ", new PageCount()) { Align = Align.Right }, Width.Points(70))) { Gap = 12 } is var row ? new Column(row) { Style = small } : null,
            },
            Body = _body,
        };
    }
}
