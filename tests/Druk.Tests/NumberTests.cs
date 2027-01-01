using System.IO.Compression;
using System.Xml.Linq;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>How pages are numbered, pages that differ on the left and on the right, room around headings, and raised and lowered text. In PDF and in Word files.</summary>
public class NumberTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static readonly PageSetup Book = Small(3) with { Height = 200, Footer = new Paragraph(new PageNumber(), "/", new PageCount()) };

    private static XElement Part(DocxResult.Done done, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(done.Bytes));
        using var stream = zip.GetEntry($"word/{name}.xml")!.Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace).Root!;
    }

    private static string? Value(XElement element, string name = "val") => element.Attribute(W + name)?.Value;

    private static string[] Last(Document document)
    {
        var file = document.Read();
        return [.. Enumerable.Range(1, file.Pages.Count).Select(page => file.Lines(page)[^1])];
    }

    [Fact]
    public void Each_part_counts_its_pages_in_its_own_way()
    {
        var document = Document(new Paragraph("See ", new PageOf("two"), ", ", new PageOf("app")), new PageBreak(), "b", new PageBreak(), "c",
            new PageBreak(Book with { FirstNumber = 1 }), "d", new PageBreak { Id = "two" }, "e",
            new PageBreak(Book with { Numbers = NumberStyle.UpperLetter, FirstNumber = 26 }) { Id = "app" }, "f", new PageBreak(), "g",
            new PageBreak(Book), "h") with { Page = Book with { Numbers = NumberStyle.LowerRoman } };
        Assert.Equal(["i/8", "ii/8", "iii/8", "1/8", "2/8", "Z/8", "AA/8", "28/8"], Last(document));
        var file = document.Read();
        Assert.Equal("See 2, Z", file.Lines(1)[0]);
        Assert.Contains("/PageLabels <</Nums [0 <</S /r>> 3 <</S /D>> 5 <</S /A /St 26>> 7 <</S /D /St 28>> ]>>", file.Root);
        Assert.Equal(6, document.Print().Places["app"]);
        Assert.DoesNotContain("PageLabels", (document with { Page = Book, Body = ["a"] }).Read().Root);

        var sections = Part(DocxTests.Word(document), "document").Descendants(W + "sectPr").ToArray();
        Assert.Equal([("lowerRoman", null), (null, "1"), ("upperLetter", "26"), default], sections.Select(section => section.Element(W + "pgNumType") is { } numbers ? (Value(numbers, "fmt"), Value(numbers, "start")) : default));
        Assert.Contains("See 2, Z", string.Concat(Part(DocxTests.Word(document), "document").Descendants(W + "t").Select(text => text.Value)));
    }

    [Theory]
    [InlineData(NumberStyle.LowerRoman, 3999, "mmmcmxcix", "4000")]
    [InlineData(NumberStyle.LowerLetter, 26, "z", "aa")]
    [InlineData(NumberStyle.UpperLetter, 53, "AAA", "BBB")]
    [InlineData(NumberStyle.UpperLetter, 999, "KKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKK", "1000")]
    public void Numbers_of_pages_have_an_end(NumberStyle style, int first, string one, string two) =>
        Assert.Equal([one, two], Last(Document("a", new PageBreak(), "b") with { Page = new() { Numbers = style, FirstNumber = first, Footer = new Paragraph(new PageNumber()) } }));

    [Fact]
    public void Wrong_numbers_of_pages_are_refused()
    {
        foreach (var page in new[] { Book with { FirstNumber = 0 }, Book with { FirstNumber = -3 }, Book with { FirstNumber = int.MaxValue }, Book with { Numbers = (NumberStyle)9 } })
        {
            Assert.Equal(DocumentRejection.WrongNumber, (Document("a") with { Page = page }).Refuse());
            Assert.Equal(DocumentRejection.WrongNumber, Assert.IsType<DocxResult.Rejected>((Document("a") with { Page = page }).ToDocx()).Reason);
        }
    }

    [Fact]
    public void Left_and_right_pages_differ()
    {
        var page = Small(3) with { Height = 200, Margins = new(40, 20, 10, 20), Mirrored = true, Header = "right", EvenHeader = "left", FirstHeader = "first", EvenFooter = new Paragraph(new PageNumber()) };
        var document = Document("a", new PageBreak(), "b", new PageBreak(), "c", new PageBreak(page with { FirstNumber = 8, EvenHeader = null }), "d") with { Page = page };
        var file = document.Read();
        Assert.Equal(["first a", "left b 2", "right c", "right d 8"], Enumerable.Range(1, 4).Select(number => string.Join(' ', file.Lines(number))));
        Assert.Equal([40, 10, 40, 10], Enumerable.Range(1, 4).Select(number => Math.Round(file.Text(number)[0].X)));

        var word = DocxTests.Word(document);
        Assert.Empty(word.Changes);
        var settings = Part(word, "settings");
        Assert.NotNull(settings.Element(W + "mirrorMargins"));
        Assert.NotNull(settings.Element(W + "evenAndOddHeaders"));
        var sections = Part(word, "document").Descendants(W + "sectPr").ToArray();
        Assert.Equal(["even", "default", "first"], sections[0].Elements(W + "headerReference").Select(one => Value(one, "type")).Order(StringComparer.Ordinal).Reverse().OrderBy(one => one == "first").ThenBy(one => one == "default"));
        Assert.Equal(2, sections[1].Elements(W + "headerReference").Count());

        // Word mirrors the margins of all pages or of none.
        var some = DocxTests.Word(document with { Page = page with { Mirrored = false }, Body = ["a", new PageBreak(page), "b"] });
        Assert.Equal(DocxChangeKind.Margins, Assert.Single(some.Changes).Kind);
        Assert.Null(Part(DocxTests.Word(Document("a")), "settings").Element(W + "evenAndOddHeaders"));
    }

    [Fact]
    public void A_chapter_can_begin_on_the_right()
    {
        var page = Small(3) with { Height = 200, Margins = new(40, 20, 10, 20), Mirrored = true, Header = new Paragraph("h", new PageNumber(), "/", new PageCount()) };
        PageBreak right = new() { Side = PageSide.Right }, left = new() { Side = PageSide.Left };
        var document = Document("a", right, "b", right with { Id = "c" }, "c", left, "d", left, new Paragraph("e ", new PageOf("c")), new PageBreak(), "f", right, "g") with { Page = page };
        var file = document.Read();
        string[] pages = ["h1/9 a", "", "h3/9 b", "", "h5/9 c", "h6/9 d", "", "h8/9 e 5", "h9/9 f"];
        // After the ninth, f, the next on the right is the eleventh.
        pages = [.. pages.Select(line => line.Replace("/9", "/11")), "", "h11/11 g"];
        Assert.Equal(pages, Enumerable.Range(1, file.Pages.Count).Select(number => string.Join(' ', file.Lines(number))));
        // Numbers that begin anew: what counts is on which side the page before was.
        file = (Document("a", new PageBreak(), "b", new PageBreak(page with { FirstNumber = 1 }) { Side = PageSide.Right }, "c", new PageBreak(page with { FirstNumber = 1 }) { Side = PageSide.Right }, "d") with { Page = page with { Numbers = NumberStyle.LowerRoman } }).Read();
        Assert.Equal(["hi/5 a", "hii/5 b", "h1/5 c", "", "h1/5 d"], Enumerable.Range(1, file.Pages.Count).Select(number => string.Join(' ', file.Lines(number))));
        Assert.Contains("/PageLabels <</Nums [0 <</S /r>> 2 <</S /D>> 4 <</S /D>> ]>>", file.Root);

        var word = DocxTests.Word(document);
        Assert.Empty(word.Changes);
        Assert.Equal(["nextPage", "oddPage", "oddPage", "evenPage", "evenPage", "oddPage"], Part(word, "document").Descendants(W + "sectPr").Select(one => Value(one.Element(W + "type")!, "val")));
        Assert.Single(Part(DocxTests.Word(Document("a", right, "b") with { Page = page with { FirstNumber = 5 } }), "document").Descendants(W + "pgNumType"));

        foreach (var wrong in (PageBreak[])[new(page with { FirstNumber = 2 }) { Side = PageSide.Right }, new(page with { FirstNumber = 1 }) { Side = PageSide.Left }, new() { Side = (PageSide)7 }])
        {
            var refused = Assert.IsType<PdfResult.Rejected>(Document("a", wrong, "b").ToPdf());
            Assert.Equal((DocumentRejection.WrongNumber, "Body[1]"), (refused.Reason, refused.Where));
            var inWord = Assert.IsType<DocxResult.Rejected>(Document("a", wrong, "b").ToDocx());
            Assert.Equal((DocumentRejection.WrongNumber, "Body[1]"), (inWord.Reason, inWord.Where));
        }
        Assert.Equal(DocumentRejection.TooManyPages, Assert.IsType<PdfResult.Rejected>(document.ToPdf(new() { MaxPages = 10 })).Reason);
    }

    [Fact]
    public void A_page_can_be_named_after_its_last_section()
    {
        var header = new Paragraph(new RunningTitle(), "-", new RunningTitle { Last = true }, " ", new RunningTitle(2) { Last = true });
        Heading One(string text) => new(1, text);
        var document = Document("x", new PageBreak(), One("a"), new Heading(2, "a1"), One("b"), new PageBreak(), "x", new PageBreak(), One("c"), new Heading(2, "c1"), new Heading(2, "c2"), new PageBreak(), "x") with { Page = Small(8) with { Height = 200, Header = header } };
        var file = document.Read();
        Assert.Equal(["-", "a-b", "b-b", "c-c c2", "c-c c2"], Enumerable.Range(1, 5).Select(page => file.Lines(page)[0].Trim()));
        Assert.Contains("STYLEREF 1 \\l", string.Concat(Part(DocxTests.Word(document), "header1").Descendants(W + "instrText").Select(one => one.Value)));
    }

    [Fact]
    public void Headings_have_the_room_the_document_gives_them()
    {
        var plain = Document("a", new Heading(1, "b"), "c", new Heading(2, "d"), "e", new Heading(3, "f") { SpaceBefore = 5 }) with { Page = new() { Header = "x" } };
        var roomy = plain with { HeadingSpaces = [new(20, 7), new(10)] };
        double[] Tops(Document document) => [.. document.Read().Text(1).Skip(1).Select(piece => piece.Top)];
        Assert.Equal([0, 20, 27, 37, 37, 37], Tops(roomy).Zip(Tops(plain), (one, other) => Math.Round(one - other, 1)));
        // At the top of a page there is no room above, and in a file for Word there is the same room.
        Assert.Equal(Tops(Document(new Heading(1, "b"))), Tops(Document(new Heading(1, "b")) with { HeadingSpaces = [new(50)] }));
        var paragraphs = Part(DocxTests.Word(roomy), "document").Descendants(W + "p").ToArray();
        Assert.Equal("400", Value(paragraphs[1].Descendants(W + "spacing").First(), "before"));

        Assert.Equal(DocumentRejection.WrongNumber, (plain with { HeadingSpaces = [new(-1)] }).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Assert.IsType<DocxResult.Rejected>((plain with { HeadingSpaces = [new(double.NaN)] }).ToDocx()).Reason);
        Assert.Equal(plain.Print().Bytes, (plain with { HeadingSpaces = [null!] }).Print().Bytes);
    }

    [Fact]
    public void Levels_of_contents_have_room_between_them()
    {
        Block[] headings = [new Heading(1, "One"), new Heading(2, "Two"), new Heading(1, "Three")];
        double[] Tops(Contents contents) => [.. Document([contents, new PageBreak(), .. headings]).Read().Text(1).Where(piece => piece.Text.Trim('.', ' ') is "One" or "Two" or "Three").Select(piece => piece.Top)];
        Assert.Equal([0, 0, 9], Tops(new() { LevelGaps = [9] }).Zip(Tops(new()), (one, other) => Math.Round(one - other, 1)));
        Assert.Equal(DocumentRejection.WrongNumber, Document([new Contents { LevelGaps = [-1] }, .. headings]).Refuse());
    }

    [Fact]
    public void Text_is_raised_and_lowered()
    {
        var document = Document(new Paragraph("m", new Text("2", TextStyle.Superscript), " H", new Text("2", TextStyle.Subscript), "O e", new Link("https://example.com", new Text("x", TextStyle.Superscript)) { Style = TextStyle.Superscript })
        {
            Style = new() { Size = 20 },
        });
        var text = document.Read().Text(1);
        Assert.Equal([20, 13, 20, 13, 20, 8.45], text.Select(piece => piece.Size));
        // The smallest text there can be does not get smaller.
        Assert.Equal([0.6, 0.5], Document(new Paragraph("m", new Text("2", TextStyle.Superscript)) { Style = new() { Size = 0.6 } }).Read().Text(1).Select(piece => piece.Size));
        var line = text[0].Top;
        Assert.Equal([0, -7, 0, 3, 0, -11.55], text.Select(piece => Math.Round(piece.Top - line, 2)));
        var runs = Part(DocxTests.Word(document), "document").Descendants(W + "r").Select(run => run.Element(W + "rPr")?.Element(W + "position")).ToArray();
        Assert.Contains(runs, position => position is not null && Value(position) == "14");
        Assert.Contains(runs, position => position is not null && Value(position) == "-6");
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph(new Text("a", new() { Script = (TextScript)7 }))).Refuse());
        Assert.Equal(document.Read().Text(1), (document with { Style = new() { Script = TextScript.Normal } }).Read().Text(1));
    }

    [Theory]
    [InlineData("m<sup>2</sup>", "m|2^")]
    [InlineData("CO<SUB>2</SUB> **a<sup>b</sup>**", "CO|2_| |a|b^")]
    [InlineData("a<sup>b<sub>c</sub>d</sup>e", "a|b^|c_|d^|e")]
    [InlineData("a<sup>b", "a<sup>b")]
    [InlineData("a</sup>b", "a</sup>b")]
    [InlineData("a<sup>b<sub>c</sup>d", "a|b<sub>c^|d")]
    [InlineData("a<sub>b<sup>c</sup>d", "a<sub>b|c^|d")]
    [InlineData("a<sup class=\"x\">b</sup>", "a<sup class=\"x\">b</sup>")]
    [InlineData("`<sup>`2`</sup>`", "<sup>|2|</sup>")]
    public void Markdown_raises_and_lowers(string text, string said)
    {
        var paragraph = Assert.IsType<Paragraph>(Assert.Single(Markdown.Read(text)));
        Assert.Equal(said, string.Join('|', paragraph.Content.Cast<Text>().Select(one => one.Value + one.Style?.Script switch { TextScript.Superscript => "^", TextScript.Subscript => "_", _ => "" })));
    }
}
