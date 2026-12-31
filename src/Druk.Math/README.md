# Druk.Math

Formulas for [Druk](https://www.nuget.org/packages/Druk), written as in LaTeX and set as in a good book. In plain C#, without TeX, a browser or any other library.

```csharp
if (Formula.TryRead(@"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}", new() { Size = 11 }, out var formula, out var problem))
    body.Add(formula.Drawing with { Align = Align.Centre });
else
    Console.WriteLine(problem); // for example: Druk does not know \foo (character 12).
```

`Formula.Drawing` is a drawing like any other. It stands in a PDF, in SVG and in a Word file. `Formula.Depth` says how far it reaches under the line on which its letters stand, for a place in the middle of a line of text; then ask for `InText = true`, and sums and fractions are set smaller: `new Paragraph("Here ", new InlineDrawing(formula.Drawing, formula.Depth), " is small.")`. Letters are text in the file. The source is the description of the drawing for those who cannot see it; give a better one with `formula.Drawing with { Description = "..." }`.

In Markdown, with [Druk.Markdown](https://www.nuget.org/packages/Druk.Markdown), formulas stand between dollars or as `\( \)` and `\[ \]`, as language models write them:

```csharp
var blocks = Markdown.Read(answer, new() { Formulas = new FormulaOptions { Size = 11 }.Read }, out var losses);
```

## What can be written

- Letters and digits, `^`, `_` and `'`, Greek letters (others, such as `ó`, stand upright; put words in `\text`), and the alphabets `\mathrm \mathbf \mathit \mathsf \mathtt \mathbb \mathcal \mathfrak \boldsymbol`. A comma between two digits belongs to the number: `3,14`, `1,000`.
- `\frac \dfrac \tfrac \cfrac \binom \sqrt[n]{}`.
- Sums, products and integrals with limits, `\limits`, `\nolimits`, `\lim`, `\max` and other names, `\operatorname`, `\substack`.
- `\left \middle \right` and `\big` to `\Bigg`.
- Relations, operators and arrows, also typed as they are: `≤ ∑ α → ℝ`. `\not`, `\overset`, `\underset`, `\stackrel`, `\xrightarrow`.
- `\hat \bar \vec \dot \tilde` and others, `\widehat`, `\overline`, `\underline`, `\overbrace`, `\underbrace`, `\boxed`, `\cancel`.
- `matrix pmatrix bmatrix Bmatrix vmatrix Vmatrix smallmatrix cases aligned align gathered array` with `&`, `\\` and `\hline`. Several lines need no environment around them.
- `\text`, `\color`, `\textcolor`, `\phantom` and spaces.

What it does not know is refused with its name and place, and never left out quietly. It knows no `\newcommand`, no `\tag` with a number at the margin, no commutative diagrams and no chemistry package.

A formula is not broken into lines. One that is wider than the page is made smaller, as other drawings are; use `aligned` to break it yourself.

## Fonts

The package has a font of its own, Druk Math: STIX Two Math 2.13 without the parts that formulas do not need. Another font with the table `MATH` can be given in `FormulaOptions.Font`, and the typeface of words in `\text` in `FormulaOptions.Words`.

## Limits

A source may have 20,000 characters, 40 levels and 10,000 parts, and a matrix 64 columns. Anything may be given to `TryRead`: a formula that is broken or too large is a refusal and never an exception.

Licensed under Apache-2.0. The font is under the SIL Open Font License 1.1, which is in the package as `OFL.txt`.
