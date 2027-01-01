using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>What lies under pages.</summary>
public class BackgroundTests
{
    private static readonly Drawing Square = new(100, 100, new Shape.Rectangle(0, 0, 100, 100) { Fill = Colour.Grey(200) });

    private static readonly Picture Wide = Picture.FromPixels(40, 10, new byte[40 * 10 * 4]);

    private static Document On(PageSetup page, params IReadOnlyList<Block> body) => Document(body) with { Page = page };

    private static string Drawn(PrintedFile file, int page = 1) => Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[page - 1]), "Contents")));

    private static string Said(PrintedFile file, int page) => string.Join('|', file.Text(page).Select(piece => piece.Text));

    private static PdfResult.Rejected Refused(PageSetup page, PdfOptions? options = null) => Assert.IsType<PdfResult.Rejected>(On(page, "Text").ToPdf(options));

    [Fact]
    public void A_picture_or_a_drawing_covers_the_whole_paper()
    {
        var page = new PageSetup { Width = 200, Height = 400, Margins = 20 };
        // Four times as wide as high: as high as the paper it is 1600 wide, and the middle of it is seen.
        Assert.Contains("1600 0 0 400 -700 0 cm", Drawn(On(page with { Background = new Image(Wide) }, "Text").Read()));
        // A square of 400 on 200, with 100 cut off on each side.
        Assert.Contains("4 0 0 -4 -100 400 cm", Drawn(On(page with { Background = Square }, "Text").Read()));
        // One with a size has it, in the corner of the paper and not of the margins.
        Assert.Contains("80 0 0 20 0 380 cm", Drawn(On(page with { Background = new Image(Wide) { Width = 80 } }, "Text").Read()));
        Assert.Contains("80 0 0 20 120 380 cm", Drawn(On(page with { Background = new Image(Wide) { Width = 80, Align = Align.Right } }, "Text").Read()));
    }

    [Fact]
    public void It_lies_under_everything_and_takes_no_room()
    {
        var page = new PageSetup { Header = "Header", Footer = "Footer" };
        IReadOnlyList<Block> body = [.. Enumerable.Range(0, 200).Select(i => new Paragraph($"Line {i}"))];
        PrintedFile plain = On(page, body).Read(), under = On(page with { Background = "Below" }, body).Read();
        Assert.True(plain.Pages.Count > 1);
        Assert.Equal(plain.Pages.Count, under.Pages.Count);
        for (var i = 1; i <= plain.Pages.Count; i++)
        {
            var first = under.Text(i)[0];
            Assert.Equal(("Below", 0), (first.Text, first.X));
            Assert.Equal(plain.Text(i).Select(piece => (piece.Text, piece.X, piece.Top)), under.Text(i).Skip(1).Select(piece => (piece.Text, piece.X, piece.Top)));
        }
    }

    [Fact]
    public void The_first_page_may_have_its_own_or_none()
    {
        var page = new PageSetup { Width = 200, Height = 100, Margins = 20, Background = new Paragraph("Under ", new PageNumber(), " of ", new PageCount()), FirstBackground = "Cover" };
        var file = On(page, "One", new PageBreak(), "Two", new PageBreak(new() { Background = "Other", FirstBackground = "Never" }), "Three").Read();
        Assert.Equal("Cover|One", Said(file, 1));
        Assert.Equal("Under 2 of 3Two", Said(file, 2).Replace("|", ""));
        Assert.Equal("Other|Three", Said(file, 3));
        Assert.Equal("One", Said(On(page with { FirstBackground = new Column() }, "One").Read(), 1));
    }

    [Fact]
    public void It_is_not_read_aloud_and_needs_no_description()
    {
        var file = new PrintedFile((On(new() { Background = new Column(new Image(Wide), Square, "Below") }, "Text") with { Title = "Title", Language = "en" }).Print(new() { Standard = PdfStandard.PdfA2a }).Bytes);
        Assert.StartsWith("/Artifact <</Type /Pagination", Drawn(file).TrimStart());
        Assert.Equal("Document(P'Text')", file.Structure().ToString());
    }

    [Fact]
    public void What_is_wrong_with_it_is_said_with_its_place()
    {
        var high = Refused(new() { Background = new Spacer(900) });
        Assert.Equal((DocumentRejection.TooLarge, "Page.Background"), (high.Reason, high.Where));
        Assert.Equal("Page.FirstBackground.Blocks[1]", Refused(new() { FirstBackground = new Column("a", new Image(null!)) }).Where);
        Assert.IsType<PdfResult.Rejected>(On(new() { Background = new Image(null!) }, "Text").ToPdf());
        Assert.IsType<PdfResult.Rejected>(On(new() { Background = new Drawing(0, 5) }, "Text").ToPdf());
        Assert.IsType<PdfResult.Rejected>(On(new() { Background = new Drawing(double.NaN, 5) }, "Text").ToPdf());
        Assert.IsType<PdfResult.Rejected>(On(new() { Background = new Drawing(1_000_000, 0.01) }, "Text").ToPdf()); // it would be wider than anything may be
    }

    [Fact]
    public void Word_gets_one_picture_and_a_note_about_the_rest()
    {
        var page = new PageSetup { Width = 200, Height = 400, Margins = 20, Background = new Image(Wide), FirstBackground = Square };
        var done = Assert.IsType<DocxResult.Done>(On(page, "One", new PageBreak(), "Two").ToDocx());
        Assert.Empty(done.Changes);
        using var archive = new ZipArchive(new MemoryStream(done.Bytes));
        var headers = archive.Entries.Where(entry => entry.FullName.StartsWith("word/header")).Select(entry =>
        {
            using var stream = entry.Open();
            return XDocument.Load(stream);
        }).ToList();
        Assert.Equal(2, headers.Count);
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var anchors = headers.SelectMany(header => header.Descendants(wp + "anchor")).ToList();
        Assert.Equal(["1", "1"], anchors.Select(anchor => (string)anchor.Attribute("behindDoc")!));
        Assert.Equal([(-700 * 12700L, 0L), (-100 * 12700L, 0L)], anchors.Select(anchor => ((long)anchor.Element(wp + "positionH")!, (long)anchor.Element(wp + "positionV")!)).Order());

        var change = Assert.Single(Assert.IsType<DocxResult.Done>(On(new() { Background = new Column("Below") }, "One").ToDocx()).Changes);
        Assert.Equal((DocxChangeKind.Background, "Page.Background"), (change.Kind, change.Where));
        Assert.Equal("Page.Background", Assert.IsType<DocxResult.Rejected>(On(new() { Background = new Spacer(900) }, "One").ToDocx()).Where);
    }
}
