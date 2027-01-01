using Druk.Codes;
using Druk.Pdf;

namespace Druk.Layout;

/// <summary>Draws one page. Places are counted from the top left corner; the file counts from the bottom, and only this class knows.</summary>
internal sealed partial class Painter(Resources resources, double pageHeight, ByteWriter operations, Structure? structure = null)
{
    /// <summary>What is not read aloud, as the file says it (ISO 32000-1, 14.8.2.2).</summary>
    public const string Header = "/Pagination /Subtype /Header", Footer = "/Pagination /Subtype /Footer", Watermark = "/Pagination /Subtype /Watermark", Repeated = "/Pagination", Looks = "/Layout";

    private readonly record struct State(Colour? Fill, Colour? Stroke, double LineWidth, FontUse? Font, double Size, double Opacity);

    private static readonly State Fresh = new(null, null, 1, null, 0, 1);

    private static readonly Colour[] Shades = [new(214, 40, 57), new(25, 103, 210), new(24, 128, 56), new(196, 98, 0)];

    private readonly ByteWriter _ops = operations;
    private readonly Stack<State> _saved = [];
    private State _state = Fresh;
    private int _depth; // how many blocks what is being drawn stands in
    private Tag? _tag; // whose the text is that is being drawn
    private string? _aside; // or why it is nobody's
    private object? _open; // what the last marked piece of the page belongs to: a tag or a reason

    /// <summary>Areas that open something, as left, top, right and bottom, and the element of the link when the file has tags.</summary>
    public List<(Sides Area, Lead Lead, Tag? Tag)> Links { get; } = [];

    /// <summary>What somebody has to say about text on this page, and where that stands.</summary>
    public List<(Comment Comment, Tag? Tag, List<Sides> Areas)> Remarks { get; } = [];

    /// <summary>Blocks on this page that have a name or a bookmark, and where they stand.</summary>
    public List<(Box Box, double Left, double Top)> Marked { get; } = [];

    /// <summary>Whether a line goes around every block.</summary>
    public bool ShowBlocks { get; init; }

    /// <summary>Whether something on the page can be seen through.</summary>
    public bool Transparent { get; private set; }

    public ReadOnlySpan<byte> Operations => _ops.Written;

    /// <summary>Whether what is drawn now will be read aloud, so that a word at the end of a line must not run into the next one.</summary>
    public bool IsRead => structure is not null && _aside is null;

    public void Place(Box box, double x, double y)
    {
        if (box.Marks is not null) Marked.Add((box, x, y));
        var before = _tag;
        _tag = box.Tag ?? before;
        _depth++;
        box.Draw(this, x + box.Shift, y);
        _depth--;
        _tag = before;
        if (ShowBlocks && box.Marks is { } marks) Edges(x, y, marks.Width, box.Height);
    }

    /// <summary>Its own method, because a lambda in <see cref="Place"/> would make an object for every box.</summary>
    private void Edges(double x, double y, double width, double height) => Aside(Looks, () => Panel(x, y, width, height, 0, null, new(0.35, Shades[_depth % Shades.Length]), false, false));

    /// <summary>Draws something that is not part of what the document says, such as what comes back on every page.</summary>
    public void Aside(string reason, Action draw)
    {
        var before = _aside;
        _aside = reason;
        draw();
        _aside = before;
    }

    /// <summary>Text from here on belongs to a link, until <see cref="End"/> gets back what this returns.</summary>
    public Tag? StartLink(Lead lead, Sides area)
    {
        var before = _tag;
        if (structure is not null)
        {
            _tag = before is null ? structure.Edge(lead) : _aside is null ? before.Link(lead) : before.Again(lead);
            if (lead.Note > 0 && _aside is null && before is not null) structure.StartNote(lead.Note, before);
        }
        Links.Add((area, lead, structure is null ? null : _tag));
        return before;
    }

    /// <summary>Text from here on is in another language than the document, or came or went, until <see cref="End"/> gets back what this returns.</summary>
    public Tag? StartSpan(string? language, ChangeKind? change)
    {
        var before = _tag;
        if (_aside is null) _tag = before?.Span(language, change);
        return before;
    }

    /// <summary>Remembers where a text stands that somebody has to say something about. Pieces of it one after another are one place.</summary>
    public void Remark(Comment comment, Sides area)
    {
        if (_aside is not null) return; // what comes back on every page needs no remark on every page
        if (Remarks.Count == 0 || !ReferenceEquals(Remarks[^1].Comment, comment) && Remarks[^1].Comment != comment) Remarks.Add((comment, _tag is null ? null : new Tag("Annot", _tag), []));
        var areas = Remarks[^1].Areas;
        if (areas.Count > 0 && areas[^1] is var last && last.Top == area.Top && Math.Abs(last.Right - area.Left) < 1) areas[^1] = last with { Right = area.Right };
        else if (areas.Count < 1000) areas.Add(area);
    }

    public void End(Tag? before) => _tag = before;

    /// <summary>Draws a note at the bottom of the page. It is read where its number stands, and when it comes back on another page, not again.</summary>
    public void Note(int number, bool again, Box box, double x, double y)
    {
        var before = _tag;
        _tag = structure?.Note(number);
        if (again) Aside(Repeated, () => Place(box, x, y));
        else Place(box, x, y);
        _tag = before;
    }

    /// <summary>Ends the last marked piece of the page.</summary>
    public void Finish()
    {
        if (_open is not null) _ops.Text("EMC\n");
        _open = null;
    }

    /// <summary>Sees to it that what is drawn next belongs to what it should: a tag, or nothing at all.</summary>
    private void Mark(bool looks = false)
    {
        if (structure is null) return;
        object wanted = _aside is not null ? _aside : looks || _tag is null || _tag == Tag.Decoration ? Looks : _tag;
        if (ReferenceEquals(wanted, _open)) return;
        Finish();
        _open = wanted;
        if (wanted is Tag tag) _ops.Byte((byte)'/').Text(tag.Kind).Text(" <</MCID ").Int(structure.Mark(tag)).Text(">> BDC\n");
        else _ops.Text("/Artifact <</Type ").Text((string)wanted).Text(">> BDC\n");
    }

    /// <summary>Tells where on the page a picture is, once it is known.</summary>
    private void Locate(double x, double y, double width, double height, bool inLine = false)
    {
        if (_tag is { Kind: "Figure" } tag && IsRead)
            tag.About += $" /A <</O /Layout /Placement /{(inLine ? "Inline" : "Block")} /BBox [{PdfFile.Number(x)} {PdfFile.Number(pageHeight - y - height)} {PdfFile.Number(x + width)} {PdfFile.Number(pageHeight - y)}]>>";
    }

    /// <summary>One run of glyphs in one line. The place of each is worked out in full, so rounding in the file never adds up along the line.</summary>
    public void Glyphs(FontUse font, double size, Colour colour, double x, double baseline, ReadOnlySpan<Glyph> glyphs, double perSpace)
    {
        if (!font.Font.IsColoured) Letters(font, size, colour, x, baseline, glyphs, perSpace);
        else Emblems(font, size, colour, x, baseline, glyphs, perSpace);
    }

    /// <summary>A run in which some glyphs are drawings. Their characters are there as well, not to be seen, but to be found, copied and read aloud.</summary>
    private void Emblems(FontUse font, double size, Colour colour, double x, double baseline, ReadOnlySpan<Glyph> glyphs, double perSpace)
    {
        for (int from = 0, to; from < glyphs.Length; from = to)
        {
            double start = x, scale = size / font.Font.UnitsPerEm;
            var drawn = Emblem(glyphs[from]) is not null;
            for (to = from; to < glyphs.Length && Emblem(glyphs[to]) is not null == drawn; to++) x += Step(glyphs[to]);
            Letters(font, size, colour, start, baseline, glyphs[from..to], perSpace, seen: !drawn);
            for (var i = from; drawn && i < to; start += Step(glyphs[i]), i++)
            {
                if (Emblem(glyphs[i]) is not { Form: { Operations.Length: > 0 } form } emblem) continue;
                Transparent |= form.Transparent;
                Opacity(1);
                _ops.Text("q ").Matrix(new Transform(scale, 0, 0, -scale, start + emblem.Left * scale, pageHeight - baseline + emblem.Top * scale)).Text(" cm /D").Int(resources.Drawing(form)).Text(" Do Q\n");
            }
        }

        FontUse.Emblem? Emblem(in Glyph glyph) => glyph.Slot == 0 ? null : font.InColours(glyph.Slot, colour);

        double Step(in Glyph glyph) => glyph.Advance + glyph.Kern + (glyph.Kind is GlyphKind.Space or GlyphKind.Held ? perSpace : 0);
    }

    private void Letters(FontUse font, double size, Colour colour, double x, double baseline, ReadOnlySpan<Glyph> glyphs, double perSpace, bool seen = true)
    {
        var any = false;
        foreach (ref readonly var glyph in glyphs) any |= glyph.Slot != 0;
        if (!any) return;
        Mark();
        Fill(colour);
        if (_state.Font != font || _state.Size != size)
        {
            _ops.Text("/F").Int(font.Index).Byte((byte)' ').Number(size).Text(" Tf\n");
            _state = _state with { Font = font, Size = size };
        }
        _ops.Text(seen ? "BT " : "BT 3 Tr ").Number(x).Byte((byte)' ').Number(pageHeight - baseline).Text(" Td [<");
        double wanted = 0, pen = 0;
        var together = 0;
        foreach (ref readonly var glyph in glyphs)
        {
            if (glyph.Slot == 0) continue;
            if (++together > 16_000) // PDF/A allows no string of more than 32,767 bytes, and every glyph takes two
            {
                _ops.Text("><");
                together = 1;
            }
            var drift = Math.Round((pen - wanted) * 1000 / size);
            if (drift != 0)
            {
                _ops.Byte((byte)'>').Number(drift, 0).Byte((byte)'<');
                pen -= drift * size / 1000;
            }
            _ops.Hex(glyph.Slot);
            pen += font.Width(glyph.Slot) * size / 1000;
            wanted += glyph.Advance + glyph.Kern + (glyph.Kind is GlyphKind.Space or GlyphKind.Held ? perSpace : 0);
        }
        _ops.Text(seen ? ">] TJ ET\n" : ">] TJ 0 Tr ET\n");
    }

    /// <summary>A filled rectangle: something to look nice, unless it is a line under text or through it.</summary>
    public void Rectangle(double x, double y, double width, double height, Colour colour, bool ofText = false)
    {
        if (width <= 0 || height <= 0) return;
        Mark(!ofText);
        Fill(colour);
        Point(x, y + height).Byte((byte)' ').Number(width).Byte((byte)' ').Number(height).Text(" re f\n");
    }

    public void Stroke(double x1, double y1, double x2, double y2, Line line)
    {
        if (line.Width <= 0) return;
        Mark(looks: true);
        Pen(line);
        Point(x1, y1).Text(" m ");
        Point(x2, y2).Text(" l S\n");
    }

    /// <summary>A box with an optional background and border. A side that goes on on another page stays open.</summary>
    public void Panel(double x, double y, double width, double height, double radius, Colour? background, Line? border, bool openTop, bool openBottom)
    {
        radius = Math.Min(radius, Math.Min(width, height) / 2);
        if (background is { } colour)
        {
            if (radius <= 0) Rectangle(x, y, width, height, colour);
            else
            {
                Mark(looks: true);
                Fill(colour);
                Outline(x, y, width, height, openTop ? 0 : radius, openBottom ? 0 : radius);
                _ops.Text("h f\n");
            }
        }
        if (border is not { Width: > 0 } line) return;
        Mark(looks: true);
        Pen(line);
        var half = line.Width / 2;
        (x, y, width, height, radius) = (x + half, y + (openTop ? 0 : half), width - line.Width, height - (openTop ? 0 : half) - (openBottom ? 0 : half), Math.Max(0, radius - half));
        if (!openTop && !openBottom)
        {
            if (radius <= 0) Point(x, y + height).Byte((byte)' ').Number(width).Byte((byte)' ').Number(height).Text(" re S\n");
            else
            {
                Outline(x, y, width, height, radius, radius);
                _ops.Text("s\n");
            }
            return;
        }
        double top = y, bottom = y + height, right = x + width;
        if (openTop && openBottom)
        {
            Stroke(x, top, x, bottom, line);
            Stroke(right, top, right, bottom, line);
        }
        else if (openBottom)
        {
            Point(x, bottom).Text(" m ");
            Point(x, top + radius).Text(" l ");
            if (radius > 0) Curve(x, top + radius, x, top, x + radius, top);
            else Point(x, top).Text(" l ");
            Point(right - radius, top).Text(" l ");
            if (radius > 0) Curve(right - radius, top, right, top, right, top + radius);
            Point(right, bottom).Text(" l S\n");
        }
        else
        {
            Point(x, top).Text(" m ");
            Point(x, bottom - radius).Text(" l ");
            if (radius > 0) Curve(x, bottom - radius, x, bottom, x + radius, bottom);
            else Point(x, bottom).Text(" l ");
            Point(right - radius, bottom).Text(" l ");
            if (radius > 0) Curve(right - radius, bottom, right, bottom, right, bottom - radius);
            Point(right, top).Text(" l S\n");
        }
    }

    public void Picture(Picture picture, double x, double y, double width, double height, bool inLine = false)
    {
        if (picture.Data.Mask is not null) Transparent = true;
        Mark();
        Locate(x, y, width, height, inLine);
        Opacity(1);
        double left = x, bottom = pageHeight - y - height, right = x + width, top = pageHeight - y;
        // The file has the picture as the camera stored it; the matrix turns it the way EXIF says.
        var (a, b, c, d, e, f) = picture.Turn switch
        {
            2 => (-width, 0.0, 0.0, height, right, bottom),
            3 => (-width, 0.0, 0.0, -height, right, top),
            4 => (width, 0.0, 0.0, -height, left, top),
            5 => (0.0, -height, -width, 0.0, right, top),
            6 => (0.0, -height, width, 0.0, left, top),
            7 => (0.0, height, width, 0.0, left, bottom),
            8 => (0.0, height, -width, 0.0, right, bottom),
            _ => (width, 0.0, 0.0, height, left, bottom),
        };
        _ops.Text("q ");
        Matrix(a, b, c, d, e, f).Text(" /P").Int(resources.Picture(picture)).Text(" Do Q\n");
    }

    public void Code(QrMatrix code, double x, double y, double side, int quiet, Colour colour, Colour? background)
    {
        Mark();
        Locate(x, y, side, side);
        if (background is { } behind) Rectangle(x, y, side, side, behind, ofText: true);
        Fill(colour);
        var module = side / (code.Size + 2 * quiet);
        _ops.Text("q ");
        Matrix(module, 0, 0, -module, x + quiet * module, pageHeight - y - quiet * module).Byte((byte)'\n');
        foreach (var outline in code.Outlines())
        {
            for (var i = 0; i < outline.Count; i++) _ops.Int(outline[i].X).Byte((byte)' ').Int(outline[i].Y).Text(i == 0 ? " m " : " l ");
            _ops.Text("h\n");
        }
        _ops.Text("f Q\n");
    }

    /// <summary>Draws with the paper turned around a point, in degrees against the clock.</summary>
    public void Turned(double x, double y, double degrees, Action draw)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        (sin, cos) = (Rounding.To(sin, 5), Rounding.To(cos, 5)); // sine and cosine may differ in the last digit from one processor to another
        double px = x, py = pageHeight - y;
        Mark(); // all of it is one piece, so none starts or ends while the paper is turned
        _saved.Push(_state);
        _ops.Text("q ");
        Matrix(cos, sin, -sin, cos, px - px * cos + py * sin, py - px * sin - py * cos).Byte((byte)'\n');
        draw();
        _ops.Text("Q\n");
        _state = _saved.Pop();
    }

    private void Outline(double x, double y, double width, double height, double top, double bottom)
    {
        double right = x + width, low = y + height;
        Point(x + top, y).Text(" m ");
        Point(right - top, y).Text(" l ");
        if (top > 0) Curve(right - top, y, right, y, right, y + top);
        Point(right, low - bottom).Text(" l ");
        if (bottom > 0) Curve(right, low - bottom, right, low, right - bottom, low);
        Point(x + bottom, low).Text(" l ");
        if (bottom > 0) Curve(x + bottom, low, x, low, x, low - bottom);
        Point(x, y + top).Text(" l ");
        if (top > 0) Curve(x, y + top, x, y, x + top, y);
    }

    /// <summary>A quarter of a circle from one point to another, round a corner.</summary>
    private void Curve(double fromX, double fromY, double cornerX, double cornerY, double toX, double toY)
    {
        const double Round = 0.5523;
        Point(fromX + (cornerX - fromX) * Round, fromY + (cornerY - fromY) * Round).Byte((byte)' ');
        Point(toX + (cornerX - toX) * Round, toY + (cornerY - toY) * Round).Byte((byte)' ');
        Point(toX, toY).Text(" c ");
    }

    private ByteWriter Point(double x, double y) => _ops.Number(x).Byte((byte)' ').Number(pageHeight - y);

    private ByteWriter Matrix(double a, double b, double c, double d, double e, double f) =>
        _ops.Number(a, 4).Byte((byte)' ').Number(b, 4).Byte((byte)' ').Number(c, 4).Byte((byte)' ').Number(d, 4).Byte((byte)' ').Number(e).Byte((byte)' ').Number(f).Text(" cm");

    private void Fill(Colour colour)
    {
        Opacity(colour.Opacity);
        colour = colour with { Opacity = 1 };
        if (_state.Fill == colour) return;
        Paint(colour, 'g');
        _state = _state with { Fill = colour };
    }

    private void Pen(Line line)
    {
        Opacity(line.Colour.Opacity);
        var colour = line.Colour with { Opacity = 1 };
        if (_state.Stroke != colour) Paint(colour, 'G');
        if (_state.LineWidth != line.Width) _ops.Number(line.Width).Text(" w\n");
        _state = _state with { Stroke = colour, LineWidth = line.Width };
    }

    private void Paint(Colour colour, char operation)
    {
        // Always in RGB, black too: some printers give a separate grey a different shade than the grey next to it.
        _ops.Number(colour.Red / 255.0, 3).Byte((byte)' ').Number(colour.Green / 255.0, 3).Byte((byte)' ').Number(colour.Blue / 255.0, 3).Text(operation == 'g' ? " rg\n" : " RG\n");
    }

    private void Opacity(double opacity)
    {
        opacity = Rounding.To(RefusedException.Check(opacity, "The opacity of a colour", 0, 1), 3);
        if (opacity < 1) Transparent = true;
        if (_state.Opacity == opacity) return;
        _ops.Text("/G").Int(resources.Opacity(opacity)).Text(" gs\n");
        _state = _state with { Opacity = opacity };
    }
}
