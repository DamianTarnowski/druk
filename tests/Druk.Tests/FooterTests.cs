using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Rows at the bottom of a table on every page.</summary>
public class FooterTests
{
    private static readonly int[] Prices = [.. Enumerable.Range(1, 40).Select(i => i * 10)];

    private static Table Sums => new(Width.Share(), new(60, Align.Right))
    {
        Padding = 0,
        Header = [new("what", "price")],
        Rows = [.. Prices.Select((price, i) => new TableRow($"row{i + 1}:", $"{price}"))],
        Footer = part =>
        [
            new("page:", $"{Prices[part.Rows].Sum()}"),
            new("before:", $"{Prices[part.Before].Sum()}"),
            new(part.IsLast ? "TOTAL:" : "sofar:", $"{Prices[part.SoFar].Sum()}"),
        ],
    };

    private static List<List<string>> Pages(Document document)
    {
        var file = document.Read();
        return [.. Enumerable.Range(1, file.Pages.Count).Select(page => file.Lines(page).ConvertAll(line => line.Replace(" ", "")))];
    }

    [Theory]
    [InlineData(100)]
    [InlineData(151.3)]
    [InlineData(333)]
    [InlineData(2000)]
    public void Every_page_adds_up_and_carries_what_was_before(double height)
    {
        var (carried, rows) = (0, 0);
        var pages = Pages(Document(Sums) with { Page = Small(0) with { Height = height } });
        for (var i = 0; i < pages.Count; i++)
        {
            var prices = pages[i].Where(line => line.StartsWith("row", StringComparison.Ordinal)).Select(line => int.Parse(line.Split(':')[^1])).ToArray();
            Assert.NotEmpty(prices);
            Assert.Equal(["whatprice", .. pages[i].Skip(1).Take(prices.Length), $"page:{prices.Sum()}", $"before:{carried}", $"{(i == pages.Count - 1 ? "TOTAL" : "sofar")}:{carried + prices.Sum()}"], pages[i]);
            carried += prices.Sum();
            rows += prices.Length;
        }
        Assert.Equal((40, 8200), (rows, carried));
    }

    [Fact]
    public void Pages_are_as_full_as_the_footer_lets_them()
    {
        var table = Sums;
        double One(int rows) => ((PdfResult.Done)(Document(new Table([.. table.Columns]) { Padding = 0, Rows = [.. table.Rows.Take(rows)], Id = "t" }) with { Page = Small(100) }).ToPdf()).Areas["t"][0].Height;
        var line = One(2) - One(1);
        // Room for the header, seven rows and three rows of footer.
        Assert.Equal(7, Pages(Document(Sums) with { Page = Small(0) with { Height = 20 + 11 * line + 0.5 } })[0].Count(row => row.StartsWith("row", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_end_of_a_table_may_have_a_higher_footer_and_then_a_row_goes_along()
    {
        var table = Sums with { Header = [], Rows = [.. Sums.Rows.Take(4)], Footer = part => part.IsLast ? [new("a", "1"), new("b", "2"), new("c", "3")] : [new("goes on", "")] };
        var height = 20 + 5.5 * (Document(new Paragraph("a") { Id = "p" }).Print().Areas["p"][0].Height);
        Assert.Equal([["row1:10", "row2:20", "row3:30", "goeson"], ["row4:40", "a1", "b2", "c3"]], Pages(Document(table) with { Page = Small(0) with { Height = height } }));
    }

    [Fact]
    public void A_row_on_two_pages_counts_once()
    {
        var parts = new List<TablePart>();
        var table = new Table(Width.Share()) { Padding = 0, Rows = [new("a"), new(string.Join('\n', Enumerable.Repeat("b", 30))), new("c")], Footer = part => { parts.Add(part); return [new($"{part.First}-{part.End}{(part.IsLast ? "!" : "")}")]; } };
        var ends = Pages(Document(table) with { Page = Small(15) }).ConvertAll(page => page[^1]);
        Assert.True(ends.Count > 3);
        Assert.Equal("0-", ends[0][..2]);
        Assert.Equal("3!", ends[^1][^2..]);
        for (var i = 1; i < ends.Count; i++) Assert.Equal(ends[i - 1].Split('-')[1], ends[i].Split('-')[0]);
    }

    [Fact]
    public void The_footer_stands_apart_as_it_is_told()
    {
        var file = (Document(Sums with { Rows = [.. Sums.Rows.Take(2)], FooterLine = new(1, Colour.Black), FooterBackground = Colour.Grey(200), Outline = new(1, Colour.Black) })).Read();
        Assert.NotEmpty(file.Lines(1));
        Assert.Equal([["page:0", "before:0", "TOTAL:0"]], Pages(Document(Sums with { Header = [], Rows = [], Footer = part => Sums.Footer!(part) })));
        Assert.Equal(["a"], (Document(new Table(Width.Share()) { Rows = [new("a")], Footer = _ => [] })).Read().Lines(1));
        Assert.Equal(["a"], (Document(new Table(Width.Share()) { Rows = [new("a")], Footer = _ => null! })).Read().Lines(1));
    }

    [Fact]
    public void Numbers_in_the_footer_stand_under_the_others()
    {
        var table = new Table(Width.Share(), new(100) { LineUpAt = ',' }) { Rows = [new("a", "1,5"), new("b", "10,125")], Footer = _ => [new("all", "11,625"), new("rounded", "12")] };
        var pieces = Document(table).Read().Text(1).Where(piece => piece.Text.Length > 0 && char.IsAsciiDigit(piece.Text[0])).Select(piece => piece.X + piece.Width).ToArray();
        Assert.Equal(4, pieces.Length);
        Assert.Equal(pieces[1], pieces[2], 0.5);
        Assert.True(pieces[0] < pieces[1] - 5 && pieces[3] < pieces[0]);
    }

    [Fact]
    public void Those_who_hear_it_are_told_only_the_end()
    {
        var document = Document(Sums) with { Page = Small(15), Title = "T", Language = "en" };
        var said = new PrintedFile(document.Print(new() { Accessible = true }).Bytes).Structure();
        Assert.Single(said.All, element => element.Kind == "TFoot");
        Assert.Contains("TOTAL", said.Text);
        Assert.DoesNotContain("sofar", said.Text);
        Assert.Equal(1, said.All.Count(element => element.Kind == "THead"));
    }

    [Fact]
    public void A_mistake_in_the_footer_is_found()
    {
        PdfResult.Rejected Refused(Func<TablePart, IReadOnlyList<TableRow>> footer) => Assert.IsType<PdfResult.Rejected>((Document("x", Sums with { Footer = footer }) with { Page = Small(15) }).ToPdf());
        Assert.Equal("Body[1].Footer[0].Cells[1]", Refused(_ => [new("a", "漢")]).Where);
        Assert.Equal((DocumentRejection.WrongTable, "Body[1]"), (Refused(_ => [new("a")]).Reason, Refused(_ => [new("a")]).Where));
        Assert.Equal("Body[1].Footer[0].Cells[1]", Refused(part => [new("a", part.First > 0 ? "漢" : "b")]).Where); // not seen before the pages are divided
        Assert.Equal(DocumentRejection.WrongTable, Refused(_ => [null!]).Reason);
        Assert.Equal(DocumentRejection.TooLarge, Refused(_ => [.. Enumerable.Repeat(new TableRow("a", "b"), 30)]).Reason);
    }

    [Fact]
    public void A_name_in_the_footer_is_that_of_the_last_one()
    {
        var done = (Document(Sums with { Footer = _ => [new("a", new Paragraph("b") { Id = "sum" })] }) with { Page = Small(15) }).Print();
        Assert.Equal(done.Pages, done.Places["sum"]);
        Assert.Single(done.Areas["sum"]);
    }

    [Fact]
    public void Any_footer_ends_in_a_file_or_a_refusal()
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            int rows = random.Next(0, 25), columns = random.Next(1, 4);
            TableRow Row(string text) => new([.. Enumerable.Range(0, columns).Select(_ => (Cell)text)]) { KeepWithNext = random.Next(5) == 0, KeepWithPrevious = random.Next(5) == 0 };
            var table = new Table([.. Enumerable.Range(0, columns).Select(_ => (TableColumn)Width.Share())])
            {
                Padding = random.Next(0, 3),
                Header = random.Next(2) == 0 ? [Row("h")] : [],
                Rows = [.. Enumerable.Range(0, rows).Select(i => Row(string.Join('\n', Enumerable.Repeat($"r{i}", random.Next(1, random.Next(12) == 0 ? 30 : 4)))))],
                Footer = part => [.. Enumerable.Range(0, (part.End * 7 + part.First) % 4).Select(_ => new TableRow([.. Enumerable.Range(0, columns).Select(_ => (Cell)$"{part.First}:{part.End}")]))],
                KeepWithNext = random.Next(3) == 0,
            };
            var result = (Document("a", table, new Paragraph("b") { LinesBefore = random.Next(0, 3) }) with { Page = Small(random.Next(4, 25)), Title = "t", Language = "en" }).ToPdf(new() { Accessible = true });
            if (result is PdfResult.Rejected { Reason: not DocumentRejection.TooLarge } refused) Assert.Fail($"seed {seed}: {refused}");
            if (result is not PdfResult.Done done) continue;
            var file = new PrintedFile(done.Bytes);
            var said = string.Join(' ', Enumerable.Range(1, done.Pages).SelectMany(file.Lines).SelectMany(line => line.Split(["r", " "], StringSplitOptions.RemoveEmptyEntries).Select(word => "r" + word)).Where(word => int.TryParse(word.AsSpan(1), out _)).Distinct().Order(StringComparer.Ordinal));
            Assert.Equal(string.Join(' ', Enumerable.Range(0, rows).Select(i => $"r{i}").Order(StringComparer.Ordinal)), said);
        }
    }

    [Fact]
    public void One_high_row_is_divided_when_only_the_end_of_the_table_lacks_room()
    {
        var table = new Table(Width.Share()) { Padding = 0, Rows = [new(string.Join('\n', Enumerable.Range(1, 12).Select(i => $"line{i}")))], Footer = part => part.IsLast ? [new("a"), new("b"), new("c"), new("d")] : [new("on")] };
        var pages = Pages(Document(table) with { Page = Small(14) });
        Assert.Equal(["on"], pages[0].Where(line => !line.StartsWith("line", StringComparison.Ordinal)));
        Assert.Equal(["a", "b", "c", "d"], pages[^1].Where(line => !line.StartsWith("line", StringComparison.Ordinal)));
        Assert.Equal(Enumerable.Range(1, 12).Select(i => $"line{i}"), pages.SelectMany(page => page).Where(line => line.StartsWith("line", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_footer_may_be_higher_below_one_row_than_below_several()
    {
        var table = new Table(Width.Share()) { Padding = 0, Rows = [new("r1"), new("r2"), new("r3"), new("r4")], Footer = part => [.. Enumerable.Repeat(new TableRow("f"), part.End == 1 ? 9 : 1)] };
        Assert.Equal(["r1", "r2", "f"], Pages(Document(table) with { Page = Small(3) })[0]);
    }

    [Fact]
    public void A_footer_inside_a_header_that_comes_back_is_read_once()
    {
        var inside = new Table(Width.Share()) { Rows = [new("in")], Footer = _ => [new("sum")] };
        var file = new PrintedFile((Document(new Table(Width.Share()) { Header = [new(inside)], Rows = [.. Enumerable.Range(1, 60).Select(i => new TableRow($"r{i}"))] }) with { Title = "t", Language = "en", Page = Small(20) }).Print(new() { Accessible = true }).Bytes);
        Assert.True(file.Pages.Count > 2);
        Assert.Equal(1, file.Structure().Text.Split("sum").Length - 1);
    }

    [Fact]
    public void Nothing_at_all_is_no_body()
    {
        var file = new PrintedFile((Document("a", new Table(Width.Share()) { Header = [new("H")], Footer = _ => [] }) with { Title = "t", Language = "en" }).Print(new() { Accessible = true }).Bytes);
        Assert.DoesNotContain(file.Structure().All, element => element.Kind == "THead");
    }

    [Theory]
    [InlineData("1,5", "1,500")]
    [InlineData("1,12345", "100000")]
    public void Numbers_of_the_rows_make_room_for_those_of_the_footer(string row, string footer)
    {
        var file = Document(new Row(new RowItem(new Table(new TableColumn(Width.Auto) { LineUpAt = ',' }) { Padding = 0, FooterStyle = new(), Rows = [new(row)], Footer = _ => [new(footer)] }, Width.Auto), "")).Read();
        double Whole(string number) => file.Text(1).Single(piece => piece.Text == number) is var piece ? piece.X + (number + ",").IndexOf(',') * 0.556 * piece.Size : 0;
        Assert.Equal(2, file.Lines(1).Count);
        Assert.Equal(Whole(row), Whole(footer), 0.05);
    }
}
