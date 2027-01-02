namespace Druk;

/// <summary>How the blocks that <see cref="Markdown"/> makes look. Headings look as <see cref="Document.Headings"/> says, and all other text as <see cref="Document.Style"/>.</summary>
public sealed record MarkdownLook
{
    /// <summary>The look of code. Give it a font with letters of one width, such as <c>new() { Font = Liberation.Mono, Size = 9 }</c>.</summary>
    public TextStyle Code { get; init; } = new() { Colour = Colour.Grey(60) };

    /// <summary>The colour behind blocks of code.</summary>
    public Colour? CodeBackground { get; init; } = Colour.Grey(245);

    /// <summary>The look of links.</summary>
    public TextStyle Link { get; init; } = new() { Colour = Colour.Hex("#1B5FAA") };

    /// <summary>The look of quotes.</summary>
    public TextStyle Quote { get; init; } = new() { Colour = Colour.Grey(80) };

    /// <summary>The bar at the left of quotes.</summary>
    public Line? QuoteBar { get; init; } = new(2, Colour.Grey(200));

    /// <summary>The line that three dashes make.</summary>
    public Line Rule { get; init; } = new(0.5, Colour.Grey(180));

    /// <summary>What stands before the items of a list without numbers.</summary>
    public string Bullet { get; init; } = "•";

    /// <summary>
    /// What stands before the items of a list of things to do, <c>- [ ]</c> and <c>- [x]</c>. Not every font has boxes; for one that does, give
    /// <c>new("☐", "☑")</c>.
    /// </summary>
    public (string Open, string Done) Tasks { get; init; } = ("[ ]", "[x]");

    /// <summary>Room between the blocks in a quote or an item of a list, in points. Between the others it is <see cref="Document.Gap"/>.</summary>
    public double Gap { get; init; } = 6;

    /// <summary>The level of the heading that <c>#</c> makes. With 2 the text goes under a heading of the document.</summary>
    public int FirstLevel { get; init; } = 1;

    /// <summary>
    /// What the <see cref="Block.Id"/> of headings that links lead to begins with. When a document has several texts, each needs its own, or two headings may have the
    /// same name.
    /// </summary>
    public string IdPrefix { get; init; } = "";

    /// <summary>Changes every table, for instance <c>table => table with { Stripe = Colour.Grey(248) }</c>.</summary>
    public Func<Table, Table>? Table { get; init; }

    /// <summary>
    /// Makes something else of a block of code between fences: a chart, a code to scan. Asked with what stands after the opening fence, such as <c>csharp</c>, and with
    /// the code. When the answer is null, or without a function, the code is printed.
    /// </summary>
    public Func<string, string, Block?>? Fenced { get; init; }

    /// <summary>
    /// Finds the picture for an address and a description. Nothing is ever read from a disk or a network without it: a picture that is not found is only its description.
    /// It is asked for pictures that stand alone; for those in the middle of a line there is <see cref="InlinePicture"/>.
    /// </summary>
    public Func<string, string, Block?>? Picture { get; init; }

    /// <summary>
    /// The same for a picture in the middle of a line, such as a logo or an icon: an <see cref="InlineImage"/> or an <see cref="InlineDrawing"/>. Give it a size that a
    /// line has room for, also in a column of a table. When the answer is null, or without a function, its description is printed.
    /// </summary>
    public Func<string, string, Inline?>? InlinePicture { get; init; }

    /// <summary>
    /// What stands for <c>[^name]</c> when the text has no note of that name, asked with the name: a <see cref="Footnote"/>, or a <see cref="Link"/> to an entry in a list of
    /// sources, when the program knows what a language model was given to read. When the answer is null, or without a function, the brackets are text.
    /// </summary>
    public Func<string, Inline?>? Note { get; init; }

    /// <summary>
    /// Sets the formulas of the text: <c>$x^2$</c> and <c>\(x^2\)</c> in a line, <c>$$x^2$$</c> and <c>\[x^2\]</c> on lines of their own, as language models write them.
    /// Druk.Math has it ready: <c>Formulas = new FormulaOptions { Size = 10.5 }.Read</c>. Without it a dollar is only a dollar.
    /// </summary>
    public FormulaReader? Formulas { get; init; }
}

/// <summary>Sets a formula that stands in a text.</summary>
/// <param name="source">The formula without the marks around it.</param>
/// <param name="alone">Whether it has a line of its own.</param>
/// <param name="problem">What is wrong with it, when there is no answer. It is then printed as it was written, and told among what was lost.</param>
/// <returns>The formula, or null when it cannot be set.</returns>
public delegate InlineDrawing? FormulaReader(string source, bool alone, out string? problem);
