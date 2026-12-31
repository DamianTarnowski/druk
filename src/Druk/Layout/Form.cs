using System.Text;
using Druk.Pdf;

namespace Druk.Layout;

/// <summary>A drawing, or a part of one, as the file holds it: a form XObject (ISO 32000-1, 8.10) with all that its operators name.</summary>
/// <param name="box">What is seen of it, in its own places, which are counted from the top down.</param>
/// <param name="together">Whether it is seen through as one picture.</param>
internal sealed class Form(Vector.Bounds box, bool together)
{
    public ByteWriter Operations { get; } = new(256);

    /// <summary>Whether something in it can be seen through.</summary>
    public bool Transparent { get; set; }

    /// <summary>Whether there are words in it, whose look comes from around the drawing.</summary>
    public bool HasLabels { get; set; }

    private readonly List<FontUse> _fonts = [];
    private readonly List<double> _opacities = [];
    private readonly List<Form> _parts = [], _covers = [], _drawings = [];
    private readonly List<string> _blends = [];
    private readonly Dictionary<(Paint Paint, Transform Transform), int> _gradients = [];
    private readonly Dictionary<(Paint Paint, Transform Transform, Vector.Bounds Box), int> _masks = [];

    /// <summary>What is seen of it.</summary>
    public Vector.Bounds Bounds => box;

    /// <summary>Whether it is seen through as one picture, and its colours mix only with each other.</summary>
    public bool IsTogether => together;

    /// <summary>The ways to mix colours, which start at 1 as well.</summary>
    public IReadOnlyList<string> Blends => _blends;

    /// <summary>What the operators call by numbers, which start at 1.</summary>
    public (IReadOnlyList<Form> Parts, IReadOnlyList<Form> Covers, Paint[] Gradients, Paint[] Masks) All => (_parts, _covers, [.. _gradients.Keys.Select(key => key.Paint)], [.. _masks.Keys.Select(key => key.Paint)]);

    public void Uses(FontUse font)
    {
        if (!_fonts.Contains(font)) _fonts.Add(font);
    }

    public void Uses(double opacity)
    {
        if (!_opacities.Contains(opacity)) _opacities.Add(opacity);
    }

    /// <summary>Another drawing in this one, by its number in the document. Only words with emoji in them have one.</summary>
    public void Uses(Form drawing)
    {
        if (!_drawings.Contains(drawing)) _drawings.Add(drawing);
    }

    /// <summary>The number of a way to mix colours, for <c>/B1 gs</c>.</summary>
    public int Blend(string mode)
    {
        if (!_blends.Contains(mode)) _blends.Add(mode);
        return _blends.IndexOf(mode) + 1;
    }

    /// <summary>The number of a part, for <c>/X1 Do</c>.</summary>
    public int Part(Form part) => Number(_parts, part);

    /// <summary>The number of a gradient, for <c>/P1 scn</c>.</summary>
    public int Gradient(Paint paint, Transform transform) => Resources.Number(_gradients, (paint, transform));

    /// <summary>The number of a mask that lets as much through as the opacity of a gradient says, for <c>/M1 gs</c>.</summary>
    public int Mask(Paint paint, Transform transform, Vector.Bounds area) => Resources.Number(_masks, (paint, transform, area));

    /// <summary>The number of a mask that lets through only what this form paints white, for <c>/C1 gs</c>.</summary>
    public int Cover(Form white) => Number(_covers, white);

    private static int Number<T>(List<T> list, T item)
    {
        list.Add(item);
        return list.Count;
    }

    public int Write(PdfFile file, IReadOnlyDictionary<FontUse, int> fonts, Resources resources)
    {
        var text = new StringBuilder("/Resources <<");
        if (_fonts.Count > 0)
        {
            text.Append("/Font <<");
            foreach (var use in _fonts) text.Append("/F").Append(use.Index).Append(' ').Append(fonts[use]).Append(" 0 R ");
            text.Append(">> ");
        }
        if (_opacities.Count + _masks.Count + _covers.Count + _blends.Count > 0)
        {
            text.Append("/ExtGState <<");
            foreach (var opacity in _opacities) text.Append("/G").Append(resources.Opacity(opacity)).Append(' ').Append(Resources.State(opacity)).Append(' ');
            foreach (var ((paint, transform, area), index) in _masks)
            {
                var shading = Gradients.Shading(file, resources, paint, grey: true);
                var mask = file.AddStream($"/Type /XObject /Subtype /Form /BBox {Box(area)} /Group <</S /Transparency /CS /DeviceGray>> /Resources <</Shading <</S1 {shading} 0 R>>>>", new ByteWriter(64).Matrix(transform).Text(" cm /S1 sh\n").Written);
                text.Append("/M").Append(index).Append(" <</SMask <</Type /Mask /S /Luminosity /G ").Append(mask).Append(" 0 R>>>> ");
            }
            for (var i = 0; i < _blends.Count; i++) text.Append("/B").Append(i + 1).Append(" <</BM /").Append(_blends[i]).Append(">> ");
            for (var i = 0; i < _covers.Count; i++) text.Append("/C").Append(i + 1).Append(" <</SMask <</Type /Mask /S /Luminosity /G ").Append(_covers[i].Write(file, fonts, resources)).Append(" 0 R>>>> ");
            text.Append(">> ");
        }
        if (_gradients.Count > 0)
        {
            text.Append("/Pattern <<");
            foreach (var ((paint, transform), index) in _gradients)
            {
                text.Append("/P").Append(index).Append(" <</Type /Pattern /PatternType 2 /Shading ").Append(Gradients.Shading(file, resources, paint, grey: false)).Append(" 0 R /Matrix [")
                    .Append(Encoding.ASCII.GetString(new ByteWriter(64).Matrix(transform).Written)).Append("]>> ");
            }
            text.Append(">> ");
        }
        if (_parts.Count + _drawings.Count > 0)
        {
            text.Append("/XObject <<");
            for (var i = 0; i < _parts.Count; i++) text.Append("/X").Append(i + 1).Append(' ').Append(_parts[i].Write(file, fonts, resources)).Append(" 0 R ");
            foreach (var drawing in _drawings) text.Append("/D").Append(resources.Drawing(drawing)).Append(' ').Append(resources.Write(file, drawing)).Append(" 0 R ");
            text.Append(">> ");
        }
        return file.AddStream($"/Type /XObject /Subtype /Form /BBox {Box(box)}{(together ? " /Group <</S /Transparency /CS /DeviceRGB>>" : "")} {text}>>", Operations.Written);
    }

    private static string Box(Vector.Bounds box) =>
        Encoding.ASCII.GetString(new ByteWriter(64).Text("[").Exact(box.Left).Text(" ").Exact(box.Top).Text(" ").Exact(box.Right).Text(" ").Exact(box.Bottom).Text("]").Written);
}

/// <summary>Colours that change from place to place, as shadings (ISO 32000-1, 8.7.4.5).</summary>
internal static class Gradients
{
    /// <summary>The number of the shading. With <paramref name="grey"/> it says how opaque the colours are rather than which they are.</summary>
    public static int Shading(PdfFile file, Resources resources, Paint paint, bool grey)
    {
        var text = new ByteWriter(256).Text("<</ShadingType ");
        // Two colours at the very start or end: the first of them goes on outside. The function then begins a little earlier or ends a little later.
        var stops = paint is Paint.Radial { Stops: var around } ? around : ((Paint.Linear)paint).Stops;
        // By one part in 64, because programs that work out 256 colours beforehand then have the edge where it should be.
        var (before, after) = (paint is Paint.Linear && Two(0) ? 1 : 0, Two(1) ? 1 : 0);
        double from = -before / (64.0 - before - after), to = 1 + after / (64.0 - before - after);
        bool Two(double at) => stops.Where(stop => stop.Offset == at).Select(stop => stop.Colour).Distinct().Count() > 1;
        double At(double start, double end, double place) => start + (end - start) * place;
        if (paint is Paint.Radial circle)
        {
            var focus = circle.Focus ?? new(circle.X, circle.Y);
            text.Text("3 /Coords [").Exact(focus.X).Text(" ").Exact(focus.Y).Text(" 0 ").Exact(At(focus.X, circle.X, to)).Text(" ").Exact(At(focus.Y, circle.Y, to)).Text(" ").Exact(circle.Radius * to);
        }
        else
        {
            var line = (Paint.Linear)paint;
            text.Text("2 /Coords [").Exact(At(line.X1, line.X2, from)).Text(" ").Exact(At(line.Y1, line.Y2, from)).Text(" ").Exact(At(line.X1, line.X2, to)).Text(" ").Exact(At(line.Y1, line.Y2, to));
        }
        text.Text(grey ? "] /ColorSpace /DeviceGray /Extend [true true] /Function " : "] /ColorSpace /DeviceRGB /Extend [true true] /Function ");
        Function(text, stops, from, to, grey);
        return resources.Once(file, text.Text(">>").ToArray());
    }

    /// <summary>One function from each stop to the next, stitched together. Two stops at one place are a sharp edge.</summary>
    private static void Function(ByteWriter text, IReadOnlyList<Paint.Stop> stops, double start, double end, bool grey)
    {
        var parts = new List<(double End, Colour From, Colour To)>();
        double at = 0;
        var before = stops[0].Colour;
        foreach (var stop in stops)
        {
            var offset = Rounding.To((stop.Offset - start) / (end - start), 6);
            if (offset > at) parts.Add((offset, before, stop.Colour));
            (at, before) = (Math.Max(at, offset), stop.Colour);
        }
        if (at < 1) parts.Add((1, before, before));
        if (parts.Count == 1)
        {
            Simple(parts[0].From, parts[0].To);
            return;
        }
        text.Text("<</FunctionType 3 /Domain [0 1] /Functions [");
        foreach (var (_, from, to) in parts) Simple(from, to);
        text.Text("] /Bounds [");
        for (var i = 0; i < parts.Count - 1; i++) text.Exact(parts[i].End).Text(" ");
        text.Text("] /Encode [");
        foreach (var _ in parts) text.Text("0 1 ");
        text.Text("]>>");

        void Simple(Colour from, Colour to)
        {
            text.Text("<</FunctionType 2 /Domain [0 1] /N 1 /C0 [");
            Parts(from);
            text.Text("] /C1 [");
            Parts(to);
            text.Text("]>>");
        }

        void Parts(Colour colour)
        {
            if (grey) text.Number(colour.Opacity, 3);
            else text.Number(colour.Red / 255.0, 3).Text(" ").Number(colour.Green / 255.0, 3).Text(" ").Number(colour.Blue / 255.0, 3);
        }
    }
}

/// <summary>Numbers of drawings, which may be of any size. The page itself is written with two decimals.</summary>
internal static class ExactNumbers
{
    extension(ByteWriter writer)
    {
        /// <summary>A number with this many decimals at most, up to 9.</summary>
        public ByteWriter Real(double value, int decimals)
        {
            RefusedException.Check(value, "A number in a drawing", -2e9, 2e9); // PDF/A allows no larger ones
            var scale = 1L;
            for (var i = 0; i < decimals; i++) scale *= 10;
            var scaled = (long)Math.Round(value * scale, MidpointRounding.AwayFromZero);
            if (scaled < 0)
            {
                writer.Byte((byte)'-');
                scaled = -scaled;
            }
            var (whole, part) = Math.DivRem(scaled, scale);
            if (whole > 0 || part == 0) writer.Int(whole);
            if (part == 0) return writer;
            writer.Byte((byte)'.');
            for (var unit = scale / 10; part > 0; unit /= 10)
            {
                writer.Byte((byte)('0' + part / unit));
                part %= unit;
            }
            return writer;
        }

        /// <summary>A number with seven digits that count.</summary>
        public ByteWriter Exact(double value)
        {
            var decimals = 0;
            for (var size = Math.Abs(value); size < 1_000_000 && decimals < 9; size *= 10) decimals++;
            return writer.Real(value, decimals);
        }

        public ByteWriter Matrix(Transform matrix) => writer.Exact(matrix.A).Text(" ").Exact(matrix.B).Text(" ").Exact(matrix.C).Text(" ").Exact(matrix.D).Text(" ").Exact(matrix.E).Text(" ").Exact(matrix.F);
    }
}
