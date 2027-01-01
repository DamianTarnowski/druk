using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Where pages end.</summary>
public class PageTests
{
    private static string[] Pages(int lines, params IReadOnlyList<Block> body)
    {
        var file = (Document(body) with { Page = Small(lines), Gap = 0 }).Read();
        return [.. Enumerable.Range(1, file.Pages.Count).Select(page => string.Join(' ', file.Lines(page)))];
    }

    [Fact]
    public void An_empty_document_has_one_page() => Assert.Equal([""], Pages(5));

    [Fact]
    public void A_page_takes_as_many_lines_as_fit() => Assert.Equal(["a1 a2 a3 a4", "a5 a6 a7 a8", "a9"], Pages(4, new Paragraph(string.Join('\n', Enumerable.Range(1, 9).Select(i => $"a{i}"))) { LinesTogether = 1 }));

    [Fact]
    public void Two_lines_at_least_stay_on_each_side() => Assert.Equal(["a1 a2 a3", "a4 a5"], Pages(4, Lines("a", 5)));

    [Fact]
    public void Three_lines_move_together_rather_than_leave_one_behind() => Assert.Equal(["a1 a2", "b1 b2 b3"], Pages(4, Lines("a", 2), Lines("b", 3)));

    [Fact]
    public void A_heading_goes_along_with_the_text() => Assert.Equal(["a1 a2 a3", "H b1 b2 b3"], Pages(5, Lines("a", 3), new Heading(1, "H") { Style = new() { Size = 10 } }, Lines("b", 3)));

    [Fact]
    public void A_heading_at_the_bottom_stays_when_two_lines_fit_under_it() => Assert.Equal(["a1 a2 H b1 b2", "b3 b4"], Pages(5, Lines("a", 2), new Heading(1, "H") { Style = new() { Size = 10 } }, Lines("b", 4)));

    [Fact]
    public void Two_headings_and_the_text_travel_together() =>
        Assert.Equal(["a1 a2 a3", "H K b1 b2"], Pages(5, Lines("a", 3), new Heading(1, "H") { Style = new() { Size = 10 } }, new Heading(2, "K") { Style = new() { Size = 10 } }, Lines("b", 2)));

    [Fact]
    public void The_last_lines_of_a_paragraph_go_with_a_signature() => Assert.Equal(["a1 a2 a3 a4", "a5 a6 s1 s2"], Pages(6, Lines("a", 6) with { KeepWithNext = true }, Lines("s", 2)));

    [Fact]
    public void Everything_kept_together_and_too_high_is_divided_all_the_same() => Assert.Equal(["a1 a2 a3 a4", "a5 a6 a7"], Pages(4, Lines("a", 7) with { KeepTogether = true }));

    [Fact]
    public void Kept_together_moves_whole() => Assert.Equal(["a1 a2", "b1 b2 b3 b4"], Pages(5, Lines("a", 2), Lines("b", 4) with { KeepTogether = true }));

    [Fact]
    public void A_chain_of_blocks_longer_than_a_page_is_broken_somewhere()
    {
        var pages = Pages(4, [.. Enumerable.Range(1, 11).Select(i => (Block)new Paragraph($"p{i}") { KeepWithNext = true })]);
        Assert.Equal(Enumerable.Range(1, 11).Select(i => $"p{i}"), string.Join(' ', pages).Split(' '));
        Assert.Equal(3, pages.Length);
    }

    [Fact]
    public void Space_between_blocks_is_gone_at_the_top_of_a_page()
    {
        var file = (Document(Lines("a", 4), Lines("b", 2) with { SpaceBefore = 30 }) with { Page = Small(4), Gap = 0 }).Read();
        Assert.Equal(file.Text(1)[0].Top, file.Text(2)[0].Top);
    }

    [Fact]
    public void A_frame_goes_on_on_the_next_page() => Assert.Equal(["a1 a2 a3 a4", "a5 a6 b1"], Pages(5, new Frame(Lines("a", 6)) { Padding = LineHeight }, "b1"));

    [Fact]
    public void A_mark_of_a_list_higher_than_its_item_stays_on_the_page()
    {
        var list = new List(Lines("a", 2)) { Marker = _ => "1\n2\n3", Indent = 20 };
        Assert.Equal(["x y", "1a1 2a2 3"], Pages(4, "x", "y", list));
        Assert.Equal(["1a1 2a2", "3"], Pages(2, list));
    }

    [Fact]
    public void A_column_that_would_like_width_but_can_do_without_leaves_it_to_others() =>
        Assert.Equal(["ab"], Pages(4, new Row(new RowItem("a", 200), new RowItem(new Column(new Spacer(1), new Paragraph("   ")), Width.Auto)), "b").Select(page => page.Replace(" ", "")));

    [Fact]
    public void Pages_over_ten_thousand_have_room_for_their_numbers()
    {
        // The header is as wide as four digits. With five it takes two lines, so from page 10,000 on there is one line of the text on a page instead of two.
        var file = Document(Lines("a", 20_100)) with { Page = Small(3) with { Gap = 0, Header = new Frame(new Paragraph(new PageNumber())) { Width = 23 } } };
        var done = file.Print(new() { MaxPages = 30_000 });
        Assert.Equal(9_999 + 20_100 - 2 * 9_999, done.Pages);
    }

    [Fact]
    public void A_watermark_is_bold_only_when_its_own_typeface_can_be_and_says_everything_in_one_line()
    {
        var plain = new FontFamily(Fonts.Liberation.Serif.Regular);
        var file = (Document("a") with { Page = new() { Watermark = new("DO\nUZGODNIENIA") { Style = new() { Font = plain } } } }).Read();
        Assert.Contains("DO UZGODNIENIA", file.Lines(1));
        Document("a").Print();
        (Document("a") with { Page = new() { Watermark = new("") } }).Print();
    }

    [Fact]
    public void A_frame_whose_padding_alone_does_not_fit_is_divided() => Assert.Equal(["a1", "a2"], Pages(4, new Frame(Lines("a", 2)) { Padding = LineHeight * 1.2 }));

    [Fact]
    public void A_frame_with_a_height_of_its_own_moves_whole() => Assert.Equal(["x", "a1 a2 a3 a4"], Pages(9, "x", new Frame(Lines("a", 4)) { MinHeight = LineHeight * 8.5 }));

    [Fact]
    public void A_row_moves_whole_unless_it_is_higher_than_a_page()
    {
        Assert.Equal(["a1 a2", "b1c1 b2 b3"], Pages(4, Lines("a", 2), new Row(Lines("b", 3), "c1")));
        Assert.Equal(["b1c1 b2 b3 b4", "b5 b6"], Pages(4, new Row(Lines("b", 6), "c1")));
    }

    [Fact]
    public void A_page_break_starts_a_page_and_may_change_the_paper()
    {
        var file = (Document("a", new PageBreak(PageSetup.A5), "b") with { Page = PageSetup.A4 }).Read();
        Assert.Contains("[0 0 595.28 841.89]", file.Object(file.Pages[0]));
        Assert.Contains("[0 0 419.53 595.28]", file.Object(file.Pages[1]));
        Assert.Equal(["b"], file.Lines(2));
        Assert.Equal(3, Pages(5, "a", new PageBreak(), new PageBreak(), "b").Length);
    }

    [Fact]
    public void Headers_and_footers_know_the_page()
    {
        var file = (Document(Lines("a", 9)) with
        {
            Gap = 0,
            Page = Small(6) with { Gap = 0, Header = new Paragraph("h", new PageNumber()), FirstHeader = "first", Footer = new Paragraph(new PageNumber(), "/", new PageCount()) },
        }).Read();
        Assert.Equal(["first", "a1", "a2", "a3", "a4", "1/3"], file.Lines(1));
        Assert.Equal(["h2", "a5", "a6", "a7", "2/3"], file.Lines(2)); // a8 alone would leave a9 alone
        Assert.Equal(["h3", "a8", "a9", "3/3"], file.Lines(3));
    }

    [Fact]
    public void Places_say_on_which_page_a_block_starts()
    {
        var done = (Document(new Paragraph("a") { Id = "one" }, new PageBreak(), new Frame(new Paragraph("b") { Id = "two" }) { Id = "frame" })).Print();
        Assert.Equal((2, 1, 2, 2), (done.Pages, done.Places["one"], done.Places["two"], done.Places["frame"]));
    }

    [Fact]
    public void A_mark_of_a_list_stays_where_its_item_starts() => Assert.Equal(["1.a1 a2 a3", "a4 a5 2.b1"], Pages(3, new List(Lines("a", 5), "b1") { Marker = List.Numbers, Gap = 0 }));

    [Fact]
    public void A_long_column_is_quick()
    {
        // Ten thousand paragraphs: taking pages off the front must not cost more for a longer document.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var done = Document([.. Enumerable.Range(0, 10_000).Select(i => (Block)$"p{i}")]).Print();
        Assert.True(done.Pages > 150);
        Assert.True(clock.Elapsed < Patience(20), clock.Elapsed.ToString());
    }

    [Fact]
    public void Headers_are_as_high_as_what_they_really_say()
    {
        // With 1 the first line has room for large letters, with 8888 it would not. Measured with a made-up number, the header lay over the text.
        var plain = Document("100") with { Page = new() { Width = 33, Height = 100, Margins = 0, Gap = 0 } };
        var file = (plain with { Page = plain.Page with { Header = new Paragraph(new PageNumber(), " ", new Text("X Y", new() { Size = 20 })) } }).Read();
        Assert.Equal(["1 X", "Y", "100"], file.Lines(1).Select(line => line.Trim()));
        Assert.Equal(plain.Read().Text(1)[0].Top + 2 * 2 * LineHeight, file.Text(1)[^1].Top, 0.02); // two lines of size 20
        // One digit fits where four would take four lines and leave no room.
        (Document("a") with { Page = new() { Width = 30, Height = 27, Margins = 0, Gap = 0, Header = new Frame(new Paragraph(new PageNumber())) { Width = 6 } } }).Print();
    }

    [Fact]
    public void The_number_of_pages_is_right_even_when_it_changes_the_number_of_pages()
    {
        // The footer is as wide as one digit. From ten pages on it takes two lines, and the text needs more pages for that reason alone.
        var footer = new Frame(new Paragraph(new PageCount())) { Width = 6 };
        foreach (var lines in Enumerable.Range(20, 30))
        {
            var done = (Document(Lines("a", lines) with { LinesTogether = 1 }) with { Page = Small(4) with { Gap = 0, Footer = footer } }).Print();
            var file = new PrintedFile(done.Bytes);
            Assert.Equal(lines <= 27 ? (lines + 2) / 3 : (lines + 1) / 2, done.Pages);
            Assert.All(Enumerable.Range(1, done.Pages), page => Assert.EndsWith(done.Pages.ToString(), string.Concat(file.Lines(page))));
        }
    }

    [Fact]
    public void A_name_in_a_header_means_the_first_page_and_a_heading_there_is_no_bookmark()
    {
        var header = new Heading(1, "Top") { Id = "top", Style = new() { Size = 10 } };
        var done = (Document(new Paragraph(new Link("#top", "a")), new PageBreak { Id = "second" }, "b") with { Page = Small(6) with { Header = header } }).Print();
        Assert.Equal((2, 1, 2), (done.Pages, done.Places["top"], done.Places["second"]));
        Assert.DoesNotContain("/Outlines", new PrintedFile(done.Bytes).Root);
        Assert.Equal(DocumentRejection.WrongLink, (Document(new Paragraph("a") { Id = "top" }) with { Page = Small(6) with { Header = header } }).Refuse());
    }

    [Fact]
    public void Lines_stay_in_pairs_even_where_a_paragraph_has_to_be_divided() => Assert.Equal(["a1 a2 a3", "a4 a5"], Pages(4, Lines("a", 5) with { KeepTogether = true }));

    [Fact]
    public void A_heading_at_the_end_of_a_column_goes_along_with_what_follows_it() =>
        Assert.Equal(["a", "H b"], Pages(2, new Column("a", new Heading(1, "H") { Style = new() { Size = 10 } }), "b"));

    [Fact]
    public void Only_the_end_of_a_long_block_goes_along_with_a_signature()
    {
        var table = new Table(100) { Padding = 0, Rows = [.. Enumerable.Range(1, 4).Select(i => new TableRow($"r{i}"))], KeepWithNext = true };
        Assert.Equal(["r1 r2 r3", "r4 k s1 s2"], Pages(5, table, new Paragraph("k") { KeepWithNext = true }, Lines("s", 2)));
        Assert.Equal(["r1 r2 r3", "r4 k s1 s2"], Pages(5, new Column(table, new Paragraph("k") { KeepWithNext = true }), Lines("s", 2)));
    }

    [Fact]
    public void Room_left_over_at_the_end_starts_no_page()
    {
        Assert.Equal(["a1 a2 a3"], Pages(3, Lines("a", 3), new Spacer(100)));
        Assert.Equal(["a1 a2 a3"], Pages(3, Lines("a", 3), new Column(new Spacer(1), new Column())));
        Assert.Equal(["a1 a2 a3", "b"], Pages(3, Lines("a", 3), new Spacer(100), "b"));
        Assert.Equal(["a", ""], Pages(3, "a", new PageBreak(), new Spacer(5)));
    }

    [Fact]
    public void Room_left_over_at_the_end_of_anything_starts_no_page()
    {
        Column content = new(Lines("a", 3), new Spacer(100)) { Gap = 0 };
        Table table = new(200) { Padding = 0, Header = [new("H")], Rows = [new(content)] };
        Assert.Equal(["a1 a2 a3"], Pages(3, new Row(content, new Column(new Spacer(70)))));
        Assert.Equal(["–a1 a2 a3"], Pages(3, new List(content)));
        Assert.Equal(["1.a1 a2 a3"], Pages(3, new List(content) { Marker = List.Numbers }));
        Assert.Equal(["H a1 a2 a3"], Pages(4, table));
        Assert.Equal(["H a1 a2 a3", "H b"], Pages(4, table with { Rows = [.. table.Rows, new("b")] }));
        Assert.Equal(["a1 a2 a3"], Pages(4, new Frame(new Row(new Frame(new Table(Width.Share()) { Padding = 1, Rows = table.Rows }) { Padding = 2 })) { Padding = 3 }));
        Assert.Equal(["a1 a2 a3", "b"], Pages(4, new Frame(content) { Padding = 5 }, "b"));
        // Too little is left for the padding at the bottom, so two lines go along with it.
        Assert.Equal(["a1 a2 a3", "a4 a5"], Pages(5, new Frame(new Column(Lines("a", 5), new Spacer(100)) { Gap = 0 }) { Padding = 3 }));

        // The frame ends where the page does.
        var frame = new Frame(content) { Padding = 5, Background = Colour.Grey(200) };
        Assert.Equal([4 * LineHeight + 0.5], Heights((Document(frame) with { Page = Small(4) }).Read()), (a, b) => Math.Abs(a - b) < 0.02);
    }

    [Fact]
    public void Room_that_begins_a_page_stays_but_not_what_is_left_of_it()
    {
        Frame high = new(Lines("a", 2)) { MinHeight = 90 }, next = new("b") { MinHeight = 95, Id = "b" };
        var page = new PageSetup { Width = 200, Height = 100, Margins = 0 };
        var result = (Document(high, new Spacer(40), next) with { Page = page, Gap = 4 }).Print();
        Assert.Equal((2, 2), (result.Pages, result.Places["b"]));
        // Here the page ends in the gap above the empty room.
        var file = (Document(high, new Spacer(40), "b") with { Page = page, Gap = 12 }).Read();
        Assert.Equal(file.Text(1)[0].Top + 40 + 12, file.Text(2)[0].Top, 0.02);
    }

    [Fact]
    public void Empty_room_does_not_part_a_heading_from_its_text()
    {
        var heading = new Heading(1, "H") { Style = new() { Size = 10 } };
        Assert.Equal(["a1 a2 a3", "H b1 b2"], Pages(5, Lines("a", 3), heading, new Spacer(LineHeight / 2), Lines("b", 2)));
        Assert.Equal(["a1 a2 a3", "H b1 b2"], Pages(5, Lines("a", 3), heading, new Spacer(LineHeight * 2), Lines("b", 2)));
        Assert.Equal(["a1 a2 a3", "H b1 b2"], Pages(5, Lines("a", 3), new Column(heading, new Spacer(1), new Spacer(2)), Lines("b", 2)));
        Assert.Equal(["a1 a2 a3 H"], Pages(4, Lines("a", 3), heading, new Spacer(5))); // nothing follows
    }

    [Theory]
    [InlineData(400, false)]
    [InlineData(450, false)]
    [InlineData(290, true)]
    [InlineData(0, false)]
    public void A_frame_keeps_the_height_it_was_asked_to_have(int above, bool keep)
    {
        var frame = new Frame(Lines("a", 6)) { MinHeight = 200, Padding = 10, Background = Colour.Grey(200), KeepWithNext = keep };
        var file = (Document(new Frame("x") { MinHeight = above }, frame, "y") with { Page = new() { Width = 200, Height = 500, Margins = 0 }, Gap = 0 }).Read();
        Assert.Equal([200], Heights(file), (a, b) => Math.Abs(a - b) < 0.02);
    }

    [Fact]
    public void A_frame_asked_to_be_higher_than_a_page_goes_on_until_it_is()
    {
        var page = new PageSetup { Width = 200, Height = 100, Margins = 0 };
        foreach (var lines in new[] { 1, 2, 5, 8, 12 })
        {
            var frame = new Frame(Lines("a", lines)) { MinHeight = 250, Padding = 5, Background = Colour.Grey(200) };
            var file = (Document(frame, "b") with { Page = page, Gap = 0 }).Read();
            Assert.Equal([100, 100, 50], Heights(file), (a, b) => Math.Abs(a - b) < 0.02);
            Assert.Equal("b", file.Lines(3)[^1]);
            file = (Document(frame with { Content = new Spacer(lines * 30), MinHeight = 220 }) with { Page = page }).Read(); // nothing in it to divide
            Assert.Equal([100, 100, 20], Heights(file), (a, b) => Math.Abs(a - b) < 0.02);
            // One that nobody can see leaves no empty page behind.
            Assert.Equal(lines > 7 ? 2 : 1, (Document(frame with { Background = null }) with { Page = page }).Print().Pages);
        }
    }

    [Fact]
    public void A_table_without_rows_may_end_where_the_page_does()
    {
        var table = new Table(200) { Padding = 0, Header = [new("H")] };
        foreach (var less in new[] { 0, 0.004, 0.009 })
        {
            var document = Document(table, new Spacer(30)) with { Page = new() { Width = 200, Height = LineHeight - less, Margins = 0 }, Gap = 0 };
            Assert.Equal(["H"], document.Read().Lines(1));
        }
    }

    [Fact]
    public void A_frame_nobody_can_see_takes_as_much_room_as_one_with_a_background()
    {
        var page = new PageSetup { Width = 200, Height = 100, Margins = 0 };
        Frame high = new("a") { MinHeight = 150 }, empty = new(new Spacer(0)) { MinHeight = 40 };
        foreach (var blocks in new Block[][]
        {
            [high, "b"], [new Column(high), "b"], [new Frame(high), "b"], [new Row(high), "b"], [new List(high), "b"], [new Frame("a") { MinHeight = 80 }, empty, "b"],
            [new Column(new Frame("a") { MinHeight = 80 }, empty), "b"], [new Row(new Column(new Frame("a") { MinHeight = 80 }, empty) { Gap = 0 }), "b"],
        })
        {
            double[] tops = [.. new[] { false, true }.Select(seen => (Document([.. blocks.Select(block => Seen(block, seen))]) with { Page = page, Gap = 0 }).Read().Text(2)[^1].Top)];
            Assert.Equal(tops[1], tops[0], 0.02);
            Assert.True(tops[0] > 40, $"{tops[0]}");
        }

        static Block Seen(Block block, bool seen) => block switch
        {
            Frame frame => frame with { Content = Seen(frame.Content, seen), Background = seen ? Colour.Grey(200) : null },
            Column column => new Column([.. column.Blocks.Select(inside => Seen(inside, seen))]) { Gap = column.Gap },
            Row row => new Row([.. row.Items.Select(item => item with { Content = Seen(item.Content, seen) })]),
            List list => new List([.. list.Items.Select(item => Seen(item, seen))]),
            _ => block,
        };
    }

    [Fact]
    public void Pages_that_end_just_where_a_block_does_are_like_any_other()
    {
        // All heights are whole tens, give or take what rounding may do, so blocks and pages end together all the time.
        var several = 0;
        for (var seed = 0; seed < 3000; seed++)
        {
            double[] off = [0, 0, 0.004, -0.004, 1e-13, -1e-13];
            var pages = new List<string>();
            foreach (var seen in new[] { false, true })
            {
                var random = new Random(seed);
                var names = 0;
                var document = Document(Some(0)) with { Page = new() { Width = 200, Height = random.Next(3, 12) * 10 + off[random.Next(6)], Margins = 0 }, Gap = 0 };
                var done = document.ToPdf() as PdfResult.Done;
                Assert.True(done is not null, $"{seed} was refused");
                if (seen && done.Pages > 1) several++;
                // A frame has the same height whether it can be seen or not, so all that follows stands on the same page.
                pages.Add(string.Join(' ', done.Places.OrderBy(place => place.Key, StringComparer.Ordinal)));

                Block Any(int depth) => random.Next(depth > 3 ? 4 : 9) switch
                {
                    0 => Named(),
                    1 => new Spacer(Tens(6)),
                    2 => new Table(Width.Share()) { Padding = 0, Header = [new(Named(false))] },
                    3 => new Table(Width.Share()) { Padding = 0 },
                    4 => new Frame(Some(depth)) { MinHeight = Tens(20), Background = seen ? Colour.Grey(200) : null },
                    5 => new Row(Some(depth), Some(depth)),
                    6 => new List(Some(depth)) { Indent = 0 },
                    7 => new Table(Width.Share()) { Padding = 0, Rows = [new(Some(depth)), new(Some(depth))] },
                    _ => Some(depth),
                };

                Column Some(int depth) => new([Named(), .. Enumerable.Range(0, random.Next(0, 4)).Select(_ => Any(depth + 1))]);

                Frame Named(bool id = true) => new("a") { MinHeight = 10, Width = 20, Style = new() { Size = 8 }, Id = id ? $"n{names++}" : null };

                double Tens(int most) => random.Next(1, most) * 10 + off[random.Next(6)];
            }
            Assert.True(pages[0] == pages[1], $"{seed}: {pages[0]} but {pages[1]}");
        }
        Assert.True(several > 1000, $"Only {several} had more than one page.");
    }

    /// <summary>The heights of all rectangles that are filled, page after page.</summary>
    private static double[] Heights(PrintedFile file) =>
        [.. file.Pages.SelectMany(page => System.Text.Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(page), "Contents"))).Split('\n'))
            .Where(line => line.EndsWith(" re f", StringComparison.Ordinal)).Select(line => double.Parse(line.Split(' ')[^3], System.Globalization.CultureInfo.InvariantCulture))];

    [Fact]
    public void The_last_page_always_has_something_on_it()
    {
        var several = 0;
        for (var seed = 0; seed < 1500; seed++)
        {
            var random = new Random(seed);
            var document = Document(Some(-1)) with
            {
                Page = new() { Width = 300, Height = random.Next(80, 200), Margins = random.Next(0, 10) }, Gap = random.Next(0, 15),
            };
            if (document.ToPdf() is not PdfResult.Done { Pages: > 1 } done) continue;
            several++;
            Assert.True(new PrintedFile(done.Bytes).Text(done.Pages).Count > 0, $"{seed}: page {done.Pages} is empty");

            // Whatever holds other blocks holds a text as well, and all kinds of empty room around it.
            Block Any(int depth) => ((Block)(random.Next(depth > 3 ? 4 : 9) switch
            {
                0 or 1 => (Block)Lines("a", random.Next(1, 12)),
                2 or 3 => new Spacer(random.Next(1, 90)),
                4 => Some(depth),
                5 => new Row(Some(depth), Some(depth)) { Align = (VerticalAlign)random.Next(4) },
                6 when random.Next(2) == 0 => new Frame(Some(depth)) { Padding = random.Next(0, 9), Background = Colour.Grey(200) },
                6 => new Frame(Some(depth)) { MinHeight = random.Next(0, 70) },
                7 => new List(Some(depth), Some(depth)) { Indent = 15 },
                _ => new Table(Width.Share(), Width.Share())
                {
                    Padding = random.Next(0, 5),
                    Rows = [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => new TableRow(new Cell(Some(depth)) { Padding = random.Next(4) == 0 ? new Sides(random.Next(0, 9), random.Next(0, 30)) : null }, new Cell(Some(depth))) { Padding = random.Next(3) == 0 ? random.Next(0, 9) : null })],
                },
            })) with { KeepWithNext = random.Next(5) == 0, KeepTogether = random.Next(5) == 0 };

            Column Some(int depth)
            {
                var blocks = Enumerable.Range(0, random.Next(0, 3)).Select(_ => Any(depth + 1)).ToList();
                blocks.Insert(random.Next(blocks.Count + 1), Lines("b", random.Next(1, 5)));
                return new([.. blocks]) { Gap = random.Next(0, 9) };
            }
        }
        Assert.True(several > 500, $"Only {several} had more than one page.");
    }

    [Fact]
    public void A_mark_wider_than_its_place_moves_the_items()
    {
        var file = (Document(new List("a", "b") { Marker = number => $"Załącznik nr {number}", Indent = 10 }) with { Page = Small(4) }).Read();
        var pieces = file.Text(1);
        Assert.Equal(["Załącznik nr 1", "a", "Załącznik nr 2", "b"], pieces.Select(piece => piece.Text));
        Assert.Equal(pieces[0].X + pieces[0].Width + 3, pieces[1].X, 0.05);
        Assert.Equal(28, (Document(new List("a") { Marker = List.Numbers }) with { Page = Small(4) }).Read().Text(1)[1].X);
    }

    [Fact]
    public void Shares_keep_their_proportions_and_still_have_room()
    {
        var row = new Row(new RowItem("xxxxxx xxxxxx", Width.Auto), new QrCode("Q") { Size = 30 }, "a");
        (Document(row) with { Page = new() { Width = 100, Height = 100, Margins = 0 } }).Print();
    }

    [Fact]
    public void Room_for_a_header_is_not_kept_for_another_section_that_comes_to_its_page()
    {
        // With one digit for the number of pages the second section starts on page 67, with two on page 100 and with three on page 198.
        PageSetup page = Small(4) with { Gap = 0, Footer = new Frame(new Paragraph(new PageCount())) { Width = 6 } }, next = Small(4) with { Gap = 0, Header = "H" };
        var document = Document(Lines("L", 197) with { LinesTogether = 1 }, new PageBreak(next) { Id = "tail" }, "B") with { Page = page, Gap = 0 };
        var result = document.Print();
        Assert.Equal((198, 198), (result.Pages, result.Places["tail"]));
        var file = new PrintedFile(result.Bytes);
        Assert.Equal("L100198", string.Concat(file.Lines(100)));
        Assert.Equal(["H", "B"], file.Lines(198));
    }

    [Fact]
    public void A_list_may_count_to_the_last_number()
    {
        var list = new List("A") { Start = int.MaxValue, Marker = List.Numbers };
        Assert.Equal("2147483647.A", string.Concat(Document(list).Read().Lines(1)));
        Assert.Equal(DocumentRejection.WrongNumber, Document(new List("A", "B") { Start = int.MaxValue, Marker = List.Numbers }).Refuse());
        Document(new List() { Start = int.MaxValue }).Print();
    }
}
