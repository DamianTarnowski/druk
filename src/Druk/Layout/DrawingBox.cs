using Druk.Codes;
using Druk.Pdf;
using static Druk.Layout.RefusedException;

namespace Druk.Layout;

internal sealed class DrawingBox : Box, IPicture
{
    public double Across => _width;

    private readonly Form _form;
    private readonly double _scale, _width;

    public DrawingBox(Form form, double scale, double width, double height) => (_form, _scale, _width, Height) = (form, scale, width, height);

    public override int Lines(int most) => 1;

    public override void Draw(Painter painter, double x, double y) => painter.Drawing(_form, x, y, _width, Height, _scale);
}

/// <summary>A drawing or a picture that stands in a line of text.</summary>
/// <param name="Form">What is drawn, unless it is a picture.</param>
/// <param name="Picture">The picture, unless it is drawn.</param>
/// <param name="Scale">How much larger it is than its canvas.</param>
/// <param name="Width">Its width on the page.</param>
/// <param name="Height">Its height there.</param>
/// <param name="Description">What it shows.</param>
internal sealed record Within(Form? Form, Picture? Picture, double Scale, double Width, double Height, string? Description);

/// <summary>Bars with the text under them.</summary>
internal sealed class BarcodeBox : Box, IPicture
{
    public double Across => Width;

    /// <param name="bars">The bars.</param>
    /// <param name="look">How they look.</param>
    /// <param name="width">Width with both quiet zones.</param>
    /// <param name="height">Height with the text.</param>
    /// <param name="texts">Lines of text, from the left top corner.</param>
    public BarcodeBox(BarPattern bars, Barcode look, double width, double height, (TextShape, TextShape.Line, double, double)[] texts) => (Bars, Look, Width, Height, Texts) = (bars, look, width, height, texts);

    public BarPattern Bars { get; }

    public Barcode Look { get; }

    public double Width { get; }

    public (TextShape Shape, TextShape.Line Line, double X, double Y)[] Texts { get; }

    /// <summary>The bars: how many modules after the first one each starts, how many it takes, and how long it is.</summary>
    public IEnumerable<(int At, int Width, double Height)> Shapes()
    {
        for (int i = 0, at = 0; i < Bars.Widths.Length; at += Bars.Widths[i], i++)
            if (i % 2 == 0) yield return (at, Bars.Widths[i], Look.Height + (Look.ShowText && Bars.IsLong(at) ? BarPattern.Longer * Look.ModuleWidth : 0));
    }

    public override int Lines(int most) => 1;

    public override void Draw(Painter painter, double x, double y) => painter.Barcode(this, x, y);
}

internal sealed partial class Painter
{
    public void Drawing(Form form, double x, double y, double width, double height, double scale, bool inLine = false)
    {
        if (form.Operations.Length == 0) return;
        Mark();
        Locate(x, y, width, height, inLine);
        Transparent |= form.Transparent;
        Opacity(1);
        _ops.Text("q ").Matrix(new Transform(scale, 0, 0, -scale, x, pageHeight - y)).Text(" cm /D").Int(resources.Drawing(form)).Text(" Do Q\n");
    }

    /// <summary>A drawing or a picture in a line of text.</summary>
    public void Drawing(Within shown, double x, double y)
    {
        var before = _tag;
        if (structure is not null && _aside is null && before is not null && before != Tag.Decoration)
            _tag = string.IsNullOrWhiteSpace(shown.Description) ? Tag.Decoration : new Tag("Figure", before, $" /Alt {PdfFile.TextString(shown.Description)}");
        if (shown.Form is { } form) Drawing(form, x, y, shown.Width, shown.Height, shown.Scale, inLine: true);
        else Picture(shown.Picture!, x, y, shown.Width, shown.Height, inLine: true);
        _tag = before;
    }

    public void Barcode(BarcodeBox box, double x, double y)
    {
        var (bars, look, width, height) = (box.Bars, box.Look, box.Width, box.Height);
        Mark();
        Locate(x, y, width, height);
        if (look.Background is { } behind) Rectangle(x, y, width, height, behind, ofText: true);
        Fill(look.Colour);
        _ops.Text("q ");
        Matrix(look.ModuleWidth, 0, 0, -1, x + bars.Left * look.ModuleWidth, pageHeight - y).Byte((byte)'\n');
        foreach (var (at, wide, high) in box.Shapes()) _ops.Int(at).Text(" 0 ").Int(wide).Byte((byte)' ').Number(high).Text(" re\n");
        _ops.Text("f Q\n");
        foreach (var (shape, line, left, top) in box.Texts) shape.Draw(this, line, Align.Left, x + left, y + top, line.Width);
    }
}

internal sealed partial class Resources
{
    // Only for documents with drawings: the forms, and where the fonts of the labels are in the file.
    private Dictionary<Form, int>? _drawings;
    private Dictionary<FontUse, int>? _written;
    private Dictionary<Form, int>? _writtenForms;
    private Dictionary<string, int>? _shadings;

    /// <summary>The number of a drawing on the pages, for <c>/D1 Do</c>. Only those that are asked for go into the file.</summary>
    public int Drawing(Form form) => Number(_drawings ??= [], form);

    public static string State(double opacity) => $"<</ca {PdfFile.Number(opacity, 3)} /CA {PdfFile.Number(opacity, 3)}>>";

    /// <summary>The number of an object that may have been written before with the same contents.</summary>
    public int Once(PdfFile file, byte[] contents)
    {
        var key = System.Text.Encoding.ASCII.GetString(contents);
        if ((_shadings ??= []).TryGetValue(key, out var number)) return number;
        file.Set(number = file.Reserve(), contents);
        return _shadings[key] = number;
    }

    /// <summary>The number of a drawing in the file, which holds it once.</summary>
    public int Write(PdfFile file, Form form) => (_writtenForms ??= []).TryGetValue(form, out var number) ? number : _writtenForms[form] = form.Write(file, _written ?? [], this);

    private void WriteDrawings(PdfFile file, System.Text.StringBuilder text)
    {
        foreach (var (form, index) in _drawings ?? []) text.Append("/D").Append(index).Append(' ').Append(Write(file, form)).Append(" 0 R ");
    }
}

internal sealed partial class Builder
{
    /// <summary>For files other than PDF: a drawing with nothing wrong in it, which is the same object for the same shapes, and its size on the page.</summary>
    public (Form Form, double Width, double Height) Checked(Drawing drawing, double room, Around around)
    {
        var form = shaper.Sketcher.Make(drawing, around.Style);
        var (width, height) = DrawingSize(drawing, room);
        return (form, width, Check(height, "The height of a drawing"));
    }

    private DrawingBox MakeDrawing(Drawing drawing, double width, Around around)
    {
        var (form, wide, high) = Checked(drawing, width, around);
        return new(form, wide / drawing.CanvasWidth, wide, high) { Shift = Shift(drawing.Align ?? around.Align, width - wide), Tag = form.Operations.Length == 0 ? null : Figure(drawing.Description) };
    }

    /// <summary>Has a block draw itself. Works for every kind of file, so that all of them show the same.</summary>
    public Drawing Sketch(Canvas canvas, double room, Around around)
    {
        if (Check(canvas.Width ?? room, "The width of a canvas", 0.01) > room + 0.01) throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"A {canvas.GetType().Name.ToLowerInvariant()} is to be {canvas.Width:0.#} points wide, and there is room for {room:0.#}."));
        var drawing = canvas.Draw(new(shaper, canvas.Width ?? room, around.Style, around.Style.Language ?? document.Language)) ?? throw new RefusedException(DocumentRejection.CannotDraw, $"A {canvas.GetType().Name.ToLowerInvariant()} did not draw anything.");
        return drawing with { Align = canvas.Align ?? drawing.Align, Description = canvas.Description ?? drawing.Description };
    }

    /// <summary>How large a drawing is where there is this much room across.</summary>
    public static (double Width, double Height) DrawingSize(Drawing drawing, double room) =>
        Fit(Check(drawing.CanvasWidth, "The width of a canvas", 0.01, 1_000_000), Check(drawing.CanvasHeight, "The height of a canvas", 0.01, 1_000_000), drawing.Width, drawing.Height, 1, room, "a drawing");

    private static Need MeasureDrawing(Drawing drawing)
    {
        var width = DrawingSize(drawing, double.PositiveInfinity).Width;
        return new(Math.Min(width, 1), drawing.Width is null && drawing.Height is null ? Math.Min(width, 24) : width, width);
    }

    /// <summary>Encodes the text and finds out how wide the code is with its quiet zones.</summary>
    private static (BarPattern Bars, double Width) ReadBarcode(Barcode code)
    {
        Check(code.ModuleWidth, nameof(Barcode.ModuleWidth), 0.1, 100);
        Check(code.Height, "The height of a barcode", 1);
        if (code.QuietZone is { } quiet) Check(quiet, nameof(Barcode.QuietZone), 0, 1000);
        var bars = BarPattern.Make(code);
        return (bars, (bars.Left + bars.Modules + bars.Right) * code.ModuleWidth);
    }

    public BarcodeBox MakeBarcode(Barcode code, double room, Around around)
    {
        var (bars, width) = ReadBarcode(code);
        effort.Add(bars.Widths.Length);
        if (width > room + 0.01) throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"A barcode of {bars.Modules} modules with its quiet zones is {width:0.#} points wide, and there is room for {room:0.#}. With a {nameof(Barcode.ModuleWidth)} of {Math.Floor(room / width * code.ModuleWidth * 1000) / 1000} it would fit."));
        var (module, texts, height) = (code.ModuleWidth, new List<(TextShape, TextShape.Line, double, double)>(), code.Height);
        if (code.ShowText && bars.Groups.Length > 0)
        {
            var style = Shaper.Combine((code.Style ?? new()) with { Colour = code.Style?.Colour ?? code.Colour }, around.Style);
            if (bars.IsEan)
            {
                // Every digit stands under its seven modules. The mark between them keeps the font from moving them closer together.
                var font = style.Font!.Pick(style.Bold!.Value, style.Italic!.Value) ?? throw new RefusedException(DocumentRejection.MissingFont, "The typeface under a barcode has no such font.");
                double digit = (double)font.Advance(font.Glyph('0')) / font.UnitsPerEm, cell = BarPattern.Digit * module;
                var size = code.Style?.Size ?? Math.Max(0.5, Math.Floor(cell * 0.88 / Math.Max(digit, 0.1) * 100) / 100);
                if (digit * size > cell + 0.01) throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"Digits of size {size} are wider than their places under the barcode. Leave the size out, or make the {nameof(Barcode.ModuleWidth)} larger."));
                style = Shaper.Combine(new() { Size = size, LetterSpacing = cell - digit * size, LineHeight = 1 }, style);
                foreach (var (text, at) in bars.Groups)
                {
                    var (shape, line) = shaper.InOneLine(string.Join('\u200B', text.ToCharArray()), style, null);
                    var top = code.Height + module + (double)font.CapHeight / font.UnitsPerEm * size - line.Above;
                    texts.Add((shape, line, (bars.Left + at) * module + (cell - digit * size) / 2, top));
                    height = Math.Max(height, top + line.Above + module);
                }
                height = Math.Max(height, code.Height + BarPattern.Longer * module);
            }
            else
            {
                var wide = bars.Modules * module;
                var (shape, line) = shaper.InOneLine(bars.Groups[0].Text, style, wide);
                texts.Add((shape, line, bars.Left * module + (wide - line.Width) / 2, code.Height + 1));
                height += 1 + line.Height;
            }
        }
        return new(bars, code, width, height, [.. texts]) { Shift = Shift(code.Align ?? around.Align, room - width), Tag = Figure(code.Description ?? code.Text) };
    }
}

internal static class OneLine
{
    extension(Shaper shaper)
    {
        /// <summary>Text that is not broken into lines, in smaller letters when it would be wider than this.</summary>
        public (TextShape Shape, TextShape.Line Line) InOneLine(string text, TextStyle style, double? most)
        {
            var shape = shaper.Shape([new Text(text)], style);
            var line = shape.Break(double.PositiveInfinity, 0, false)[0];
            if (most is not { } room || line.Width <= room) return (shape, line);
            var share = room / line.Width;
            style = Shaper.Combine(new() { Size = Math.Max(0.01, Math.Floor(style.Size!.Value * share * 100) / 100), LetterSpacing = style.LetterSpacing!.Value * share }, style);
            shape = shaper.Shape([new Text(text)], style);
            return (shape, shape.Break(double.PositiveInfinity, 0, false)[0]);
        }
    }

    extension(ByteWriter writer)
    {
        public ByteWriter Colour(Colour colour) =>
            writer.Number(colour.Red / 255.0, 3).Byte((byte)' ').Number(colour.Green / 255.0, 3).Byte((byte)' ').Number(colour.Blue / 255.0, 3);
    }
}
