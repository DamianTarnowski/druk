using Druk.Layout;
using Druk.Pdf;
using Druk.Typography;
using static Druk.Layout.RefusedException;

namespace Druk.Docx;

/// <summary>Writes a document as a Word file: walks through its sections and puts the parts of the package together.</summary>
internal sealed class DocxPress
{
    private const string Kinds = "application/vnd.openxmlformats-officedocument.wordprocessingml.";
    private const string Relation = Names.Relation + "/";

    /// <summary>Blocks for one kind of paper: from one place in the body up to another.</summary>
    private sealed record Section(int From, int To, PageSetup Setup, string Where, PageSide? Side, bool Anew);

    private readonly Document _document;
    private readonly Allowance _allowance;
    private readonly List<Part> _parts = [];
    private readonly Dictionary<(Block? Block, bool Footer, double Width, double Gap, Watermark? Watermark, (Block, double, double)? Under), string> _edges = [];
    private readonly HashSet<(Block, double, double)> _under = new(Same.Blocks); // what has been looked at that lies under pages
    private readonly List<Step> _path = []; // where in the document the work is
    private bool _headers, _footers; // whether some section so far has them
    private readonly bool _tracks;
    private readonly bool _even, _mirrored; // whether pages with an even number have headers or margins of their own; Word knows that only of the whole document
    private readonly Shared _shared;
    private readonly Builder.Around _around;

    private DocxPress(Document document, DocxOptions options, CancellationToken ct)
    {
        (_document, _tracks) = (document, options.TrackChanges);
        var pages = Math.Clamp(options.MaxPages, 100, 10_000);
        _allowance = new(pages * 100_000L); // a page full of a table takes some 80,000 bytes
        var notes = new Notes(() => Step.Join(_path));
        var measuring = new Effort(pages, ct);
        var shaper = new Shaper(document, new Resources(), new(), measuring, tagged: false) { Lenient = true, Plainly = true };
        var effort = new Effort(pages, ct);
        _shared = new(document, new Builder(document, shaper, measuring), shaper, effort, notes, new Faces(document, options, notes), new Styles(), new Numbers(document.HeadingNumbers.Count > 0 ? 1 : 0), _path, () => Press.PagesOf(document, pages, ct))
        {
            Language = string.IsNullOrEmpty(document.Language) ? null : Words.Language(document.Language),
            Footnotes = null!, // it needs the rest
            Comments = null!,
            Lists = document.Body.Any(block => HasContents(block, 0, effort)) || Setups(document).SelectMany(setup => new[] { setup.Header, setup.FirstHeader, setup.EvenHeader, setup.Footer, setup.FirstFooter, setup.EvenFooter }).Distinct(ReferenceEqualityComparer.Instance).Any(block => HasContents((Block?)block, 0, effort)),
        };
        _even = Setups(document).Any(setup => (setup.EvenHeader ?? setup.EvenFooter) is not null);
        _mirrored = Setups(document).Any(setup => setup.Mirrored);
        _shared.Lettered = Setups(document).Any(setup => setup.Numbers != NumberStyle.Arabic);
        _shared.Footnotes = new(_shared, () => Reach(_parts[0], "footnotes", "footnotes"));
        _shared.Comments = new(_shared, () => Reach(_parts[0], "comments", "comments"));
        var style = document.Style ?? new();
        var font = style.Font ?? document.Font ?? throw new RefusedException(PdfRejection.MissingFont, "The document has no typeface.");
        _around = new(Shaper.Combine(style with { Font = font }, Press.Plain), Align.Left);
    }

    private static IEnumerable<PageSetup> Setups(Document document) => document.Body.OfType<PageBreak>().Select(one => one.Page).Prepend(document.Page).OfType<PageSetup>();

    /// <summary>Whether there is a list of contents in the block. Headings have to know that before the list comes up, because it may stand behind them.</summary>
    private static bool HasContents(Block? block, int depth, Effort effort)
    {
        if (depth > 64) return false; // refused when it comes to that
        effort.Add(1);
        switch (block)
        {
            case Contents:
                return true;
            case Column column:
                return Any(column.Blocks);
            case MultiColumn columns:
                return Any(columns.Blocks);
            case List list:
                return Any(list.Items);
            case FirstThatFits choice:
                return Any(choice.Variants);
            case Frame frame:
                return HasContents(frame.Content, depth + 1, effort);
            case Row row:
                foreach (var item in row.Items) if (HasContents(item?.Content, depth + 1, effort)) return true;
                return false;
            case Table table:
                foreach (var rows in (ReadOnlySpan<IReadOnlyList<TableRow>>)[table.Header, table.Rows, table.Footer?.Invoke(new(0, table.Rows.Count, true)) ?? []])
                    foreach (var row in rows)
                        if (row is not null) foreach (var cell in row.Cells) if (cell?.Content is not null and not Paragraph && HasContents(cell.Content, depth + 1, effort)) return true;
                return false;
            default:
                return false;
        }

        bool Any(IReadOnlyList<Block> blocks)
        {
            foreach (var one in blocks) if (HasContents(one, depth + 1, effort)) return true;
            return false;
        }
    }

    public static DocxResult Write(Document document, DocxOptions options, CancellationToken ct)
    {
        DocxPress? press = null;
        try
        {
            press = new(document, options, ct);
            return press.Write(ct);
        }
        catch (RefusedException refusal)
        {
            var where = Step.Join([.. press?._path ?? [], .. refusal.Where is null ? (Step[])[] : [new(refusal.Where)]]);
            return new DocxResult.Rejected(refusal.Reason switch
            {
                PdfRejection.MissingFont => DocxRejection.MissingFont,
                PdfRejection.TooLarge => DocxRejection.TooLarge,
                PdfRejection.WrongTable => DocxRejection.WrongTable,
                PdfRejection.WrongLink => DocxRejection.WrongLink,
                PdfRejection.WrongNumber => DocxRejection.WrongNumber,
                PdfRejection.TooMuchForQrCode => DocxRejection.TooMuchForQrCode,
                PdfRejection.TooMuchWork => DocxRejection.TooMuchWork,
                PdfRejection.WrongBarcode => DocxRejection.WrongBarcode,
                PdfRejection.CannotDraw => DocxRejection.CannotDraw,
                _ => DocxRejection.Misplaced,
            }, refusal.Message) { Where = where };
        }
        catch (DamagedFontException damage)
        {
            return new DocxResult.Rejected(DocxRejection.DamagedFont, damage.Message);
        }
    }

    private Part Add(string path, string type)
    {
        var part = new Part(path, type, _allowance);
        _parts.Add(part);
        return part;
    }

    private DocxResult.Done Write(CancellationToken ct)
    {
        var (styles, notes) = (_shared.Styles, _shared.Notes);
        _shared.Normal(_around.Style, Check(_document.Gap, nameof(Document.Gap)));
        if (!string.IsNullOrEmpty(_document.Language) && _shared.Language is null)
            notes.Add(DocxChangeKind.Language, "The language is not written like pl-PL, so the file does not say which it is.", placed: false);
        if (_document.Attachments.Count > 0) notes.Add(DocxChangeKind.Attachment, $"{_document.Attachments.Count} attached files are only in the PDF.", placed: false);

        var main = Add("word/document.xml", Kinds + "document.main+xml");
        main.Root("document", ("r", Names.Relation), ("wp", Names.InText), ("a", Names.Drawing), ("pic", Names.Picture));
        main.Start("body");
        var body = new Flow(_shared, main, footer: null);
        var sections = Sections();
        var waits = false; // whether the notes of a document in this one have still to be counted from 1
        _shared.Parts = sections.Count(section => section.Anew);
        _shared.Divided = _shared.Parts > 1 && sections.Sum(section => Runs(section.From, section.To).Count) > _shared.Parts;
        for (var i = 0; i < sections.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (from, to, setup, _, side, anew) = sections[i];
            if (anew)
            {
                if (i > 0) _shared.Shaper.Chapters.Letter++;
                _shared.Footnotes.Restart();
                waits = i > 0;
            }
            var (width, height) = Paper(setup);
            var references = Edges(main, sections, i, width);
            var runs = Runs(from, to);
            for (var j = 0; j < runs.Count; j++)
            {
                var (start, end, columns) = runs[j];
                var room = columns is null ? width : ColumnWidth(columns, start, width);
                _shared.NoteWidth = room;
                // Word counts anew in one section and goes on in the next, so it is said to all of them up to the first one with a note.
                var restarts = waits;
                if (waits && Enumerable.Range(start, end - start).Any(at => HasNote(_document.Body[at], 0))) waits = false;
                void Settings() => WriteSection(main, setup, side, j == 0 ? references : [], j == 0 && anew && HasFirst(setup), j > 0, columns, room, restarts);
                var final = i + 1 == sections.Count && j + 1 == runs.Count;
                // The room between what stands in columns and the rest belongs to the rest, so that all columns start and end at one height.
                var before = j > 0 && columns is null ? _document.Gap + Room(_document.Body[start - 1]).After + Room(First(start, end)).Before : 0;
                var after = j + 1 < runs.Count && columns is null ? (start == end ? 0 : _document.Gap + Room(_document.Body[end - 1]).After) + Room(_document.Body[end]).Before : 0;
                if (start == end && j + 1 == runs.Count) (before, after) = (j > 0 ? 1 : 0, 0); // only there because Word makes columns equally high when something comes after them
                body.Section(_document.Body, start, end, new(_around, styles.Normal, room, height), _document.Gap, final ? null : Settings, before, after, columns is not null);
                if (final) Settings();
            }
            if (i + 1 < sections.Count && _document.Body[to].Id is { } id) body.Name(id);
        }
        _shared.Footnotes.Finish();
        _shared.Comments.Finish();
        main.End();
        main.End();
        _shared.CheckLinks();

        var divides = _shared.Divides || styles.Normal.Divides;
        styles.Write(Reach(main, "styles", "styles"), divides, _shared.Outline, _shared.Footnotes.Any);
        _shared.Faces.Write(Reach(main, "fontTable", "fontTable"));
        if (_shared.Numbers.Any || _shared.Outline is not null) _shared.Numbers.Write(Reach(main, "numbering", "numbering"), _shared.Outline, styles);
        Settings(Reach(main, "settings", "settings"), divides, _shared.Guesses, _shared.Footnotes.Any, _even, _mirrored, _tracks);
        return new(Pack(main, ct), notes.All);
    }

    private Part Reach(Part main, string name, string kind)
    {
        main.Refer(Relation + kind, name + ".xml");
        return Add($"word/{name}.xml", Kinds + kind + "+xml");
    }

    private List<Section> Sections()
    {
        var sections = new List<Section>();
        var (setup, where, from, anew) = (_document.Page ?? new(), nameof(Document.Page), 0, true);
        var first = setup.FirstNumber;
        PageSide? side = null;
        for (var i = 0; i < _document.Body.Count; i++)
        {
            if (_document.Body[i] is not PageBreak next || next.Page is null && next.Side is null && !next.StartsAnew) continue;
            Press.CheckSide(next, next.Page ?? setup with { FirstNumber = first }, i);
            sections.Add(new(from, i, setup, where, side, anew));
            (anew, first) = (next.StartsAnew, next.Page is null ? first : next.Page.FirstNumber);
            (from, side) = (i + 1, next.Side);
            if (next.Page is { } page) (setup, where) = (page, $"{nameof(Document.Body)}[{i}].{nameof(PageBreak.Page)}");
            else if (setup.FirstNumber is not null) setup = setup with { FirstNumber = null }; // the pages are counted on
            if (anew) setup = setup with { FirstNumber = first ?? 1 };
        }
        sections.Add(new(from, _document.Body.Count, setup, where, side, anew));
        return sections;
    }

    /// <summary>
    /// Divides a section where blocks run through columns, because in Word that is what a section is for: such a block has one of its own that goes on on the same page,
    /// and something always comes after it. Where nothing stands between two of them there is an empty one.
    /// </summary>
    private List<(int From, int To, MultiColumn? Columns)> Runs(int from, int to)
    {
        var runs = new List<(int, int, MultiColumn?)>();
        var at = from;
        for (var i = from; i < to; i++)
        {
            if (_document.Body[i] is not MultiColumn { Count: > 1 } columns) continue;
            if (i > at || runs.Count > 0) runs.Add((at, i, null));
            runs.Add((i, i + 1, columns));
            at = i + 1;
        }
        runs.Add((at, to, null));
        return runs;
    }

    private bool HasNote(Block? block, int depth)
    {
        if (block is null || depth > Builder.Deepest) return false;
        _shared.Effort.Add(1);
        return block switch
        {
            Paragraph paragraph => Has(paragraph.Content, 0),
            Heading heading => Has(heading.Content, 0),
            FirstThatFits choice => choice.Variants.Any(one => HasNote(one, depth + 1)),
            _ => Chapters.Inside(block).Any(one => HasNote(one, depth + 1)),
        };

        static bool Has(IReadOnlyList<Inline> content, int depth) => content.Any(one => one is Footnote || one is Link link && depth < Shaper.Deepest && Has(link.Content, depth + 1));
    }

    private (double Before, double After) Room(Block? block) => block is null ? default : _shared.Room(block);

    private Block? First(int from, int to)
    {
        for (var i = from; i < to; i++) if (_document.Body[i] is { } block) return block;
        return null;
    }

    /// <summary>How wide each of the columns is.</summary>
    private double ColumnWidth(MultiColumn columns, int at, double width)
    {
        _path.Add(new(nameof(Document.Body), at));
        var count = Builder.CheckCount(columns);
        var gap = Math.Min(columns.ColumnGap, width / count / 2);
        if (gap < columns.ColumnGap) _shared.Notes.Add(DocxChangeKind.Width, "There is less room between columns than there was to be, because the page is too narrow for it.");
        if (columns.Line is { Width: > 0 } line && (line.Width is < 0.4 or > 1 || line.Colour != Colour.Black)) _shared.Notes.Add(DocxChangeKind.Columns, "The line between columns is thin and black. Word has no other there.");
        _path.Clear();
        return (width + gap) / count - gap;
    }

    /// <summary>Whether the first page of the document has a header or a footer of its own.</summary>
    private static bool HasFirst(PageSetup setup) => (setup.FirstHeader ?? setup.FirstFooter ?? setup.FirstBackground) is not null;

    /// <summary>The very same block on paper of the same size.</summary>
    private sealed class Same : IEqualityComparer<(Block, double, double)>
    {
        public static readonly Same Blocks = new();

        public bool Equals((Block, double, double) one, (Block, double, double) other) => ReferenceEquals(one.Item1, other.Item1) && one.Item2 == other.Item2 && one.Item3 == other.Item3;

        public int GetHashCode((Block, double, double) one) => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(one.Item1), one.Item2, one.Item3);
    }

    /// <summary>The room for text on this paper.</summary>
    private static (double Width, double Height) Paper(PageSetup setup)
    {
        Check(setup.Width, "The width of the paper", 3);
        Check(setup.Height, "The height of the paper", 3);
        Builder.CheckSides(setup.Margins, "The margin of the page");
        Check(setup.Gap, nameof(PageSetup.Gap));
        Press.CheckNumbers(setup);
        var (width, height) = (setup.Width - setup.Margins.Across, setup.Height - setup.Margins.Down);
        return width > 0 && height > 0 ? (width, height) : throw new RefusedException(PdfRejection.TooLarge, "The margins leave no room on the page.");
    }

    /// <summary>Writes the headers and footers of a section and tells the names of their files.</summary>
    private List<(string Element, string Kind, string Id)> Edges(Part main, List<Section> sections, int index, double width)
    {
        var (_, _, setup, where, _, anew) = sections[index];
        var found = new List<(string, string, string)>();
        // The first page of a document has its own when either of the two is set, and then the file has to name both.
        var first = anew && HasFirst(setup);
        if (setup.Watermark is { Over: true, Text.Length: > 0 })
        {
            _path.Add(new(where));
            _shared.Notes.Add(DocxChangeKind.Watermark, "The watermark lies under the text, where Word puts all watermarks.");
            _path.Clear();
        }
        foreach (var (block, name) in new[] { (setup.Background, nameof(PageSetup.Background)), (anew ? setup.FirstBackground : null, nameof(PageSetup.FirstBackground)) })
        {
            if (block is null or Column { Blocks.Count: 0 } || !_under.Add((block, setup.Width, setup.Height))) continue;
            _path.Add(new($"{where}.{name}"));
            var around = new Builder.Around(_around.Style, Align.Left);
            _shared.Shaper.Page = new("88", 88, new string[2 * OnPage.Levels]);
            _shared.Builder.Under(block, setup.Width, setup.Height, around); // whatever is refused for paper
            _shared.Shaper.Page = null;
            if (!Flow.CanLieUnder(block)) _shared.Notes.Add(DocxChangeKind.Background, "What lies under the pages is left out. Word gets it when it is one picture or one drawing.");
            _path.Clear();
        }
        // Some programs show those of the first page and of even ones only when there are any for the others, so those get empty ones.
        _headers |= (setup.EvenHeader ?? (first ? setup.FirstHeader ?? setup.FirstBackground : null)) is not null;
        _footers |= (setup.EvenFooter ?? (first ? setup.FirstFooter : null)) is not null;
        Edge(false, "default", setup.Header, nameof(PageSetup.Header));
        if (_even) Edge(false, "even", setup.EvenHeader ?? setup.Header, setup.EvenHeader is null ? nameof(PageSetup.Header) : nameof(PageSetup.EvenHeader));
        // The first page may have an even number, and then it has what such pages have, unless it has something of its own.
        var isEven = first && (setup.FirstNumber ?? 1) % 2 == 0;
        if (first) Edge(false, "first", setup.FirstHeader ?? (isEven ? setup.EvenHeader : null) ?? setup.Header, setup.FirstHeader is not null ? nameof(PageSetup.FirstHeader) : isEven && setup.EvenHeader is not null ? nameof(PageSetup.EvenHeader) : nameof(PageSetup.Header));
        Edge(true, "default", setup.Footer, nameof(PageSetup.Footer));
        if (_even) Edge(true, "even", setup.EvenFooter ?? setup.Footer, setup.EvenFooter is null ? nameof(PageSetup.Footer) : nameof(PageSetup.EvenFooter));
        if (first) Edge(true, "first", setup.FirstFooter ?? (isEven ? setup.EvenFooter : null) ?? setup.Footer, setup.FirstFooter is not null ? nameof(PageSetup.FirstFooter) : isEven && setup.EvenFooter is not null ? nameof(PageSetup.EvenFooter) : nameof(PageSetup.Footer));
        return found;

        void Edge(bool footer, string kind, Block? block, string name)
        {
            var watermark = !footer && setup.Watermark is { Text.Length: > 0 } mark ? mark : null;
            var behind = footer ? null : kind == "first" ? setup.FirstBackground ?? setup.Background : setup.Background;
            var under = behind is not null && Flow.CanLieUnder(behind) ? (behind, setup.Width, setup.Height) : ((Block, double, double)?)null;
            // A section without a header goes on with the one before it, so after one that has it, it has to be given an empty one.
            if (block is not null || watermark is not null || under is not null) _ = footer ? _footers = true : _headers = true;
            else if (!(footer ? _footers : _headers)) return;
            var element = footer ? "ftr" : "hdr";
            if (!_edges.TryGetValue((block, footer, width, setup.Gap, watermark, under), out var id))
            {
                var file = $"{(footer ? "footer" : "header")}{_edges.Count + 1}.xml";
                var part = Add("word/" + file, Kinds + (footer ? "footer+xml" : "header+xml"));
                part.Root(element, ("r", Names.Relation), ("wp", Names.InText), ("a", Names.Drawing), ("pic", Names.Picture), ("v", Names.Vml), ("o", Names.Office));
                _path.Add(new($"{where}.{name}"));
                var flow = new Flow(_shared, part, footer);
                flow.Edge(block, new(_around, _shared.Style(footer ? "footer" : "header", _around.Style, 0), width, setup.Height - setup.Margins.Down), setup.Gap, watermark, under);
                _path.Clear();
                part.End();
                _edges[(block, footer, width, setup.Gap, watermark, under)] = id = main.Refer(Relation + (footer ? "footer" : "header"), file);
            }
            found.Add((footer ? "footerReference" : "headerReference", kind, id));
        }
    }

    /// <param name="part">Where to write.</param>
    /// <param name="setup">The paper.</param>
    /// <param name="side">The side it has to begin on.</param>
    /// <param name="references">Its headers and footers. Without any it has those of the section before.</param>
    /// <param name="first">Whether the first page has its own.</param>
    /// <param name="goesOn">Whether it starts on the page on which the section before ends.</param>
    /// <param name="columns">The columns, if it has them.</param>
    /// <param name="each">How wide each of them is.</param>
    /// <param name="anew">Whether notes are counted from 1 again.</param>
    private void WriteSection(Part part, PageSetup setup, PageSide? side, List<(string Element, string Kind, string Id)> references, bool first, bool goesOn, MultiColumn? columns, double each, bool anew)
    {
        if (setup.Width > Lengths.Most || setup.Height > Lengths.Most) _shared.Notes.Add(DocxChangeKind.Size, "The paper is larger than 22 inches, the most that Word can have.");
        if (_mirrored && !setup.Mirrored && setup.Margins.Left != setup.Margins.Right)
            _shared.Notes.Add(DocxChangeKind.Margins, "The margins change places on pages with an even number, because Word does that in the whole document or not at all.");
        part.Start("sectPr");
        foreach (var (element, kind, id) in references)
        {
            part.Start(element);
            part.With("type", kind);
            part.Xml.WriteAttributeString("r", "id", Names.Relation, id);
            part.End();
        }
        if (anew && _shared.Footnotes.Any)
        {
            part.Start("footnotePr");
            part.Value("numRestart", "eachSect");
            part.End();
        }
        part.Value("type", goesOn ? "continuous" : side switch { PageSide.Right => "oddPage", PageSide.Left => "evenPage", _ => "nextPage" });
        part.Start("pgSz");
        part.With("w", Lengths.Twips(setup.Width)).With("h", Lengths.Twips(setup.Height));
        if (setup.Width > setup.Height) part.With("orient", "landscape");
        part.End();
        part.Start("pgMar");
        // Header and footer start at the margins, as in the PDF, and Word moves the text out of their way by itself.
        int top = Lengths.Twips(setup.Margins.Top), bottom = Lengths.Twips(setup.Margins.Bottom);
        part.With("top", top).With("right", Lengths.Twips(setup.Margins.Right)).With("bottom", bottom).With("left", Lengths.Twips(setup.Margins.Left)).With("header", top).With("footer", bottom).With("gutter", 0);
        part.End();
        if (setup.Numbers != NumberStyle.Arabic || setup.FirstNumber is not null)
        {
            part.Start("pgNumType");
            if (setup.Numbers != NumberStyle.Arabic) part.With("fmt", setup.Numbers switch { NumberStyle.LowerRoman => "lowerRoman", NumberStyle.UpperRoman => "upperRoman", NumberStyle.LowerLetter => "lowerLetter", _ => "upperLetter" });
            if (setup.FirstNumber is { } number && !goesOn) part.With("start", number);
            part.End();
        }
        if (columns is not null)
        {
            part.Start("cols");
            part.With("num", columns.Count).With("space", Lengths.Twips((setup.Width - setup.Margins.Across - each * columns.Count) / (columns.Count - 1)));
            if (columns.Line is { Width: > 0 }) part.With("sep", 1);
            part.End();
        }
        if (first) part.Empty("titlePg");
        part.End();
    }

    /// <param name="part">Where to write.</param>
    /// <param name="divides">Whether long words are divided at the ends of lines, except in paragraphs that say otherwise.</param>
    /// <param name="guesses">Whether Word has to find the numbers of pages when it opens the file. It asks whoever opens it, so this is for when they are not known.</param>
    /// <param name="notes">Whether there are notes at the bottom of pages.</param>
    /// <param name="even">Whether pages with an even number have headers and footers of their own.</param>
    /// <param name="mirrored">Whether the margins change places on them.</param>
    /// <param name="tracks">Whether Word goes on marking changes.</param>
    private static void Settings(Part part, bool divides, bool guesses, bool notes, bool even, bool mirrored, bool tracks)
    {
        part.Root("settings");
        if (mirrored) part.Empty("mirrorMargins");
        if (tracks) part.Empty("trackRevisions");
        part.Value("defaultTabStop", 720);
        if (divides)
        {
            part.Empty("autoHyphenation");
            part.Value("consecutiveHyphenLimit", 2); // as in Druk
        }
        if (even) part.Empty("evenAndOddHeaders");
        part.Value("characterSpacingControl", "doNotCompress");
        if (guesses) part.Empty("updateFields");
        if (notes)
        {
            part.Start("footnotePr");
            for (var id = -1; id < 1; id++)
            {
                part.Start("footnote");
                part.With("id", id);
                part.End();
            }
            part.End();
        }
        part.Start("compat");
        part.Empty("doNotExpandShiftReturn"); // the line before a forced end is not stretched from edge to edge
        part.Empty("doNotUseHTMLParagraphAutoSpacing"); // the room below a paragraph and that above the next one are both there, and not only the larger
        part.Start("compatSetting"); // without it Word opens the file as one from 2007 and lays tables out by the rules of that time
        part.With("name", "compatibilityMode").With("uri", "http://schemas.microsoft.com/office/word").With("val", 15);
        part.End();
        part.End();
        part.End();
    }

    private byte[] Pack(Part main, CancellationToken ct)
    {
        var core = Add("docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
        Properties(core);
        var app = Add("docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
        app.Xml.WriteStartElement("Properties", "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties");
        app.Xml.WriteElementString("Application", Words.InAttribute(_document.Creator) is { Length: > 0 } creator ? creator : Metadata.Producer);
        app.End();
        (string Name, string? Value)[] said = [("DigitalSourceType", Metadata.SourceType(_document.Origin)), ("AISystemUsed", Words.InAttribute(_document.AISystem))];
        var custom = Array.Exists(said, one => one.Value is { Length: > 0 }) ? Add("docProps/custom.xml", "application/vnd.openxmlformats-officedocument.custom-properties+xml") : null;
        if (custom is not null) Own(custom, said);

        var types = new Part("[Content_Types].xml", "", _allowance);
        types.Xml.WriteStartElement("Types", Names.Types);
        var kinds = _shared.Pictures.Exists(one => one.Sketch is not null) ? (ReadOnlySpan<(string, string)>)[("svg", "image/svg+xml")] : [];
        foreach (var (ending, type) in (ReadOnlySpan<(string, string)>)[("rels", "application/vnd.openxmlformats-package.relationships+xml"), ("xml", "application/xml"), ("png", "image/png"), ("jpeg", "image/jpeg"), .. kinds])
        {
            types.Xml.WriteStartElement("Default", Names.Types);
            types.Xml.WriteAttributeString("Extension", ending);
            types.Xml.WriteAttributeString("ContentType", type);
            types.End();
        }
        foreach (var part in _parts)
        {
            types.Xml.WriteStartElement("Override", Names.Types);
            types.Xml.WriteAttributeString("PartName", "/" + part.Path);
            types.Xml.WriteAttributeString("ContentType", part.Type);
            types.End();
        }
        types.End();

        var zip = new ZipFile();
        zip.Add(types.Path, types.Finish());
        zip.Add("_rels/.rels", Relations([(Relation + "officeDocument", main.Path, false), ("http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", core.Path, false), (Relation + "extended-properties", app.Path, false), .. custom is null ? (ReadOnlySpan<(string, string, bool)>)[] : [(Relation + "custom-properties", custom.Path, false)]]));
        foreach (var part in _parts)
        {
            zip.Add(part.Path, part.Finish());
            if (part.Relations.Count > 0) zip.Add(part.Path.Replace("word/", "word/_rels/") + ".rels", Relations(part.Relations));
        }
        foreach (var (path, bytes, sketch) in _shared.Pictures)
        {
            ct.ThrowIfCancellationRequested();
            if (sketch is null)
            {
                zip.Add("word/" + path, bytes, pack: false); // packed already
                continue;
            }
            var (outlines, pixels) = sketch.Make(_shared);
            _allowance.Take(outlines.Length);
            zip.Add($"word/{path}.svg", outlines);
            zip.Add($"word/{path}.png", pixels, pack: false);
        }
        return zip.Finish();
    }

    private ReadOnlySpan<byte> Relations(IReadOnlyList<(string Kind, string Target, bool Outside)> all)
    {
        var part = new Part("", "", _allowance);
        part.Xml.WriteStartElement("Relationships", Names.Relations);
        for (var i = 0; i < all.Count; i++)
        {
            part.Xml.WriteStartElement("Relationship", Names.Relations);
            part.Xml.WriteAttributeString("Id", $"rId{i + 1}");
            part.Xml.WriteAttributeString("Type", all[i].Kind);
            part.Xml.WriteAttributeString("Target", all[i].Target);
            if (all[i].Outside) part.Xml.WriteAttributeString("TargetMode", "External");
            part.End();
        }
        part.End();
        return part.Finish();
    }

    /// <summary>Properties that Word has no names for. It shows them among the custom ones of the file. Those without a value are left out.</summary>
    private static void Own(Part part, ReadOnlySpan<(string Name, string? Value)> properties)
    {
        const string Types = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes", Space = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
        part.Xml.WriteStartElement("Properties", Space);
        part.Xml.WriteAttributeString("xmlns", "vt", null, Types);
        var number = 2; // the first that is free by the standard
        foreach (var (name, value) in properties)
        {
            if (value is not { Length: > 0 }) continue;
            part.Xml.WriteStartElement("property", Space);
            part.Xml.WriteAttributeString("fmtid", "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}");
            part.Xml.WriteAttributeString("pid", (number++).ToString(System.Globalization.CultureInfo.InvariantCulture));
            part.Xml.WriteAttributeString("name", name);
            part.Xml.WriteElementString("vt", "lpwstr", Types, value);
            part.End();
        }
        part.End();
    }

    private void Properties(Part part)
    {
        const string Dublin = "http://purl.org/dc/elements/1.1/", Terms = "http://purl.org/dc/terms/", Schema = "http://www.w3.org/2001/XMLSchema-instance";
        part.Xml.WriteStartElement("cp", "coreProperties", Names.CoreProperties);
        part.Xml.WriteAttributeString("xmlns", "dc", null, Dublin);
        part.Xml.WriteAttributeString("xmlns", "dcterms", null, Terms);
        part.Xml.WriteAttributeString("xmlns", "xsi", null, Schema);
        Property("dc", "title", Dublin, _document.Title);
        Property("dc", "subject", Dublin, _document.Subject);
        Property("dc", "creator", Dublin, _document.Author);
        Property("cp", "keywords", Names.CoreProperties, _document.Keywords);
        if (_document.Created is { } created)
            foreach (var name in (ReadOnlySpan<string>)["created", "modified"])
            {
                part.Xml.WriteStartElement("dcterms", name, Terms);
                part.Xml.WriteAttributeString("xsi", "type", Schema, "dcterms:W3CDTF");
                part.Xml.WriteString(created.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
                part.End();
            }
        part.End();

        void Property(string prefix, string name, string space, string? value)
        {
            if (Words.InAttribute(value) is { Length: > 0 } text) part.Xml.WriteElementString(prefix, name, space, text);
        }
    }
}
