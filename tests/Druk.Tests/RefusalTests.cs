using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Whatever a document says, the answer is a file or a refusal, never an exception.</summary>
public class RefusalTests
{
    [Fact]
    public void Numbers_out_of_place_are_refused()
    {
        foreach (var wrong in new[] { double.NaN, double.PositiveInfinity, -1, 1e9 })
        {
            Block[] blocks =
            [
                new Paragraph("a") { SpaceBefore = wrong }, new Paragraph("a") { Style = new() { Size = wrong } }, new Paragraph("a") { Style = new() { LineHeight = wrong } }, new Paragraph("a") { FirstLineIndent = wrong },
                new Column("a") { Gap = wrong }, new Row("a", "b") { Gap = wrong }, new Frame("a") { Padding = wrong }, new Frame("a") { Width = wrong }, new Frame("a") { CornerRadius = wrong }, new Frame("a") { Border = new(wrong, Colour.Black) },
                new List("a") { Indent = wrong }, new Rule(new(wrong, Colour.Black)), new Spacer(wrong), new QrCode("a") { Size = wrong }, new Table(wrong) { Rows = [new("a")] }, new Table(Width.Share(wrong)) { Rows = [new("a")] },
                new Table(100) { Rows = [new("a")], Padding = wrong }, new Table(100) { Rows = [new("a")], RowLine = new(wrong, Colour.Black) },
            ];
            foreach (var block in blocks) Assert.True(Document(block).ToPdf() is PdfResult.Rejected { Reason: DocumentRejection.WrongNumber or DocumentRejection.TooLarge }, $"{wrong}: {block}");
            foreach (var page in new PageSetup[] { new() { Width = wrong }, new() { Height = wrong }, new() { Margins = wrong }, new() { Gap = wrong }, new() { Watermark = new("a") { Angle = wrong == -1 ? 1000 : wrong } } })
                Assert.True((Document("a") with { Page = page }).ToPdf() is PdfResult.Rejected { Reason: DocumentRejection.WrongNumber or DocumentRejection.TooLarge }, $"{wrong}: {page}");
        }
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph("a") { Style = new() { Colour = new(0, 0, 0, 2) } }).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph("a") { Style = new() { Colour = new(0, 0, 0, double.NaN) } }).Refuse());
    }

    [Fact]
    public void Things_that_cannot_fit_are_refused()
    {
        Assert.Equal(DocumentRejection.TooLarge, (Document("a") with { Page = Small(1) with { Height = 25 } }).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, Document(new Frame("a") { Padding = 300 }).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, (Document(new QrCode("a") { Size = 100 }) with { Page = Small(3) }).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, (Document("a") with { Page = Small(3) with { Header = Lines("h", 5) } }).Refuse());
    }

    [Fact]
    public void Blocks_out_of_place_are_refused()
    {
        Assert.Equal(DocumentRejection.Misplaced, Document(new Column(new PageBreak())).Refuse());
        Block deep = "a";
        for (var i = 0; i < 1000; i++) deep = new Column(deep);
        Assert.Equal(DocumentRejection.Misplaced, Document(deep).Refuse());
        Block row = "a";
        for (var i = 0; i < 1000; i++) row = new Table(Width.Auto) { Rows = [new(row)] };
        Assert.Equal(DocumentRejection.Misplaced, Document(row).Refuse());
        Inline link = "a";
        for (var i = 0; i < 1000; i++) link = new Link("https://example.com", link);
        Assert.Equal(DocumentRejection.Misplaced, Document(new Paragraph(link)).Refuse());
    }

    [Theory]
    [InlineData("שלום")] // Liberation Sans has these letters, and they would stand in the wrong order
    [InlineData("سلام")]
    [InlineData("नमस्ते")]
    [InlineData("สวัสดี")]
    [InlineData("\uFE8D")]
    [InlineData("a\u202Eb")]
    [InlineData("\u200F1-2")]
    public void Scripts_that_would_come_out_wrong_are_refused(string text)
    {
        Assert.Equal(DocumentRejection.UnknownScript, Document($"So: {text}").Refuse());
        Assert.NotEmpty(Document($"So: {text}").Print(new() { Replacement = new('?') }).Replaced);
    }

    [Theory]
    [InlineData("฿")] // money of Thailand, Bangladesh and Cambodia, and digits that run from left to right
    [InlineData("৳")]
    [InlineData("៛")]
    [InlineData("๑๒")]
    public void Signs_and_digits_from_their_blocks_only_need_a_font(string text) => Assert.Equal(DocumentRejection.MissingCharacter, (Document($"5 {text}") with { Font = new(OutlineTests.Capitals(false)), Fallback = [new(Fonts.Liberation.Mono.Regular!)] }).Refuse());

    [Fact]
    public void Scripts_beside_them_are_not() => Assert.Equal(["Łódź Київ Αθήνα ﬁ ẞ №"], Document("Łódź Київ Αθήνα ﬁ ẞ №").Read().Lines(1));

    [Fact]
    public void Two_blocks_with_one_name_are_refused() => Assert.Equal(DocumentRejection.WrongLink, Document(new Paragraph("a") { Id = "x" }, new Paragraph("b") { Id = "x" }).Refuse());

    [Fact]
    public void Too_many_pages_are_refused() => Assert.Equal(DocumentRejection.TooManyPages, (Document(Lines("a", 100)) with { Page = Small(4) }).Refuse(new() { MaxPages = 10 }));

    [Fact]
    public void Too_much_for_a_QR_code_is_refused() => Assert.Equal(DocumentRejection.TooMuchForQrCode, Document(new QrCode(new string('ą', 1500))).Refuse());

    [Fact]
    public void A_few_blocks_that_stand_for_very_many_are_refused_quickly()
    {
        // Every level holds the one below it twice: fifty objects, and a thousand million million blocks.
        Block twice = "a", table = "a", row = "a";
        Inline link = "a", nothing = "";
        for (var i = 0; i < 50; i++) twice = new Column(twice, twice);
        for (var i = 0; i < 50; i++) table = new Table(Width.Auto, Width.Auto) { Rows = [new(table, table)] };
        for (var i = 0; i < 50; i++) row = new Row(new RowItem(row, Width.Auto), new RowItem(row, Width.Auto));
        for (var i = 0; i < 30; i++) (link, nothing) = (new Link("#a", link, link), new Link("#a", nothing, nothing));
        foreach (var block in new[] { twice, table, row, new Heading(1, link), new Paragraph(nothing) }) Assert.Equal(DocumentRejection.TooMuchWork, Document(block).Refuse(new() { MaxPages = 100 }));
        Assert.Equal(DocumentRejection.TooMuchWork, Document(new Table(Width.Auto) { Rows = [.. Enumerable.Repeat(new TableRow(new string('a', 5000)), 1000)] }).Refuse(new() { MaxPages = 100 }));
        foreach (var none in new[] { 0, -1 }) Assert.Equal(DocumentRejection.TooManyPages, Document("a").Refuse(new() { MaxPages = none }));
    }

    [Fact]
    public void Numbers_out_of_place_are_refused_where_widths_follow_contents_too()
    {
        foreach (var wrong in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -100, 1e300 })
        {
            Block[] blocks =
            [
                new Frame("a") { Width = wrong }, new Rule(new(1, Colour.Black)) { Width = wrong }, new QrCode("a") { Size = wrong }, new List("a") { Indent = wrong }, new Row("a", "b") { Gap = wrong },
                new Table(wrong) { Rows = [new("a")] }, new Row(new RowItem("a", wrong)), new Paragraph("a") { FirstLineIndent = wrong }, new Frame("a") { Padding = wrong },
            ];
            foreach (var block in blocks)
                foreach (var around in new Block[] { new Row(new RowItem(block, Width.Auto), new RowItem("b", Width.Auto)), new Row(new RowItem(block, Width.Auto), "b"), new Table(Width.Auto, Width.Share()) { Rows = [new(block, "b")] } })
                    Assert.True(Document(around).ToPdf() is PdfResult.Rejected { Reason: DocumentRejection.WrongNumber or DocumentRejection.TooLarge }, $"{wrong}: {block}");
            Assert.Equal(DocumentRejection.WrongNumber, Document(new Table(100) { Rows = [new("a"), new("b") { LineAbove = new(wrong, Colour.Black) }] }).Refuse());
        }
        Assert.Equal(DocumentRejection.WrongNumber, Document(new List("a", "b") { Start = int.MaxValue }).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new QrCode("a") { Correction = (QrCorrection)4 }).Refuse());
    }

    [Fact]
    public void Work_can_be_stopped()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => Document("a").ToPdf(ct: source.Token));
    }

    [Fact]
    public void Nested_tables_that_follow_their_contents_do_not_take_forever()
    {
        // Each level is measured and then laid out; without care that doubles with every level.
        Block nested = "a";
        for (var i = 0; i < 14; i++) nested = new Table(Width.Auto) { Rows = [new(nested)], Padding = 1 };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Document(nested).Print();
        Assert.True(clock.Elapsed < Patience(5), clock.Elapsed.ToString());
    }

    [Fact]
    public void Random_documents_print_or_are_refused()
    {
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        var printed = 0;
        Parallel.For(0, 1500, seed =>
        {
            var (document, words) = Any(seed, picture);
            if (document.ToPdf(new() { MaxPages = 300 }) is not PdfResult.Done done) return;
            var file = new PrintedFile(done.Bytes);
            Interlocked.Increment(ref printed);
            // No text is lost or doubled: all the letters of all the words come out, though not in order, because rows go on side by side.
            var pages = Enumerable.Range(1, done.Pages).Select(file.Text).ToArray();
            static string Letters(IEnumerable<string> texts) => string.Concat(texts.SelectMany(text => text).Where(ch => ch is >= 'a' and <= 'z').Order());
            Assert.True(Letters(words) == Letters(pages.SelectMany(page => page).Select(piece => piece.Text)), $"seed {seed}: {words.Count} words did not come out the same");
            // Read aloud, they come in the very order of the document, whatever pages and columns they stand in.
            var read = new PrintedFile((document with { Title = "t", Language = document.Language ?? "en" }).Print(new() { MaxPages = 300, Accessible = true }).Bytes);
            Assert.Equal(done.Pages, read.Pages.Count);
            Assert.Equal(string.Join(' ', words), string.Join(' ', read.Structure().Text.Split([' ', '\u00A0', '\u2007', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.', '–', 'H', 'I', 'V', 'X', 'L', 'C', 'D', 'M'], StringSplitOptions.RemoveEmptyEntries)));
            foreach (var page in pages)
            {
                var pieces = page.Where(piece => piece.Text.AsSpan().Trim().Length > 0).Select(piece => (piece.X, piece.Top, piece.Size, piece.Text, End: piece.X + piece.Width - (piece.Text.Length - piece.Text.TrimEnd().Length) * 0.278 * piece.Size)).ToArray();
                for (var i = 0; i < pieces.Length; i++)
                {
                    var one = pieces[i];
                    Assert.True(one.X > -0.02 && one.End < document.Page.Width + 0.02 && one.Top - 0.7 * one.Size > -0.02 && one.Top < document.Page.Height + 0.02, $"seed {seed}: {one} is not on the page");
                    for (var j = 0; j < i; j++)
                    {
                        var other = pieces[j];
                        var apart = one.X >= other.End - 0.05 || other.X >= one.End - 0.05 || one.Top - 0.6 * one.Size >= other.Top || other.Top - 0.6 * other.Size >= one.Top;
                        Assert.True(apart, $"seed {seed}: {one} lies on {other}");
                    }
                }
            }
        });
        Assert.True(printed > 700, $"Only {printed} were printed.");
    }

    [ThreadStatic]
    private static List<string>? _words;

    /// <summary>A document of anything in anything, and its words.</summary>
    internal static (Document Document, List<string> Words) Any(int seed, Picture picture)
    {
        _words = [];
        var random = new Random(seed);
        var document = Document([.. Enumerable.Range(0, random.Next(1, 12)).Select(_ => Any(random, 0, picture)), new Spacer(0) { Id = "end" }]) with
        {
            Language = random.Next(2) == 0 ? "pl" : null,
            Page = new() { Width = random.Next(60, 500), Height = random.Next(60, 500), Margins = random.Next(0, 25), Header = random.Next(3) == 0 ? new Paragraph(new PageNumber(), " ", new Text("H H", new() { Size = 20 })) : null, Footer = random.Next(3) == 0 ? new Paragraph(new PageNumber(), "/", new PageCount()) : null },
        };
        return (document with
        {
            HeadingSpaces = random.Next(2) == 0 ? [new(random.Next(0, 9), random.Next(0, 5)), new(random.Next(0, 5))] : [],
            Page = document.Page with
            {
                Margins = random.Next(3) == 0 ? new(random.Next(0, 25), 9, random.Next(0, 25), 9) : document.Page.Margins,
                Mirrored = random.Next(2) == 0,
                Numbers = random.Next(2) == 0 ? NumberStyle.Arabic : NumberStyle.UpperRoman,
                FirstNumber = random.Next(3) == 0 ? random.Next(1, 100) : null,
                EvenFooter = random.Next(4) == 0 ? new Paragraph(new PageNumber(), new Text("H", TextStyle.Superscript), new Text("H", TextStyle.Subscript)) : null,
            },
        }, _words);
    }

    private static string Words(Random random) => string.Concat(Enumerable.Range(0, random.Next(0, 30)).Select(_ =>
    {
        _words!.Add("q" + Convert.ToString(_words.Count + 1, 8).Aggregate("", (word, digit) => word + (char)('a' + digit - '0')));
        return _words[^1] + (random.Next(10) == 0 ? "\n" : " ");
    }));

    private static Block Any(Random random, int depth, Picture picture)
    {
        var kind = random.Next(depth > 3 ? 5 : 14);
        Block Inside() => Any(random, depth + 1, picture);
        Block[] Some() => [.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => Inside())];
        Width Wide() => random.Next(3) switch { 0 => Width.Auto, 1 => Width.Share(random.Next(1, 4)), _ => random.Next(10, 80) };
        Block block = kind switch
        {
            0 => new Paragraph(new Text(Words(random), new() { Unbroken = random.Next(4) == 0 }), new Leader(random.Next(2) == 0 ? '.' : ' '), new PageOf("end")) { Align = (Align)random.Next(4), LinesTogether = random.Next(1, 4) },
            1 => new Paragraph(random.Next(5) == 0 ? [new Text(Words(random)), new Footnote(Words(random))] : random.Next(6) == 0 ? [new Text(Words(random)), random.Next(3) == 0 ? new InlineImage(picture, random.Next(-3, 20)) { Width = random.Next(1, 60), Description = random.Next(2) == 0 ? "" : "9" } : new InlineDrawing(new Drawing(random.Next(1, 30), random.Next(1, 40), new Shape.Ellipse(5, 5, 5, 5) { Fill = Colour.Black }) { Description = random.Next(2) == 0 ? "" : "9" }, random.Next(-3, 20))] : [new Text(Words(random))]) { Align = (Align)random.Next(4), LinesTogether = random.Next(1, 4), FirstLineIndent = random.Next(3) == 0 ? 8 : 0 },
            2 => new Rule(new(random.Next(1, 4), Colour.Black)),
            3 => new Spacer(random.Next(0, 60)),
            4 => new Image(picture) { Width = random.Next(1, 90), Description = random.Next(2) == 0 ? "" : "7" },
            5 => new Heading(random.Next(1, 7), Words(random)),
            6 => new Column(Some()) { Gap = random.Next(0, 5) },
            7 => new Row([.. Some().Select(item => new RowItem(item, Wide()))]) { Gap = random.Next(0, 5), Align = (VerticalAlign)random.Next(3) },
            8 => new Frame(Inside()) { Padding = random.Next(0, 9), Border = random.Next(2) == 0 ? new(1, Colour.Black) : null, CornerRadius = random.Next(0, 9), Background = random.Next(2) == 0 ? Colour.Grey(200) : null, MinHeight = random.Next(0, 40) },
            9 => new List(Some()) { Marker = random.Next(2) == 0 ? List.Numbers : null, Indent = random.Next(0, 20) },
            10 => MakeTable(),
            11 => new Drawing(random.Next(1, 90), random.Next(1, 90), new Shape.Ellipse(5, 5, 5, 5) { Fill = Colour.Black }) { Width = random.Next(3) == 0 ? random.Next(1, 90) : null, Description = random.Next(2) == 0 ? "" : "8" },
            12 => new MultiColumn(random.Next(1, 4), Some()) { Gap = random.Next(0, 5), ColumnGap = random.Next(0, 9), Line = random.Next(2) == 0 ? new(1, Colour.Black) : null },
            _ => new Barcode("1234") { ModuleWidth = 0.5, Height = random.Next(1, 40), ShowText = false },
        };
        if (random.Next(15) == 0) block = new FirstThatFits(block with { KeepTogether = true }, block, block) { MaxHeight = random.Next(2) == 0 ? random.Next(0, 90) : null };
        return block with { LinesBefore = random.Next(6) == 0 ? random.Next(1, 4) : 0, KeepWithNext = random.Next(4) == 0, KeepTogether = random.Next(4) == 0, SpaceBefore = random.Next(3) == 0 ? 5 : 0, SpaceAfter = random.Next(3) == 0 ? 5 : 0 };

        Table MakeTable()
        {
            int columns = random.Next(1, 4), rows = random.Next(0, 5);
            var joined = columns > 1 && random.Next(3) == 0; // two rows each, in the first column
            return new(Enumerable.Range(0, columns).Select(_ => new TableColumn(Wide(), (Align)random.Next(4)) { LineUpAt = random.Next(4) == 0 ? '1' : null }).ToArray())
            {
                Padding = random.Next(0, 5),
                Header = random.Next(2) == 0 ? [new([.. Enumerable.Range(0, columns).Select(_ => (Cell)"H")])] : [],
                RowLine = random.Next(2) == 0 ? new(1, Colour.Black) : null,
                Rows = [.. Enumerable.Range(0, rows).Select(row => new TableRow([.. Enumerable.Range(0, columns).Skip(joined ? row % 2 : 0).Select(column => new Cell(Inside()) { Rows = joined && column == 0 && row + 1 < rows ? 2 : 1 })]) { KeepWithNext = random.Next(4) == 0 })],
            };
        }
    }

    [Fact]
    public void A_refusal_says_where_the_mistake_is()
    {
        static string? Where(Document document) => Assert.IsType<PdfResult.Rejected>(document.ToPdf()).Where;
        var table = new Table(Width.Auto, Width.Share()) { Rows = [new("a", "b"), new(new Cell("c"), new Cell(new Frame(new List("x", "漢"))))] };
        Assert.Equal("Body[1].Blocks[2].Rows[1].Cells[1].Items[1]", Where(Document("a", new Column("b", "c", table))));
        Assert.Equal("Body[0].Items[1]", Where(Document(new Row("a", new Paragraph("b") { SpaceBefore = -1 }))));
        Assert.Equal("Body[0].Items[1]", Where(Document(new Row(new RowItem("a", Width.Auto), new RowItem("漢", Width.Auto)))));
        Assert.Equal("Page.Footer.Blocks[0]", Where(Document("a") with { Page = new() { Footer = new Column("漢") } }));
        Assert.Equal("Body[1].Page.Header", Where(Document("a", new PageBreak(new() { Header = "漢" }))));
        Assert.Null(Where(Document("a") with { Page = new() { Margins = 1000 } }));
        var cell = new Cell("ROW"); // the same one twice, and only the second has too little room
        Assert.Equal("Body[0].Rows[0].Cells[1]", Where(Document(new Table(50, 5) { Padding = 0, Rows = [new(cell, cell)] })));
        Assert.Equal("Body[0].Rows[1].Cells[1]", Where(Document(new Table(20, 20, 5) { Padding = 0, Rows = [new(cell with { Columns = 3, Content = null }), new(cell with { Columns = 2, Content = null }, cell)] })));
        Assert.Equal("Body[1].Blocks[1]", Where(Document("a", new Column(new Paragraph(new Link("#here", "b")) { Id = "here" }, new Paragraph(new Link("#nowhere", "c"))))));
        Assert.Equal("Page.Footer", Where(Document("a") with { Page = new() { Footer = new Paragraph(new Link("#nowhere", new PageNumber())) } }));
    }

    [Fact]
    public void A_mark_higher_than_the_page_is_refused() =>
        Assert.Equal(DocumentRejection.TooLarge, (Document(new List(new Rule(new(2, Colour.Black)), "a")) with { Page = new() { Width = 200, Height = 28, Margins = 10 } }).Refuse());

    [Fact]
    public void All_mistakes_are_told_at_once()
    {
        var table = new Table(Width.Auto, Width.Share()) { Header = [new("a", "漢")], Rows = [new("漢", new Cell(new List("x", new QrCode("y") { Size = -1 }))), new(new Cell(new Image(null!)), "b")] };
        var refused = Assert.IsType<PdfResult.Rejected>((Document("漢", "fine", new Row("a", new Table(1, 2) { Rows = [new("one")] }), table, new Column(new Paragraph("b") { SpaceBefore = -1 }, new PageBreak())) with { Language = null }).ToPdf(new() { Accessible = true }));
        Assert.Equal(["Title", "Language", "Body[0]", "Body[2].Items[1]", "Body[3].Header[0].Cells[1]", "Body[3].Rows[0].Cells[0]", "Body[3].Rows[0].Cells[1].Items[1]", "Body[3].Rows[1].Cells[0]", "Body[4].Blocks[0]", "Body[4].Blocks[1]"],
            refused.Others.Prepend(refused).Select(one => one.Where));
        Assert.Equal([DocumentRejection.NotAccessible, DocumentRejection.NotAccessible, DocumentRejection.MissingCharacter, DocumentRejection.WrongTable, DocumentRejection.MissingCharacter, DocumentRejection.MissingCharacter, DocumentRejection.WrongNumber, DocumentRejection.Misplaced, DocumentRejection.WrongNumber, DocumentRejection.Misplaced],
            refused.Others.Prepend(refused).Select(one => one.Reason));
        // A document wrong all over is given up soon.
        var many = Assert.IsType<PdfResult.Rejected>(Document([.. Enumerable.Repeat<Block>("漢", 100_000)]).ToPdf());
        Assert.InRange(many.Others.Count, 15, 30);
        Assert.Equal("Body[7]", many.Others[6].Where);
        Assert.Empty(Assert.IsType<PdfResult.Rejected>(Document(new PageBreak(), new Paragraph(new PageNumber())).ToPdf()).Others);
    }

    [Fact]
    public void What_is_not_there_counts_as_empty()
    {
        Document(null!, new Column((Block)null!), new Table(50, 50) { Rows = [new(null!, "a")] }, new Row((RowItem)null!, "a"), new List((Block)null!), new QrCode(null!), new Frame(null!)).Print();
        Assert.Equal(DocumentRejection.Misplaced, Document(new Image(null!)).Refuse());
        Assert.Equal(DocumentRejection.WrongTable, Document(new Table(50) { Rows = [null!] }).Refuse());
    }

    [Fact]
    public void Nothing_left_out_by_a_program_makes_an_exception()
    {
        // What a reader of JSON may leave: any one property, or any one entry of a list, that is null although it should not be.
        var style = new TextStyle { Font = Fonts.Liberation.Serif };
        var document = Document(new Heading(1, "a"), new Paragraph("b", new Link("#x", "c"), new Text("d", style), new InlineDrawing(new(9, 9, new Shape.Ellipse(1, 1, 1, 1) { Fill = Colour.Black }))) { Id = "x", Style = style }, new Row(new RowItem("e", 30), new Column("f")), new Frame("g"),
            new List("h") { Marker = List.Numbers }, new QrCode("i"), new Rule(new(1, Colour.Black)), new Spacer(3), new Barcode("v") { Style = style }, new Drawing(50, 50, new Shape.Label("w", 5, 20) { Style = style }, new Shape.Group(new Shape.Rectangle(1, 1, 9, 9) { Fill = new Paint.Linear(0, 0, 9, 9, new Paint.Stop(0, Colour.Black), new Paint.Stop(1, Colour.White)), Stroke = new Pen(1, Colour.Black) { Dashes = [2, 1] } }, new Shape.Path(Shape.Step.Move(1, 1), Shape.Step.Line(5, 5)) { Stroke = new Pen(1, Colour.Black) }) { Clip = new Shape.Polyline((1, 1), (20, 20), (1, 20)) }), new Image(Picture.Load(PngMaker.Make(2, 8, false, 4, 4, false, new Random(1)).File)),
            new Table(50, Width.Auto) { Header = [new("j", "k")], Rows = [new("l", new Cell("m") { Style = style })] }, new PageBreak(new() { FirstHeader = "n" }), "o") with
        {
            Fallback = [Fonts.Liberation.Mono], Style = style, Title = "p", Language = "pl", Attachments = [new("q.txt", "text/plain", "r"u8) { Description = "s" }],
            Page = new() { Header = "t", Footer = new Paragraph(new PageNumber()), Watermark = new("u") { Style = style }, Background = new Drawing(9, 9, new Shape.Ellipse(4, 4, 4) { Fill = Colour.Grey(240) }), FirstBackground = new Column("v") },
        };
        document.Print();
        int prints = 0, refused = 0;
        foreach (var broken in Without(document).Cast<Document>())
            if (broken.ToPdf() is PdfResult.Done) prints++;
            else refused++;
        Assert.True(prints > 40 && refused > 5, $"{prints} {refused}");
    }

    /// <summary>What a reader of JSON may make of it: the same thing time after time, with something else missing each time.</summary>
    internal static IEnumerable<object> Without(object whole)
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        if (whole is Font or Picture or string or Delegate) yield break;
        foreach (var property in whole.GetType().GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Where(property => !property.PropertyType.IsValueType && property.GetIndexParameters().Length == 0 && property.GetValue(whole) is not null))
        {
            var value = property.GetValue(whole)!;
            var backing = property.DeclaringType!.GetField($"<{property.Name}>k__BackingField", Any)!;
            object With(object? other)
            {
                var copy = whole.GetType().GetMethod("<Clone>$", Any)!.Invoke(whole, null)!;
                backing.SetValue(copy, other);
                return copy;
            }
            if (value is System.Collections.IEnumerable list and not string)
            {
                var items = list.Cast<object>().ToArray();
                for (var i = 0; i < items.Length; i++)
                    foreach (var other in Without(items[i]).Prepend(null!))
                    {
                        var changed = Array.CreateInstance(backing.FieldType.GetGenericArguments()[0], items.Length);
                        for (var j = 0; j < items.Length; j++) changed.SetValue(j == i ? other : items[j], j);
                        yield return With(typeof(Document).Assembly.GetType("Druk.Fixed`1")!.MakeGenericType(backing.FieldType.GetGenericArguments()).GetMethods().First(method => method.Name == "Of" && method.GetParameters().Length == 2).Invoke(null, [changed, null]));
                    }
                continue;
            }
            if (property.SetMethod is not null) yield return With(null);
            foreach (var other in Without(value)) yield return With(other);
        }
    }

    [Fact]
    public void An_unknown_standard_and_half_a_character_in_a_code_are_refused()
    {
        Assert.Equal(DocumentRejection.WrongNumber, Document("a").Refuse(new() { Standard = (PdfStandard)9 }));
        Assert.Equal(DocumentRejection.MissingCharacter, Document(new QrCode("a\uD83D")).Refuse());
        Document(new QrCode("\U0001F600")).Print();
    }

    [Fact]
    public void Blocks_deep_in_one_another_are_divided_quickly()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var wrap in new Func<Block, Block>[] { block => new Column(block), block => new Frame(block), block => new List(block) { Indent = 0, Marker = _ => "" }, block => new Row(block), block => new Table(Width.Share()) { Padding = 0, Rows = [new(block)] } })
            for (var kept = 0; kept < 2; kept++)
            {
                Block deep = Lines("a", 8);
                for (var i = 0; i < 40; i++) deep = wrap(deep) with { KeepTogether = kept == 1, KeepWithNext = kept == 1 };
                (Document(deep, "b") with { Page = Small(3) }).Print();
            }
        Assert.True(clock.Elapsed < Patience(8), clock.Elapsed.ToString());
    }
}
