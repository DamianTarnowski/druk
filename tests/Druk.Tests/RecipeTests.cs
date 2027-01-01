using System.Text;
using System.Text.RegularExpressions;
using Druk.Charts;
using Druk.Docx;
using Druk.Fonts;
using Druk.Pages;
using static Druk.Units;
using Part = Druk.Charts.Part;

namespace Druk.Tests;

/// <summary>What <c>llms.txt</c> shows to language models: recipes, word for word as they stand here between "guide:" and "end", and all types of all packages.</summary>
public partial class RecipeTests
{
    private sealed record Item(string Name, int Quantity, decimal Price)
    {
        public decimal Amount => Quantity * Price;
    }

    private static readonly Item[] items = [.. Enumerable.Range(1, 45).Select(i => new Item($"Road sign no. {i}", i % 7 + 1, 12.5m * i))];

    private static readonly string[] args = ["out.pdf"];

    private static PdfResult.Done Print(Document document, PdfOptions? options = null) => Assert.IsType<PdfResult.Done>(document.ToPdf(options));

    [Fact]
    public void The_guide_shows_these_recipes_and_all_types()
    {
        var guide = Read("llms.txt");
        var tested = GuideTests.Tested().Matches(Read("RecipeTests.cs")).ToDictionary(match => match.Groups["name"].Value, match => GuideTests.Shifted(match.Groups["code"].Value));
        var shown = GuideTests.Shown().Matches(guide);
        Assert.Equal(Regex.Count(guide, "^```csharp$", RegexOptions.Multiline), shown.Count);
        Assert.Equal(tested.Keys.Order(), shown.Select(block => block.Groups["name"].Value).Order());
        foreach (Match block in shown) Assert.Equal(tested[block.Groups["name"].Value], block.Groups["code"].Value);
        var types = Types(Read("api.txt"));
        // After a change that is meant: DRUK_LLMS=<full path of llms.txt>.
        if (Environment.GetEnvironmentVariable("DRUK_LLMS") is { Length: > 0 } path) System.IO.File.WriteAllText(path, guide[..(guide.IndexOf(Start, StringComparison.Ordinal) + Start.Length)] + types);
        else Assert.Equal(types, guide[(guide.IndexOf(Start, StringComparison.Ordinal) + Start.Length)..]);
    }

    private const string Start = "<!-- made by a test from here on -->\n";

    private static string Read(string name) => Encoding.UTF8.GetString(PictureTests.File(name)).ReplaceLineEndings("\n").TrimStart('\uFEFF');

    /// <summary>One line for every type, shorter than the list that guards the API: without what a reader of C# takes for granted.</summary>
    private static string Types(string api)
    {
        var text = new StringBuilder();
        foreach (var package in api.Split("# ", StringSplitOptions.RemoveEmptyEntries))
        {
            var name = package[..package.IndexOf('\n')];
            text.Append($"\n### {name}\n\n");
            foreach (var type in package[name.Length..].Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            {
                var lines = type.Trim('\n').Split('\n');
                var head = Space().Replace(Equality().Replace(Kind().Replace(lines[0], ""), ""), "");
                var own = head.Split(' ')[0].Split('.')[^1];
                var made = lines.Skip(1).Select(line => line.Trim()).Where(line => line.StartsWith("new(", StringComparison.Ordinal) && line != "new()").Select(line => own + line[3..]);
                var rest = lines.Skip(1).Select(line => line.Trim()).Where(line => !line.StartsWith("new(", StringComparison.Ordinal) && !line.StartsWith("protected new(", StringComparison.Ordinal) && !line.EndsWith("ToString()", StringComparison.Ordinal) && !line.Contains(" Deconstruct(", StringComparison.Ordinal))
                    .Select(line => lines[0].Contains("enum ", StringComparison.Ordinal) ? line.Split(' ')[0] : Lists().Replace(line.Replace(" { get; init; }", "", StringComparison.Ordinal), "$1[]"));
                text.Append("- `").Append(head).Append("`: ").AppendJoin("; ", made.Concat(rest).Select(member => From().Replace(Lists().Replace(member, "$1[]"), "made from $1"))).Append('\n');
            }
        }
        return text.ToString();
    }

    [GeneratedRegex(@"^(\[Flags\] |sealed |abstract |static |readonly )*(class|record struct|record|struct|enum) ")]
    private static partial Regex Kind();

    [GeneratedRegex(@"\bDruk\.(Charts\.|Pages\.|Fonts\.|Markdown\.)?(?=[A-Z])")]
    private static partial Regex Space();

    [GeneratedRegex(@", IEquatable<[^>]*>|(?<= : )IEquatable<[^>]*>, ")]
    private static partial Regex Equality();

    [GeneratedRegex(@"IReadOnlyList<([^<>]*(?:<[^<>]*>)?[^<>]*)>")]
    private static partial Regex Lists();

    [GeneratedRegex(@"^static \S+ op_Implicit\((.*?)( \w+)?\)$")]
    private static partial Regex From();

    [Fact]
    public void A_program_says_why_there_is_no_file()
    {
        Assert.Equal(0, Program([Path.Combine(Path.GetTempPath(), $"druk-{Environment.ProcessId}-recipe.pdf")]));
        System.IO.File.Delete(Path.Combine(Path.GetTempPath(), $"druk-{Environment.ProcessId}-recipe.pdf"));

        static int Program(string[] args)
        {
            // guide: a whole program
            var document = new Document
            {
                Font = Liberation.Sans,
                Fallback = [Noto.Emoji],
                Title = "Report",
                Language = "en-GB",
                Style = new() { Size = 10.5 },
                Gap = 8,
                Page = new() { Margins = Mm(20), Footer = new Paragraph(new PageNumber(), " / ", new PageCount()) { Align = Align.Centre } },
                Body =
                [
                    new Heading(1, "Report"),
                    "A plain string is a paragraph.",
                    new Paragraph("Some words are ", new Text("bold", TextStyle.Strong), ", some ", new Text("red", new() { Colour = Colour.Hex("#C0392B") }), ", and some are a ", new Link("https://example.com", "link"), "."),
                    new List("first", "second") { Marker = _ => "•" },
                    new List("one", "two") { Marker = List.Numbers },
                ],
            };
            switch (document.ToPdf(new() { Standard = PdfStandard.PdfA2b }))
            {
                case PdfResult.Done pdf:
                    File.WriteAllBytes(args[0], pdf.Bytes);
                    return 0;
                case PdfResult.Rejected no:
                    Console.Error.WriteLine($"{no.Reason} at {no.Where}: {no.Message}");
                    return 1;
                default:
                    return 1; // never happens, but the compiler does not know it
            }
            // end
        }
    }

    [Fact]
    public void An_invoice()
    {
        // guide: an invoice with sums on every page
        static string Money(decimal amount) => amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

        var line = new Line(0.5, Colour.Grey(200));
        var invoice = new Document
        {
            Font = Liberation.Sans,
            Title = "Invoice 2026/147",
            Language = "en-GB",
            Gap = 12,
            Page = new() { Margins = Mm(18), Footer = new Paragraph("Page ", new PageNumber(), " of ", new PageCount()) { Align = Align.Right } },
            Body =
            [
                new Heading(1, "Invoice 2026/147"),
                new Row(
                    new Column(new Paragraph(new Text("Seller", TextStyle.Strong)), "Signpost Ltd\n12 Mill Lane, York"),
                    new Column(new Paragraph(new Text("Buyer", TextStyle.Strong)), "Upper Springs Council\n1 Church Square")) { Gap = 20 },
                new Table(Width.Share(), new(Width.Auto, Align.Right), new(Width.Auto) { LineUpAt = '.' }, new(Width.Auto) { LineUpAt = '.' })
                {
                    Header = [new("Item", "Quantity", new Cell("Price") { Align = Align.Right }, new Cell("Amount") { Align = Align.Right })], // comes back on every page
                    Rows = [.. items.Select(item => new TableRow(item.Name, $"{item.Quantity}", Money(item.Price), Money(item.Amount)))],
                    // Called for the part of the table on each page. SoFar is the range of all rows up to here, Rows that of this page.
                    Footer = part => [new(new Cell(part.IsLast ? "Total" : "Carried forward") { Columns = 3 }, Money(items.Take(part.SoFar).Sum(item => item.Amount)))],
                    RowLine = line,
                    HeaderLine = new(1, Colour.Black),
                    HeaderBackground = Colour.Grey(240),
                },
                new Row(new RowItem("Please pay within 14 days to 12 3456 7890.", Width.Share()), new RowItem(new QrCode("https://example.com/pay/147") { Size = 80 }, Width.Auto)) { KeepTogether = true },
            ],
        };
        // end
        var text = invoice.Read();
        Assert.Equal(2, text.Pages.Count);
        Assert.Contains("Carried forward", string.Concat(text.Lines(1)));
        Assert.Contains("Total", string.Concat(text.Lines(2)));
        Print(invoice, new() { Standard = PdfStandard.PdfA2b });
    }

    [Fact]
    public void A_letter()
    {
        // guide: a letter
        var letter = new Document
        {
            Font = Liberation.Serif,
            Title = "Offer",
            Language = "en-GB",
            Style = new() { Size = 11, LineHeight = 1.25 },
            Gap = 9,
            Page = new()
            {
                Margins = new(Mm(25), Mm(20), Mm(22), Mm(18)), // left, top, right, bottom
                FirstHeader = new Column(new Row(new Paragraph(new Text("Signpost Ltd", new() { Size = 16, Bold = true })), new Paragraph("12 Mill Lane, York") { Align = Align.Right }) { Align = VerticalAlign.Bottom }, new Rule(new(1, Colour.Black))),
                Header = new Paragraph("Page ", new PageNumber()) { Align = Align.Right, Style = new() { Size = 9 } }, // on all pages but the first
            },
            Body =
            [
                new Row("Upper Springs Council\n1 Church Square", new Paragraph("28 December 2026") { Align = Align.Right }),
                new Paragraph(new Text("New road signs", TextStyle.Strong)) { SpaceBefore = 12 },
                .. Enumerable.Repeat("We are pleased to offer you new signs for all the roads of the parish, with posts, fittings and delivery, at the prices of last year. ", 6)
                    .Select(text => new Paragraph(text + text + text) { Align = Align.Justify }),
                // LinesBefore: at least two lines of the text above stand on the same page as the signature.
                new Column("Yours faithfully,", new Spacer(40), "Alex Example\nSales") { KeepTogether = true, LinesBefore = 2 },
            ],
        };
        // end
        Print(letter);
    }

    [Fact]
    public void A_report()
    {
        // guide: a report with a cover, contents and charts
        var small = new TextStyle { Size = 9, Colour = Colour.Grey(90) };
        var report = new Document
        {
            Font = Liberation.Sans,
            Title = "Annual report",
            Language = "en-GB",
            Gap = 8,
            HeadingNumbers = ["{1}.", "{1}.{2}"], // do not write numbers into the headings yourself
            HeadingSpaces = [new(18, 4), new(10, 2)],
            Page = new()
            {
                Margins = Mm(22),
                Header = new Paragraph(new RunningTitle(1), new Leader(' '), "Annual report") { Style = small }, // the chapter on the left, the title on the right
                Footer = new Paragraph(new PageNumber(), " / ", new PageCount()) { Align = Align.Centre, Style = small },
                FirstHeader = new Column(), // nothing on the cover
                FirstFooter = new Column(),
                FirstBackground = new Drawing(210, 297, new Shape.Rectangle(0, 0, 210, 297) { Fill = Colour.Hex("#1B4B80") }), // covers the whole paper of the first page
            },
            Body =
            [
                new Spacer(220),
                new Paragraph(new Text("Annual report", new() { Size = 34, Bold = true, Colour = Colour.White })),
                new PageBreak(),
                new Heading(1, "Contents") { Numbered = false, Bookmark = false }, // without a bookmark it is not in the list itself
                new Contents { Levels = 2 },
                new PageBreak(),
                new Heading(1, "Sales") { Id = "sales" },
                new Paragraph("Sales grew by a fifth", new Footnote("Without the shop in York."), ". For costs see section ", new NumberOf("costs"), " on page ", new PageOf("costs"), "."),
                new Heading(2, "By quarter"),
                new Chart(["Q1", "Q2", "Q3", "Q4"], new Bars("2025", [120, 135, 128, 160]), new Bars("2026", [150, 149, 171, 190])) { Height = 180, Labels = Labels.All, Description = "Sales by quarter in two years; 2026 is higher in all of them" },
                new Heading(1, "Costs") { Id = "costs" },
                new Shares(new Part("Wages", 520), new Part("Materials", 310), new Part("Rent", 95)) { Description = "Wages are more than half of the costs", OnlyPercent = true },
            ],
        };
        var accessible = report.ToPdf(new() { Accessible = true }); // PDF/UA: needs a title, a language and a description for every picture, drawing and chart
        // end
        Assert.Equal(3, Assert.IsType<PdfResult.Done>(accessible).Pages);
    }

    [Fact]
    public void A_certificate()
    {
        // guide: a certificate with a border and a seal
        var gold = Colour.Hex("#B8860B");
        Block Signature(string name) => new Column(new Rule(new(0.7, Colour.Black)), new Paragraph(name) { Align = Align.Centre }) { Gap = 4 };
        var certificate = new Document
        {
            Font = Liberation.Serif,
            Title = "Certificate",
            Language = "en-GB",
            Gap = 14,
            Page = PageSetup.A4.Turned() with // on its side: 297 x 210 mm
            {
                Margins = Mm(28),
                // A drawing on a canvas of 297 x 210 covers the paper, so its units are millimetres here.
                Background = new Drawing(297, 210,
                    new Shape.Rectangle(8, 8, 281, 194) { Stroke = new Pen(1.2, gold) },
                    new Shape.Rectangle(11, 11, 275, 188) { Stroke = new Pen(0.4, gold) }),
            },
            Body =
            [
                new Paragraph(new Text("Certificate", new() { Size = 40, Colour = gold })) { Align = Align.Centre, SpaceBefore = 10 },
                new Paragraph("This is to say that") { Align = Align.Centre },
                new Paragraph(new Text("Robin Example", new() { Size = 30, Italic = true })) { Align = Align.Centre },
                new Paragraph("has finished the course in road signs.") { Align = Align.Centre },
                new Drawing(100, 100,
                    new Shape.Ellipse(50, 50, 46) { Fill = gold },
                    new Shape.Ellipse(50, 50, 38) { Stroke = new Pen(1.5, Colour.White) },
                    new Shape.Polyline((32, 51), (45, 64), (69, 37)) { Stroke = new Pen(7, Colour.White) { Cap = LineCap.Round, Join = LineJoin.Round } }) { Width = 80, Align = Align.Centre, Description = "Seal" },
                new Row(Signature("Alex Example, head"), Signature("Sam Sample, teacher")) { Gap = 160, SpaceBefore = 40 },
            ],
        };
        // end
        Assert.Equal(1, Print(certificate).Pages);
    }

    [Fact]
    public void Labels_on_a_sheet()
    {
        var addresses = Enumerable.Range(1, 21).Select(i => (Name: $"Robin Example {i}", Street: $"{i} Mill Lane, York", Code: $"PL{i:000000}")).ToArray();
        // guide: a sheet of labels with barcodes
        double width = Mm(63.5), height = Mm(38.1);
        Block Label((string Name, string Street, string Code) one) => new Frame(new Column(
            new Paragraph(new Text(one.Name, TextStyle.Strong)) { MaxLines = 1 },
            new Paragraph(one.Street) { MaxLines = 2 },
            new Barcode(one.Code) { Height = 30, ModuleWidth = 0.9 }) { Gap = 3 }) { Padding = Mm(3), MinHeight = height };
        var labels = new Document
        {
            Font = Liberation.Sans,
            Style = new() { Size = 9 },
            Page = new() { Margins = new(Mm(9.7), Mm(15), Mm(9.7), Mm(15)) }, // a hair less than the sheet leaves, so that the last row fits
            Body = [new Table(width, width, width) { Padding = 0, Rows = [.. addresses.Chunk(3).Select(row => new TableRow([.. row.Select(one => new Cell(Label(one)))]))] }], // a last row of fewer than three needs empty cells
        };
        // end
        Assert.Equal(1, Print(labels).Pages);
    }

    [Fact]
    public void A_contract()
    {
        // guide: a contract as PDF and as a Word file
        Block Party(string name) => new Column(new Rule(new(0.7, Colour.Black)), new Paragraph(name) { Align = Align.Centre });
        List Clauses(params Block[] points) => new(points) { Marker = List.Numbers, Reference = ".{0}" }; // "ust. {0}" for "§ 1 ust. 2"
        var contract = new Document
        {
            Font = Liberation.Serif,
            Title = "Contract",
            Language = "en-GB",
            Gap = 7,
            HeadingNumbers = ["{1}."],
            Page = new() { Watermark = new("DRAFT"), Header = new Paragraph(new RunningTitle(1)) { Align = Align.Right }, Footer = new Paragraph(new PageNumber()) { Align = Align.Centre } },
            Body =
            [
                new Paragraph(new Text("Contract of sale", new() { Size = 18, Bold = true })) { Align = Align.Centre },
                new Heading(1, "Goods"),
                Clauses("The seller sells forty road signs.", new Column("The buyer checks", new List("the number,", "the colours.") { Marker = List.Letters }) { Id = "check" }),
                new Heading(1, "Payment"),
                Clauses(new Paragraph("The buyer pays within 14 days after the check of clause ", new NumberOf("check"), ".")), // 1.2, and 2.2 as soon as a section comes before it; never write such numbers yourself
                new Row(Party("Seller"), Party("Buyer")) { Gap = 60, SpaceBefore = 50, LinesBefore = 1 }, // stays with the last clause
            ],
        };
        var word = contract.ToDocx(); // package Druk.Docx
        if (word is DocxResult.Done file) File.WriteAllBytes(args[0] + ".docx", file.Bytes);
        // end
        Assert.IsType<DocxResult.Done>(word);
        Assert.Equal(1, Print(contract).Pages);
        Assert.Contains("check of clause 1.2.", contract.ToMarkdown(), StringComparison.Ordinal);
        Assert.Contains("check of clause 2.2.", (contract with { Body = [new Heading(1, "Definitions"), .. contract.Body] }).ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_versions()
    {
        // guide: a template filled in, and two versions compared
        Document Contract(string term, params Block[] more) => new()
        {
            Font = Liberation.Serif,
            Title = "Contract",
            Author = "Signpost Ltd",
            Language = "en-GB",
            Gap = 7,
            HeadingNumbers = ["{1}."],
            Body = [new Paragraph("Signed on ", new Blank("date"), " by ", new Blank("buyer", TextStyle.Strong), "."), new Heading(1, "Payment"), new Paragraph($"The buyer pays within {term}."), .. more],
        };
        var template = Contract("14 days");
        var values = new Dictionary<string, string> { ["date"] = "4 May 2026", ["buyer"] = "Robin Example" };
        var first = template.Fill(values); // first.Blanks() lists what is still missing, and only PdfOptions.Final looks at the footers of tables page by page; an empty text counts as filled in; blanks stand in brackets until then, and in Word they are fields to type into

        var second = Contract("30 days", new Heading(1, "Delivery"), "The seller brings the signs to the buyer.").Fill(values);
        var compared = second.ChangesSince(first, author: "Robin Example", time: new DateTimeOffset(2026, 5, 6, 12, 0, 0, TimeSpan.Zero));
        foreach (var change in compared.Changes) Console.WriteLine($"{change.Section}: {change.Before} -> {change.After}"); // 1. Payment: 14 -> 30

        var marked = compared.Document.ToPdf(); // what is new is underlined and blue, what is gone struck out and red; see Document.Markup
        var tracked = compared.Document.ToDocx(new() { TrackChanges = true }); // tracked changes of Word, to accept or to reject one by one; with TrackChanges Word goes on marking what people change after that
        var final = compared.Document.AcceptChanges().ToPdf(new() { Final = true }); // refused as long as a change, a comment or a blank is left

        var remark = new Text("30 days", new() { Comment = new("Why so long?") { Author = "Anna" } }); // a note in the PDF, a comment in Word
        // end
        Assert.Equal(["date", "buyer"], template.Blanks());
        Assert.Empty(first.Blanks());
        Assert.Equal([("1. Payment", "14", "30"), ("2. Delivery", "", "Delivery"), ("2. Delivery", "", "The seller brings the signs to the buyer.")], compared.Changes.Select(change => (change.Section, change.Before, change.After)));
        Assert.IsType<PdfResult.Done>(marked);
        Assert.IsType<DocxResult.Done>(tracked);
        Assert.IsType<PdfResult.Done>(final);
        Assert.Equal(DocumentRejection.NotFinal, Assert.IsType<PdfResult.Rejected>((second with { Body = [new Paragraph(remark)] }).ToPdf(new() { Final = true })).Reason);
    }

    [Fact]
    public void A_protocol()
    {
        var checks = Enumerable.Range(1, 8).Select(i => (Name: $"Check {i}", Passed: i % 3 != 0)).ToArray();
        // guide: icons, cards and tables with colours
        var tick = new Drawing(10, 10, new Shape.Polyline((1, 5.5), (4, 8.5), (9, 2)) { Stroke = new Pen(1.8, Colour.Hex("#1E8449")) { Cap = LineCap.Round } }) { Height = 9, Description = "passed" };
        var cross = new Drawing(10, 10, Shape.Path.Parse("M2 2 L8 8 M8 2 L2 8") with { Stroke = new Pen(1.8, Colour.Hex("#C0392B")) { Cap = LineCap.Round } }) { Height = 9, Description = "failed" };
        Block Card(string title, string value) => new Frame(new Column(new Paragraph(title) { Style = new() { Size = 8 } }, new Paragraph(new Text(value, new() { Size = 16, Bold = true })))) { Padding = 10, CornerRadius = 6, Background = Colour.Grey(242) };
        Block Photo(string caption) => new Column(new Drawing(160, 90, new Shape.Rectangle(0, 0, 160, 90) { Fill = Colour.Grey(200) }), new Paragraph(caption) { Align = Align.Centre }) { Gap = 3 }; // for a file: new Image(Picture.Load(File.ReadAllBytes("a.jpg")))
        Block[] body =
        [
            new Row(Card("Checked", $"{checks.Length}"), Card("Failed", $"{checks.Count(check => !check.Passed)}")) { Gap = 10, Align = VerticalAlign.Stretch }, // equally high
            new Table(Width.Share(), new(Width.Auto, Align.Centre))
            {
                Header = [new("Check", "Result")],
                Rows = [.. checks.Select(check => new TableRow(check.Name, new Paragraph(new InlineDrawing(check.Passed ? tick : cross))) { Background = check.Passed ? null : Colour.Hex("#FDEDEC") })],
                Outline = new(0.5, Colour.Grey(180)),
                ColumnLine = new(0.5, Colour.Grey(180)),
            },
            new Row(Photo("Front"), Photo("Back")) { Gap = 12 },
        ];
        // end
        Print(Printing.Document(body), new() { Accessible = false });
    }

    [Fact]
    public void A_price_list()
    {
        var groups = Enumerable.Range(1, 6).Select(i => (Name: $"Group {i}", Items: Enumerable.Range(1, 14).Select(n => (Name: $"Thing {i}.{n}", Old: $"{n * 10}.00", New: $"{n * 9}.00")).ToArray())).ToArray();
        // guide: a price list in two columns
        var body = new MultiColumn(2, new Table(Width.Share(), new(Width.Auto, Align.Right))
        {
            Padding = new(4, 2),
            Rows =
            [
                .. groups.SelectMany(group => (TableRow[])
                [
                    // A row with a GroupLevel is the heading of the rows below it, and comes back where they go on in another column or on another page.
                    new(new Cell(group.Name) { Columns = 2 }) { GroupLevel = 1, Style = TextStyle.Strong, Background = Colour.Grey(235), Padding = new(4, 5) },
                    .. group.Items.Select(item => new TableRow(item.Name, new Paragraph(new Text(item.Old, new() { Strike = true, Colour = Colour.Grey(130) }), "  ", item.New))),
                ]),
            ],
        }) { ColumnGap = 20, Line = new(0.5, Colour.Grey(200)) };
        // end
        Print(Printing.Document(body));
    }

    [Fact]
    public void An_official_file()
    {
        byte[][] schemas = [Druk.Samples.OfficialForm.File("official-form.xsd"), Druk.Samples.OfficialForm.File("official-types.xsd")];
        Assert.IsType<PdfResult.Done>(Printed(schemas, Druk.Samples.OfficialForm.File("official-form.xml"), _ => { }));
        Assert.Null(Printed(schemas, [1, 2, 3], _ => { }));

        static PdfResult? Printed(byte[][] files, byte[] xml, Action<string> log)
        {
            // guide: an official XML file by its schemas
            // Once for the whole program: the schema of the form and all that it imports, as bytes. It serves all threads.
            if (XsdSchemas.Read(files) is not XsdSchemasResult.Done { Schemas: var schemas }) return null;
            switch (schemas.Open(xml))
            {
                case XsdResult.Done done:
                    foreach (var part in done.Unknown) log($"Not in the schema: {part}"); // it is on the pages all the same
                    foreach (var file in done.Files) log($"{file.Name} has {file.Length} bytes"); // notes in Base64, for example; file.Content has them
                    var look = new XsdLook { Accent = Colour.Hex("#1F4E79"), AttachFiles = true, Fields = new Dictionary<string, XsdField> { ["Podmiot1/OsobaNiefizyczna/NIP"] = new() { Label = "Numer podatnika" }, ["Pouczenie"] = new() { Hidden = true } } };
                    return done.ToDocument(Liberation.Sans, look).ToPdf(new() { Standard = PdfStandard.PdfA3b }); // PDF/A-3, because files are attached
                case XsdResult.Rejected wrong:
                    log($"{wrong.Reason} at {wrong.Where}: {wrong.Message}");
                    return null;
                default:
                    return null; // never happens, but the compiler does not know it
            }
            // end
        }
    }

    [Fact]
    public void A_structured_invoice()
    {
        Assert.IsType<PdfResult.Done>(Printed(PictureTests.File("ksef-vat.xml"), "1234563218-20260216-0A1B2C3D4E5F-6A", _ => { }));
        Assert.Null(Printed([1, 2, 3], null, _ => { }));

        static PdfResult? Printed(byte[] xml, string? number, Action<string> log)
        {
            // guide: a structured invoice of KSeF
            switch (KsefFile.Read(xml)) // the bytes of the file as they are, because the link in the QR code holds their hash
            {
                case KsefResult.Done done:
                    foreach (var part in done.Unshown) log($"Not on the pages: {part}"); // none for a file that keeps to its schema
                    log($"{done.Invoice?.Seller.Name}, {done.Invoice?.Number}: {done.Invoice?.ToPay} {done.Invoice?.Currency}");
                    var invoice = done.ToDocument(Liberation.Sans, new() { KsefNumber = number, Language = KsefLanguage.PolishAndEnglish, Accent = Colour.Hex("#1F4E79"), AttachXml = true });
                    return invoice.ToPdf(new() { Standard = PdfStandard.PdfA3b }); // PDF/A-3, because the XML is attached
                case KsefResult.Rejected wrong:
                    log($"{wrong.Reason} at {wrong.Where}: {wrong.Message}");
                    return null;
                default:
                    return null; // never happens, but the compiler does not know it
            }
            // end
        }
    }

    [Fact]
    public async Task An_answer_of_a_model()
    {
        var turns = 0;
        Assert.NotNull(await Printed("Write a note."));
        Assert.Equal(2, turns);

        Task<string> Ask(List<string> talk) => Task.FromResult(turns++ == 0 ? "{}" : Druk.Samples.Answers.Note);

        async Task<byte[]?> Printed(string task)
        {
            // guide: a document from the answer of a language model
            var look = new DocumentLook { Font = Liberation.Sans, Code = new() { Font = Liberation.Mono } }; // Druk decides how it looks, the model only what stands there
            List<string> talk = [task + "\nAnswer with JSON only, by this schema:\n" + DocumentJson.Schema]; // or give the schema to the structured outputs of your provider, strict
            for (var turn = 0; turn < 3; turn++)
            {
                var answer = await Ask(talk); // your call to any model
                talk.Add(answer);
                switch (DocumentJson.Read(answer, look))
                {
                    case DocumentJsonResult.Rejected wrong:
                        talk.Add(wrong.Message); // written for the model: what to mend, each with its place in the JSON
                        break;
                    case DocumentJsonResult.Done done:
                        var document = done.Document with { Author = "Signpost Ltd" }; // an ordinary Document; document.ToMarkdown() gives it back as text
                        if (document.ToPdf() is PdfResult.Done pdf) return pdf.Bytes;
                        talk.Add(done.Explain((PdfResult.Rejected)document.ToPdf()).Message);
                        break;
                }
            }
            return null;
            // end
        }
    }

    [Fact]
    public async Task Changes_of_a_language_model()
    {
        var json = """{ "title": "Claim", "subtitle": "", "language": "en-GB", "author": "", "date": "{{date of signing}}", "blocks": [{ "type": "paragraph", "text": "{{name of the buyer}} has not paid 40,000.[^s1]" }], "notes": [] }""";
        var word = Assert.IsType<DocxResult.Done>(await Changed("They have paid 8,000 since."));
        Assert.Contains("32,000", json, StringComparison.Ordinal);
        Assert.NotEmpty(word.Bytes);

        static Task<string> Ask(string prompt) => Task.FromResult(prompt.Contains("- [^s2]", StringComparison.Ordinal) ? """{ "edits": [{ "type": "words", "block": 0, "old": "40,000.[^s1]", "new": "32,000.[^s1][^s2]" }] }""" : "");

        static Task<DocxResult?> Mended(string message) => throw new Xunit.Sdk.XunitException(message);

        async Task<DocxResult?> Changed(string request)
        {
            // guide: a document of a language model, changed by one
            var look = new DocumentLook
            {
                Font = Liberation.Sans,
                Sources = [new("s1", "Contract of 3 March 2026"), new("s2", "Statement of account") { Details = "page 14" }], // the only ones that the model may refer to, as [^s1]
                Blanks = ["name of the buyer", "date of signing"], // written as {{date of signing}}, so that nothing private has to go to a model
            };
            string answer = await Ask("Change this document as asked, and answer with the changes only, by this schema:\n" + DocumentJson.EditSchema + "\n\n" + request + "\n\n" + DocumentJson.Numbered(json) + DocumentJson.Instructions(look));
            switch (DocumentJson.Edit(json, answer, look)) // json is done.Json of the document as it is
            {
                case DocumentJsonResult.Rejected wrong: return await Mended(wrong.Message); // none of the changes was made; ask again as before
                case DocumentJsonResult.Done after when DocumentJson.Read(json, look) is DocumentJsonResult.Done before:
                    json = after.Json; // for the next change
                    foreach (var citation in after.Citations) Console.WriteLine($"{citation.Path}: {citation.Source.Title}"); // to be checked by somebody
                    return after.Document.ChangesSince(before.Document, author: "AI").Document.ToDocx(new() { TrackChanges = true }); // or ToPdf(); Fill(values) puts the private things in
                default: return null;
            }
            // end
        }
    }

    [Fact]
    public void Letters_to_many()
    {
        var people = new[] { ("Alpha Ltd", 1200m), ("Beta Ltd", 80.5m) };
        // guide: a letter to each of many, in one file
        IEnumerable<Block> Letter((string Name, decimal Amount) one) =>
        [
            new Paragraph(one.Name),
            new Heading(1, "Confirmation of the balance"),
            new Paragraph($"By our books we owe you {one.Amount:N2} EUR.", new Footnote("On 31 December 2026.")),
        ];
        var letters = new Document
        {
            Font = Liberation.Sans,
            Page = new() { FirstHeader = "The letterhead", Footer = new Paragraph("Page ", new PageNumber(), " of ", new PageCount()) },
            // Every letter has its own first header, number of pages, headings and notes; the fonts and pictures are in the file once.
            Body = [.. people.SelectMany((one, i) => i == 0 ? Letter(one) : [new PageBreak { StartsAnew = true }, .. Letter(one)])],
        };
        // end
        var file = letters.Read();
        Assert.All([1, 2], page => Assert.Contains("Page 1 of 1", file.Lines(page)));
    }

    [Fact]
    public void A_bundle_of_files()
    {
        var files = new[] { "open.pdf", "plain.jpg", "locked-aes-128.pdf" }.Select(name => (Name: name, Bytes: PictureTests.File(name)));
        var said = new List<string>();
        var log = said.Add;
        // guide: many PDF files as one bundle
        var bundle = new Bundle // package Druk.Pages, using Druk.Pages
        {
            Font = Liberation.Sans,
            Title = "Enclosures to the claim",
            Enclosures = [.. files.Select(file => new Enclosure(file.Name, file.Bytes))], // bytes of PDF files, or PdfPages that are open already
            Words = new() { Stamp = page => $"Exhibit {page.Enclosure}, page {page.Number} of {page.Count}", Name = "Exhibit" }, // the numbers come from Druk
            MaxBytes = 10_000_000, // several files when one would be larger; leave it out for one
        };
        if (bundle.ToPdf() is BundleResult.Rejected { Unopened.Count: > 0 } some) // damaged, or locked with a password
        {
            foreach (var one in some.Unopened) log($"{one.Enclosure.Name}: {one.Reason}"); // whether to go on without them is yours to say
            var skipped = some.Unopened.Select(one => one.Number).ToHashSet(); // counted from 1
            bundle = bundle with { Enclosures = [.. bundle.Enclosures.Where((_, i) => !skipped.Contains(i + 1))] };
        }
        switch (bundle.ToPdf())
        {
            case BundleResult.Done done:
                foreach (var (i, part) in done.Parts.Index())
                {
                    File.WriteAllBytes($"enclosures-{i + 1}.pdf", part.Bytes);
                    if (part.TooLarge) log($"Page {part.FirstPage} alone is larger than a file may be.");
                }
                break;
            case BundleResult.Rejected no:
                log($"{no.Reason}: {no.Message}");
                break;
        }
        // end
        Assert.Equal(["plain.jpg: NotPdf", "locked-aes-128.pdf: NeedsPassword"], said);
        Assert.Single(bundle.Enclosures);
    }

    [Fact]
    public void A_file_of_somebody_else()
    {
        static byte[] Word(params Block[] blocks) => ((DocxResult.Done)Printing.Document(blocks).ToDocx()).Bytes;
        var said = new List<string>();
        var made = Changed(Word("Terms", "Payment is due in 30 days."), said.Add);
        Assert.Equal(["1  Terms", "2  Payment is due in 30 days."], said);
        Assert.Equal("Payment is due in 14 days.", ((WordOpenResult.Opened)WordFile.Open(made!)).File.Paragraphs[1].Text);

        static byte[]? Changed(byte[] theirs, Action<string> log)
        {
            // guide: changes in a Word file of somebody else
            if (WordFile.Open(theirs) is not WordOpenResult.Opened(var file)) return null; // package Druk.Docx; damaged, locked, or an old .doc
            foreach (var one in file.Paragraphs) log($"{one.Number} {one.Label} {one.Text}"); // Label is what Word writes before it, such as "§ 3" or "a)"
            var number = file.Paragraphs.First(one => one.Text.Contains("30 days")).Number;
            var result = file.Revise(
            [
                new WordEdit.Replace(number, "14 days") { Old = "30 days", Comment = "As we agreed on the phone." }, // where Old stands there twice, At says which; without Old, Text is the whole paragraph
                new WordEdit.Insert(number, "Later payments bear interest."), // a paragraph of its own behind that one, numbered like it
                new WordEdit.Remark(1, "Which version is this?"),
            ], new() { Author = "A. Lawyer" }); // all numbers mean the file as it was; either all edits are made or none
            if (result is WordReviseResult.Rejected no) log(string.Join('\n', no.Problems.Select(one => one.Message)));
            return (result as WordReviseResult.Done)?.Bytes; // Word shows what is new and what is gone, to be accepted or refused
            // end
        }
    }

    [Fact]
    public void A_file_of_somebody_else_as_text()
    {
        var said = new List<string>();
        Assert.Equal("Terms\nPayment is due in 30 days.", Read(((DocxResult.Done)Printing.Document("Terms", "Payment is due in 30 days.").ToDocx()).Bytes, said.Add));
        Assert.Equal("Terms\n\nPayment is due in 30 days.", Assert.Single(said));
        Assert.Null(Read([1, 2, 3], said.Add));

        static string? Read(byte[] theirs, Action<string> log)
        {
            // guide: what a Word file of somebody else says
            if (WordFile.Open(theirs) is not WordOpenResult.Opened(var file)) return null; // package Druk.Docx
            var words = file.ToText(); // with "§ 3", "a)" and "art. 417¹" as Word shows them, rows as "a | b" and notes at the end; changes count as accepted
            var all = file.ToText(new() { Markdown = true, Changes = true, Comments = true }); // {++new++}{--old--}{>>Ada Lovelace<<} and {==words==}{>>Ada Lovelace: a comment<<}
            log(all);
            return words; // headers, footers and words that Word hides are only in file.Paragraphs
            // end
        }
    }

    [Fact]
    public void A_file_of_somebody_else_in_passages()
    {
        var found = new List<(string Text, string Above, int Paragraph)>();
        var contract = new Document { Font = Liberation.Serif, HeadingNumbers = ["§ {1}"], Body = [new Heading(1, "Payment"), new Paragraph(string.Concat(Enumerable.Repeat("Payment is due in 30 days. ", 150))), new Heading(1, "Law"), new Paragraph("English law.")] };
        Assert.True(Index(((DocxResult.Done)contract.ToDocx()).Bytes, (text, above, paragraph) => found.Add((text, above, paragraph))));
        Assert.Equal([1, 1, 3], found.Select(one => one.Paragraph));
        Assert.StartsWith("# § 1 Payment\n\nPayment is due", found[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("Payment is due", found[1].Text, StringComparison.Ordinal);
        Assert.Equal(["", "§ 1 Payment", ""], found.Select(one => one.Above));
        Assert.Equal("# § 2 Law\n\nEnglish law.", found[2].Text);
        Assert.False(Index([1, 2, 3], (_, _, _) => { }));

        static bool Index(byte[] theirs, Action<string, string, int> add)
        {
            // guide: a long Word file in passages, for a search by meaning
            if (WordFile.Open(theirs) is not WordOpenResult.Opened(var file)) return false; // package Druk.Docx
            foreach (var one in file.ToPassages(3000, new() { Markdown = true })) // at most 3,000 characters; each begins at a heading or a clause where it can, and tables and notes stay whole to read
                add(one.Text, string.Join(" > ", one.Above), one.First); // look for the text alone, and show the headings it stands under to whoever reads it; First is the number of its first paragraph in file.Paragraphs, to lead back to it
            return true;
            // end
        }
    }

    [Fact]
    public void Two_files_of_somebody_else()
    {
        static byte[] Word(params Block[] blocks) => ((DocxResult.Done)Printing.Document(blocks).ToDocx()).Bytes;
        var said = new List<string>();
        var (sent, cameBack) = (Word("Terms", "Payment is due in 30 days."), Word("Terms", "Payment is due in 21 days.", new Table(1) { Rows = [new("An extra guarantee")] }));
        Assert.Equal("Payment is due in 21 days.", ((WordOpenResult.Opened)WordFile.Open(Compared(sent, cameBack, said.Add)!)).File.Paragraphs[1].Text);
        Assert.Contains("An extra guarantee", Assert.Single(said), StringComparison.Ordinal);
        Assert.Null(Compared(sent, [1, 2, 3], said.Add));

        static byte[]? Compared(byte[] sent, byte[] cameBack, Action<string> log)
        {
            // guide: two Word files compared
            if (WordFile.Open(sent) is not WordOpenResult.Opened(var file) || WordFile.Open(cameBack) is not WordOpenResult.Opened(var other)) return null; // package Druk.Docx
            var (edits, notices) = file.ChangesTo(other); // for a file that came back without any marks
            foreach (var notice in notices) log(notice); // always show these as well: what differs and cannot be a change, such as a new table, another picture or hidden words
            return (file.Revise(edits, new() { Author = "The other side" }) as WordReviseResult.Done)?.Bytes; // the file that was sent, with what came back as tracked changes
            // end
        }
    }

    [Fact]
    public async Task A_model_changes_a_file_of_somebody_else()
    {
        var answers = new Queue<string>(["""{"edits":[{"type":"words","paragraph":1,"old":"30 days","new":"14 days","comment":""}]}""", """{"edits":[{"type":"words","paragraph":2,"old":"30 days","new":"14 days","comment":""}]}"""]);
        var asked = new List<string>();
        var made = await Changed(((DocxResult.Done)Printing.Document("Terms", "Payment is due in 30 days.").ToDocx()).Bytes, "Make it 14 days.");
        Assert.Equal("Payment is due in 14 days.", ((WordOpenResult.Opened)WordFile.Open(made!)).File.Paragraphs[1].Text);
        Assert.Contains("That stands in paragraph 2.", asked[1], StringComparison.Ordinal);

        Task<string> Ask(List<string> talk)
        {
            asked.Add(talk[^1]);
            return Task.FromResult(answers.Dequeue());
        }

        async Task<byte[]?> Changed(byte[] theirs, string request)
        {
            // guide: a model changes a Word file of somebody else
            if (WordFile.Open(theirs) is not WordOpenResult.Opened(var file)) return null; // packages Druk.AI and Druk.Docx
            var talk = new List<string> { $"{WordJson.Instructions}\n\n{request}\n\n{WordJson.Numbered(file)}" }; // strict, by WordJson.Schema
            for (var round = 0; round < 3; round++)
            {
                talk.Add(await Ask(talk));
                switch (WordJson.Read(talk[^1], file))
                {
                    case WordJsonResult.Done done: return (file.Revise(done.Edits, new() { Author = "AI" }) as WordReviseResult.Done)?.Bytes; // people accept or refuse every change in Word
                    case WordJsonResult.Rejected wrong: talk.Add(wrong.Message); break; // says what to mend and where the words stand instead
                }
            }
            return null;
            // end
        }
    }

    [Fact]
    public void Pictures_of_pages()
    {
        var document = Printing.Document("a", new PageBreak(), "b");
        // guide: pages as PNG pictures
        if (document.ToImages(new() { Width = 1000, Pages = ..3 }) is not ImageResult.Done drawn) return; // what cannot be laid out is refused as by ToPdf; only that one looks at attachments and the rules of PDF/A
        foreach (var page in drawn.Pages) File.WriteAllBytes($"page-{page.Number}.png", page.Png);

        if (document.ToThumbnail(300) is ImageResult.Done { Pages: [var first] }) File.WriteAllBytes("small.png", first.Png); // the first page alone, quickly
        // end
        Assert.Equal(2, drawn.Pages.Count);
    }

    /// <summary>A disk for the recipes: only what a program writes on purpose is really written.</summary>
    private static class File
    {
        public static void WriteAllBytes(string path, byte[] bytes)
        {
            if (Path.IsPathRooted(path)) System.IO.File.WriteAllBytes(path, bytes);
        }
    }
}
