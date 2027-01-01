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

    internal static void Validate(byte[] bytes, string about)
    {
        using var file = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var problems = new OpenXmlValidator(FileFormatVersions.Office2019).Validate(file).Take(5).Select(one => $"{one.Part?.Uri} {one.Path?.XPath}: {one.Description}").ToArray();
        Assert.True(problems.Length == 0, $"{about}\n{string.Join('\n', problems)}");
    }

    internal static XElement Part(DocxResult.Done done, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(done.Bytes));
        using var stream = zip.GetEntry(path)!.Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace).Root!;
    }

    private static XElement Body(DocxResult.Done done) => Part(done, "word/document.xml").Element(W + "body")!;

    private static string Said(XElement element) => string.Concat(element.Descendants().Select(one => one.Name == W + "t" ? one.Value : one.Name == W + "br" ? "\n" : one.Name == W + "tab" && one.Parent!.Name == W + "r" ? "\t" : ""));

    private static string? Value(XElement? element, string name = "val") => element?.Attribute(W + name)?.Value;

    private static DocumentRejection Refuse(Document document, DocxOptions? options = null) => Assert.IsType<DocxResult.Rejected>(document.ToDocx(options)).Reason;

    [Fact]
    public void Numbers_of_pages_say_how_they_are_written()
    {
        var done = Word(Document(new Paragraph("Start, see ", new PageOf("end"), " and ", new PageOf("start")) { Id = "start" }, new PageBreak(new() { Numbers = NumberStyle.UpperRoman, FirstNumber = 4 }), new Heading(1, "End") { Id = "end" },
            new PageBreak(new() { Numbers = NumberStyle.LowerLetter }), new Contents()) with { Page = new() { EvenFooter = new Paragraph(new PageNumber(), new PageCount()) } });
        var body = Body(done).Descendants(W + "instrText").Select(code => code.Value.Trim()).ToList();
        var starts = Body(done).Descendants(W + "bookmarkStart").Select(one => Value(one, "name")).ToList();
        Assert.Contains($@"PAGEREF {starts[0]}", body); // figures need no word about them
        Assert.Contains(body, code => code.StartsWith("PAGEREF") && code.EndsWith(@" \* ROMAN"));
        Assert.Contains(body, code => code.StartsWith("PAGEREF") && code.EndsWith(@" \* ROMAN \h"));
        // There is a footer for the other pages too, with nothing in it.
        var kinds = Body(done).Descendants(W + "footerReference").Select(one => Value(one, "type")).ToList();
        Assert.Equal(["default", "even"], kinds.Take(2));
        Assert.Contains(@"NUMPAGES \* Arabic", new[] { "word/footer1.xml", "word/footer2.xml" }.SelectMany(name => Part(done, name).Descendants(W + "instrText")).Select(code => code.Value.Trim()));
    }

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
            var document = RefusalTests.Any(seed, picture).Document;
            if (seed % 3 == 0) document = document with { Body = [new Contents(), .. document.Body] };
            var result = document.ToDocx();
            if (result is not DocxResult.Done done)
            {
                // The PDF looks further once it has found a mistake, and then names another one first.
                if (document.ToPdf() is not PdfResult.Rejected) refused.Add($"seed {seed}: {result}");
                return;
            }
            Interlocked.Increment(ref written);
            Validate(done.Bytes, $"seed {seed}");
            var names = Body(done).Descendants(W + "bookmarkStart").Select(one => Value(one, "name")!).ToHashSet();
            Assert.All(Body(done).Descendants(W + "hyperlink"), one => Assert.Contains(Value(one, "anchor")!, names));
            Assert.Equal(done.Bytes, Assert.IsType<DocxResult.Done>(document.ToDocx()).Bytes);
        });
        Assert.True(refused.IsEmpty, $"Printed, but no Word file:\n{string.Join('\n', refused.Take(20))}");
        Assert.True(written > 1400, $"Only {written} were written.");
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
        Assert.Equal(["Heading1", null, "Heading2", "UnlistedHeading3"], paragraphs.Select(one => Value(one.Descendants(W + "pStyle").SingleOrDefault())));
        Assert.Equal(["One", "Text", "Two", "Three"], paragraphs.Select(Said));
        Assert.Equal("center", Value(paragraphs[2].Descendants(W + "jc").Single()));
        Assert.Equal("9", Value(styles["UnlistedHeading3"].Descendants(W + "outlineLvl").Single())); // text, and not in the list of headings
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
            return (Value(level.Element(W + "numFmt"))!, Value(level.Element(W + "lvlText"))!, int.Parse(Value(level.Element(W + "start"))!));
        }

        Assert.Equal(("decimal", "%1.", 1), Numbered(List.Numbers));
        Assert.Equal(("decimal", "%1.", 7), Numbered(List.Numbers, 7));
        Assert.Equal(("lowerLetter", "%1)", 1), Numbered(List.Letters, 1, 26));
        Assert.Null(Numbered(List.Letters, 1, 27)); // after z) come numbers, and Word would go on with aa)
        Assert.Equal(("decimal", "§\u00A0%1", 3), Numbered(i => $"§ {i}", 3));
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
        // Word starts again in the middle of a list when lists share a definition and are only told to start again.
        var numbering = Part(done, "word/numbering.xml");
        Assert.Equal(4, numbering.Elements(W + "num").Select(one => Value(one.Element(W + "abstractNumId"))).Distinct().Count());
        Assert.Empty(numbering.Descendants(W + "lvlOverride"));
    }

    [Fact]
    public void Paragraphs_with_a_name_share_a_style()
    {
        Paragraph Named(string text, string? name) => new(text) { StyleName = name, Align = Align.Right, SpaceBefore = 10, FirstLineIndent = 5, Style = new() { Bold = true } };
        var done = Word(Document(Named("a", "Addressee"), Named("b", "addressee"), Named("c", "Addressee") with { Align = Align.Left, SpaceBefore = 0, Style = null, FirstLineIndent = 0 },
            Named("d", "Heading 1"), Named("e", " a, b;\u0001 "), Named("f", " ;"), Named("g", "Hyperlink"), new List(Named("h", "Addressee")) { Marker = List.Numbers }, new Heading(1, "i")));
        var styles = Part(done, "word/styles.xml").Elements(W + "style").ToDictionary(style => Value(style, "styleId")!);
        Assert.Equal(styles.Count, styles.Values.Select(style => Value(style.Element(W + "name"))!.ToUpperInvariant()).Distinct().Count());
        var paragraphs = Body(done).Elements(W + "p").Select(one => one.Element(W + "pPr")!).ToArray();
        Assert.Equal(["Addressee", "Addressee", "Addressee", "Text Heading 1", "a b", null, "Hyperlink 2", "Addressee", "heading 1"], paragraphs.Select(one => one.Element(W + "pStyle") is { } style ? Value(styles[Value(style)!].Element(W + "name")) : null));
        var addressee = styles["Own1"].Element(W + "pPr")!;
        Assert.Equal(("200", "100", "right"), (Value(addressee.Element(W + "spacing"), "before"), Value(addressee.Element(W + "ind"), "firstLine"), Value(addressee.Element(W + "jc"))));
        Assert.Single(paragraphs[1].Elements()); // nothing but the name
        Assert.Equal("0", Value(paragraphs[0].Element(W + "spacing"), "before")); // at the top of the page
        Assert.Equal(("0", "0", "left"), (Value(paragraphs[2].Element(W + "spacing"), "before"), Value(paragraphs[2].Element(W + "ind"), "firstLine"), Value(paragraphs[2].Element(W + "jc"))));
        Assert.Null(paragraphs[7].Element(W + "ind")); // the numbering says where it starts
        var paper = Document(Named("a", "Addressee")).Print().Bytes;
        Assert.Equal(Document(Named("a", null)).Print().Bytes, paper);
        // More names than anybody needs.
        done = Word(Document([.. Enumerable.Range(0, 1010).Select(i => Named("x", $"n{i}"))]));
        Assert.Equal(1000, Part(done, "word/styles.xml").Elements(W + "style").Count(style => Value(style, "styleId")!.StartsWith("Own", StringComparison.Ordinal)));
        foreach (var most in new[] { 98, 99, 100 }) Validate(Word(Document(new Paragraph("a") { StyleName = new string('a', most) + "\U0001F600 b" })).Bytes, "a long name");
    }

    [Fact]
    public void Cells_end_where_Word_ends_them()
    {
        var line = new Line(1, Colour.Black);
        XElement Cell(Block content) => Body(Word(Document(new Frame(content) { Border = line }))).Element(W + "tbl")!.Element(W + "tr")!.Element(W + "tc")!;
        string?[] Lines(Block content) => [.. Cell(content).Elements(W + "p").Select(one => Value(one.Element(W + "pPr")!.Element(W + "spacing"), "line"))];
        // Word leaves out an empty paragraph between a table and the end of a cell, with its height and its lines.
        Assert.Equal(["1"], Lines(new Row("a", "b")));
        Assert.Equal(["1", "1"], Lines(new Column(new Row("a", "b"), new Rule(line))));
        Assert.Equal(["399", "1"], Lines(new Column(new Row("a", "b"), new Spacer(20))));
        Assert.Equal(["1", "1"], Lines(new Column(new Row("a", "b"), new Spacer(4), new Rule(line))));
        Assert.Equal(["1", "400"], Lines(new Column(new Row("a", "b"), new Rule(line), new Spacer(20))));
        // What came before a table is nothing to its cells.
        var cells = Body(Word(Document(new Column(new Row("a", "b"), new Rule(line), new Row(new Spacer(20), new Spacer(30)))))).Elements(W + "tbl").Last().Descendants(W + "spacing");
        Assert.Equal(["400", "600"], cells.Select(one => Value(one, "line")));
        Assert.Single(Cell(new Column(new Row("a", "b"), new Paragraph("c"))).Elements(W + "p"));

        // Word adds the room at the edges and the line to the height it is told.
        string? High(Frame frame) => Value(Body(Word(Document(frame))).Descendants(W + "trHeight").SingleOrDefault());
        Assert.Equal("580", High(new Frame(new Row("a")) { MinHeight = 80, Padding = new(0, 40, 0, 10), Border = line }));
        Assert.Null(High(new Frame(new Row("a")) { MinHeight = 40, Padding = 20 }));

        // Cards in a row that end together.
        var row = new Row(new Frame("a\na\na") { Border = line, Padding = 10 }, new Frame("b") { Border = line, Padding = 10 });
        Assert.Empty(Body(Word(Document(row))).Descendants(W + "trHeight"));
        var heights = Body(Word(Document(row with { Align = VerticalAlign.Stretch }))).Descendants(W + "trHeight").Select(one => int.Parse(Value(one)!)).ToArray();
        Assert.Equal((2, heights[0]), (heights.Length, heights[1]));
        Assert.InRange(heights[0], 500, 1200);
        var table = new Table(100, 100) { Rows = [new("a\na\na", new Cell(new Frame("b") { Border = line }) { Vertical = VerticalAlign.Stretch })] };
        Assert.InRange(int.Parse(Value(Body(Word(Document(table))).Descendants(W + "trHeight").Single())!), 500, 1000);
    }

    [Fact]
    public void Room_above_and_below_joined_cells_is_the_same_as_on_paper()
    {
        static Cell Low(string text, double bottom, int rows = 1) => new(text) { Rows = rows, Padding = new(0, 0, 0, bottom) };
        (string?[] Margins, string? After) Table(double joined, double first, double second)
        {
            var body = Body(Word(Document(new Table(100, 100) { Padding = 1, Rows = [new(Low("A", joined, 2), Low("B", first)), new(Low("C", second))] })));
            return ([.. body.Descendants(W + "tcMar").Select(one => Value(one.Element(W + "bottom"), "w"))], Value(body.Descendants(W + "tc").First().Descendants(W + "spacing").SingleOrDefault(), "after"));
        }
        // The largest in a row counts for all of it. The joined cell never says more than its last row does, because its background would end below the table.
        var (margins, after) = Table(20, 2, 20);
        Assert.Equal(["40", "40", "400", "400"], margins);
        Assert.Null(after);
        (margins, after) = Table(60, 20, 2);
        Assert.Equal(["40", "400", "40", "40"], margins);
        Assert.Equal("1160", after);

        var empty = Body(Word(Document(new Table(100, 100) { Padding = 0, Rows = [new("a", new Cell(null) { Padding = new(0, 30, 0, 30) })] })));
        Assert.Equal("1200", Value(empty.Descendants(W + "tc").Last().Descendants(W + "spacing").Single(), "line"));
        var all = Body(Word(Document(new Table(100, 100) { Rows = [new(new Cell("a") { Rows = 2 }, new Cell("b") { Rows = 2 }), new()] })));
        Assert.All(all.Descendants(W + "tr").Last().Descendants(W + "spacing"), one => Assert.Equal("1", Value(one, "line")));
    }

    [Fact]
    public void A_long_text_in_a_header_is_cut_as_on_paper()
    {
        const string Long = "one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty twenty-one twenty-two";
        (string Said, int Changes) Header(params Inline[] content)
        {
            var done = Word(Document("a") with { Page = new() { Header = new Paragraph(content) { MaxLines = 1 } } });
            return (Said(Part(done, "word/header1.xml")), done.Changes.Count(one => one.Kind == DocxChangeKind.MaxLines));
        }
        var (said, changes) = Header(Long);
        Assert.StartsWith("one two three four five six seven eight nine ten eleven", said);
        Assert.EndsWith("…", said);
        Assert.Equal(0, changes);
        var paper = Assert.Single((Document(new Paragraph(Long) { MaxLines = 1 })).Read().Lines(1));
        Assert.InRange(said.Length, paper.Length - 1, paper.Length + 6); // letters instead of whole words
        Assert.Equal(("short", 0), Header("short"));
        Assert.StartsWith("Page 88 of one", Header("Page ", new PageNumber(), " of ", new Text(Long, TextStyle.Strong)).Said.Replace("Page 1 ", "Page 88 "));
        Assert.Equal(1, Header(new Link("https://example.com", Long)).Changes); // nothing in it can be left out
        Assert.EndsWith("…", Header(string.Concat(Enumerable.Repeat("W\U0001D400", 200))).Said);
        for (var i = 0; i < 12; i++) Assert.DoesNotContain(" …", Header([new string('i', i), .. Enumerable.Repeat(new Text("word  "), 60)]).Said, StringComparison.Ordinal);
    }

    [Fact]
    public void Padding_of_rows_and_cells_is_said_where_it_differs()
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var table = new Table(100, 100) { Padding = 4, Header = [new("H", "I") { Padding = new(4, 8) }], Rows = [new("a", new Cell("b") { Padding = 0, Rows = 2 }), new("c")] };
        var cells = Part(Word(Document(table)), "word/document.xml").Descendants(w + "tc").Select(cell => string.Join(' ', cell.Descendants(w + "tcMar").Elements().Select(side => $"{side.Name.LocalName}={side.Attribute(w + "w")!.Value}")));
        // Word gives all cells of a row the largest room above and below, so they say the smallest there, and what is more stands in the cell.
        const string Tall = "top=160 bottom=160", High = "top=0", Joined = "top=0 left=0 bottom=0 right=0", Low = "bottom=0", Goes = "left=0 bottom=0 right=0";
        Assert.Equal([Tall, Tall, High, Joined, Low, Goes], cells);
        var spacing = Part(Word(Document(table)), "word/document.xml").Descendants(w + "tc").ElementAt(2).Descendants(w + "spacing").Single();
        Assert.Equal(("80", null), (spacing.Attribute(w + "before")?.Value, spacing.Attribute(w + "after")?.Value));
    }

    [Fact]
    public void The_last_part_of_a_row_reaches_the_edge()
    {
        string?[] Sides(params RowItem[] items) => [.. Body(Word(Document(new Row(items)))).Descendants(W + "tc").Select(one => Value(one.Descendants(W + "jc").SingleOrDefault()))];
        Assert.Equal([null, "right"], Sides("a", new(new Paragraph("Page 1"), Width.Auto)));
        Assert.Equal([null, null], Sides("a", new(new Paragraph("Page 1"), Width.Share())));
        Assert.Equal([null, "center"], Sides("a", new(new Paragraph("Page 1") { Align = Align.Centre }, Width.Auto)));
        Assert.Equal([null, null], Sides("a", new(new Paragraph(string.Join(' ', Enumerable.Repeat("long", 100))), Width.Auto))); // more than one line
        Assert.Equal([null, null], Sides("a", new(new Paragraph("a longer line\nshort"), Width.Auto)));
        Assert.Equal([null, null], Sides("a", new(new Paragraph("OK"), Width.Auto.AtLeast(200))));
        Assert.Equal([null, null], Sides(new("a", Width.Auto), new(new Paragraph("OK"), Width.Auto))); // both are wider than their text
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
        Assert.Equal((DocumentRejection.WrongLink, "Body[1].Blocks[1]"), (nowhere.Reason, nowhere.Where));
        Assert.Equal(DocumentRejection.WrongLink, Refuse(Document(new Paragraph("a") { Id = "x" }, new Paragraph("b") { Id = "x" })));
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
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(new Image(null!))));
        Assert.Equal(DocumentRejection.WrongTable, Refuse(Document(new Table(50) { Rows = [null!] })));
        Assert.Equal(DocumentRejection.MissingFont, Refuse(new() { Font = null!, Body = ["a"] }));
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
        foreach (var block in new[] { twice, table, row, new Paragraph(link) }) Assert.Equal(DocumentRejection.TooMuchWork, Refuse(Document(block), new() { MaxPages = 100 }));
        for (var i = 0; i < 1000; i++) deep = new Column(deep);
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(deep)));
        Assert.Equal(DocumentRejection.TooLarge, Refuse(Document(new Table(Enumerable.Repeat(new TableColumn(5), 64).ToArray()) { Rows = [new(Enumerable.Repeat((Cell)"a", 64).ToArray())] })));
        Assert.Equal(DocumentRejection.TooMuchForQrCode, Refuse(Document(new QrCode(new string('ą', 1500)))));
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(new Paragraph(new PageNumber()))));
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(new Column(new PageBreak()))));
        Assert.Equal(DocumentRejection.TooLarge, Refuse(Document("a") with { Page = new() { Margins = 1000 } }));
        foreach (var wrong in new[] { double.NaN, double.PositiveInfinity, -1, 1e9 })
        {
            Block[] blocks =
            [
                new Paragraph("a") { SpaceBefore = wrong }, new Paragraph("a") { Style = new() { Size = wrong } }, new Paragraph("a") { Style = new() { LineHeight = wrong } }, new Paragraph("a") { FirstLineIndent = wrong }, new Column("a") { Gap = wrong },
                new Row("a", "b") { Gap = wrong }, new Frame("a") { Padding = wrong }, new Frame("a") { Width = wrong }, new Frame("a") { CornerRadius = wrong }, new Frame("a") { Border = new(wrong, Colour.Black) }, new List("a") { Indent = wrong },
                new Rule(new(wrong, Colour.Black)), new Spacer(wrong), new QrCode("a") { Size = wrong }, new Table(wrong) { Rows = [new("a")] }, new Table(100) { Rows = [new("a")], RowLine = new(wrong, Colour.Black) },
            ];
            foreach (var block in blocks) Assert.True(Document(block).ToDocx() is DocxResult.Rejected { Reason: DocumentRejection.WrongNumber or DocumentRejection.TooLarge, Where: not null }, $"{wrong}: {block}");
        }
        static string? Where(Document document) => Assert.IsType<DocxResult.Rejected>(document.ToDocx()).Where;
        var bad = new Paragraph("a") { SpaceBefore = -1 };
        Assert.Equal("Body[1].Blocks[2].Rows[1].Cells[1].Content.Items[1]", Where(Document("a", new Column("b", "c", new Table(Width.Auto, Width.Share()) { Rows = [new("a", "b"), new(new Cell("c"), new Cell(new Frame(new List("x", bad))))] }))));
        Assert.Equal("Page.Footer.Blocks[0]", Where(Document("a") with { Page = new() { Footer = new Column(bad) } }));
        Assert.Equal("Body[1].Page.Header", Where(Document("a", new PageBreak(new() { Header = bad }))));
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => Document("a").ToDocx(ct: source.Token));
        Assert.True(clock.Elapsed < Patience(60), clock.Elapsed.ToString()); // Under a second on a free machine.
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

    private static (string? Kind, string? Leader, int Place)[] Tabs(XElement element) =>
        [.. element.Descendants(W + "tab").Where(one => one.Parent!.Name == W + "tabs").Select(one => (Value(one), Value(one, "leader"), int.Parse(Value(one, "pos")!)))];

    [Fact]
    public void What_fills_a_line_is_a_tab_stop()
    {
        var done = Word(Document(new Paragraph("a", new Leader(), "b"), new Paragraph("Date ", new Leader('_'), " Name ", new Leader(' ')), new Column(new Paragraph(new Leader('*')), new Paragraph("a", new Leader(), "\nb", new Leader('-'), "c", new Leader('-'), "d"))) with { Page = new() { Width = 240, Height = 300, Margins = 20 } });
        var paragraphs = Body(done).Elements(W + "p").ToArray();
        Assert.Equal([("right", "dot", 4000)], Tabs(paragraphs[0]));
        Assert.Equal("a\tb", Said(paragraphs[0]));
        var two = Tabs(paragraphs[1]);
        Assert.Equal([("left", "underscore"), ("right", "none")], two.Select(one => (one.Kind, one.Leader)));
        Assert.InRange(two[0].Place, 1900, 2400);
        Assert.Equal([("right", "middleDot", 4000)], Tabs(paragraphs[2]));
        Assert.Equal([("right", "dot", 4000)], Tabs(paragraphs[3]));
        Assert.Equal([(DocxChangeKind.Leader, "Body[2].Blocks[0]"), (DocxChangeKind.Leader, "Body[2].Blocks[1]")], done.Changes.Select(one => (one.Kind, one.Where)));
    }

    [Fact]
    public void A_list_of_contents_is_a_field_with_the_lines_in_it()
    {
        var document = Document(new Contents { Levels = 2, Styles = [TextStyle.Strong, new() { Size = 8 }], Indent = 10, Gap = 4 }, new Paragraph("See page ", new PageOf("here"), "."), new PageBreak(), new Heading(1, "One"), new PageBreak(), new Heading(2, "Two") { Id = "here" }, new Heading(3, "Three"),
            new Heading(1, "Not here") { Bookmark = false }, new FirstThatFits(new Heading(1, "Nor here")), new Table(100) { Header = [new(new Heading(2, "In a table"))] });
        var done = Word(document);
        Assert.Empty(done.Changes);
        var paragraphs = Body(done).Elements(W + "p").ToArray();
        Assert.Equal(["One\t2", "Two\t3", "In a table\t3", "", "See page 3."], paragraphs.Take(5).Select(Said));
        Assert.Equal(["Toc1", "Toc2", "Toc2", null], paragraphs.Take(4).Select(one => Value(one.Descendants(W + "pStyle").SingleOrDefault())));
        var fields = Body(done).Descendants(W + "instrText").Select(one => one.Value.Trim()).ToArray();
        Assert.Equal("TOC \\o \"1-2\" \\h \\z \\u", fields[0]);
        Assert.Equal("PAGEREF here", fields[^1]);
        Assert.Equal(fields.Length * 3, Body(done).Descendants(W + "fldChar").Count());
        var names = Body(done).Descendants(W + "bookmarkStart").Select(one => Value(one, "name")).ToArray();
        Assert.Equal(["_Toc000000001", "here", "_Toc000000002", "_Toc000000003", "_Toc000000005"], names);
        Assert.Equal(["_Toc000000001", "_Toc000000002", "_Toc000000005"], Body(done).Descendants(W + "hyperlink").Select(one => Value(one, "anchor")));
        var style = Part(done, "word/styles.xml").Elements(W + "style").Single(one => Value(one, "styleId") == "Toc2");
        Assert.Equal(("toc 2", "200", "80"), (Value(style.Element(W + "name")), Value(style.Descendants(W + "ind").Single(), "left"), Value(style.Descendants(W + "spacing").Single(), "after")));
        Assert.Equal([("right", "dot")], Tabs(style).Select(one => (one.Kind, one.Leader)));
        Assert.Empty(Part(done, "word/settings.xml").Elements(W + "updateFields"));
        // A list with no headings is nothing, and one in a document that cannot be printed leaves the counting to Word.
        Assert.Equal("a", Said(Body(Word(Document(new Contents(), "a")))));
        done = Word(Document(new Table(300, 300) { Rows = [new("a", "b")] }, new Paragraph(new PageOf("c")), new Heading(1, "c") { Id = "c" }) with { Page = PageSetup.A5 });
        Assert.Equal("ab1c", Said(Body(done)));
        Assert.Single(Part(done, "word/settings.xml").Elements(W + "updateFields"));
        Assert.Equal(DocumentRejection.WrongLink, Refuse(Document(new Paragraph(new PageOf("nowhere")))));
        Assert.Equal(DocumentRejection.WrongLink, Refuse(Document(new Paragraph(new PageOf("")))));
    }

    [Fact]
    public void The_variant_is_the_one_that_fits()
    {
        static string Chosen(Block block) => Said(Body(Word(Document(block) with { Page = new() { Width = 140, Height = 300, Margins = 20 } })));
        var wide = new Paragraph("Wwwwwwwwwwwwwwwwwwwwwwww");
        Assert.Equal("b", Chosen(new FirstThatFits(wide, "b", "c")));
        Assert.Equal("b", Chosen(new FirstThatFits(new Table(200) { Rows = [new("a")] }, "b")));
        Assert.Equal(Said(new XElement("a", new XElement(W + "t", "Wwwwwwwwwwwwwwwwwwwwwwww"))), Chosen(new FirstThatFits(wide, wide)));
        Assert.Equal("b", Chosen(new FirstThatFits("a\na\na", "b") { MaxHeight = 20 }));
        Assert.Equal("a\na", Chosen(new Column(new FirstThatFits("a\na", "b") { MaxHeight = 40 })));
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(new FirstThatFits())));
        Assert.Equal("Body[0].Variants[1]", Assert.IsType<DocxResult.Rejected>(Document(new FirstThatFits(new Table(2000) { Rows = [new("a")] }, new Paragraph("a") { SpaceBefore = -1 })).ToDocx()).Where);
    }

    [Fact]
    public void Text_may_be_whole_foreign_or_divided()
    {
        var hyphenation = Hyphenations.Polish;
        var done = Word(Document(new Paragraph("aa ", new Text("1\u00AD-2 3\t4", new() { Unbroken = true }), new Text("five", new() { Language = "en-GB" })), new Paragraph("b") { Style = new() { Hyphenation = hyphenation } }) with { Language = "pl" });
        var runs = Body(done).Descendants(W + "r").ToArray();
        Assert.Equal("aa 12\u00A03\u00A04five", Said(runs[0].Parent!));
        Assert.Single(runs[1].Descendants(W + "noBreakHyphen"));
        Assert.Empty(runs[1].Descendants(W + "softHyphen"));
        Assert.Single(runs[1].Descendants(W + "noProof"));
        Assert.Equal("en-GB", Value(runs[2].Descendants(W + "lang").Single()));
        // Only the second paragraph has its words divided: the style says no, and it says yes.
        Assert.Single(Part(done, "word/settings.xml").Elements(W + "autoHyphenation"));
        Assert.Null(Value(Part(done, "word/styles.xml").Descendants(W + "suppressAutoHyphens").Single()));
        Assert.Equal("0", Value(Body(done).Descendants(W + "suppressAutoHyphens").Single()));
        Assert.Empty(done.Changes);
        var all = Document("a", new Paragraph("b") { Style = new() { Hyphenation = Hyphenation.Load("a1b") } }) with { Style = new() { Hyphenation = hyphenation } };
        Assert.Empty(Body(Word(all)).Descendants(W + "suppressAutoHyphens"));
        Assert.Empty(Part(Word(Document("a")), "word/settings.xml").Elements(W + "autoHyphenation"));
        Assert.Equal(DocxChangeKind.Hyphenation, Assert.Single(Word(Document(new Paragraph("a", new Text("b", new() { Hyphenation = hyphenation })))).Changes).Kind);
        Assert.Equal(DocxChangeKind.Language, Assert.Single(Word(Document(new Paragraph(new Text("b", new() { Language = "po polsku" })))).Changes).Kind);
    }

    [Fact]
    public void Columns_have_looks_names_and_numbers_in_line()
    {
        var done = Word(Document(new Table(new TableColumn(100) { NamesRows = true, Style = TextStyle.Strong }, new TableColumn(100) { LineUpAt = ',' }, new TableColumn(100, Align.Right) { LineUpAt = '/' })
        {
            Padding = 0, Header = [new("H", "1,5", "I")], Rows = [new("a", "12,75 kg", "1/2"), new(new Cell("b") { Style = new() { Bold = false } }, "3", new("4") { Align = Align.Centre })],
        }));
        Assert.Equal(("1", "1"), (Value(Body(done).Descendants(W + "tblLook").Single(), "firstColumn"), Value(Body(done).Descendants(W + "tblLook").Single(), "firstRow")));
        var cells = Body(done).Descendants(W + "tc").ToArray();
        Assert.Empty(Tabs(cells[1]));
        var tab = Assert.Single(Tabs(cells[4]));
        Assert.Equal(tab, Assert.Single(Tabs(cells[7])));
        Assert.Equal("decimal", tab.Kind);
        Assert.InRange(tab.Place, 1200, 1500);
        Assert.Equal(["right", "center"], [Value(cells[5].Descendants(W + "jc").Single()), Value(cells[8].Descendants(W + "jc").Single())]);
        var styles = Part(done, "word/styles.xml").Elements(W + "style").ToDictionary(one => Value(one, "styleId")!);
        Assert.Equal([true, false, false], new[] { cells[3], cells[4], cells[6] }.Select(cell => styles[Value(cell.Descendants(W + "pStyle").Single())!].Descendants(W + "b").Any()));
        var change = Assert.Single(done.Changes);
        Assert.Equal((DocxChangeKind.LineUp, "Body[0].Rows[0].Cells[2]"), (change.Kind, change.Where));
    }

    [Fact]
    public void The_footer_of_a_table_is_its_last_rows()
    {
        var line = new Line(1, Colour.Black);
        var table = new Table(100, 100) { Rows = [new("a", "1"), new("b", "2")], FooterLine = line, FooterBackground = Colour.Hex("#112233"), Footer = part => [new(part.IsLast ? "all" : "so far", $"{part.End}")] };
        var done = Word(Document(table));
        var rows = Body(done).Descendants(W + "tr").ToArray();
        Assert.Equal(["a1", "b2", "all2"], rows.Select(Said));
        Assert.Equal(["112233", "112233"], rows[2].Descendants(W + "shd").Select(one => Value(one, "fill")));
        Assert.Equal("TableFooter", Value(rows[2].Descendants(W + "pStyle").First()));
        Assert.Equal(["8", "8"], rows[1].Descendants(W + "bottom").Select(one => Value(one, "sz")));
        Assert.Equal(DocxChangeKind.TableFooter, Assert.Single(done.Changes).Kind);
        Assert.Empty(Word(Document(table with { Footer = part => part.IsLast ? [new("all", "")] : [] })).Changes);
        Assert.Equal("a1b2", Said(Body(Word(Document(table with { Footer = _ => null! })))));
        Assert.Equal("all0", Said(Body(Word(Document(table with { Rows = [] })))));
        Assert.Equal(DocumentRejection.WrongTable, Refuse(Document(table with { Footer = _ => [null!] })));
        Assert.Equal(DocumentRejection.WrongTable, Refuse(Document(table with { Footer = _ => [new("a")] })));
        var lined = new Table(50, new TableColumn(100) { LineUpAt = ',' }) { Rows = [new("a", "1,25"), new("b", "10,5")], Footer = _ => [new("c", "11,75"), new("d", "1,23456")] };
        var tabs = Body(Word(Document(lined))).Descendants(W + "tr").Select(row => Tabs(row).Single().Place).ToArray();
        Assert.Single(tabs.Distinct()); // also the last one, which has more behind the comma than the rows
    }

    [Fact]
    public void A_block_that_wants_lines_keeps_the_end_of_what_is_above()
    {
        var done = Word(Document("a", "b", new Column(new Paragraph("c") { LinesBefore = 2 }), new Paragraph("d d d d") { MaxLines = 1 }, new Paragraph("e\ne") { MaxLines = 1 }, new Paragraph("f") { LinesBefore = 3 }));
        Assert.Equal([0, 1, 0, 0, 1, 0], Body(done).Elements(W + "p").Select(one => one.Descendants(W + "keepNext").Count()));
        Assert.Equal([(DocxChangeKind.MaxLines, "Body[4]"), (DocxChangeKind.LinesTogether, "Body[5]")], done.Changes.Select(one => (one.Kind, one.Where)));
        Assert.Equal(DocumentRejection.WrongNumber, Refuse(Document(new Paragraph("a") { MaxLines = 0 })));
        Assert.Equal(DocumentRejection.WrongNumber, Refuse(Document(new Paragraph("a") { LinesBefore = -1 })));
    }

    [Fact]
    public void Pictures_say_what_they_show_or_that_they_show_nothing()
    {
        var picture = Picture.FromPixels(1, 1, new byte[4]);
        var done = Word(Document(new Image(picture) { Description = "a dot" }, new Image(picture) { Description = "" }, new Image(picture), new QrCode("x"), new QrCode("x") { Description = "the way in" }));
        var about = Body(done).Descendants().Where(one => one.Name.LocalName == "docPr").ToArray();
        Assert.Equal(["a dot", null, null, "x", "the way in"], about.Select(one => one.Attribute("descr")?.Value));
        Assert.Equal([0, 1, 0, 0, 0], about.Select(one => one.Descendants().Count(inside => inside.Name.LocalName == "decorative" && inside.Attribute("val")!.Value == "1")));
    }

    [Fact]
    public void A_font_with_PostScript_outlines_goes_by_its_name_too()
    {
        var font = OutlineTests.Capitals(numbered: false);
        var done = Word(Document("LOT VIA") with { Font = new(font), Headings = [] });
        Assert.Equal(font.Family ?? font.Name, Value(Part(done, "word/fontTable.xml").Elements().Single(), "name"));
        Assert.Equal("LOT VIA", Said(Body(done)));
        Assert.Empty(done.Changes);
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
