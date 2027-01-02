using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Druk.Fonts;
using Druk.Marked;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Markdown as CommonMark and GitHub understand it, and what documents become of it.</summary>
public class MarkdownTests
{
    private static string? Folder => Environment.GetEnvironmentVariable("DRUK_MARKDOWN");

    /// <summary>Examples with named characters of HTML 5 that .NET does not know, such as &amp;HilbertSpace;.</summary>
    private static readonly int[] Names = [25];

    [Fact]
    public void Every_example_of_CommonMark_is_read_as_it_says()
    {
        Assert.SkipWhen(Folder is null, "Set DRUK_MARKDOWN to a folder with spec.json of CommonMark 0.31.2 and the spec.txt of cmark-gfm as gfm.txt.");
        using var examples = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder!, "spec.json")));
        var wrong = new List<string>();
        foreach (var example in examples.RootElement.EnumerateArray())
        {
            var (number, text, wanted) = (example.GetProperty("example").GetInt32(), example.GetProperty("markdown").GetString()!, example.GetProperty("html").GetString()!);
            if (Html(text, false) is var found && Same(found) != Same(wanted) && !Names.Contains(number)) wrong.Add($"{number}\n{text}\nwanted\n{wanted}\nfound\n{found}");
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {examples.RootElement.GetArrayLength()}\n" + string.Join("\n----\n", wrong));
    }

    [Fact]
    public void Tables_and_the_like_are_read_as_GitHub_does()
    {
        Assert.SkipWhen(Folder is null, "Set DRUK_MARKDOWN to a folder with spec.json of CommonMark 0.31.2 and the spec.txt of cmark-gfm as gfm.txt.");
        var examples = Regex.Matches(File.ReadAllText(Path.Combine(Folder!, "gfm.txt")).ReplaceLineEndings("\n"), "^`{32} example (table|strikethrough|autolink|disabled)\n(.*?)^\\.\n(.*?)^`{32}$", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.InRange(examples.Count, 15, 40);
        var wrong = new List<string>();
        foreach (Match example in examples)
        {
            var (text, wanted) = (example.Groups[2].Value.Replace('→', '\t'), Regex.Replace(example.Groups[3].Value.Replace('→', '\t'), "<input (checked=\"\" )?disabled=\"\" type=\"checkbox\">", "<input type=\"checkbox\" $1disabled=\"\" />"));
            if (text.Contains('@') || text.Contains("ftp://")) continue; // addresses of letters are links only in <>
            if (Html(text, true) is var found && Same(found) != Same(wanted)) wrong.Add($"{text}\nwanted\n{wanted}\nfound\n{found}");
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {examples.Count}\n" + string.Join("\n----\n", wrong));
    }

    private static string Formulas(string text, out IReadOnlyList<string> losses)
    {
        static InlineDrawing? Set(string source, bool alone, out string? problem)
        {
            problem = source.Contains("bad", StringComparison.Ordinal) ? "It is bad." : null;
            return problem is null ? new(new(10, 10, new Shape.Rectangle(0, 0, 10, 10) { Fill = Colour.Black }) { Description = (alone ? "A:" : "") + source.Replace('\n', '~') }) : null;
        }
        return Say(Markdown.Read(text, new() { Formulas = Set }, out losses));

        static string Say(IEnumerable<Block> blocks) => string.Join(" / ", blocks.Select(block => block switch
        {
            Paragraph paragraph => Words(paragraph.Content),
            Heading heading => "# " + Words(heading.Content),
            Drawing drawing => $"<{drawing.Description}>",
            Column column => $"({Say(column.Blocks)})",
            List list => $"[{string.Join(" | ", list.Items.Select(item => item is Column many ? Say(many.Blocks) : Say([item])))}]",
            Frame frame => $"{{{Say([frame.Content])}}}",
            Table => "table",
            _ => block.GetType().Name,
        }));

        static string Words(IReadOnlyList<Inline> content) => string.Concat(content.Select(inline => inline switch { Text words => words.Value, InlineDrawing shown => $"<{shown.Drawing.Description}>", Link link => $"({Words(link.Content)})", _ => "?" }));
    }

    [Theory]
    [InlineData("Let $x^2$ be, and $a_1*b*c_2$.", "Let <x^2> be, and <a_1*b*c_2>.")]
    [InlineData("It costs $5 and $10, or US$5 to US$7, $ 5 $ or $5-$10.", "It costs $5 and $10, or US$5 to US$7, $ 5 $ or $5-$10.")]
    [InlineData("For $5 you get less than for 10$, and $n \\text{ for all of them}$ or $m n$.", "For $5 you get less than for 10$, and <n \\text{ for all of them}> or <m n>.")]
    [InlineData("It is $5 ($x$) or $5M (US$), $10 ($/kg), $5 and 10$, $5 i 10$.", "It is $5 (<x>) or $5M (US$), $10 ($/kg), $5 and 10$, $5 i 10$.")]
    [InlineData("the $n$th of all $x$s in $3$D, $HOME/bin:$PATH and $2 n + 1$", "the <n>th of all <x>s in <3>D, $HOME/bin:$PATH and <2 n + 1>")]
    [InlineData("on $[0, 1)$ and $f(x)$", "on <[0, 1)> and <f(x)>")]
    [InlineData("$$a \\over b$$.\n\n$$\\overline{a}$$,", "<A:{a \\over b}.> / <A:\\overline{a},>")]
    [InlineData(@"\$5 and \$6, $\$5$, `$x$`, $`a$b`$", @"$5 and $6, <\$5>, $x$, <a$b>")]
    [InlineData(@"Let \(x\) be \(y", "Let <x> be (y")]
    [InlineData(@"See \[1\] and [$x$](https://example.com) **$y$**", "See [1] and (<x>) <y>")]
    [InlineData("$$x$$", "<A:x>")]
    [InlineData("so that\n$$x$$.\nwhere", "(so that / <A:x.> / where)")]
    [InlineData("so $$x$$ that", "(so / <A:x> / that)")]
    [InlineData("**so $$x$$ that**", "so <A:x> that")]
    [InlineData("so\n$$\na\n= b\n- c\n$$ ,\nwhere", "so / <A:a~= b~- c~,> / where")]
    [InlineData("\\[\n\\frac12\n\\]\nand \\[ x \\]", "<A:\\frac12> / and [ x ]")]
    [InlineData("\\[ x \\].", "<A:x.>")]
    [InlineData("1. one\n   $$\n   x\n   $$\n2. two", "[one / <A:x> | two]")]
    [InlineData("> $$\n> x\n> $$\n> y", "{(<A:x> / y)}")]
    [InlineData("$$\nx\n\ny\n$$", "$$ x / y $$")]
    [InlineData("$$\nx\n$$ y", "(<A:x> / y)")]
    [InlineData("# On $x$", "# On <x>")]
    [InlineData("$$ $$ and $$$x$$$", "$$ $$ and $$$x$$$")]
    [InlineData("![a $x$ b](p.png)", "a x b")]
    public void Formulas_are_told_from_money(string text, string wanted) => Assert.Equal(wanted.Replace("\r", ""), Formulas(text, out _));

    [Fact]
    public void Formulas_that_cannot_be_set_stand_as_they_were_written()
    {
        Assert.Equal("one $bad$ \\(bad\\) / $$\nbad\n$$ / (two $$bad$$ / <A:x>) / \\[bad\\]", Formulas("one $bad$ \\(bad\\)\n\n$$\nbad\n$$\n\ntwo $$bad$$\n$$x$$\n\n\\[bad\\]", out var losses));
        Assert.Equal(["Line 1: The formula '$bad$' is printed as it was written. It is bad.", "Line 1: The formula '\\(bad\\)' is printed as it was written. It is bad.", "Line 3: The formula '$$bad$$' is printed as it was written. It is bad.", "Line 7: The formula '$$bad$$' is printed as it was written. It is bad.", "Line 10: The formula '\\[bad\\]' is printed as it was written. It is bad."], losses);
        Assert.Equal("a $x$ \\(", ((Text)((Paragraph)Markdown.Read("a $x$ \\\\(")[0]).Content[0]).Value);
    }

    [Theory]
    [InlineData("$$\n")]
    [InlineData("\\[\n")]
    [InlineData("$`")]
    [InlineData("\\(")]
    [InlineData("$a ")]
    [InlineData("$$ $")]
    [InlineData("$$\n$$ x\n")]
    [InlineData("\\[\n\\] x\n")]
    [InlineData("> $$\n")]
    public void Dollars_without_an_end_are_read_quickly(string part)
    {
        var time = Stopwatch.StartNew();
        Formulas(string.Concat(Enumerable.Repeat(part, 100_000)), out _);
        Assert.True(time.Elapsed < Patience(3), $"{time.Elapsed}");
    }

    private const string Answer = """
        # Summary

        Sales grew by **12%**, mostly *abroad*. See [the report](https://example.com/r) and [details](#the-details).

        1. First, with `code`
        2. Second
           - inner one
           - inner two

        > A quote
        > goes on

        | Town | Sold |
        |:-----|-----:|
        | York | 12   |
        | Leeds |

        ## The details

        ```csharp
        if (a)
            b();
        ```

        ---
        ~~Old~~ line one<br>line two ![a chart](chart.png)
        """;

    [Fact]
    public void An_answer_becomes_blocks()
    {
        var blocks = Markdown.Read(Answer);
        Assert.Equal(["Heading", "Paragraph", "List", "Frame", "Table", "Heading", "Frame", "Rule", "Paragraph"], blocks.Select(block => block.GetType().Name));
        Assert.Equal("the-details", blocks[5].Id);
        Assert.Null(blocks[0].Id);
        var lines = Document([.. blocks]).Read().Lines(1);
        Assert.Contains("Sales grew by 12%, mostly abroad. See the report and details.", lines);
        Assert.Contains("•inner one", lines);
        Assert.Contains("TownSold", lines);
        Assert.Contains("\u00A0\u00A0\u00A0\u00A0b();", lines);
        Assert.Contains("Old line one", lines);
        Assert.Contains("line two a chart", lines);
    }

    [Fact]
    public void Blocks_of_the_same_text_are_equal() => Assert.Equal(Markdown.Read(Answer.Replace("- inner", "3. inner")), Markdown.Read(Answer.Replace("- inner", "3. inner")));

    [Fact]
    public void Links_lead_only_where_a_document_may()
    {
        Assert.Equal(new Paragraph("a b c"), new Paragraph(string.Concat(Texts("[a](javascript:x) [b](../file) [c](#nowhere)"))));
        Assert.IsType<Link>(((Paragraph)Markdown.Read("https://example.com/a?b=1.")[0]).Content[0]);
        Assert.IsType<Link>(((Paragraph)Markdown.Read("[https://example.com](https://example.com)")[0]).Content[0]);

        static IEnumerable<string> Texts(string markdown) => ((Paragraph)Markdown.Read(markdown)[0]).Content.Select(inline => ((Text)inline).Value);
    }

    [Fact]
    public void Pictures_come_from_the_program()
    {
        var asked = new List<(string, string)>();
        var blocks = Markdown.Read("![a *chart*](c.png)\n\ntext ![other](d.png)", new() { Picture = (target, about) => { asked.Add((target, about)); return new Spacer(10); } });
        Assert.Equal([("c.png", "a chart")], asked);
        Assert.IsType<Spacer>(blocks[0]);
        Assert.IsType<Paragraph>(blocks[1]);
    }

    [Fact]
    public void Pictures_in_a_line_come_from_the_program_too()
    {
        var dot = Picture.FromPixels(1, 1, [0, 0, 0, 255]);
        var asked = new List<(string, string)>();
        var look = new MarkdownLook { InlinePicture = (target, about) => { asked.Add((target, about)); return target == "no" ? null : new InlineImage(dot) { Description = about }; } };
        var content = ((Paragraph)Markdown.Read("**a ![b *c* ![d](e)\nf](g.png) h** [![i](j)](https://example.com) ![k](no) l", look, out var losses)[0]).Content;
        Assert.Equal([("g.png", "b c d f"), ("j", "i"), ("no", "k")], asked);
        Assert.Equal(["a ", "b c d f", " h", " ", "i", " k l"], content.Select(Said));
        Assert.True(((Text)content[2]).Style!.Bold);
        Assert.Contains("'no'", Assert.Single(losses), StringComparison.Ordinal);
        // One that stands alone is asked for in the same way when nothing else finds it.
        Assert.IsType<InlineImage>(Assert.Single(((Paragraph)Markdown.Read("![a](b)", look)[0]).Content));

        static string Said(Inline inline) => inline switch { Text text => text.Value, InlineImage image => image.Description!, Link link => string.Concat(link.Content.Select(Said)), _ => "?" };
    }

    [Fact]
    public void Things_to_do_have_boxes()
    {
        const string text = "- [ ] a\n- [x] b\n- c\n\n3. [X] d\n4. e";
        Assert.Equal(["[ ]a", "[x]b", "•c", "3. [x]d", "4.e"], Document([.. Markdown.Read(text)]).Read().Lines(1));
        Assert.Equal("■b", Document([.. Markdown.Read(text, new() { Tasks = ("□", "■") })]).Read().Lines(1)[1]);
    }

    [Fact]
    public void What_is_not_in_the_blocks_is_told()
    {
        var blocks = Markdown.Read("[a](/b) ![c](d.png)\n\n|a|b|\n|-|-|\n|1|2|\n|3|4|5|\n|[x](y)|\n\n- b\n- [ok](https://example.com) [e](#f)", null, out var losses);
        Assert.Equal(3, blocks.Count);
        Assert.Equal(["Line 1: The link to '/b'", "Line 1: Of the picture 'd.png'", "Line 6: The row has more cells", "Line 7: The link to 'y'", "Line 10: The link to '#f'"], losses.Select(loss => string.Join(' ', loss.Split(' ').Take(loss.Contains("row") ? 7 : 6)).Replace(" there", "")).Select(loss => loss.TrimEnd()));
        Markdown.Read(Answer, new() { Picture = (_, _) => new Spacer(1) }, out losses);
        Assert.Single(losses); // the picture in the middle of a line
        // A link in a link is only text, and nothing around it is lost.
        var link = Assert.IsType<Link>(Assert.Single(((Paragraph)Markdown.Read("[before <https://a.com> after](https://b.com)")[0]).Content));
        Assert.Equal("before https://a.com after", string.Concat(link.Content.Select(inline => ((Text)inline).Value)));
        link = Assert.IsType<Link>(((Paragraph)Markdown.Read("[before <https://a.com> after](c)")[0]).Content[1]);
        Assert.Equal("https://a.com", link.Target);
        Assert.True(((Text)((Paragraph)Markdown.Read("~~`a`~~")[0]).Content[0]).Style!.Strike);
    }

    [Fact]
    public void Notes_stand_at_the_foot_of_the_page()
    {
        const string text = "One[^a] two[^long*er*] one again[^A], none[^b] and `[^a]`.\n\n[^a]: First *note*\n  goes on.\n[^long*er*]: Second\n\n    - with [^a] and [a link](https://example.com)\n\n    ```\n    code\n    ```\n\nAfter\n\n[^c]: Nobody\n\n> Quoted[^q]\n>\n> [^q]: inside";
        var blocks = Markdown.Read(text, null, out var losses);
        Assert.Equal(["Paragraph", "Paragraph", "Frame"], blocks.Select(block => block.GetType().Name));
        Assert.Equal(["Line 15: Nothing refers to the note 'c', so it is left out."], losses);
        var lines = Document([.. blocks]).Read().Lines(1);
        Assert.Contains("121", lines); // the raised numbers, two of them the same
        Assert.Contains("One two one again, none[^b] and [^a].", lines);
        var last = -1;
        foreach (var part in new[] { "One two", "After", "Quoted", "First note goes on.", "Second", "with [^a] and a link", "code", "inside" }) Assert.True(last < (last = lines.FindIndex(line => line.Contains(part, StringComparison.Ordinal))), $"{part}: {string.Join('|', lines)}");
        Assert.Equal("a[^b]", string.Concat(((Paragraph)Markdown.Read("a[^b]")[0]).Content.Select(inline => ((Text)inline).Value)));
    }

    [Fact]
    public void Blocks_of_code_may_become_something_else()
    {
        var look = new MarkdownLook { Fenced = (language, code) => language == "qr small" ? new QrCode(code.Trim()) : null };
        var blocks = Markdown.Read("```qr small\nabc\n```\n\n```c\nabc\n```\n\n    abc\n\n<!-- PageBreak -->\n\n<!-- else -->\n\n- a\n\n  <!-- pagebreak -->", look);
        Assert.Equal(["QrCode", "Frame", "Frame", "PageBreak", "List"], blocks.Select(block => block.GetType().Name));
        Assert.Equal("abc", ((QrCode)blocks[0]).Text);
    }

    [Fact]
    public void The_look_is_followed()
    {
        var look = new MarkdownLook { FirstLevel = 2, IdPrefix = "x-", Code = new() { Font = new(Liberation.Mono.Regular) }, Table = table => table with { Stripe = Colour.Grey(240) } };
        var blocks = Markdown.Read("# A **`b`**\n\n[a](#a-b)\n\n|a|\n|-|\n|b|", look);
        Assert.Equal((2, "x-a-b"), (((Heading)blocks[0]).Level, blocks[0].Id));
        Assert.Equal("#x-a-b", ((Link)((Paragraph)blocks[1]).Content[0]).Target);
        Assert.Equal(Colour.Grey(240), ((Table)blocks[2]).Stripe);
        Document([.. blocks]).Print(); // the typeface of code has no bold font, and none is asked for
        Assert.Equal(6, ((Heading)Markdown.Read("###### a", look)[0]).Level);
    }

    /// <summary>Texts that make careless readers of Markdown work for minutes.</summary>
    [Fact]
    public void No_text_takes_long()
    {
        const int Many = 40_000;
        string[] texts =
        [
            Times("[", Many), Times("]", Many), Times("[a](", Many), Times("[a](<b", Many), Times("![[]()", Many), Times("*a **a ", Many), Times("a**b", Many) + Times("c* ", Many), Times("a_ ", Many), Times("*a_ ", Many),
            Times("`", Many), string.Concat(Enumerable.Range(1, 400).Select(i => "e" + new string('`', i))), Times("<!-- ", Many), Times("<a b='", Many), Times("<?", Many), Times("<![CDATA[", Many), Times("> ", Many), Times(">", 1000) + "\n" + Times("> a\n", Many),
            Times("- ", Many), Times("  - a\n", Many), string.Concat(Enumerable.Range(0, 1000).Select(i => new string(' ', i) + "- a\n")), Times("|-|-|\n|-|\n", Many), "|" + Times("a|", 90) + "\n|" + Times("-|", 90) + "\n" + Times("|\n", Many), Times("[a]: b\n", Many), Times("[a]: b '\n", Many),
            Times("# a\n", Many), Times("\\", Many), Times("&", Many), Times("&#", Many), Times("&copy;", Many), Times("www.", Many), Times("http://a.b/", Many) + Times(")", Many), Times("(www.", Many), Times("_www.", Many), "a|b\n-|-\n" + Times("|", 20 * Many), Times("~a ", Many), Times("**a** ", Many) + Times("b* ", Many), Times("\t", Many), Times("a\n", Many), Times("a\n\n", Many), Times("```\n", Many),
            Times("[a][", Many), Times("[^a]", Many) + "\n\n[^a]: b", Times("[^a]: b\n", Many), Times("[^", Many) + "\n\n[^a]: b", Times("*a_ [^a] ", Many) + "\n\n[^a]: b", Times("[a]", Many) + "\n\n[a]: b", Times("![a](b", Many), Times("*_~", Many), Times("a *b _c ", Many) + Times("d* ", Many), Times("**x [a*b**c*](d)", Many / 4),
        ];
        var slow = new List<string>();
        foreach (var text in texts)
        {
            var clock = Stopwatch.StartNew();
            Markdown.Read(text);
            if (clock.Elapsed > Patience(5)) slow.Add($"{text[..20]}: {clock.ElapsedMilliseconds} ms");
        }
        Assert.True(slow.Count == 0, string.Join('\n', slow));

        static string Times(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();
    }

    [Fact]
    public void Any_text_becomes_blocks_that_print()
    {
        string[] parts = ["\n", "\n\n", "    ", "  ", "\t", "> ", "- ", "1. ", "2) ", "# ", "* ", "*", "**", "_", "`", "```", "~~~", "~~", "[", "]", "(", ")", "![", "](https://example.com)", "[a]: https://example.com\n", "[^n]", "[^n]: ", "|", "|-|-|\n", "a|b\n", "---\n", "===\n", "<br>", "<!--", "-->", "<div>", "\\", "&amp;", "&#0;", "word", "łódź", "http://example.com/", "#", "x"];
        for (var seed = 0; seed < 1500; seed++)
        {
            var random = new Random(seed);
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 60)).Select(_ => parts[random.Next(parts.Length)]));
            var result = new Document { Font = Liberation.Sans, Body = [.. Markdown.Read(text)] }.ToPdf(new() { Replacement = new('?') });
            if (result is not PdfResult.Done) Assert.Fail($"seed {seed}: {result}\n{text}");
        }
    }

    private static string Same(string html) => html.Replace("\r", "").Trim('\n');

    internal static string Html(string text, bool extended)
    {
        var (root, links, _) = BlockReader.Read(text, extended);
        var html = new StringBuilder();
        Write(root, false);
        return html.ToString();

        void Line()
        {
            if (html.Length > 0 && html[^1] != '\n') html.Append('\n');
        }

        void Write(Node node, bool tight)
        {
            switch (node.Kind)
            {
                case Kind.Document: foreach (var kid in node.Kids) Write(kid, false); break;
                case Kind.Quote:
                    Line();
                    html.Append("<blockquote>\n");
                    foreach (var kid in node.Kids) Write(kid, false);
                    Line();
                    html.Append("</blockquote>\n");
                    break;
                case Kind.List:
                    Line();
                    html.Append(node.Ordered ? node.Number == 1 ? "<ol>\n" : $"<ol start=\"{node.Number}\">\n" : "<ul>\n");
                    foreach (var item in node.Kids)
                    {
                        html.Append(item.Done switch { true => "<li><input type=\"checkbox\" checked=\"\" disabled=\"\" /> ", false => "<li><input type=\"checkbox\" disabled=\"\" /> ", _ => "<li>" });
                        foreach (var kid in item.Kids)
                        {
                            if (node.Loose || kid.Kind != Kind.Paragraph) Line();
                            Write(kid, !node.Loose);
                        }
                        html.Append("</li>\n");
                    }
                    html.Append(node.Ordered ? "</ol>\n" : "</ul>\n");
                    break;
                case Kind.Paragraph:
                    if (node.Text.Length == 0) break;
                    html.Append(tight ? "" : "<p>").Append(Inline(node.Text.ToString())).Append(tight ? "" : "</p>\n");
                    break;
                case Kind.Heading: Line(); html.Append($"<h{node.Number}>{Inline(node.Text.ToString())}</h{node.Number}>\n"); break;
                case Kind.Code:
                    Line();
                    html.Append(node.Info.Length > 0 ? $"<pre><code class=\"language-{Escape(node.Info.Split(' ', '\t')[0])}\">" : "<pre><code>").Append(Escape(node.Text.ToString())).Append("</code></pre>\n");
                    break;
                case Kind.Html: Line(); html.Append(node.Text); break;
                case Kind.Break: Line(); html.Append("<hr />\n"); break;
                case Kind.Table:
                    Line();
                    html.Append("<table>\n<thead>\n");
                    Row(node, 0, "th");
                    html.Append("</thead>\n");
                    if (node.Rows.Count > 1) html.Append("<tbody>\n");
                    for (var i = 1; i < node.Rows.Count; i++) Row(node, i, "td");
                    html.Append(node.Rows.Count > 1 ? "</tbody>\n</table>\n" : "</table>\n");
                    break;
            }
        }

        void Row(Node table, int row, string tag)
        {
            html.Append("<tr>\n");
            for (var i = 0; i < table.Columns.Length; i++)
            {
                var align = table.Columns[i] switch { Align.Centre => " align=\"center\"", Align.Right => " align=\"right\"", Align.Left => " align=\"left\"", _ => "" };
                html.Append($"<{tag}{align}>{(i < table.Rows[row].Length ? Inline(table.Rows[row][i]) : "")}</{tag}>\n");
            }
            html.Append("</tr>\n");
        }

        string Inline(string line)
        {
            var (inline, pictures, titles) = (new StringBuilder(), 0, new Stack<string?>());
            foreach (var piece in InlineReader.Read(line, links, null, extended))
                if (piece.Mark == Mark.OpenImage)
                {
                    titles.Push(piece.Title);
                    if (pictures++ == 0) inline.Append($"<img src=\"{Address(piece.Value)}\" alt=\"");
                }
                else if (piece.Mark == Mark.CloseImage)
                {
                    var title = titles.Pop();
                    if (--pictures == 0) inline.Append(title is null ? "\" />" : $"\" title=\"{Escape(title)}\" />");
                }
                else if (pictures > 0) inline.Append(piece.Mark is Mark.Text or Mark.Code ? Escape(piece.Value) : piece.Mark == Mark.SoftBreak ? "\n" : "");
                else inline.Append(piece.Mark switch
                {
                    Mark.Text => Escape(piece.Value),
                    Mark.Code => $"<code>{Escape(piece.Value)}</code>",
                    Mark.Html => piece.Value,
                    Mark.SoftBreak => "\n",
                    Mark.HardBreak => "<br />\n",
                    Mark.OpenEmphasis => "<em>",
                    Mark.CloseEmphasis => "</em>",
                    Mark.OpenStrong => "<strong>",
                    Mark.CloseStrong => "</strong>",
                    Mark.OpenStrike => "<del>",
                    Mark.CloseStrike => "</del>",
                    Mark.OpenLink => $"<a href=\"{Address(piece.Value)}\"{(piece.Title is null ? "" : $" title=\"{Escape(piece.Title)}\"")}>",
                    _ => "</a>",
                });
            return inline.ToString();
        }

        static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        static string Address(string target)
        {
            var clean = new StringBuilder();
            for (var i = 0; i < target.Length; i++)
                if (target[i] == '%' && i + 2 < target.Length && char.IsAsciiHexDigit(target[i + 1]) && char.IsAsciiHexDigit(target[i + 2]) || char.IsAsciiLetterOrDigit(target[i]) || ";/?:@&=+$,-_.!~*'()#".Contains(target[i])) clean.Append(target[i]);
                else
                {
                    var length = char.IsSurrogatePair(target, i) ? 2 : 1;
                    foreach (var one in Encoding.UTF8.GetBytes(target.Substring(i, length))) clean.Append($"%{one:X2}");
                    i += length - 1;
                }
            return Escape(clean.ToString());
        }
    }

    [Theory]
    [InlineData("2026. That was a year", "2026. That was a year")]
    [InlineData("# 1 - *not* a list", "# 1 - not a list")]
    [InlineData("- **a** `b*c`", "- a b*c")]
    [InlineData("    four spaces", "four spaces")]
    [InlineData("> a | b", "> a | b")]
    [InlineData("", "")]
    public void A_line_of_its_own_has_no_blocks(string source, string text) => Assert.Equal(text, Layout.Builder.Plain(Markdown.ReadInline(source)));

    [Fact]
    public void Notes_of_others_are_asked_for()
    {
        var asked = new List<string>();
        var look = new MarkdownLook { Note = name => { asked.Add(name); return name == "s1" ? new Link("https://example.com", "[1]") : null; } };
        Assert.Equal("a[1] b[^x] c", Layout.Builder.Plain(Markdown.ReadInline("a[^s1] b[^x] c", look)));
        Assert.Contains("s1", asked);
        var blocks = Markdown.Read("a[^s1] and[^own]\n\n[^own]: mine", look);
        var paragraph = Assert.IsType<Paragraph>(Assert.Single(blocks));
        Assert.Contains(paragraph.Content, one => one is Link);
        Assert.Contains(paragraph.Content, one => one is Footnote);
        Assert.DoesNotContain("own", asked); // a note of the text itself comes first
        Markdown.ReadInline("[a](javascript:b) ![c](d.png)", null, out var losses);
        Assert.Equal(2, losses.Count);
    }
}
