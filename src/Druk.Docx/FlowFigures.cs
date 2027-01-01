using System.Globalization;
using Druk.Codes;
using Druk.Layout;
using static Druk.Layout.RefusedException;

namespace Druk.Docx;

internal sealed partial class Flow
{
    /// <summary>Whether a frame can be paragraphs with borders, which is what people make in Word, instead of a table with one cell.</summary>
    private static bool IsText(Frame frame)
    {
        const double Widest = 31; // room between a border and the text
        var padding = frame.Padding;
        return frame.MinHeight <= 0 && Math.Max(Math.Max(padding.Left, padding.Right), Math.Max(padding.Top, padding.Bottom)) <= Widest
            && (frame.Border?.Width ?? 0) <= Border.Thickest && (frame.LeftBar?.Width ?? 0) <= Border.Thickest && OnlyText(frame.Content, 0);

        static bool OnlyText(Block? block, int depth) => block switch
        {
            Paragraph paragraph => paragraph.FirstLineIndent == 0, // paragraphs that start in different places do not stand in one frame
            Heading => true,
            Column column => depth < 8 && column.Blocks.Count is > 0 and <= 100 && column.Blocks.All(one => OnlyText(one, depth + 1)),
            _ => false,
        };
    }

    private void Frame(Frame frame, Place place, double before, double after, bool next, bool last)
    {
        var own = Math.Min(Check(frame.Width ?? place.Width, "The width of a frame"), place.Width);
        Check(frame.CornerRadius, nameof(Druk.Frame.CornerRadius));
        Check(frame.MinHeight, nameof(Druk.Frame.MinHeight));
        Builder.Sideways(frame);
        var line = frame.Border is { Width: > 0 } ? frame.Border : null;
        var bar = frame.LeftBar is { Width: > 0 } ? frame.LeftBar : line;
        var fill = frame.Background is { } background ? _notes.Solid(background) : (int?)null;
        var padding = frame.Padding;
        if (frame.CornerRadius > 0 && (line is not null || fill is not null)) _notes.Add(DocxChangeKind.RoundedCorners, "The rounded corners of a frame are square.");
        var shift = Shift(frame.Align ?? place.Around.Align, place.Width - own);
        var visible = line is not null || bar is not null || fill is not null;
        if (frame.Content is null && !visible)
        {
            _room += before + Math.Max(frame.MinHeight, padding.Down) + after;
            _asked = true;
            return;
        }
        double right = line?.Width ?? 0, left = right + (frame.LeftBar?.Width ?? 0);
        place = place.Inside(shift, place.Width - own - shift).With(frame.Style, frame.Align);
        if (frame.Content is { } content && IsText(frame) && place.Box is null && _mark is null)
        {
            var inside = place.Inside(left + padding.Left, right + padding.Right);
            _path.Add(new(nameof(Druk.Frame.Content)));
            if (!visible) Block(content, inside, before + padding.Top, after + padding.Bottom, next, last);
            else
            {
                var box = new Box(Edge(line, padding.Top), Edge(bar, padding.Left), Edge(line, padding.Bottom), Edge(line, padding.Right), fill);
                if (box == _lastBox) Fill(0);
                // Without a line above or below there is nothing to keep the room on that side, so it stands outside.
                Block(content, inside with { Box = box }, before + (box.Top is null ? padding.Top : 0), after + (box.Bottom is null ? padding.Bottom : 0), next, last);
            }
            _path.RemoveAt(_path.Count - 1);
            return;
        }
        BeforeTable(place, before);
        var side = Border.Of(line, _notes);
        var grid = OpenTable(place.Left, [own], new(side, Border.Of(bar, _notes), side, side, null), null, null, padding);
        OpenRow(header: false, place.Together, frame.MinHeight - padding.Down - right, place.Around.Style.Change); // Word adds the room at the edges and the line
        OpenCell(grid[0], 1, null, null, fill, padding, padding, VerticalAlign.Top);
        _path.Add(new(nameof(Druk.Frame.Content)));
        next |= place.Together;
        Cell(frame.Content, place.Cell(own - left - right - padding.Across, next), next);
        _path.RemoveAt(_path.Count - 1);
        part.End();
        part.End();
        CloseTable(after);

        // Colour goes only as far as the borders, so a frame without them has some in the colour of its background.
        Border? Edge(Line? line, double space) => Border.Of(line, _notes, space) ?? (fill is { } colour && space > 0 ? new(2, colour, Border.Points(space)) : null);
    }

    private void Rule(Rule rule, Place place, Look look)
    {
        var length = Math.Min(Check(rule.Width ?? place.Width, "The length of a rule"), place.Width);
        var thickness = Check(rule.Line.Width, "The thickness of a line");
        look.Before = Drop(place, look.Before);
        var shift = Shift(rule.Align ?? place.Around.Align, place.Width - length);
        look.Exact = Hair;
        Box? box = null;
        if (thickness > Border.Thickest) (box, look.Exact) = (new(null, null, null, null, _notes.Solid(rule.Line.Colour)), thickness); // so thick that it is a line of text in this colour
        else if (Border.Of(rule.Line, _notes) is { } line) box = new(null, null, line, null, null);
        if (box is not null && box == _lastBox) Fill(0);
        var hollow = _last == Written.Table;
        Open(shared.Styles.Normal, look, place.Inside(shift, place.Width - length - shift) with { Box = box });
        _hollow = hollow;
        Close();
    }

    private void Image(Image image, Place place, Look look)
    {
        var (width, height) = Builder.PictureSize(image, place.Width);
        look.Align = image.Align ?? place.Around.Align;
        Figure(place, look, shared.File(image.Picture), width, height, image.Description, image.Picture.Turn);
    }

    private void Code(QrCode code, Place place, Look look)
    {
        // The same questions as for paper.
        Check(code.Size, "The size of a QR code", 1);
        Check(code.QuietZone, nameof(QrCode.QuietZone), 0, 40);
        if (!Enum.IsDefined(code.Correction)) throw new RefusedException(DocumentRejection.WrongNumber, $"There is no correction {code.Correction} of QR codes.");
        Check(code.Colour.Opacity, "The opacity of a colour", 0, 1);
        Check(code.Background?.Opacity ?? 1, "The opacity of a colour", 0, 1);
        var text = code.Text ?? "";
        for (var i = 0; i < text.Length; i++)
            if (char.IsSurrogatePair(text, i)) i++;
            else if (char.IsSurrogate(text[i])) throw new RefusedException(DocumentRejection.Misplaced, "The text of a QR code has half of a character in it.");
        var matrix = QrMatrix.Make(text, code.Correction) ?? throw new RefusedException(DocumentRejection.TooMuchForQrCode, $"{text.Length} characters are too many for one QR code.");
        shared.Effort.Add(matrix.Size * matrix.Size / 8);
        look.Align = code.Align ?? place.Around.Align;
        Figure(place, look, shared.File(code, matrix), code.Size, code.Size, code.Description ?? text, 1);
    }

    private void Drawing(Drawing drawing, Place place, Look look)
    {
        double width, height;
        Form form;
        try
        {
            (form, width, height) = _builder.Checked(drawing, place.Width, place.Around);
        }
        catch (RefusedException refused) when (refused.In(_builder.Way.ToString())) { throw; } // which shape it is
        if (form.Operations.Length == 0) // nothing to see, but it takes its room
        {
            _room += look.Before + height + look.After;
            _asked = true;
            return;
        }
        look.Align = drawing.Align ?? place.Around.Align;
        var style = place.Around.Style;
        var file = shared.File(form, width, height, tracer => tracer.Trace(drawing, style));
        Figure(place, look, file.Name + ".png", width, height, drawing.Description, 1, file.Name + ".svg");
    }

    /// <summary>Asks of a drawing in a line of text what is asked for paper.</summary>
    private (Form Form, double Width, double Height) Measure(InlineDrawing shown, TextStyle style)
    {
        var drawing = shown.Drawing ?? throw new RefusedException(DocumentRejection.Misplaced, "A drawing in a line of text is missing.");
        Check(shown.Depth, "How far a drawing reaches below its line", -2000, 2000);
        try
        {
            var (form, width, height) = _builder.Checked(drawing, Lengths.Most, new(style, Align.Left));
            var larger = Shaper.Larger(shown.TextSize, style);
            return (form, Check(width * larger, "The width of a drawing"), Check(height * larger, "The height of a drawing"));
        }
        catch (RefusedException refused) when (refused.In(_builder.Way.ToString())) { throw; }
    }

    /// <summary>Whether something can lie under a page in Word as well.</summary>
    public static bool CanLieUnder(Block block) => block is Druk.Image or Druk.Drawing;

    /// <summary>A picture under a whole page.</summary>
    private void Under(Block block, double width, double height)
    {
        var cover = Builder.Cover(block, width, height);
        var (left, top) = cover is var (_, x, y) ? (x, y) : (0.0, 0.0);
        if (block is Image image)
        {
            var (wide, high) = Builder.PictureSize(cover is { } all ? image with { Width = all.Width } : image, cover?.Width ?? width);
            if (cover is null) left = Shift(image.Align ?? Align.Left, width - wide);
            Picture(shared.File(image.Picture), wide, high, "", image.Picture.Turn, null, under: (left, top));
        }
        else if (block is Drawing drawing)
        {
            if (cover is { } all) drawing = drawing with { Width = all.Width };
            var style = shared.Styles.Normal.Look;
            var (form, wide, high) = _builder.Checked(drawing, cover?.Width ?? width, new(style, Align.Left));
            if (cover is null) left = Shift(drawing.Align ?? Align.Left, width - wide);
            if (form.Operations.Length == 0) return;
            var file = shared.File(form, wide, high, tracer => tracer.Trace(drawing, style));
            Picture(file.Name + ".png", wide, high, "", 1, file.Name + ".svg", under: (left, top));
        }
    }

    /// <summary>A drawing in a line of text.</summary>
    private void Drawing(InlineDrawing shown, TextStyle style)
    {
        var (form, width, height) = Measure(shown, style);
        var (drawing, lower) = (shown.Drawing, shown.Depth * Shaper.Larger(shown.TextSize, style) - style.Rise!.Value);
        var file = shared.File(form, width, height, tracer => tracer.Trace(drawing, style));
        Picture(file.Name + ".png", width, height, drawing.Description, 1, file.Name + ".svg", (int)Math.Round(-2 * lower));
    }

    /// <summary>A picture in a line of text.</summary>
    private void Picture(InlineImage shown, TextStyle style)
    {
        var (width, height, depth) = Shaper.Measure(shown, style);
        Picture(shared.File(shown.Picture), width, height, shown.Description, shown.Picture.Turn, null, (int)Math.Round(-2 * (depth - style.Rise!.Value)));
    }

    private void Code(Barcode code, Place place, Look look)
    {
        // Where there is no room for it a PDF is refused. Here it is made to fit, as columns of tables are, because whoever edits the file can mend it.
        var box = _builder.MakeBarcode(code, Lengths.Most, place.Around);
        var tight = box.Width > place.Width + 0.01;
        if (tight) _notes.Add(DocxChangeKind.Width, "A barcode is narrower than it was to be, because there is no room for it. Try whether it can be read.");
        look.Align = code.Align ?? place.Around.Align;
        var key = (code.Text, code.Kind, code.ModuleWidth, code.Height, code.QuietZone, code.Colour, code.Background, Shown: code.ShowText ? (code.Style, place.Around.Style) : default);
        var file = shared.File(key, box.Width, box.Height, tracer => tracer.Trace(box));
        Figure(place, look, file.Name + ".png", box.Width, box.Height, code.Description ?? code.Text, 1, file.Name + ".svg", told: tight);
    }

    /// <summary>A paragraph with nothing but a picture.</summary>
    private void Figure(Place place, Look look, string file, double width, double height, string? description, byte turn, string? outlines = null, bool told = false)
    {
        var scale = Math.Min(1, Math.Min(place.Width / width, place.Height / height));
        if (scale < 0.999 && !told) _notes.Add(DocxChangeKind.Width, "A picture was made smaller, because there is no room for it.");
        look.Line = 240; // more room for a line would be more room for the picture
        Open(place.Style, look, place);
        Say(place);
        Track(look.Change, () => Picture(file, width * scale, height * scale, description, turn, outlines));
        Close();
    }

    /// <param name="file">The picture.</param>
    /// <param name="width">Its width once turned.</param>
    /// <param name="height">Its height once turned.</param>
    /// <param name="description">What it shows.</param>
    /// <param name="turn">How it is turned, as in EXIF.</param>
    /// <param name="outlines">The same picture as SVG, for a Word that knows it.</param>
    /// <param name="rise">How much higher it stands than the letters beside it, in halves of a point.</param>
    /// <param name="under">Where on the paper it lies under the text, when it does not stand in a line.</param>
    private void Picture(string file, double width, double height, string? description, byte turn, string? outlines, int rise = 0, (double Left, double Top)? under = null)
    {
        // A picture that lies on its side is given as large as it was before turning, and beside it how much it sticks out of that place once turned.
        var lies = turn >= 5;
        var (cx, cy) = lies ? (Lengths.Emus(height), Lengths.Emus(width)) : (Lengths.Emus(width), Lengths.Emus(height));
        var (aside, above) = lies ? (Math.Max(0, (cy - cx) / 2), Math.Max(0, (cx - cy) / 2)) : (0, 0);
        var number = shared.Next();
        var (xml, words) = (part.Xml, Words.InAttribute(description));
        part.Start("r");
        if (rise != 0)
        {
            part.Start("rPr");
            part.Value("position", rise);
            part.End();
        }
        part.Start("drawing");
        InText(under is null ? "inline" : "anchor");
        foreach (var side in (ReadOnlySpan<string>)["distT", "distB", "distL", "distR"]) Number(side, 0);
        if (under is var (left, top))
        {
            foreach (var name in (ReadOnlySpan<string>)["simplePos", "relativeHeight", "locked"]) Number(name, 0);
            foreach (var name in (ReadOnlySpan<string>)["behindDoc", "layoutInCell", "allowOverlap"]) Number(name, 1);
            InText("simplePos");
            Number("x", 0);
            Number("y", 0);
            part.End();
            From("positionH", left);
            From("positionV", top);
        }
        InText("extent");
        Number("cx", cx);
        Number("cy", cy);
        part.End();
        InText("effectExtent");
        Number("l", aside);
        Number("t", above);
        Number("r", aside);
        Number("b", above);
        part.End();
        if (under is not null)
        {
            InText("wrapNone");
            part.End();
        }
        InText("docPr");
        About();
        if (description is not null && words.Trim().Length == 0) Decoration();
        part.End();
        Drawing("graphic");
        Drawing("graphicData");
        xml.WriteAttributeString("uri", Names.Picture);
        Pic("pic");
        Pic("nvPicPr");
        Pic("cNvPr");
        About();
        part.End();
        Pic("cNvPicPr");
        part.End();
        part.End();
        Pic("blipFill");
        Drawing("blip");
        xml.WriteAttributeString("r", "embed", Names.Relation, part.Refer(Names.Relation + "/image", file));
        if (outlines is not null)
        {
            Drawing("extLst");
            Drawing("ext");
            xml.WriteAttributeString("uri", "{96DAC541-7B7A-43D3-8B79-37D633B846F1}");
            xml.WriteStartElement("asvg", "svgBlip", Names.SvgPicture);
            xml.WriteAttributeString("r", "embed", Names.Relation, part.Refer(Names.Relation + "/image", outlines));
            part.End();
            part.End();
            part.End();
        }
        part.End();
        Drawing("stretch");
        Drawing("fillRect");
        part.End();
        part.End();
        part.End();
        Pic("spPr");
        Drawing("xfrm");
        // EXIF orientations: a mirror first and a turn after it, in 60,000ths of a degree with the clock.
        if (turn switch { 3 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 } is > 0 and var degrees) Number("rot", degrees * 60_000);
        if (turn is 2 or 5 or 7) Number("flipH", 1);
        if (turn == 4) Number("flipV", 1);
        Drawing("off");
        Number("x", 0);
        Number("y", 0);
        part.End();
        Drawing("ext");
        Number("cx", cx);
        Number("cy", cy);
        part.End();
        part.End();
        Drawing("prstGeom");
        xml.WriteAttributeString("prst", "rect");
        Drawing("avLst");
        part.End();
        part.End();
        for (var i = 0; i < 7; i++) part.End(); // spPr, pic, graphicData, graphic, inline, drawing, r

        void From(string name, double points)
        {
            InText(name);
            xml.WriteAttributeString("relativeFrom", "page");
            xml.WriteElementString("wp", "posOffset", Names.InText, ((long)Math.Round(points * 12_700)).ToString(CultureInfo.InvariantCulture));
            part.End();
        }

        void InText(string name) => xml.WriteStartElement("wp", name, Names.InText);

        void Drawing(string name) => xml.WriteStartElement("a", name, Names.Drawing);

        void Pic(string name) => xml.WriteStartElement("pic", name, Names.Picture);

        void Number(string name, long value) => xml.WriteAttributeString(name, value.ToString(CultureInfo.InvariantCulture));

        // Says that there is nothing to tell to those who cannot see it, instead of leaving them to wonder.
        void Decoration()
        {
            Drawing("extLst");
            Drawing("ext");
            xml.WriteAttributeString("uri", "{C183D7F6-B498-43B3-948B-1728B52AA6E4}");
            xml.WriteStartElement("adec", "decorative", "http://schemas.microsoft.com/office/drawing/2017/decorative");
            Number("val", 1);
            part.End();
            part.End();
            part.End();
        }

        void About()
        {
            Number("id", number);
            xml.WriteAttributeString("name", $"Picture {number}");
            if (words.Length > 0) xml.WriteAttributeString("descr", words);
        }
    }
}
