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
        // The header is as wide as four digits. With five it takes two lines, which leaves one line of the text on a page instead of two.
        var file = Document(Lines("a", 20_100)) with { Page = Small(3) with { Gap = 0, Header = new Frame(new Paragraph(new PageNumber())) { Width = 23 } } };
        var done = file.Print(new() { MaxPages = 30_000 });
        Assert.Equal(20_100, done.Pages);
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
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), clock.Elapsed.ToString());
    }
}
