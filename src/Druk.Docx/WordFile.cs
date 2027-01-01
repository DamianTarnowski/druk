using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Druk.Docx;

namespace Druk;

/// <summary>
/// A Word file (.docx) that somebody else has made: what it says, paragraph by paragraph and with the numbers that Word writes before them, and a way to change its words so
/// that everybody sees what has changed. It never changes itself: <see cref="Revise"/> gives a new file, in which all that nobody touched is the same byte by byte. It may be used
/// from several threads at once.
/// </summary>
public sealed class WordFile
{
    private const int MostParagraphs = 1_000_000, LongestPart = 100_000_000, MostElements = 5_000_000, MostQuotes = 10_000_000;
    private const string Main = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";

    /// <summary>Where a paragraph stands.</summary>
    /// <param name="Part">The part of the file.</param>
    /// <param name="Element">The paragraph.</param>
    /// <param name="Open">For the fields that began before it, whether their result has begun.</param>
    /// <param name="Story">What it is a part of from its beginning to its end: the text, one note, or one header.</param>
    /// <param name="IsGone">Whether nothing is left of it, not even its end, when what is marked as deleted goes.</param>
    /// <param name="HasLink">Whether words in it lead out of the file.</param>
    /// <param name="Seat">Where its cell stands in the table.</param>
    /// <param name="IsCovered">Whether it stands in a cell that a merged one covers, so that Word never shows it.</param>
    /// <param name="Depth">In how many boxes it stands, one in the other.</param>
    internal sealed record Spot(OpenPart Part, XElement Element, IReadOnlyList<bool> Open, XElement Story, int Depth, bool IsGone, bool HasLink, Seat? Seat, bool IsCovered);

    /// <summary>Where a link leads: out of the file, to a place that somebody has named, or to one that has its name from Word, which gives it another whenever it likes.</summary>
    internal enum Goal
    {
        Outside,
        Place,
        Own,
    }

    /// <summary>A place in the width of a table: the left side of a cell.</summary>
    /// <param name="Columns">Where all cells of the table begin.</param>
    /// <param name="Left">How far it is from the left side of the table, in twentieths of a point.</param>
    /// <param name="Right">How far its other side is from there.</param>
    /// <param name="Grid">How many columns of the grid are before it.</param>
    internal sealed record Seat(Columns Columns, long Left, long Right, int Grid);

    /// <summary>Where the cells begin in the rows of a table that are not marked as deleted. What lies within a hair is one place, unless a row has a cell between.</summary>
    /// <param name="grid">How wide the columns are of which the cells are made, in twentieths of a point.</param>
    internal sealed class Columns(long[] grid)
    {
        public const int Hair = 150; // in twentieths of a point, by which rows and programs differ in where a cell begins
        private readonly SortedDictionary<long, long> _all = []; // a place, and the nearest one before it in any row
        private List<long>? _starts;

        public long Wide(int column) => column < grid.Length && grid[column] > 0 ? grid[column] : 1000;

        public void Add(long start, long before) => _all[start] = Math.Max(before, _all.GetValueOrDefault(start, -1));

        public int At(long place)
        {
            if (_starts is not { } starts)
            {
                // Only the whole list is put where others see it, since the file may be read by several at once.
                starts = [];
                foreach (var (one, before) in _all) if (starts.Count == 0 || one > starts[^1] + Hair || before >= starts[^1]) starts.Add(one);
                Volatile.Write(ref _starts, starts);
            }
            return starts.BinarySearch(place) is >= 0 and var at ? at : ~starts.BinarySearch(place) - 1;
        }

        public bool HasGridOf(Columns other)
        {
            if (grid.Length != other.Length) return false;
            var far = 0L;
            for (var i = 0; i < grid.Length - 1; i++) if (Math.Abs(far += Wide(i) - other.Wide(i)) > Hair) return false; // nothing begins behind the last one
            return true;
        }

        private int Length => grid.Length;
    }

    /// <summary>Why nobody writes into a cell over which the one above it reaches. Its row may still come and go.</summary>
    internal const string Covered = "It stands in a part of a cell over which the cell above it reaches, so nobody would see it.";

    private CancellationToken _ct;
    private readonly Counting _counting;
    private readonly string? _numbering;
    private readonly Fixed<WordParagraph> _paragraphs;
    private readonly List<WordChange> _changes = [];
    private readonly List<WordComment> _comments = [];
    private int _tables;

    private WordFile(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        _ct = ct;
        Zip = new(bytes);
        Types = Part("[Content_Types].xml") ?? throw new UnreadableException(WordRejection.Damaged, "This is no Word file: it does not say of what kind the files in it are.");
        MainPath = Related("", "officeDocument").FirstOrDefault() ?? throw new UnreadableException(WordRejection.Damaged, "This is no Word file: it does not say where its text is.");
        var main = Part(MainPath, paragraphs: true) ?? throw new UnreadableException(WordRejection.Damaged, "This is no Word file, or it is damaged: its text is not there.");
        var w = main.Root.Name.Namespace;
        if (main.Root.Name.LocalName != "document" || w.NamespaceName is not ("http://schemas.openxmlformats.org/wordprocessingml/2006/main" or "http://purl.oclc.org/ooxml/wordprocessingml/main") || main.Root.Element(w + "body") is not { } body) throw new UnreadableException(WordRejection.Damaged, "This is no Word file: it holds something else, such as a table of Excel.");
        Document = main;
        XElement? Other(string kind) => Related(MainPath, kind).Select(path => Part(path)).FirstOrDefault()?.Root is { } root && root.Name.Namespace == w ? root : null;
        _counting = new(Other("styles"), Other("numbering"));
        _numbering = Related(MainPath, "numbering").FirstOrDefault();
        var settings = Other("settings");
        if (settings?.Element(w + "documentProtection") is { } guard && (string?)guard.Attribute(w + "enforcement") is "1" or "true" or "on") Guard = (string?)guard.Attribute(w + "edit") ?? "none";
        HasEven = Phrase.Is(settings?.Element(w + "evenAndOddHeaders"));
        IsSigned = Related("", "digital-signature/origin").Any();

        var made = new List<WordParagraph>();
        Read(main, body, WordPlace.Body, made);
        // Each is read once, whatever refers to it, and headers in the order in which the sections show them, which another program keeps when it writes the file anew.
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MainPath };
        var shown = body.Descendants(w + "sectPr").SelectMany(section => section.Elements().Where(one => one.Name.LocalName is "headerReference" or "footerReference").OrderBy(Kind)).ToLookup(one => one.Name.LocalName[..6], Leads);
        foreach (var (kind, place) in (ReadOnlySpan<(string, WordPlace)>)[("footnotes", WordPlace.Footnote), ("endnotes", WordPlace.Endnote), ("header", WordPlace.Header), ("footer", WordPlace.Footer)])
            foreach (var path in shown[kind].OfType<string>().Concat(Related(MainPath, kind)))
                if (known.Add(path) && Part(path, paragraphs: true) is { } part && part.Root.Name.Namespace == w)
                    if (place is WordPlace.Header or WordPlace.Footer) Read(part, part.Root, place, made);
                    // The first ones are only the lines above the notes.
                    else foreach (var note in part.Root.Elements().Where(note => (string?)note.Attribute(w + "type") is null or "normal")) Read(part, note, place, made);
        _paragraphs = Fixed<WordParagraph>.Of(made);
        if (Related(MainPath, "comments").Concat(Related(MainPath, "numbering")).FirstOrDefault(known.Contains) is { } both) throw new UnreadableException(WordRejection.Damaged, $"The file is damaged: '{both}' in it is meant to be two things at once.");
        if (Related(MainPath, "comments").Select(path => Part(path)).FirstOrDefault() is { } said && said.Root.Name.Namespace == w) Said(said.Root);
        Changes = Fixed<WordChange>.Of(_changes);
        Comments = Fixed<WordComment>.Of([.. _comments.OrderBy(one => one.Paragraph == 0 ? int.MaxValue : one.Paragraph)]);
        _starts.Clear();
        _isOpen = true;
        _ct = default; // whoever opened it may stop only that
    }

    /// <summary>
    /// Opens a Word file. Files with macros and templates open as well. What a file holds never causes an exception, and nothing in it is run or fetched from anywhere.
    /// </summary>
    /// <param name="file">The file. It is not copied, so leave it as it is while this is in use.</param>
    /// <param name="ct">Stops the work.</param>
    public static WordOpenResult Open(ReadOnlyMemory<byte> file, CancellationToken ct = default)
    {
        try
        {
            return new WordOpenResult.Opened(new(file, ct));
        }
        catch (UnreadableException problem)
        {
            return new WordOpenResult.Rejected(problem.Reason, problem.Message);
        }
    }

    /// <summary>Its paragraphs: first those of the text in their order, with those of tables, then those of notes, headers and footers.</summary>
    public IReadOnlyList<WordParagraph> Paragraphs => _paragraphs;

    /// <summary>The changes that are marked in it, by whomever.</summary>
    public IReadOnlyList<WordChange> Changes { get; }

    /// <summary>The comments in it.</summary>
    public IReadOnlyList<WordComment> Comments { get; }

    /// <summary>
    /// Puts edits into the file so that Word shows them as changes and comments, which everybody can accept or refuse one by one. Either all of them are in it, or none is and
    /// there is a list of what is wrong. All that nobody has changed stays the same byte by byte.
    /// </summary>
    /// <param name="edits">The edits. All of them speak of the paragraphs as they are now.</param>
    /// <param name="options">Whose they are.</param>
    /// <param name="ct">Stops the work.</param>
    /// <exception cref="ArgumentException">There is no author, or an edit is missing.</exception>
    public WordReviseResult Revise(IReadOnlyList<WordEdit> edits, WordReviseOptions options, CancellationToken ct = default)
    {
        Given(edits);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Author);
        if (!Words.IsPlain(options.Author) || !Words.IsPlain(options.Initials ?? "")) throw new ArgumentException("The name of the author holds characters that no file can have.", nameof(options));
        try
        {
            return new Reviser(this, edits, options, ct).Revise();
        }
        catch (UnreadableException problem)
        {
            return new WordReviseResult.Rejected(Fixed<WordProblem>.Of([new(WordProblemKind.Damaged, -1, problem.Message)]));
        }
    }

    private static void Given(IReadOnlyList<WordEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        for (var i = 0; i < edits.Count; i++)
            if (edits[i] is null or WordEdit.Replace { Text: null } or WordEdit.Insert { Text: null } or WordEdit.Remark { Text: null } or WordEdit.InsertRow { Cells: null } || edits[i] is WordEdit.InsertRow { Cells: var cells } && cells.Contains(null!))
                throw new ArgumentException($"Edit {i} or its text is missing.", nameof(edits));
    }

    /// <summary>What stands in the way of these edits, all at once. When there is nothing, <see cref="Revise"/> makes them.</summary>
    /// <param name="edits">The edits.</param>
    /// <param name="ct">Stops the work.</param>
    /// <exception cref="ArgumentException">An edit is missing.</exception>
    public IReadOnlyList<WordProblem> Check(IReadOnlyList<WordEdit> edits, CancellationToken ct = default)
    {
        Given(edits);
        return new Reviser(this, edits, new() { Author = "Druk" }, ct).Revise(only: true) is WordReviseResult.Rejected(var problems) ? problems : [];
    }

    /// <summary>
    /// What it says as one text, for people, for a search or for a language model: with the numbers that Word writes before paragraphs (§ 3), rows of tables in one line, boxes of text
    /// behind the paragraph that holds them, and notes, whose marks <c>[^1]</c> stand where they are referred to and again before the notes at the end. Digits above and below the line stay there
    /// (art. 417¹), boxes to tick are ☒ and ☐, and spaces and hyphens at which no line may end are ordinary ones. Words that Word hides are left out, and so are headers and footers; both are in
    /// <see cref="Paragraphs"/>. Lines end with <c>\n</c>. Fields and content controls that Word fills in by itself, such as a date or a title from the properties of the file, say
    /// what they said when the file was saved.
    /// </summary>
    /// <param name="options">Whether it is Markdown, and whether marked changes and comments are seen.</param>
    /// <param name="ct">Stops the work.</param>
    public string ToText(WordTextOptions? options = null, CancellationToken ct = default) => new WordText(this, options ?? new(), ct).Write();

    /// <summary>
    /// The same text as <see cref="ToText"/> in passages, for a search by meaning (RAG) or for a model that cannot read all of it at once. Each begins at a heading or a clause where one is
    /// near, and no sentence is cut that has room.
    /// </summary>
    /// <param name="most">How many characters one passage has at most, as <see cref="string.Length"/> counts them, at least 200. The headings in <see cref="WordPassage.Above"/> are not counted.</param>
    /// <param name="options">As for <see cref="ToText"/>.</param>
    /// <param name="ct">Stops the work.</param>
    public IReadOnlyList<WordPassage> ToPassages(int most = 4000, WordTextOptions? options = null, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(most, 200);
        return WordText.Cut(this, most, options ?? new(), ct);
    }

    /// <summary>
    /// What has to be done to this file so that it says what another version of it says, for example the one that came back from the other side without any marks. Give the edits
    /// to <see cref="Revise"/>, and Word shows what is new and what is gone. Only words are compared, not how they look, and changes that are marked in one of the files count
    /// as made. What is no word and differs, such as a picture, hidden words or the kind of numbers, is told in the notices as far as it is found.
    /// The edits are made once before they are given, so what they bring is known and not guessed.
    /// </summary>
    /// <param name="newer">The other version.</param>
    /// <param name="ct">Stops the work.</param>
    public WordComparison ChangesTo(WordFile newer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(newer);
        return new WordCompare(this, newer, ct).Compare();
    }

    /// <summary>Why nothing in the file can be changed, for people, or nothing when it can: it is signed, or whoever made it has protected it. Where only comments are allowed, <see cref="Revise"/> still writes those.</summary>
    public string? Lock => IsSigned ? "The file is signed, and the signature would not hold any more." : Guard switch
    {
        null or "trackedChanges" => null,
        "comments" => "Whoever made the file allows only comments in it.",
        _ => "The file is protected: whoever made it allows no changes.",
    };

    /// <summary>What of the file is not in <see cref="Paragraphs"/> although Word shows it, for people, or nothing when all of it is.</summary>
    public string? Unread { get; private set; }

    internal OpenZip Zip { get; }

    internal OpenPart Types { get; }

    /// <summary>What the kinds of links in this file begin with. In the strict form of the format it is something else.</summary>
    internal string Kinds => Relations("")!.Root.Elements().Select(one => (string?)one.Attribute("Type") ?? "").First(kind => kind.EndsWith("/officeDocument", StringComparison.Ordinal))[..^"officeDocument".Length];

    internal string MainPath { get; }

    internal Counting Counting => _counting;

    /// <summary>The part with the lists.</summary>
    internal OpenPart? Numbering() => _numbering is { } path ? Part(path, paragraphs: true) : null;

    internal OpenPart Document { get; }

    internal List<Spot> Spots { get; } = [];

    /// <summary>The comments by the names that the file has for them.</summary>
    internal Dictionary<string, WordComment> Remarks { get; } = new(StringComparer.Ordinal);

    internal string? Guard { get; }

    internal bool IsSigned { get; }

    /// <summary>Whether every second page has headers and footers of its own.</summary>
    internal bool HasEven { get; }

    /// <summary>The files that one of them refers to in this way.</summary>
    internal IEnumerable<string> Related(string path, string kind) => Relations(path) is not { } relations ? [] : relations.Root.Elements()
        .Where(one => ((string?)one.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true && (string?)one.Attribute("TargetMode") != "External")
        .Select(one => Resolve(path, (string?)one.Attribute("Target") ?? "")).Where(target => Zip.Find(target) is not null);

    /// <summary>
    /// What a drawing shows: the sums of its pictures, which stay the same when Word writes the file anew, or where they are when they are not in the file, the words that are bent
    /// into a shape, such as those of a watermark, and a sum of the words and numbers of a chart.
    /// </summary>
    /// <param name="part">Where it stands.</param>
    /// <param name="drawing">The drawing.</param>
    /// <param name="damage">Why nobody can tell, if that is so.</param>
    internal string Pictures(OpenPart part, XElement drawing, out string? damage)
    {
        damage = null;
        var shown = drawing.Name.LocalName == "AlternateContent" ? Phrase.Shown(drawing) : drawing;
        var made = new List<string>();
        foreach (var one in shown?.Descendants() ?? [])
        {
            if (one.Name.LocalName == "textpath" && (string?)one.Attribute("string") is { } words) made.Add($"'{words}'");
            var isWords = one.Name.LocalName is "chart" or "relIds";
            if (!isWords && one.Name.LocalName is not ("blip" or "svgBlip" or "imagedata") || Name(one) is not { } name) continue;
            var (targets, trouble) = Targets(part.Path);
            damage ??= trouble;
            if (!targets.TryGetValue(name, out var target)) made.Add("?");
            else if (target.IsOutside) made.Add("at " + target.Path);
            else if (isWords) made.Add(Spoken(target.Path, ref damage));
            else made.Add(Zip.Find(target.Path) is { } file ? $"{file.Check:x8}-{file.Size}" : "?");
        }
        return string.Join(' ', made);

        // A picture that is in the file comes before the place from which it was taken.
        static string? Name(XElement one) => one.Attributes().Where(its => its.Name.LocalName is "embed" or "id" or "link" or "dm" && its.Name.NamespaceName.EndsWith("/relationships", StringComparison.Ordinal) && its.Value.Length > 0)
            .OrderBy(its => its.Name.LocalName == "link" ? 1 : 0).FirstOrDefault()?.Value;
    }

    /// <summary>A sum of the words and numbers of a chart or something like that. Programs write one number with more digits than others.</summary>
    private string Spoken(string path, ref string? damage)
    {
        var (said, trouble) = _spoken.GetOrAdd(path, path =>
        {
            try
            {
                return (Sum(string.Join('|', Part(path)?.Root.Descendants().Where(one => one.Name.LocalName is "v" or "t" or "pt" && !one.HasElements)
                    .Select(one => double.TryParse(one.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number.ToString("G10", CultureInfo.InvariantCulture) : one.Value) ?? ["?"])), null);
            }
            catch (UnreadableException problem)
            {
                return ("?", problem.Message);
            }
        });
        damage ??= trouble;
        return said;

        static string Sum(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.Unicode.GetBytes(text)));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Said, string? Damage)> _spoken = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The links in a paragraph in their order: the address, or the words of the place in this file to which one leads and the paragraph in which it is. Word makes links of its own, as in a list of contents.</summary>
    internal List<(string Target, Goal Goal, int From, int To, int Number)> Links(OpenPart part, Phrase phrase)
    {
        if (!phrase.HasLink) return [];
        var made = new List<(string, Goal, int From, int, int)>();
        foreach (var (id, place, from, to) in phrase.Links)
            if (id is null) made.Add((At(place!), Of(place!), from, to, Places.GetValueOrDefault(place!)));
            else if (Targets(part.Path).Known.TryGetValue(id, out var target) && target.IsOutside) made.Add((target.Path + (place is null ? "" : "#" + place), Goal.Outside, from, to, 0));
        foreach (var field in phrase.Fields)
            if (field.Target is { } there) made.Add((there + (field.Place is { } its ? "#" + its : ""), Goal.Outside, field.From, field.To, 0));
            else if (field.Place is { } here) made.Add((At(here), Of(here), field.From, field.To, Places.GetValueOrDefault(here)));
        return [.. made.OrderBy(one => one.From)];

        static Goal Of(string place) => place.StartsWith("_Toc", StringComparison.Ordinal) || place.StartsWith("__RefHeading", StringComparison.Ordinal) ? Goal.Own : Goal.Place;

        string At(string place) => Places.TryGetValue(place, out var number) && _paragraphs[number - 1].Text is { Length: > 0 } text ? text[..Math.Min(text.Length, 200)] : Of(place) == Goal.Own ? "" : place;
    }

    /// <summary>For every paragraph the one with which it ends when what is marked as deleted is gone.</summary>
    internal int[] Ends => _ends ??= Ending();

    private int[]? _ends;

    private int[] Ending()
    {
        var (made, next) = (new int[_paragraphs.Count], new Dictionary<XElement, int>(ReferenceEqualityComparer.Instance));
        for (var i = made.Length - 1; i >= 0; i--) next[Spots[i].Story] = made[i] = Spots[i].IsGone || _paragraphs[i].JoinsNext ? next.GetValueOrDefault(Spots[i].Story, i + 1) : i + 1;
        return made;
    }

    /// <summary>In which paragraph the places with a name are.</summary>
    private Dictionary<string, int> Places => _places ??= Named();

    private Dictionary<string, int>? _places;

    private Dictionary<string, int> Named()
    {
        var made = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var (numbers, parts, waiting) = (new Dictionary<XElement, int>(ReferenceEqualityComparer.Instance), new HashSet<OpenPart>(), new List<string>());
        for (var i = 0; i < Spots.Count; i++) numbers.TryAdd(Spots[i].Element, i + 1);
        foreach (var spot in Spots)
            if (parts.Add(spot.Part))
            {
                waiting.Clear();
                Look(spot.Part.Root, 0);
            }
        return made;

        // No part is deeper than it may be, or it would not have been opened.
        void Look(XElement parent, int number)
        {
            foreach (var one in parent.Elements())
                if (numbers.TryGetValue(one, out var own))
                {
                    foreach (var name in waiting) made.TryAdd(name, own); // they began between two paragraphs
                    waiting.Clear();
                    Look(one, own);
                }
                else if (one.Name.LocalName == "bookmarkStart" && (string?)one.Attribute(one.Name.Namespace + "name") is { } name)
                {
                    if (number > 0) made.TryAdd(name, number);
                    else waiting.Add(name);
                }
                else Look(one, number);
        }
    }

    /// <summary>The file in this one to which an element of the text refers, such as a header.</summary>
    internal string? Leads(XElement one) => one.Attributes().FirstOrDefault(its => its.Name.LocalName == "id" && its.Name.NamespaceName.EndsWith("/relationships", StringComparison.Ordinal)) is { } id
        && Targets(MainPath).Known.TryGetValue(id.Value, out var target) && !target.IsOutside ? Zip.Find(target.Path)?.Name : null;

    // Read once for each part, also when it is damaged: there may be thousands of pictures in one.
    private (Dictionary<string, (string Path, bool IsOutside)> Known, string? Damage) Targets(string path) => _targets.GetOrAdd(path, path =>
    {
        var made = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
        try
        {
            foreach (var one in Relations(path)?.Root.Elements() ?? [])
                if ((string?)one.Attribute("Id") is { } id && (string?)one.Attribute("Target") is { } target)
                    made.TryAdd(id, (string?)one.Attribute("TargetMode") == "External" ? (target, true) : (Resolve(path, target), false));
        }
        catch (UnreadableException problem)
        {
            return (made, problem.Message);
        }
        return (made, null);
    });

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Dictionary<string, (string Path, bool IsOutside)> Known, string? Damage)> _targets = [];

    internal static string RelationsOf(string path) => path[..(path.LastIndexOf('/') + 1)] + "_rels/" + path[(path.LastIndexOf('/') + 1)..] + ".rels";

    internal OpenPart? Relations(string path) => _relations.GetOrAdd(path, path => Part(RelationsOf(path)));

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, OpenPart?> _relations = [];

    internal OpenPart? Part(string path, bool paragraphs = false)
    {
        _ct.ThrowIfCancellationRequested();
        if (Zip.Find(path) is not { } file) return null;
        var part = new OpenPart(file.Name, Zip.Read(file, LongestPart), paragraphs, _isOpen ? MostElements : MostElements - _elements);
        if (!_isOpen) _elements += part.Elements;
        return part;
    }

    private int _elements;
    private bool _isOpen; // what is read later has been read before

    private static string Resolve(string from, string target)
    {
        var steps = target.StartsWith('/') ? [] : from.Split('/')[..^1].ToList();
        foreach (var step in target.Split('/'))
            if (step == "..") { if (steps.Count > 0) steps.RemoveAt(steps.Count - 1); }
            else if (step is not ("" or ".")) steps.Add(step);
        return string.Join('/', steps);
    }

    internal static DateTime? Time(string? written) => DateTimeOffset.TryParse(written, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time.DateTime : null;

    /// <summary>Reads the paragraphs in a part of the file, one after another.</summary>
    private void Read(OpenPart part, XElement parent, WordPlace place, List<WordParagraph> made)
    {
        var open = Phrase.IsEven(parent) ? [] : Phrase.Loose;
        var (story, depth, w) = (parent, 0, parent.Name.Namespace);
        Seat? seat = null;
        Walk(parent, null, null, false, false, place);

        void Walk(XElement parent, WordCell? cell, string? locked, bool gone, bool covered, WordPlace place)
        {
            foreach (var one in parent.Elements())
            {
                if (one.Name.Namespace != w)
                {
                    if (one.Name.LocalName == "AlternateContent" && Phrase.Shown(one) is { } shown) Walk(shown, cell, locked ?? Phrase.Twice, gone, covered, place);
                    continue;
                }
                switch (one.Name.LocalName)
                {
                    case "altChunk":
                        Unread = "Another whole file stands in this one, and Word takes over its text when it opens it. That text is not read here.";
                        break;
                    case "p":
                        Paragraph(one, cell, locked, gone, covered, place);
                        break;
                    case "tbl":
                        var (table, row) = (++_tables, 0);
                        var columns = new Columns([.. one.Element(w + "tblGrid")?.Elements(w + "gridCol").Take(MostColumns).Select(its => (long)Whole(its.Attribute(w + "w"), 0, 100_000)) ?? []]);
                        foreach (var (line, guard) in Inside(one, "tr", locked))
                        {
                            row++;
                            var (column, about) = (0, line.Element(w + "trPr"));
                            var went = gone || about?.Element(w + "del") is not null;
                            var next = Whole(about?.Element(w + "gridBefore")?.Attribute(w + "val"), 0, MostColumns);
                            var (left, last) = (0L, -1L);
                            for (var i = 0; i < next; i++) left += columns.Wide(i);
                            foreach (var (its, closed) in Inside(line, "tc", guard))
                            {
                                // What stands in a cell that the one above it reaches over is not seen.
                                var says = its.Element(w + "tcPr");
                                var merged = says?.Element(w + "vMerge");
                                var (around, right, from) = (seat, left, next);
                                for (var end = next + Whole(says?.Element(w + "gridSpan")?.Attribute(w + "val"), 1, MostColumns); next < end; next++) right += columns.Wide(next);
                                if (!went) columns.Add(left, last);
                                last = left;
                                seat = new(columns, left, right, from);
                                Walk(its, new(table, row, ++column), closed, went, covered || merged is not null && (string?)merged.Attribute(w + "val") != "restart", place);
                                (seat, left) = (around, right);
                            }
                        }

                        break;
                    case "sdt" when one.Element(w + "sdtContent") is { } content:
                        Walk(content, cell, locked ?? Phrase.LockOf(one), gone, covered, place);
                        break;
                    case "customXml" or "ins" or "del" or "moveFrom" or "moveTo":
                        Walk(one, cell, locked, gone || one.Name.LocalName is "del" or "moveFrom", covered, place);
                        break;
                }
            }

            // Rows and cells may stand in content controls as well.
            IEnumerable<(XElement, string?)> Inside(XElement parent, string name, string? locked)
            {
                foreach (var one in parent.Elements())
                    if (one.Name.Namespace != w) continue;
                    else if (one.Name.LocalName == name) yield return (one, locked);
                    else if (one.Name.LocalName is "sdt" or "sdtContent" or "customXml") foreach (var its in Inside(one, name, locked ?? (one.Name.LocalName == "sdt" ? Phrase.LockOf(one) : null))) yield return its;
            }
        }

        void Paragraph(XElement element, WordCell? cell, string? locked, bool gone, bool covered, WordPlace place)
        {
            _ct.ThrowIfCancellationRequested();
            if (made.Count >= MostParagraphs) throw new UnreadableException(WordRejection.TooLarge, $"There are more than {MostParagraphs:N0} paragraphs in it.");
            var line = new Phrase(element, open);
            var number = made.Count + 1;
            // Neither the end of a section with nothing before it nor a paragraph that is gone has a number.
            var says = element.Element(w + "pPr");
            var ends = (says?.Element(w + "rPr") is { } its ? its.Element(w + "del") ?? its.Element(w + "moveFrom") : null) is not null;
            var hasMore = line.HasMore;
            var isEmpty = line.Text.Length == 0 && !hasMore;
            var joins = ends && !gone && Follows(element) is not null;
            var (heading, label) = _counting.Next(element, !gone && !covered && !(isEmpty && (ends || says?.Element(w + "sectPr") is not null)), joins);
            Spots.Add(new(part, element, open, story, depth, gone || isEmpty && joins, !gone && line.HasLink, cell is null ? null : seat, covered));
            open = line.Open;
            var end = says?.Element(w + "rPr");
            var marks = new[] { ("ins", ChangeKind.Inserted), ("moveTo", ChangeKind.Inserted), ("del", ChangeKind.Deleted), ("moveFrom", ChangeKind.Deleted) }.Where(one => end?.Element(w + one.Item1) is not null).ToArray();
            var isChanged = gone || line.Changes.Count > 0 || marks.Length > 0;
            made.Add(new(number, gone ? "" : line.Text)
            {
                Raised = gone ? null : _counting.Raise(line, says), Label = label, Heading = heading, HasMore = hasMore, JoinsNext = joins,
                Hidden = covered ? (gone || line.Text.Length == 0 ? null : line.Text) : string.Concat(line.Pieces.Where(piece => piece.From < piece.To && _counting.IsHidden(piece.Run, says)).Select(piece => line.Text[piece.From..piece.To])) is { Length: > 0 } hidden ? hidden : null,
                Place = place, Cell = cell, Before = isChanged ? line.Before : null, RaisedBefore = isChanged ? _counting.RaiseBefore(line, says) : null,
                Lock = place == WordPlace.TextBox ? "It stands in a text box." : gone ? "It is marked as deleted with all that stands around it."
                    : line.IsInField ? "It belongs to a field that goes over several paragraphs, such as a table of contents, and Word would write it anew." : locked ?? (covered ? Covered : null),
            });
            var isAllGone = gone && line.Text.Length > 0;
            if (isAllGone) _changes.Add(new(number, ChangeKind.Deleted, line.Text));
            // What somebody had struck out before all around it went is still theirs.
            foreach (var (kind, text, author, time) in line.Changes) if (!isAllGone || kind == ChangeKind.Deleted) _changes.Add(new(number, kind, text.ToString()) { Author = author, Time = time });
            foreach (var (name, kind) in marks)
                if (end!.Element(w + name) is { } mark && line.Changes.Count == 0) _changes.Add(new(number, kind, "") { Author = (string?)mark.Attribute(w + "author"), Time = Time((string?)mark.Attribute(w + "date")) });
            foreach (var (id, at, begins) in line.Comments) if (begins) _starts.TryAdd(id, (number, at, line.Text.Length)); else if (_starts.TryGetValue(id, out var start) && start.Paragraph == number) _starts[id] = (number, start.From, at);
            // Boxes stand twice in the file, once for older programs.
            foreach (var box in element.Descendants(w + "txbxContent").Where(box => !box.Ancestors().TakeWhile(one => one != element).Any(one => one.Name.LocalName is "Fallback" or "txbxContent")))
            {
                var before = (open, story, depth);
                (open, story, depth) = (Phrase.IsEven(box) ? [] : Phrase.Loose, box, depth + 1);
                Walk(box, null, null, gone || box.Ancestors().TakeWhile(one => one != element).Any(one => one.Name == w + "del" || one.Name == w + "moveFrom"), covered, WordPlace.TextBox);
                (open, story, depth) = before;
            }
        }
    }

    /// <summary>Over which pages of its section a header stands: 0 for all that have no other, 1 for the first one, 2 for every second one.</summary>
    internal static int Kind(XElement reference) => (string?)reference.Attribute(reference.Name.Namespace + "type") switch { "first" => 1, "even" => 2, _ => 0 };

    private const int MostColumns = 1000; // Word itself stops at 63

    private static int Whole(XAttribute? value, int least, int most) => int.TryParse(value?.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? Math.Clamp(number, least, most) : least;

    /// <summary>The paragraph that stands directly behind another one, with which that becomes one when its end goes.</summary>
    internal static XElement? Follows(XElement paragraph)
    {
        foreach (var next in paragraph.ElementsAfterSelf())
            if (next.Name == paragraph.Name) return next;
            else if (next.Name.Namespace != paragraph.Name.Namespace || next.Name.LocalName is "tbl" or "sdt" or "sectPr" or "customXml" or "altChunk") return null;
        return null;
    }

    private readonly Dictionary<string, (int Paragraph, int From, int To)> _starts = new(StringComparer.Ordinal); // of comments

    private void Said(XElement comments)
    {
        var w = comments.Name.Namespace;
        var left = MostQuotes; // since all of them may be about the same words
        foreach (var one in comments.Elements(w + "comment"))
        {
            var text = string.Join('\n', one.Descendants(w + "p").Select(Seen));
            var id = (string?)one.Attribute(w + "id");
            var (paragraph, from, to) = id is null ? default : _starts.GetValueOrDefault(id);
            var quote = paragraph > 0 && _paragraphs[paragraph - 1].Text is var all && to <= all.Length ? all[from..Math.Min(to, from + left)] : "";
            left -= quote.Length;
            var made = new WordComment(paragraph, quote, text) { Author = (string?)one.Attribute(w + "author"), Time = Time((string?)one.Attribute(w + "date")) };
            _comments.Add(made);
            if (id is not null) Remarks.TryAdd(id, made);
        }

        // As people see it: with raised digits as such and formulas in words, and without what is hidden.
        string Seen(XElement paragraph)
        {
            var (phrase, says, made, isNumber) = (new Phrase(paragraph, []), paragraph.Element(w + "pPr"), new StringBuilder(), false);
            var text = _counting.Raise(phrase, says) ?? phrase.Text;
            foreach (var step in phrase.Sights)
            {
                if (step.Kind == ChangeKind.Deleted || step.Run is { } run && _counting.IsHidden(run, says)) continue;
                var (words, isThing) = step.To > step.From ? (text[step.From..step.To], false) : Things.Say(step, _counting) is { } said ? (said.Text, said.IsNumber) : ("", false);
                if (words.Length == 0) continue;
                if ((isThing || isNumber) && Things.IsOneNumber(made, words)) made.Append(' ');
                made.Append(words);
                isNumber = isThing;
            }
            return made.ToString();
        }
    }
}
