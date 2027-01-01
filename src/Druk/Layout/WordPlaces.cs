using System.Text;
using Druk.Typography;
using Druk.Vector;

namespace Druk.Layout;

/// <summary>Finds the places of the words of an SVG file, once their font is known.</summary>
internal static class WordPlaces
{
    /// <summary>Less than this much of their size and nobody could read them.</summary>
    private const double Least = 0.5;

    /// <summary>One line of text with the place where it starts.</summary>
    public readonly record struct Placed(TextShape Shape, TextShape.Line Line, double Left, double Baseline)
    {
        /// <summary>The line around the letters.</summary>
        public Pen? Edge { get; init; }

        /// <summary>Whether it is drawn before the letters.</summary>
        public bool EdgeUnder { get; init; }

        /// <summary>That line as a shape. Pictures of a font with colours have none.</summary>
        public Shape.Path Outline(Dictionary<Font, GlyphReader> fonts, Effort effort)
        {
            var (steps, left, start) = (new List<Shape.Step>(), Left, Left);
            var glyphs = Shape.Glyphs;
            for (var i = 0; i < glyphs.Length; i++)
            {
                ref readonly var glyph = ref glyphs[i];
                var run = Shape.Runs[glyph.Run];
                var font = run.Font.Font;
                if (glyph.Slot != 0 && !font.IsColoured)
                {
                    if (!fonts.TryGetValue(font, out var reader)) fonts[font] = reader = new(font);
                    var outline = reader.Outline(run.Font.Glyph(glyph.Slot));
                    effort.Add(1 + outline.Length / 4);
                    var scale = run.Size / font.UnitsPerEm;
                    var place = new Transform(scale, 0, 0, -scale, left, Baseline - run.Rise);
                    foreach (var step in outline) steps.Add(place.Of(step));
                }
                left += glyph.Advance + glyph.Kern;
                if (i + 1 < glyphs.Length && glyphs[i + 1].Run == glyph.Run) continue;
                double size = run.Size / font.UnitsPerEm, foot = Baseline - run.Rise, end = left - glyph.Kern;
                if (run.Underline) steps.AddRange(Vector.Outline.Box(start, foot - size * font.UnderlinePosition, end - start, size * font.UnderlineThickness, 0, 0));
                if (run.Strike) steps.AddRange(Vector.Outline.Box(start, foot - size * font.CapHeight * 0.38, end - start, size * font.UnderlineThickness, 0, 0));
                start = left;
            }
            return new(steps) { Stroke = Edge };
        }
    }

    /// <summary>
    /// All words that can be seen. The font is seldom the one that the file was drawn with, and where it is wider words may leave the drawing. Then all that hang on
    /// the same place are made smaller, just so much that they fit.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="around">The look of the text around the drawing.</param>
    /// <param name="shaper">What turns text into glyphs.</param>
    /// <param name="canvas">The edges of the drawing.</param>
    /// <param name="toCanvas">Where the places of the words lie on it.</param>
    public static List<Placed> Of(Shape.Words words, TextStyle around, Shaper shaper, Bounds canvas, Transform toCanvas)
    {
        var (parts, placed) = (words.Parts, new List<Placed>());
        var spare = 0.05 + Math.Max(canvas.Width, canvas.Height) / 10_000;
        double x = 0, y = 0;
        for (int from = 0, to; from < parts.Count; from = to)
        {
            for (to = from + 1; to < parts.Count && parts[to] is { X: null, Y: null };) to++;
            // They are moved before it is asked which part of them stands here.
            var origin = new Shape.Point((parts[from].X ?? x) + parts[from].Right, (parts[from].Y ?? y) + parts[from].Down);
            var (line, box, end) = Line(parts, from, to, origin, 1, around, shaper);
            (x, y) = (end.X, end.Y);
            var seen = box.Under(toCanvas);
            if (line.Count == 0 || !seen.Meets(canvas)) continue; // past the edge, where no program shows it
            var share = 1.0;
            var (place, over) = (toCanvas.Of(origin), 0.0);
            foreach (var (past, room) in (ReadOnlySpan<(double, double)>)[(canvas.Left - seen.Left, place.X - canvas.Left), (seen.Right - canvas.Right, canvas.Right - place.X), (canvas.Top - seen.Top, place.Y - canvas.Top), (seen.Bottom - canvas.Bottom, canvas.Bottom - place.Y)])
                if (past > spare) (share, over) = (room > 0 ? Math.Min(share, room / (room + past)) : 0, Math.Max(over, past)); // from a place outside nothing is drawn in
            if (share < Least)
            {
                var text = string.Concat(Enumerable.Range(from, to - from).Select(i => parts[i].Text));
                throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"The words '{(text.Length > 40 ? text[..40] + "..." : text)}' of an SVG file go {over:0.#} points past the edge of the drawing."));
            }
            if (share < 1) (line, _, _) = Line(parts, from, to, origin, share, around, shaper);
            placed.AddRange(line);
        }
        return placed;
    }

    /// <summary>Words that hang on one place, how much room they take from the line they stand on up to the top of their capital letters, and where the next ones would go on.</summary>
    private static (List<Placed> Line, Bounds Box, Shape.Point End) Line(Fixed<Shape.WordPart> parts, int from, int to, Shape.Point origin, double share, TextStyle around, Shaper shaper)
    {
        var found = new List<(TextShape Shape, TextShape.Line Line, double Left, double Baseline, double High, Shape.WordPart Part)>(to - from);
        double x = 0, y = 0;
        for (var i = from; i < to; i++)
        {
            var part = parts[i];
            if (i > from) (x, y) = (x + (part.Right + Kern(parts, i, around, shaper)) * share, y + part.Down * share);
            var (shape, line) = Shaped(part, share, around, shaper);
            var run = shape.Runs[0];
            var font = run.Font.Font;
            var up = run.Size / font.UnitsPerEm * part.Line switch
            {
                Shape.WordLine.Middle => font.SmallHeight / 2.0,
                Shape.WordLine.Centre => (font.Ascender + font.Descender) / 2.0,
                Shape.WordLine.Mathematical => font.Ascender / 2.0,
                Shape.WordLine.Hanging => font.Ascender * 0.8,
                Shape.WordLine.Top => font.Ascender,
                Shape.WordLine.Bottom => font.Descender,
                _ => 0,
            };
            found.Add((shape, line, x, y + up - part.Rise * share, run.Size * font.CapHeight / font.UnitsPerEm, part));
            x += line.Width;
        }
        var start = origin.X - parts[from].Anchor switch { Align.Centre => x / 2, Align.Right => x, _ => 0 };
        var (placed, box) = (new List<Placed>(found.Count), Bounds.Nothing);
        foreach (var (shape, line, left, baseline, high, part) in found)
        {
            if (part.Hidden) continue;
            var one = new Placed(shape, line, start + left, origin.Y + baseline) { Edge = part.Edge is { } edge ? edge with { Width = edge.Width * share } : null, EdgeUnder = part.EdgeUnder };
            placed.Add(one);
            box = box.With(new Bounds(one.Left, one.Baseline - high, one.Left + line.Width, one.Baseline));
        }
        return (placed, box, new(start + x, origin.Y + y));
    }

    /// <summary>
    /// How much closer the first letter of a part stands to the last one of the part before. Two letters of one font stand as close as in one word, whatever their
    /// colours.
    /// </summary>
    private static double Kern(Fixed<Shape.WordPart> parts, int at, TextStyle around, Shaper shaper)
    {
        var (before, part) = (parts[at - 1], parts[at]);
        if ((before.Style.Size, before.Style.Bold, before.Style.Italic, before.Style.LetterSpacing, before.Rise, before.Line) != (part.Style.Size, part.Style.Bold, part.Style.Italic, part.Style.LetterSpacing, part.Rise, part.Line)) return 0;
        Rune.DecodeLastFromUtf16(before.Text, out var last, out _);
        Rune.DecodeFromUtf16(part.Text, out var first, out _);
        if (Rune.IsWhiteSpace(last) || Rune.IsWhiteSpace(first)) return 0;
        var look = part.Style with { LetterSpacing = 1 }; // so that they are not joined
        return Shaped(new($"{last}{first}", look), 1, around, shaper).Line.Width - Shaped(new(last.ToString(), look), 1, around, shaper).Line.Width - Shaped(new(first.ToString(), look), 1, around, shaper).Line.Width;
    }

    private static (TextShape Shape, TextShape.Line Line) Shaped(Shape.WordPart part, double share, TextStyle around, Shaper shaper)
    {
        var style = part.Style;
        if (share < 1) style = style with { Size = style.Size * share, LetterSpacing = style.LetterSpacing * share };
        if (part.Length is not { } length) return All(style);
        // Letters that are moved apart are not joined, so they are measured with some room after each of them. What stands after the last one does not count.
        double one = All(style with { LetterSpacing = 1 }).Line.Width, letters = All(style with { LetterSpacing = 2 }).Line.Width - one;
        if (letters < 1.5) return All(style);
        var apart = Math.Clamp((length * share - one + letters) / (letters - 1), -100, 1000);
        var (set, line) = All(style with { LetterSpacing = apart });
        return (set, line with { Width = line.Width - apart });

        (TextShape Shape, TextShape.Line Line) All(TextStyle look)
        {
            // Not broken into lines, which would leave out the spaces at the end.
            var shape = shaper.Shape([new Text(part.Text)], Shaper.Combine(look, around));
            double width = 0;
            foreach (ref readonly var glyph in shape.Glyphs) width += glyph.Advance + glyph.Kern;
            return (shape, new(0, shape.Glyphs.Length, false, true, width, 0, 0, 0));
        }
    }
}
