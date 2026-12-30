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
            foreach (var block in blocks) Assert.True(Document(block).ToPdf() is PdfResult.Rejected { Reason: PdfRejection.WrongNumber or PdfRejection.TooLarge }, $"{wrong}: {block}");
            foreach (var page in new PageSetup[] { new() { Width = wrong }, new() { Height = wrong }, new() { Margins = wrong }, new() { Gap = wrong }, new() { Watermark = new("a") { Angle = wrong == -1 ? 1000 : wrong } } })
                Assert.True((Document("a") with { Page = page }).ToPdf() is PdfResult.Rejected { Reason: PdfRejection.WrongNumber or PdfRejection.TooLarge }, $"{wrong}: {page}");
        }
        Assert.Equal(PdfRejection.WrongNumber, Document(new Paragraph("a") { Style = new() { Colour = new(0, 0, 0, 2) } }).Refuse());
        Assert.Equal(PdfRejection.WrongNumber, Document(new Paragraph("a") { Style = new() { Colour = new(0, 0, 0, double.NaN) } }).Refuse());
    }

    [Fact]
    public void Things_that_cannot_fit_are_refused()
    {
        Assert.Equal(PdfRejection.TooLarge, (Document("a") with { Page = Small(1) with { Height = 25 } }).Refuse());
        Assert.Equal(PdfRejection.TooLarge, Document(new Frame("a") { Padding = 300 }).Refuse());
        Assert.Equal(PdfRejection.TooLarge, (Document(new QrCode("a") { Size = 100 }) with { Page = Small(3) }).Refuse());
        Assert.Equal(PdfRejection.TooLarge, (Document("a") with { Page = Small(3) with { Header = Lines("h", 5) } }).Refuse());
    }

    [Fact]
    public void Blocks_out_of_place_are_refused()
    {
        Assert.Equal(PdfRejection.Misplaced, Document(new Column(new PageBreak())).Refuse());
        Block deep = "a";
        for (var i = 0; i < 1000; i++) deep = new Column(deep);
        Assert.Equal(PdfRejection.Misplaced, Document(deep).Refuse());
        Block row = "a";
        for (var i = 0; i < 1000; i++) row = new Table(Width.Auto) { Rows = [new(row)] };
        Assert.Equal(PdfRejection.Misplaced, Document(row).Refuse());
        Inline link = "a";
        for (var i = 0; i < 1000; i++) link = new Link("https://example.com", link);
        Assert.Equal(PdfRejection.Misplaced, Document(new Paragraph(link)).Refuse());
    }

    [Fact]
    public void Two_blocks_with_one_name_are_refused() => Assert.Equal(PdfRejection.WrongLink, Document(new Paragraph("a") { Id = "x" }, new Paragraph("b") { Id = "x" }).Refuse());

    [Fact]
    public void Too_many_pages_are_refused() => Assert.Equal(PdfRejection.TooManyPages, (Document(Lines("a", 100)) with { Page = Small(4) }).Refuse(new() { MaxPages = 10 }));

    [Fact]
    public void Too_much_for_a_QR_code_is_refused() => Assert.Equal(PdfRejection.TooMuchForQrCode, Document(new QrCode(new string('ą', 1500))).Refuse());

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
        foreach (var block in new[] { twice, table, row, new Heading(1, link), new Paragraph(nothing) }) Assert.Equal(PdfRejection.TooManyPages, Document(block).Refuse(new() { MaxPages = 100 }));
        Assert.Equal(PdfRejection.TooManyPages, Document(new Table(Width.Auto) { Rows = [.. Enumerable.Repeat(new TableRow(new string('a', 5000)), 1000)] }).Refuse(new() { MaxPages = 100 }));
        foreach (var none in new[] { 0, -1 }) Assert.Equal(PdfRejection.TooManyPages, Document("a").Refuse(new() { MaxPages = none }));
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
                    Assert.True(Document(around).ToPdf() is PdfResult.Rejected { Reason: PdfRejection.WrongNumber or PdfRejection.TooLarge }, $"{wrong}: {block}");
            Assert.Equal(PdfRejection.WrongNumber, Document(new Table(100) { Rows = [new("a"), new("b") { LineAbove = new(wrong, Colour.Black) }] }).Refuse());
        }
        Assert.Equal(PdfRejection.WrongNumber, Document(new List("a", "b") { Start = int.MaxValue }).Refuse());
        Assert.Equal(PdfRejection.WrongNumber, Document(new QrCode("a") { Correction = (QrCorrection)4 }).Refuse());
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
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    }

    [Fact]
    public void Random_documents_print_or_are_refused()
    {
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        Parallel.For(0, 1500, seed =>
        {
            _words = 0;
            var random = new Random(seed);
            var document = Document([.. Enumerable.Range(0, random.Next(1, 12)).Select(_ => Any(random, 0, picture))]) with
            {
                Language = random.Next(2) == 0 ? "pl" : null,
                Page = new() { Width = random.Next(60, 500), Height = random.Next(60, 500), Margins = random.Next(0, 25), Header = random.Next(3) == 0 ? new Paragraph("h") : null, Footer = random.Next(3) == 0 ? new Paragraph(new PageNumber()) : null },
            };
            if (document.ToPdf(new() { MaxPages = 300 }) is not PdfResult.Done done) return;
            var file = new PrintedFile(done.Bytes);
            // No text is lost or doubled. Numbers of all the words come out, though not in order, because rows go on side by side.
            var text = string.Concat(Enumerable.Range(1, done.Pages).SelectMany(page => file.Text(page)).Select(piece => piece.Text));
            Assert.True(_words == text.Count(ch => ch == 'q'), $"seed {seed}: {_words} words, {text.Count(ch => ch == 'q')} printed");
        });
    }

    [ThreadStatic]
    private static int _words;

    private static string Words(Random random) => string.Concat(Enumerable.Range(0, random.Next(0, 30)).Select(_ => $"q{++_words}" + (random.Next(10) == 0 ? "\n" : " ")));

    private static Block Any(Random random, int depth, Picture picture)
    {
        var kind = random.Next(depth > 3 ? 5 : 11);
        Block Inside() => Any(random, depth + 1, picture);
        Block[] Some() => [.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => Inside())];
        Width Wide() => random.Next(3) switch { 0 => Width.Auto, 1 => Width.Share(random.Next(1, 4)), _ => random.Next(10, 80) };
        Block block = kind switch
        {
            0 or 1 => new Paragraph(Words(random)) { Align = (Align)random.Next(4), LinesTogether = random.Next(1, 4), FirstLineIndent = random.Next(3) == 0 ? 8 : 0 },
            2 => new Rule(new(random.Next(1, 4), Colour.Black)),
            3 => new Spacer(random.Next(0, 60)),
            4 => new Image(picture) { Width = random.Next(1, 90) },
            5 => new Heading(random.Next(1, 7), Words(random)),
            6 => new Column(Some()) { Gap = random.Next(0, 5) },
            7 => new Row([.. Some().Select(item => new RowItem(item, Wide()))]) { Gap = random.Next(0, 5), Align = (VerticalAlign)random.Next(3) },
            8 => new Frame(Inside()) { Padding = random.Next(0, 9), Border = random.Next(2) == 0 ? new(1, Colour.Black) : null, CornerRadius = random.Next(0, 9), Background = random.Next(2) == 0 ? Colour.Grey(200) : null, MinHeight = random.Next(0, 40) },
            9 => new List(Some()) { Marker = random.Next(2) == 0 ? List.Numbers : null, Indent = random.Next(0, 20) },
            _ => MakeTable(),
        };
        return block with { KeepWithNext = random.Next(4) == 0, KeepTogether = random.Next(4) == 0, SpaceBefore = random.Next(3) == 0 ? 5 : 0, SpaceAfter = random.Next(3) == 0 ? 5 : 0 };

        Table MakeTable()
        {
            var columns = random.Next(1, 4);
            return new(Enumerable.Range(0, columns).Select(_ => new TableColumn(Wide(), (Align)random.Next(4))).ToArray())
            {
                Padding = random.Next(0, 5),
                Header = random.Next(2) == 0 ? [new([.. Enumerable.Range(0, columns).Select(_ => (Cell)"H")])] : [],
                RowLine = random.Next(2) == 0 ? new(1, Colour.Black) : null,
                Rows = [.. Enumerable.Range(0, random.Next(0, 5)).Select(_ => new TableRow([.. Enumerable.Range(0, columns).Select(_ => new Cell(Inside()))]) { KeepWithNext = random.Next(4) == 0 })],
            };
        }
    }
}
