using System.Text;
using Druk.Layout;
using Druk.Typography;

namespace Druk.Docx;

/// <summary>What a paragraph is like, beyond its text.</summary>
internal sealed class Look
{
    /// <summary>Room above, in points.</summary>
    public double Before { get; set; }

    /// <summary>Room below, in points.</summary>
    public double After { get; set; }

    public Align Align { get; set; }

    /// <summary>How much further the first line starts.</summary>
    public double First { get; set; }

    /// <summary>Whether it stays with the next one.</summary>
    public bool Next { get; set; }

    /// <summary>Whether all its lines stay together.</summary>
    public bool Whole { get; set; }

    /// <summary>Whether a single line may not stand alone on a page.</summary>
    public bool Widows { get; set; } = true;

    /// <summary>Whether it is the last of its section.</summary>
    public bool Last { get; set; }

    /// <summary>The level of the number that Word gives it, 0 for none although its style has one, or null when it is as the style says.</summary>
    public int? Counted { get; set; }

    /// <summary>The level of a heading, 10 for one that is not to be listed, or 0.</summary>
    public int Level { get; set; }

    /// <summary>The height of lines, 240 for the one the font asks for. Left out, it is that of the style.</summary>
    public int? Line { get; set; }

    /// <summary>The height of its one line in points, whatever stands in it.</summary>
    public double? Exact { get; set; }

    /// <summary>Its tab stops: the kind, the place in twentieths of a point, and what fills the room before it.</summary>
    public IReadOnlyList<(string Kind, int Place, string? Leader)> Tabs { get; set; } = [];

    /// <summary>Whether long words are divided at the ends of lines. Left out, it is as the style says.</summary>
    public bool? Divides { get; set; }

    /// <summary>Whether the whole paragraph came or went, its end included.</summary>
    public TextChange? Change { get; set; }
}

internal sealed partial class Flow
{
    /// <summary>A piece of text with one look, before it is divided by font.</summary>
    /// <param name="Text">The text.</param>
    /// <param name="Look">Its complete look.</param>
    /// <param name="Target">Where it leads.</param>
    private readonly record struct Piece(string Text, TextStyle Look, string? Target)
    {
        /// <summary>What Word is asked for to put there instead of the text.</summary>
        public string? Field { get; init; }

        /// <summary>What is still to be filled in there.</summary>
        public Blank? Blank { get; init; }

        /// <summary>The note whose number it is.</summary>
        public Footnote? Note { get; init; }

        /// <summary>A drawing that stands there instead of letters, and the look around it.</summary>
        public InlineDrawing? Drawing { get; init; }

        /// <summary>The picture that stands there.</summary>
        public InlineImage? Image { get; init; }

        /// <summary>Whether it takes all the room that is left in the line.</summary>
        public bool Leads { get; init; }

        /// <summary>Whether the target is the name of a bookmark.</summary>
        public bool IsInside { get; init; }
    }

    // Kept from one paragraph to the next.
    private readonly List<Piece> _pieces = [];
    private readonly StringBuilder _run = new();
    private bool[] _held = [];
    private Letters _under; // of the paragraph
    private int _open; // the first of the bookmarks that end with the paragraph
    private int _opened;

    private void Paragraph(Place place, Look look, IReadOnlyList<Inline> content, TextStyle style, Action? start = null)
    {
        _pieces.Clear();
        Flatten(content, style, null, 0);
        if (_pieces.Exists(piece => piece.Leads)) Lead(place, look, content, style);
        else if (place.LineUp is { } at) look.Tabs = [("decimal", Lengths.Twips(place.Left + at), null)]; // in a cell Word needs no tab to go there
        Write(place, look, style, start);
    }

    /// <summary>Writes a paragraph of the pieces found before.</summary>
    /// <param name="place">Where it stands.</param>
    /// <param name="look">What it is like.</param>
    /// <param name="style">The look of its text.</param>
    /// <param name="start">Writes what comes first in it.</param>
    private void Write(Place place, Look look, TextStyle style, Action? start)
    {
        look.Line ??= Styles.Line(style);
        look.Divides = style.Hyphenation is not null;
        look.Change = shared.Shaper.InNote ? null : style.Change; // the last paragraph of a note cannot go without the note
        shared.Divides |= look.Divides.Value;
        // Word gives a number the look of the end of the paragraph. Druk gives it the look of the list, which is the style.
        Open(place.Style, look, place, _mark?.Number is null ? shared.Letters(style) : null);
        start?.Invoke();
        Say(place);
        Write(_pieces, style, place.Style.Letters);
        Close();
    }

    /// <summary>
    /// Finds the tab stops for a paragraph with something in it that takes the room left in its line. The last of them in a line ends at the right edge. Before it
    /// there may be others, as in "Date ....... Signature .......", and those end where Druk would put them.
    /// </summary>
    private void Lead(Place place, Look look, IReadOnlyList<Inline> content, TextStyle style)
    {
        var marks = _pieces.Where(piece => piece.Leads).Select(piece => Leader(piece.Text[0])).ToArray();
        var stops = new List<(string, int, string?)>();
        var end = marks[^1];
        var same = true;
        var printed = Lines(content, style, place.Width, look.First);
        if (printed is var (shape, lines) && Count(shape.Glyphs) == marks.Length) // fewer when no font has the character
        {
            var (before, chosen) = (0, false);
            foreach (var line in lines)
            {
                var glyphs = shape.Glyphs[line.Start..line.End];
                var count = Count(glyphs);
                if (count == 0) continue;
                var here = new List<(string, int, string?)>();
                var each = Math.Max(0, place.Width - line.Indent - line.Width) / count;
                var x = place.Left + line.Indent;
                foreach (var glyph in glyphs)
                {
                    x += glyph.Advance + glyph.Kern;
                    if (glyph.Kind != GlyphKind.Leader) continue;
                    x += each;
                    if (here.Count < count - 1) here.Add(("left", Lengths.Twips(x), marks[before + here.Count]));
                }
                before += count;
                if (!chosen) (stops, end, chosen) = (here, marks[before - 1], true);
                else same &= stops.SequenceEqual(here) && end == marks[before - 1];
            }
        }
        if (look.Align is Align.Centre or Align.Right)
        {
            same &= printed?.Lines.Count == 1;
            look.Align = Align.Left; // the line is full, and Word would count from the middle of it
        }
        if (!same) _notes.Add(DocxChangeKind.Leader, "The lines of a paragraph with something that fills them were to have it in different places, and in Word they share their tab stops.");
        stops.Add(("right", Lengths.Twips(place.Left + place.Width), end));
        look.Tabs = stops;

        static int Count(ReadOnlySpan<Glyph> glyphs)
        {
            var count = 0;
            foreach (ref readonly var glyph in glyphs) if (glyph.Kind == GlyphKind.Leader) count++;
            return count;
        }
    }

    /// <summary>What Word has to fill a line with that is most like this character.</summary>
    private string Leader(char mark)
    {
        var (name, own) = mark switch
        {
            '.' => ("dot", true),
            '-' => ("hyphen", true),
            '_' => ("underscore", true),
            '\u00B7' => ("middleDot", true),
            _ when char.IsWhiteSpace(mark) || char.IsControl(mark) => ("none", true),
            '\u00AD' or (>= '\u2010' and <= '\u2015') or '\u2212' or '~' or '=' => ("hyphen", false),
            '\u2022' or '\u2219' or '\u22C5' or '*' => ("middleDot", false),
            '\u2017' => ("underscore", false),
            _ => ("dot", false),
        };
        if (!own) _notes.Add(DocxChangeKind.Leader, $"A line is filled with another character than U+{(int)mark:X4}, because Word has only dots, hyphens and underscores for that.");
        return name;
    }

    /// <summary>The page on which a block starts, as Word shows it until it counts the pages itself.</summary>
    /// <param name="id">The name of the block.</param>
    /// <param name="target">Its bookmark.</param>
    /// <returns>The number, and the field that finds it. Not every program writes it as the pages there have it, so that is said as well.</returns>
    private (string Number, string Field) Number(string id, string target)
    {
        var (number, style) = shared.PageOf(id) ?? ("1", NumberStyle.Arabic);
        return (number, $"PAGEREF {target}" + style switch { NumberStyle.LowerRoman => " \\* roman", NumberStyle.UpperRoman => " \\* ROMAN", NumberStyle.LowerLetter => " \\* alphabetic", NumberStyle.UpperLetter => " \\* ALPHABETIC", _ => "" });
    }

    /// <summary>Starts a field, with everything up to what it shows, or ends one.</summary>
    private void Turn(string step, string? code)
    {
        Character(step);
        if (code is null) return;
        part.Start("r");
        Code(code);
        part.End();
        Character("separate");

        void Character(string type)
        {
            part.Start("r");
            part.Start("fldChar");
            part.With("fldCharType", type);
            part.End();
            part.End();
        }
    }

    private void Code(string code)
    {
        part.Start(_struck ? "delInstrText" : "instrText");
        part.Xml.WriteAttributeString("xml", "space", null, "preserve");
        part.Xml.WriteString($" {code} ");
        part.End();
    }

    /// <summary>Starts a paragraph, with everything that has been waiting for one.</summary>
    /// <param name="style">Its style.</param>
    /// <param name="look">What it is like.</param>
    /// <param name="place">Where it stands.</param>
    /// <param name="end">The look of its end, which text typed there will have.</param>
    private void Open(ParagraphStyle style, Look look, Place place, Letters? end = null)
    {
        var before = Lengths.Twips(look.Before + _room);
        (_room, _asked) = (0, false);
        var start = part.Here();
        part.Start("p");
        part.Start("pPr");
        var (from, mark, rest) = (part.Here(), 0, 0);
        if (!ReferenceEquals(style, shared.Styles.Normal)) part.Value("pStyle", style.Id);
        if (look.Next && style.Level == 0) part.Empty("keepNext");
        else if (style.Level > 0 && place.InCell && !look.Next) part.Switch("keepNext", false);
        if (look.Whole && style.Level == 0) part.Empty("keepLines");
        if (_newPage) part.Empty("pageBreakBefore");
        _newPage = false;
        if (!look.Widows) part.Switch("widowControl", false);
        if (_mark is { Number: { } number } numbered)
        {
            part.Start("numPr");
            part.Value("ilvl", numbered.Level);
            part.Value("numId", number);
            part.End();
        }
        else if (look.Counted is { } counted)
        {
            part.Start("numPr");
            part.Value("ilvl", Math.Max(0, counted - 1));
            part.Value("numId", counted == 0 ? 0 : Outline.List);
            part.End();
        }
        if (place.Box is { } box)
        {
            if ((box.Top ?? box.Left ?? box.Bottom ?? box.Right) is not null)
            {
                part.Start("pBdr");
                Side("top", box.Top);
                Side("left", box.Left);
                Side("bottom", box.Bottom);
                Side("right", box.Right);
                part.End();
            }
            if (box.Fill is { } fill) Shade(fill);
        }
        if (_mark is { Number: null } || look.Tabs.Count > 0)
        {
            part.Start("tabs");
            if (_mark is { Number: null }) Tab("left", Lengths.Twips(place.Left), null);
            foreach (var (kind, at, leader) in look.Tabs) Tab(kind, at, leader);
            part.End();
        }
        if (look.Divides is { } divides && divides != style.Divides) part.Switch("suppressAutoHyphens", !divides);
        Spacing();
        Indent();
        if (look.Align != style.Align) part.Value("jc", Styles.Side(look.Align));
        if (look.Level != style.Level) part.Value("outlineLvl", look.Level - 1);
        var (letter, change) = (part.Here(), look.Change);
        if (change is not null)
            Styles.Write(part, end ?? style.Letters, style.Letters, first: () =>
            {
                mark = part.Here();
                Track(change, () => { });
                rest = part.Here();
            });
        else if (end is { } letters)
        {
            Styles.Write(part, letters, style.Letters);
            if (part.Here() > letter) mark = rest = letter + "<w:rPr>".Length;
        }
        var section = part.Here();
        if (look.Last && _section is { } settings)
        {
            settings();
            _section = null;
        }
        part.End();
        _written = new(change, start, from, letter, mark, rest, section, part.Here());
        (_last, _lastBox, _hollow) = (Written.Paragraph, place.Box, false);
        _open = 0;
        _opened = 0;
        foreach (var name in _names)
        {
            var id = shared.Next();
            if (_opened++ == 0) _open = id;
            part.Start("bookmarkStart");
            part.With("id", id).With("name", name);
            part.End();
        }
        _names.Clear();
        if (_behind is var (behind, wide, high))
        {
            _behind = null;
            Under(behind, wide, high);
        }
        if (_watermark is { } watermark)
        {
            _watermark = null;
            Draw(watermark);
        }

        void Tab(string kind, int at, string? leader)
        {
            part.Start("tab");
            part.With("val", kind);
            if (leader is not null) part.With("leader", leader);
            part.With("pos", at);
            part.End();
        }

        void Spacing()
        {
            var after = Lengths.Twips(look.After);
            var line = look.Line ?? style.Line;
            if (before == style.Before && after == style.After && line == style.Line && look.Exact is null) return;
            part.Start("spacing");
            if (before != style.Before) part.With("before", before);
            if (after != style.After) part.With("after", after);
            if (look.Exact is { } exact) part.With("line", Math.Max(1, Lengths.Twips(exact))).With("lineRule", "exact");
            else if (line != style.Line) part.With("line", line).With("lineRule", "auto");
            part.End();
        }

        void Indent()
        {
            int left = Lengths.Twips(place.Left), right = Lengths.Twips(place.Right), first = Lengths.Twips(look.First);
            var hanging = _mark is { Number: null } text ? Lengths.Twips(text.Indent) : 0;
            if (_mark is { Number: not null }) left = 0; // the numbering says it
            var usual = style.Entry?.Left ?? 0;
            if (_mark is not null) first = style.First; // the text of an item starts where the numbering or the indent puts it
            if (left == usual && right == 0 && first == style.First && hanging == 0) return;
            part.Start("ind");
            if (left != usual) part.With("left", left);
            if (right != 0) part.With("right", right);
            if (hanging != 0) part.With("hanging", hanging);
            else if (first != style.First) part.With("firstLine", first);
            part.End();
        }
    }

    private void Close()
    {
        for (var i = 0; i < _opened; i++)
        {
            part.Start("bookmarkEnd");
            part.With("id", _open + i);
            part.End();
        }
        Ended();
        part.End();
    }

    /// <summary>Writes the mark of an item that Word does not count by itself, and says that the mark has found its paragraph.</summary>
    private void Say(Place place)
    {
        if (_mark is not { } mark) return;
        _mark = null;
        if (mark.Number is not null) return;
        if (mark.Text.Length > 0) Write([new(mark.Text, mark.Look, null)], mark.Look, place.Style.Letters);
        Track(mark.Look.Change, () =>
        {
            part.Start("r");
            part.Empty("tab");
            part.End();
        });
    }

    private bool _struck; // whether what is written now is gone

    /// <summary>Writes something that came or went, so that whoever opens the file can accept or reject it.</summary>
    private void Track(TextChange? change, Action write)
    {
        if (change is null)
        {
            write();
            return;
        }
        _struck = change.Kind == ChangeKind.Deleted;
        part.Start(_struck ? "del" : "ins");
        Signed(part, shared.Next(), shared.Author(change.Author), change.Time);
        write();
        part.End();
        _struck = false;
    }

    /// <summary>Who did something and when. Word takes the time as that of the clock on the wall, whatever is said of its zone.</summary>
    public static void Signed(Part part, int id, string author, DateTimeOffset? time)
    {
        part.With("id", id).With("author", author);
        if (time is { } known) part.With("date", known.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A few words as they are.</summary>
    private void Plain(string text)
    {
        part.Start(_struck ? "delText" : "t");
        if (text.StartsWith(' ') || text.EndsWith(' ')) part.Xml.WriteAttributeString("xml", "space", null, "preserve");
        part.Xml.WriteString(text);
        part.End();
    }

    private void Flatten(IReadOnlyList<Inline> content, TextStyle style, string? target, int depth)
    {
        if (depth > 32) throw new RefusedException(DocumentRejection.Misplaced, "Links stand inside links over 32 deep.");
        for (var i = 0; i < content.Count; i++)
        {
            var inline = content[i];
            shared.Effort.Add(Effort.Inline + ((inline as Text)?.Value?.Length ?? 0));
            switch (inline)
            {
                case Text text:
                    if (!string.IsNullOrEmpty(text.Value)) _pieces.Add(new(Accents.Compose(text.Value), Shaper.Combine(text.Style, style), target));
                    break;
                case Link link:
                    var to = shared.Shaper.CheckTarget(link.Target);
                    if (to[0] == '#') shared.Want(to[1..]);
                    var look = Shaper.Combine(link.Style, style);
                    _path.Add(new(nameof(Link.Content), i));
                    Flatten(link.Content, look, to, depth + 1);
                    _path.RemoveAt(_path.Count - 1);
                    break;
                case PageNumber number:
                    Field("PAGE", number.Style);
                    break;
                case PageCount count:
                    var pages = shared.Parts > 1 ? "SECTIONPAGES" : "NUMPAGES";
                    if (shared.Divided) _notes.Add(DocxChangeKind.PageCount, "Word counts the pages up to the next change of paper or columns, and not those of the whole letter or whatever starts anew.");
                    Field(shared.Lettered ? pages + " \\* Arabic" : pages, count.Style); // or else some programs write it as the number of the page
                    break;
                case PageOf place:
                    if (string.IsNullOrEmpty(place.Id)) throw Shaper.LeadsNowhere("#");
                    shared.Want(place.Id);
                    var (page, code) = Number(place.Id, shared.Bookmark(place.Id));
                    _pieces.Add(new(page, Shaper.Combine(place.Style, style), target) { Field = code });
                    break;
                case Blank blank:
                    _pieces.Add(new(Accents.Compose(blank.Shown), Shaper.Combine(blank.Style, Shaper.Combine(shared.Document.Markup.Blank, style)), target) { Blank = blank });
                    break;
                case NumberOf number:
                    foreach (var one in shared.Shaper.Chapters.Lasting.Say(number)) Refer(one, number.Id, Shaper.Combine(number.Style, style));
                    break;
                case RunningTitle title:
                    Shaper.CheckTitle(title, footer is not null);
                    Title(title, Shaper.Combine(title.Style, style), target);
                    break;
                case Footnote note:
                    if (shared.Shaper.InNote) throw new RefusedException(DocumentRejection.Misplaced, "A note stands in another note.");
                    if (footer is not null || shared.Shaper.Chapters.Place(note) is not (> 0 and var its)) throw Shaper.NoPlaceForNote();
                    _pieces.Add(new(Accents.Compose(shared.Shaper.Chapters.Note(its).Mark), Shaper.Combine(new() { Underline = false, Strike = false, LetterSpacing = 0, Change = note.Change }, style), null) { Note = note });
                    break;
                case InlineDrawing drawing:
                    _path.Add(new(nameof(Link.Content), i));
                    Measure(drawing, style);
                    _path.RemoveAt(_path.Count - 1);
                    _pieces.Add(new("\uFFFC", Shaper.Marked(drawing.Change, style), target) { Drawing = drawing });
                    break;
                case InlineImage image:
                    _path.Add(new(nameof(Link.Content), i));
                    Shaper.Measure(image, style);
                    _path.RemoveAt(_path.Count - 1);
                    _pieces.Add(new("\uFFFC", Shaper.Marked(image.Change, style), target) { Image = image });
                    break;
                case Leader leader:
                    _pieces.Add(new(char.IsWhiteSpace(leader.Mark) || char.IsControl(leader.Mark) ? " " : leader.Mark.ToString(), Shaper.Combine(leader.Style, style), target) { Leads = true });
                    break;
                case null:
                    break;
                default:
                    throw new RefusedException(DocumentRejection.Misplaced, $"Druk does not know {inline.GetType().Name}.");
            }
        }

        // A piece of a reference: Word finds the number itself when it renews its fields, and the words around it stay.
        void Refer(Chapters.Cited one, string id, TextStyle look)
        {
            var (bookmark, before, number, after) = ((string?)null, one.Before, one.Number, one.After);
            if (one.Spot is not { } spot)
            {
                shared.Want(id);
                if (shared.Outline is not null) bookmark = shared.Bookmark(id);
            }
            else if (shared.Shaper.Chapters.Lasting.Bookmark(spot) is { } known && (spot.List is { } list ? shared.Counted(list) : shared.Outline is not null))
            {
                bookmark = Shared.BookmarkOf(known, "Ref");
                if (spot.List is not null)
                {
                    // Word says all that stands before the point but a full stop at the end, and not only its number: 'a)' and '§ 3'.
                    var (all, its) = (before + number + after, shared.Shaper.Chapters.Lasting.MarkOf(spot).TrimEnd('.', ' ').Replace(' ', '\u00A0'));
                    var at = all.LastIndexOf(its, Math.Min(all.Length, before.Length + its.Length) - 1, StringComparison.Ordinal);
                    if (at >= 0 && at + its.Length >= before.Length + number.Length) (before, number, after) = (all[..at], its, all[(at + its.Length)..]);
                    else if (its.StartsWith(number, StringComparison.Ordinal) && its.AsSpan(number.Length) is ")" or "]") _notes.Add(DocxChangeKind.Numbering, "When Word renews a reference to a point, it writes the bracket behind the number as well, as in 'lit. a)'.");
                    else
                    {
                        bookmark = null;
                        _notes.Add(DocxChangeKind.Numbering, "References to points of a list are plain text, because Word would write the signs before the number as well.");
                    }
                }
            }
            if (before.Length > 0) _pieces.Add(new(before, look, target));
            if (number.Length > 0) _pieces.Add(new(number, look, target) { Field = bookmark is null ? null : $"REF {bookmark} \\n \\h" });
            if (after.Length > 0) _pieces.Add(new(after, look, target));
        }

        void Field(string name, TextStyle? own)
        {
            if (footer is null) throw new RefusedException(DocumentRejection.Misplaced, "Page numbers work only in headers and footers.");
            _pieces.Add(new("1", Shaper.Combine(own, style), target) { Field = name }); // until Word counts
        }
    }

    /// <summary>Puts there what Word finds by itself: the first heading of this level on the page, or the last one, or else the last one before.</summary>
    private void Title(RunningTitle title, TextStyle style, string? target)
    {
        var (level, last) = (title.Level, title.Last ? " \\l" : "");
        var chapters = shared.Shaper.Chapters;
        var all = chapters.Listed.FindAll(heading => heading.Level == level);
        if (all.Count == 0) return; // Word would write there that it has found nothing
        // What it shows until it looks: the first one from here on.
        var here = all.FindIndex(heading => heading.Place > shared.Passed);
        var (place, _, text) = all[here < 0 ? ^1 : here];
        if (shared.Outline is { } outline && outline.Has(level))
        {
            var numbered = all.Count(heading => chapters.Number(heading.Place) is not null);
            if (chapters.Number(place) is { } number) text = text[(number.Length + 1)..];
            if (numbered == all.Count)
            {
                var end = outline.End(level);
                _pieces.Add(new(chapters.Number(place)!.TrimEnd()[..^end.Length], style, target) { Field = $"STYLEREF {level}{last} \\n" });
                _pieces.Add(new(end + " ", style, target));
            }
            else if (numbered > 0) _notes.Add(DocxChangeKind.RunningTitle, "The title of a section stands without its number, because some headings of its level have none, and Word would say 0 for those.");
        }
        _pieces.Add(new(text, style, target) { Field = $"STYLEREF {level}{last}" });
        if (level > 1 || !BeginsWithTitles())
            _notes.Add(DocxChangeKind.RunningTitle, "Where the title of a section is asked for, Word goes on with the last one even after a more important heading, and before the first one it shows that. In the PDF nothing stands there.");
    }

    /// <summary>Whether every document in this one begins with the title of a section, so that none shows that of the one before.</summary>
    private bool BeginsWithTitles()
    {
        var starts = true;
        foreach (var block in shared.Document.Body)
        {
            if (starts && block is not (null or Heading { Level: 1, Bookmark: true })) return false;
            if (block is not null) starts = block is PageBreak { StartsAnew: true };
        }
        return !starts;
    }

    /// <summary>Writes a note into the file that Word has for them.</summary>
    public void Note(Footnote note, Footnotes.Entry entry)
    {
        var normal = shared.Styles.Normal.Look;
        var style = Shaper.Marked(shared.Shaper.Chapters.Note(shared.Shaper.Chapters.Place(note)).Change, Shaper.Combine(shared.Document.NoteStyle, normal));
        part.Start("footnote");
        part.With("id", entry.Id);
        shared.Shaper.InNote = true;
        Paragraph(new(new(style, Align.Left), shared.Style("footnote text", style, Lengths.Twips(2)), shared.NoteWidth, Lengths.Most), new() { After = 2 }, note.Content, style, Mark);
        shared.Shaper.InNote = false;
        part.End();

        void Mark()
        {
            Raised(style, () =>
            {
                if (entry.Counted) part.Empty("footnoteRef");
                else Plain(entry.Mark);
            });
            part.Start("r");
            Plain("\u00A0");
            part.End();
        }
    }

    /// <summary>Writes the number of a note, and the note itself when it stands here for the first time.</summary>
    private void Refer(Footnotes.Entry entry, bool first, bool isLink, Piece piece)
    {
        if (isLink) Raised(piece.Look, () => Plain(entry.Mark));
        else if (first)
        {
            var id = entry.Bookmark is null ? 0 : shared.Next();
            if (entry.Bookmark is not null)
            {
                part.Start("bookmarkStart");
                part.With("id", id).With("name", entry.Bookmark);
                part.End();
            }
            Raised(piece.Look, () =>
            {
                part.Start("footnoteReference");
                if (!entry.Counted) part.With("customMarkFollows", 1);
                part.With("id", entry.Id);
                part.End();
                if (!entry.Counted) Plain(entry.Mark);
            });
            if (entry.Bookmark is null) return;
            part.Start("bookmarkEnd");
            part.With("id", id);
            part.End();
        }
        else
        {
            Raised(piece.Look, () => Character("begin"));
            Raised(piece.Look, () => Code($"NOTEREF {entry.Bookmark} \\f \\h"));
            Raised(piece.Look, () => Character("separate"));
            Raised(piece.Look, () => Plain(entry.Mark));
            Raised(piece.Look, () => Character("end"));
        }

        void Character(string type)
        {
            part.Start("fldChar");
            part.With("fldCharType", type);
            part.End();
        }
    }

    /// <summary>A run that looks like the number of a note.</summary>
    private void Raised(TextStyle look, Action write)
    {
        part.Start("r");
        Styles.Write(part, shared.Letters(look), _under, Footnotes.Style);
        write();
        part.End();
    }

    /// <summary>Writes the pieces of a paragraph, with the spaces that hold words together by the custom of the language made into no-break spaces.</summary>
    private void Write(List<Piece> pieces, TextStyle style, Letters under)
    {
        _under = under;
        if (pieces.Count == 0) return;
        var all = pieces.Count == 1 ? pieces[0].Text : string.Concat(pieces.Select(piece => piece.Text));
        if (_held.Length < all.Length) _held = new bool[Math.Max(256, all.Length)];
        var held = _held.AsSpan(0, all.Length);
        held.Clear();
        if (!pieces.Exists(piece => piece.Look.Change is not null)) LineRules.Hold(all, shared.Document.Language, held);
        else LineRules.Hold(all, shared.Document.Language, held, pieces.Select(piece => (piece.Text.Length, piece.Look.Change?.Kind)));

        string? target = null;
        (Comment Comment, int? Id)? about = null;
        var place = 0;
        foreach (var piece in pieces)
        {
            var leads = piece.Target != target;
            if (leads && target is not null) part.End();
            if (piece.Look.Comment != about?.Comment)
            {
                EndComment();
                if (piece.Look.Comment is { } comment) about = (comment, StartComment(comment));
            }
            target = piece.Target;
            if (leads && target is not null) OpenLink(target, piece.IsInside);
            if (piece.Look.LineHeight != style.LineHeight) _notes.Add(DocxChangeKind.LineHeight, "Part of a paragraph has a height of lines of its own, and in Word all of it has one.");
            if (piece.Look.Hyphenation is not null && style.Hyphenation is null) _notes.Add(DocxChangeKind.Hyphenation, "Only a part of a paragraph was to have its words divided. Word divides those of a whole paragraph or none.");
            var tracked = piece.Look.Change;
            // The number of a note that stands somewhere else already is a link, and no change may have one in it.
            var (entry, first) = piece.Note is { } note ? shared.Footnotes.Of(note, piece.Text) : default;
            var isLink = entry is not null && !first && (!entry.Counted || tracked?.Kind == ChangeKind.Deleted);
            if (isLink) OpenLink(entry!.Bookmark!, true);
            if (tracked is not null)
            {
                _struck = tracked.Kind == ChangeKind.Deleted;
                part.Start(_struck ? "del" : "ins");
                Signed(part, shared.Next(), shared.Author(tracked.Author), tracked.Time);
            }
            var blank = tracked?.Kind == ChangeKind.Deleted ? null : piece.Blank; // Word would not bring the field back
            if (blank is not null) OpenField(blank, piece.Look, under); // in the change, so that whoever rejects it has no field left
            if (entry is not null) Refer(entry, first, isLink, piece);
            else if (piece.Drawing is { } drawing) Drawing(drawing, piece.Look);
            else if (piece.Image is { } image) Picture(image, piece.Look);
            else Write(piece, held.Slice(place, piece.Text.Length), under);
            if (blank is not null)
            {
                part.End();
                part.End();
            }
            if (tracked is not null) part.End();
            if (isLink) part.End();
            _struck = false;
            place += piece.Text.Length;
        }
        if (target is not null) part.End();
        EndComment();

        void EndComment()
        {
            if (about?.Id is { } id) CloseComment(id);
            about = null;
        }
    }

    /// <summary>Starts a remark. It has no number when it stands somewhere else already, or where Word has none.</summary>
    private int? StartComment(Comment comment)
    {
        if (footer is not null || shared.Shaper.InNote)
        {
            _notes.Add(DocxChangeKind.Comment, "A remark is left out, because Word has none in headers, footers and notes.");
            return null;
        }
        if (shared.Comments.Add(comment) is not { } id) return null;
        part.Start("commentRangeStart");
        part.With("id", id);
        part.End();
        return id;
    }

    private void CloseComment(int id)
    {
        part.Start("commentRangeEnd");
        part.With("id", id);
        part.End();
        part.Start("r");
        part.Start("commentReference");
        part.With("id", id);
        part.End();
        part.End();
    }

    /// <summary>Starts a field to type into. What stands in it now goes as soon as somebody does, and what is typed looks like the text around.</summary>
    private void OpenField(Blank blank, TextStyle look, Letters under)
    {
        var name = Words.InAttribute(blank.Name);
        if (name.Length > 64) name = name[..(char.IsHighSurrogate(name[63]) ? 63 : 64)]; // Word has room for no more
        part.Start("sdt");
        part.Start("sdtPr");
        Styles.Write(part, shared.Letters(Shaper.Combine(blank.Style, look with { Highlight = null })), under);
        if (name.Length > 0)
        {
            part.Value("alias", name);
            part.Value("tag", name);
        }
        part.Value("id", shared.Next());
        part.Empty("showingPlcHdr");
        part.Empty("text");
        part.End();
        part.Start("sdtContent");
    }

    private void OpenLink(string target, bool inside)
    {
        part.Start("hyperlink");
        if (inside) part.With("anchor", target);
        else if (target[0] == '#') part.With("anchor", shared.Bookmark(target[1..]));
        else part.Xml.WriteAttributeString("r", "id", Names.Relation, part.Refer(Names.Relation + "/hyperlink", target, outside: true));
    }

    private void Write(Piece piece, ReadOnlySpan<bool> held, Letters under)
    {
        var look = piece.Look;
        var fonts = shared.Faces.Of(look.Font!, look.Bold!.Value, look.Italic!.Value);
        var link = piece.Target is null ? null : Styles.Link;
        if (piece.Leads)
        {
            part.Start("r");
            Styles.Write(part, shared.Letters(look, fonts[0]), under, link);
            part.Empty("tab");
            part.End();
            return;
        }
        if (piece.Field is { } field && !_struck)
        {
            var letters = shared.Letters(look, fonts[0]);
            foreach (var step in (ReadOnlySpan<string>)["begin", "", "separate", "1", "end"])
            {
                part.Start("r");
                Styles.Write(part, letters, under, link);
                if (step == "") Code(field);
                else if (step == "1") Plain(Words.InAttribute(piece.Text)); // it stands in one piece, and Word soon writes it anew
                else
                {
                    part.Start("fldChar");
                    part.With("fldCharType", step);
                    part.End();
                }
                part.End();
            }
            return;
        }

        var (current, at, whole) = (0, 0, look.Unbroken == true);
        Span<char> pair = stackalloc char[2];
        foreach (var rune in piece.Text.EnumerateRunes())
        {
            var here = at;
            at += rune.Utf16SequenceLength;
            if (rune.Value == '\r' || Scripts.IsSilent(rune.Value)) continue;
            if (whole && rune.Value is 0xAD or 0x200B) continue; // places to end a line at, and there is to be none
            var said = rune;
            if (rune.Value is '\n' or 0x2028 or 0x2029) said = new('\n');
            else if (rune.Value == '\t') said = new(' ');
            else if (!Words.IsAllowed(rune) || rune == Rune.ReplacementChar && piece.Text[here] != 0xFFFD)
            {
                _notes.Add(DocxChangeKind.Character, rune == Rune.ReplacementChar ? "The text has half of a character in it, written as U+FFFD." : $"The character U+{rune.Value:X4} was left out, because no Word file can hold it.");
                if (rune != Rune.ReplacementChar) continue;
            }
            if (said.Value == ' ' && (whole || held[here])) said = new(0xA0);
            if (whole && said.Value is '-' or 0x2010) said = new(0x2011);
            if (!Rune.IsWhiteSpace(said) && said.Value is not (0xAD or 0x200B or 0x2011))
            {
                var font = fonts.Find(said);
                if (font < 0 && said != Rune.ReplacementChar) _notes.Add(DocxChangeKind.Character, $"No font of the document has U+{said.Value:X4} ({said}), so Word will look for one.");
                if (font < 0) font = 0;
                if (font != current) Flush();
                current = font;
            }
            _run.Append(pair[..said.EncodeToUtf16(pair)]);
        }
        Flush();

        void Flush()
        {
            if (_run.Length == 0) return;
            part.Start("r");
            Styles.Write(part, shared.Letters(look, fonts[current]), under, link);
            var text = _run.ToString();
            _run.Clear();
            for (int from = 0, to; from < text.Length; from = to + 1)
            {
                to = text.AsSpan(from).IndexOfAny('\n', '\u00AD', '\u2011');
                to = to < 0 ? text.Length : from + to;
                if (to > from)
                {
                    part.Start(_struck ? "delText" : "t");
                    if (char.IsWhiteSpace(text[from]) || char.IsWhiteSpace(text[to - 1])) part.Xml.WriteAttributeString("xml", "space", null, "preserve");
                    part.Xml.WriteString(text[from..to]);
                    part.End();
                }
                if (to < text.Length) part.Empty(text[to] switch { '\n' => "br", '\u00AD' => "softHyphen", _ => "noBreakHyphen" });
            }
            part.End();
        }
    }

    /// <summary>Large text across the page, drawn the way Word draws its own watermarks: as a shape in the header (VML, ISO/IEC 29500-4).</summary>
    private void Draw(Watermark watermark)
    {
        var around = shared.Styles.Normal.Look;
        var own = watermark.Style ?? new();
        var bold = (own.Font ?? around.Font!).Pick(true, own.Italic ?? around.Italic!.Value) is not null;
        var style = Shaper.Combine(own.Over(new() { Size = 60, Bold = bold, Colour = Colour.Grey(228), LineHeight = 1 }), around);
        var text = Words.InAttribute(watermark.Text);
        RefusedException.Check(watermark.Angle, "The angle of a watermark", -360, 360);
        var width = shared.Builder.Measure(new Paragraph(text), new(style, Align.Left)).Most;
        if (text.Trim().Length == 0 || width <= 0) return;
        var face = shared.Faces.Of(style.Font!, style.Bold!.Value, style.Italic!.Value)[0];
        var number = shared.Next();
        var xml = part.Xml;
        part.Start("r");
        part.Start("pict");
        xml.WriteStartElement("v", "shapetype", Names.Vml);
        xml.WriteAttributeString("id", "_x0000_t136");
        xml.WriteAttributeString("coordsize", "21600,21600");
        xml.WriteAttributeString("o", "spt", Names.Office, "136");
        xml.WriteAttributeString("adj", "10800");
        xml.WriteAttributeString("path", "m@7,l@8,m@5,21600l@6,21600e");
        xml.WriteStartElement("v", "formulas", Names.Vml);
        foreach (var formula in (ReadOnlySpan<string>)["sum #0 0 10800", "prod #0 2 1", "sum 21600 0 @1", "sum 0 0 @2", "sum 21600 0 @3", "if @0 @3 0", "if @0 21600 @1", "if @0 0 @2", "if @0 @4 21600", "mid @5 @6", "mid @8 @5", "mid @7 @8", "mid @6 @7", "sum @6 0 @5"])
        {
            xml.WriteStartElement("v", "f", Names.Vml);
            xml.WriteAttributeString("eqn", formula);
            part.End();
        }
        part.End();
        xml.WriteStartElement("v", "path", Names.Vml);
        xml.WriteAttributeString("textpathok", "t");
        xml.WriteAttributeString("o", "connecttype", Names.Office, "custom");
        xml.WriteAttributeString("o", "connectlocs", Names.Office, "@9,0;@10,10800;@11,21600;@12,10800");
        xml.WriteAttributeString("o", "connectangles", Names.Office, "270,180,90,0");
        part.End();
        xml.WriteStartElement("v", "textpath", Names.Vml);
        xml.WriteAttributeString("on", "t");
        xml.WriteAttributeString("fitshape", "t");
        part.End();
        part.End();

        xml.WriteStartElement("v", "shape", Names.Vml);
        xml.WriteAttributeString("id", $"PowerPlusWaterMarkObject{number}"); // the name by which Word knows a watermark and offers to remove it
        xml.WriteAttributeString("o", "spid", Names.Office, $"_x0000_s{2048 + number}");
        xml.WriteAttributeString("type", "#_x0000_t136");
        var turn = (360 - watermark.Angle) % 360;
        xml.WriteAttributeString("style", FormattableString.Invariant($"position:absolute;margin-left:0;margin-top:0;width:{width:0.##}pt;height:{style.Size!.Value * 1.1:0.##}pt;rotation:{turn:0.##};z-index:-251658752;mso-position-horizontal:center;mso-position-horizontal-relative:page;mso-position-vertical:center;mso-position-vertical-relative:page"));
        xml.WriteAttributeString("o", "allowincell", Names.Office, "f");
        xml.WriteAttributeString("fillcolor", "#" + Styles.Hex(_notes.Solid(style.Colour!.Value with { Opacity = 1 })));
        xml.WriteAttributeString("stroked", "f");
        var opacity = RefusedException.Check(style.Colour!.Value.Opacity, "The opacity of a colour", 0, 1);
        if (opacity < 1)
        {
            xml.WriteStartElement("v", "fill", Names.Vml);
            xml.WriteAttributeString("opacity", FormattableString.Invariant($"{opacity:0.###}"));
            part.End();
        }
        xml.WriteStartElement("v", "textpath", Names.Vml);
        xml.WriteAttributeString("style", $"font-family:\"{face.Name}\";font-size:1pt{(face.Bold ? ";font-weight:bold" : "")}{(face.Italic ? ";font-style:italic" : "")}");
        xml.WriteAttributeString("string", text);
        part.End();
        part.End();
        part.End();
        part.End();
    }
}
