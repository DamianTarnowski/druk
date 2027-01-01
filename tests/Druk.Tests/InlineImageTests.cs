using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Pictures that stand in a line of text.</summary>
public partial class InlineImageTests
{
    // 40 pixels at 96 to an inch are 30 points.
    private static readonly Picture Red = Picture.FromPixels(40, 20, [.. Enumerable.Repeat((byte[])[255, 0, 0, 255], 800).SelectMany(pixel => pixel)]);

    private static InlineImage Logo => new(Red) { Description = "a logo" };

    /// <summary>Where the pictures of the first page stand: the left top corner and the size.</summary>
    private static (double X, double Y, double Width, double Height)[] Places(PrintedFile file)
    {
        var page = file.Object(file.Pages[0]);
        var height = double.Parse(Regex.Match(page, @"/MediaBox \[0 0 \S+ (\S+?)\]").Groups[1].Value, CultureInfo.InvariantCulture);
        var operators = Encoding.ASCII.GetString(file.Stream(PrintedFile.Reference(page, "Contents")));
        return [.. Matrix().Matches(operators).Select(match => (Value(match, 3), height - Value(match, 4) - Value(match, 2), Value(match, 1), Value(match, 2)))];

        static double Value(Match match, int group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"q (\S+) 0 0 (\S+) (\S+) (\S+) cm /P\d+ Do Q")]
    private static partial Regex Matrix();

    private static PrintedFile Print(params IReadOnlyList<Inline> content) => (Document(new Paragraph(content), new Paragraph("next")) with { Gap = 0, Page = Small(20) }).Read();

    [Theory]
    [InlineData(null, null, 30, 15)]
    [InlineData(60.0, null, 60, 30)]
    [InlineData(null, 10.0, 20, 10)]
    [InlineData(60.0, 10.0, 20, 10)]
    public void It_is_as_large_as_it_says(double? width, double? height, double wide, double high)
    {
        var (_, _, across, down) = Assert.Single(Places(Print("ab", Logo with { Width = width, Height = height }, "cd")));
        Assert.Equal((wide, high), (across, down));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-5)]
    public void It_stands_on_the_line_which_makes_room(double depth)
    {
        var file = Print("ab", Logo with { Height = 40, Depth = depth }, "cd");
        var (x, y, width, _) = Assert.Single(Places(file));
        Assert.Equal(file.Text(1).Single(piece => piece.Text == "cd").X, x + width, 0.01);
        Assert.Equal(file.Text(1).Single(piece => piece.Text == "ab").Top + depth - 40, y, 0.02);
        Assert.Equal(10, y, 0.02); // the top of the page
        Assert.Equal(1, file.Numbers.Count(number => file.Object(number).Contains("/Subtype /Image", StringComparison.Ordinal)));
    }

    [Fact]
    public void It_grows_with_the_text_when_it_is_asked_to()
    {
        var file = (Document(new Paragraph(new Text("a", new() { Size = 20 })), new Paragraph("ab", Logo with { TextSize = 5 }) { Style = new() { Size = 20 } }) with { Page = Small(20) }).Read();
        Assert.Equal(120, Assert.Single(Places(file)).Width);
    }

    [Fact]
    public void It_is_read_where_it_stands()
    {
        var document = Document(new Heading(1, "Made by ", Logo), new Paragraph("one ", Logo with { Description = "" }, new Link("https://example.com", Logo))) with { Title = "x", Language = "en" };
        var options = new PdfOptions { Accessible = true };
        var file = new PrintedFile(document.Print(options).Bytes);
        var structure = file.Structure();
        var figures = structure.All.Where(element => element.Kind == "Figure").ToArray();
        Assert.Equal(2, figures.Length);
        Assert.All(figures, figure => Assert.Contains("/Alt (a logo)", figure.Dictionary, StringComparison.Ordinal));
        Assert.All(figures, figure => Assert.Contains("/Placement /Inline", figure.Dictionary, StringComparison.Ordinal));
        Assert.Contains(file.Numbers, number => file.Object(number).Contains("/Title (Made by a logo)", StringComparison.Ordinal));
        Assert.Equal(DocumentRejection.NotAccessible, (document with { Body = [new Paragraph(new InlineImage(Red))] }).Refuse(options));
        Assert.Equal("# Made by ![a logo]()\n\none [![a logo]()](https://example.com)", document.ToMarkdown().Trim());
    }

    [Fact]
    public void Mistakes_are_refused_with_their_place()
    {
        foreach (var (wrong, reason) in new[]
        {
            (new InlineImage(null!), DocumentRejection.Misplaced), (Logo with { Width = 0 }, DocumentRejection.WrongNumber), (Logo with { Height = double.NaN }, DocumentRejection.WrongNumber),
            (Logo with { Depth = 1e9 }, DocumentRejection.WrongNumber), (Logo with { TextSize = 0 }, DocumentRejection.WrongNumber),
        })
        {
            var document = Document(new Paragraph("a", new Link("https://example.com", "b", wrong)));
            var pdf = Assert.IsType<PdfResult.Rejected>(document.ToPdf());
            Assert.Equal((reason, "Body[0].Content[1].Content[1]"), (pdf.Reason, pdf.Where));
            var word = Assert.IsType<DocxResult.Rejected>(document.ToDocx());
            Assert.Equal((pdf.Message, pdf.Where), (word.Message, word.Where));
        }
        Assert.Equal(DocumentRejection.TooLarge, Document(new Paragraph(Logo with { Width = 1900 })).Refuse());
    }

    [Fact]
    public void Word_has_the_picture_itself_in_the_line()
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main", shown = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var done = DocxTests.Word(Document(new Paragraph("one ", Logo with { Depth = 3 }, " two ", Logo), new Image(Red) { Description = "a logo" }));
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(done.Bytes));
        var paragraph = XDocument.Load(zip.GetEntry("word/document.xml")!.Open()).Root!.Element(w + "body")!.Elements(w + "p").First();
        Assert.Equal(["one ", "", " two ", ""], paragraph.Elements(w + "r").Select(run => run.Value));
        Assert.Equal(["-6"], paragraph.Descendants(w + "position").Select(position => position.Attribute(w + "val")!.Value));
        Assert.All(paragraph.Descendants(shown + "docPr"), about => Assert.Equal("a logo", about.Attribute("descr")!.Value));
        Assert.Equal(["381000 190500", "381000 190500"], paragraph.Descendants(shown + "extent").Select(size => $"{size.Attribute("cx")!.Value} {size.Attribute("cy")!.Value}"));
        Assert.Single(zip.Entries, entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal));
        Assert.Empty(done.Changes);
    }

    [Fact]
    public void Two_versions_are_compared_by_what_it_shows()
    {
        var blue = Picture.FromPixels(1, 1, [0, 0, 255, 255]);
        var same = Picture.FromPixels(40, 20, [.. Enumerable.Repeat((byte[])[255, 0, 0, 255], 800).SelectMany(pixel => pixel)]);
        Document before = Document(new Paragraph("one ", Logo, " two")), after = Document(new Paragraph("one ", new InlineImage(blue) { Description = "a seal" }, " two"));
        Assert.Empty(Document(new Paragraph("one ", new InlineImage(same) { Description = "a logo" }, " two")).ChangesSince(before).Changes);
        var compared = after.ChangesSince(before);
        Assert.Equal([ChangeKind.Deleted, ChangeKind.Inserted], ((Paragraph)compared.Document.Body[0]).Content.OfType<InlineImage>().Select(image => image.Change!.Kind));
        Assert.IsType<PdfResult.Done>(compared.Document.ToPdf());
        Assert.IsType<DocxResult.Done>(compared.Document.ToDocx());
    }

    [Fact]
    public void Pages_as_pictures_show_it()
    {
        var document = Document(new Paragraph("ab ", Logo with { Width = 100 }));
        Assert.Contains("<image ", Encoding.UTF8.GetString(Assert.IsType<SvgResult.Done>(document.ToSvg()).Pages[0].Bytes), StringComparison.Ordinal);
        var page = Picture.Load(Assert.IsType<ImageResult.Done>(document.ToImages(new() { Width = 200 })).Pages[0].Png);
        Assert.True(page.Data.Channels == 3 || page.Data.Palette is not null); // it is red, and nothing else on the page has a colour
    }
}
