using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Druk.Fonts;
using Druk.Samples;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Word files. Microsoft's own library looks at every one of them, so what is not allowed in a Word file does not get past.</summary>
public class DocxTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    internal static DocxResult.Done Word(Document document, DocxOptions? options = null)
    {
        var result = document.ToDocx(options);
        var done = result as DocxResult.Done ?? throw new Xunit.Sdk.XunitException($"Refused: {result}");
        Validate(done.Bytes, "");
        return done;
    }

    private static void Validate(byte[] bytes, string about)
    {
        using var file = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var problems = new OpenXmlValidator(FileFormatVersions.Office2019).Validate(file).Take(5).Select(one => $"{one.Part?.Uri} {one.Path?.XPath}: {one.Description}").ToArray();
        Assert.True(problems.Length == 0, $"{about}\n{string.Join('\n', problems)}");
    }

    private static XElement Part(DocxResult.Done done, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(done.Bytes));
        using var stream = zip.GetEntry(path)!.Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace).Root!;
    }

    private static XElement Body(DocxResult.Done done) => Part(done, "word/document.xml").Element(W + "body")!;

    private static string Said(XElement element) => string.Concat(element.Descendants().Select(one => one.Name == W + "t" ? one.Value : one.Name == W + "br" ? "\n" : one.Name == W + "tab" && one.Parent!.Name == W + "r" ? "\t" : ""));

    private static string? Value(XElement? element, string name = "val") => element?.Attribute(W + name)?.Value;

    private static DocxRejection Refuse(Document document, DocxOptions? options = null) => Assert.IsType<DocxResult.Rejected>(document.ToDocx(options)).Reason;

    [Fact]
    public void Every_sample_is_a_Word_file()
    {
        foreach (var (name, document) in FileTests.Samples())
        {
            var done = Assert.IsType<DocxResult.Done>(document.ToDocx());
            Validate(done.Bytes, name);
            Assert.Equal(done.Bytes, Assert.IsType<DocxResult.Done>(document.ToDocx()).Bytes);
        }
    }

    [Fact]
    public void Random_documents_are_Word_files_or_refused()
    {
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        var written = 0;
        var refused = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 1500, seed =>
        {
            var result = RefusalTests.Any(seed, picture).Document.ToDocx();
            if (result is not DocxResult.Done done)
            {
                refused.Add($"seed {seed}: {result}");
                return;
            }
            Interlocked.Increment(ref written);
            Validate(done.Bytes, $"seed {seed}");
        });
        Assert.True(written > 1400, $"Only {written} were written.\n{string.Join('\n', refused.Take(20))}");
    }

    [Fact]
    public void Headings_and_paragraphs_have_the_styles_that_Word_knows()
    {
        var done = Word(Document(new Heading(1, "One"), "Text", new Heading(2, "Two") { Align = Align.Centre }, new Heading(3, "Three") { Bookmark = false }) with { Gap = 6, Language = "pl", Title = "T\u0001i\ntle", Author = "A" });
        var styles = Part(done, "word/styles.xml").Elements(W + "style").ToDictionary(style => Value(style, "styleId")!);
        Assert.Equal("heading 1", Value(styles["Heading1"].Element(W + "name")));
        Assert.Equal("0", Value(styles["Heading1"].Descendants(W + "outlineLvl").Single()));
        Assert.Equal("120", Value(styles["Normal"].Descendants(W + "spacing").Single(), "after"));
        var paragraphs = Body(done).Elements(W + "p").ToArray();
        Assert.Equal(["Heading1", null, "Heading2", "Heading3"], paragraphs.Select(one => Value(one.Descendants(W + "pStyle").SingleOrDefault())));
        Assert.Equal(["One", "Text", "Two", "Three"], paragraphs.Select(Said));
        Assert.Equal("center", Value(paragraphs[2].Descendants(W + "jc").Single()));
        Assert.Equal("9", Value(paragraphs[3].Descendants(W + "outlineLvl").Single())); // text, and not in the list of headings
        // A plain paragraph says nothing about itself, so a change of the style changes it.
        Assert.Empty(paragraphs[1].Element(W + "pPr")!.Elements());
        Assert.Equal("pl-PL", Value(Part(done, "word/styles.xml").Descendants(W + "lang").Single()));
        Assert.Contains("Ti tle", Part(done, "docProps/core.xml").Value);
        Assert.Empty(done.Changes);
    }

    [Fact]
    public void Lists_are_numbered_by_Word_when_it_can_count_that_way()
    {
        (string Format, string Text, int Start)? Numbered(Func<int, string>? marker, int start = 1, int count = 4)
        {
            var done = Word(Document(new List([.. Enumerable.Repeat((Block)"item", count)]) { Marker = marker, Start = start }));
            Assert.Equal(count, Body(done).Elements(W + "p").Count());
            if (!Body(done).Descendants(W + "numPr").Any())
            {
                Assert.Equal(Enumerable.Range(start, count).Select(i => $"{marker!(i)}\titem"), Body(done).Elements(W + "p").Select(Said));
                return null;
            }
            Assert.All(Body(done).Elements(W + "p"), one => Assert.Equal("item", Said(one)));
            var numbering = Part(done, "word/numbering.xml");
            var level = numbering.Descendants(W + "lvl").First();
            return (Value(level.Element(W + "numFmt"))!, Value(level.Element(W + "lvlText"))!, int.Parse(Value(numbering.Descendants(W + "startOverride").Single())!));
        }

        Assert.Equal(("decimal", "%1.", 1), Numbered(List.Numbers));
        Assert.Equal(("decimal", "%1.", 7), Numbered(List.Numbers, 7));
        Assert.Equal(("lowerLetter", "%1)", 1), Numbered(List.Letters, 1, 26));
        Assert.Null(Numbered(List.Letters, 1, 27)); // after z) come numbers, and Word would go on with aa)
        Assert.Equal(("decimal", "§ %1", 3), Numbered(i => $"§ {i}", 3));
        Assert.Equal(("upperRoman", "%1.", 1), Numbered(i => new[] { "", "I", "II", "III", "IV" }[i] + "."));
        Assert.Equal(("bullet", "•", 1), Numbered(_ => "•"));
        Assert.Equal(("bullet", "–", 1), Numbered(null));
        Assert.Null(Numbered(i => $"{i * i}."));
        Assert.Null(Numbered(i => $"{i}%"));
        Assert.Null(Numbered(i => $"1{i}.", 1, 2)); // 11, 12 are not 1 and 2 with something before
        Assert.Null(Numbered(i => i % 2 == 0 ? "+" : "-"));
    }

    [Fact]
    public void Each_list_counts_for_itself()
    {
        var done = Word(Document(new List("a", new Column("b", new List("c", "d") { Marker = List.Letters })) { Marker = List.Numbers }, new List("e") { Marker = List.Numbers }, new List("f"), new List("g")));
        var paragraphs = Body(done).Elements(W + "p").ToArray();
        Assert.Equal(["0", "0", "1", "1", "0", "0", "0"], paragraphs.Select(one => Value(one.Descendants(W + "ilvl").Single())));
        var numbers = paragraphs.Select(one => Value(one.Descendants(W + "numId").Single())).ToArray();
        Assert.Equal(numbers[0], numbers[1]);
        Assert.Equal(numbers[2], numbers[3]);
        Assert.Equal(numbers[5], numbers[6]);
        Assert.Equal(4, numbers.Distinct().Count());
    }

    [Fact]
    public void Tables_keep_joined_cells_headers_and_widths()
    {
        var line = new Line(0.5, Colour.Black);
        var done = Word(Document(new Table(100, 60, Width.Share())
        {
            Header = [new("H", "I", "J")],
            Rows = [new(new Cell("tall") { Rows = 2 }, new Cell("wide") { Columns = 2 }), new("x", "y"), new(new Cell("all") { Columns = 3, Background = Colour.Hex("#112233") }) { LineAbove = new(2, Colour.Black) }],
            Outline = line, RowLine = line, HeaderBackground = Colour.Grey(200),
        }) with { Page = new() { Width = 340, Height = 400, Margins = 20 } });
        var table = Body(done).Element(W + "tbl")!;
        Assert.Equal(["2000", "1200", "2800"], table.Element(W + "tblGrid")!.Elements().Select(one => Value(one, "w")));
        var rows = table.Elements(W + "tr").ToArray();
        Assert.Equal([1, 0, 0, 0], rows.Select(row => row.Descendants(W + "tblHeader").Count()));
        Assert.All(rows, row => Assert.Single(row.Descendants(W + "cantSplit")));
        Assert.Equal([3, 2, 3, 1], rows.Select(row => row.Elements(W + "tc").Count()));
        Assert.Equal(["restart", "continue"], table.Descendants(W + "vMerge").Select(one => Value(one)));
        Assert.Equal(["2", "3"], table.Descendants(W + "gridSpan").Select(one => Value(one)));
        Assert.Equal("112233", Value(rows[3].Descendants(W + "shd").Single(), "fill"));
        Assert.Equal("16", Value(rows[3].Descendants(W + "top").Single(), "sz"));
        Assert.All(rows[2].Elements(W + "tc"), cell => Assert.Equal("16", Value(cell.Descendants(W + "bottom").Single(), "sz"))); // the same line from the other side
        Assert.Equal("HIJtallwidexyall", Said(table));
        Assert.Equal("", Said(Body(done).Elements(W + "p").Last())); // there has to be a paragraph after a table
    }

    [Fact]
    public void Sections_have_their_paper_headers_and_page_numbers()
    {
        var done = Word(Document("a", new PageBreak(), "b", new PageBreak(PageSetup.A5.Turned()), "c") with
        {
            Page = new() { Header = "every", FirstHeader = "first", Footer = new Paragraph("p. ", new PageNumber(), "/", new PageCount()), Watermark = new("DRAFT") },
        });
        var sections = Body(done).Descendants(W + "sectPr").ToArray();
        Assert.Equal(2, sections.Length);
        Assert.Equal(["11906", "11906"], [Value(sections[0].Element(W + "pgSz"), "w"), Value(sections[1].Element(W + "pgSz"), "w")]);
        Assert.Equal("landscape", Value(sections[1].Element(W + "pgSz"), "orient"));
        Assert.Single(sections[0].Elements(W + "titlePg"));
        Assert.Empty(sections[1].Elements(W + "titlePg"));
        Assert.Single(Body(done).Descendants(W + "pageBreakBefore"));
        var targets = Part(done, "word/_rels/document.xml.rels").Elements().ToDictionary(one => one.Attribute("Id")!.Value, one => one.Attribute("Target")!.Value);
        string Edge(XElement section, string name, string type) => string.Concat(section.Elements(W + name).Where(one => Value(one, "type") == type).Select(one => targets[one.Attribute(R + "id")!.Value]).Select(path => Said(Part(done, "word/" + path)) + string.Concat(Part(done, "word/" + path).Descendants(W + "instrText").Select(one => one.Value))));
        Assert.Equal("every", Edge(sections[0], "headerReference", "default"));
        Assert.Equal("first", Edge(sections[0], "headerReference", "first"));
        Assert.Equal("p. 1/1 PAGE  NUMPAGES ", Edge(sections[0], "footerReference", "default"));
        Assert.Equal("p. 1/1 PAGE  NUMPAGES ", Edge(sections[0], "footerReference", "first"));
        // The second has none, and has to say so, or it would go on with those of the first.
        Assert.Equal(2, sections[1].Elements().Count(one => one.Name.LocalName.EndsWith("Reference", StringComparison.Ordinal)));
        Assert.Equal("", Edge(sections[1], "headerReference", "default") + Edge(sections[1], "footerReference", "default"));
    }

    [Fact]
    public void Links_lead_to_bookmarks_and_addresses()
    {
        var done = Word(Document(new Paragraph(new Link("#żółw 1", "there"), new Link("https://example.com/?a=1&b=\"2\"", "out")), new Paragraph("a") { Id = "żółw 1" }, new Table(100) { Id = "ŻÓŁW 1", Rows = [new("b")] }));
        var link = Body(done).Descendants(W + "hyperlink").First();
        var marks = Body(done).Descendants(W + "bookmarkStart").ToArray();
        Assert.Equal(Value(link, "anchor"), Value(marks[0], "name"));
        Assert.Equal(2, marks.Select(one => Value(one, "name")!.ToLowerInvariant()).Distinct().Count());
        Assert.Contains("https://example.com/?a=1&b=", Part(done, "word/_rels/document.xml.rels").ToString().Replace("&amp;", "&"));
        var nowhere = Assert.IsType<DocxResult.Rejected>(Document("a", new Column("b", new Paragraph(new Link("#nowhere", "c")))).ToDocx());
        Assert.Equal((DocxRejection.WrongLink, "Body[1].Blocks[1]"), (nowhere.Reason, nowhere.Where));
        Assert.Equal(DocxRejection.WrongLink, Refuse(Document(new Paragraph("a") { Id = "x" }, new Paragraph("b") { Id = "x" })));
    }

    [Fact]
    public void Text_comes_out_as_it_went_in()
    {
        var done = Word(Document(new Paragraph(" aa  b\tc\nd\u2028e\u00ADf\u2011g ", new Text("w domu i z psem", TextStyle.Strong))) with { Language = "pl" });
        Assert.Equal(" aa  b c\nd\nefg w\u00A0domu i\u00A0z\u00A0psem", Said(Body(done)));
        Assert.Single(Body(done).Descendants(W + "softHyphen"));
        Assert.Single(Body(done).Descendants(W + "noBreakHyphen"));
        Assert.Single(Body(done).Descendants(W + "r"), run => run.Descendants(W + "b").Any());
        Assert.Empty(done.Changes);
    }

    [Fact]
    public void No_text_breaks_the_file()
    {
        var everything = new StringBuilder();
        for (var code = 0; code < 0x10000; code++) everything.Append((char)code); // control characters, halves, and what is no character at all
        string[] texts = ["]]>", "<w:p/>", "&amp;&#0;", "\0", "a\uD83Db", "\uDE00\uD83D", "\uFFFE\uFFFF", "\r\n\t\v\f", new('x', 100_000), "\U0001F600", everything.ToString()];
        foreach (var text in texts)
        {
            var done = Word(Document(text, new Heading(1, text), new List(text) { Marker = _ => text.Length > 1000 ? text[..1000] : text }, new Table(100) { Rows = [new(text)] }, new Image(Picture.FromPixels(1, 1, new byte[4])) { Description = text }, new Paragraph("i") { Id = text.Length == 0 ? null : text }) with
            {
                Title = text, Author = text, Creator = text, Subject = text, Keywords = text, Language = text, Page = new() { Header = text, Watermark = new(text) },
            });
            if (text.Contains('\uD83D') && text.Length < 5 && text != "\U0001F600") Assert.Contains(done.Changes, one => one.Kind == DocxChangeKind.Character);
        }
    }

    [Fact]
    public void What_is_missing_makes_no_exception()
    {
        var style = new TextStyle { Font = Liberation.Serif };
        var document = Document(new Heading(1, "a"), new Paragraph("b", new Link("#x", "c"), new Text("d", style)) { Id = "x", Style = style }, new Row(new RowItem("e", 30), new Column("f")), new Frame("g"),
            new List("h") { Marker = List.Numbers }, new QrCode("i"), new Rule(new(1, Colour.Black)), new Spacer(3), new Image(Picture.Load(PngMaker.Make(2, 8, false, 4, 4, false, new Random(1)).File)),
            new Table(50, Width.Auto) { Header = [new("j", "k")], Rows = [new("l", new Cell("m") { Style = style })] }, new PageBreak(new() { FirstHeader = "n" }), "o") with
        {
            Fallback = [Liberation.Mono], Style = style, Title = "p", Language = "pl", Attachments = [new("q.txt", "text/plain", "r"u8) { Description = "s" }],
            Page = new() { Header = "t", Footer = new Paragraph(new PageNumber()), Watermark = new("u") { Style = style } },
        };
        int written = 0, refused = 0;
        foreach (var broken in RefusalTests.Without(document).Cast<Document>())
            if (broken.ToDocx(new() { FontNames = null!, Substitutes = null! }) is DocxResult.Done done)
            {
                Validate(done.Bytes, "");
                written++;
            }
            else refused++;
        Assert.True(written > 40 && refused > 5, $"{written} {refused}");
        Assert.IsType<DocxResult.Done>(Document(null!, new Column((Block)null!), new Table(50, 50) { Rows = [new(null!, "a")] }, new Row((RowItem)null!, "a"), new List((Block)null!), new QrCode(null!), new Frame(null!)).ToDocx());
        Assert.Equal(DocxRejection.Misplaced, Refuse(Document(new Image(null!))));
        Assert.Equal(DocxRejection.WrongTable, Refuse(Document(new Table(50) { Rows = [null!] })));
        Assert.Equal(DocxRejection.MissingFont, Refuse(new() { Font = null!, Body = ["a"] }));
        Validate(((DocxResult.Done)Document().ToDocx()).Bytes, "empty");
    }

    [Fact]
    public void Mistakes_are_refused_quickly_and_say_where_they_are()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Block twice = "a", table = "a", row = "a", deep = "a";
        Inline link = "a";
        for (var i = 0; i < 50; i++) twice = new Column(twice, twice);
        for (var i = 0; i < 50; i++) table = new Table(Width.Auto, Width.Auto) { Rows = [new(table, table)] };
        for (var i = 0; i < 50; i++) row = new Row(new RowItem(row, Width.Auto), new RowItem(row, Width.Auto));
        for (var i = 0; i < 30; i++) link = new Link("#a", link, link);
        foreach (var block in new[] { twice, table, row, new Paragraph(link) }) Assert.Equal(DocxRejection.TooMuchWork, Refuse(Document(block), new() { MaxPages = 100 }));
        for (var i = 0; i < 1000; i++) deep = new Column(deep);
        Assert.Equal(DocxRejection.Misplaced, Refuse(Document(deep)));
        Assert.Equal(DocxRejection.TooLarge, Refuse(Document(new Table(Enumerable.Repeat(new TableColumn(5), 64).ToArray()) { Rows = [new(Enumerable.Repeat((Cell)"a", 64).ToArray())] })));
        Assert.Equal(DocxRejection.TooMuchForQrCode, Refuse(Document(new QrCode(new string('ą', 1500)))));
        Assert.Equal(DocxRejection.Misplaced, Refuse(Document(new Paragraph(new PageNumber()))));
        Assert.Equal(DocxRejection.Misplaced, Refuse(Document(new Column(new PageBreak()))));
        Assert.Equal(DocxRejection.TooLarge, Refuse(Document("a") with { Page = new() { Margins = 1000 } }));
        foreach (var wrong in new[] { double.NaN, double.PositiveInfinity, -1, 1e9 })
        {
            Block[] blocks =
            [
                new Paragraph("a") { SpaceBefore = wrong }, new Paragraph("a") { Style = new() { Size = wrong } }, new Paragraph("a") { Style = new() { LineHeight = wrong } }, new Paragraph("a") { FirstLineIndent = wrong }, new Column("a") { Gap = wrong },
                new Row("a", "b") { Gap = wrong }, new Frame("a") { Padding = wrong }, new Frame("a") { Width = wrong }, new Frame("a") { CornerRadius = wrong }, new Frame("a") { Border = new(wrong, Colour.Black) }, new List("a") { Indent = wrong },
                new Rule(new(wrong, Colour.Black)), new Spacer(wrong), new QrCode("a") { Size = wrong }, new Table(wrong) { Rows = [new("a")] }, new Table(100) { Rows = [new("a")], RowLine = new(wrong, Colour.Black) },
            ];
            foreach (var block in blocks) Assert.True(Document(block).ToDocx() is DocxResult.Rejected { Reason: DocxRejection.WrongNumber or DocxRejection.TooLarge, Where: not null }, $"{wrong}: {block}");
        }
        static string? Where(Document document) => Assert.IsType<DocxResult.Rejected>(document.ToDocx()).Where;
        var bad = new Paragraph("a") { SpaceBefore = -1 };
        Assert.Equal("Body[1].Blocks[2].Rows[1].Cells[1].Content.Items[1]", Where(Document("a", new Column("b", "c", new Table(Width.Auto, Width.Share()) { Rows = [new("a", "b"), new(new Cell("c"), new Cell(new Frame(new List("x", bad))))] }))));
        Assert.Equal("Page.Footer.Blocks[0]", Where(Document("a") with { Page = new() { Footer = new Column(bad) } }));
        Assert.Equal("Body[1].Page.Header", Where(Document("a", new PageBreak(new() { Header = bad }))));
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => Document("a").ToDocx(ct: source.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());
    }

    [Fact]
    public void The_largest_and_the_smallest_numbers_are_still_ones_that_Word_has()
    {
        foreach (var size in new[] { 0.001, 0.04, 40, 1500, 14_400 })
        {
            var line = new Line(size, Colour.Black);
            var picture = Picture.FromPixels(2, 1, new byte[8]);
            Block[] blocks =
            [
                new Paragraph("a") { SpaceBefore = size, SpaceAfter = size }, new Paragraph("a") { Style = new() { Size = size } }, new Paragraph("a") { Style = new() { LineHeight = size } }, new Paragraph("a") { Style = new() { LetterSpacing = size, Rise = -size } },
                new Paragraph("a") { FirstLineIndent = size }, new Column("a", "b") { Gap = size }, new Row("a", "b") { Gap = size }, new Row(new RowItem("a", size), new RowItem("b", Width.Auto)), new Frame("a") { Padding = size }, new Frame("a") { Width = size },
                new Frame("a") { Border = line, LeftBar = line, MinHeight = size }, new Frame("a") { Border = line, Background = Colour.Black }, new List("a", "b") { Indent = size, Gap = size, Marker = List.Numbers }, new List("a", "b") { Indent = size, Marker = i => $"{i * i}" },
                new Rule(line) { Width = size }, new Spacer(size), new QrCode("a") { Size = size }, new Image(picture) { Width = size }, new Image(picture) { Height = size }, new Table(size, size) { Rows = [new("a", "b")] },
                new Table(100, 50) { Rows = [new("a", "b") { LineAbove = line }], RowLine = line, ColumnLine = line, Outline = line, Padding = size },
            ];
            var written = 0;
            var refused = new System.Collections.Generic.List<string>();
            foreach (var block in blocks)
            {
                var result = Document(block, "z").ToDocx();
                if (result is not DocxResult.Done done)
                {
                    refused.Add(((DocxResult.Rejected)result).Message);
                    continue;
                }
                Validate(done.Bytes, $"{size}: {block}");
                written++;
            }
            Assert.True(written >= 14, $"{size}: {written}\n{string.Join('\n', refused)}");
        }
        Word(Document("a") with { Page = new() { Width = 14_400, Height = 14_400, Margins = 5000, Gap = 3000, Header = "h", Watermark = new("w") { Angle = -360, Style = new() { Size = 2000 } } } });
        Word(Document("a") with { Style = new() { Size = 2000, LineHeight = 20 }, Gap = 14_400 });
    }

    [Fact]
    public void What_Word_shows_otherwise_is_told()
    {
        var done = Word(Document(new Frame("a") { Border = new(1, Colour.Black), CornerRadius = 5, Padding = 5 }, new Paragraph(new Text("b", new() { Colour = new(0, 0, 0, 0.5) })), new Paragraph("c 漢"), new Column(new Table(300, 300) { Rows = [new("d", "e")] }),
            new Paragraph("f") { LinesTogether = 3 }, new List(new Paragraph("g") { FirstLineIndent = 9 }), new Paragraph("漢")) with { Language = "po polsku", Attachments = [new("q.txt", "text/plain", "r"u8)], Page = PageSetup.A5 with { Watermark = new("w") { Over = true } } });
        Assert.Equal([DocxChangeKind.Watermark, DocxChangeKind.RoundedCorners, DocxChangeKind.Opacity, DocxChangeKind.Character, DocxChangeKind.Width, DocxChangeKind.LinesTogether, DocxChangeKind.Indent, DocxChangeKind.Language, DocxChangeKind.Attachment],
            done.Changes.Select(one => one.Kind).OrderBy(kind => kind is DocxChangeKind.Watermark ? 0 : kind is DocxChangeKind.Language ? 2 : kind is DocxChangeKind.Attachment ? 3 : 1));
        var missing = done.Changes.Single(one => one.Kind == DocxChangeKind.Character);
        Assert.Equal(("Body[2]", 2), (missing.Where, missing.Count));
        Assert.Equal("Body[3].Blocks[0]", done.Changes.Single(one => one.Kind == DocxChangeKind.Width).Where);
    }

    [Fact]
    public void Typefaces_go_by_name()
    {
        var document = Document(new Paragraph("a", new Text("b", TextStyle.Strong), new Text("c", new() { Font = Liberation.Serif })));
        var done = Word(document);
        Assert.Equal(["Liberation Sans", "Liberation Serif"], Part(done, "word/fontTable.xml").Elements().Select(one => Value(one, "name")));
        Assert.Equal(["Arial", "Times New Roman"], Part(done, "word/fontTable.xml").Descendants(W + "altName").Select(one => Value(one)));
        Assert.Equal(["swiss", "roman"], Part(done, "word/fontTable.xml").Descendants(W + "family").Select(one => Value(one)));
        Assert.Equal("Liberation Serif", Value(Body(done).Descendants(W + "rFonts").Single(), "ascii"));
        done = Word(document, new() { FontNames = new Dictionary<string, string> { ["Liberation Sans"] = "Calibri" }, Substitutes = new Dictionary<string, string> { ["Calibri"] = "Carlito" } });
        Assert.Equal("Calibri", Value(Part(done, "word/styles.xml").Descendants(W + "rFonts").First(), "ascii"));
        Assert.Equal("Carlito", Value(Part(done, "word/fontTable.xml").Descendants(W + "altName").Single()));
        // One font for all: Word is told to make the letters bold, and the caller is told that it will.
        done = Word(document with { Font = new(Liberation.Sans.Regular) });
        Assert.Equal(DocxChangeKind.Font, Assert.Single(done.Changes).Kind);
    }

    [Fact]
    public void The_culture_of_the_machine_changes_nothing()
    {
        var expected = Word(Specimen.Make()).Bytes;
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "ar-SA", "tr-TR", "pl-PL", "fa-IR" })
            {
                Thread.CurrentThread.CurrentCulture = new(culture);
                Assert.Equal(expected, Word(Specimen.Make()).Bytes);
            }
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }
}
