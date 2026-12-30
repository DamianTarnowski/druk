using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>What stays together, what is chosen because it fits, and where everything stands.</summary>
public class FitTests
{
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
        Assert.Equal(PdfRejection.WrongNumber, Document(new Paragraph("a") { LinesBefore = -1 }).Refuse());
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
        Assert.Equal(PdfRejection.Misplaced, Document(new FirstThatFits()).Refuse());
        Assert.Equal(PdfRejection.WrongNumber, Document(new FirstThatFits("a") { MaxHeight = -1 }).Refuse());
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
    public void Blocks_can_be_shown()
    {
        var document = Document(new Heading(1, "A"), Lines("a", 30), new Frame(new Row("x", new Image(Picture.FromPixels(1, 1, [0, 0, 0, 255])) { Width = 20 }) { Id = "r" })) with { Page = Small(12) with { Width = 200 }, Title = "T", Language = "en" };
        var (plain, shown) = (document.Print(), document.Print(new() { ShowBlocks = true }));
        Assert.Equal(plain.Pages, shown.Pages);
        Assert.Equal(plain.Areas["r"], shown.Areas["r"]);
        Assert.NotEqual(plain.Bytes, shown.Bytes);
        Assert.Equal(new PrintedFile(plain.Bytes).Lines(2), new PrintedFile(shown.Bytes).Lines(2));
    }
}
