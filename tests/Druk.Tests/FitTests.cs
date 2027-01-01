using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>What stays together, what is chosen because it fits, and where everything stands.</summary>
public class FitTests
{
    private static double[] Lefts(Row row, params string[] texts)
    {
        var places = (Document(row) with { Page = new() { Width = 420, Height = 400, Margins = 10 }, Gap = 0 }).Read().Text(1).ToDictionary(piece => piece.Text, piece => piece.X - 10);
        return [.. texts.Select(text => places[text])];
    }

    [Fact]
    public void Shares_that_may_not_be_wide_leave_the_room_to_the_others()
    {
        // The first share asks for a word, and in proportion the second would have ten times as much, if it might.
        var words = string.Join(' ', Enumerable.Repeat("word", 20));
        var row = new Row(new RowItem(words, Width.Auto), new RowItem("abcd", Width.Share(1).AtMost(40)), new RowItem("efgh", Width.Share(10).AtMost(50))) { Gap = 0 };
        var lefts = Lefts(row, "abcd", "efgh");
        Assert.Equal(350, lefts[1], 0.1); // the second has its 50, the first is as wide as its word, and the text has all the rest
        Assert.InRange(lefts[0], 320, 335);
    }

    [Fact]
    public void Lines_that_are_left_out_for_certain_ask_for_no_room()
    {
        var row = (string text) => new Row(new RowItem(new Paragraph(text) { MaxLines = 1 }, Width.Auto), new RowItem("x", Width.Share())) { Gap = 0 };
        Assert.InRange(Lefts(row("ab\nand a second line that is a good deal longer"), "x")[0], 15, 40);
        Assert.InRange(Lefts(row("\nabcdefghijklmnopqrstuvwxyz"), "x")[0], 5, 20);
        foreach (var most in new[] { 0, -1 }) Assert.IsType<PdfResult.Rejected>(Document(new Row(new RowItem(new Paragraph("a") { MaxLines = most }, Width.Auto))).ToPdf());
        Assert.IsType<PdfResult.Done>(Document(new Row(new RowItem(new Paragraph("") { MaxLines = 1 }, Width.Auto), "b")).ToPdf());
    }

    [Fact]
    public void The_least_width_counts_more_than_the_most_in_any_order()
    {
        Assert.Equal(200, Width.Points(100).AtLeast(200).AtMost(50).Value);
        Assert.Equal(200, Width.Points(100).AtMost(50).AtLeast(200).Value);
        Assert.Equal(80, Width.Points(100).AtMost(80).Value);
        foreach (var wrong in new[] { double.NaN, double.PositiveInfinity, -1 })
            Assert.IsType<PdfResult.Rejected>(Document(new Row(new RowItem("a", Width.Share()), new RowItem(new Row(new RowItem("b", Width.Auto.AtMost(wrong))), Width.Auto))).ToPdf());
    }

    [Fact]
    public void A_stretched_frame_keeps_its_name()
    {
        var done = Assert.IsType<PdfResult.Done>(Document(new Row(new Frame("a") { Id = "card", Border = new(1, Colour.Black) }, new Spacer(90)) { Align = VerticalAlign.Stretch }).ToPdf());
        Assert.Equal(90, done.Areas["card"][0].Height, 0.01);
    }

    private static readonly Column Signature = new("Yours", new Spacer(10), "Jo") { KeepTogether = true, LinesBefore = 2 };

    /// <summary>The lines of the last page, if there are more pages than one.</summary>
    private static List<string>? Last(Document document)
    {
        var file = document.Read();
        return file.Pages.Count == 1 ? null : file.Lines(file.Pages.Count);
    }

    [Fact]
    public void A_signature_takes_lines_along_whatever_stands_above_it()
    {
        Func<int, Block>[] kinds =
        [
            n => Lines("a", n),
            n => new Column([.. Enumerable.Range(1, n).Select(i => new Paragraph($"a{i}"))]),
            n => new List([.. Enumerable.Range(1, n).Select(i => new Paragraph($"a{i}"))]),
            n => new Table(Width.Auto) { Padding = 0, Rows = [.. Enumerable.Range(1, n).Select(i => new TableRow($"a{i}"))] },
            n => new Frame(new Frame(Lines("a", n))),
            n => new Column(Lines("a", n), new Spacer(0), new Spacer(2)),
        ];
        foreach (var (kind, make) in kinds.Index())
            for (var n = 5; n < 30; n++)
            {
                var last = Last(Document(make(n), Signature) with { Page = Small(8), Gap = 0 });
                if (last is null) continue;
                var texts = last.Select(line => line.TrimStart('•', '–', ' ')).ToList();
                var lines = texts.IndexOf("Yours");
                Assert.True(lines >= 2, $"kind {kind}, {n} lines: {string.Join('|', last)}");
                Assert.Equal([$"a{n - 1}", $"a{n}"], texts[(lines - 2)..lines]);
            }
    }

    [Fact]
    public void Lines_before_go_through_several_blocks_and_give_up_when_there_is_no_way()
    {
        // One line, a picture of nothing, one line: both lines and all between them go along.
        for (var n = 1; n < 12; n++)
            if (Last(Document(Lines("x", n), "one", new Spacer(3), "two", Signature) with { Page = Small(8), Gap = 0 }) is { } last)
                Assert.Contains("one", last);
        // Longer than a page together: it is printed all the same.
        var file = (Document(Lines("a", 6), new Column(Lines("b", 7)) { KeepTogether = true, LinesBefore = 4 }) with { Page = Small(8), Gap = 0 }).Read();
        Assert.Equal(13, Enumerable.Range(1, file.Pages.Count).Sum(page => file.Lines(page).Count));
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph("a") { LinesBefore = -1 }).Refuse());
    }

    [Fact]
    public void What_wants_lines_before_it_gets_them_in_a_frame_too()
    {
        // The frame would begin low on the first page, and the paragraph at its end wants three lines above it, so all of it goes to the next.
        var frame = new Frame(new Column(new Paragraph("a\nb") { LinesTogether = 1 }, new Paragraph("e") { LinesBefore = 3 })) { Border = new(1, Colour.Black) };
        foreach (var height in new[] { 100, 110, 120, 130 })
            Assert.Equal(["1", "2", "3", "4", "5"], (Document(new Paragraph("1\n2\n3\n4\n5"), frame) with { Page = Small(4) with { Height = height, Width = 200 } }).Read().Text(1).Select(piece => piece.Text));
    }

    [Fact]
    public void No_empty_frame_follows_columns_that_hold_everything()
    {
        Paragraph Of(string text, bool with = true) => new(text) { KeepWithNext = with };
        var frame = new Frame(new MultiColumn(2, Of("a\na\na"), Of("b\nb\nb"), Of("c", false))) { Background = Colour.Grey(200), Padding = 0 };
        for (var height = 36; height < 120; height++)
        {
            var file = (Document(frame) with { Page = Small(4) with { Height = height, Width = 200 } }).Read();
            Assert.All(Enumerable.Range(1, file.Pages.Count), page => Assert.NotEmpty(file.Text(page)));
        }
    }

    [Fact]
    public void The_first_variant_that_fits_is_printed()
    {
        Table Of(double size) => new(Width.Auto, Width.Auto) { Padding = 2, Style = new() { Size = size, Unbroken = true }, Rows = [new("1 234 567.89", "9 876 543.21") ] };
        var choice = new FirstThatFits(Of(12), Of(10), Of(6)) { Id = "here" };
        Assert.Equal([12, 10, 6, 6], new[] { 200, 130, 90, 40 }.Select(width => (Document(choice) with { Page = Small(20) with { Width = width + 20 } }).Read().Text(1)[0].Size));
        var name = new FirstThatFits(new Paragraph("A rather long name") { Style = new() { Size = 20 } }, new Paragraph("A rather long name") { Style = new() { Size = 5 }, MaxLines = 1 }) { MaxHeight = 30 };
        Assert.Equal([20, 5], new[] { 200, 100 }.Select(width => (Document(name) with { Page = Small(20) with { Width = width + 20 } }).Read().Text(1)[0].Size));
        // Inside others it asks for the width of the best and can do with that of the least.
        var row = (Document(new Row(new RowItem(name, Width.Auto), new RowItem("x", Width.Share()))) with { Page = Small(20) with { Width = 300 } }).Read();
        Assert.Equal(20, row.Text(1)[0].Size);
        // What was tried and thrown away is not read either.
        var read = (Document(new FirstThatFits(new Table(Width.Auto) { Rows = [new("a"), new("b")] }, new Table(Width.Auto) { Rows = [new("a b")] }) { MaxHeight = 20 }, "end") with { Title = "T", Language = "en" }).Print(new() { Accessible = true });
        Assert.Equal("Document(Table(TR(TD'a b')) P'end')", new PrintedFile(read.Bytes).Structure().ToString());
        var refused = Assert.IsType<PdfResult.Rejected>(Document(new FirstThatFits(new Heading(1, "漢"), "b")).ToPdf());
        Assert.Equal("Body[0].Variants[0]", refused.Where);
        Assert.Equal(DocumentRejection.Misplaced, Document(new FirstThatFits()).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new FirstThatFits("a") { MaxHeight = -1 }).Refuse());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Numbers_stand_with_their_commas_one_under_another(bool auto)
    {
        var table = new Table(new TableColumn(Width.Share()), new TableColumn(auto ? Width.Auto : 90, Align.Right) { LineUpAt = ',' })
        {
            Padding = 3,
            Header = [new("What", "How much")],
            Rows = [new("a", "12"), new("b", "3,5"), new("c", "1 000,125"), new("d", "0,25 kg"), new("e", "7 kg"), new("f", "none"), new(new Cell("g"), new Cell("1,2") { Align = Align.Left }), new("h", new Cell(new Paragraph(new Text("2,75", TextStyle.Strong))))],
        };
        var text = Document(table).Read().Text(1);
        double At(string value) // where the comma of a number is, or where it would be
        {
            var piece = text.Single(piece => piece.Text.Replace('\u00A0', ' ') == value);
            var alone = (Document(new Paragraph(new Text(value.Split(',', ' ') is [_, "000", ..] ? "1 000" : value.Split(',', ' ')[0], new() { Bold = piece.Font.EndsWith("Bold", StringComparison.Ordinal) }))).Read().Text(1)[0]).Width;
            return piece.X + alone;
        }
        var commas = new[] { "12", "3,5", "1 000,125", "0,25 kg", "7 kg", "2,75" }.Select(At).ToArray();
        Assert.All(commas, comma => Assert.Equal(commas[0], comma, 0.35)); // the pieces are measured without the kerning at the comma
        var edge = text.Single(piece => piece.Text == "How much") is var head ? head.X + head.Width : 0;
        Assert.Equal(edge, text.Single(piece => piece.Text.Replace('\u00A0', ' ') == "0,25 kg") is var last ? last.X + last.Width : 0, 0.05);
        Assert.Equal(edge, text.Single(piece => piece.Text == "none") is var none ? none.X + none.Width : 0, 0.05);
    }

    [Fact]
    public void The_result_says_where_blocks_stand()
    {
        var done = (Document(Lines("a", 3), new Column(Lines("b", 10)) { Id = "long" }, new Row(new RowItem("x", 20), new RowItem(new Paragraph("y") { Id = "y" }, 30))) with { Page = Small(6) with { Width = 110 }, Gap = 0 }).Print();
        Assert.Equal([1, 2, 3], done.Areas["long"].Select(area => area.Page));
        Assert.All(done.Areas["long"], area => Assert.Equal((10, 90), (area.Left, area.Width)));
        Assert.Equal(10, done.Areas["long"][1].Top);
        var line = done.Areas["y"][0].Height;
        Assert.Equal(10 * line, done.Areas["long"].Sum(area => area.Height), 1e-6);
        Assert.Equal((30, 30), (done.Areas["y"][0].Left, done.Areas["y"][0].Width));
        Assert.Equal(done.Places["y"], done.Areas["y"][0].Page);
    }

    [Fact]
    public void Cards_side_by_side_end_on_one_line()
    {
        static Frame Card(string text, string id) => new(text) { Id = id, Background = Colour.Grey(200), Padding = 5, CornerRadius = 3 };
        PdfResult.Done Print(VerticalAlign align, Block second, double height = 100) =>
            (Document(new Row(Card("a\na\na", "a"), second) { Align = align, Gap = 10 }) with { Page = Small(1) with { Width = 200, Height = height } }).Print();
        double[] Heights(PdfResult.Done done, string id) => [.. done.Areas[id].Select(area => area.Height)];
        var usual = Print(VerticalAlign.Top, Card("b", "b"));
        var done = Print(VerticalAlign.Stretch, Card("b", "b"));
        Assert.True(Heights(usual, "b")[0] < Heights(usual, "a")[0]);
        Assert.Equal(Heights(usual, "a"), Heights(done, "a"));
        Assert.Equal(Heights(done, "a"), Heights(done, "b"));
        Assert.Equal(new PrintedFile(usual.Bytes).Text(1).Select(piece => (piece.X, piece.Top)), new PrintedFile(done.Bytes).Text(1).Select(piece => (piece.X, piece.Top))); // the text stays where it was
        // The variant that was chosen, a row in a row, and what has no end to see.
        Assert.Equal(Heights(done, "a"), Heights(Print(VerticalAlign.Stretch, new FirstThatFits(Card("b", "b"), "c")), "b"));
        Assert.Equal(new PrintedFile(Print(VerticalAlign.Top, "b").Bytes).Text(1), new PrintedFile(Print(VerticalAlign.Stretch, "b").Bytes).Text(1));
        // On two pages both parts end together as well.
        done = Print(VerticalAlign.Stretch, Card("b\nb", "b"), 45);
        Assert.True(done.Pages > 1);
        Assert.Equal(Heights(done, "a")[0], Heights(done, "b")[0], 1e-6);
        // In the cell of a table.
        done = (Document(new Table(Width.Share(), Width.Share()) { Padding = 4, Rows = [new(new Cell("a\na\na\na") { }, new Cell(Card("b", "b")) { Vertical = VerticalAlign.Stretch })] }) with { Page = Small(9) with { Width = 200 } }).Print();
        var line = Document(new Paragraph("a") { Id = "l" }).Print().Areas["l"][0].Height;
        Assert.Equal(4 * line, Heights(done, "b")[0], 0.01);
    }

    [Fact]
    public void Blocks_can_be_shown()
    {
        var document = Document(new Heading(1, "A"), Lines("a", 30), new Frame(new Row("x", new Image(Picture.FromPixels(1, 1, [0, 0, 0, 255])) { Width = 20 }) { Id = "r" })) with { Page = Small(12) with { Width = 200 }, Title = "T", Language = "en" };
        var (plain, shown) = (document.Print(), document.Print(new() { ShowBlocks = true }));
        Assert.Equal(plain.Pages, shown.Pages);
        Assert.Equal(plain.Areas["r"], shown.Areas["r"]);
        Assert.NotEqual(plain.Bytes, shown.Bytes);
        Assert.Equal(new PrintedFile(plain.Bytes).Lines(2), new PrintedFile(shown.Bytes).Lines(2));
    }

    [Fact]
    public void Blocks_run_through_columns()
    {
        // Seven lines in three columns, and what comes after them stands under the highest.
        var file = (Document("above", new MultiColumn(3, new Paragraph("a\nb\nc\nd\ne\nf\ng")) { ColumnGap = 10 }, "below") with { Gap = 0 }).Read();
        var pieces = file.Text(1).ToDictionary(piece => piece.Text);
        var step = (Document("a").Page.Width - 20 + 10) / 3;
        Assert.Equal([0, 0, 0, 1, 1, 2, 2], "abcdefg".Select(letter => (int)Math.Round((pieces[letter.ToString()].X - pieces["above"].X) / step)));
        Assert.Equal(pieces["a"].Top, pieces["d"].Top);
        Assert.Equal(pieces["a"].Top, pieces["f"].Top);
        Assert.Equal(pieces["c"].Top + LineHeight, pieces["below"].Top, 0.02);
    }

    [Fact]
    public void Columns_go_on_on_the_next_page()
    {
        var page = Small(10);
        var file = (Document(new MultiColumn(2, [.. Enumerable.Range(1, 50).Select(i => new Paragraph($"n{i}"))]) { Line = new(1, Colour.Black) }, "end") with { Page = page, Gap = 0 }).Read();
        Assert.Equal(3, file.Pages.Count);
        Assert.Equal(Enumerable.Range(1, 20).Select(i => $"n{i}"), file.Text(1).Select(piece => piece.Text));
        Assert.Equal(Enumerable.Range(41, 10).Select(i => $"n{i}").Append("end"), file.Text(3).Select(piece => piece.Text));
        var last = file.Text(3);
        Assert.Equal(last[0].Top, last[5].Top); // five and five
        Assert.Equal(last[4].Top + LineHeight, last[10].Top, 0.02);
        // A heading does not stay at the bottom of a column.
        var headed = (Document(new MultiColumn(2, "a\nb\nc\nd\ne", new Heading(1, "H") { Style = new() { Size = 10 } }, "f\ng\nh")) with { Page = page }).Read().Text(1);
        Assert.Equal(headed.Single(piece => piece.Text == "a").Top, headed.Single(piece => piece.Text == "H").Top);
    }

    [Fact]
    public void Only_the_end_of_columns_goes_along_with_what_wants_company()
    {
        // Sixteen lines in two columns fill eight of ten, and the block below is three high and does not want to stand alone.
        var file = (Document(new MultiColumn(2, [.. Enumerable.Range(1, 16).Select(i => new Paragraph($"n{i}"))]), new Paragraph("x\ny\nz") { KeepTogether = true, LinesBefore = 2 }) with { Page = Small(10), Gap = 0 }).Read();
        Assert.Equal(Enumerable.Range(1, 14).Select(i => $"n{i}"), file.Text(1).Select(piece => piece.Text));
        Assert.Equal(["n15", "n16", "x", "y", "z"], file.Text(2).Select(piece => piece.Text));
        // Of blocks that stay together the last one goes.
        Block Part(string name) => new Paragraph($"{name}1\n{name}2\n{name}3") { KeepTogether = true };
        file = (Document(new MultiColumn(2, Part("a"), Part("b"), Part("c")), new Paragraph("x\ny\nz\nq\nr") { KeepTogether = true, LinesBefore = 1 }) with { Page = Small(10), Gap = 0 }).Read();
        Assert.Equal(["a1", "a2", "a3", "b1", "b2", "b3"], file.Text(1).Select(piece => piece.Text));
        Assert.Equal("c1", file.Text(2)[0].Text);
    }

    [Fact]
    public void Columns_say_what_they_cannot_do()
    {
        Assert.Equal(DocumentRejection.WrongNumber, Document(new MultiColumn(0, "a")).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new MultiColumn(2, "a") { ColumnGap = double.NaN }).Refuse());
        Assert.Equal(DocumentRejection.Misplaced, Document(new MultiColumn(2, new Frame(new MultiColumn(2, "a")))).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, Document(new MultiColumn(20, "a") { ColumnGap = 100 }).Refuse());
        Assert.Equal("Body[0].Blocks[1]", Assert.IsType<PdfResult.Rejected>(Document(new MultiColumn(2, "a", "漢")).ToPdf()).Where);
        Document(new MultiColumn(2), new MultiColumn(1, "a"), new MultiColumn(3, new Spacer(10))).Print();
        // In a column of a table with a width of its own they take what they need.
        Assert.Contains("aaa bbb", Document(new Table(Width.Auto, Width.Share()) { Rows = [new(new MultiColumn(2, "aaa bbb", "ccc"), "x")] }).Read().Lines(1)[0]);
    }

    [Fact]
    public void A_long_text_in_columns_takes_little_longer()
    {
        var text = string.Concat(Enumerable.Repeat("some words of a long text ", 40));
        var blocks = Enumerable.Range(0, 5000).Select(_ => (Block)text).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pages = Document(blocks).Print().Pages;
        var plain = watch.Elapsed;
        watch.Restart();
        Assert.InRange(Document(new MultiColumn(2, blocks) { ColumnGap = 10 }).Print().Pages, pages * 0.9, pages * 1.3);
        Assert.True(watch.Elapsed < plain * 4 + TimeSpan.FromSeconds(1), $"{watch.Elapsed} against {plain}");
    }

    [Fact]
    public void One_inline_works_where_a_block_a_cell_or_a_part_of_a_row_is_wanted()
    {
        var strong = new Text("ab", TextStyle.Strong);
        var short_ = new Document { Font = Liberation.Sans, Body = [strong, new Row(strong, new RowItem(strong, 50)), new Table(50, 50) { Rows = [new(strong, new Cell(strong))] }, new Column(strong, "c")] };
        var long_ = short_ with { Body = [new Paragraph(strong), new Row(new Paragraph(strong), new RowItem(new Paragraph(strong), 50)), new Table(50, 50) { Rows = [new(new Paragraph(strong), new Cell(new Paragraph(strong)))] }, new Column(new Paragraph(strong), "c")] };
        Assert.Equal(Assert.IsType<PdfResult.Done>(long_.ToPdf()).Bytes, Assert.IsType<PdfResult.Done>(short_.ToPdf()).Bytes);
        Assert.IsType<PdfResult.Done>((short_ with { Body = [(Inline)null!, "c"] }).ToPdf());
    }
}
