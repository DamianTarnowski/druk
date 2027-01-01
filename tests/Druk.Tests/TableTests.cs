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
    public void Rows_and_cells_may_have_their_own_padding()
    {
        var table = new Table(Width.Auto, Width.Share())
        {
            Padding = None,
            Header = [new("H", "I") { Padding = new(10, 20) }],
            Rows = [new("aa", new Cell("b") { Padding = new Sides(7, 5, 0, 0) }), new("c", new Cell("d") { Padding = 0 }) { Padding = 30 }, new("e", "f")],
        };
        var file = (Document(table) with { Page = Small(30), Gap = 0 }).Read();
        var places = file.Text(1).ToDictionary(piece => piece.Text);
        Assert.Equal([20, 10, 40, 10], new[] { "H", "aa", "c", "e" }.Select(text => Math.Round(places[text].X, 1))); // the page has margins of 10
        var second = Math.Round(places["f"].X, 1); // the first column is as wide as c with 30 on both sides
        Assert.InRange(second, 75, 80);
        Assert.Equal([second + 10, second + 7, second, second], new[] { "I", "b", "d", "f" }.Select(text => Math.Round(places[text].X, 1)));
        // The header takes 40 and its line, the first row the 5 above b, the next one 60.
        Assert.Equal([20, 40 + LineHeight, 45 + LineHeight, 75 + 2 * LineHeight, 45 + 2 * LineHeight, 105 + 3 * LineHeight], new[] { "H", "aa", "b", "c", "d", "e" }.Select(text => places[text].Top - places["H"].Top + 20), (a, b) => Math.Abs(a - b) < 0.02);
        Assert.Equal("Body[0]", Assert.IsType<PdfResult.Rejected>(Document(new Table(100) { Rows = [new("a") { Padding = -1 }] }).ToPdf()).Where);
        Assert.IsType<PdfResult.Rejected>(Document(new Table(100) { Rows = [new(new Cell("a") { Padding = double.NaN })] }).ToPdf());
        Assert.IsType<PdfResult.Rejected>(Document(new Table(100) { Footer = _ => [new("a") { Padding = -1 }] }).ToPdf());
        Assert.Equal(DocumentRejection.TooLarge, Assert.IsType<PdfResult.Rejected>(Document(new Table(100) { Rows = [new(new Cell("a") { Padding = 50 })] }).ToPdf()).Reason);
    }

    [Fact]
    public void Null_is_an_empty_cell() => Assert.Equal(["a", "b"], Document(new Table(50, 50) { Rows = [new("a", null), new(null, "b")] }).Read().Lines(1));

    [Fact]
    public void A_cell_with_padding_of_its_own_is_divided_like_any_other() => Assert.Equal(["b a1 a2", "a3 a4", "a5"], Pages(3,
        new Table(100, 100) { Padding = None, Rows = [new(new Cell(Lines("a", 5)) { Padding = new Sides(0, LineHeight / 2) }, "b")] }));

    [Fact]
    public void Rows_tied_by_a_cell_stay_together() => Assert.Equal(["a1b1 a2b2", "Xb3 b4 b5"], Pages(4,
        new Table(100, 100) { Padding = None, Rows = [new("a1", "b1"), new("a2", "b2"), new(new Cell("X") { Rows = 3 }, "b3"), new("b4"), new("b5")] }));

    [Fact]
    public void A_row_higher_than_a_page_is_divided_with_the_header_on_every_page()
    {
        var pages = Pages(4, new Table(100, 100) { Padding = None, Header = [new("H", "I")], Rows = [new(Lines("a", 7), "b"), new("c", "d")] });
        Assert.Equal(["HI a1b a2 a3", "HI a4 a5", "HI a6 a7 cd"], pages);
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

    private static Table Joined(int joined, Block first, Block second) => new(100, 100) { Padding = None, Rows = [new(new Cell(Lines("L", joined)) { Rows = 2 }, first), new(second)] };

    [Fact]
    public void A_row_beside_a_cell_over_several_goes_whole_to_the_next_page()
    {
        var kept = Lines("b", 3) with { KeepTogether = true };
        Assert.Equal(["L1a1 L2a2 L3a3 L4a4", "L5b1 L6b2 L7b3"], Pages(6, Joined(7, Lines("a", 4), kept)));
        Assert.Equal(["L1a1 L2a2 L3a3 L4a4", "L5b1 L6b2 L7b3 b4"], Pages(6, Joined(7, Lines("a", 4), Lines("b", 4))));
        var heading = new Heading(1, "H") { Style = new() { Size = 10 } };
        Assert.Equal(["L1a1 L2a2 L3a3 L4a4", "L5H L6d L7"], Pages(6, Joined(7, Lines("a", 4), new Column(heading, new Frame("d") { MinHeight = 2 * LineHeight }) { Gap = 0 })));
    }

    [Fact]
    public void A_cell_over_several_rows_fills_the_page_when_what_stands_beside_it_fits()
    {
        Assert.Equal(["L1a L2b L3 L4 L5 L6", "L7 L8 L9"], Pages(6, Joined(9, "a", "b")));
        Assert.Equal(["L1a L2b1 L3b2 L4b3 L5b4 L6b5", "L7b6 L8b7 L9b8"], Pages(6, Joined(9, "a", Lines("b", 8)))); // the second row is too high for any page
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
        Assert.True(clock.Elapsed < Patience(10), clock.Elapsed.ToString());
    }

    [Theory]
    [InlineData(DocumentRejection.WrongTable, "too few")]
    [InlineData(DocumentRejection.WrongTable, "too many")]
    [InlineData(DocumentRejection.WrongTable, "below the end")]
    [InlineData(DocumentRejection.WrongTable, "no columns")]
    [InlineData(DocumentRejection.WrongTable, "nothing wide")]
    [InlineData(DocumentRejection.TooLarge, "too wide")]
    public void Mistakes_are_refused(DocumentRejection reason, string mistake) => Assert.Equal(reason, Document(mistake switch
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

    private static string Strokes(PrintedFile file, int page) => string.Join('|', System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[page - 1]), "Contents"))), @"\S+ (\S+) m \S+ \S+ l S").Select(match => match.Groups[1].Value));

    [Fact]
    public void Lines_above_and_below_come_back_on_every_page()
    {
        var line = new Line(1, Colour.Black);
        var file = (Document(Two(5) with { TopLine = line, BottomLine = line }) with { Page = Small(3), Gap = 0 }).Read();
        var (top, end) = (10 + 3 * LineHeight + 0.5, 10.5);
        string At(double y) => Math.Round(y, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal([$"{At(top)}|{At(end)}", $"{At(top)}|{At(end)}", $"{At(top)}|{At(top - 2 * LineHeight)}"], Enumerable.Range(1, 3).Select(page => Strokes(file, page)));
        file = (Document(new Table(100) { Padding = None, Header = [new("H") { LineAbove = line }], Rows = [new("a")] }) with { Page = Small(3), Gap = 0 }).Read();
        Assert.Equal(At(top), Strokes(file, 1));
        Assert.Equal("", Strokes((Document(new Table(100) { TopLine = line, BottomLine = line }) with { Page = Small(3) }).Read(), 1));
        Assert.Equal(DocumentRejection.WrongNumber, Document(Two(1) with { BottomLine = new(-1, Colour.Black) }).Refuse());
    }

    [Fact]
    public void Rows_of_no_height_beside_a_tall_cell_leave_no_empty_page()
    {
        Assert.Equal(["A", "B"], Pages(1, new Table(50) { Padding = None, Rows = [new(new Cell("A\nB") { Rows = 2 }), new()] }));
        Assert.Equal(["A", "B", "C", "x"], Pages(1, new Table(50) { Padding = None, Rows = [new(new Cell("A\nB\nC") { Rows = 3 }), new(), new(), new("x")] }));
    }

    [Fact]
    public void Tables_in_one_another_are_divided_without_doubling_the_work_at_every_level()
    {
        Block cell = "A\nB";
        for (var i = 0; i < 40; i++) cell = i % 2 == 0 ? new Table(50) { Padding = None, Rows = [new(cell)] } : new Row(new RowItem(cell, 50));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(["A", "B"], Pages(1, cell));
        Assert.True(clock.Elapsed < Patience(5), clock.Elapsed.ToString());
    }

    [Fact]
    public void Amounts_stay_whole_beside_a_word_that_has_to_be_cut_anyway()
    {
        const string Amount = "1\u00A0219\u00A0326\u00A0285,20";
        var table = new Table(Width.Share(), Width.Auto, Width.Auto, Width.Auto) { Rows = [new(new string('W', 30), Amount, Amount, Amount)] };
        var file = (Document(table) with { Page = new() { Width = 300, Height = 400, Margins = 0 } }).Read();
        Assert.Equal(3, file.Text(1).Count(piece => piece.Text == Amount));
    }

    [Fact]
    public void A_share_makes_room_for_an_amount_while_the_others_can_give_some()
    {
        const string Amount = "1\u00A0234\u00A0567,89\u00A0zł";
        foreach (var share in new[] { Width.Share(), Width.Share(0.001) })
        {
            Block words = new Paragraph("a description that may be divided wherever it has a space"), amount = new Paragraph(Amount);
            foreach (var block in new Block[] { new Table(Width.Share(8), share) { Rows = [new(new Cell(words), new Cell(amount))] }, new Row(new RowItem(words, Width.Share(8)), new RowItem(amount, share)) })
                Assert.Contains(Amount, (Document(block) with { Page = new() { Width = 200, Height = 400, Margins = 0 } }).Read().Text(1).Select(piece => piece.Text));
        }

        static double[] Widths(double[] shares, double[] words) => Layout.Builder.Widths([.. shares.Select(share => Width.Share(share))], 300, i => new(5, words[i], 1000));
        Assert.Equal([200, 100], Widths([2, 1], [40, 80])); // what fits keeps its proportions
        Assert.Equal([220, 80], Widths([8, 1], [40, 80]));
        Assert.Equal([180, 60, 60], Widths([8, 1, 1], [250, 60, 60])); // there is no room for all, so the longest word is cut
        Assert.Equal([5, 295], Widths([1, 1000], [900, 295]));
    }

    [Fact]
    public void Columns_are_never_narrower_than_they_were_asked_to_be()
    {
        double[] Edges(params Width[] widths) => [.. (Document(new Table([.. widths.Select(width => new TableColumn(width))]) { Padding = 0, Rows = [new([.. widths.Select((_, i) => (Cell)$"{i}")])] })
            with { Page = new() { Width = 200, Height = 100, Margins = 0 } }).Read().Text(1).Select(piece => Math.Round(piece.X, 1))];
        Assert.Equal([0, 50, 125], Edges(Width.Auto.AtLeast(50), Width.Share(), Width.Share()));
        Assert.Equal([0, 80, 110], Edges(Width.Share().AtLeast(80), Width.Share(), Width.Share(3)));
        Assert.Equal([0, 30, 100], Edges(Width.Points(20).AtLeast(30), Width.Auto.AtLeast(70), Width.Share()));
        Assert.Equal(DocumentRejection.TooLarge, (Document(new Table(Width.Auto.AtLeast(150), Width.Share().AtLeast(100)) { Rows = [new("a", "b")] }) with { Page = new() { Width = 200, Height = 100, Margins = 0 } }).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Table(Width.Auto.AtLeast(double.NaN)) { Rows = [new("a")] }).Refuse());
    }

    [Fact]
    public void Columns_are_never_wider_than_they_may_be()
    {
        string name = "a rather long name", all = new('n', 60);
        double[] Edges(string text, params Width[] widths) => [.. (Document(new Table([.. widths.Select(width => new TableColumn(width))]) { Padding = 0, Rows = [new([.. widths.Select((_, i) => (Cell)(i == 0 ? text : $"{i}"))])] })
            with { Page = new() { Width = 200, Height = 300, Margins = 0 } }).Read().Text(1).Where(piece => piece.Text.Length < 2 || piece.Text[0] == text[0] && piece.X == 0).DistinctBy(piece => piece.X).Select(piece => Math.Round(piece.X, 1))];
        Assert.Equal([0, 40], Edges(name, Width.Auto.AtMost(40), Width.Share()));
        Assert.Equal([0, 40], Edges(all, Width.Auto.AtMost(40), Width.Share())); // a word is cut before others lose their room
        Assert.Equal([0, 40, 120], Edges("i", Width.Share().AtMost(40), Width.Share(), Width.Share()));
        Assert.Equal([0, 60, 180], Edges("i", Width.Share().AtLeast(60), Width.Share(5), Width.Share().AtMost(20))); // both bounds at once
        Assert.Equal([0, 20], Edges("i", Width.Points(50).AtMost(20), Width.Auto));
        Assert.Equal([0, 70], Edges("i", Width.Auto.AtMost(30).AtLeast(70), Width.Share())); // the least counts
        // Without shares the columns grow until the table is as wide as the page, and those that may not leave it to the others.
        Assert.Equal([0, 30], Edges("i", Width.Auto.AtMost(30), Width.Auto));
        Assert.Equal([0, 30, 60], Edges("i", Width.Auto.AtMost(30), Width.Auto.AtMost(30), Width.Auto.AtMost(30)));
        Assert.True(Edges("i", Width.Auto.AtMost(200), Width.Auto)[1] < 100);
        foreach (var bad in new[] { double.NaN, -1, double.PositiveInfinity })
        {
            Assert.Equal(DocumentRejection.WrongNumber, Document(new Table(Width.Auto.AtMost(bad)) { Rows = [new("a")] }).Refuse());
            Assert.Equal(DocumentRejection.WrongNumber, Document(new Row(new RowItem("a", Width.Share().AtMost(bad)), "b")).Refuse());
        }
    }

    [Fact]
    public void Widths_with_bounds_fill_the_room_and_keep_to_them()
    {
        var random = new Random(4);
        for (var round = 0; round < 3000; round++)
        {
            var wanted = Enumerable.Range(0, random.Next(1, 8)).Select(_ =>
            {
                var width = random.Next(5) switch { 0 => Width.Points(random.Next(0, 40)), 1 or 2 => Width.Share(random.Next(1, 5)), _ => Width.Auto };
                if (random.Next(3) == 0) width = width.AtLeast(random.Next(0, 30));
                return random.Next(3) == 0 ? width.AtMost(random.Next(0, 90)) : width;
            }).ToArray();
            var needs = wanted.Select(_ => new Layout.Need(random.Next(0, 10), random.Next(5, 40), random.Next(20, 200))).ToArray();
            var widths = Layout.Builder.Widths(wanted, 400, i => needs[i]);
            for (var i = 0; i < widths.Length; i++) Assert.Equal(wanted[i].Kind == WidthKind.Points ? wanted[i].Value : wanted[i].Nearest(widths[i]), widths[i], 1e-6);
            var sum = widths.Sum();
            Assert.True(sum < 400 + 1e-6, $"{round}: {sum}");
            // Room is left only when nothing may take it.
            var grows = wanted.Any(width => width.Kind == WidthKind.Share) ? WidthKind.Share : WidthKind.Auto;
            if (sum < 400 - 1e-6) for (var i = 0; i < widths.Length; i++) Assert.True(wanted[i].Kind != grows || widths[i] >= wanted[i].Ceiling - 1e-6, $"{round}: {i} of {string.Join(' ', widths)}");
        }
    }

    [Fact]
    public void A_header_that_comes_back_starts_only_once()
    {
        Document Make(params Block[] body) => Document(body) with { Page = Small(3), Gap = 0 };
        Table Under(Block title) => new(Width.Share()) { Padding = 0, Header = [new(title)], Rows = [new("A"), new("B"), new("C")] };
        var named = Under(new Paragraph("H") { Id = "items" });
        var result = Make(named).Print();
        Assert.Equal((2, 1), (result.Pages, result.Places["items"]));
        Assert.Equal(["H", "C"], new PrintedFile(result.Bytes).Lines(2));
        Assert.Equal(DocumentRejection.WrongLink, Make(named, named).Refuse()); // but these are two tables

        var file = Make(Under(new Heading(1, "Items") { Style = new() { Size = 10 } })).Read();
        Assert.Equal(2, file.Pages.Count);
        Assert.Single(file.Numbers, number => file.Object(number).Contains("/Title (Items)", StringComparison.Ordinal));
    }

    [Fact]
    public void A_code_keeps_its_room_beside_a_long_word()
    {
        string word = new('W', 30);
        foreach (var block in new Block[]
        {
            new Table(Width.Share(), Width.Auto) { Padding = 0, Rows = [new(new QrCode("OK") { Size = 30 }, word)] },
            new Row(new RowItem(new QrCode("OK") { Size = 30 }, Width.Share()), new RowItem(word, Width.Auto)),
            new Table(Width.Auto, Width.Auto) { Padding = 0, Rows = [new(new Table(Width.Share(), Width.Share(2)) { Padding = 0, Rows = [new(new QrCode("OK") { Size = 15 }, "a")] }, word)] },
        }) Assert.Contains(word, string.Concat((Document(block) with { Page = Small(12) with { Width = 120 } }).Read().Lines(1)).Replace("a", ""));
    }

    [Fact]
    public void A_code_over_several_columns_widens_them_no_more_than_it_has_to()
    {
        static QrCode Code(double size) => new("OK") { Size = size };
        var word = new string('i', 60);
        TableColumn[] columns = [new(Width.Share(1)), new(Width.Share(9)), new(Width.Auto), new(Width.Auto)];
        var table = new Table(columns) { Padding = 0, Rows = [new(new Cell(Code(60)) { Columns = 2 }, Code(50), word)] };
        PageSetup page = new() { Width = 120, Height = 700, Margins = 0 };
        (Document(table) with { Page = page }).Print();
        (Document(new Row(new RowItem(table, Width.Auto))) with { Page = page }).Print();
        table = new Table(new(Width.Auto.AtLeast(80)), new(Width.Auto), new(Width.Auto)) { Padding = 0, Rows = [new(new Cell(Code(85)) { Columns = 2 }, Code(30)), new(word, "a", "b")] };
        (Document(table) with { Page = page }).Print();
    }

    [Fact]
    public void Words_over_several_columns_leave_narrow_ones_as_they_are_beside_one_that_takes_the_rest()
    {
        // Numbers of rows, names, amounts, and under them a cell for the words before the sum.
        double Name(string sum, params Width[] columns)
        {
            var table = new Table([.. columns.Select(width => new TableColumn(width))]) { Padding = 0, Rows = [new("1", "Name", "5"), new(new Cell(sum) { Columns = 2 }, "5")] };
            return Document(table).Read().Text(1).Single(piece => piece.Text == "Name").X;
        }
        const string Long = "Everything there is taken together";
        Assert.Equal(Name("All", Width.Auto, Width.Share(), Width.Auto), Name(Long, Width.Auto, Width.Share(), Width.Auto), 0.01);
        Assert.True(Name(Long, Width.Auto, Width.Auto, Width.Share()) > Name("All", Width.Auto, Width.Auto, Width.Share()) + 20); // nobody else has the room
        Assert.True(Name(Long, Width.Auto, Width.Share().AtMost(30), Width.Auto) > Name("All", Width.Auto, Width.Share().AtMost(30), Width.Auto) + 20);

        // A column with a least width has it already, so the share beside it asks only for the rest.
        string word = new('i', 45), other = new('i', 27); // in Liberation Sans 10 points each letter is 2.22 wide
        var narrow = new Table(Width.Auto.AtLeast(50), Width.Share(), Width.Share(3)) { Padding = 0, Rows = [new("1", "2", other), new(new Cell(word) { Columns = 2 }, "5")] };
        var lines = (Document(narrow) with { Page = new() { Width = 161, Height = 200, Margins = 0 }, Style = new() { Size = 10 } }).Read().Lines(1);
        Assert.Contains(lines, line => line.Contains(word, StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains(other, StringComparison.Ordinal));

        // What a code over two columns must have is not asked for twice, so the word in the second of them still fits.
        var coded = new Table(Width.Auto, Width.Share(), Width.Share(3)) { Padding = 0, Rows = [new("1", other, other), new(new Cell(new QrCode("OK") { Size = 100 }) { Columns = 2 }, "5")] };
        Assert.Contains((Document(coded) with { Page = new() { Width = 235, Height = 300, Margins = 0 }, Style = new() { Size = 10 } }).Read().Lines(1), line => line.Contains(other + other, StringComparison.Ordinal));
    }

    [Fact]
    public void Long_words_never_make_impossible_what_can_be_printed_with_short_ones()
    {
        var printed = 0;
        for (var seed = 0; seed < 250; seed++)
        {
            Table few = Make(seed, false), many = Make(seed, true);
            for (var width = 20; width < 400; width += 17)
            {
                PdfResult Print(Block block) => (Document(block) with { Page = new() { Width = width, Height = 14_000, Margins = 0 } }).ToPdf();
                if (Print(few) is not PdfResult.Done) continue;
                printed++;
                Assert.False(Print(many) is PdfResult.Rejected, $"{seed} at {width}: {Print(many)}");
            }
        }
        Assert.InRange(printed, 1000, 10_000);

        static Table Make(int seed, bool words)
        {
            var random = new Random(seed);
            return Grid(0);

            string Text(string part, int times) => words ? string.Concat(Enumerable.Repeat(part, times)) : part[..1];

            Block Content(int depth) => random.Next(depth > 1 ? 5 : 8) switch
            {
                0 => new QrCode("OK") { Size = random.Next(5, 60) },
                1 => Text("W", random.Next(1, 40)),
                2 => Text("word ", random.Next(1, 9)),
                3 => new Paragraph(Text("12", 3)) { FirstLineIndent = random.Next(0, 20) },
                4 => new Frame(Text("i", random.Next(1, 30))) { Padding = random.Next(0, 5), Width = random.Next(2) == 0 ? random.Next(20, 90) : null },
                5 => new List("a", Text("W", 9)) { Indent = random.Next(0, 20) },
                6 => new Row([.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => new RowItem(Content(depth + 1), Wide()))]) { Gap = random.Next(0, 6) },
                _ => Grid(depth + 1),
            };

            Width Wide()
            {
                var width = random.Next(4) switch { 0 => Width.Points(random.Next(30, 60)), 1 => Width.Share(random.Next(1, 4)), _ => Width.Auto };
                return random.Next(4) == 0 ? width.AtLeast(random.Next(5, 40)) : random.Next(6) == 0 ? width.AtMost(random.Next(60, 200)) : width;
            }

            Table Grid(int depth)
            {
                var columns = random.Next(1, 5);
                return new([.. Enumerable.Range(0, columns).Select(_ => new TableColumn(Wide()))])
                {
                    Padding = random.Next(0, 4),
                    Rows =
                    [
                        .. Enumerable.Range(0, 2).Select(_ => new TableRow([.. Enumerable.Range(0, columns).Select(_ => new Cell(Content(depth)))])),
                        .. columns > 1 && random.Next(2) == 0 ? [new TableRow([new(Content(depth)) { Columns = 2 }, .. Enumerable.Range(2, columns - 2).Select(_ => new Cell("i"))])] : Array.Empty<TableRow>(),
                    ],
                };
            }
        }
    }
}
