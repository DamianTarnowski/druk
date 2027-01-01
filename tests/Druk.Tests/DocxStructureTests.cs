using System.IO.Compression;
using System.Xml.Linq;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Numbers of headings, titles of sections, notes, groups of rows and columns in Word files.</summary>
public class DocxStructureTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static XElement? Part(DocxResult.Done done, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(done.Bytes));
        using var stream = zip.GetEntry($"word/{name}.xml")?.Open();
        return stream is null ? null : XDocument.Load(stream, LoadOptions.PreserveWhitespace).Root!;
    }

    private static string? Value(XElement? element, string name = "val") => element?.Attribute(W + name)?.Value;

    private static string Said(XElement element) => string.Concat(element.Descendants(W + "t").Select(one => one.Value));

    /// <summary>Counts as Word does, by what the file says about its lists and styles, and gives each numbered paragraph with its number.</summary>
    /// <param name="done">The file.</param>
    /// <param name="headings">Whether only headings with a number are wanted, be it counted or written.</param>
    private static List<string> Counted(DocxResult.Done done, bool headings = false)
    {
        var (numbering, styles) = (Part(done, "numbering"), Part(done, "styles")!);
        var counts = new Dictionary<string, int[]>();
        var found = new List<string>();
        foreach (var paragraph in Part(done, "document")!.Descendants(W + "p"))
        {
            var settings = paragraph.Element(W + "pPr");
            var own = settings?.Element(W + "numPr") ?? styles.Elements(W + "style").FirstOrDefault(style => Value(style, "styleId") == Value(settings?.Element(W + "pStyle")))?.Descendants(W + "numPr").FirstOrDefault();
            var number = "";
            if (own is not null && Value(own.Element(W + "numId")) is { } list and not "0")
            {
                var level = int.Parse(Value(own.Element(W + "ilvl"))!);
                var shape = Value(numbering!.Elements(W + "num").Single(one => Value(one, "numId") == list).Element(W + "abstractNumId"));
                var levels = numbering.Elements(W + "abstractNum").Single(one => Value(one, "abstractNumId") == shape).Elements(W + "lvl").ToArray();
                if (!counts.TryGetValue(list, out var here)) counts[list] = here = new int[9];
                here[level]++;
                for (var i = level + 1; i < 9; i++) if (Value(levels[i].Element(W + "lvlRestart")) != "0") here[i] = 0;
                number = Value(levels[level].Element(W + "lvlText"))!.Replace('\u00A0', ' ');
                var digits = levels[level].Element(W + "isLgl") is not null;
                for (var i = 0; i < 9; i++) number = number.Replace($"%{i + 1}", Written(digits ? "decimal" : Value(levels[i].Element(W + "numFmt"))!, here[i]));
                number += Value(levels[level].Element(W + "suff")) == "space" ? " " : "\t";
            }
            if (headings)
            {
                if (Value(settings?.Element(W + "pStyle")) is not { } name || !name.StartsWith("Heading", StringComparison.Ordinal) && !name.StartsWith("TOCHeading", StringComparison.Ordinal)) continue;
                if (!number.EndsWith(' ')) number = ""; // that of an item of a list
                if (number.Length == 0 && paragraph.Descendants(W + "r").Count(run => Said(run) == "\u00A0" && run.Descendants(W + "spacing").Any()) == 0) continue;
            }
            found.Add(number + Said(paragraph).Replace('\u00A0', ' '));
        }
        return found;

        static string Written(string format, int number) => format switch
        {
            "decimal" => $"{number}", "upperLetter" => $"{(char)('A' + number - 1)}", "lowerLetter" => $"{(char)('a' + number - 1)}",
            "upperRoman" => new[] { "", "I", "II", "III", "IV", "V" }[number], "lowerRoman" => new[] { "", "i", "ii", "iii", "iv", "v" }[number], _ => "",
        };
    }

    private static readonly Block[] Chapters =
    [
        new Heading(1, "Subject") { Id = "one" }, new Heading(2, "Goods"), new Heading(2, "Services") { Id = "services" }, new Heading(3, "Repairs"), new Heading(1, "Foreword") { Numbered = false },
        new Heading(1, "Price"), new Heading(2, "Payment"), new Heading(2, "Hidden") { Bookmark = false }, new Heading(2, "Interest"),
    ];

    [Theory]
    [InlineData("1. Subject|1.1 Goods|1.2 Services|1.2.1 Repairs|Foreword|2. Price|2.1 Payment|2.2 Hidden|2.3 Interest", "{1}.", "{1}.{2}", "{1}.{2}.{3}")]
    [InlineData("§ I Subject|A) Goods|B) Services|(I-B-a) Repairs|Foreword|§ II Price|A) Payment|B) Hidden|C) Interest", "§ {1:I}", "{2:A})", "({1:I}-{2:A}-{3:a})")]
    [InlineData("I. Subject|1.1 Goods|1.2 Services|Repairs|Foreword|II. Price|2.1 Payment|2.2 Hidden|2.3 Interest", "{1:I}.", "{1}.{2}")]
    [InlineData("Part Subject|1 Goods|2 Services|Repairs|Foreword|Part Price|3 Payment|4 Hidden|5 Interest", "Part", "={2}")]
    public void Word_counts_headings_itself_and_comes_to_the_same(string expected, params string[] formats)
    {
        var document = Document(Chapters) with { HeadingNumbers = [.. formats.Select(format => format[0] == '=' ? new HeadingNumber(format[1..]) { Restarts = false } : new(format))] };
        var done = DocxTests.Word(document);
        Assert.Equal(expected.Split('|'), Counted(done));
        Assert.Empty(done.Changes);
        Assert.Equal(expected.Split('|'), document.Read().Lines(1).Select(line => line.Replace('\u00A0', ' ')));
    }

    [Fact]
    public void Numbers_that_Word_does_not_have_are_text()
    {
        void Text(HeadingNumber[] formats, params Block[] body)
        {
            var document = Document(body) with { HeadingNumbers = formats };
            var done = DocxTests.Word(document);
            Assert.Equal(DocxChangeKind.Numbering, Assert.Single(done.Changes).Kind);
            Assert.Null(Part(done, "styles")!.Descendants(W + "numPr").FirstOrDefault());
            var printed = document.Read();
            Assert.Equal(Close(Enumerable.Range(1, printed.Pages.Count).SelectMany(printed.Lines)), Close(Counted(done)));

            static string Close(IEnumerable<string> lines) => string.Concat(string.Concat(lines).Where(letter => !char.IsWhiteSpace(letter)));
        }
        Text(["{1}%"], Chapters);
        Text(["{1:I}", "{1:A}{2:A}"], Chapters); // two ways to write one level, and neither with digits
        Text(["{1}.", "{1}.{2}"], new Heading(2, "Too early"), new Heading(1, "First")); // 0.1
        Text(["{1:A}"], [.. Enumerable.Range(0, 28).Select(i => new Heading(1, $"h{i}"))]); // AB, which Word writes BB
        Text(["{1}."], new List(new Heading(1, "Item")) { Marker = List.Numbers });
        Assert.Equal(DocumentRejection.WrongNumber, Assert.IsType<DocxResult.Rejected>((Document(Chapters) with { HeadingNumbers = ["{2}"] }).ToDocx()).Reason);
    }

    [Fact]
    public void Random_headings_have_the_numbers_of_the_PDF()
    {
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        int written = 0, counted = 0;
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var kinds = Enumerable.Range(0, 6).Select(_ => random.Next(3) == 0 ? ":I" : random.Next(4) == 0 ? ":a" : "").ToArray();
            var formats = Enumerable.Range(1, random.Next(1, 7)).Select(level => random.Next(9) == 0 ? new HeadingNumber("") : new(random.Next(5) switch
            {
                0 => $"{{{level}{kinds[level - 1]}}}.", 1 => string.Join('.', Enumerable.Range(1, level).Select(one => $"{{{one}}}")), 2 => string.Join('-', Enumerable.Range(1, level).Select(one => $"{{{one}{kinds[one - 1]}}}")),
                3 => $"({{{random.Next(1, level + 1)}:A}})", _ => $"§ {{{level}{kinds[level - 1]}}}",
            }) { Restarts = random.Next(4) > 0 }).ToArray();
            var document = RefusalTests.Any(seed, picture).Document;
            document = document with
            {
                HeadingNumbers = formats, Page = document.Page with { Header = new Paragraph(new RunningTitle(random.Next(1, 4))) },
                // Most documents start from the most important heading, and only then the numbers make sense.
                Body = [.. random.Next(4) == 0 ? (Block[])[] : [.. Enumerable.Range(1, 6).Select(level => new Heading(level, "h"))], .. document.Body, new Heading(random.Next(1, 4), "last")],
            };
            if (document.ToDocx() is DocxResult.Rejected { Reason: DocumentRejection.Misplaced }) continue; // columns in columns in something that is tried out
            var done = DocxTests.Word(document);
            var styles = Part(done, "styles")!;
            var found = Counted(done, headings: true);
            var wanted = new Druk.Layout.Chapters(document, new(5000, default)).All.Where(one => one.Number is not null).Select(one => one.Number!.TrimEnd()).ToArray();
            if (styles.Descendants(W + "numPr").Any()) counted++;
            written++;
            Assert.Equal(wanted, found.Zip(wanted, (line, number) => line.StartsWith(number + " ", StringComparison.Ordinal) ? number : line));
            Assert.Equal(wanted.Length, found.Count);
        }
        Assert.True(counted > 130, $"Word counts in {counted} of {written}.");
    }

    [Fact]
    public void A_table_keeps_what_is_read_out_of_it()
    {
        var file = DocxTests.Word(Document(new Table(new TableColumn(50) { NamesRows = true }, 50) { Rows = [new("a", "b")], Description = "Who has \"what\"" }));
        var about = Part(file, "document")!.Descendants(W + "tblPr").Single().Elements().Last();
        Assert.Equal(("tblDescription", "Who has \"what\""), (about.Name.LocalName, Value(about)));
    }

    [Fact]
    public void A_list_and_headings_have_numbers_of_their_own()
    {
        var done = DocxTests.Word(Document(new List("a", "b") { Marker = List.Numbers }, new Heading(1, "A"), new List("c") { Marker = List.Numbers }, new Heading(1, "B")) with { HeadingNumbers = ["{1}."] });
        Assert.Equal(["1.\ta", "2.\tb", "1. A", "1.\tc", "2. B"], Counted(done));
    }

    [Fact]
    public void A_text_speaks_of_the_number_of_a_heading()
    {
        Block[] body = [new Paragraph("See ", new NumberOf("services"), " and ", new NumberOf("one"), "."), .. Chapters];
        var done = DocxTests.Word(Document(body) with { HeadingNumbers = ["{1}.", "{1}.{2}"] });
        var first = Part(done, "document")!.Descendants(W + "p").First();
        Assert.Equal("See 1.2 and 1.", Said(first));
        Assert.Equal(["REF services \\n \\h", "REF one \\n \\h"], first.Descendants(W + "instrText").Select(one => one.Value.Trim()));
        Assert.Contains("services", Part(done, "document")!.Descendants(W + "bookmarkStart").Select(one => Value(one, "name")));
        done = DocxTests.Word(Document(body) with { HeadingNumbers = ["{1}%", "{1}.{2}"] });
        Assert.Equal("See 1.2 and 1%.", Said(Part(done, "document")!.Descendants(W + "p").First()));
        Assert.Empty(Part(done, "document")!.Descendants(W + "instrText"));
        Assert.Equal(DocumentRejection.WrongLink, Assert.IsType<DocxResult.Rejected>(Document(body).ToDocx()).Reason);
    }

    private static string[] Fields(XElement part) => [.. part.Descendants(W + "instrText").Select(one => one.Value.Trim())];

    [Fact]
    public void A_text_speaks_of_the_points_of_a_list()
    {
        var see = new Paragraph("See ", new NumberOf("light"), ", ", new NumberOf("last"), " and ", new NumberOf("rent"), ".");
        var done = DocxTests.Word(ChapterTests.Clauses(see));
        var body = Part(done, "document")!;
        var first = body.Descendants(W + "p").First();
        Assert.Equal("See § 1 ust. 1 pkt 2 lit. b, § 2 ust. 2 and § 1.", Said(first).Replace('\u00A0', ' '));
        // Every number is one that Word finds, and the words between them are words.
        Assert.Equal(["REF _Ref000000001 \\n \\h", "REF _Ref000000002 \\n \\h", "REF _Ref000000003 \\n \\h", "REF _Ref000000004 \\n \\h", "REF _Ref000000005 \\n \\h", "REF _Ref000000006 \\n \\h", "REF rent \\n \\h"], Fields(first));
        Assert.Equal(["§ 1", "The tenant pays:", "these too:", "light", "§ 2", "Last"], Enumerable.Range(1, 6).Select(i => body.Descendants(W + "bookmarkStart").Single(one => Value(one, "name") == $"_Ref{i:D9}")).Select(one => Said(one.Parent!)).Select(line => line is "Rent" ? "§ 1" : line is "End" ? "§ 2" : line));
        Assert.Equal((DocxChangeKind.Numbering, 2), (Assert.Single(done.Changes).Kind, done.Changes[0].Count)); // pkt 2) lit. b) in Word
        // What nothing refers to has no bookmark.
        Assert.DoesNotContain(Part(DocxTests.Word(ChapterTests.Clauses("x")), "document")!.Descendants(W + "bookmarkStart"), one => Value(one, "name")!.StartsWith("_Ref", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("({0})", "%", true, "(2)|(2)")] // the marker, how the text calls it, whether Word can count it, what it says and what of that is a field
    [InlineData("{0}.", "ust. %", true, "ust. 2|2")]
    [InlineData("{0})", "pkt %)", true, "pkt 2)|2)")]
    [InlineData("§ {0}.", "§ %", true, "§ 2|§ 2")]
    [InlineData("§ {0}.", "clause %", false, "clause 2|")]
    [InlineData("x{0}y{0}", "%", false, "x2y2|")]
    [InlineData("§ {0}.", null, true, "§ 2|§ 2")]
    [InlineData("{0})", null, true, "2)|2)")]
    [InlineData("{0}. ", "ust. %", true, "ust. 2|2")]
    [InlineData("{0}:", "ust. %", false, "ust. 2|")] // Word would say 'ust. 2:'
    [InlineData("{0} –", "ust. %", false, "ust. 2|")]
    public void What_Word_finds_is_what_stood_there(string marker, string? reference, bool counts, string expected)
    {
        var list = new List("a", new Paragraph("b") { Id = "x" }) { Marker = n => marker.Replace("{0}", $"{n}", StringComparison.Ordinal), Reference = reference?.Replace("%", "{0}", StringComparison.Ordinal) };
        if (marker[0] is '(') list = list with { Reference = "({0})" };
        var first = Part(DocxTests.Word(Document(new Paragraph(new NumberOf("x")), list)), "document")!.Descendants(W + "p").First();
        var runs = first.Elements(W + "r").ToArray();
        var from = Array.FindIndex(runs, run => (string?)run.Element(W + "fldChar")?.Attribute(W + "fldCharType") == "separate");
        var to = Array.FindIndex(runs, run => (string?)run.Element(W + "fldChar")?.Attribute(W + "fldCharType") == "end");
        Assert.Equal(expected, $"{Said(first)}|{string.Concat(runs.Take(Math.Max(0, to)).Skip(from + 1).Select(run => run.Value))}".Replace('\u00A0', ' '));
        Assert.Equal(counts, from >= 0);
    }

    [Fact]
    public void Points_that_Word_does_not_count_are_spoken_of_in_words()
    {
        var point = new Paragraph("b") { Id = "x" };
        var many = Document([.. Enumerable.Repeat(new List("a") { Marker = List.Numbers }, 3000), new List("a", point) { Marker = List.Numbers }, new Paragraph("see ", new NumberOf("x"))]);
        var last = Part(DocxTests.Word(many), "document")!.Descendants(W + "p").Last(one => Said(one).Length > 0);
        Assert.Equal(("see 2", 0), (Said(last), Fields(last).Length));
        // Lists that may not be printed count as well, and bullets do not.
        many = Document([.. Enumerable.Range(0, 1200).Select(_ => new FirstThatFits(new List("a") { Marker = List.Numbers })), new List("a", point) { Marker = List.Numbers }, new Paragraph("see ", new NumberOf("x"))]);
        var plain = DocxTests.Word(many);
        Assert.Empty(Fields(Part(plain, "document")!));
        Assert.Contains(plain.Changes, change => change.Kind == DocxChangeKind.Numbering && change.Message.Contains("more lists", StringComparison.Ordinal));
        many = Document([.. Enumerable.Repeat(new List("a"), 1500), new List("a", point) { Marker = List.Numbers }, new Paragraph("see ", new NumberOf("x"))]);
        Assert.Single(Fields(Part(DocxTests.Word(many), "document")!));
        // In a header it is a field as well, and what it points to has its bookmark even when no other text does.
        var done = DocxTests.Word(Document(new List("a", point) { Marker = List.Numbers }, new Paragraph("see ", new NumberOf("x"))) with { Page = new() { Header = new Paragraph("top ", new NumberOf("x")) } });
        Assert.Single(Part(done, "document")!.Descendants(W + "bookmarkStart"), one => Value(one, "name")!.StartsWith("_Ref", StringComparison.Ordinal));
        Assert.Equal(("top 2", 1), (Said(Part(done, "header1")!), Fields(Part(done, "header1")!).Length));
        done = DocxTests.Word(Document(new List("a", point) { Marker = List.Numbers }) with { Page = new() { Footer = new Paragraph("see ", new NumberOf("x")) } });
        Assert.Equal(Part(done, "document")!.Descendants(W + "bookmarkStart").Select(one => Value(one, "name")!).Where(name => name.StartsWith("_Ref", StringComparison.Ordinal)).Select(name => $"REF {name} \\n \\h"), Fields(Part(done, "footer1")!));
        // A marker as long as a book is looked at once.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _ = Document(new List(point, "b") { Marker = _ => new string('1', 200_000) }, new Paragraph(new NumberOf("x"))).ToDocx();
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, Printing.Patience(3));
    }

    [Fact]
    public void Titles_of_sections_are_fields()
    {
        XElement Header(Document document, out DocxResult.Done done, int level = 1) => Part(done = DocxTests.Word(document with { Page = new() { Header = new Paragraph("- ", new RunningTitle(level), " -") } }), "header1")!;
        string[] Fields(XElement part) => [.. part.Descendants(W + "instrText").Select(one => one.Value.Trim())];
        var plain = Header(Document(new Heading(1, "A & B"), "a", new Heading(1, "C")), out var done);
        Assert.Equal(("- A & B -", "STYLEREF 1"), (Said(plain), Assert.Single(Fields(plain))));
        Assert.Empty(done.Changes);
        var numbered = Header(Document(new Heading(1, "A"), new Heading(1, "C")) with { HeadingNumbers = ["{1:I}."] }, out done);
        Assert.Equal("- I. A -", Said(numbered));
        Assert.Equal(["STYLEREF 1 \\n", "STYLEREF 1"], Fields(numbered));
        // Not all of them have a number; none is there; and Word finds others than Druk.
        Assert.Equal("- Subject -", Said(Header(Document(Chapters) with { HeadingNumbers = ["{1}."] }, out done)));
        Assert.Equal(DocxChangeKind.RunningTitle, Assert.Single(done.Changes).Kind);
        Assert.Equal("-  -", Said(Header(Document("a", new Heading(1, "b") { Bookmark = false }), out done)));
        Assert.Empty(done.Changes);
        Header(Document("a", new Heading(1, "b")), out done);
        Assert.Equal((DocxChangeKind.RunningTitle, "Page.Header"), Assert.Single(done.Changes) is var change ? (change.Kind, change.Where) : default);
        Assert.Equal(DocumentRejection.Misplaced, Assert.IsType<DocxResult.Rejected>(Document(new Paragraph(new RunningTitle())).ToDocx()).Reason);
        Assert.Equal(DocumentRejection.WrongNumber, Assert.IsType<DocxResult.Rejected>((Document("a") with { Page = new() { Header = new Paragraph(new RunningTitle(7)) } }).ToDocx()).Reason);
    }

    [Fact]
    public void Notes_are_notes()
    {
        var twice = new Footnote("twice");
        var star = new Footnote("star") { Mark = "*" };
        var done = DocxTests.Word(Document(new Heading(1, "Top", new Footnote("of the heading ", new Link("https://example.com", "link"))), new Paragraph("a", star, " b", twice, " c", twice, star, " d", new Footnote("last"))));
        Assert.Empty(done.Changes);
        var (body, notes) = (Part(done, "document")!, Part(done, "footnotes")!);
        Assert.Equal(["1", "2", "3", "4"], body.Descendants(W + "footnoteReference").Select(one => Value(one, "id")));
        Assert.Equal([null, "1", null, null], body.Descendants(W + "footnoteReference").Select(one => Value(one, "customMarkFollows")));
        Assert.Equal(["-1", "0", "1", "2", "3", "4"], notes.Elements().Select(one => Value(one, "id")));
        Assert.Equal(["\u00A0of the heading link", "*\u00A0star", "\u00A0twice", "\u00A0last"], notes.Elements().Skip(2).Select(Said));
        Assert.Equal([1, 0, 1, 1], notes.Elements().Skip(2).Select(one => one.Descendants(W + "footnoteRef").Count()));
        Assert.Equal("a* b c2* d", Said(body.Descendants(W + "p").ElementAt(1))); // Word writes the numbers itself, except where one is said again
        Assert.Equal("NOTEREF _Note3 \\f \\h", body.Descendants(W + "instrText").Single().Value.Trim());
        Assert.Equal(["_Note2", "_Note3"], body.Descendants(W + "bookmarkStart").Select(one => Value(one, "name")));
        Assert.Equal("16", Value(Part(done, "styles")!.Elements(W + "style").Single(one => Value(one, "styleId") == "FootnoteText").Descendants(W + "sz").Single()));
        Assert.Equal(2, Part(done, "settings")!.Element(W + "footnotePr")!.Elements().Count());
        Assert.Null(Part(DocxTests.Word(Document("a")), "footnotes"));
    }

    [Fact]
    public void A_number_that_Word_would_not_come_to_is_written()
    {
        var small = new FirstThatFits(new Column(new Spacer(500), new Paragraph("a", new Footnote("never"))), "b") { MaxHeight = 100 };
        var done = DocxTests.Word(Document(new Paragraph("x", new Footnote("one")), small, new Paragraph("y", new Footnote("three"))));
        Assert.Equal(DocxChangeKind.Numbering, Assert.Single(done.Changes).Kind);
        Assert.Equal(["x", "b", "y3"], Part(done, "document")!.Descendants(W + "p").Select(Said));
    }

    [Fact]
    public void Notes_that_cannot_be_are_refused()
    {
        DocumentRejection Refuse(Document document) => Assert.IsType<DocxResult.Rejected>(document.ToDocx()).Reason;
        var note = new Footnote("n");
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(new Paragraph(new Footnote("a", new Footnote("b"))))));
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(new Paragraph(note)) with { Page = new() { Footer = new Paragraph(note) } }));
        Assert.Equal(DocumentRejection.Misplaced, Refuse(Document(new Table(100) { Rows = [new("a")], Footer = _ => [new(new Paragraph(new Footnote("b")))] })));
    }

    [Fact]
    public void The_heading_of_a_group_stays_with_its_rows()
    {
        var table = new Table(100) { Rows = [new("g") { GroupLevel = 1 }, new("a"), new("b"), new("h") { GroupLevel = 1 }, new("c")] };
        var done = DocxTests.Word(Document(table));
        Assert.Equal([1, 0, 0, 1, 0], Part(done, "document")!.Descendants(W + "tr").Select(row => row.Descendants(W + "keepNext").Count()));
        Assert.Equal(DocxChangeKind.GroupHeading, Assert.Single(done.Changes).Kind);
        // The style of headings would take the last row to the page of what comes after the table.
        Assert.Equal("0", Value(Part(DocxTests.Word(Document(new Table(100) { Rows = [new(new Heading(1, "h"))] }, "a")), "document")!.Descendants(W + "keepNext").Single()));
        foreach (var wrong in new[] { table with { Rows = [new("a") { GroupLevel = -1 }] }, new Table(20, 20) { Rows = [new(new Cell("a") { Rows = 2 }, "b"), new("c") { GroupLevel = 1 }] }, new Table(20, 20) { Rows = [new(new Cell("a") { Rows = 2 }, "b") { GroupLevel = 1 }, new("c")] } })
        {
            Assert.Equal(DocumentRejection.WrongTable, Document(wrong).Refuse());
            Assert.Equal(DocumentRejection.WrongTable, Assert.IsType<DocxResult.Rejected>(Document(wrong).ToDocx()).Reason);
        }
    }

    [Fact]
    public void Columns_are_sections_that_go_on_on_the_same_page()
    {
        var columns = new MultiColumn(3, "b", "c") { ColumnGap = 20, Line = new(0.5, Colour.Black), Gap = 4 };
        var document = Document("a", columns, "d", columns, columns) with { Page = new() { Width = 400, Height = 300, Margins = 20, Header = "top", FirstHeader = "first" }, Gap = 10 };
        var done = DocxTests.Word(document);
        Assert.Empty(done.Changes);
        var sections = Part(done, "document")!.Descendants(W + "sectPr").ToArray();
        Assert.Equal(["nextPage", "continuous", "continuous", "continuous", "continuous", "continuous", "continuous"], sections.Select(one => Value(one.Element(W + "type"))));
        Assert.Equal([null, "3", null, "3", null, "3", null], sections.Select(one => Value(one.Element(W + "cols"), "num")));
        Assert.Equal(("400", "1"), (Value(sections[1].Element(W + "cols"), "space"), Value(sections[1].Element(W + "cols"), "sep")));
        Assert.Equal([2, 0, 0, 0, 0, 0, 0], sections.Select(one => one.Elements(W + "headerReference").Count()));
        Assert.Equal([1, 0, 0, 0, 0, 0, 0], sections.Select(one => one.Elements(W + "titlePg").Count()));
        Assert.Equal(["a", "b", "c", "d", "b", "c", "", "b", "c", ""], Part(done, "document")!.Descendants(W + "p").Select(Said));
        // One column is none. Elsewhere there is only one, and that is told.
        Assert.Single(Part(DocxTests.Word(Document(columns with { Count = 1 })), "document")!.Descendants(W + "sectPr"));
        done = DocxTests.Word(Document(new Frame(columns)));
        Assert.Equal(DocxChangeKind.Columns, Assert.Single(done.Changes).Kind);
        Assert.Equal(["b", "c", ""], Part(done, "document")!.Descendants(W + "p").Select(Said));
        Assert.Equal(DocxChangeKind.Columns, Assert.Single(DocxTests.Word(Document(columns with { Line = new(3, Colour.Black) })).Changes).Kind);
        Assert.Equal(DocumentRejection.WrongNumber, Assert.IsType<DocxResult.Rejected>(Document(columns with { Count = 21 }).ToDocx()).Reason);
    }
}
