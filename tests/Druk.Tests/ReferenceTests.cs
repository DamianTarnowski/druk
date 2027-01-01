using System.Xml.Linq;
using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Numbers of pages in the text, lists of contents, leaders, and text that is cut short or kept whole.</summary>
public class ReferenceTests
{
    [Fact]
    public void Numbers_of_pages_are_true_even_when_they_move_the_pages()
    {
        // Ten references, and every digit counts: the block they speak of stands just where a longer number pushes it to the next page.
        for (var lines = 1; lines < 60; lines++)
        {
            var document = Document(new Paragraph("p ", new PageOf("x"), " ", new PageOf("y"), " ", new PageOf("x")), Lines("a", lines), new Paragraph("here") { Id = "x" }, Lines("b", 30), new Paragraph("there") { Id = "y" }) with { Page = Small(4) with { Width = 45 } };
            var done = document.Print();
            var file = new PrintedFile(done.Bytes);
            Assert.Equal($"p {done.Places["x"]} {done.Places["y"]} {done.Places["x"]}", string.Join(' ', Enumerable.Range(1, 2).SelectMany(file.Lines)).Split(" a1")[0].Replace("\u2007", ""));
            Assert.Contains("here", file.Lines(done.Places["x"]));
        }
    }

    [Fact]
    public void A_list_of_contents_shows_the_headings_and_their_pages()
    {
        var body = new List<Block> { new Heading(1, "Contents") { Bookmark = false }, new Contents { Levels = 2 }, new PageBreak() };
        for (var i = 1; i <= 12; i++) body.AddRange([new Heading(2, $"Part {i}"), Lines("x", 40), new Row(new Column(new Heading(3, "In ", new Text("a row")))), new Heading(4, "Too deep"), new PageBreak()]);
        var done = Document(body).Print();
        var file = new PrintedFile(done.Bytes);
        var lines = file.Lines(1);
        Assert.Equal("Contents", lines[0]);
        Assert.Equal(25, lines.Count);
        Assert.Matches(@"^Part 1\.{20,}2$", lines[1]);
        Assert.Matches(@"^In a row\.{20,}2$", lines[2]);
        Assert.Matches(@"^Part 12\.{20,}13$", lines[23]);
        Assert.Empty(done.Places); // what the list needs for itself is nobody's business
        Assert.True(PrintedFile.References(file.Object(file.Pages[0]), "Annots").Count() >= 24);
        // Dots stand under dots, and numbers end at the edge.
        var dots = file.Text(1).Where(piece => piece.Text.StartsWith("..", StringComparison.Ordinal)).ToArray();
        var step = dots[0].Width / dots[0].Text.Length;
        Assert.All(dots, piece => Assert.InRange(Math.Abs((piece.X - dots[0].X) / step - Math.Round((piece.X - dots[0].X) / step)), 0, 0.02));
        Assert.All(file.Text(1).Where(piece => piece.Text.Length < 3 && char.IsAsciiDigit(piece.Text[0])), piece => Assert.Equal(Units.Mm(190), piece.X + piece.Width, 0.05));
    }

    [Fact]
    public void A_list_of_contents_is_read_as_one()
    {
        var document = Document(new Contents { Styles = [TextStyle.Strong, new()] }, new Heading(1, "A"), new Heading(2, "B") { Id = "b" }) with { Title = "T", Language = "en" };
        Assert.Equal("Document(TOC(TOCI(Reference(Link'A 1')) TOCI(Reference(Link'B 1'))) H1'A' H2'B')", new PrintedFile(document.Print(new() { Accessible = true }).Bytes).Structure().ToString());
        Assert.Empty(Document(new Contents(), "a").Print().Places);
    }

    [Fact]
    public void A_page_nobody_can_find_is_refused_in_its_place()
    {
        var refused = Assert.IsType<PdfResult.Rejected>(Document("a", new Column("b", new Paragraph("see ", new PageOf("no")))).ToPdf());
        Assert.Equal((DocumentRejection.WrongLink, "Body[1].Blocks[1]"), (refused.Reason, refused.Where));
        Assert.Equal(DocumentRejection.WrongLink, Document(new Paragraph(new PageOf(null!))).Refuse());
        Assert.Equal(["of 2"], (Document("a", new PageBreak(), new Paragraph("b") { Id = "end" }) with { Page = new() { Footer = new Paragraph("of ", new PageOf("end")) } }).Read().Lines(1)[1..]);
    }

    [Fact]
    public void A_leader_fills_the_line()
    {
        var file = (Document(new Paragraph("Name ", new Leader('_')), new Paragraph("a", new Leader(), "b", new Leader(' '), "c") { Align = Align.Centre }, new Paragraph("x", new Leader(' ', new() { Underline = true }), "y")) with { Page = Small(20) }).Read();
        var name = file.Text(1).Single(piece => piece.Text.StartsWith("__", StringComparison.Ordinal));
        Assert.InRange(name.X + name.Width, 204.4, 210.01);
        Assert.Equal(210, file.Text(1).Single(piece => piece.Text == "c").Width + file.Text(1).Single(piece => piece.Text == "c").X, 0.05);
        Assert.InRange(file.Text(1).Single(piece => piece.Text == "b").X, 105, 115); // two leaders share what is left
        foreach (var odd in new[] { '\n', '\uD800', '\u0301', '\0', '\u200B', '\u00AD' }) Document(new Paragraph("a", new Leader(odd), "b"), new Paragraph(new Leader(odd))).ToPdf();
    }

    [Theory]
    [InlineData(1, "one two three…")]
    [InlineData(2, "one two three/four five six…")]
    [InlineData(3, "one two three/four five six/seven eight")]
    public void Text_can_be_cut_short(int lines, string expected) =>
        Assert.Equal(expected.Split('/'), (Document(new Paragraph("one two three four five six seven eight") { MaxLines = lines }) with { Page = Small(20) with { Width = 95 } }).Read().Lines(1).Select(line => line.TrimEnd()));

    [Fact]
    public void The_result_says_what_was_cut_short()
    {
        const string Long = "one two three four five six seven eight";
        Paragraph Cut(int lines) => new(Long) { MaxLines = lines };
        var page = Small(20) with { Width = 95 };
        IReadOnlyList<string> Of(params IReadOnlyList<Block> body) => (Document(body) with { Page = page }).Print().Shortened;
        Assert.Equal(["Body[1]"], Of(Cut(3), Cut(2), new Paragraph(Long)));
        Assert.Equal(["Body[0].Rows[1].Cells[0]"], Of(new Table(Width.Share()) { Rows = [new("a"), new(new Cell(Cut(1)))] }));
        // What was tried and thrown away does not count, and what is printed in its place does.
        Assert.Empty(Of(new FirstThatFits(new Column(Cut(1), Cut(3)), "short") { MaxHeight = 20 }));
        Assert.Equal(["Body[0].Variants[1]"], Of(new FirstThatFits(new Paragraph(Long), Cut(1)) { MaxHeight = 20 }));
        // A footer comes back on every page and stays one place. Pages that are laid out again for a page number are not counted twice.
        var pages = Document(Cut(1), new Paragraph("see ", new PageOf("b")), new PageBreak(), new Paragraph("b") { Id = "b" }) with { Page = page with { Footer = Cut(1) } };
        Assert.Equal(["Body[0]", "Page.Footer"], pages.Print().Shortened);
    }

    [Fact]
    public void A_text_of_one_line_leaves_the_others_their_room()
    {
        const string Address = "https://example.com/one/two/three/four/five/six/seven/eight";
        var row = new Row(new RowItem("The office of somebody", Width.Auto), new Paragraph("About: " + Address) { MaxLines = 1, Align = Align.Right }) { Gap = 10 };
        var file = (Document(row) with { Page = Small(20) with { Width = 260 } }).Read();
        var text = Assert.Single(file.Lines(1));
        Assert.StartsWith("The office of somebody", text);
        Assert.EndsWith("…", text);
        Assert.Contains("About: https://exam", text); // and not only the word before the long one
        Assert.InRange(file.Text(1).Max(piece => piece.X + piece.Width), 240, 250.02);
        // A word that is not that long goes as a whole, and nothing is taken from after the end of a line.
        Assert.Equal(["one two…"], (Document(new Paragraph("one two threefour") { MaxLines = 1 }) with { Page = Small(20) with { Width = 70 } }).Read().Lines(1));
        Assert.Equal(["a…"], Document(new Paragraph("a\n" + Address) { MaxLines = 1 }).Read().Lines(1));
        // As wide as the text, with room for the ellipsis when it is certain to come.
        Assert.Equal(["ab…", "x"], [.. (Document(new Table(Width.Auto.AtMost(300), Width.Share()) { Padding = 0, Rows = [new(new Paragraph("ab\nc") { MaxLines = 1 }, "")] }, "x")).Read().Lines(1)]);
    }

    [Fact]
    public void What_is_cut_short_always_fits()
    {
        foreach (var width in Enumerable.Range(40, 60))
        {
            var file = (Document(new Paragraph("Zażółć gęślą ", new Text("jaźń", TextStyle.Strong), " i jeszcze trochę\ntekstu") { MaxLines = 1, Align = Align.Justify }) with { Page = Small(20) with { Width = width } }).Read();
            var line = Assert.Single(file.Lines(1));
            Assert.EndsWith("…", line);
            Assert.InRange(file.Text(1).Max(piece => piece.X + piece.Width), 0, width - 10 + 0.02);
        }
        Assert.Equal(["a…"], Document(new Paragraph("a\nb") { MaxLines = 1 }).Read().Lines(1));
        Assert.Equal(["", "b…"], (Document(new Paragraph("\nb\nc") { MaxLines = 2 }).Read().Lines(1) is var lines ? lines.Prepend("") : []).ToArray());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph("a") { MaxLines = 0 }).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, (Document(new Paragraph("Zażółć") { MaxLines = 1 }) with { Page = Small(20) with { Width = 30 } }).Refuse());
    }

    [Fact]
    public void Amounts_stay_whole()
    {
        var table = new Table(new TableColumn(Width.Share()), new TableColumn(Width.Auto) { Style = new() { Unbroken = true, Bold = true } })
        {
            Padding = 0,
            Header = [new("What", "How much it is")],
            Rows = [new("A very long name of a thing that is sold here", "1 234 567.89 EUR"), new(new Cell("b"), "2 x 3-pack") { Style = new() { Bold = false } }],
        };
        var file = (Document(table) with { Page = Small(20) with { Width = 170 } }).Read();
        var amounts = file.Text(1).Where(piece => piece.Text is "1 234 567.89 EUR" or "2 x 3-pack").ToArray();
        Assert.Equal(["LiberationSans-Bold", "LiberationSans"], amounts.Select(piece => piece.Font));
        Assert.Contains("LiberationSans-Bold", file.Text(1).First(piece => piece.Text.StartsWith("How", StringComparison.Ordinal)).Font); // the header has a look of its own
        // Where there is no room even so, it breaks between words rather than inside one.
        Assert.Equal(["10 000", "EUR"], (Document(new Paragraph(new Text("10 000 EUR", new() { Unbroken = true }))) with { Page = Small(20) with { Width = 55 } }).Read().Lines(1).Select(line => line.TrimEnd()));
    }

    [Fact]
    public void A_reference_in_a_heading_is_in_contents_titles_and_bookmarks()
    {
        var document = Document(new Contents(), new Heading(1, "Exception to clause ", new NumberOf("point")), new List(new Paragraph("One"), new Paragraph("Two") { Id = "point" }) { Marker = List.Numbers }) with
        {
            Page = Small(20) with { Height = 400, Header = new Paragraph("On: ", new RunningTitle()) },
        };
        var file = document.Read();
        var lines = file.Lines(1).ConvertAll(line => line.Replace('\u00A0', ' '));
        Assert.Contains("On: Exception to clause 2", lines);
        Assert.Equal(3, lines.Count(line => line.Contains("Exception to clause 2", StringComparison.Ordinal)));
        var word = DocxTests.Part(DocxTests.Word(document), "word/document.xml");
        XNamespace W = word.Name.Namespace;
        Assert.Equal(2, word.Descendants(W + "p").Count(one => string.Concat(one.Descendants(W + "t").Select(text => text.Value)).Replace('\u00A0', ' ').StartsWith("Exception to clause 2", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_column_that_goes_counts_with_what_it_says()
    {
        var gone = new TextStyle { Change = new(ChangeKind.Deleted) };
        var kept = new TextStyle { Change = new(ChangeKind.Inserted) };
        var points = new List(new Paragraph("Old"), new Paragraph("New") { Style = kept, Id = "x" }) { Marker = List.Numbers };
        // The cell of the first row reaches into the second one, so the first cell there stands in the last column.
        var table = new Table(Width.Share(), new(Width.Share()) { Style = gone }) { Rows = [new(new Cell("a") { Rows = 2 }, "b"), new(new Cell(points))] };
        var document = Document(table);
        Assert.Equal("See 1", Document(table, new Paragraph("See ", new NumberOf("x"))).Read().Lines(1)[^1].Replace('\u00A0', ' '));
        // What the column says of its cells goes with the changes.
        var after = document.AcceptChanges().Read().Lines(1);
        Assert.Equal(["a"], after);
        Assert.Contains("ab", document.RejectChanges().Read().Lines(1));
    }
}
