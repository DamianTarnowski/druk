using System.Text;
using System.Xml.Linq;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>What a file says about the part an AI had in it.</summary>
public class OriginTests
{
    private static readonly XNamespace Extension = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";

    private static string Xmp(Document document, PdfOptions? options = null)
    {
        var file = new PrintedFile(document.Print(options).Bytes);
        return Encoding.UTF8.GetString(file.Stream(PrintedFile.Reference(file.Root, "Metadata")));
    }

    [Theory]
    [InlineData(DocumentOrigin.WrittenByAI, "trainedAlgorithmicMedia")]
    [InlineData(DocumentOrigin.WrittenWithAI, "compositeWithTrainedAlgorithmicMedia")]
    public void The_file_says_what_part_an_AI_had(DocumentOrigin origin, string word)
    {
        foreach (var standard in Enum.GetValues<PdfStandard>())
        {
            var xmp = XDocument.Parse(Xmp(Document("a") with { Origin = origin, AISystem = "Model <A> & B\0", Title = "T", Language = "en" }, new() { Standard = standard }));
            Assert.Equal("http://cv.iptc.org/newscodes/digitalsourcetype/" + word, xmp.Descendants(Extension + "DigitalSourceType").Single().Value);
            Assert.Equal("Model <A> & B", xmp.Descendants(Extension + "AISystemUsed").Single().Value);
            // PDF/A wants every word explained that is not its own.
            var explained = xmp.Descendants().Where(one => one.Name.LocalName == "name").Select(one => one.Value).ToArray();
            Assert.Contains("DigitalSourceType", explained);
            Assert.Contains("AISystemUsed", explained);
        }
    }

    [Fact]
    public void Nothing_is_said_unless_it_is_asked_for()
    {
        Assert.DoesNotContain("Iptc4xmpExt", Xmp(Document("a") with { Title = "T" }));
        Assert.Equal(Document("a").Print().Bytes, (Document("a") with { Origin = DocumentOrigin.Unspecified, AISystem = "" }).Print().Bytes);
        Assert.DoesNotContain("AISystemUsed", Xmp(Document("a") with { Origin = DocumentOrigin.WrittenByAI }));
        Assert.DoesNotContain("DigitalSourceType", Xmp(Document("a") with { AISystem = "Model" }));
        Assert.Equal(DocumentRejection.WrongNumber, (Document("a") with { Origin = (DocumentOrigin)7 }).Refuse());
    }

    [Fact]
    public void A_Word_file_says_it_among_its_custom_properties()
    {
        XNamespace space = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
        var done = DocxTests.Word(Document("a") with { Origin = DocumentOrigin.WrittenWithAI, AISystem = "Model <A>" });
        var said = DocxTests.Part(done, "docProps/custom.xml").Elements(space + "property").ToDictionary(one => one.Attribute("name")!.Value, one => one.Value);
        Assert.Equal("http://cv.iptc.org/newscodes/digitalsourcetype/compositeWithTrainedAlgorithmicMedia", said["DigitalSourceType"]);
        Assert.Equal("Model <A>", said["AISystemUsed"]);
        using var plain = new System.IO.Compression.ZipArchive(new MemoryStream(DocxTests.Word(Document("a")).Bytes));
        Assert.Null(plain.GetEntry("docProps/custom.xml"));
    }
}
