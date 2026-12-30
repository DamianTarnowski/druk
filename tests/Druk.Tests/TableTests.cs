using static Druk.Tests.Printing;

namespace Druk.Tests;

public class TableTests
{
    private static readonly Sides None = 0;

    private static Table Two(int rows) => new(100, 100) { Padding = None, Header = [new("H", "I")], Rows = [.. Enumerable.Range(1, rows).Select(i => new TableRow($"a{i}", $"b{i}"))] };

    private static string[] Pages(int lines, params IReadOnlyList<Block> body)
    {
        var file = (Document(body) with { Page = Small(lines), Gap = 0 }).Read();
        return [.. Enumerable.Range(1, file.Pages.Count).Select(page => string.Join(' ', file.Lines(page)))];
    }

    [Fact]
    public void The_header_comes_back_on_every_page() => Assert.Equal(["HI a1b1 a2b2", "HI a3b3 a4b4", "HI a5b5"], Pages(3, Two(5)));

    [Fact]
    public void A_table_whose_first_row_does_not_fit_moves_to_the_next_page() => Assert.Equal(["x1 x2", "HI a1b1"], Pages(3, Lines("x", 2), Two(1)));

    [Fact]
    public void A_total_never_stands_alone()
    {
        var table = Two(4);
        Assert.Equal(["HI a1b1", "HI a2b2", "HI a3b3", "HI a4b4", "HI sum"], Pages(2, table with { Rows = [.. table.Rows, new(new Cell("sum") { Columns = 2 })] }));
        Assert.Equal(["HI a1b1 a2b2 a3b3", "HI a4b4 sum"], Pages(4, table with { Rows = [.. table.Rows, new(new Cell("sum") { Columns = 2 }) { KeepWithPrevious = true }] }));
        Assert.Equal(["HI a1b1 a2b2", "HI a3b3 a4b4", "HI sum"], Pages(3, table with { Rows = [.. table.Rows, new(new Cell("sum") { Columns = 2 })] }));
        Assert.Equal(["HI a1b1 a2b2", "HI a3b3", "HI a4b4 sum"], Pages(3, table with { Rows = [.. table.Rows, new(new Cell("sum") { Columns = 2 }) { KeepWithPrevious = true }] }));
    }

    [Fact]
    public void Rows_tied_by_a_cell_stay_together() => Assert.Equal(["a1b1 a2b2", "Xb3 b4 b5"], Pages(4,
        new Table(100, 100) { Padding = None, Rows = [new("a1", "b1"), new("a2", "b2"), new(new Cell("X") { Rows = 3 }, "b3"), new("b4"), new("b5")] }));

    [Fact]
    public void A_row_higher_than_a_page_is_divided_with_the_header_on_every_page()
    {
        var pages = Pages(4, new Table(100, 100) { Padding = None, Header = [new("H", "I")], Rows = [new(Lines("a", 7), "b"), new("c", "d")] });
        Assert.Equal(["HI a1b a2 a3", "HI a4 a5 a6", "HI a7 cd"], pages);
    }

    [Fact]
    public void A_tall_cell_makes_its_last_row_higher()
    {
        var file = (Document(new Table(100, 100) { Padding = None, Rows = [new(new Cell(Lines("a", 4)) { Rows = 2 }, "b"), new("c"), new("d", "e")] }) with { Page = Small(10), Gap = 0 }).Read();
        var tops = file.Text(1).ToDictionary(piece => piece.Text, piece => piece.Top);
        Assert.Equal(tops["a1"], tops["b"]);
        Assert.Equal(tops["a2"], tops["c"]);
        Assert.Equal(tops["a4"] + LineHeight, tops["d"], 0.011);
    }

    [Fact]
    public void Tied_rows_higher_than_a_page_are_divided_between_rows()
    {
        var table = new Table(100, 100) { Padding = None, Rows = [new(new Cell(Lines("a", 5)) { Rows = 2 }, Lines("b", 3)), new(Lines("c", 3)) { LineAbove = new(2, Colour.Black) }] };
        Assert.Equal(["a1b1 a2b2 a3b3", "a4c1 a5c2 c3"], Pages(3, table));
        // The line above the second row is on the page where that row is, and not across the cell beside it.
        var file = (Document(table) with { Page = Small(3), Gap = 0 }).Read();
        string Strokes(int page) => string.Join('|', System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[page - 1]), "Contents"))), @"\S+ \S+ m \S+ \S+ l S").Select(match => match.Value));
        Assert.Equal("", Strokes(1));
        file = (Document(table) with { Page = Small(9), Gap = 0 }).Read();
        Assert.Matches(@"^110 (\S+) m 210 \1 l S$", Strokes(1));
    }

    [Fact]
    public void A_column_of_empty_cells_may_have_no_width_at_all()
    {
        var table = new Table(Width.Auto, Width.Share(), Width.Auto) { Padding = None, Rows = [new("", "ab", " "), new("", "cd", "")] };
        Assert.Equal(["ab", "cd"], (Document(table) with { Page = Small(9) }).Read().Lines(1).Select(line => line.Trim()));
    }

    [Fact]
    public void Very_many_rows_without_height_are_quick()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Document(new Table(100) { Padding = None, RowLine = new(1, Colour.Black), Rows = [.. Enumerable.Repeat(new TableRow("") { LineAbove = new(1, Colour.Black) }, 60_000)] }).Print();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());
    }

    [Theory]
    [InlineData(PdfRejection.WrongTable, "too few")]
    [InlineData(PdfRejection.WrongTable, "too many")]
    [InlineData(PdfRejection.WrongTable, "below the end")]
    [InlineData(PdfRejection.WrongTable, "no columns")]
    [InlineData(PdfRejection.WrongTable, "nothing wide")]
    [InlineData(PdfRejection.TooLarge, "too wide")]
    public void Mistakes_are_refused(PdfRejection reason, string mistake) => Assert.Equal(reason, Document(mistake switch
    {
        "too few" => new Table(50, 50) { Rows = [new("a")] },
        "too many" => new Table(50, 50) { Rows = [new("a", "b", "c")] },
        "below the end" => new Table(50, 50) { Rows = [new(new Cell("a") { Rows = 2 }, "b")] },
        "no columns" => new Table { Rows = [new()] },
        "nothing wide" => new Table(50, 50) { Rows = [new(new Cell("a") { Columns = 0 }, "b", "c")] },
        _ => new Table(500, 500) { Rows = [new("a", "b")] },
    }).Refuse());

    [Fact]
    public void Columns_follow_their_contents_and_shares_take_the_rest()
    {
        var file = (Document(new Table(Width.Auto, Width.Share(), new TableColumn(Width.Auto, Align.Right)) { Padding = None, Rows = [new("aaaa", "b", "1"), new("a", "b", "1000")] }) with { Page = Small(5) }).Read();
        var pieces = file.Text(1);
        Assert.Equal(10, pieces[0].X);
        Assert.Equal(10 + pieces[0].Width, pieces[1].X, 1);
        Assert.Equal(210, pieces[2].X + pieces[2].Width, 1);
        Assert.Equal(210, pieces[5].X + pieces[5].Width, 1);
    }

    [Fact]
    public void Columns_too_wide_together_shrink_to_fit()
    {
        var words = string.Join(' ', Enumerable.Repeat("słowo", 30));
        var file = (Document(new Table(Width.Auto, Width.Auto) { Padding = 2, Rows = [new(words, "krótko"), new(words, words)] }) with { Page = Small(60) }).Read();
        Assert.All(file.Text(1), piece => Assert.True(piece.X + piece.Width <= 210.05, piece.ToString()));
    }
}
