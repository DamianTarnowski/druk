using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Druk.Formulas;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Formulas: what the reader understands and refuses, and where the parts stand.</summary>
public class MathTests
{
    private const double Size = 18; // so that one unit of the width of a space in formulas is a point

    private sealed record Sign(string Means, ushort Glyph, double X, double Y, double Size, Colour Colour)
    {
        public double End => X + Formula.DefaultFont.Advance(Glyph) * Size / 1000;
    }

    private static Formula Set(string source, bool inText = false) => Formula.TryRead(source, new() { Size = Size, InText = inText }, out var formula, out var problem) ? formula : throw new InvalidOperationException(problem);

    private static string Refuse(string source)
    {
        Assert.False(Formula.TryRead(source, null, out var formula, out var problem));
        Assert.Null(formula);
        return problem;
    }

    private static List<Sign> Signs(Formula formula)
    {
        var all = new List<Sign>();
        foreach (var signs in formula.Drawing.Shapes.OfType<Shape.Signs>())
        {
            var x = signs.X;
            foreach (var (glyph, means, advance) in signs.Glyphs)
            {
                all.Add(new(means, glyph, x, signs.Y, signs.Size, signs.Colour));
                x += advance;
            }
        }
        return all;
    }

    /// <summary>What stands in a formula, one sign after another, with letters of the alphabets for formulas as plain ones.</summary>
    private static string Text(string source) => string.Concat(Signs(Set(source)).Select(sign => sign.Means)).Normalize(NormalizationForm.FormKC);

    private static Sign One(Formula formula, string means) => Assert.Single(Signs(formula), sign => sign.Means.Normalize(NormalizationForm.FormKC) == means);

    [Theory]
    [InlineData("a+b", 4, 4)] // for two things
    [InlineData("a=b", 5, 5)] // a relation
    [InlineData("a,b", 0, 3)]
    [InlineData("-b", null, 0)] // for one thing
    [InlineData("(a=-b)", 5, 0)]
    [InlineData("(-b)", 0, 0)]
    [InlineData("a:b", 5, 5)]
    [InlineData(@"a\colon b", 0, 3)]
    [InlineData(@"a\times b", 4, 4)]
    [InlineData(@"a{+}b", 0, 0)]
    [InlineData(@"a\mathbin{+}b", 4, 4)]
    [InlineData(@"a\to b", 5, 5)]
    [InlineData(@"a/b", 0, 0)]
    [InlineData("3,14", 0, 0)]
    [InlineData("|-b|", 0, 0)] // a line that opens
    [InlineData("|a|-b", 4, 4)]
    [InlineData("|a|^2-b", null, 4)]
    [InlineData("||a|-|b||", 4, 4)] // lines within lines
    [InlineData(@"\| |a|-|b| \|", 4, 4)]
    [InlineData("P(a|b)-P(c|d)", 4, 4)] // no brackets
    [InlineData(@"\biggl(-b\biggr)", null, 0)]
    [InlineData(@"a\equiv b\pmod{-n}", null, 0)]
    public void Neighbours_have_the_room_that_their_kinds_ask_for(string source, int? before, int after)
    {
        var signs = Signs(Set(source));
        var middle = signs.FindLastIndex(sign => sign.Means is "+" or "=" or "," or "−" or ":" or "×" or "→" or "/");
        if (before is { } room) Assert.Equal(room, signs[middle].X - signs[middle - 1].End, 0.001);
        Assert.Equal(after, signs[middle + 1].X - signs[middle].End, 0.001);
    }

    [Fact]
    public void Among_scripts_only_names_and_big_signs_keep_their_room()
    {
        var signs = Signs(Set("x^{a+b=c}"));
        for (var i = 2; i < signs.Count; i++) Assert.Equal(0, signs[i].X - signs[i - 1].End, 0.001);
        var name = Signs(Set(@"x^{2\sin y}"));
        Assert.Equal(3 * 0.7, name[2].X - name[1].End, 0.001);
    }

    [Theory]
    [InlineData(@"\alpha\le\infty", "α≤∞")]
    [InlineData("α ≤ ∞", "α≤∞")]
    [InlineData(@"\mathbb{R}^{n}", "Rn")]
    [InlineData("x²", "x2")]
    [InlineData("∫₀¹ a₁₂²", "∫10a212")]
    [InlineData("a'", "a′")]
    [InlineData(@"\text{jeśli } x", "jeśli x")]
    [InlineData(@"\operatorname{sgn} x", "sgnx")]
    [InlineData(@"\{a\}\%\$\&\_\#", "{a}%$&_#")]
    [InlineData(@"\not=", "≠")]
    [InlineData(@"\frac12", "12")]
    [InlineData(@"\sqrt2", "√2")]
    [InlineData(@"\left.x\right|", "x|")]
    [InlineData(@"x^\alpha_\beta", "xαβ")]
    [InlineData(@"{a \over b}", "ab")]
    [InlineData(@"\begin{align}[a,b] &= c\end{align}", "[a,b]=c")]
    [InlineData(@"\begin{aligned}[t][a,b] &= c\end{aligned}", "[a,b]=c")]
    [InlineData(@"\begin{matrix}a \\ [min]\end{matrix}", "a[min]")]
    [InlineData(@"\textup{for all }x", "for all x")]
    [InlineData(@"\texttt{a - b}", "a - b")]
    [InlineData(@"\textsf{max value}", "max value")]
    public void What_is_written_is_what_is_set(string source, string wanted) => Assert.Equal(wanted, Text(source));

    [Fact]
    public void Letters_lean_and_digits_and_names_do_not()
    {
        var signs = Signs(Set(@"2x\sin y\mathrm{d}\Gamma"));
        Assert.Equal(["2", "𝑥", "s", "i", "n", "𝑦", "d", "Γ"], signs.Select(sign => sign.Means));
    }

    [Fact]
    public void Limits_stand_over_and_under_on_a_line_of_their_own_and_beside_in_text()
    {
        var display = Set(@"\sum_{i}^{n}");
        var (sum, below, above) = (One(display, "∑"), One(display, "i"), One(display, "n"));
        Assert.True(above.Y < sum.Y - Size && below.Y > sum.Y + Size / 2, $"{above} {sum} {below}");
        Assert.InRange((above.X + above.End) / 2, sum.X, sum.End);
        var text = Set(@"\sum_{i}^{n}", inText: true);
        Assert.True(One(text, "n").X >= One(text, "∑").End && One(text, "i").X >= One(text, "∑").End);
        Assert.True(text.Height < display.Height);
        // One may ask for the other way.
        Assert.True(One(Set(@"\sum\nolimits_{i}"), "i").X >= One(Set(@"\sum\nolimits_{i}"), "∑").End);
        Assert.True(One(Set(@"\int\limits_{i}"), "i").X < One(Set(@"\int\limits_{i}"), "∫").End);
        Assert.True(One(Set(@"\int_{i}"), "i").X > One(Set(@"\int_{i}"), "∫").X + 5);
    }

    [Fact]
    public void Brackets_grow_with_what_is_between_them()
    {
        double last = 0;
        foreach (var inside in new[] { "x", @"\frac{a}{b}", @"\frac{\frac{a}{b}}{\frac{c}{d}}", @"\begin{matrix}1\\2\\3\\4\\5\\6\\7\\8\end{matrix}" })
        {
            var height = Set($@"\left({inside}\right)").Height;
            Assert.True(height > last + 1, $"{inside}: {height} after {last}");
            last = height;
        }
        // The highest are put together from pieces, and no pieces leave a hole: the bar between two hooks reaches both.
        var pieces = Set(@"\left( \begin{matrix}1\\2\\3\\4\\5\\6\\7\\8\end{matrix} \right)").Drawing.Shapes.OfType<Shape.Path>().ToArray();
        Assert.Equal(2, pieces.Length);
        foreach (var path in pieces)
        {
            var parts = new List<(double Top, double Bottom)>();
            foreach (var step in path.Steps)
            {
                if (step.Kind == StepKind.Move) parts.Add((step.End.Y, step.End.Y));
                else if (step.Kind != StepKind.Close) parts[^1] = (Math.Min(parts[^1].Top, step.End.Y), Math.Max(parts[^1].Bottom, step.End.Y));
            }
            parts.Sort();
            Assert.True(parts.Count >= 3);
            for (var i = 1; i < parts.Count; i++) Assert.True(parts[i].Top <= parts[i - 1].Bottom + 0.0002, $"{parts[i - 1]} {parts[i]}");
        }
    }

    [Fact]
    public void Sizes_end_with_the_braces_and_words_have_small_sums()
    {
        Assert.Equal(Size, One(Set(@"\textcolor{red}{\scriptstyle a}b"), "b").Size);
        Assert.Equal(Size, One(Set(@"a\pmod{\scriptstyle n}b"), "b").Size);
        Assert.Equal(Set(@"\sum_a^b", inText: true).Height, Set(@"\text{$\sum_a^b$}").Height, 0.001);
        Assert.True(Set(@"\sum_a^b").Height > Set(@"\text{$\sum_a^b$}").Height + 5);
    }

    [Fact]
    public void Half_a_character_is_refused_also_among_words()
    {
        foreach (var source in new[] { "a \ud83d", "\\text{a\ud83d}", "\\tag{\ude00}", "\\text{\ude00\ud83d}" }) Assert.Contains("half a character", Refuse(source));
        Assert.Equal("a", Text("\\text{a}"));
    }

    [Fact]
    public void Nothing_reaches_over_the_edge_and_lines_do_not_cross_accents()
    {
        var words = Druk.Fonts.Liberation.Sans;
        Assert.True(Formula.TryRead(@"a\mathrlap{\text{hello}}", new() { Size = Size, Words = words }, out var formula, out _));
        Assert.True(formula.Width > Size * 2);
        double Line(string text) => Assert.Single((Formula.TryRead(text, new() { Size = Size, Words = words }, out var one, out var problem) ? one : throw new InvalidOperationException(problem)).Drawing.Shapes.OfType<Shape.Rectangle>()) is var line ? one.Height - one.Depth - line.Y : 0;
        Assert.True(Line(@"\overline{\text{Ż}}") > Line(@"\overline{\text{Z}}") + 2);
        Assert.True(Line(@"\underline{\text{Ą}}") < Line(@"\underline{\text{A}}") - 2);
    }

    [Fact]
    public void Long_double_lines_are_one_piece()
    {
        var paths = Set(@"\left\| \begin{matrix}1\\2\\3\\4\\5\\6\\7\\8\end{matrix} \right\|").Drawing.Shapes.OfType<Shape.Path>().ToArray();
        Assert.Equal(2, paths.Length);
        Assert.All(paths, path => Assert.Equal(2, path.Steps.Count(step => step.Kind == StepKind.Move)));
        // The most that one formula can ask for has an end.
        Assert.Contains("too many", Refuse(@"\left( \begin{matrix}" + string.Concat(Enumerable.Repeat(@"1\\", 300)) + @"\end{matrix}" + string.Concat(Enumerable.Repeat(@"\middle(", 1500)) + @"\right)"));
    }

    [Fact]
    public void A_root_covers_what_is_in_it()
    {
        foreach (var inside in new[] { "x", "y", @"\frac{a}{b}", @"\sum_{i=1}^{n} x_i", @"\frac{\frac{a}{b}}{\frac{c}{d}}" })
        {
            var formula = Set($@"\sqrt{{{inside}}}");
            var line = formula.Drawing.Shapes.OfType<Shape.Rectangle>().FirstOrDefault(one => one.Y < 2 && one.X > 2);
            var end = line is not null ? line.X + line.Width : formula.Drawing.Shapes.OfType<Shape.Path>().First().Steps.Max(step => step.End.X);
            Assert.True(end >= Signs(formula)[^1].End - 0.01, inside);
        }
    }

    [Fact]
    public void Parts_of_a_fraction_do_not_touch_the_line()
    {
        var formula = Set(@"\frac{y^2_j}{\hat{A}}");
        var line = Assert.Single(formula.Drawing.Shapes.OfType<Shape.Rectangle>());
        Assert.True(One(formula, "j").Y < line.Y && One(formula, "A").Y - 0.66 * Size > line.Y + line.Height);
        // The line is at the height of a minus.
        var both = Set(@"\frac{a}{b}-c");
        var rule = Assert.Single(both.Drawing.Shapes.OfType<Shape.Rectangle>());
        Assert.Equal(One(both, "−").Y - 0.258 * Size, rule.Y + rule.Height / 2, 0.02);
    }

    [Fact]
    public void Columns_stand_as_asked()
    {
        var formula = Set(@"\begin{array}{lcr} a & b & c \\ aaaaa & bbbbb & ccccc \end{array}");
        var signs = Signs(formula);
        Assert.Equal(signs[0].X, signs[3].X, 0.001);
        Assert.Equal((signs[1].X + signs[1].End) / 2, (signs[8].X + signs[12].End) / 2, 0.001);
        Assert.Equal(signs[2].End, signs[^1].End, 0.001);

        var lines = Signs(Set(@"\begin{aligned} a &= b \\ aaa+a &= c \\ &= d \end{aligned}")).Where(sign => sign.Means == "=").ToArray();
        Assert.Equal(3, lines.Length);
        Assert.All(lines, line => Assert.Equal(lines[0].X, line.X, 0.001));
        Assert.Equal(Set("a &= b \\\\ c &= d").Width, Set(@"\begin{aligned}a &= b \\ c &= d\end{aligned}").Width, 0.001);
    }

    [Fact]
    public void The_line_of_the_letters_is_known()
    {
        foreach (var source in new[] { "x", "x_i", @"\frac{a}{b}+x", @"\int_0^1 x", @"\begin{pmatrix}1\\2\\3\end{pmatrix}x" })
        {
            var formula = Set(source);
            Assert.Equal(formula.Height - formula.Depth, Signs(formula).Last(sign => sign.Means == "𝑥").Y, 0.001);
            Assert.Equal((formula.Width, formula.Height), (formula.Drawing.CanvasWidth, formula.Drawing.CanvasHeight));
        }
        Assert.Equal(Set("x_{12}^{-1}").Drawing.Shapes, Set("x₁₂⁻¹").Drawing.Shapes);
        Assert.Equal(2 * Set("x_i^2").Width, Formula.Read("x_i^2", new() { Size = 2 * Size }).Width, 0.21); // the margin around it does not grow
    }

    [Fact]
    public void Colours_reach_as_far_as_their_braces()
    {
        var signs = Signs(Set(@"a\color{red}{b}c\textcolor[HTML]{0000FF}{d}{\color{#00FF00}ef}g"));
        Assert.Equal([Colour.Black, signs[1].Colour, Colour.Black, Colour.Hex("#0000FF"), Colour.Hex("#00FF00"), Colour.Hex("#00FF00"), Colour.Black], signs.Select(sign => sign.Colour));
        Assert.NotEqual(Colour.Black, signs[1].Colour);
    }

    [Theory]
    [InlineData(@"a+\foo{b}", @"\foo", 3)]
    [InlineData(@"\frac{a}", "", null)]
    [InlineData(@"{a", "", null)]
    [InlineData(@"a}", "", 2)]
    [InlineData(@"\left(a", "", null)]
    [InlineData(@"a\right)", "", 2)]
    [InlineData(@"a^b^c", "", 4)]
    [InlineData(@"\begin{matrix}a", "", null)]
    [InlineData(@"\begin{matrix}a\end{pmatrix}", "matrix", null)]
    [InlineData(@"\begin{tikzpicture}\end{tikzpicture}", "tikzpicture", null)]
    [InlineData(@"\color{nocolour}x", "nocolour", null)]
    [InlineData(@"\newcommand{\R}{x}", @"\newcommand", 1)]
    [InlineData("a 漢", "漢", 3)]
    [InlineData("a \u0001", "", 3)]
    [InlineData("a \ud83d", "", null)]
    [InlineData("a$b", "", 2)]
    [InlineData("a = 20% of b", "%", 7)] // in LaTeX the rest would be a comment, which nobody who writes this wants
    [InlineData(@"x\", "", null)]
    [InlineData(@"\text{a", "", null)]
    [InlineData(@"{a \over b \over c}", @"\over", 12)]
    [InlineData(@"\sqrt[3", "", null)]
    [InlineData(@"\mathbb{ą}", "", null)]
    [InlineData("  ", "empty", null)]
    public void What_it_does_not_know_is_refused_by_name_and_place(string source, string name, int? place)
    {
        var problem = Refuse(source);
        Assert.Contains(name, problem, StringComparison.Ordinal);
        if (place is { } at) Assert.Contains($"(character {at})", problem, StringComparison.Ordinal);
        Assert.EndsWith(".", problem, StringComparison.Ordinal);
        Assert.Equal(problem, Assert.Throws<FormatException>(() => Formula.Read(source)).Message);
    }

    /// <summary>Formulas as people and language models write them.</summary>
    public static readonly string[] Known =
    [
        @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}", @"\int_{-\infty}^{\infty} e^{-x^2}\,dx = \sqrt{\pi}", @"f(x) = \sum_{n=0}^{\infty} \frac{f^{(n)}(a)}{n!}(x-a)^n",
        @"A = \begin{pmatrix} a_{11} & \cdots & a_{1n} \\ \vdots & \ddots & \vdots \\ a_{m1} & \cdots & a_{mn} \end{pmatrix}", @"|x| = \begin{cases} x & \text{if } x \geq 0 \\ -x & \text{if } x < 0 \end{cases}",
        @"\begin{aligned} (a+b)^2 &= (a+b)(a+b) \\ &= a^2 + 2ab + b^2 \end{aligned}", @"\sigma = \sqrt{\frac{1}{N}\sum_{i=1}^{N}(x_i-\mu)^2}", @"\hat{\beta} = (X^T X)^{-1} X^T y",
        @"\operatorname{softmax}(z)_i = \frac{e^{z_i}}{\sum_{j=1}^{K} e^{z_j}}", @"\lim_{x \to 0} \frac{\sin x}{x} = 1", @"\cfrac{1}{1+\cfrac{1}{1+\cfrac{1}{1+x}}}", @"\binom{n}{k} = \frac{n!}{k!(n-k)!}",
        @"\left( \int_a^b |f(x)|^2 \, dx \right)^{1/2}", @"\sqrt[3]{x^3+y^3}", @"\underbrace{a + b + \cdots + z}_{26} \quad \overbrace{x+y}^{\text{sum}}", @"\oint_C \mathbf{F} \cdot d\mathbf{r} = \iint_S (\nabla \times \mathbf{F}) \cdot d\mathbf{S}",
        @"A \xrightarrow{\text{heat}} B \xleftarrow[T]{} C", @"\left. \frac{df}{dx} \right|_{x=0} = \left\langle \psi \middle| H \middle| \psi \right\rangle", @"\left[ \begin{array}{cc|c} 1 & 2 & 3 \\ \hline 4 & 5 & 6 \end{array} \right]",
        @"\sum_{\substack{0 \le i \le m \\ 0 < j < n}} P(i, j)", @"\boxed{E = mc^2} \quad \cancel{x} \quad \not\in \quad \overline{AB} \quad \widehat{ABC} \quad \overrightarrow{AB}",
    ];

    [Fact]
    public void A_broken_source_is_set_or_refused_and_never_breaks_anything()
    {
        var random = new Random(2026);
        string[] pieces = ["{", "}", "[", "]", "&", @"\\", "^", "_", "'", @"\left(", @"\right)", @"\left", @"\right", @"\middle|", @"\frac", @"\sqrt", @"\sum", @"\begin{matrix}", @"\end{matrix}", @"\begin{array}{c|c}", @"\hline", @"\text{", @"\hat", @"\color{red}",
            @"\over", @"\limits", @"\not", @"\", "$", "%", "\n", "漢", "\ud800", "\0", "1", "x", "é", "\u0301", @"\big", @"\operatorname*", @"\xrightarrow", @"\displaystyle", @"\hspace{1cm}", @"\\[5pt]", "#", "~", "²"];
        var (set, refused) = (0, 0);
        for (var i = 0; i < 6000; i++)
        {
            var source = new StringBuilder(Known[random.Next(Known.Length)]);
            for (var changes = random.Next(1, 5); changes > 0; changes--)
            {
                var at = random.Next(source.Length);
                if (random.Next(3) == 0) source.Remove(at, Math.Min(random.Next(1, 8), source.Length - at));
                else source.Insert(at, pieces[random.Next(pieces.Length)]);
                if (source.Length == 0) source.Append('x');
            }
            if (Formula.TryRead(source.ToString(), null, out var formula, out var problem))
            {
                set++;
                Assert.True(formula.Width is > 0 and < 14400 && formula.Height is > 0 and < 14400 && double.IsFinite(formula.Depth), source.ToString());
                if (i % 20 == 0) Document(formula.Drawing).Print();
            }
            else
            {
                refused++;
                Assert.False(string.IsNullOrEmpty(problem));
            }
        }
        Assert.True(set > 500 && refused > 500, $"{set} set, {refused} refused");
    }

    [Fact]
    public void A_source_made_to_take_long_does_not()
    {
        string Many(string one, int count) => string.Concat(Enumerable.Repeat(one, count));
        string[] sources =
        [
            Many("{", 20000), Many(@"\frac{", 3000), Many(@"\sqrt{", 39) + "x" + Many("}", 39), Many(@"\left(", 39) + "x" + Many(@"\right)", 39), Many(@"\left(", 3000), Many("x^{", 39) + "x" + Many("}", 39), Many("x", 9999), Many("&", 20000), Many(@"\\", 10000),
            @"\begin{matrix}" + Many(Many("x&", 60) + @"x\\", 100) + @"\end{matrix}", Many(@"\begin{matrix}", 1400), Many(@"\begin{pmatrix}a\\b\\c\\d\\e\\f\\g\\", 30) + "x" + Many(@"\end{pmatrix}", 30), Many(@"\left|\left|x\right|\right|", 700),
            @"\left(\rule{1cm}{10000cm}\right)", @"\left(\begin{matrix}a" + Many(@"\\[1000em]a", 1000) + @"\end{matrix}\right)", @"\hspace{99999999999999999999em}x", @"x\kern-1e99em", Many(@"\hat{", 39) + "x" + Many("}", 39), @"\overbrace{" + Many("x", 9000) + "}",
            Many(@"\underbrace{", 39) + "x" + Many("}", 39), Many("x'", 5000), Many("'", 9000), Many(@"\color{red}", 1800), Many(@"\not", 5000) + "=", Many(@"\displaystyle ", 1400), Many(@"\big", 5000), "x" + Many("_a", 5000), Many("|", 9999), Many("|]", 5000), Many("a|", 5000), Many("[|", 5000),
        ];
        Set("x");
        foreach (var source in sources)
        {
            var clock = Stopwatch.GetTimestamp();
            if (Formula.TryRead(source, null, out var formula, out _)) Document(formula.Drawing).ToPdf();
            var time = Stopwatch.GetElapsedTime(clock);
            Assert.True(time < TimeSpan.FromSeconds(1), $"{source[..Math.Min(30, source.Length)]}: {time}");
        }
    }

    [Fact]
    public void Letters_of_a_formula_are_text_in_the_file()
    {
        var formula = Set(@"E = mc^2 + \sqrt{x}");
        Assert.Equal(@"E = mc^2 + \sqrt{x}", formula.Drawing.Description);
        // What stands in a drawing is read by PDFium in eng/judge.py. Here it is enough that the letters are there with their meaning.
        var file = Document(formula.Drawing).Read();
        Assert.Contains(file.Numbers, number => file.Object(number).Contains("/ToUnicode", StringComparison.Ordinal) && Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(number), "ToUnicode"))).Contains("D835DC38", StringComparison.OrdinalIgnoreCase));
        Assert.IsType<PdfResult.Done>((Document(formula.Drawing) with { Title = "x", Language = "en" }).ToPdf(new() { Standard = PdfStandard.PdfA2a }));
        Assert.IsType<SvgResult.Done>(Document(formula.Drawing).ToSvg());
    }

    [Fact]
    public void The_same_formula_gives_the_same_file()
    {
        foreach (var source in Known)
        {
            var (one, two) = (Set(source), Set(source));
            Assert.Equal(one.Drawing, two.Drawing);
            Assert.Equal(Document(one.Drawing).Print().Bytes, Document(two.Drawing).Print().Bytes);
        }
    }

    [Fact]
    public void Another_font_is_asked_for_its_own_measures()
    {
        var problem = "";
        Assert.False(Formula.TryRead("x", new() { Font = Druk.Fonts.Liberation.Sans.Regular }, out _, out problem));
        Assert.Contains("MATH", problem, StringComparison.Ordinal);
        Assert.False(Formula.TryRead("x", new() { Size = double.NaN }, out _, out _));
        Assert.Contains("ą", Refuse(@"\textbf{ą}"), StringComparison.Ordinal);
        Assert.True(Formula.TryRead(@"\textbf{ą} \text{ż}", new() { Words = Druk.Fonts.Liberation.Sans }, out _, out problem), problem);
    }

    [Fact]
    public void A_damaged_font_is_a_refusal()
    {
        byte[] whole;
        using (var stream = typeof(Formula).Assembly.GetManifestResourceStream("DrukMath")!)
        {
            whole = new byte[stream.Length];
            stream.ReadExactly(whole);
        }
        var places = new List<(int At, int Length)>();
        for (var i = 12; i < 12 + 16 * whole[5]; i += 16)
            if (Encoding.ASCII.GetString(whole, i, 4) is "MATH" or "GSUB" or "CFF ") places.Add((BinaryPrimitives.ReadInt32BigEndian(whole.AsSpan(i + 8)), BinaryPrimitives.ReadInt32BigEndian(whole.AsSpan(i + 12))));
        Assert.Equal(3, places.Count);
        var random = new Random(7);
        var (set, refused) = (0, 0);
        for (var i = 0; i < 400; i++)
        {
            var data = whole.ToArray();
            var (at, length) = places[i % 3];
            for (var changes = random.Next(1, 200); changes > 0; changes--) data[at + random.Next(i % 2 == 0 ? Math.Min(length, 600) : length)] = (byte)random.Next(256);
            Font font;
            try
            {
                font = Font.Load(data);
            }
            catch (InvalidDataException)
            {
                continue;
            }
            foreach (var source in (string[])[Known[0], Known[3], Known[14], Known[15], @"\left(\begin{matrix}1\\2\\3\\4\\5\\6\end{matrix}\right)"])
            {
                var clock = Stopwatch.GetTimestamp();
                if (Formula.TryRead(source, new() { Font = font }, out var formula, out _))
                {
                    set++;
                    Document(formula.Drawing).ToPdf();
                }
                else refused++;
                Assert.True(Stopwatch.GetElapsedTime(clock) < TimeSpan.FromSeconds(1));
            }
        }
        Assert.True(set > 50 && refused > 50, $"{set} set, {refused} refused");
    }

    [Fact]
    public void Formulas_may_be_read_at_the_same_time()
    {
        var wanted = Known.Select(source => Set(source).Drawing).ToArray();
        Parallel.For(0, 200, i => Assert.Equal(wanted[i % Known.Length], Set(Known[i % Known.Length]).Drawing));
    }

    [Fact]
    public void Numbers_do_not_depend_on_the_country()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            var wanted = Set(@"a\hspace{1.5em}b\\[2.5pt]c");
            CultureInfo.CurrentCulture = new("pl-PL");
            Assert.Equal(wanted.Drawing, Set(@"a\hspace{1.5em}b\\[2.5pt]c").Drawing);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
