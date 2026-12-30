using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Druk.Codes;
using Druk.Samples;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>The file as a whole.</summary>
public class FileTests
{
    internal static IEnumerable<(string Name, Document Document)> Samples()
    {
        var pictures = new[] { "plain.jpg", "grey.jpg", "progressive.jpg", "profile.jpg", "turned6.jpg" }.Select(name => Picture.Load(PictureTests.File(name))).ToList();
        foreach (var (kind, depth, interlaced) in new[] { (0, 1, false), (3, 4, false), (2, 16, false), (4, 8, true), (6, 8, false) })
        {
            var (file, _) = PngMaker.Make(kind, depth, interlaced, 24, 24, false, new(kind + depth));
            pictures.Add(Picture.Load(file));
        }
        yield return ("invoice", Invoice.Make());
        yield return ("invoice-long", Invoice.Make(90));
        yield return ("letter", Letter.Make());
        yield return ("report", Report.Make(3, 80));
        yield return ("specimen", Specimen.Make([.. pictures]));
    }

    /// <summary>
    /// The heart of the promise: the same bytes on every system, processor and version of .NET. When a change is meant to alter the files, run once with
    /// DRUK_GOLDEN set to the full path of golden.txt, look at the pages, and commit the new sums.
    /// </summary>
    [Fact]
    public void The_same_document_is_the_same_file_everywhere()
    {
        var sums = new StringBuilder();
        foreach (var (name, document) in Samples())
            foreach (var standard in Enum.GetValues<PdfStandard>())
                sums.Append(name).Append('-').Append(standard).Append(' ').Append(Convert.ToHexStringLower(SHA256.HashData(document.Print(new() { Standard = standard }).Bytes))).Append('\n');
        if (Environment.GetEnvironmentVariable("DRUK_GOLDEN") is { Length: > 0 } path) File.WriteAllText(path, sums.ToString());
        else Assert.Equal(Encoding.UTF8.GetString(PictureTests.File("golden.txt")).ReplaceLineEndings("\n"), sums.ToString());
    }

    [Fact]
    public void The_culture_of_the_machine_changes_nothing()
    {
        var expected = Invoice.Make().Print().Bytes;
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "ar-SA", "tr-TR", "pl-PL", "fa-IR" })
            {
                Thread.CurrentThread.CurrentCulture = new(culture);
                Assert.Equal(expected, Invoice.Make().Print().Bytes);
            }
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Fact]
    public void Headings_become_a_tree_of_bookmarks()
    {
        var file = Document(new Heading(1, "A"), new Heading(2, "B"), new Heading(3, "C"), new Heading(2, "D"), new Heading(1, "Żółw", "\n", "2"), new Heading(3, "F"), new Heading(2, "hidden") { Bookmark = false }).Read();
        var root = PrintedFile.Reference(file.Root, "Outlines");
        Assert.Equal("A(B(C)D)Żółw 2(F)", Walk(root));
        Assert.Contains("/PageMode /UseOutlines", file.Root);

        string Walk(int parent)
        {
            var text = new StringBuilder();
            var dictionary = file.Object(parent);
            for (int? child = PrintedFile.Reference(dictionary, "First"), previous = null; child is { } number;)
            {
                var item = file.Object(number);
                Assert.Equal(parent, PrintedFile.Reference(item, "Parent"));
                if (previous is { } before) Assert.Equal(before, PrintedFile.Reference(item, "Prev"));
                else Assert.DoesNotContain("/Prev", item);
                text.Append(Title(item));
                if (item.Contains("/First")) text.Append('(').Append(Walk(number)).Append(')');
                previous = child;
                child = item.Contains("/Next") ? PrintedFile.Reference(item, "Next") : null;
                if (child is null) Assert.Equal(number, PrintedFile.Reference(dictionary, "Last"));
            }
            return text.ToString();
        }

        static string Title(string item) => Regex.Match(item, @"/Title (\(([^)]*)\)|<([0-9A-Fa-f]+)>)") is var match && match.Groups[2].Success ? match.Groups[2].Value
            : Encoding.BigEndianUnicode.GetString(Convert.FromHexString(match.Groups[3].Value)).TrimStart('\uFEFF');
    }

    [Fact]
    public void Metadata_is_there_and_no_clock_is()
    {
        var file = (Document("a") with { Title = "T <&> ż", Author = "Au", Language = "pl-PL" }).Read();
        var info = file.Object(PrintedFile.Reference(file.Trailer, "Info"));
        Assert.Contains("/Author (Au)", info);
        Assert.DoesNotContain("Date", info);
        var xmp = Encoding.UTF8.GetString(file.Stream(PrintedFile.Reference(file.Root, "Metadata")));
        Assert.Contains("T &lt;&amp;&gt; ż", xmp);
        Assert.DoesNotContain("Date", xmp);
        Assert.Contains("/Lang (pl-PL)", file.Root);
        System.Xml.Linq.XDocument.Parse(xmp);
    }

    [Fact]
    public void Both_places_with_metadata_say_the_same()
    {
        var file = (Document("a") with { Title = "A\r\nB\0C\uFFFE", Author = "\u0001" }).Read();
        var info = file.Object(PrintedFile.Reference(file.Trailer, "Info"));
        Assert.Equal("A\nBC", Outside(info));
        Assert.DoesNotContain("Author", info);
        var xmp = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(file.Stream(PrintedFile.Reference(file.Root, "Metadata"))));
        Assert.Equal("A\nBC", xmp.Descendants().Single(element => element.Name.LocalName == "title").Value);
        Assert.DoesNotContain(xmp.Descendants(), element => element.Name.LocalName == "creator");

        static string Outside(string info) => Regex.Match(info, @"/Title (\(([^)]*)\)|<([0-9A-Fa-f]+)>)") is var match && match.Groups[2].Success ? match.Groups[2].Value.Replace("\\n", "\n")
            : Encoding.BigEndianUnicode.GetString(Convert.FromHexString(match.Groups[3].Value)).TrimStart('\uFEFF');
    }

    [Fact]
    public void PDF_A_says_so_and_carries_the_colour_profile()
    {
        var plain = Document("a").Read();
        Assert.DoesNotContain("OutputIntents", plain.Root);
        foreach (var (standard, letter) in new[] { (PdfStandard.PdfA2b, "B"), (PdfStandard.PdfA2u, "U") })
        {
            var file = new PrintedFile(Document("a").Print(new() { Standard = standard }).Bytes);
            Assert.Contains("/GTS_PDFA1", file.Root);
            Assert.Contains($"<pdfaid:conformance>{letter}<", Encoding.UTF8.GetString(file.Stream(PrintedFile.Reference(file.Root, "Metadata"))));
        }
    }

    [Theory]
    [InlineData("HELLO WORLD", QrCorrection.Quartile, 1)]
    [InlineData("0123456789012345", QrCorrection.Medium, 1)]
    [InlineData("https://example.com", QrCorrection.Medium, 2)]
    [InlineData("", QrCorrection.High, 1)]
    public void QR_codes_are_as_small_as_they_can_be(string text, QrCorrection correction, int version) => Assert.Equal(version, QrMatrix.Make(text, correction)!.Version);

    [Fact]
    public void QR_codes_hold_exactly_what_the_standard_says()
    {
        // Table 7 of ISO/IEC 18004: the most digits, letters and bytes in the largest code.
        foreach (var (correction, digits, letters, bytes) in new[] { (QrCorrection.Low, 7089, 4296, 2953), (QrCorrection.Medium, 5596, 3391, 2331), (QrCorrection.Quartile, 3993, 2420, 1663), (QrCorrection.High, 3057, 1852, 1273) })
            foreach (var (letter, count) in new[] { ('1', digits), ('A', letters), ('a', bytes) })
            {
                Assert.Equal(40, QrMatrix.Make(new(letter, count), correction)!.Version);
                Assert.Null(QrMatrix.Make(new(letter, count + 1), correction));
            }
    }

    [Fact]
    public void Outlines_of_a_QR_code_cover_exactly_its_dark_modules()
    {
        foreach (var text in new[] { "a", "https://example.com/próba", new string('x', 500) })
        {
            var code = QrMatrix.Make(text, QrCorrection.Medium)!;
            var outlines = code.Outlines();
            for (var y = 0; y < code.Size; y++)
                for (var x = 0; x < code.Size; x++)
                {
                    // Nonzero winding, the rule Druk fills with: count the edges to the left of the middle of the module.
                    var winding = 0;
                    foreach (var outline in outlines)
                        for (var i = 0; i < outline.Count; i++)
                        {
                            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
                            Assert.True(a.X == b.X ^ a.Y == b.Y);
                            if (a.X == b.X && a.X <= x && Math.Min(a.Y, b.Y) <= y && y < Math.Max(a.Y, b.Y)) winding += Math.Sign(b.Y - a.Y);
                        }
                    Assert.Equal(code[x, y], winding != 0);
                }
        }
    }
}
