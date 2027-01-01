using System.IO.Compression;
using System.Xml.Linq;
using Druk.Samples;
using static Druk.Shape;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Drawings, barcodes and blocks that draw themselves in Word files.</summary>
public class DocxDrawingTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly Drawing Dot = new(40, 20, new Ellipse(20, 10, 8) { Fill = Colour.Black }) { Description = "a dot" };

    private static Dictionary<string, byte[]> Files(DocxResult.Done done)
    {
        using var zip = new ZipArchive(new MemoryStream(done.Bytes));
        return zip.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var stream = entry.Open();
            var data = new byte[entry.Length];
            stream.ReadExactly(data);
            return data;
        });
    }

    private static XElement Xml(byte[] file) => XDocument.Load(new MemoryStream(file)).Root!;

    /// <summary>The pictures in the text: the size in points, the words, and the two files.</summary>
    private static (double Width, double Height, string? About, string Pixels, string? Outlines)[] Shown(DocxResult.Done done)
    {
        var files = Files(done);
        var links = Xml(files["word/_rels/document.xml.rels"]).Elements().ToDictionary(one => one.Attribute("Id")!.Value, one => one.Attribute("Target")!.Value);
        return [.. Named(Xml(files["word/document.xml"]), "inline").Select(one =>
        {
            var extent = Named(one, "extent").Single();
            return (double.Parse(extent.Attribute("cx")!.Value) / 12700, double.Parse(extent.Attribute("cy")!.Value) / 12700, Named(one, "docPr").Single().Attribute("descr")?.Value,
                links[Link(Named(one, "blip").Single())], Named(one, "svgBlip").SingleOrDefault() is { } outlines ? links[Link(outlines)] : null);
        })];

        static string Link(XElement element) => element.Attributes().Single(one => one.Name.LocalName == "embed").Value;
    }

    private static IEnumerable<XElement> Named(XElement root, string name) => root.Descendants().Where(one => one.Name.LocalName == name);

    private static DocxResult.Rejected Refuse(params Block[] body) => Assert.IsType<DocxResult.Rejected>(Document(body).ToDocx());

    [Fact]
    public void A_drawing_is_there_as_outlines_and_as_pixels()
    {
        var done = DocxTests.Word(Document(Dot, Dot with { Align = Align.Right, Width = 80, Description = null }, "a", Dot with { Description = "" }));
        var shown = Shown(done);
        Assert.Equal([(40, 20, "a dot"), (80, 40, null), (40, 20, null)], shown.Select(one => ((int)one.Width, (int)one.Height, one.About)));
        Assert.Equal(("media/image1.png", "media/image1.svg"), (shown[0].Pixels, shown[0].Outlines));
        Assert.Empty(done.Changes);
        var files = Files(done);
        Assert.Equal(["left", "right", null, "left"], Xml(files["word/document.xml"]).Descendants(W + "p").Select(one => Named(one, "jc").SingleOrDefault()?.Attribute(W + "val")?.Value ?? (Named(one, "inline").Any() ? "left" : null)));
        Assert.Contains("svg", Named(Xml(files["[Content_Types].xml"]), "Default").Select(one => one.Attribute("Extension")!.Value));
        // What was written can be read again, by Druk itself among others.
        var again = Drawing.LoadSvg(files["word/media/image1.svg"]);
        Assert.Equal((40, 20), (Math.Round(again.CanvasWidth, 3), Math.Round(again.CanvasHeight, 3)));
        Assert.True(Picture.TryLoad(files["word/media/image1.png"], out var pixels, out _));
        Assert.Equal(2, (double)pixels.Width / pixels.Height, 0.02);
        Assert.DoesNotContain("svg", Named(Xml(Files(DocxTests.Word(Document("a", new QrCode("b"))))["[Content_Types].xml"]), "Default").Select(one => one.Attribute("Extension")!.Value));
    }

    [Fact]
    public void The_same_drawing_is_in_the_file_once()
    {
        var code = new Barcode("5901234123457", BarcodeKind.Ean13);
        var done = DocxTests.Word(Document(Dot, Dot, Dot with { Align = Align.Centre }, code, code with { Description = "the code" }, code with { Height = 20 }));
        Assert.Equal(6, Shown(done).Length);
        Assert.Equal(6, Files(done).Keys.Count(name => name.StartsWith("word/media/", StringComparison.Ordinal))); // the dot and two codes, each twice
        Assert.Equal(["a dot", "a dot", "a dot", "5901234123457", "the code", "5901234123457"], Shown(done).Select(one => one.About));
        Assert.Equal(done.Bytes, DocxTests.Word(Document(Dot, Dot, Dot with { Align = Align.Centre }, code, code with { Description = "the code" }, code with { Height = 20 })).Bytes);
    }

    [Fact]
    public void What_is_too_wide_becomes_smaller_and_what_is_empty_keeps_its_room()
    {
        var page = new PageSetup { Width = 200, Height = 300, Margins = 50 };
        var done = DocxTests.Word(Document(new Drawing(400, 100, new Rectangle(0, 0, 400, 100) { Fill = Colour.Black })) with { Page = page });
        Assert.Equal((100, 25), Shown(done).Select(one => (one.Width, one.Height)).Single());
        done = DocxTests.Word(Document("a", new Drawing(40, 30), "b"));
        Assert.Empty(Shown(done));
        Assert.Equal("720", Xml(Files(done)["word/document.xml"]).Descendants(W + "spacing").Select(one => one.Attribute(W + "before")?.Value).Single(one => one is not null)); // 30 points, and the 6 between blocks
    }

    [Fact]
    public void Words_in_a_drawing_say_what_is_missing()
    {
        var done = DocxTests.Word(Document("a", new Drawing(100, 20, new Label("x\u4E2D", 0, 10))));
        Assert.Equal((DocxChangeKind.Character, "Body[1]"), Assert.Single(done.Changes) is var change ? (change.Kind, change.Where) : default);
        done = DocxTests.Word(Document(new Drawing(100, 20, new Label("x", 0, 10) { Style = TextStyle.Strong })) with { Font = new(Fonts.Liberation.Sans.Regular) });
        Assert.Contains(DocxChangeKind.Font, done.Changes.Select(one => one.Kind));
    }

    [Fact]
    public void Mistakes_say_where_they_are()
    {
        var wrong = Refuse("a", new Column(new Drawing(10, 10, new Rectangle(0, 0, double.NaN, 1) { Fill = Colour.Black })));
        Assert.Equal(DocumentRejection.WrongNumber, wrong.Reason);
        Assert.StartsWith("Body[1].Blocks[0]", wrong.Where);
        Assert.Equal((DocumentRejection.WrongBarcode, "Body[0]"), Refuse(new Barcode("12", BarcodeKind.Ean13)) is var code ? (code.Reason, code.Where) : default);
        Assert.Equal(DocumentRejection.TooLarge, Refuse(new Barcode(new string('a', 48)) { ModuleWidth = 5 }).Reason);
        var plate = new Plate(space => throw space.Refuse("The plate is empty."));
        Assert.Equal((DocumentRejection.CannotDraw, "The plate is empty.", "Body[1]"), Refuse("a", plate) is var refused ? (refused.Reason, refused.Message, refused.Where) : default);
        Assert.Equal(DocumentRejection.CannotDraw, Refuse(new Plate(_ => null!)).Reason);
        // A mistake in the code of the caller is theirs to hear about.
        Assert.Throws<InvalidOperationException>(() => Document(new Plate(_ => throw new InvalidOperationException())).ToDocx());
    }

    [Fact]
    public void A_block_that_draws_itself_knows_its_room()
    {
        var widths = new List<double>();
        var plate = new Plate(space =>
        {
            widths.Add(space.Width);
            return new(space.Width, 10, new Rectangle(0, 0, space.Width, 10) { Fill = Colour.Black }) { Description = "of its own" };
        });
        var done = DocxTests.Word(Document(plate, plate with { Width = 60, Description = "said", Align = Align.Centre }, new Frame(plate) { Padding = 10 }));
        Assert.Equal(["of its own", "said", "of its own"], Shown(done).Select(one => one.About));
        Assert.Equal(60, Shown(done)[1].Width);
        Assert.Equal(Shown(done)[0].Width - 20, Shown(done)[2].Width, 0.01);
        Assert.Contains(60, widths);
    }

    [Fact]
    public void A_file_that_would_take_too_much_work_is_refused()
    {
        // Small in the document, and every shape covers all of the paper.
        Shape everything = new Rectangle(0, 0, 500, 700) { Fill = Colour.Black with { Opacity = 0.5 } };
        var heavy = Document(new Drawing(500, 700, [.. Enumerable.Repeat(everything, 1000)])).ToDocx(new() { MaxPages = 100 });
        Assert.Equal(DocumentRejection.TooMuchWork, Assert.IsType<DocxResult.Rejected>(heavy).Reason);
    }

    [Fact]
    public void Letters_in_the_samples_are_outlines()
    {
        foreach (var document in new[] { Graphics.Make(), Druk.Samples.Charts.Make() })
        {
            var svgs = Files(DocxTests.Word(document)).Where(one => one.Key.EndsWith(".svg", StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(svgs);
            foreach (var (name, file) in svgs)
            {
                Assert.True(Drawing.TryLoadSvg(file, out _, out var problem), $"{name}: {problem}");
                Assert.Empty(Named(Xml(file), "text"));
            }
        }
    }

    private sealed record Plate(Func<CanvasSpace, Drawing> Make) : Canvas
    {
        protected internal override Drawing Draw(CanvasSpace space) => Make(space);
    }

    [Fact]
    public void A_barcode_with_no_room_is_made_to_fit_and_that_is_told()
    {
        var done = DocxTests.Word(Document(new Table(60) { Rows = [new(new Barcode("5901234123457", BarcodeKind.Ean13))] }));
        Assert.Equal((DocxChangeKind.Width, "Body[0].Rows[0].Cells[0]"), Assert.Single(done.Changes) is var change ? (change.Kind, change.Where) : default);
        Assert.Empty(DocxTests.Word(Document(new Barcode("5901234123457", BarcodeKind.Ean13))).Changes);
    }
}
