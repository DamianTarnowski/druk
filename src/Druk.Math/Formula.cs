using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Druk.Formulas;
using Druk.Pdf;
using Druk.Typography;

namespace Druk;

/// <summary>How a <see cref="Formula"/> looks.</summary>
public sealed record FormulaOptions
{
    /// <summary>Size of its letters in points. Scripts are smaller, as the font says.</summary>
    public double Size { get; init; } = 11;

    /// <summary>Its colour, where the formula does not say another.</summary>
    public Colour Colour { get; init; } = Colour.Black;

    /// <summary>
    /// Whether it stands in a line of text. Then sums and fractions are smaller and limits stand beside their signs, so that lines need not move apart. Otherwise it has a
    /// line of its own.
    /// </summary>
    public bool InText { get; init; }

    /// <summary>A font with the table <c>MATH</c>, such as Latin Modern Math or Cambria Math, in place of the one that comes with this package.</summary>
    public Font? Font { get; init; }

    /// <summary>
    /// The typeface of words that are not mathematics, in <c>\text</c>: mostly that of the text around. Unless given, they are in the font of the formula, which has no bold
    /// and no italic letters with accents.
    /// </summary>
    public FontFamily? Words { get; init; }

    /// <summary>
    /// Sets a formula for a place in a text, where it grows and shrinks together with that text. This is what Druk.Markdown asks for:
    /// <c>new MarkdownLook { Formulas = new FormulaOptions { Size = 10.5 }.Read }</c>.
    /// </summary>
    /// <param name="source">The formula without the dollars around it.</param>
    /// <param name="alone">Whether it has a line of its own, instead of what <see cref="InText"/> says.</param>
    /// <param name="problem">What is wrong with it, when there is no answer.</param>
    public InlineDrawing? Read(string source, bool alone, out string? problem) =>
        Formula.TryRead(source, this with { InText = !alone }, out var formula, out problem) ? new(formula.Drawing, formula.Depth) { TextSize = Size } : null;
}

/// <summary>
/// A formula written as in LaTeX, and set as in a good book. It is a <see cref="Drawing"/>, so it can stand wherever a block can:
/// <code>
/// if (Formula.TryRead(@"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}", new() { Size = 11 }, out var formula, out var problem))
///     body.Add(formula.Drawing with { Align = Align.Centre });
/// </code>
/// Its letters are text in the file and can be found and copied, as far as a formula can be read from left to right.
/// </summary>
public sealed class Formula
{
    private const double Margin = 0.1; // around everything, because edges of letters are soft on a screen

    private static readonly Lazy<Font> LazyFont = new(ReadFont);
    private static readonly ConditionalWeakTable<Font, MathTable> Tables = [];

    private Formula(string source, Drawing drawing, double depth) => (Source, Drawing, Depth) = (source, drawing, depth);

    /// <summary>The font that formulas are set in unless they ask for another: Druk Math, which is STIX Two Math 2.13 without what formulas do not need.</summary>
    public static Font DefaultFont => LazyFont.Value;

    /// <summary>What it was read from.</summary>
    public string Source { get; }

    /// <summary>The formula as a block. It is as large as it has to be, and described by its source for those who cannot see it.</summary>
    public Drawing Drawing { get; }

    /// <summary>Width in points.</summary>
    public double Width => Drawing.CanvasWidth;

    /// <summary>The whole height in points.</summary>
    public double Height => Drawing.CanvasHeight;

    /// <summary>How much of the height is under the line on which its letters stand.</summary>
    public double Depth { get; }

    /// <summary>Reads a formula. See <see cref="TryRead"/>.</summary>
    /// <exception cref="FormatException">The formula cannot be read; the message says what is wrong and where.</exception>
    public static Formula Read(string source, FormulaOptions? options = null) => TryRead(source, options, out var formula, out var problem) ? formula : throw new FormatException(problem);

    /// <summary>
    /// Reads a formula that may be anything, for example one that a language model wrote. It knows the part of LaTeX that formulas in reports are written in: letters of
    /// every alphabet, scripts, fractions, roots, sums and integrals with limits, brackets that grow, accents, matrices, cases, aligned lines, words and colours, but no
    /// commands of your own. What it does not know is refused with its name and place, and never left out quietly. Signs may also be typed as they are: <c>≤ ∑ α</c>.
    /// Several lines need no environment around them. A comma between two digits belongs to the number, as in 3,14 and 1,000.
    /// </summary>
    /// <param name="source">The formula without the dollars around it, of at most 20,000 characters.</param>
    /// <param name="options">How it looks.</param>
    /// <param name="formula">The formula, if it can be set.</param>
    /// <param name="problem">What is wrong with it, if it cannot.</param>
    public static bool TryRead(string source, FormulaOptions? options, [NotNullWhen(true)] out Formula? formula, [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new();
        (formula, problem) = (null, null);
        if (!(options.Size is >= 0.5 and <= 1000)) problem = FormattableString.Invariant($"The size of a formula is {options.Size}; it has to be from 0.5 to 1000.");
        else if (string.IsNullOrWhiteSpace(source)) problem = "The formula is empty.";
        if (problem is not null) return false;
        try
        {
            var table = Tables.GetValue(options.Font ?? DefaultFont, font => new(font));
            var box = new Setter(table, options.Size, options.Colour, options.Words).Set(Reader.Read(source, options.Size), !options.InText);
            var (drawing, depth) = new Sketch(table).Draw(box);
            if (!(Math.Max(drawing.CanvasWidth, drawing.CanvasHeight) <= 14_400)) problem = "The formula is larger than a page can be.";
            else formula = new(source, drawing with { Description = string.Join(' ', source.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) }, depth);
        }
        catch (Exception wrong) when (wrong is WrongFormulaException or DamagedFontException)
        {
            problem = wrong.Message;
        }
        return formula is not null;
    }

    private static Font ReadFont()
    {
        const string Name = "DrukMath";
        using var stream = typeof(Formula).Assembly.GetManifestResourceStream(Name) ?? throw new InvalidOperationException($"The font {Name} is missing from the assembly.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Font.Load(data);
    }

    /// <summary>Turns boxes into shapes. Glyphs that stand on one line, one after another, become one piece of text.</summary>
    private sealed class Sketch(MathTable table)
    {
        private readonly List<Shape> _shapes = [];
        private readonly List<(GlyphBox Box, double X)> _line = [];
        private double _base, _left, _right, _high, _low;
        private int _steps;

        private const int MostSteps = 300_000; // of all signs put together from pieces

        public (Drawing, double Depth) Draw(Box whole)
        {
            (_right, _high, _low) = (Math.Max(whole.Width, 0), whole.Height, whole.Depth);
            // First what it takes up with the ends of leaning letters, and then the shapes with their places on that canvas.
            Reach(whole, 0, 0);
            Place(whole, Margin - _left, Margin + _high);
            Finish();
            double width = Math.Max(_right - _left, 0) + 2 * Margin, height = Math.Max(_high + _low, 0) + 2 * Margin;
            return (new(Rounded(width), Rounded(height), _shapes), Rounded(_low + Margin));
        }

        private static double Rounded(double value) => Rounding.To(value, 4);

        private void Reach(Box box, double x, double y)
        {
            if (box is GlyphBox glyph && ReferenceEquals(glyph.Font, table.Font))
            {
                var (reach, unit) = (table.Reach(glyph.Glyph), glyph.Size / glyph.Font.UnitsPerEm);
                (_left, _right) = (Math.Min(_left, x + reach.Left * unit), Math.Max(_right, x + reach.Right * unit));
            }
            var end = box is PiecesBox or RuleBox or LineBox || box is GlyphBox { Font: var font } && !ReferenceEquals(font, table.Font) ? x + box.Width : x;
            if (box is not { Parts.Count: 0 } || box is GlyphBox or PiecesBox or RuleBox or LineBox) (_left, _right, _high, _low) = (Math.Min(_left, x), Math.Max(_right, end), Math.Max(_high, y + box.Height), Math.Max(_low, box.Depth - y));
            foreach (var part in box.Parts) Reach(part.Box, x + part.X, y + part.Y);
        }

        private void Place(Box box, double x, double y)
        {
            switch (box)
            {
                case GlyphBox glyph:
                    // A combining accent takes no room of its own, so it does not fit in between letters.
                    if (_line.Count > 0 && (_line[^1].Box is var last && (!ReferenceEquals(last.Font, glyph.Font) || last.Size != glyph.Size || last.Colour != glyph.Colour) || Math.Abs(_base - y) > 1e-6 || x < _line[^1].X)) Finish();
                    _base = y;
                    _line.Add((glyph, x));
                    return;
                case PiecesBox pieces:
                    Finish();
                    var unit = pieces.Size / table.Font.UnitsPerEm;
                    var steps = new List<Shape.Step>();
                    foreach (var (one, across, up, stretch) in pieces.Pieces)
                    {
                        Shape.Point On(Shape.Point place) => new(Rounded(x + (across + place.X * (pieces.Across ? stretch : 1)) * unit), Rounded(y - (up + place.Y * (pieces.Across ? 1 : stretch)) * unit));
                        if ((_steps += table.Outline(one).Length) > MostSteps) throw new WrongFormulaException("The formula has too many parts.");
                        foreach (var step in table.Outline(one)) steps.Add(new(step.Kind, On(step.First), On(step.Second), On(step.End)));
                    }
                    if (pieces.Line is { Length: > 0 } over)
                    {
                        double left = Rounded(x + pieces.Width), right = Rounded(x + pieces.Width + over.Length), top = Rounded(y - pieces.Height), bottom = Rounded(y - pieces.Height + over.Thickness);
                        steps.AddRange([Shape.Step.Move(left, top), Shape.Step.Line(left, bottom), Shape.Step.Line(right, bottom), Shape.Step.Line(right, top), Shape.Step.Close]);
                    }
                    _shapes.Add(new Shape.Path(steps) { Fill = pieces.Colour });
                    return;
                case RuleBox rule:
                    Finish();
                    if (rule.Width > 0) _shapes.Add(new Shape.Rectangle(Rounded(x), Rounded(y - rule.Height), Rounded(rule.Width), Rounded(rule.Height)) { Fill = rule.Colour });
                    return;
                case LineBox line:
                    Finish();
                    var (from, to) = line.Rises ? (y + line.Depth, y - line.Height) : (y - line.Height, y + line.Depth);
                    _shapes.Add(new Shape.Line(Rounded(x), Rounded(from), Rounded(x + line.Width), Rounded(to)) { Stroke = new(line.Thickness, line.Colour) });
                    return;
            }
            foreach (var part in box.Parts) Place(part.Box, x + part.X, y - part.Y);
        }

        private void Finish()
        {
            if (_line.Count == 0) return;
            var signs = new Shape.Sign[_line.Count];
            for (var i = 0; i < signs.Length; i++) signs[i] = new(_line[i].Box.Glyph, _line[i].Box.Means, i + 1 < signs.Length ? _line[i + 1].X - _line[i].X : _line[i].Box.Width);
            var first = _line[0];
            _shapes.Add(new Shape.Signs(first.Box.Font, first.Box.Size, first.Box.Colour, Rounded(first.X), Rounded(_base), Fixed<Shape.Sign>.Of(signs)));
            _line.Clear();
        }
    }
}
