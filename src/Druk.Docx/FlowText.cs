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

    /// <summary>The level of a heading, 10 for one that is not to be listed, or 0.</summary>
    public int Level { get; set; }

    /// <summary>The height of lines, 240 for the one the font asks for. Left out, it is that of the style.</summary>
    public int? Line { get; set; }

    /// <summary>The height of its one line in points, whatever stands in it.</summary>
    public double? Exact { get; set; }
}

internal sealed partial class Flow
{
    /// <summary>A piece of text with one look, before it is divided by font.</summary>
    /// <param name="Text">The text.</param>
    /// <param name="Look">Its complete look.</param>
    /// <param name="Target">Where it leads.</param>
    /// <param name="Field">The number Word puts there.</param>
    private readonly record struct Piece(string Text, TextStyle Look, string? Target, string? Field);

    // Kept from one paragraph to the next.
    private readonly List<Piece> _pieces = [];
    private readonly StringBuilder _run = new();
    private bool[] _held = [];
    private int _open; // the first of the bookmarks that end with the paragraph
    private int _opened;

    private void Paragraph(Place place, Look look, IReadOnlyList<Inline> content, TextStyle style)
    {
        look.Line ??= Styles.Line(style);
        // Word gives a number the look of the end of the paragraph. Druk gives it the look of the list, which is the style.
        Open(place.Style, look, place, _mark?.Number is null ? shared.Letters(style) : null);
        Say(place);
        _pieces.Clear();
        Flatten(content, style, null, 0);
        Write(style, place.Style.Letters);
        Close();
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
        part.Start("p");
        part.Start("pPr");
        if (!ReferenceEquals(style, shared.Styles.Normal)) part.Value("pStyle", style.Id);
        if (look.Next && style.Level == 0) part.Empty("keepNext");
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
        if (_mark is { Number: null })
        {
            part.Start("tabs");
            part.Start("tab");
            part.With("val", "left").With("pos", Lengths.Twips(place.Left));
            part.End();
            part.End();
        }
        Spacing();
        Indent();
        if (look.Align != Align.Left) part.Value("jc", look.Align switch { Align.Centre => "center", Align.Right => "right", _ => "both" });
        if (look.Level != style.Level) part.Value("outlineLvl", look.Level - 1);
        if (end is { } letters) Styles.Write(part, letters, style.Letters);
        if (look.Last && _section is { } section)
        {
            section();
            _section = null;
        }
        part.End();
        (_last, _lastBox) = (Written.Paragraph, place.Box);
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
        if (_watermark is { } watermark)
        {
            _watermark = null;
            Draw(watermark);
        }

        void Spacing()
        {
            var after = Lengths.Twips(look.After);
            var line = look.Line ?? style.Line;
            if (before == 0 && after == style.After && line == style.Line && look.Exact is null) return;
            part.Start("spacing");
            if (before != 0) part.With("before", before);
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
            if (left == 0 && right == 0 && first == 0 && hanging == 0) return;
            part.Start("ind");
            if (left != 0) part.With("left", left);
            if (right != 0) part.With("right", right);
            if (hanging != 0) part.With("hanging", hanging);
            else if (first != 0) part.With("firstLine", first);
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
        part.End();
    }

    /// <summary>Writes the mark of an item that Word does not count by itself, and says that the mark has found its paragraph.</summary>
    private void Say(Place place)
    {
        if (_mark is not { } mark) return;
        _mark = null;
        if (mark.Number is not null) return;
        _pieces.Clear();
        if (mark.Text.Length > 0) _pieces.Add(new(mark.Text, mark.Look, null, null));
        Write(mark.Look, place.Style.Letters);
        part.Start("r");
        part.Empty("tab");
        part.End();
    }

    private void Flatten(IReadOnlyList<Inline> content, TextStyle style, string? target, int depth)
    {
        if (depth > 32) throw new RefusedException(PdfRejection.Misplaced, "Links stand inside links over 32 deep.");
        for (var i = 0; i < content.Count; i++)
        {
            var inline = content[i];
            shared.Effort.Add(Effort.Inline + ((inline as Text)?.Value?.Length ?? 0));
            switch (inline)
            {
                case Text text:
                    if (!string.IsNullOrEmpty(text.Value)) _pieces.Add(new(Accents.Compose(text.Value), Shaper.Combine(text.Style, style), target, null));
                    break;
                case Link link:
                    var to = shared.Shaper.CheckTarget(link.Target);
                    if (to[0] == '#') shared.Want(to[1..]);
                    Flatten(link.Content, Shaper.Combine(link.Style, style), to, depth + 1);
                    break;
                case PageNumber number:
                    Field("PAGE", number.Style);
                    break;
                case PageCount count:
                    Field("NUMPAGES", count.Style);
                    break;
                case null:
                    break;
                default:
                    throw new RefusedException(PdfRejection.Misplaced, $"Druk does not know {inline.GetType().Name}.");
            }
        }

        void Field(string name, TextStyle? own)
        {
            if (footer is null) throw new RefusedException(PdfRejection.Misplaced, "Page numbers work only in headers and footers.");
            _pieces.Add(new("1", Shaper.Combine(own, style), target, name));
        }
    }

    /// <summary>Writes the pieces of a paragraph, with the spaces that hold words together by the custom of the language made into no-break spaces.</summary>
    private void Write(TextStyle style, Letters under)
    {
        if (_pieces.Count == 0) return;
        var all = _pieces.Count == 1 ? _pieces[0].Text : string.Concat(_pieces.Select(piece => piece.Text));
        if (_held.Length < all.Length) _held = new bool[Math.Max(256, all.Length)];
        var held = _held.AsSpan(0, all.Length);
        held.Clear();
        LineRules.Hold(all, shared.Document.Language, held);

        string? target = null;
        var place = 0;
        foreach (var piece in _pieces)
        {
            if (piece.Target != target)
            {
                if (target is not null) part.End();
                target = piece.Target;
                if (target is not null) OpenLink(target);
            }
            if (piece.Look.LineHeight != style.LineHeight) _notes.Add(DocxChangeKind.LineHeight, "Part of a paragraph has a height of lines of its own, and in Word all of it has one.");
            Write(piece, held.Slice(place, piece.Text.Length), under);
            place += piece.Text.Length;
        }
        if (target is not null) part.End();
    }

    private void OpenLink(string target)
    {
        part.Start("hyperlink");
        if (target[0] == '#') part.With("anchor", shared.Bookmark(target[1..]));
        else part.Xml.WriteAttributeString("r", "id", Names.Relation, part.Refer(Names.Relation + "/hyperlink", target, outside: true));
    }

    private void Write(Piece piece, ReadOnlySpan<bool> held, Letters under)
    {
        var look = piece.Look;
        var fonts = shared.Faces.Of(look.Font!, look.Bold!.Value, look.Italic!.Value);
        var link = piece.Target is null ? null : Styles.Link;
        if (piece.Field is { } field)
        {
            var letters = shared.Letters(look, fonts[0]);
            foreach (var step in (ReadOnlySpan<string>)["begin", "", "separate", "1", "end"])
            {
                part.Start("r");
                Styles.Write(part, letters, under, link);
                if (step == "")
                {
                    part.Start("instrText");
                    part.Xml.WriteAttributeString("xml", "space", null, "preserve");
                    part.Xml.WriteString($" {field} ");
                    part.End();
                }
                else if (step == "1") part.Xml.WriteElementString("w", "t", Names.Word, "1"); // until Word counts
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

        var (current, at) = (0, 0);
        Span<char> pair = stackalloc char[2];
        foreach (var rune in piece.Text.EnumerateRunes())
        {
            var here = at;
            at += rune.Utf16SequenceLength;
            if (rune.Value is '\r' or 0x200C or 0x200D or 0x2060 or 0xFEFF) continue; // say nothing in the scripts Druk sets
            var said = rune;
            if (rune.Value is '\n' or 0x2028 or 0x2029) said = new('\n');
            else if (rune.Value == '\t') said = new(' ');
            else if (!Words.IsAllowed(rune) || rune == Rune.ReplacementChar && piece.Text[here] != 0xFFFD)
            {
                _notes.Add(DocxChangeKind.Character, rune == Rune.ReplacementChar ? "The text has half of a character in it, written as U+FFFD." : $"The character U+{rune.Value:X4} was left out, because no Word file can hold it.");
                if (rune != Rune.ReplacementChar) continue;
            }
            if (said.Value == ' ' && held[here]) said = new(0xA0);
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
                    part.Start("t");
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
