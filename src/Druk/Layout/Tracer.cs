using Druk.Pdf;
using Druk.Codes;
using Druk.Typography;
using Druk.Vector;
using static Druk.Shape;

namespace Druk.Layout;

/// <summary>
/// Turns drawings and barcodes into scenes, for files that are not PDF. It asks no questions: a drawing has to have been through <see cref="Sketcher"/> before.
/// </summary>
internal sealed class Tracer(Shaper shaper, Effort effort)
{
    private readonly Dictionary<Font, GlyphReader> _fonts = [];
    private readonly Dictionary<Font, ColourGlyphs> _colours = [];

    private static readonly TextStyle Nothing = new();

    // Only a shaper that is lenient lets these happen.

    /// <summary>Whether some character of a label is in no font, and so not in the drawing.</summary>
    public bool Misses { get; private set; }

    /// <summary>Whether some label is upright or not bold because its typeface has no such font.</summary>
    public bool IsPlain { get; private set; }

    /// <summary>Forgets what was wrong with earlier drawings.</summary>
    public void Forget() => (Misses, IsPlain) = (false, false);

    public Scene Trace(Drawing drawing, TextStyle around) => new(drawing.CanvasWidth, drawing.CanvasHeight, Trace(drawing.Shapes, around, new(0, 0, drawing.CanvasWidth, drawing.CanvasHeight), Transform.None));

    public Scene Trace(BarcodeBox box)
    {
        var (bars, look, texts) = (box.Bars, box.Look, box.Texts);
        var layers = new List<Layer>();
        if (Sketcher.Ready(look.Background is { } background ? (Paint)background : null) is { } behind) layers.Add(new Layer.Ink(Outline.Box(0, 0, box.Width, box.Height, 0, 0), false, behind.Paint, null));
        if (Sketcher.Ready(look.Colour) is { } ink)
        {
            var steps = new List<Step>(bars.Widths.Length * 3);
            foreach (var (at, width, height) in box.Shapes()) steps.AddRange(Outline.Box((bars.Left + at) * look.ModuleWidth, 0, width * look.ModuleWidth, height, 0, 0));
            layers.Add(new Layer.Ink(steps, false, ink.Paint, null));
        }
        foreach (var (shape, line, left, top) in texts) Write(shape, line, left, top + line.Above, layers);
        return new(box.Width, box.Height, layers) { Module = look.ModuleWidth };
    }

    private List<Layer> Trace(IReadOnlyList<Shape> shapes, TextStyle around, Bounds canvas, Transform toCanvas)
    {
        var layers = new List<Layer>(shapes.Count);
        foreach (var shape in shapes)
        {
            effort.Add(1);
            switch (shape)
            {
                case Figure figure:
                    var fill = figure is Shape.Line ? null : Sketcher.Ready(figure.Fill)?.Paint;
                    var pen = figure.Stroke is { Width: > 0 } stroke && Sketcher.Ready(stroke.Paint) is { } look ? stroke with { Paint = look.Paint } : null;
                    if (fill is null && pen is null) break;
                    var steps = Outline.Of(figure);
                    effort.Add(steps.Count);
                    if (steps.Count > 0) layers.Add(new Layer.Ink(steps, figure.EvenOdd, fill, pen));
                    break;
                case Shape.Group { Blend: not (null or Shape.Group.Apart) }:
                    break; // only the shades of flags, which a small picture does without
                case Shape.Group group:
                    var clip = group.Clip switch
                    {
                        null => null,
                        Several several => several.Figures.Select(one => (Outline.Of(one), one.EvenOdd)).ToArray(),
                        var one => [(Outline.Of(one), one.EvenOdd)],
                    };
                    var opacity = Rounding.To(group.Opacity, 3);
                    if (opacity == 0 || clip is not null && clip.All(one => one.Item1.Count == 0)) break;
                    var inside = Trace(group.Shapes, around, canvas, group.Transform.Then(toCanvas));
                    if (inside.Count == 0) break;
                    if (clip is null && opacity == 1 && group.Transform == Transform.None) layers.AddRange(inside);
                    else layers.Add(new Layer.Group(inside, group.Transform, opacity, clip));
                    break;
                case Label { Text.Length: > 0 } label:
                    var asked = Shaper.Combine(label.Style, around);
                    IsPlain |= asked.Font!.Pick(asked.Bold!.Value, asked.Italic!.Value) is null;
                    var place = Sketcher.Place(label, around, shaper);
                    Write(place.Shape, place.Line, place.Left, place.Baseline, layers);
                    break;
                case Words words:
                    foreach (var part in words.Parts)
                    {
                        var wanted = Shaper.Combine(part.Style, around);
                        IsPlain |= wanted.Font!.Pick(wanted.Bold!.Value, wanted.Italic!.Value) is null;
                    }
                    foreach (var one in WordPlaces.Of(words, around, shaper, canvas, toCanvas))
                    {
                        var edge = one.Edge is null ? [] : Trace([one.Outline(_fonts, effort)], around, canvas, toCanvas);
                        if (one.EdgeUnder) layers.AddRange(edge);
                        Write(one.Shape, one.Line, one.Left, one.Baseline, layers);
                        if (!one.EdgeUnder) layers.AddRange(edge);
                    }
                    break;
                case Signs signs:
                    var (set, all, x, y) = Sketcher.Place(signs, shaper);
                    Write(set, all, x, y, layers);
                    break;
            }
        }
        return layers;
    }

    /// <summary>One line of text as outlines, with each look in a layer of its own.</summary>
    private void Write(TextShape shape, TextShape.Line line, double left, double baseline, List<Layer> layers)
    {
        var glyphs = shape.Glyphs[line.Start..line.End];
        for (int from = 0, to; from < glyphs.Length; from = to)
        {
            var run = shape.Runs[glyphs[from].Run];
            var font = run.Font.Font;
            if (!_fonts.TryGetValue(font, out var reader)) _fonts[font] = reader = new(font);
            double start = left, scale = run.Size / font.UnitsPerEm, foot = baseline - run.Rise;
            var steps = new List<Step>();
            if (font.IsColoured && !_colours.ContainsKey(font)) _colours[font] = font.ReadColours();
            for (to = from; to < glyphs.Length && glyphs[to].Run == glyphs[from].Run; to++)
            {
                ref readonly var glyph = ref glyphs[to];
                if (glyph.Slot != 0)
                {
                    var number = run.Font.Glyph(glyph.Slot);
                    if (font.IsColoured && _colours[font].Draw(number, run.Colour) is var (picture, before, above, _))
                        layers.Add(new Layer.Group(Trace(picture.Shapes, Nothing, default, Transform.None), new(scale, 0, 0, scale, left + before * scale, foot - above * scale), 1, null));
                    else
                    {
                        var outline = reader.Outline(number);
                        effort.Add(1 + outline.Length / 4);
                        var place = new Transform(scale, 0, 0, -scale, left, foot);
                        foreach (var step in outline) steps.Add(place.Of(step));
                    }
                }
                else Misses |= glyph.Kind == GlyphKind.Visible;
                left += glyph.Advance + glyph.Kern;
            }
            var end = left - glyphs[to - 1].Kern;
            var thickness = run.Size * font.UnderlineThickness / font.UnitsPerEm;
            if (run.Underline) steps.AddRange(Outline.Box(start, foot - run.Size * font.UnderlinePosition / font.UnitsPerEm, end - start, thickness, 0, 0));
            if (run.Strike) steps.AddRange(Outline.Box(start, foot - run.Size * font.CapHeight * 0.38 / font.UnitsPerEm, end - start, thickness, 0, 0));
            if (steps.Count > 0 && Sketcher.Ready(run.Colour) is { } look) layers.Add(new Layer.Ink(steps, false, look.Paint, null));
        }
    }
}
