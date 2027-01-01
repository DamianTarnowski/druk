using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Drawings that stand in a line of text.</summary>
public partial class InlineDrawingTests
{
    private static readonly Drawing Dot = new(20, 10, new Shape.Ellipse(10, 5, 10, 5) { Fill = Colour.Black }) { Description = "a dot" };

    /// <summary>Where the drawings of a page stand: the left top corner, from the left top of the page, and how much larger they are.</summary>
    private static (double X, double Y, double Scale)[] Places(PrintedFile file, int page = 1)
    {
        var height = double.Parse(Regex.Match(file.Object(file.Pages[page - 1]), @"/MediaBox \[0 0 \S+ (\S+?)\]").Groups[1].Value, CultureInfo.InvariantCulture);
        var operators = Encoding.ASCII.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[page - 1]), "Contents")));
        return [.. Matrix().Matches(operators).Select(match => (Value(match, 2), height - Value(match, 3), Value(match, 1)))];

        static double Value(Match match, int group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"q (\S+) 0 0 \S+ (\S+) (\S+) cm /D\d+ Do Q")]
    private static partial Regex Matrix();

    private static double Wide(string text) => text.Sum(letter => Liberation.Sans.Regular!.Advance(Liberation.Sans.Regular.Glyph(letter))) * 10 / 2048.0;

    private static PrintedFile Print(params IReadOnlyList<Inline> content) => (Document(new Paragraph(content), new Paragraph("next")) with { Gap = 0, Page = Small(20) }).Read();

    [Fact]
    public void It_stands_on_the_line_between_the_words()
    {
        var file = Print("ab", new InlineDrawing(Dot), "cd");
        var text = file.Text(1);
        var word = Wide("ab");
        var (x, y, scale) = Assert.Single(Places(file));
        Assert.Equal(10 + word, x, 0.01);
        Assert.Equal(1, scale);
        Assert.Equal(10 + word + 20, text.Single(piece => piece.Text == "cd").X, 0.01);
        Assert.Equal(LineHeight, text.Single(piece => piece.Text == "next").Top - text.Single(piece => piece.Text == "cd").Top, 0.02); // not much higher than the letters, which have more room than that
        Assert.Equal(text.Single(piece => piece.Text == "cd").Top - 10, y, 0.02);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(40)]
    [InlineData(-5)]
    public void A_line_makes_room_for_it(double depth)
    {
        var file = Print("ab", new InlineDrawing(Dot with { Height = 40 }, depth));
        var plain = Print("ab");
        double above = Baseline(plain, "ab") - 10, below = LineHeight - above;
        var first = 10 + Math.Max(above, 40 - depth);
        Assert.Equal(first, Baseline(file, "ab"), 0.02);
        Assert.Equal(first + Math.Max(below, depth) + above, Baseline(file, "next"), 0.02);
        var (_, y, scale) = Assert.Single(Places(file));
        Assert.Equal(first + depth - 40, y, 0.02);
        Assert.Equal(4, scale);

        static double Baseline(PrintedFile file, string text) => file.Text(1).Single(piece => piece.Text == text) is var piece ? piece.Top : 0;
    }

    [Fact]
    public void It_grows_with_the_text_it_was_made_for()
    {
        var file = Document(new Paragraph("ab", new InlineDrawing(Dot, 2) { TextSize = 5 }) { Style = new() { Size = 20 } }, new Paragraph("cd", new InlineDrawing(Dot, 2) { TextSize = 10 })).Read();
        var (large, small) = (Places(file)[0], Places(file)[1]);
        Assert.Equal((4, 1), (large.Scale, small.Scale));
        Assert.Equal(file.Text(1).Single(piece => piece.Text == "ab").Top + 8 - 40, large.Y, 0.02);
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph(new InlineDrawing(Dot) { TextSize = 0 })).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, Document(new Paragraph(new InlineDrawing(Dot) { TextSize = 0.5 }) { Style = new() { Size = 500 } }).Refuse());
    }

    [Fact]
    public void The_mark_of_an_item_stands_on_its_first_line()
    {
        var file = Document(new List(new Paragraph("ab", new InlineDrawing(Dot with { Height = 40 })), new Frame(new Column(new Paragraph("cd") { Style = new() { Size = 20 } }, "ef")) { Padding = 7 }) { Marker = i => $"{i}." }).Read();
        var text = file.Text(1);
        Assert.Equal(text.Single(piece => piece.Text == "ab").Top, text.Single(piece => piece.Text == "1.").Top, 0.02);
        Assert.Equal(text.Single(piece => piece.Text == "cd").Top, text.Single(piece => piece.Text == "2.").Top, 0.02);
    }

    [Fact]
    public void It_goes_to_the_next_line_like_a_word()
    {
        // 200 points wide: nine dots and their spaces fit, and what touches a dot goes with it.
        var width = 20 + Wide(" ");
        var file = Print([.. Enumerable.Range(0, 12).SelectMany(_ => (Inline[])[new InlineDrawing(Dot), " "]), "(", new InlineDrawing(Dot), ")"]);
        var lines = Places(file).GroupBy(place => place.Y).Select(line => line.Count()).ToArray();
        Assert.Equal([(int)((200 + width - 20) / width), 13 - (int)((200 + width - 20) / width)], lines);

        var stuck = Print(new string('x', 36), " ", "ab", new InlineDrawing(Dot), "cd");
        Assert.Equal(1, stuck.Text(1).Count(piece => piece.Text.StartsWith("xx", StringComparison.Ordinal)));
        Assert.Equal(10, stuck.Text(1).Single(piece => piece.Text == "ab").X, 0.01);
    }

    [Fact]
    public void It_is_in_the_file_once_wherever_it_stands()
    {
        var file = Document(new Paragraph(new InlineDrawing(Dot), new InlineDrawing(Dot with { Width = 5 }, 1)), Dot, new Heading(1, new Link("https://example.com", new InlineDrawing(Dot)))).Read();
        Assert.Equal(1, file.Numbers.Count(number => file.Object(number).Contains("/Subtype /Form", StringComparison.Ordinal)));
        Assert.Equal(4, Places(file).Length);
        Assert.Contains(file.Numbers, number => file.Object(number).Contains("/Title (a dot)", StringComparison.Ordinal)); // a bookmark has no other words
    }

    [Fact]
    public void It_is_read_where_it_stands()
    {
        var document = Document(new Paragraph("one ", new InlineDrawing(Dot), " two ", new InlineDrawing(Dot with { Description = "" }), new Link("https://example.com", new InlineDrawing(Dot)))) with { Title = "x", Language = "en" };
        var options = new PdfOptions { Accessible = true };
        var structure = new PrintedFile(document.Print(options).Bytes).Structure();
        var figures = structure.All.Where(element => element.Kind == "Figure").ToArray();
        Assert.Equal(2, figures.Length);
        Assert.All(figures, figure => Assert.Contains("/Alt (a dot)", figure.Dictionary, StringComparison.Ordinal));
        Assert.All(figures, figure => Assert.Contains("/Placement /Inline", figure.Dictionary, StringComparison.Ordinal));
        Assert.Contains(structure.All, element => element.Kind == "Link" && element.All.Contains(figures[1]));
        Assert.Equal(DocumentRejection.NotAccessible, (document with { Body = [new Paragraph(new InlineDrawing(Dot with { Description = null }))] }).Refuse(options));
        Assert.IsType<PdfResult.Done>((document with { Page = new() { Header = new Paragraph("a", new InlineDrawing(Dot with { Description = null })) } }).ToPdf(options));
    }

    [Fact]
    public void Fillers_justified_lines_and_shortened_text_work_with_it()
    {
        var led = Print("a", new Leader(), new InlineDrawing(Dot));
        Assert.Equal(190, Assert.Single(Places(led)).X, 0.01);
        Inline[] many = [.. Enumerable.Range(0, 30).SelectMany(_ => (Inline[])[new InlineDrawing(Dot), " word "])];
        var justified = (Document(new Paragraph(many) { Align = Align.Justify }) with { Page = Small(30) }).Read();
        Assert.Equal(30, Places(justified).Length);
        var short1 = (Document(new Paragraph(new InlineDrawing(Dot), " ", new InlineDrawing(Dot), "\nmore") { MaxLines = 1 }) with { Page = Small(30) }).Read();
        var places = Places(short1);
        Assert.Equal(places[1].X + 20, short1.Text(1).Single(piece => piece.Text.Contains('…')).X, 0.01);
    }

    [Fact]
    public void Mistakes_are_refused_with_their_place()
    {
        var broken = Document(new Paragraph("a", new Link("https://example.com", "b", "c", new InlineDrawing(new(10, 10, new Shape.Ellipse(1, 1, double.NaN, 1) { Fill = Colour.Black })))));
        var wrong = Assert.IsType<PdfResult.Rejected>(broken.ToPdf());
        Assert.Equal((DocumentRejection.WrongNumber, "Body[0].Content[1].Content[2].Shapes[0]"), (wrong.Reason, wrong.Where));
        Assert.Equal((wrong.Message, wrong.Where), Assert.IsType<DocxResult.Rejected>(broken.ToDocx()) is var same ? (same.Message, same.Where) : default);
        Assert.Equal(DocumentRejection.TooLarge, Document(new Paragraph(new InlineDrawing(Dot with { Width = 5000 }))).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, Document(new Paragraph(new InlineDrawing(Dot with { Height = 3000, Width = 100 }, 1), new InlineDrawing(new(10, 3000)))).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph(new InlineDrawing(Dot, double.NaN))).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Paragraph(new InlineDrawing(Dot, 1e9))).Refuse());
        Assert.Equal(DocumentRejection.Misplaced, Document(new Paragraph(new InlineDrawing(null!))).Refuse());
    }

    [Fact]
    public void Word_has_it_in_the_line_as_well()
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main", shown = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var done = DocxTests.Word(Document(new Paragraph("one ", new InlineDrawing(Dot, 3), " two ", new InlineDrawing(Dot))));
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(done.Bytes));
        var body = XDocument.Load(zip.GetEntry("word/document.xml")!.Open()).Root!.Element(w + "body")!;
        var paragraph = body.Elements(w + "p").First();
        Assert.Equal(["one ", "", " two ", ""], paragraph.Elements(w + "r").Select(run => run.Value));
        Assert.Equal(["-6"], paragraph.Descendants(w + "position").Select(position => position.Attribute(w + "val")!.Value));
        Assert.All(paragraph.Descendants(shown + "docPr"), about => Assert.Equal("a dot", about.Attribute("descr")!.Value));
        Assert.Equal(2, paragraph.Descendants(shown + "inline").Count());
        Assert.Empty(done.Changes);
    }
}
