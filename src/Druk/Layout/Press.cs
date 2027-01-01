using System.Globalization;
using System.Text;
using Druk.Pdf;
using Druk.Typography;
using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>Prints a document: lays it out, divides it into pages, draws them and writes the file.</summary>
internal sealed class Press
{
    /// <summary>What a document that says nothing looks like.</summary>
    public static readonly TextStyle Plain = new() { Size = 10, Bold = false, Italic = false, Colour = Colour.Black, LineHeight = 1.15, LetterSpacing = 0, Underline = false, Strike = false, Rise = 0 };

    /// <summary>Blocks from one <see cref="PageBreak"/> to the next, laid out for their paper.</summary>
    /// <param name="Setup">The paper.</param>
    /// <param name="Where">Where in the document it stands.</param>
    /// <param name="Number">The number of the first page, unless pages are counted on.</param>
    /// <param name="Side">The side it has to begin on.</param>
    /// <param name="Body">The blocks.</param>
    /// <param name="Part">Which of the documents in this one it belongs to, from 0.</param>
    private sealed record Section(PageSetup Setup, string Where, int? Number, PageSide? Side, Box Body, int Part);

    private sealed record Page(PageSetup Setup, int Number, Box? Header, Box? Footer, double Top, Box Body, Box? Notes, double Bottom)
    {
        /// <summary>The number as it is written.</summary>
        public string Label => Chapters.Write(Number, Setup.Numbers);

        /// <summary>The document in this one that it belongs to, or -1 when it is only there to make the next one begin on the other side.</summary>
        public int Part { get; init; }

        /// <summary>What lies under all of it, and where.</summary>
        public (Box Box, double Left, double Top)? Under { get; init; }

        /// <summary>The margin on the left.</summary>
        public double Left => Setup.Mirrored && Number % 2 == 0 ? Setup.Margins.Right : Setup.Margins.Left;
    }

    /// <summary>One object, however many others say the same.</summary>
    private readonly struct Same(Block block) : IEquatable<Same>
    {
        private readonly Block _block = block;

        public bool Equals(Same other) => ReferenceEquals(_block, other._block);

        public override bool Equals(object? other) => other is Same same && Equals(same);

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_block);
    }

    private readonly Document _document;
    private readonly PdfOptions _options;
    private readonly Resources _resources = new();
    private readonly Effort _effort;
    private readonly Shaper _shaper;
    private readonly Builder _builder;
    private readonly Builder.Around _around;
    private readonly Structure? _structure; // when the file has tags
    private readonly Dictionary<Block, (double Width, Box Box)> _same = new(ReferenceEqualityComparer.Instance); // headers and footers that say the same on every page
    private readonly Dictionary<(Same Block, double Width, double Height), (Box Box, double Left, double Top)> _under = []; // and what lies under pages and says the same
    private readonly ByteWriter _operations = new(16_384); // of one page after another
    private readonly List<RefusedException> _mistakes = [];
    private readonly Drawn? _drawn; // when somebody makes something else of the pages than a file
    private bool _counted; // whether a header or a footer says how many pages there are

    private Press(Document document, PdfOptions options, CancellationToken ct, string? lost = null, Drawn? drawn = null)
    {
        (_document, _options, _drawn) = (document, options, drawn);
        var effort = _effort = new Effort(options.MaxPages, ct);
        if (options.IsAccessible) _structure = new();
        _shaper = new(document, _resources, options, effort, _structure is not null) { Lost = lost };
        _builder = new(document, _shaper, effort) { ShowBlocks = options.ShowBlocks };
        // A program that filled the document in may have left out what should always be there.
        var style = document.Style ?? new();
        var font = style.Font ?? document.Font ?? throw new RefusedException(DocumentRejection.MissingFont, "The document has no typeface.");
        _around = new(Shaper.Combine(style with { Font = font }, Plain), Align.Left);
    }

    /// <param name="document">The document.</param>
    /// <param name="options">How to write it.</param>
    /// <param name="ct">Stops the work.</param>
    /// <param name="drawn">Takes the pages as they are drawn. Then there is no file, but everything is checked and refused as if there were.</param>
    public static PdfResult Print(Document document, PdfOptions options, CancellationToken ct, Drawn? drawn = null)
    {
        try
        {
            return new Press(document, options, ct, drawn: drawn).Print(ct);
        }
        catch (RefusedException refusal)
        {
            return Say(refusal) with { Others = Fixed<PdfResult.Rejected>.Of([.. refusal.Others.Select(Say)]) };
        }
        catch (DamagedFontException damage)
        {
            return new PdfResult.Rejected(DocumentRejection.DamagedFont, damage.Message);
        }

        static PdfResult.Rejected Say(RefusedException refusal) => new(refusal.Reason, refusal.Message) { Where = refusal.Where };
    }

    /// <summary>
    /// The pages that every <see cref="PageOf"/> and every list of contents speak of, for whoever writes the document as something else than a PDF. A character that
    /// no font has does not stand in the way. Nothing when the document cannot be printed.
    /// </summary>
    public static Dictionary<string, (string Number, NumberStyle Style)>? PagesOf(Document document, int most, CancellationToken ct)
    {
        try
        {
            var press = new Press(document, new() { MaxPages = most, Replacement = new('?') }, ct);
            var pages = press.Settle(ct);
            return press._shaper.Places.Where(place => place.Value.Page > 0).ToDictionary(place => place.Key, place => (place.Value.Number, pages[place.Value.Page - 1].Setup.Numbers), StringComparer.Ordinal);
        }
        catch (Exception problem) when (problem is RefusedException or DamagedFontException)
        {
            return null;
        }
    }

    private PdfResult.Done Print(CancellationToken ct)
    {
        if (!Enum.IsDefined(_options.Standard)) throw new RefusedException(DocumentRejection.WrongNumber, $"There is no standard {_options.Standard}.");
        if (!Enum.IsDefined(_document.Origin)) throw new RefusedException(DocumentRejection.WrongNumber, $"There is no origin of a document called {_document.Origin}.");
        if (_options.Password is { } password)
        {
            if (_options.Standard != PdfStandard.Pdf17) throw new RefusedException(DocumentRejection.WrongPassword, $"{_options.Standard} is meant to be read for ever, so it allows no password. Leave out {nameof(PdfOptions)}.{nameof(PdfOptions.Password)} or the standard.");
            if (Encryption.Refuses(password) is { } reason) throw new RefusedException(DocumentRejection.WrongPassword, reason);
            if (OperatingSystem.IsBrowser()) throw new RefusedException(DocumentRejection.WrongPassword, "A browser gives programs no AES, so a file with a password cannot be made there.");
        }
        if (_structure is not null) CheckAccessible();
        var pages = Settle(ct);
        var file = new PdfFile(_options.Password);
        int catalogue = file.Reserve(), tree = file.Reserve(), resources = file.Reserve();
        var numbers = new int[pages.Count];
        for (var i = 0; i < numbers.Length; i++) numbers[i] = file.Reserve();

        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        var repeated = new Dictionary<string, int>(StringComparer.Ordinal); // blocks of headers and footers and the page where each was seen first
        var stands = new Dictionary<string, List<Area>>(StringComparer.Ordinal);
        var targets = new Dictionary<string, (int Page, string Place)>(StringComparer.Ordinal);
        var drawn = new HashSet<Box>(ReferenceEqualityComparer.Instance); // the header of a table comes back on every page, and starts where it is seen first
        var bookmarks = new List<(int Level, string Title, string Target)>();
        var links = new List<(int Page, Painter Painter, string Dictionary)>();
        for (var i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var page = pages[i];
            var (painter, edges) = Draw(page);
            var content = _drawn is null ? file.AddStream("", painter.Operations) : 0;
            _drawn?.Sheets.Add(new(page.Setup, painter.Operations.ToArray(), painter.Links, painter.Marked, painter.Remarks));
            for (var j = 0; j < painter.Marked.Count; j++)
            {
                var (box, left, top) = painter.Marked[j];
                var marks = box.Marks!;
                if (j >= edges && !drawn.Add(box)) continue;
                if (marks.GoesOn)
                {
                    if (marks.Id is not null && stands.TryGetValue(marks.Id, out var pieces)) pieces.Add(new(i + 1, left, top, marks.Width, box.Height));
                    continue;
                }
                var target = (i, $"[{numbers[i]} 0 R /XYZ null {PdfFile.Number(page.Setup.Height - Math.Max(0, top - 6))} null]");
                if (marks.Note > 0) targets.TryAdd(Builder.NameOfNote(marks.Note), target);
                if (marks.Heading > 0 && _shaper.Places.Count > 0) targets[Builder.NameOf(marks.Heading)] = target;
                if (marks.Bookmark is { Title.Length: > 0 } bookmark && j >= edges) bookmarks.Add((bookmark.Level, bookmark.Title, target.Item2));
                if (marks.Id is not { } id || j < edges && repeated.GetValueOrDefault(id, i) != i) continue;
                if (j < edges) repeated[id] = i;
                if (!places.TryAdd(id, i + 1)) throw new RefusedException(DocumentRejection.WrongLink, $"Two blocks have the Id '{id}'.");
                targets[id] = target;
                stands[id] = [new(i + 1, left, top, marks.Width, box.Height)];
            }
            links.Add((i, painter, $"<</Type /Page /Parent {tree} 0 R /MediaBox [0 0 {PdfFile.Number(page.Setup.Width)} {PdfFile.Number(page.Setup.Height)}] /Resources {resources} 0 R /Contents {content} 0 R" +
                (painter.Transparent ? " /Group <</S /Transparency /CS /DeviceRGB>>" : "") + (_structure is null ? "" : $" /StructParents {i} /Tabs /S")));
        }
        foreach (var (page, painter, dictionary) in links) file.Set(numbers[page], dictionary + Annotations(file, painter, targets, page, pages[page].Setup.Height, ct) + ">>");
        file.Set(tree, $"<</Type /Pages /Count {numbers.Length} /Kids [{string.Join(' ', numbers.Select(number => $"{number} 0 R"))}]>>");
        if (_drawn is null) _resources.Write(file, resources);
        else foreach (var (name, target) in targets) _drawn.Targets[name] = target.Page;

        var root = new StringBuilder($"<</Type /Catalog /Pages {tree} 0 R");
        if (!string.IsNullOrEmpty(_document.Language)) root.Append(" /Lang ").Append(PdfFile.TextString(_document.Language));
        if (!string.IsNullOrEmpty(_document.Title)) root.Append(" /ViewerPreferences <</DisplayDocTitle true>>");
        if (bookmarks.Count > 0) root.Append(" /Outlines ").Append(Outlines(file, bookmarks)).Append(_options.ShowBookmarks ? " 0 R /PageMode /UseOutlines" : " 0 R");
        if (_options.Standard != PdfStandard.Pdf17)
        {
            var profile = file.AddStream("/N 3", SrgbProfile.Bytes);
            root.Append($" /OutputIntents [<</Type /OutputIntent /S /GTS_PDFA1 /OutputConditionIdentifier (sRGB IEC61966-2.1) /Info (sRGB IEC61966-2.1) /DestOutputProfile {profile} 0 R>>]");
        }
        if (_structure is not null) root.Append(_structure.Write(file, numbers, ct));
        root.Append(Labels(pages));
        root.Append(Attachments.Write(file, _document, _options.Standard));
        if (file.IsProtected) root.Append(" /Extensions <</ADBE <</BaseVersion /1.7 /ExtensionLevel 8>>>>"); // what programs from before PDF 2.0 call this encryption
        root.Append(" /Metadata ").Append(file.AddStream("/Type /Metadata /Subtype /XML", Metadata.Xmp(_document, _options), pack: false)).Append(" 0 R>>");
        file.Set(catalogue, root.ToString());
        var info = file.Add(Metadata.Info(_document));
        if (_drawn is not null) (_drawn.Resources, _drawn.NeedsAll) = (_resources, _counted || _shaper.Places.Count > 0);
        return new(_drawn is null ? file.Finish(catalogue, info) : [], pages.Count)
        {
            Places = places,
            Replaced = [.. _shaper.Replaced],
            Areas = stands.ToDictionary(pair => pair.Key, IReadOnlyList<Area> (pair) => pair.Value.AsReadOnly(), StringComparer.Ordinal),
            Shortened = [.. _builder.Shortened.Distinct()], // a footer that comes back on every page is one place
        };
    }

    /// <summary>What a document has to say about itself before anybody can hear it.</summary>
    private void CheckAccessible()
    {
        if (string.IsNullOrWhiteSpace(Metadata.Clean(_document.Title))) Missing(nameof(Document.Title), "has no title, and that is what somebody who cannot see it hears first");
        var language = _document.Language;
        if (string.IsNullOrEmpty(language))
        {
            Missing(nameof(Document.Language), "does not say in what language it is, so nobody knows how to read it aloud");
            return;
        }
        if (!LineRules.IsLanguage(language)) Missing(nameof(Document.Language), $"is in '{language}', which is not a language, such as pl or en-GB");

        void Missing(string where, string what)
        {
            var refused = new RefusedException(DocumentRejection.NotAccessible, $"The document {what}.");
            refused.In(where);
            _mistakes.Add(refused);
        }
    }

    /// <summary>The refusal of a target that nothing has as its name. Which block points to it was not written down, so the document is laid out once more, to be refused when it comes to that.</summary>
    private RefusedException Lost(string target, CancellationToken ct)
    {
        new Press(_document, _options, ct, target).Paginate(ct);
        return Shaper.LeadsNowhere(target); // only when the marker of a list says something else each time it is asked
    }

    /// <summary>
    /// Divides the document into pages, again and again until every <see cref="PageOf"/> says the page on which its block really is: a longer number may move the
    /// very block it speaks of. Almost always the second time is the last.
    /// </summary>
    private List<Page> Settle(CancellationToken ct)
    {
        const int Free = 4, Most = 12;
        for (var round = 1; ; round++)
        {
            var pages = Paginate(ct);
            if (_shaper.Places.Count == 0) return pages;
            var found = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < pages.Count; i++)
            {
                pages[i].Under?.Box.Visit(See);
                pages[i].Header?.Visit(See);
                pages[i].Footer?.Visit(See);
                pages[i].Body.Visit(See);

                void See(Box box)
                {
                    if (box.Id is { } id) found.TryAdd(id, i + 1);
                    if (box.Marks is { Heading: > 0 and var heading }) found.TryAdd(Builder.NameOf(heading), i + 1);
                }
            }
            var settled = true;
            foreach (var (id, known) in _shaper.Places.ToArray())
            {
                if (!found.TryGetValue(id, out var page)) throw Lost("#" + id, ct);
                var number = pages[page - 1].Label;
                settled &= page == known.Page && number == known.Number;
                // From some point on a number never gets shorter, so two answers cannot take turns for ever.
                _shaper.Places[id] = (page, number, round < Free ? 1 : Math.Max(known.Length, number.Length));
            }
            if (settled) return pages;
            if (round == Most) throw new RefusedException(DocumentRejection.TooLarge, "The pages that the text speaks of move with every number it says.");
            _effort.Restart();
            _builder.Restart();
            _same.Clear();
            _under.Clear();
            _counted = false;
        }
    }

    private List<Page> Paginate(CancellationToken ct)
    {
        _builder.Parent = _structure?.Restart();
        _builder.Headings = 0;
        _builder.Shortened.Clear();
        _builder.Mistakes = _mistakes;
        List<Section> sections = [];
        try
        {
            sections = Sections();
        }
        catch (RefusedException last) when (_mistakes.Count > 0) // one too many
        {
            _mistakes.Add(last);
        }
        _builder.Mistakes = null;
        if (_builder.Doubt is { } doubt && !_mistakes.Exists(mistake => mistake.Where == doubt.Where && mistake.Message == doubt.Message)) _mistakes.Insert(0, doubt);
        if (_mistakes.Count > 0)
        {
            _mistakes[0].Others = _mistakes[1..];
            throw _mistakes[0];
        }
        _builder.Parent = null; // headers and footers are not read
        _builder.Headings = -1;
        // How high a header is may depend on the number of all the pages, which depends on how high it is. So they are counted until the answer stays the
        // same. Room once given to a header is not taken back, or two answers could take turns for ever. It is given to a page of one section, counted
        // from where that begins: when there are more pages before it in the next round, it has the same headers as in this one.
        var room = new Dictionary<(int Page, int Section), (double Above, double Below)>();
        var counts = new int[sections[^1].Part + 1];
        Array.Fill(counts, 1);
        var pages = Divide(sections, counts, room, ct);
        if (!_counted || Same()) return pages;
        room.Clear();
        for (var i = 0; i < 10; i++)
        {
            counts = Counted();
            pages = Divide(sections, counts, room, ct);
            if (Same()) return pages;
        }
        throw new RefusedException(DocumentRejection.TooLarge, "The header or the footer grows with every page, because it says how many there are.");

        bool Same() => Counted().AsSpan().SequenceEqual(counts);

        int[] Counted()
        {
            var found = new int[counts.Length];
            foreach (var page in pages) if (page.Part >= 0) found[page.Part]++;
            return found;
        }
    }

    private List<Section> Sections()
    {
        var sections = new List<Section>();
        var (setup, where) = (_document.Page ?? new(), nameof(Document.Page));
        string? id = null;
        var (starts, anew, part) = (true, false, 0);
        PageSide? side = null;
        for (var from = 0; ;)
        {
            Check(setup.Width, "The width of the paper", 3);
            Check(setup.Height, "The height of the paper", 3);
            Builder.CheckSides(setup.Margins, "The margin of the page");
            Check(setup.Gap, nameof(PageSetup.Gap));
            CheckNumbers(setup);
            var width = setup.Width - setup.Margins.Across;
            if (width <= 0 || setup.Height <= setup.Margins.Down) throw new RefusedException(DocumentRejection.TooLarge, "The margins leave no room on the page.");
            _builder.NoteWidth = width;
            var to = from;
            while (to < _document.Body.Count && _document.Body[to] is not PageBreak) to++;
            _shaper.Chapters.Letter = part;
            var body = _builder.Stack(_document.Body, nameof(Document.Body), from, to, width, _around, Check(_document.Gap, nameof(Document.Gap)));
            if (id is not null) body.Marks = new(id, width);
            sections.Add(new(setup, where, anew ? setup.FirstNumber ?? 1 : starts ? setup.FirstNumber : null, side, body, part));
            if (to == _document.Body.Count) return sections;
            var next = (PageBreak)_document.Body[to];
            (id, side) = (next.Id, next.Side);
            CheckSide(next, next.Page ?? setup, to);
            (starts, anew) = (next.Page is not null, next.StartsAnew);
            if (anew)
            {
                part++;
                _builder.Forget(); // a note has another number in the next letter
            }
            if (next.Page is not null) (setup, where) = (next.Page, $"{nameof(Document.Body)}[{to}].{nameof(PageBreak.Page)}");
            from = to + 1;
        }
    }

    public static void CheckNumbers(PageSetup setup)
    {
        if (!Enum.IsDefined(setup.Numbers)) throw new RefusedException(DocumentRejection.WrongNumber, $"There is no way to write numbers called {setup.Numbers}.");
        if (setup.FirstNumber is { } number) Check(number, nameof(PageSetup.FirstNumber), 1, 1_000_000);
    }

    public static void CheckSide(PageBreak next, PageSetup setup, int at)
    {
        if (next.Side is not { } side) return;
        RefusedException? wrong = null;
        if (!Enum.IsDefined(side)) wrong = new(DocumentRejection.WrongNumber, $"There is no side of a book called {side}.");
        else if ((next.StartsAnew ? setup.FirstNumber ?? 1 : next.Page?.FirstNumber) is { } number && number % 2 == 0 == (side == PageSide.Right))
            wrong = new(DocumentRejection.WrongNumber, $"The page has to be on the {(side == PageSide.Right ? "right, where numbers are odd" : "left, where numbers are even")}, but its first number is {number}.");
        if (wrong is null) return;
        wrong.In($"{nameof(Document.Body)}[{at}]");
        throw wrong;
    }

    /// <summary>Tells the reader how the pages are numbered, when that is not from 1 up.</summary>
    private static string Labels(List<Page> pages)
    {
        if (!pages.Index().Any(page => page.Item.Setup.Numbers != NumberStyle.Arabic || page.Item.Setup.FirstNumber is not null || page.Item.Number != page.Index + 1)) return "";
        var text = new StringBuilder(" /PageLabels <</Nums [");
        for (var i = 0; i < pages.Count; i++)
        {
            var (style, number) = (pages[i].Setup.Numbers, pages[i].Number);
            if (i > 0 && style == pages[i - 1].Setup.Numbers && number == pages[i - 1].Number + 1) continue;
            text.Append(CultureInfo.InvariantCulture, $"{i} <</S /{style switch { NumberStyle.LowerRoman => "r", NumberStyle.UpperRoman => "R", NumberStyle.LowerLetter => "a", NumberStyle.UpperLetter => "A", _ => "D" }}{(number == 1 ? "" : $" /St {number}")}>> ");
        }
        return text.Append("]>>").ToString();
    }

    /// <summary>Divides the document into pages whose headers say that there are <paramref name="counts"/> of them, in each of its parts.</summary>
    private List<Page> Divide(List<Section> sections, int[] counts, Dictionary<(int Page, int Section), (double Above, double Below)> taken, CancellationToken ct)
    {
        var pages = new List<Page>();
        var titles = new string?[OnPage.Levels]; // of the sections that go on to the next page
        var past = new HashSet<int>(); // the headings on them
        var start = 0; // of the document in this one that the page belongs to
        var seen = -1; // how many pages have been looked through for them, or -1 until somebody asks
        foreach (var (section, (setup, where, from, side, body, part)) in sections.Index())
        {
            _shaper.Chapters.Letter = part;
            // Where the numbers begin anew, the last one says nothing of the side that the last page is on. That follows from the first page of the file.
            if (side is not null && pages.Count > 0 && pages[^1] is var last && (from is null ? last.Number : pages[0].Number + pages.Count - 1) % 2 != 0 == (side == PageSide.Right))
            {
                if (pages.Count >= _options.MaxPages) throw new RefusedException(DocumentRejection.TooManyPages, $"The document has over {_options.MaxPages} pages.");
                pages.Add(new(last.Setup.Watermark is null ? last.Setup : last.Setup with { Watermark = null }, last.Number + 1, null, null, last.Setup.Margins.Top, new SpaceBox(0), null, last.Setup.Margins.Bottom) { Part = part == last.Part ? part : -1 }); // nothing is on it
            }
            NoteBox[]? over = null; // what is left of the notes of the page before
            var begun = pages.Count;
            var number = from ?? (pages.Count == 0 ? 1 : pages[^1].Number + 1);
            for (Box? rest = body; rest is not null || over is not null;)
            {
                ct.ThrowIfCancellationRequested();
                if (pages.Count >= _options.MaxPages) throw new RefusedException(DocumentRejection.TooManyPages, $"The document has over {_options.MaxPages} pages.");
                var first = pages.Count == 0 || pages[^1].Part != part;
                if (seen >= 0) GoOn();
                if (first && pages.Count > 0)
                {
                    // No title goes on from one document to the next.
                    Array.Clear(titles);
                    start = pages.Count;
                }
                string?[] here = [.. titles, .. titles]; // of the sections that this page is about, as far as is known
                for (double? before = null; ;)
                {
                    var (asked, sure) = (false, seen >= 0);
                    var header = first && setup.FirstHeader is not null ? Edge(setup.FirstHeader, nameof(PageSetup.FirstHeader))
                        : number % 2 == 0 && setup.EvenHeader is not null ? Edge(setup.EvenHeader, nameof(PageSetup.EvenHeader)) : Edge(setup.Header, nameof(PageSetup.Header));
                    var footer = first && setup.FirstFooter is not null ? Edge(setup.FirstFooter, nameof(PageSetup.FirstFooter))
                        : number % 2 == 0 && setup.EvenFooter is not null ? Edge(setup.EvenFooter, nameof(PageSetup.EvenFooter)) : Edge(setup.Footer, nameof(PageSetup.Footer));
                    var under = first && setup.FirstBackground is not null ? Under(setup.FirstBackground, nameof(PageSetup.FirstBackground)) : Under(setup.Background, nameof(PageSetup.Background));
                    var (above, below) = (Room(header), Room(footer));
                    var given = taken.GetValueOrDefault((pages.Count - begun, section));
                    taken[(pages.Count - begun, section)] = (above, below) = (Math.Max(above, given.Above), Math.Max(below, given.Below));
                    var room = setup.Height - setup.Margins.Down - above - below;
                    if (room <= 0) throw new RefusedException(DocumentRejection.TooLarge, "Margins, header and footer leave no room on the page.");
                    var (now, left, notes, more) = Take(rest, room, over, setup.Width - setup.Margins.Across);
                    if (asked && room != before)
                    {
                        // What the page is about is known only now. When its titles take more room than was thought, less stands on it, and that is looked at again.
                        GoOn();
                        var found = Titles(now);
                        if (!sure || !found.AsSpan().SequenceEqual(here))
                        {
                            (here, before) = (found, room);
                            continue;
                        }
                    }
                    pages.Add(new(setup, number++, header, footer, setup.Margins.Top + above, now, notes, setup.Margins.Bottom + below) { Under = under, Part = part });
                    (rest, over) = (left, more);
                    break;

                    Box? Edge(Block? block, string name)
                    {
                        if (block is null) return null;
                        var width = setup.Width - setup.Margins.Across;
                        if (_same.TryGetValue(block, out var known) && known.Width == width) return known.Box;
                        var (box, same) = Make(name, () => _builder.Build(block, width, _around));
                        if (same) _same[block] = (width, box);
                        return box;
                    }

                    (Box Box, double Left, double Top)? Under(Block? block, string name)
                    {
                        if (block is null) return null;
                        var key = (new Same(block), setup.Width, setup.Height);
                        if (_under.TryGetValue(key, out var known)) return known;
                        var (made, same) = Make(name, () => _builder.Under(block, setup.Width, setup.Height, _around));
                        if (same) _under[key] = made;
                        return made;
                    }

                    // Makes something that may say what page it is on. The answer tells as well whether it is the same on every page.
                    (T Made, bool Same) Make<T>(string name, Func<T> make)
                    {
                        (_shaper.Page, _shaper.SaidNumber, _shaper.SaidCount, _shaper.SaidTitle) = (new(Chapters.Write(number, setup.Numbers), counts[part], here), false, false, false);
                        _builder.Way.Enter(where);
                        _builder.Way.Enter(name);
                        var made = make();
                        _builder.Way.Back(0);
                        _shaper.Page = null;
                        _counted |= _shaper.SaidCount;
                        asked |= _shaper.SaidTitle;
                        return (made, !_shaper.SaidNumber && !_shaper.SaidCount && !_shaper.SaidTitle);
                    }
                }

                double Room(Box? box) => box is { Height: > 0 } ? box.Height + setup.Gap : 0;
            }
        }
        return pages;

        // As much as goes on the page together with the notes that it speaks of. What is left of those goes to the next page.
        (Box Here, Box? After, Box? Notes, NoteBox[]? Over) Take(Box? rest, double room, NoteBox[]? over, double width)
        {
            if (rest is null) return WithNotes(new SpaceBox(0), null);
            var (here, left) = Cut(rest, room, true)!.Value;
            if (over is null && (!_shaper.HasNotes || Found(here).Count == 0)) return (here, left, null, null);
            var most = room * 0.6; // a note that takes more goes on on the next page
            if (Fits(here)) return WithNotes(here, left);
            // The less text there is, the fewer notes it speaks of, so there is room for both when the text leaves as much as all these notes take. How much more of it
            // there may be is found by trying.
            (Box Here, Box? After)? best = null, least = null;
            for (double low = room - Wanted(here), high = room, middle = low; high - low > 0.5; middle = (low + high) / 2)
            {
                if (Cut(rest, middle, false) is not { } cut) low = middle; // what cannot be divided needs more
                else if (Fits(cut.Here)) (best, low) = (cut, middle);
                else (least, high) = (cut, middle);
            }
            (here, left) = best ?? least ?? (here, left);
            return WithNotes(here, left);

            bool Fits(Box here) => here.Least + Wanted(here) <= room + 0.01;

            double Wanted(Box here)
            {
                var height = NotesBox.Around - 2;
                foreach (var note in Notes(here)) height += note.Height + 2;
                return height < NotesBox.Around ? 0 : Math.Min(most, height);
            }

            IEnumerable<NoteBox> Notes(Box here) => (over ?? []).Concat(Found(here).Where(number => over is null || !Array.Exists(over, note => note.Number == number)).Select(number => _builder.Note(number, width)));

            (Box, Box?, Box?, NoteBox[]?) WithNotes(Box here, Box? left)
            {
                var all = Notes(here).ToArray();
                if (all.Length == 0) return (here, left, null, null);
                double free = room - here.Least - NotesBox.Around + 0.01, used = -2;
                var printed = new List<Box>();
                NoteBox[]? more = null;
                foreach (var (index, note) in all.Index())
                {
                    if (used + 2 + note.Height <= free)
                    {
                        printed.Add(note);
                        used += 2 + note.Height;
                        continue;
                    }
                    more = all[index..];
                    if (note.Split(free - used - 2, rest is null && printed.Count == 0) is not { } cut) break;
                    printed.Add(cut.First);
                    more[0] = (NoteBox)cut.Rest;
                    break;
                }
                if (printed.Count == 0) return rest is null ? throw new RefusedException(DocumentRejection.TooLarge, $"There is no room for a line of a note on page {pages.Count + 1}.") : (here, left, null, more);
                var notes = new NotesBox(new ColumnBox([.. printed], 2), width);
                return (here.Shorten(room - notes.Height), left, notes, more);
            }
        }

        static List<int> Found(Box box)
        {
            var (found, known) = (new List<int>(), new HashSet<int>());
            box.Visit(inside => (inside as TextBox)?.FindNotes(found, known));
            return found;
        }

        // Without force only at places where nothing suffers, or not at all.
        (Box Here, Box? After)? Cut(Box rest, double room, bool force)
        {
            if (rest.Height <= room + 0.01) return (rest, null);
            if (rest.Least <= room + 0.01) return (rest.Shorten(room), null);
            if (rest.Split(room, force) is { } cut) return (cut.First, cut.Rest.Nothing ? null : cut.Rest);
            return force ? throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"Something on page {pages.Count + 1} cannot be divided and is higher than the {room:0} points there are.")) : null;
        }

        // Sees what the pages so far were about.
        void GoOn()
        {
            for (seen = Math.Max(seen, start); seen < pages.Count; seen++) pages[seen].Body.Visit(box => See(box, titles, null, past, true));
        }

        string?[] Titles(Box body)
        {
            var (first, last) = (titles.ToArray(), titles.ToArray());
            var own = new bool[first.Length];
            body.Visit(box =>
            {
                See(box, first, own, past, false);
                See(box, last, null, past, false);
            });
            return [.. first, .. last];
        }

        // In the end these are the titles that go on. Told which of them the page has of its own, it finds those the page is about, and the first of a level stays. A
        // heading in the header of a table comes back on the pages after it, and is no new one there.
        static void See(Box box, string?[] titles, bool[]? own, HashSet<int> past, bool done)
        {
            if (box.Marks is not { Bookmark: ({ } level, { Length: > 0 } title), GoesOn: false, Heading: var number }) return;
            if (number > 0 && (done ? !past.Add(number) : past.Contains(number)) || own?[level - 1] == true) return;
            for (var i = level; i < titles.Length; i++) if (own is null || !own[i]) titles[i] = null;
            if (own is not null) own[level - 1] = true;
            titles[level - 1] = title;
        }
    }

    /// <summary>Draws a page. The first so many of the blocks that start on it belong to the header and the footer.</summary>
    private (Painter Painter, int Edges) Draw(Page page)
    {
        var setup = page.Setup;
        _operations.Clear();
        _structure?.StartPage();
        var painter = new Painter(_resources, setup.Height, _operations, _structure) { ShowBlocks = _options.ShowBlocks };
        if (page.Under is var (behind, left, top)) painter.Aside(Painter.Repeated, () => painter.Place(behind, left, top));
        if (setup.Watermark is { Over: false } under) DrawWatermark(painter, setup, under);
        if (page.Header is { } header) painter.Aside(Painter.Header, () => painter.Place(header, page.Left, setup.Margins.Top));
        if (page.Footer is { } footer) painter.Aside(Painter.Footer, () => painter.Place(footer, page.Left, setup.Height - setup.Margins.Bottom - footer.Height));
        var edges = painter.Marked.Count;
        painter.Place(page.Body, page.Left, page.Top);
        if (page.Notes is { } notes) painter.Place(notes, page.Left, setup.Height - page.Bottom - notes.Height);
        if (setup.Watermark is { Over: true } over) DrawWatermark(painter, setup, over);
        painter.Finish();
        return (painter, edges);
    }

    private void DrawWatermark(Painter painter, PageSetup setup, Watermark watermark)
    {
        if (string.IsNullOrEmpty(watermark.Text)) return;
        var own = watermark.Style ?? new();
        var bold = (own.Font ?? _around.Style.Font!).Pick(true, own.Italic ?? _around.Style.Italic!.Value) is not null;
        var style = own.Over(new() { Size = 60, Bold = bold, Colour = Colour.Grey(228), LineHeight = 1 });
        var shape = _shaper.Shape([watermark.Text.ReplaceLineEndings(" ")], Shaper.Combine(style, _around.Style));
        var line = shape.Break(double.PositiveInfinity, 0, false)[0];
        double x = setup.Width / 2, y = setup.Height / 2;
        var angle = Check(watermark.Angle, "The angle of a watermark", -360, 360);
        painter.Aside(Painter.Watermark, () => painter.Turned(x, y, angle, () => shape.Draw(painter, line, Align.Left, x - line.Width / 2, y - line.Height / 2, line.Width)));
    }

    private string Annotations(PdfFile file, Painter painter, Dictionary<string, (int Page, string Place)> targets, int page, double height, CancellationToken ct)
    {
        if (painter.Links.Count + painter.Remarks.Count == 0) return "";
        var text = new StringBuilder(" /Annots [");
        foreach (var (area, lead, tag) in painter.Links)
        {
            var (target, said) = (lead.Target, lead.Text);
            string action;
            if (!target.StartsWith('#')) action = $"/A <</S /URI /URI {PdfFile.Literal(target)}>>";
            else if (targets.TryGetValue(target[1..], out var found)) action = "/Dest " + found.Place;
            else throw Lost(target, ct);
            var number = file.Reserve();
            if (tag is not null) action += $" /Contents {PdfFile.TextString(Short(said.Length > 0 ? said : target))}{_structure!.Annotate(tag, page, number)}";
            file.Set(number, $"<</Type /Annot /Subtype /Link /F 4 /Border [0 0 0] /Rect [{PdfFile.Number(area.Left)} {PdfFile.Number(height - area.Bottom)} {PdfFile.Number(area.Right)} {PdfFile.Number(height - area.Top)}] {action}>>");
            text.Append(number).Append(" 0 R ");
        }
        foreach (var (comment, tag, areas) in painter.Remarks) text.Append(Remark(file, comment, tag, areas, page, height)).Append(" 0 R ");
        return text.Append(']').ToString();

        static string Short(string said) => said.Length <= 300 ? said : said[..(char.IsHighSurrogate(said[299]) ? 299 : 300)] + "…";
    }

    /// <summary>
    /// A remark, as an annotation that highlights text (ISO 32000-1, 12.5.6.10). The colour is on the page already, so its own look is empty; without one a reader
    /// would make up its own, and PDF/A forbids that.
    /// </summary>
    private int Remark(PdfFile file, Comment comment, Tag? tag, List<Sides> areas, int page, double height)
    {
        var number = file.Reserve();
        if (_blank == 0) _blank = file.AddStream("/Type /XObject /Subtype /Form /BBox [0 0 1 1] /Resources <<>>", "\n"u8);
        var corners = new StringBuilder();
        double left = double.PositiveInfinity, top = left, right = 0, bottom = 0;
        foreach (var area in areas)
        {
            (left, top, right, bottom) = (Math.Min(left, area.Left), Math.Min(top, area.Top), Math.Max(right, area.Right), Math.Max(bottom, area.Bottom));
            foreach (var (x, y) in (ReadOnlySpan<(double, double)>)[(area.Left, area.Top), (area.Right, area.Top), (area.Left, area.Bottom), (area.Right, area.Bottom)])
                corners.Append(PdfFile.Number(x)).Append(' ').Append(PdfFile.Number(height - y)).Append(' ');
        }
        var colour = _document.Markup.Comment.Highlight ?? new(255, 224, 178);
        var said = new StringBuilder($"<</Type /Annot /Subtype /Highlight /F 4 /Rect [{PdfFile.Number(left)} {PdfFile.Number(height - bottom)} {PdfFile.Number(right)} {PdfFile.Number(height - top)}] /QuadPoints [{corners}]");
        said.Append($" /C [{PdfFile.Number(colour.Red / 255.0, 3)} {PdfFile.Number(colour.Green / 255.0, 3)} {PdfFile.Number(colour.Blue / 255.0, 3)}] /AP <</N {_blank} 0 R>> /Contents {PdfFile.TextString(comment.Text ?? "")}");
        if ((comment.Author ?? _document.Author) is { Length: > 0 } author) said.Append(" /T ").Append(PdfFile.TextString(author));
        if (comment.Time is { } time) said.Append(" /M ").Append(PdfFile.TextString(Metadata.Stamp(time)));
        if (tag is not null) said.Append(_structure!.Annotate(tag, page, number));
        file.Set(number, said.Append(">>").ToString());
        return number;
    }

    private int _blank; // the look of all remarks

    /// <summary>Bookmarks as a tree: each goes under the nearest one before it that is more important.</summary>
    private static int Outlines(PdfFile file, List<(int Level, string Title, string Target)> bookmarks)
    {
        var numbers = new int[bookmarks.Count + 1]; // the root and then the bookmarks
        for (var i = 0; i < numbers.Length; i++) numbers[i] = file.Reserve();
        var parents = new int[numbers.Length];
        var children = new List<int>[numbers.Length];
        for (var i = 0; i < children.Length; i++) children[i] = [];
        for (var i = 1; i < numbers.Length; i++)
        {
            var parent = i - 1;
            while (parent > 0 && bookmarks[parent - 1].Level >= bookmarks[i - 1].Level) parent = parents[parent];
            parents[i] = parent;
            children[parent].Add(i);
        }
        string Kin(int i) => children[i].Count == 0 ? "" : $" /First {numbers[children[i][0]]} 0 R /Last {numbers[children[i][^1]]} 0 R";
        file.Set(numbers[0], $"<</Type /Outlines{Kin(0)} /Count {children[0].Count}>>");
        for (var i = 0; i < numbers.Length; i++)
            for (var j = 0; j < children[i].Count; j++)
            {
                var child = children[i][j];
                var (_, title, target) = bookmarks[child - 1];
                file.Set(numbers[child], $"<</Title {PdfFile.TextString(title)} /Parent {numbers[i]} 0 R /Dest {target}" +
                    (j > 0 ? $" /Prev {numbers[children[i][j - 1]]} 0 R" : "") + (j + 1 < children[i].Count ? $" /Next {numbers[children[i][j + 1]]} 0 R" : "") +
                    Kin(child) + (children[child].Count > 0 ? $" /Count -{children[child].Count}" : "") + ">>");
            }
        return numbers[0];
    }
}
