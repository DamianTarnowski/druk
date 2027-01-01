using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Druk.Charts;
using Druk.Fonts;
using Druk.Samples;

namespace Druk.Tests;

/// <summary>Documents as Markdown.</summary>
public class ToMarkdownTests
{
    private static readonly MarkdownLook Look = new() { Code = new() { Font = Liberation.Mono, Size = 9 } };

    private static Document From(string text, MarkdownLook? look = null) => Printing.Document([.. Markdown.Read(text, look ?? Look)]) with { Fallback = [Noto.Emoji] };

    [Fact]
    public void Changes_and_remarks_are_written_in_signs()
    {
        static Document Make(string sum, params Block[] more) => Printing.Document([new Heading(1, "Terms"), new Paragraph("Pay ", new Text(sum, TextStyle.Strong), " in ", new Link("https://example.com", "euro"), "."), .. more]) with { HeadingNumbers = ["{1}."] };
        var before = Make("5,00 zł", new Heading(1, "Secrets"), "None of this leaves the room.", new List("the first of them", "the second of them", "the third of them") { Marker = List.Numbers });
        var after = Make("7,50 zł", new List("the first of them", "the third of them") { Marker = List.Numbers }, new Table(Width.Auto, Width.Auto) { Header = [new("a", "b")], Rows = [new("c", "d")] },
            new Paragraph("Signed on ", new Text("3 May", new() { Comment = new("Is it a\nSunday?") { Author = "Anna" } }), " by ", new Blank("who"), "."));
        Assert.Equal("""
            # 1. Terms

            Pay **{--5,00--}{++7,50++} zł** in [euro](https://example.com).

            # {--2. Secrets--}

            {--None of this leaves the room.--}

            - 1\. the first of them
            - 2\. {--the second of them--}
            - 2\. the third of them

            | {++a++} | {++b++} |
            | --- | --- |
            | {++c++} | {++d++} |

            {++Signed on ++}{=={++3 May++}==}{>>Anna: Is it a Sunday?<<}{++ by [who].++}

            """.ReplaceLineEndings("\n"), after.ChangesSince(before).Document.ToMarkdown());
    }

    /// <summary>What was read from Markdown is written so that the same is read from it: the same pages, and the same text the second time.</summary>
    private static string Both(string source, MarkdownLook? look = null)
    {
        var document = From(source, look);
        var text = document.ToMarkdown(look ?? Look);
        var again = From(text, look);
        Assert.True(Bare(text) == Bare(again.ToMarkdown(look ?? Look)), $"Not the same twice:\n{source}\n=====\n{text}\n=====\n{again.ToMarkdown(look ?? Look)}");
        var (one, other) = (document.ToPdf(new() { Replacement = new('?') }), again.ToPdf(new() { Replacement = new('?') }));
        if (one is PdfResult.Done first) Assert.True(Letters(first).SequenceEqual(Letters(Assert.IsType<PdfResult.Done>(other))), $"Not the same pages:\n{source}\n=====\n{text}");
        return text;

        // Text that looks like an address is a link the second time, and other signs may need a backslash then.
        static string Bare(string text) => text.Contains("http", StringComparison.Ordinal) || text.Contains("www.", StringComparison.Ordinal) ? Regex.Replace(text, @"[\\<>]|&#\d+;", "") : text;

        // Every letter, its font and its line. A space may have been slanted in one of them only.
        static IEnumerable<(char, string, double, double)> Letters(PdfResult.Done done)
        {
            var file = new PrintedFile(done.Bytes);
            return Enumerable.Range(1, done.Pages).SelectMany(page => file.Text(page)).SelectMany(piece => piece.Text.Where(c => !char.IsWhiteSpace(c)).Select(c => (c, piece.Font[(piece.Font.IndexOf('+') + 1)..], piece.Top, piece.Size)));
        }
    }

    [Theory]
    [InlineData("# A *b* `c`\n\nText **bold** and *slanted **both*** ~~gone~~ H<sub>2</sub>O x<sup>2</sup>.")]
    [InlineData("- a\n- b\n  - c\n\n    d\n  - e\n- f")]
    [InlineData("- a\n\n- b\n\n  c\n- d")]
    [InlineData("3. a\n4. b\n   1. c\n5. d\n\nword\n\n1) a\n2) b")]
    [InlineData("- [ ] open\n- [x] done\n- neither")]
    [InlineData("- a\n\n* b\n\n+ c")]
    [InlineData("1. a\n\n<!-- -->\n\n1. b")]
    [InlineData("> quoted\n> > twice\n>\n> - a\n>   b\n\nafter")]
    [InlineData("```csharp\nvar a = `b`;\n    ```\n\n\tend\n```\n\n    old way\n")]
    [InlineData("a `` ` `` b `x|y` ` `` `")]
    [InlineData("| a | b | c |\n|---|:-:|--:|\n| 1 \\| 2 | `x\\|y` | **c** |\n| only |\n| a<br>b | | [l](https://example.com) |")]
    [InlineData("Line one  \nline two\\\nthree\nfour<br><br>five")]
    [InlineData("1\\. no list\n\n\\- none\n\n\\# none\n\n\\> none\n\n1986\\. A year\n\n\\---\n\n\\*a\\* \\_b\\_ a_b_c 2 * 3 \\`c\\`")]
    [InlineData("[here](https://example.com/a_(b)?c=1&d=2) <https://example.com> <a@example.com> www.example.com https://example.com/x.")]
    [InlineData("See [below](#the-second-one), [the other](#the-second-one-1), [nowhere](#no).\n\n## The *second* one!\n\n## The second one!")]
    [InlineData("A[^1] b[^note] a[^1] again.\n\n[^1]: One *note*.\n[^note]: Two\n\n    more")]
    [InlineData("a\n\n---\n\nb\n\n<!-- pagebreak -->\n\nc")]
    [InlineData("![A *picture* of [us]](b.png) in a line")]
    [InlineData("\\<b> &lt;i&gt; &amp;copy; &copy; a &#42;b&#42; <b>c</b>")]
    [InlineData("**a**b**c** ***x** y* *x **y***")]
    [InlineData("**[bold link](https://example.com) goes on** [*a* **b**](https://example.com)")]
    [InlineData("-\n- a\n-")]
    [InlineData("- ```\n  code\n  ```\n- > q\n- # h\n- ---\n  \n- | a |\n  |---|\n  | b |")]
    [InlineData("a\\\nb\\\n\\- c\\\n1\\) d")]
    public void What_was_Markdown_becomes_the_same(string source) => Both(source);

    private static bool Blank(Block? block) => ((block as Paragraph)?.Content ?? (block as Heading)?.Content) is { } content ? content.All(one => one is Text text && string.IsNullOrWhiteSpace(text.Value)) : block is not null && Layout.Chapters.Inside(block).Any(Blank);

    [Fact]
    public void Any_Markdown_becomes_the_same()
    {
        string[] parts = ["a", "b ", " c", "word ", "żółć ", "1", "2. ", "- ", "+ ", "* ", "*", "**", "***", "_", "__", "~~", "`", "``", "```", "\n", "\n", "\n\n", "\n\n", "  \n", "\\", "#", "# ", "## ", "> ", ">", "    ", "  ", "|", "| a | b |\n|---|--:|\n", "[", "](https://example.com)", "]", "![",
            "[^1]", "[^2]", "\n\n[^1]: ", "\n\n[^2]: x\n", "<", ">", "<br>", "\n\n<!-- pagebreak -->\n\n", "\n<!-- x -->\n", "&amp;", "&", "---", "===", "[ ] ", "[x] ", "(", ")", "!", "\"", "1. ", "10) ", "<sup>", "</sup>", "<sub>", "</sub>", "$", "😀", "\u00A0", "](#a)", "\n# a\n", ".", ":", "http://a.b "];
        for (var seed = 0; seed < 6000; seed++)
        {
            var random = new Random(seed);
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 30)).Select(_ => parts[random.Next(parts.Length)]));
            if (!Markdown.Read(text).Any(Blank) && !Regex.IsMatch(text, @"<su[bp]>\s*</su[bp]>")) Both(text); // a lowered space makes a line higher, and a paragraph without a word, only with ends of lines or spaces set as code, is left out
        }
    }

    [Fact]
    public void Formulas_stay_formulas()
    {
        var look = Look with { Formulas = new FormulaOptions { Size = 10 }.Read };
        var text = Both("Let $x^2$ be, **so $a|b$ is** \\(y\\) and \\$5.\n\n$$\n\\frac{a}{b}\n= c\n$$\n\n| a |\n|---|\n| $x_1$ |", look);
        Assert.Contains("Let $x^2$ be", text);
        Assert.Contains("$$\n\\frac{a}{b} = c\n$$", text);
        Assert.Contains("| $x_1$ |", text);
        // Without the look nobody knows that it was a formula, and its description stays.
        Assert.Contains("![x^2]()", From("Let $x^2$ be", look).ToMarkdown().Replace("\\", ""));
    }

    [Fact]
    public void Everything_in_a_document_has_its_words()
    {
        var note = new Footnote("Said ", new Text("twice", TextStyle.Emphasis));
        var document = Printing.Document(
            new Contents(),
            new Heading(1, "First") { Id = "one" },
            new Paragraph("See ", new Link("#two", "number ", new NumberOf("two")), " on page ", new PageOf("two"), note, ".") { Style = new() { Italic = true } },
            new Row("Left", new RowItem(new Paragraph(new Text("Right", TextStyle.Strong)), 80)),
            new Druk.Table(60, 60, 60)
            {
                Header = [new(new Cell("Group") { Columns = 2 }, new Cell("Sum") { Rows = 2 }), new("A", "B")],
                Rows = [new(new Cell("tall") { Rows = 2 }, "x|y", "1"), new(new Cell(new List("p", "q") { Marker = List.Numbers }), "2") { Style = TextStyle.Strong }],
                Footer = part => [new(new Cell("Total") { Columns = 2 }, (part.End + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))],
            },
            new PageBreak(),
            new Heading(2, "Second * one") { Id = "two" },
            new List("a", new Column("b", "c")) { Marker = List.Letters },
            new QrCode("https://example.com"), new QrCode("X1") { Description = "The way in" }, new Barcode("ABC"),
            new Drawing(10, 10, new Shape.Rectangle(0, 0, 10, 10) { Fill = Colour.Black }) { Description = "A [black] square" },
            new Drawing(10, 10, new Shape.Rectangle(0, 0, 10, 10) { Fill = Colour.Black }) { Description = "" },
            new Chart(["Jan", "Feb"], new Bars("North", [1000, double.NaN]), new Trend("Plan", [2.5, 12000])) { Description = "Sales" },
            new Shares(new Part("Us", 60), new Part("They", 40)) { Format = value => value + " t" },
            new FirstThatFits("wide", "narrow"),
            new Frame(new Column("Careful", new Paragraph("now"))) { LeftBar = new(2, Colour.Black) },
            new Paragraph("var a = 1;\n    b") { Style = new() { Font = Liberation.Mono } },
            new Paragraph(new Text("in "), new Text("code", new() { Font = Liberation.Mono }), " now", new Leader(), "12 soft\u00ADly")) with
        { HeadingNumbers = ["{1}.", "{1}.{2}"], Language = "en" };
        const string Wanted = """
            - [1. First](#1-first)
              - [1.1 Second * one](#11-second--one)

            # 1. First

            *See [number 1.1](#11-second--one) on page 2[^1].*

            Left

            **Right**

            | Group<br>A | B | Sum |
            | --- | --- | --- |
            | tall | x\|y | 1 |
            | | 1. **p**<br>2. **q** | **2** |
            | Total | | 3 |

            <!-- pagebreak -->

            ## 1.1 Second * one

            - a) a

            - b) b

              c

            ![QR code: https://example.com]()

            ![The way in: X1]()

            ![Barcode: ABC]()

            ![A \[black\] square]()

            ![Sales]()

            | | North | Plan |
            | --- | ---: | ---: |
            | Jan | 1000 | 2.5 |
            | Feb | | 12,000 |

            | | |
            | --- | ---: |
            | Us | 60 t |
            | They | 40 t |

            wide

            > Careful
            >
            > now

            ```
            var a = 1;
                b
            ```

            in `code` now 12 softly

            [^1]: Said *twice*

            """;
        Assert.Equal(Wanted.ReplaceLineEndings("\n"), document.ToMarkdown());
    }

    [Fact]
    public void Answers_of_models_are_read_again_as_text()
    {
        var text = Answers.Make(Answers.Report).ToMarkdown();
        Assert.StartsWith("# Deliveries in the third quarter\n", text);
        Assert.Contains("\n| Depot | Orders | On time | Cost of delays (GBP) | Last inspected |\n| --- | ---: | ---: | ---: | --- |\n", text);
        Assert.Contains("\n[^1]: ", text);
        var code = Answers.Make(Answers.Comparison).ToMarkdown();
        Assert.Contains("```\nasync Task Follow(CancellationToken ct)\n{\n    var seen = 0L;\n", code);
    }

    [Fact]
    public void Every_sample_is_the_same_the_second_time()
    {
        foreach (var (name, document) in FileTests.Samples())
        {
            var text = document.ToMarkdown();
            Assert.True(text.Length > 20, name);
            var again = Printing.Document([.. Markdown.Read(text, Look)]).ToMarkdown(Look);
            Assert.True(Letters(text) == Letters(again), $"{name}\n{text}\n=====\n{again}");
        }

        static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
    }

    [Fact]
    public void The_text_goes_with_the_file()
    {
        var document = From("# Żółć\n\n- a") with { Title = "T", Language = "pl" };
        var with = document.WithMarkdown();
        var file = Assert.Single(with.Attachments);
        Assert.Equal(("document.md", "text/markdown", AttachmentRole.Alternative), (file.FileName, file.MediaType, file.Role));
        Assert.Equal(document.ToMarkdown(), Encoding.UTF8.GetString(file.Content));
        with.Print();
        with.Print(new() { Standard = PdfStandard.PdfA3a });
        Assert.Equal(DocumentRejection.WrongAttachment, with.Refuse(new() { Standard = PdfStandard.PdfA2a }));
    }

    [Fact]
    public void What_is_hard_to_write_keeps_the_look_of_the_line()
    {
        TextStyle bold = new() { Bold = true }, code = Look.Code;
        string Text(params Block[] blocks) => Printing.Document(blocks).ToMarkdown(Look).TrimEnd('\n');

        // Addresses with signs that count elsewhere, and code that ends with a break.
        Assert.Equal("**Important** [link](<https://example.com/a|b>)", Text(new Paragraph(new Text("Important", bold), " ", new Link("https://example.com/a|b", "link"))));
        Assert.Equal("**To** [ann@example.com?subject=hi](mailto:ann@example.com?subject=hi)", Text(new Paragraph(new Text("To", bold), " ", new Link("mailto:ann@example.com?subject=hi", "ann@example.com?subject=hi"))));
        Assert.Equal("<ann@example.com>", Text(new Paragraph(new Link("mailto:ann@example.com", "ann@example.com"))));
        Assert.Equal("**Note:** `x`<br>", Text(new Paragraph(new Text("Note: ", bold), new Text("x\n", code))));
        Assert.Contains("| [link](<https://example.com/a\\|b>) |", Text(new Druk.Table(Width.Share()) { Rows = [new(new Cell(new Paragraph(new Link("https://example.com/a|b", "link"))))] }));

        // A description of nothing is none.
        var dot = new Drawing(5, 5, new Shape.Rectangle(0, 0, 5, 5) { Fill = Colour.Black });
        foreach (var nothing in new[] { " ", "\n", "\u00AD", "\u0007" })
            Assert.Equal("a b", Text(new Paragraph("a ", new InlineDrawing(dot with { Description = nothing }), "b"), dot with { Description = nothing }));
    }

    [Fact]
    public void Points_and_lines_of_contents_stay_what_they_are()
    {
        string Text(params Block[] blocks) => Printing.Document(blocks).ToMarkdown(Look).TrimEnd('\n');

        // What stands before a point is text, unless it can be the number of one.
        Assert.Equal("- 1\\. a\n- 2) b", Text(new List("a", "b") { Marker = i => i == 1 ? "1." : "2)", Gap = 0 }).Replace("2\\)", "2)", StringComparison.Ordinal));
        Assert.StartsWith("- \\###", Text(new List("a") { Marker = _ => "###" }), StringComparison.Ordinal);
        // A line across the page among the points does not make three lists of them.
        Assert.Equal("- a\n- ___\n- b", Text(new List("a", new Rule(new(1, Colour.Black)), "b") { Gap = 0 }));
        // Whether something is done is told even where no words follow at once.
        Assert.Contains("[x]", Text(new List(new Heading(2, "Done")) { Marker = _ => Look.Tasks.Done }), StringComparison.Ordinal);
        // A heading without a letter has no name to lead to, and one among variants has.
        Assert.DoesNotContain("(#)", Text(new Contents(), new Heading(1, "???") { Id = "odd" }, new Paragraph(new Link("#odd", "there"))), StringComparison.Ordinal);
        Assert.Contains("[there](#title)", Text(new Paragraph(new Link("#h", "there")), new FirstThatFits(new Heading(1, "Title") { Id = "h" })), StringComparison.Ordinal);
        // Code keeps its tabs beside an emoji, and its ends of lines in a quote.
        Assert.Equal("```\n\tcmd\n🚀\n```", Text(new Paragraph("\tcmd\n🚀") { Style = Look.Code }));
        Assert.Equal("> ```\n> a > \n> b\n> ```", Text(new Frame(new Paragraph("a > \nb") { Style = Look.Code }) { LeftBar = new(1, Colour.Black) }));
        // The last rows of a table inside a table are told too.
        Assert.Contains("total", Text(new Druk.Table(Width.Share()) { Rows = [new(new Cell(new Druk.Table(Width.Share()) { Rows = [new("a")], Footer = _ => [new("total")] }))] }), StringComparison.Ordinal);
    }

    [Fact]
    public void Long_things_take_no_longer_than_they_are()
    {
        var clock = Stopwatch.StartNew();
        Printing.Document(new Paragraph(new string('\n', 500_000) + "a")).ToMarkdown();
        Printing.Document(new Paragraph(new Link("https://example.com/" + new string('a', 100_000), [.. Enumerable.Range(0, 20_000).Select(i => new Text("a", new() { Bold = i % 2 == 0 }))]))).ToMarkdown();
        Printing.Document([.. Enumerable.Range(0, 30_000).Select(i => new Paragraph("a", new Footnote("b")))]).ToMarkdown();
        Block deep = "a";
        for (var i = 0; i < 3000; i++) deep = new Druk.Table(Width.Share()) { Rows = [new(new Cell(deep))] };
        Printing.Document(deep).ToMarkdown();
        Assert.True(clock.Elapsed < Printing.Patience(20), clock.Elapsed.ToString());
    }

    [Fact]
    public void Damaged_and_endless_documents_have_a_text_too()
    {
        var clock = Stopwatch.StartNew();
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        for (var seed = 0; seed < 3000; seed++) RefusalTests.Any(seed, picture).Document.ToMarkdown();
        Block endless = "a word";
        for (var i = 0; i < 60; i++) endless = i % 3 == 0 ? new List(endless, endless) : i % 3 == 1 ? new Frame(new Column(endless, endless)) { LeftBar = new(1, Colour.Black) } : new Druk.Table(50, 50) { Rows = [new(new Cell(endless), new Cell(endless))] };
        Assert.EndsWith("too long to be written here. -->\n", Printing.Document(endless).ToMarkdown());
        Block deep = "a";
        for (var i = 0; i < 500; i++) deep = new List(deep);
        Printing.Document(deep).ToMarkdown();
        foreach (var scrap in new[] { "*", "**a", "[", "`", "\\", "<a ", "_a", "[^", "| ", "a\n", "&#", "~~a *b ", "](" }) Printing.Document(new Paragraph(string.Concat(Enumerable.Repeat(scrap, 60_000)))).ToMarkdown();
        var bits = Enumerable.Range(0, 60_000).Select(i => (Inline)new Text("a\"", new() { Bold = i % 2 == 0, Italic = i % 3 == 0, Strike = i % 5 == 0 })).ToArray();
        Printing.Document(new Paragraph(bits)).ToMarkdown();
        Assert.True(clock.Elapsed < Printing.Patience(30), clock.Elapsed.ToString());
    }
}
