using System.Globalization;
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
    internal sealed record Spot(OpenPart Part, XElement Element, IReadOnlyList<bool> Open, XElement Story, bool IsGone);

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
        IsSigned = Related("", "digital-signature/origin").Any();

        var made = new List<WordParagraph>();
        Read(main, body, WordPlace.Body, made);
        foreach (var (kind, place) in (ReadOnlySpan<(string, WordPlace)>)[("footnotes", WordPlace.Footnote), ("endnotes", WordPlace.Endnote), ("header", WordPlace.Header), ("footer", WordPlace.Footer)])
            foreach (var path in Related(MainPath, kind).Distinct(StringComparer.OrdinalIgnoreCase))
                if (Part(path, paragraphs: true) is { } part && part.Root.Name.Namespace == w)
                    if (place is WordPlace.Header or WordPlace.Footer) Read(part, part.Root, place, made);
                    // The first ones are only the lines above the notes.
                    else foreach (var note in part.Root.Elements().Where(note => (string?)note.Attribute(w + "type") is null or "normal")) Read(part, note, place, made);
        _paragraphs = Fixed<WordParagraph>.Of(made);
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

    internal string? Guard { get; }

    internal bool IsSigned { get; }

    /// <summary>The files that one of them refers to in this way.</summary>
    internal IEnumerable<string> Related(string path, string kind) => Relations(path) is not { } relations ? [] : relations.Root.Elements()
        .Where(one => ((string?)one.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true && (string?)one.Attribute("TargetMode") != "External")
        .Select(one => Resolve(path, (string?)one.Attribute("Target") ?? "")).Where(target => Zip.Find(target) is not null);

    /// <summary>Which pictures a drawing shows: their sums, which stay the same when Word writes the file anew.</summary>
    internal string Pictures(OpenPart part, XElement drawing)
    {
        var shown = drawing.Name.LocalName == "AlternateContent" ? Phrase.Shown(drawing) : drawing;
        var names = shown?.Descendants().Where(one => one.Name.LocalName is "blip" or "imagedata").Select(one => (string?)one.Attributes().FirstOrDefault(its => its.Name.LocalName is "embed" or "id" && its.Name.NamespaceName.EndsWith("/relationships", StringComparison.Ordinal))).OfType<string>().ToArray();
        if (names is not { Length: > 0 } || Relations(part.Path) is not { } relations) return "";
        var targets = _targets.GetOrAdd(part.Path, _ =>
        {
            var made = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var one in relations.Root.Elements()) if ((string?)one.Attribute("Id") is { } id) made.TryAdd(id, Resolve(part.Path, (string?)one.Attribute("Target") ?? ""));
            return made;
        });
        return string.Join(' ', names.Select(name => targets.TryGetValue(name, out var target) && Zip.Find(target) is { } file ? $"{file.Check:x8}-{file.Size}" : "?"));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, string>> _targets = [];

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
        var (story, w) = (parent, parent.Name.Namespace);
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
                        foreach (var (line, guard) in Inside(one, "tr", locked))
                        {
                            row++;
                            var column = 0;
                            var went = gone || line.Element(w + "trPr")?.Element(w + "del") is not null;
                            foreach (var (its, closed) in Inside(line, "tc", guard))
                            {
                                // What stands in a cell that the one above it reaches over is not seen.
                                var merged = its.Element(w + "tcPr")?.Element(w + "vMerge");
                                Walk(its, new(table, row, ++column), closed, went, covered || merged is not null && (string?)merged.Attribute(w + "val") != "restart", place);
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
            var isEmpty = line.Text.Length == 0 && !line.Pieces.Exists(piece => piece.Kind == Bit.Thing);
            var joins = ends && !gone && Follows(element) is not null;
            var (heading, label) = _counting.Next(element, !gone && !covered && !(isEmpty && (ends || says?.Element(w + "sectPr") is not null)), joins);
            Spots.Add(new(part, element, open, story, gone || isEmpty && joins));
            open = line.Open;
            var end = says?.Element(w + "rPr");
            var marks = new[] { ("ins", ChangeKind.Inserted), ("moveTo", ChangeKind.Inserted), ("del", ChangeKind.Deleted), ("moveFrom", ChangeKind.Deleted) }.Where(one => end?.Element(w + one.Item1) is not null).ToArray();
            made.Add(new(number, gone ? "" : line.Text)
            {
                Label = label, Heading = heading, HasMore = line.HasBox || line.Pieces.Exists(piece => piece.Kind == Bit.Thing), JoinsNext = joins,
                Hidden = covered ? (gone || line.Text.Length == 0 ? null : line.Text) : string.Concat(line.Pieces.Where(piece => piece.From < piece.To && _counting.IsHidden(piece.Run, says)).Select(piece => line.Text[piece.From..piece.To])) is { Length: > 0 } hidden ? hidden : null,
                Place = place, Cell = cell, Before = gone || line.Changes.Count > 0 || marks.Length > 0 ? line.Before : null,
                Lock = place == WordPlace.TextBox ? "It stands in a text box." : gone ? "It is marked as deleted with all that stands around it."
                    : line.IsInField ? "It belongs to a field that goes over several paragraphs, such as a table of contents, and Word would write it anew." : locked ?? (covered ? Covered : null),
            });
            if (gone && line.Text.Length > 0) _changes.Add(new(number, ChangeKind.Deleted, line.Text));
            else foreach (var (kind, text, author, time) in line.Changes) _changes.Add(new(number, kind, text.ToString()) { Author = author, Time = time });
            foreach (var (name, kind) in marks)
                if (end!.Element(w + name) is { } mark && line.Changes.Count == 0) _changes.Add(new(number, kind, "") { Author = (string?)mark.Attribute(w + "author"), Time = Time((string?)mark.Attribute(w + "date")) });
            foreach (var (id, at, begins) in line.Comments) if (begins) _starts.TryAdd(id, (number, at, line.Text.Length)); else if (_starts.TryGetValue(id, out var start) && start.Paragraph == number) _starts[id] = (number, start.From, at);
            // Boxes stand twice in the file, once for older programs.
            foreach (var box in element.Descendants(w + "txbxContent").Where(box => !box.Ancestors().TakeWhile(one => one != element).Any(one => one.Name.LocalName is "Fallback" or "txbxContent")))
            {
                var before = (open, story);
                (open, story) = (Phrase.IsEven(box) ? [] : Phrase.Loose, box);
                Walk(box, null, null, gone || box.Ancestors().TakeWhile(one => one != element).Any(one => one.Name == w + "del" || one.Name == w + "moveFrom"), covered, WordPlace.TextBox);
                (open, story) = before;
            }
        }
    }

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
            var text = string.Join('\n', one.Descendants(w + "p").Select(paragraph => new Phrase(paragraph, []).Text));
            var (paragraph, from, to) = (string?)one.Attribute(w + "id") is { } id ? _starts.GetValueOrDefault(id) : default;
            var quote = paragraph > 0 && _paragraphs[paragraph - 1].Text is var all && to <= all.Length ? all[from..Math.Min(to, from + left)] : "";
            left -= quote.Length;
            _comments.Add(new(paragraph, quote, text) { Author = (string?)one.Attribute(w + "author"), Time = Time((string?)one.Attribute(w + "date")) });
        }
    }
}
