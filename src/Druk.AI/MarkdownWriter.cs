using System.Globalization;
using System.Text;
using Druk.Charts;
using Druk.Layout;
using Druk.Typography;

namespace Druk.AI;

/// <summary>Writes a document as Markdown. One is used for one document.</summary>
internal sealed class MarkdownWriter
{
    private const int MostText = 50_000_000; // characters, far more than ten thousand pages have

    private readonly Document _document;
    private readonly MarkdownLook? _look;
    private readonly MarkdownLook _again; // to read what was written
    private readonly TextStyle _code = new() { Rise = -0.0123456789 }; // only to be known again, so nobody else should have it
    private readonly Lines _lines, _cells, _headings;
    private readonly Dictionary<FontFamily, bool> _even = new(ReferenceEqualityComparer.Instance); // whether all letters are of one width
    private readonly Dictionary<string, string> _slugs = new(StringComparer.Ordinal); // of headings, by their names in the document
    private readonly List<string> _places = []; // the same in their order
    private readonly Dictionary<int, string> _known = []; // and from the first time that the document was written, by their places
    private readonly Dictionary<string, int> _times = new(StringComparer.Ordinal);
    private readonly SortedDictionary<int, (string Name, Footnote Note)> _notes = [];
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase); // of the notes
    private readonly HashSet<Comment> _said = new(ReferenceEqualityComparer.Instance); // remarks that have been written
    private Chapters _chapters = null!;
    private Effort _effort = null!;
    private Dictionary<string, (string Number, NumberStyle Style)>? _pages;
    private bool _asked, _unknown;
    private int _passed, _choices, _left;

    public MarkdownWriter(Document document, MarkdownLook? look)
    {
        (_document, _look) = (document, look);
        _again = new() { Code = _code, Formulas = look?.Formulas, Note = name => new Footnote(new Text(name)) };
        _lines = new(text => Markdown.Read(text, _again) is [Paragraph one] ? Bits(one.Content) : null);
        _cells = new(text => Bits(Markdown.ReadInline(text.Replace("\\|", "|", StringComparison.Ordinal), _again)));
        _headings = new(text => Markdown.Read(text, _again) is [Heading one] ? Bits(one.Content) : null);

        List<Bit> Bits(IReadOnlyList<Inline> content) => Pieces(content, default, again: true);
    }

    /// <summary>What is known of some text besides its words.</summary>
    /// <param name="Marks">Its look, as far as Markdown has it.</param>
    /// <param name="Change">Whether it is new or gone since another version of the document.</param>
    /// <param name="About">A remark on it.</param>
    private readonly record struct Manner(Marks Marks, ChangeKind? Change = null, Comment? About = null)
    {
        public Manner Light => this with { Marks = Marks & ~Marks.Bold };

        public Manner Bare => this with { Marks = Marks.None };
    }

    /// <summary>What a block takes from around it.</summary>
    /// <param name="Marks">What its text is like.</param>
    /// <param name="Depth">How deep it stands.</param>
    /// <param name="Inside">Whether it stands in a list or a quote.</param>
    private readonly record struct Around(Manner Marks, int Depth, bool Inside)
    {
        public Around Deeper(Manner marks) => this with { Marks = marks, Depth = Depth + 1 };
    }

    private enum Kind { Paragraph, Heading, Bullets, Numbers, Fence, Quote, Table, Rule, Comment }

    /// <summary>A block as it was written, and what it needs to know about its neighbours.</summary>
    /// <param name="Text">Its lines.</param>
    /// <param name="Kind">What it is.</param>
    /// <param name="Interrupts">Whether it is understood right below the line of a paragraph.</param>
    private readonly record struct Part(string Text, Kind Kind, bool Interrupts = true);

    public string Write()
    {
        var text = Once();
        // A link may lead to a heading that comes later, whose name was not known yet.
        if (!_unknown || _places.Count + _slugs.Count == 0) return text;
        foreach (var (place, slug) in _places.Index()) if (slug.Length > 0) _known[place + 1] = slug;
        return Once();
    }

    private string Once()
    {
        _effort = new(new PdfOptions().MaxPages, default);
        _chapters = new(_document, _effort);
        (_passed, _choices, _left, _unknown) = (0, 0, MostText, false);
        _times.Clear();
        _notes.Clear();
        _names.Clear();
        _said.Clear();
        _places.Clear();
        var parts = new List<Part>();
        var whole = true;
        try
        {
            foreach (var block in _document.Body) Add(parts, block, default);
            // A note may stand only in the text, so nothing new is found here.
            foreach (var (name, note) in _notes.Values.ToArray()) parts.Add(new($"[^{name}]: " + _lines.Write(Pieces(note.Content, new(Marks.None, note.Change?.Kind)), Room.Page).Replace("\n", "\n    ", StringComparison.Ordinal), Kind.Comment));
        }
        catch (RefusedException refused) when (refused.Reason == DocumentRejection.TooMuchWork)
        {
            whole = false;
        }
        if (!whole) parts.Add(new("<!-- The document goes on, but it is too long to be written here. -->", Kind.Comment));
        return parts.Count == 0 ? "" : Join(parts, tight: false, out _) + "\n";
    }

    private void Spend(int length)
    {
        if ((_left -= length) < 0) throw new RefusedException(DocumentRejection.TooMuchWork, "");
    }

    private void Put(List<Part> parts, string text, Kind kind, bool interrupts = true)
    {
        if (text.Length == 0) return;
        Spend(text.Length);
        parts.Add(new(text, kind, interrupts));
    }

    /// <summary>Puts blocks under one another. Without empty lines between them wherever that means the same, when they are to stand close.</summary>
    /// <param name="parts">The blocks.</param>
    /// <param name="tight">Whether they are to stand close.</param>
    /// <param name="apart">Whether an empty line was needed all the same.</param>
    private static string Join(List<Part> parts, bool tight, out bool apart)
    {
        apart = false;
        var text = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (i > 0)
            {
                var before = parts[i - 1].Kind;
                // Two lists that follow each other would be one.
                if (before == part.Kind && (part.Kind == Kind.Numbers || part.Kind == Kind.Bullets && part.Text[0] == parts[i - 1].Text[0])) text.Append(tight ? "\n<!-- -->" : "\n\n<!-- -->");
                var close = tight && (part.Kind == Kind.Paragraph ? before is Kind.Heading or Kind.Fence or Kind.Rule : part.Kind == Kind.Table ? before is Kind.Heading or Kind.Fence or Kind.Rule : (part.Interrupts && (before, part.Kind) is not (Kind.Quote, Kind.Quote)) || before is Kind.Heading or Kind.Fence or Kind.Rule);
                apart |= !close;
                text.Append(close ? "\n" : "\n\n");
            }
            text.Append(part.Text);
        }
        return text.ToString();
    }

    private void Add(List<Part> parts, Block? block, Around around)
    {
        if (block is null || around.Depth > Builder.Deepest) return;
        _effort.Add(Effort.Block);
        switch (block)
        {
            case Paragraph paragraph:
                var marks = Look(paragraph.Style, around.Marks);
                if (marks is { Change: null, About: null } && (marks.Marks & Marks.Code) != 0 && paragraph.Content.Count > 0 && paragraph.Content.All(one => one is Text { Style: null or { Change: null, Comment: null } })) Fenced(parts, paragraph);
                else Put(parts, _lines.Write(Pieces(paragraph.Content, marks), Room.Page), Kind.Paragraph);
                break;
            case Heading heading:
                Heading(parts, heading, around);
                break;
            case Contents contents:
                Listed(parts, contents);
                break;
            case PageBreak when !around.Inside:
                Put(parts, "<!-- pagebreak -->", Kind.Comment);
                break;
            case Rule:
                Put(parts, around.Inside ? "___" : "---", Kind.Rule);
                break;
            case List list:
                Points(parts, list, around);
                break;
            case Table table:
                Table(parts, table, around);
                break;
            case Frame { LeftBar: not null } frame:
                var quoted = new List<Part>();
                Add(quoted, frame.Content, new Around(Look(frame.Style, around.Marks), around.Depth + 1, true));
                if (quoted.Count > 0) Put(parts, string.Join('\n', Join(quoted, tight: false, out _).Split('\n').Select(line => line.Length == 0 ? ">" : "> " + line)), Kind.Quote);
                break;
            case Chart or Shares:
                Numbers(parts, (Canvas)block, around.Marks);
                break;
            case Drawing { Description: { Length: > 0 } source, Align: var align } drawing when _look?.Formulas is { } set && set(source, true, out _) is { } formula && !source.Contains("$$", StringComparison.Ordinal) && drawing.Equals(formula.Drawing with { Align = align }):
                // A paragraph of its own, or the formula stood in the middle of the words around it.
                Put(parts, "$$\n" + source + "\n$$", Kind.Fence, interrupts: false);
                break;
            case FirstThatFits choice:
                _choices++;
                if (choice.Variants.Count > 0) Add(parts, choice.Variants[0], around.Deeper(around.Marks));
                _choices--;
                break;
            default:
                if (Shown(block) is { } picture) Put(parts, _lines.Write(Marked([picture with { Change = around.Marks.Change, About = around.Marks.About }]), Room.Page), Kind.Paragraph);
                else foreach (var (inside, style) in Within(block)) Add(parts, inside, around.Deeper(Look(style, around.Marks)));
                break;
        }
    }

    private static IEnumerable<(Block? Block, TextStyle? Style)> Within(Block block) => block switch
    {
        Column column => column.Blocks.Select(one => (one, column.Style))!,
        MultiColumn columns => columns.Blocks.Select(one => (one, columns.Style))!,
        Frame frame => [(frame.Content, frame.Style)],
        _ => Chapters.Inside(block).Select(one => (one, (TextStyle?)null)),
    };

    /// <summary>The look of text, with the one around it. What is large or red has no marks.</summary>
    private Manner Look(TextStyle? style, Manner around)
    {
        if (style is null) return around;
        var under = around.Marks;
        Set(style.Bold, Marks.Bold);
        Set(style.Italic, Marks.Italic);
        Set(style.Strike, Marks.Strike);
        if (style.Script is { } script) under = under & ~(Marks.Raised | Marks.Lowered) | (script == TextScript.Superscript ? Marks.Raised : script == TextScript.Subscript ? Marks.Lowered : Marks.None);
        if (IsCode(style)) under |= Marks.Code;
        else if (style.Font is not null) under &= ~Marks.Code;
        return new(under, style.Change?.Kind ?? around.Change, style.Comment ?? around.About);

        void Set(bool? asked, Marks mark)
        {
            if (asked is { } yes) under = yes ? under | mark : under & ~mark;
        }
    }

    private bool IsCode(TextStyle style)
    {
        if (style.Rise == _code.Rise && Bare(style) == _code) return true;
        if (_look is not null && Bare(style) == Bare(_look.Code)) return true;
        if (style.Font?.Regular is not { } font) return false;
        if (_even.TryGetValue(style.Font, out var known)) return known;
        try
        {
            return _even[style.Font] = font.Glyph('i') is not 0 and var thin && font.Glyph('m') is not 0 and var wide && font.Glyph('.') is not 0 and var stop && font.Advance(thin) == font.Advance(wide) && font.Advance(stop) == font.Advance(wide);
        }
        catch (DamagedFontException)
        {
            return _even[style.Font] = false;
        }

        static TextStyle Bare(TextStyle style) => style with { Bold = null, Italic = null, Strike = null, Script = null };
    }

    /// <summary>The content of a paragraph in pieces that are easy to write.</summary>
    /// <param name="content">The content.</param>
    /// <param name="marks">What the paragraph is like.</param>
    /// <param name="again">Whether it was read from what is written here.</param>
    /// <param name="number">What stands before it.</param>
    private List<Bit> Pieces(IReadOnlyList<Inline> content, Manner marks, bool again = false, string? number = null)
    {
        var bits = new List<Bit>(content.Count);
        if (number is { Length: > 0 }) bits.Add(new(number + " ", Marks.None) { Change = marks.Change, About = marks.About });
        _effort.Add(Effort.Inline * content.Count);
        foreach (var one in content) Take(bits, one, marks, 0);
        return again ? bits : Marked(bits);

        void Take(List<Bit> into, Inline? one, Manner marks, int depth)
        {
            void Put(Bit bit, Manner? own = null) => into.Add(bit with { Change = (own ?? marks).Change, About = (own ?? marks).About });

            Manner look;
            switch (one)
            {
                case Text text:
                    if (!again) Spend(text.Value.Length);
                    look = Look(text.Style, marks);
                    Put(new(again ? text.Value : Clean(text.Value), look.Marks), look);
                    break;
                case Link link when depth <= Shaper.Deepest:
                    _effort.Add(Effort.Inline * link.Content.Count);
                    var target = again ? link.Target : Reached(link.Target);
                    if (!again && target is not null) Spend(target.Length);
                    var inside = depth > 0 || target is null ? into : [];
                    foreach (var word in link.Content) Take(inside, word, Look(link.Style, marks), depth + 1);
                    if (inside != into) into.Add(new("", Marks.None) { Target = target, Inside = inside });
                    break;
                case Footnote note when again:
                    Put(new("^" + (note.Content is [Text { Value: var called }, ..] ? called : ""), marks.Marks) { Written = "" });
                    break;
                case Footnote note:
                    if (Name(note) is { } name) Put(new("^" + name, marks.Marks) { Written = $"[^{name}]" }, marks with { Change = note.Change?.Kind ?? marks.Change });
                    break;
                case Blank blank:
                    look = Look(blank.Style, marks);
                    Put(new(Clean(blank.Shown), look.Marks), look);
                    break;
                case InlineDrawing { Drawing.Description: { Length: 1 } sign } symbol when char.IsSymbol(sign[0]) && sign[0] > '\u2000': // a box to tick, an arrow: what it is called is what it is
                    Put(new(Clean(sign), marks.Marks & ~Marks.Code), marks with { Change = symbol.Change?.Kind ?? marks.Change });
                    break;
                case InlineDrawing { Drawing: { Description: { Length: > 0 } said } drawing } shown:
                    var line = again ? said : said.ReplaceLineEndings(" "); // a formula goes on in the next line as after a space
                    var own = marks with { Change = shown.Change?.Kind ?? marks.Change };
                    if (_look?.Formulas is not { } set) Put(Picture(said, marks.Marks), own);
                    else if (again) Put(new("$" + said, marks.Marks) { Written = "" });
                    else if (Same(set(said, false, out _))) Put(new("$" + line, marks.Marks) { Written = said.StartsWith('`') || said.Contains('$', StringComparison.Ordinal) ? $"\\({line}\\)" : $"${line}$" }, own);
                    else if (Same(set(said, true, out _))) Put(new("$" + line, marks.Marks) { Written = $"$${line}$$" }, own);
                    else Put(Picture(said, marks.Marks), own);
                    break;

                    bool Same(InlineDrawing? formula) => formula is not null && formula.Drawing.Equals(drawing) && formula.Depth.Equals(shown.Depth);
                case InlineImage { Description: { } said } image when !string.IsNullOrWhiteSpace(said):
                    Put(Picture(said, marks.Marks), marks with { Change = image.Change?.Kind ?? marks.Change });
                    break;
                case Leader:
                    Put(new(" ", Marks.None));
                    break;
                case NumberOf number:
                    look = Look(number.Style, marks);
                    Put(new(Known(() => _chapters.Find(number)) ?? "?", look.Marks), look);
                    break;
                case PageOf page:
                    look = Look(page.Style, marks);
                    Put(new(PageOf(page.Id), look.Marks), look);
                    break;
            }
        }
    }

    /// <summary>
    /// Puts what came and what went into the signs of CriticMarkup, which people who edit text know and models as well: <c>{++new++}</c>, <c>{--gone--}</c> and
    /// <c>{==text==}{&gt;&gt;a remark on it&lt;&lt;}</c>.
    /// </summary>
    private List<Bit> Marked(List<Bit> bits)
    {
        if (bits.TrueForAll(bit => bit is { Change: null, About: null, Inside: null })) return bits;
        var made = new List<Bit>(bits.Count + 4);
        ChangeKind? change = null;
        Comment? about = null;
        var kept = Marks.None; // the look of the last sign that opened something
        foreach (var one in bits)
        {
            var bit = one;
            if (bit.Inside is { Count: > 0 } inside)
            {
                // A link of one kind goes with the text around it. In another one the signs stand among its words.
                var (first, alike) = (inside[0], true);
                foreach (var word in inside) alike &= word.Change == first.Change && ReferenceEquals(word.About, first.About);
                bit = alike ? bit with { Change = first.Change, About = first.About } : bit with { Inside = Marked(inside) };
                if (alike && (first.Change is not null || first.About is not null)) bit = bit with { Inside = inside.ConvertAll(word => word with { Change = null, About = null }) };
            }
            Turn(bit.Change, bit.About, bit.Marks);
            made.Add(bit with { Change = null, About = null });
        }
        Turn(null, null, Marks.None);
        return made;

        void Turn(ChangeKind? next, Comment? remark, Marks marks)
        {
            var other = !ReferenceEquals(remark, about);
            if (next == change && !other) return;
            // Signs around bold text are bold too, or it would be in pieces.
            var before = made.Count == 0 || made[^1].Inside is not null ? Marks.None : made[^1].Marks;
            var common = before & kept;
            if (change is not null) Sign(change == ChangeKind.Inserted ? "++}" : "--}");
            if (other && about is not null)
            {
                Sign("==}");
                if (_said.Add(about) && Clean(about.Text ?? "").ReplaceLineEndings(" ").Trim() is { Length: > 0 } text)
                {
                    Spend(text.Length);
                    Sign(string.IsNullOrWhiteSpace(about.Author) ? $"{{>>{text}<<}}" : $"{{>>{Clean(about.Author).ReplaceLineEndings(" ").Trim()}: {text}<<}}");
                }
            }
            common = kept = (made.Count == 0 || made[^1] is { Inside: null, Text: var last } && (last.Length == 0 || char.IsWhiteSpace(last[^1])) ? marks : (change is null && about is null ? before : common) & marks) & ~Marks.Code;
            if (other && remark is not null) Sign("{==");
            if (next is not null) Sign(next == ChangeKind.Inserted ? "{++" : "{--");
            (change, about) = (next, remark);

            void Sign(string sign) => made.Add(new(sign, common));
        }
    }

    /// <summary>A picture is its description. Read again it is only that, too.</summary>
    private static Bit Picture(string description, Marks marks)
    {
        var said = Clean(description).ReplaceLineEndings(" ").Trim();
        if (said.Length == 0) return new("", Marks.None);
        var safe = new StringBuilder(said.Length + 10);
        foreach (var c in said)
        {
            if (c is '\\' or '[' or ']' or '*' or '_' or '`' or '<' or '&' or '~' or '$') safe.Append('\\');
            safe.Append(c);
        }
        return new(said, marks & ~Marks.Code) { Written = $"![{safe}]()" };
    }

    /// <summary>What a program needs to know of a picture, a code or a drawing. Null for other blocks.</summary>
    private static Bit? Shown(Block block)
    {
        var said = block switch
        {
            Image image => image.Description ?? "",
            Drawing drawing => drawing.Description ?? "",
            QrCode code => Coded(code.Description, "QR code", code.Text),
            Barcode code => Coded(code.Description, "Barcode", code.Text),
            Canvas canvas => canvas.Description ?? "",
            _ => null,
        };
        return said is null ? null : string.IsNullOrWhiteSpace(said) ? new Bit("", Marks.None) : Picture(said, Marks.None);

        static string Coded(string? description, string kind, string? text) => string.IsNullOrWhiteSpace(description) ? $"{kind}: {text}" : description.Contains(text ?? "", StringComparison.Ordinal) ? description : $"{description}: {text}";
    }

    /// <summary>Text without what only tells how it is laid out, or is no character at all.</summary>
    private static string Clean(string text, bool tabs = false)
    {
        var plain = true;
        foreach (var c in text) if (c < ' ' && c != '\n' && !(tabs && c == '\t') || c is '\u007F' or '\u00AD' or '\u2028' or '\u2029' || char.IsSurrogate(c)) plain = false;
        if (plain) return text;
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.ReplaceLineEndings("\n").EnumerateRunes()) // half of a character becomes U+FFFD here
            if (rune.Value == '\t') clean.Append(tabs ? '\t' : ' ');
            else if (rune.Value != 0xAD && (rune.Value == '\n' || rune.Value is >= ' ' and not 0x7F)) clean.Append(rune);
        return clean.ToString();
    }

    /// <summary>Asks for something that a document may have wrong, in which case it is not printed at all.</summary>
    private static T? Known<T>(Func<T> ask)
    {
        try
        {
            return ask();
        }
        catch (RefusedException refused) when (refused.Reason != DocumentRejection.TooMuchWork)
        {
            return default;
        }
    }

    private string? Reached(string target)
    {
        if (!target.StartsWith('#')) return Druk.Link.IsAddress(target) ? target : null;
        if (_slugs.TryGetValue(target[1..], out var slug)) return "#" + slug;
        _unknown = true;
        return null;
    }

    private string PageOf(string id)
    {
        if (!_asked) (_pages, _asked) = (Press.PagesOf(_document, new PdfOptions().MaxPages, default), true);
        return _pages is not null && _pages.TryGetValue(id, out var page) ? page.Number : "?";
    }

    /// <summary>The name of a note: what stands for it on the page, when that can be a name.</summary>
    private string? Name(Footnote note)
    {
        var place = _chapters.Place(note);
        if (place == 0) return null;
        if (_notes.TryGetValue(place, out var known)) return known.Name;
        var mark = _chapters.Note(place).Mark;
        var name = mark.Length is > 0 and < 20 && mark.All(char.IsLetterOrDigit) && !_names.Contains(mark) ? mark : string.Create(CultureInfo.InvariantCulture, $"note-{place}");
        _notes[place] = (name, note);
        _names.Add(name);
        return name;
    }

    private void Heading(List<Part> parts, Heading heading, Around around)
    {
        string? number = null;
        if (_choices == 0)
        {
            _passed++;
            number = Known(() => _chapters.Number(_passed));
        }
        var bits = Pieces(heading.Content, Look(heading.Style, around.Marks).Bare, number: number);
        var hashes = new string('#', Math.Clamp(heading.Level, 1, 6)) + " ";
        var text = _headings.Write(bits, Room.Line, hashes);
        var slug = Slug(bits);
        if (_choices == 0) _places.Add(slug);
        if (text.Length == 0) return;
        if (heading.Id is { } id && slug.Length > 0) _slugs.TryAdd(id, slug);
        Put(parts, hashes + text, Kind.Heading);
    }

    /// <summary>The name GitHub gives a heading, by which links in the text find it.</summary>
    private string Slug(List<Bit> bits)
    {
        var name = new StringBuilder();
        Walk(bits);
        var slug = name.ToString();
        var times = _times[slug] = _times.GetValueOrDefault(slug) + 1;
        return times == 1 ? slug : string.Create(CultureInfo.InvariantCulture, $"{slug}-{times - 1}");

        void Walk(List<Bit> part)
        {
            foreach (var bit in part)
                if (bit.Inside is not null) Walk(bit.Inside);
                else if (bit.Written is null || bit.Text.StartsWith('$'))
                    foreach (var c in bit.Written is null ? bit.Text.Trim('\n') : bit.Text[1..])
                        if (char.IsLetterOrDigit(c) || c is '-' or '_' || char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) name.Append(char.ToLowerInvariant(c));
                        else if (c is ' ' or '\n') name.Append('-');
        }
    }

    /// <summary>The list of contents as links. The numbers of pages say nothing where there are none.</summary>
    private void Listed(List<Part> parts, Contents contents)
    {
        var entries = (Known(() => _chapters.Listed) ?? []).Where(entry => entry.Level <= contents.Levels).ToArray();
        if (entries.Length == 0) return;
        if (_known.Count == 0) _unknown = true;
        var text = new StringBuilder();
        var above = new Stack<int>();
        foreach (var (place, level, title) in entries)
        {
            _effort.Add(Effort.Block);
            while (above.Count > 0 && above.Peek() >= level) above.Pop();
            var slug = _known.GetValueOrDefault(place);
            var words = new List<Bit> { new(Clean(title).Replace('\n', ' '), Marks.None) };
            text.Append(text.Length > 0 ? "\n" : "").Append(' ', 2 * above.Count).Append("- ").Append(_lines.Write(slug is null ? words : [new("", Marks.None) { Target = "#" + slug, Inside = words }], Room.Page));
            above.Push(level);
        }
        Put(parts, text.ToString(), Kind.Bullets);
    }

    /// <summary>Code between fences, which have more backticks than it has.</summary>
    private void Fenced(List<Part> parts, Paragraph paragraph)
    {
        _effort.Add(Effort.Inline * paragraph.Content.Count);
        foreach (var one in paragraph.Content) Spend(((Text)one).Value.Length);
        var code = Clean(string.Concat(paragraph.Content.Select(one => ((Text)one).Value)).ReplaceLineEndings("\n").Replace('\u00A0', ' '), tabs: true);
        code = string.Join('\n', code.Split('\n').Select(Neat)).TrimEnd('\n');
        var fence = new string('`', Math.Max(3, Values.Longest(code, '`') + 1));
        Put(parts, $"{fence}\n{code}{(code.Length > 0 ? "\n" : "")}{fence}", Kind.Fence);
    }

    /// <summary>A line, without spaces when there is nothing else.</summary>
    private static string Neat(string line) => line.AsSpan().IndexOfAnyExcept(' ') < 0 ? "" : line;

    private void Points(List<Part> parts, List list, Around around)
    {
        if (list.Items.Count == 0) return;
        var marks = Look(list.Style, around.Marks);
        // Druk.Markdown sets points that follow each other closely with less room than those with empty lines between them.
        var usual = _look ?? _again;
        var tight = !(list.Gap >= usual.Gap && usual.Gap > 2);
        var kinds = new List<(string Mark, string? Said)>(list.Items.Count);
        var numbers = Builder.Count(list, list.Style?.Change);
        for (var i = 0; i < list.Items.Count; i++) kinds.Add(Mark(list, list.Start + (numbers?[i] ?? i)));
        // Numbers are counted by whoever reads them, so either all of them follow one another or none is a number.
        var counted = (numbers is null || numbers.Index().All(number => number.Item == number.Index)) && kinds.TrueForAll(kind => kind.Mark.Length > 1 && kind.Mark[^1] == kinds[0].Mark[^1]) && list.Start is >= 0 and var first && (long)first + list.Items.Count < 1_000_000_000;
        var bullet = parts.Count > 0 && parts[^1] is { Kind: Kind.Bullets, Text: ['-', ..] } ? "*" : "-"; // another one than that of the list before it
        var items = new List<(string Mark, string Text)>();
        var (empty, line) = (false, false);
        for (var i = 0; i < list.Items.Count; i++)
        {
            var (mark, said) = kinds[i];
            if (!counted && mark.Length > 1) (mark, said) = ("-", mark + (said is null ? "" : " " + said));
            if (mark == "-") mark = bullet;
            var inside = new List<Part>();
            Add(inside, list.Items[i], new(marks, around.Depth + 1, true));
            var text = Join(inside, tight, out var apart);
            if (tight && apart) tight = inside.Count < 2;
            if (said is not null)
            {
                var box = said is "[ ]" or "[x]";
                var words = box ? said : _lines.Write([new(Clean(said), Marks.None)], Room.Page);
                if (inside.Count == 0) text = box ? words + " &#32;" : words; // without anything after it a box is no box
                else if (inside[0].Kind == Kind.Paragraph) text = words + " " + text;
                else text = words + (box ? " &#32;" : "") + "\n\n" + text;
            }
            if (i == 0) empty = text.Length == 0;
            line |= mark.Length == 1 && text.Length > 0 && text.AsSpan().IndexOf('\n') is var end && (end < 0 ? text : text.AsSpan(0, end)).IndexOfAnyExcept(mark[0], ' ') < 0;
            items.Add((mark, text));
        }
        // Three dashes are a line across the page. All points get another sign then, or they would be several lists.
        var whole = string.Join(tight ? "\n" : "\n\n", items.Select(item => ((line && !counted ? "+" : item.Mark) + " " + item.Text.Replace("\n", "\n" + new string(' ', item.Mark.Length + 1), StringComparison.Ordinal)).TrimEnd(' ')));
        if (whole.Contains(" \n", StringComparison.Ordinal)) whole = string.Join('\n', whole.Split('\n').Select(Neat));
        Put(parts, whole, counted ? Kind.Numbers : Kind.Bullets, !empty && (!counted || list.Start == 1));
    }

    /// <summary>What stands before a point: a dash, or a number that Markdown can have, and what has to be said besides.</summary>
    private (string Mark, string? Said) Mark(List list, int number)
    {
        var said = Clean(list.Marker?.Invoke(number) ?? "–").Trim();
        var tasks = (_look ?? _again).Tasks;
        var digits = number.ToString(CultureInfo.InvariantCulture);
        var mark = "-";
        if (said.StartsWith(digits, StringComparison.Ordinal) && said.Length > digits.Length && said[digits.Length] is '.' or ')' && (said.Length == digits.Length + 1 || said[digits.Length + 1] == ' '))
        {
            mark = said[..(digits.Length + 1)];
            said = said[mark.Length..].Trim();
            if (said.Length == 0) return (mark, null);
        }
        if (said == tasks.Open || said is "[ ]" or "☐") return (mark, "[ ]");
        if (said == tasks.Done || said is "[x]" or "☑" or "☒") return (mark, "[x]");
        return mark == "-" && (_look is not null && said == _look.Bullet.Trim() || said.Length < 3 && !said.Any(char.IsLetterOrDigit)) ? (mark, null) : (mark, said);
    }

    private void Table(List<Part> parts, Table table, Around around)
    {
        var count = table.Columns.Count;
        if (count == 0) return;
        var marks = Look(table.Style, around.Marks);
        var header = Grid(table, table.Header, marks.Light, plain: true, around.Depth);
        var body = Grid(table, table.Rows, marks, plain: false, around.Depth);
        if (table.Footer is not null) body.AddRange(Grid(table, table.Footer(new(0, table.Rows.Count, true)) ?? [], marks.Light, plain: true, around.Depth));
        if (header.Count + body.Count == 0) return;
        // There is only one row of names, so those of several come under one another in it.
        Put(parts, Written([.. Enumerable.Range(0, count).Select(i => string.Join("<br>", header.Select(row => row[i]).Where(cell => cell.Length > 0)))], table.Columns.Select(column => column.Align), body), Kind.Table);
    }

    private static string Written(string[] names, IEnumerable<Align> aligns, List<string[]> rows)
    {
        var text = new StringBuilder();
        Row(names);
        text.Append("\n|");
        foreach (var align in aligns) text.Append(align switch { Align.Right => " ---: |", Align.Centre => " :---: |", _ => " --- |" });
        foreach (var row in rows)
        {
            text.Append('\n');
            Row(row);
        }
        return text.ToString();

        void Row(string[] cells)
        {
            text.Append('|');
            foreach (var cell in cells) text.Append(' ').Append(cell).Append(cell.Length > 0 ? " |" : "|");
        }
    }

    /// <summary>The cells of some rows, each in its column. One that goes over several stands in the first of them.</summary>
    private List<string[]> Grid(Table table, IReadOnlyList<TableRow> rows, Manner marks, bool plain, int depth)
    {
        var count = table.Columns.Count;
        var taken = new int[count]; // how many more rows a cell from above goes down in a column
        var grid = new List<string[]>(rows.Count);
        foreach (var row in rows)
        {
            _effort.Add(Effort.Cell * count);
            var cells = new string[count];
            Array.Fill(cells, "");
            var at = 0;
            var look = plain ? Look(row?.Style, marks) with { Marks = marks.Marks } : Look(row?.Style, marks);
            foreach (var cell in row?.Cells ?? [])
            {
                while (at < count && taken[at] > 0) at++;
                if (at >= count) break;
                if (cell is null)
                {
                    at++;
                    continue;
                }
                var own = Look(cell.Style, Look(table.Columns[at].Style, look));
                cells[at] = InCell(cell.Content, plain ? own.Light : own, depth + 1);
                Spend(cells[at].Length + 3);
                for (var i = Math.Clamp(cell.Columns, 1, count - at); i > 0; i--, at++) taken[at] = Math.Max(1, cell.Rows);
            }
            for (var i = 0; i < count; i++) if (taken[i] > 0) taken[i]--;
            grid.Add(cells);
        }
        return grid;
    }

    /// <summary>All that stands in a cell in one line, because a table in Markdown has no others.</summary>
    private string InCell(Block? block, Manner marks, int depth)
    {
        if (block is null || depth > Builder.Deepest) return "";
        _effort.Add(Effort.Cell);
        switch (block)
        {
            case Paragraph paragraph:
                return _cells.Write(Pieces(paragraph.Content, Look(paragraph.Style, marks)), Room.Cell);
            case Heading heading:
                string? number = null;
                if (_choices == 0) number = Known(() => _chapters.Number(++_passed));
                var bits = Pieces(heading.Content, Look(heading.Style, marks).Bare, number: number);
                if (_choices == 0) _places.Add("");
                return _cells.Write(bits, Room.Cell);
            case List list:
                var numbers = Builder.Count(list, list.Style?.Change);
                return Together(list.Items.Select((item, i) => _cells.Write([new(Clean(list.Marker?.Invoke(list.Start + (numbers?[i] ?? i)) ?? "–"), Marks.None)], Room.Cell) + " " + InCell(item, Look(list.Style, marks), depth + 1)));
            case Table table:
                var rows = Grid(table, [.. table.Header, .. table.Rows, .. table.Footer?.Invoke(new(0, table.Rows.Count, true)) ?? []], Look(table.Style, marks), plain: false, depth);
                return Together(rows.Select(row => string.Join(" ", row.Where(cell => cell.Length > 0))));
            case Chart or Shares:
                var (names, values) = Data((Canvas)block, marks);
                return Together(values.Select(row => string.Join(" ", row.Where(cell => cell.Length > 0))).Prepend(string.Join(" ", names.Where(name => name.Length > 0))));
            case FirstThatFits choice:
                _choices++;
                var first = choice.Variants.Count > 0 ? InCell(choice.Variants[0], marks, depth + 1) : "";
                _choices--;
                return first;
            default:
                if (Shown(block) is { } picture) return _cells.Write(Marked([picture with { Change = marks.Change, About = marks.About }]), Room.Cell);
                return Together(Within(block).Select(one => InCell(one.Block, Look(one.Style, marks), depth + 1)));
        }

        string Together(IEnumerable<string> texts)
        {
            var all = string.Join("<br>", texts.Where(text => text.Length > 0));
            Spend(all.Length);
            return all;
        }
    }

    /// <summary>A chart is what it says about itself, and a table of its numbers.</summary>
    private void Numbers(List<Part> parts, Canvas chart, Manner marks)
    {
        if (chart.Description is { Length: > 0 } said) Put(parts, _lines.Write(Marked([Picture(said, Marks.None) with { Change = marks.Change, About = marks.About }]), Room.Page), Kind.Paragraph);
        var (names, rows) = Data(chart, marks);
        if (rows.Count > 0) Put(parts, Written(names, Enumerable.Range(0, names.Length).Select(i => i == 0 ? Align.Left : Align.Right), rows), Kind.Table);
    }

    private (string[] Names, List<string[]> Rows) Data(Canvas canvas, Manner marks)
    {
        var language = _document.Language ?? "en";
        if (canvas is Shares shares)
        {
            _effort.Add(Effort.Cell * shares.Parts.Count);
            return (["", ""], [.. shares.Parts.Where(part => part is not null).Select(part => new[] { Say(part.Name), Say(Value(part.Value, shares.Format)) })]);
        }
        var chart = (Chart)canvas;
        _effort.Add((int)Math.Min(int.MaxValue, Effort.Cell * (chart.Series.Count + 1L) * (chart.Names.Count + 1L)));
        return (["", .. chart.Series.Select(series => Say(series?.Name))], [.. chart.Names.Select((name, i) => (string[])[Say(name), .. chart.Series.Select(series => series is null || i >= series.Values.Count ? "" : Say(Value(series.Values[i], chart.Format)))])]);

        string Say(string? text) => string.IsNullOrEmpty(text) ? "" : _cells.Write(Marked([new(Clean(text), Marks.None) { Change = marks.Change, About = marks.About }]), Room.Cell);

        string Value(double value, Func<double, string>? format) => !double.IsFinite(value) ? "" : format is not null ? format(value) ?? "" : Values.Write(value, language);
    }
}
