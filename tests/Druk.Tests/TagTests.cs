using System.Text;
using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Files for people who hear the page rather than see it.</summary>
public class TagTests
{
    private static readonly PdfOptions Accessible = new() { Accessible = true };

    private static readonly Picture Dot = Picture.FromPixels(1, 1, [0, 0, 0, 255]);

    private static Document Titled(params IReadOnlyList<Block> body) => Document(body) with { Title = "T", Language = "en" };

    private static PrintedFile.Element Tree(Document document) => new PrintedFile(document.Print(Accessible).Bytes).Structure();

    [Fact]
    public void Every_kind_of_block_becomes_what_it_is()
    {
        var tree = Tree(Titled(
            new Heading(1, "Title"),
            new Paragraph("One ", new Text("two", TextStyle.Strong), " three"),
            new Column("a", new Frame("b") { Background = Colour.Grey(200), Border = new(1, Colour.Black) }),
            new Row("c", "d"),
            new List("e", new Column("f", new List("g"))) { Marker = List.Numbers },
            new Rule(new(1, Colour.Black)), new Spacer(5), "",
            new Image(Dot) { Description = "A dot" }, new Image(Dot) { Description = "" },
            new QrCode("h")));
        Assert.Equal("Document(H1'Title' P'One two three' P'a' P'b' P'c' P'd' L(LI(Lbl'1.' LBody'e') LI(Lbl'2.' LBody(P'f' L(LI(Lbl'–' LBody'g'))))) Figure'' Figure'')", tree.ToString());
        Assert.Contains("/ListNumbering /Decimal", tree.All.First(element => element.Kind == "L").Dictionary);
        Assert.Contains("/ListNumbering /Disc", tree.All.Last(element => element.Kind == "L").Dictionary);
        var figures = tree.All.Where(element => element.Kind == "Figure").ToArray();
        Assert.Contains("/Alt (A dot)", figures[0].Dictionary);
        Assert.Contains("/Alt (h)", figures[1].Dictionary);
        Assert.All(figures, figure => Assert.Matches(@"/BBox \[[\d.]+ [\d.]+ [\d.]+ [\d.]+\]", figure.Dictionary));
    }

    [Fact]
    public void Tables_say_which_cells_name_what()
    {
        var tree = Tree(Titled(new Table(new TableColumn(Width.Auto) { NamesRows = true }, 50, 50)
        {
            Header = [new("", new Cell("Both") { Columns = 2 }), new("Name", "A", "B")],
            Rows = [new("x", "1", ""), new(new Cell("y") { Rows = 2 }, new Cell(new Column("2", "3")), "4"), new("5", new Cell(null))],
        }));
        Assert.Equal("Document(Table(THead(TR(TH TH'Both') TR(TH'Name' TH'A' TH'B')) TBody(TR(TH'x' TD'1' TD) TR(TH'y' TD(P'2' P'3') TD'4') TR(TD'5' TD))))", tree.ToString());
        Assert.Contains("/Scope /Column /ColSpan 2", tree.All.Single(element => element.ToString() == "TH'Both'").Dictionary);
        Assert.Contains("/Scope /Row /RowSpan 2", tree.All.Single(element => element.ToString() == "TH'y'").Dictionary);
        Assert.Contains("/A <</O /Table /Summary (Who has what)>>", Tree(Titled(new Table(50) { Rows = [new("a")], Description = "Who has what" })).All.Single(element => element.Kind == "Table").Dictionary);
        Assert.Equal("Document(Table(TR(TD'a')))", Tree(Titled(new Table(50) { Rows = [new("a")] })).ToString());
        Assert.Equal("Document(Table(TR(TH'a')))", Tree(Titled(new Table(50) { Header = [new("a")] })).ToString());
    }

    [Fact]
    public void What_goes_over_to_another_page_stays_one_thing()
    {
        var table = new Table(100, 100) { Header = [new("Left", new Paragraph(new Link("https://example.com", "Right")))], Rows = [.. Enumerable.Range(1, 9).Select(i => new TableRow($"a{i}", $"b{i}"))] };
        var document = Titled(new Paragraph(string.Join(' ', Enumerable.Range(1, 60).Select(i => "word" + i))), table) with
        {
            Page = Small(9) with { Header = new Paragraph("Top ", new Link("https://example.org", "home")), Footer = new Paragraph(new PageNumber()), Watermark = new("DRAFT") },
        };
        var file = new PrintedFile(document.Print(Accessible).Bytes);
        Assert.True(file.Pages.Count > 4);
        var tree = file.Structure();
        // The header of the table is read once, and the link at the top of all the pages once as well, at the end.
        Assert.Equal($"Document(P'{string.Join(' ', Enumerable.Range(1, 60).Select(i => "word" + i))}' Table(THead(TR(TH'Left' TH(Link'Right'))) TBody({string.Join(' ', Enumerable.Range(1, 9).Select(i => $"TR(TD'a{i}' TD'b{i}')"))})) P(Link))", tree.ToString());
    }

    [Fact]
    public void Words_at_the_ends_of_lines_do_not_run_together()
    {
        static string Said(params Inline[] content) => Tree(Titled(new Paragraph(content) { Align = Align.Justify }) with { Page = Small(20) with { Width = 80 } }).Text;
        Assert.Equal("one two three four five six", Said("one two three four five six"));
        Assert.Equal("one two", Said("one\ntwo"));
        Assert.Equal("constitu\u00ADtional reform-minded", Said("con\u00ADstitu\u00ADtional reform-minded")); // only where a word is divided
        Assert.Equal("Donaudampfschifffahrtsgesellschaft", Said("Donaudampfschifffahrtsgesellschaft")); // cut, as nothing else is left
    }

    [Fact]
    public void Links_are_elements_with_words_of_their_own()
    {
        var file = new PrintedFile(Titled(new Paragraph("See ", new Link("https://example.com/long", "a page ", new Text("on this", TextStyle.Strong), " and more of it that goes on"), " or ", new Link("#x", "here"), new Link("#x", "there"), "."), new Paragraph("x") { Id = "x" }) is var document
            ? (document with { Page = Small(20) with { Width = 120 } }).Print(Accessible).Bytes : []);
        Assert.Equal("Document(P('See ' Link'a page on this and more of it that goes on ' 'or ' Link'here' Link'there' '.') P'x')", file.Structure().ToString().Replace("on' ' or", "on ' 'or"));
        var links = file.Pages.SelectMany(page => PrintedFile.References(file.Object(page), "Annots")).Select(file.Object).ToArray();
        Assert.True(links.Length >= 5);
        Assert.Contains(links, link => link.Contains("/Contents (a page on this and more of it that goes on)"));
        Assert.Contains(links, link => link.Contains("/Contents (here)"));
    }

    [Fact]
    public void Levels_of_headings_never_leave_one_out() =>
        Assert.Equal("Document(H1'a' H2'b' H2'c' H3'd' H1'e' H1'f' H2'g')", Tree(Titled(new Heading(2, "a"), new Heading(6, "b"), new Heading(4, "c"), new Heading(5, "d"), new Heading(2, "e"), new Heading(1, "f"), new Heading(3, "g"))).ToString());

    [Fact]
    public void What_somebody_could_not_hear_is_refused()
    {
        (DocumentRejection, string?) Refused(Document document) => document.ToPdf(Accessible) is PdfResult.Rejected no ? (no.Reason, no.Where) : default;
        Assert.Equal((DocumentRejection.NotAccessible, "Title"), Refused(Document("a") with { Language = "en" }));
        Assert.Equal((DocumentRejection.NotAccessible, "Language"), Refused(Document("a") with { Title = "a" }));
        Assert.Equal((DocumentRejection.NotAccessible, "Language"), Refused(Document("a") with { Title = "a", Language = "po polsku" }));
        Assert.Equal((DocumentRejection.NotAccessible, "Body[1].Items[0]"), Refused(Titled("a", new Row(new Image(Dot)))));
        Assert.Equal((DocumentRejection.TooLarge, "Body[0]"), Refused(Titled(new Image(Dot) { Description = new('ż', 20_000) })));
        Assert.Equal(default, Refused(Titled("a") with { Page = new() { Header = new Image(Dot) } })); // nobody hears it anyway
        var icon = new Paragraph("\uE000");
        Assert.Equal(DocumentRejection.NotAccessible, Refused(Titled(icon)).Item1);
        foreach (var standard in new[] { PdfStandard.PdfA2a, PdfStandard.PdfA3a }) Assert.Equal(DocumentRejection.NotAccessible, Document("a").Refuse(new() { Standard = standard }));
    }

    [Fact]
    public void The_file_says_that_it_is_accessible()
    {
        static string Xmp(PdfOptions options) => new PrintedFile(Titled("a").Print(options).Bytes) is var file ? Encoding.UTF8.GetString(file.Stream(PrintedFile.Reference(file.Root, "Metadata"))) : "";
        Assert.DoesNotContain("pdfuaid", Xmp(new() { Standard = PdfStandard.PdfA2u }));
        Assert.Contains("<pdfuaid:part>1<", Xmp(Accessible));
        var archive = Xmp(new() { Standard = PdfStandard.PdfA2a });
        Assert.Contains("<pdfuaid:part>1<", archive);
        Assert.Contains("<pdfaid:conformance>A<", archive);
        System.Xml.Linq.XDocument.Parse(archive);
    }

    [Fact]
    public void Without_tags_nothing_is_marked()
    {
        var file = Titled(new Heading(1, "a"), new Image(Dot)).Read();
        Assert.DoesNotContain("StructTreeRoot", file.Root);
        Assert.DoesNotContain("BDC", Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[0]), "Contents"))));
    }

    [Fact]
    public void Headings_with_nothing_in_them_do_not_count()
    {
        var file = new PrintedFile((Document(new Heading(1, " \u00AD"), new Heading(2, "A"), new Heading(3, "B")) with { Title = "T", Language = "en" }).Print(Accessible).Bytes);
        Assert.Equal("Document(H1'A' H2'B')", file.Structure().ToString());
    }

    [Theory]
    [InlineData("", "None")]
    [InlineData("•", "Disc")]
    [InlineData("–", "Disc")]
    [InlineData("○", "Circle")]
    [InlineData("▪", "Square")]
    [InlineData("1.", "Decimal")]
    public void A_list_says_how_it_counts(string mark, string kind)
    {
        var document = Document(new List("a", "b") { Marker = _ => mark }) with { Title = "T", Language = "en", Fallback = [Liberation.Mono] };
        Assert.Contains($"/ListNumbering /{kind}", new PrintedFile(document.Print(Accessible).Bytes).Structure().All.First(element => element.Kind == "L").Dictionary);
    }

    [Fact]
    public void Links_in_links_without_end_are_refused_and_nothing_worse()
    {
        Inline link = "a";
        for (var i = 0; i < 100_000; i++) link = new Link("https://example.com", link);
        foreach (var body in new Block[][] { [new Paragraph(link)], [new Contents(), new Heading(1, link)], [new List("x") { Marker = _ => "1" }, new Table(Width.Auto) { Rows = [new(new Cell(new Paragraph(link)))] }] })
        {
            var document = Document(body) with { Title = "T", Language = "en" };
            Assert.Equal(DocumentRejection.Misplaced, Assert.IsType<PdfResult.Rejected>(document.ToPdf(Accessible)).Reason);
            Assert.Equal(DocumentRejection.Misplaced, Assert.IsType<PdfResult.Rejected>(document.ToPdf()).Reason);
        }
    }

    [Theory]
    [InlineData("a", false)]
    [InlineData("z-123", false)]
    [InlineData("x-own", true)]
    [InlineData("pl", true)]
    [InlineData("en-GB", true)]
    [InlineData("en-", false)]
    public void A_language_is_one(string language, bool fine) =>
        Assert.Equal(fine, (Document("a") with { Title = "T", Language = language }).ToPdf(Accessible) is PdfResult.Done);

    [Fact]
    public void A_title_of_characters_nobody_can_say_is_none() =>
        Assert.Equal("Title", Assert.IsType<PdfResult.Rejected>((Document("a") with { Title = "\u0001 ", Language = "en" }).ToPdf(Accessible)).Where);
}
