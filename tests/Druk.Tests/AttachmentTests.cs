using System.Text;
using System.Xml.Linq;
using Druk.Pdf;
using static Druk.Tests.Printing;

namespace Druk.Tests;

public class AttachmentTests
{
    private static readonly PdfOptions Archive = new() { Standard = PdfStandard.PdfA3b };

    private static Document With(params Attachment[] attachments) => Document("a") with { Attachments = attachments };

    private static Attachment File(string name, string type = "text/plain", string content = "x") => new(name, type, Encoding.UTF8.GetBytes(content));

    private static (PrintedFile File, List<string> Attached) Read(Document document, PdfOptions? options = null)
    {
        var file = new PrintedFile(document.Print(options).Bytes);
        return (file, [.. PrintedFile.References(file.Root, "AF").Select(file.Object)]);
    }

    [Fact]
    public void A_file_comes_out_as_it_went_in()
    {
        var content = Enumerable.Range(0, 70_000).Select(i => (byte)(i * i >> 5)).ToArray();
        var time = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(2));
        foreach (var options in new[] { null, Archive })
        {
            var (file, attached) = Read(With(new Attachment("data.bin", "application/octet-stream", content) { Role = AttachmentRole.Source, Description = "Dane – źródło", Modified = time }, File("empty.txt", content: "")), options);
            Assert.Equal(2, attached.Count);
            Assert.Contains("/AFRelationship /Source", attached[0]);
            Assert.Contains($"/Desc {PdfFile.TextString("Dane – źródło")}", attached[0]);
            Assert.Contains("/AFRelationship /Unspecified", attached[1]);
            var stream = PrintedFile.Reference(attached[0], "UF");
            Assert.Equal(content, file.Stream(stream));
            Assert.Contains("/Subtype /application#2Foctet-stream", file.Object(stream));
            Assert.Contains("/Size 70000 /ModDate (D:20260304050607+02'00)", file.Object(stream));
            Assert.Empty(file.Stream(PrintedFile.Reference(attached[1], "UF")));
        }
    }

    [Fact]
    public void Names_are_in_the_order_a_reader_looks_them_up()
    {
        string[] names = ["b.txt", "ż.txt", "a.txt", "ą.txt", "B.txt", "a b.txt", "a(1).txt"];
        var (file, _) = Read(With([.. names.Select(name => File(name))]));
        string[] order = ["B.txt", "a b.txt", "a(1).txt", "a.txt", "b.txt", "ą.txt", "ż.txt"];
        var at = order.Select(name => file.Root.IndexOf(PdfFile.TextString(name) + " ", StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, at);
        Assert.Equal(at.Order(), at);
    }

    [Fact]
    public void A_name_a_type_or_a_standard_that_will_not_do_is_refused()
    {
        foreach (var name in new[] { "", " ", "a/b.txt", "a\\b.txt", "..", ".hidden", "a.", "a\nb", "a:b", "a?", "\uD83D.txt", new string('a', 256), new string('ą', 128), "NUL", "nul.txt", "COM1.csv", "lpt9.tar.gz", "COM².txt", "CON .txt" }) Assert.Equal(DocumentRejection.WrongAttachment, With(File(name)).Refuse());
        foreach (var type in new[] { "", "xml", "/xml", "text/", "text/x/y", "text/x y", "text/ż", "text/(x", "text/x>>", "text/!xml", "text/-xml", ".text/xml", "text/a!b", "text/a#b" }) Assert.Equal(DocumentRejection.WrongAttachment, With(File("a", type)).Refuse());
        foreach (var standard in new[] { PdfStandard.PdfA2b, PdfStandard.PdfA2u }) Assert.Equal(DocumentRejection.WrongAttachment, With(File("a")).Refuse(new() { Standard = standard }));
        Assert.Equal(DocumentRejection.WrongAttachment, With(File("a") with { Role = (AttachmentRole)9 }).Refuse());
        Assert.Equal(DocumentRejection.WrongAttachment, (Document("a") with { Attachments = [null!] }).Refuse());
        foreach (var name in new[] { new string('a', 255), new string('ą', 127), "NULL.txt", "COM.txt", "COM10.csv", "a.nul" }) With(File(name, "application/vnd.a-b.c_d+xml")).Print(Archive);
        var twice = Assert.IsType<PdfResult.Rejected>(With(File("a"), File("b"), File("a")).ToPdf());
        Assert.Equal((DocumentRejection.WrongAttachment, "Attachments[2]"), (twice.Reason, twice.Where));
    }

    [Fact]
    public void An_invoice_says_what_it_carries()
    {
        foreach (var (profile, said, role, name) in new[]
        {
            (FacturXProfile.Minimum, "MINIMUM", "Data", "factur-x.xml"), (FacturXProfile.BasicWithoutLines, "BASIC WL", "Data", "factur-x.xml"), (FacturXProfile.Basic, "BASIC", "Alternative", "factur-x.xml"),
            (FacturXProfile.EN16931, "EN 16931", "Alternative", "factur-x.xml"), (FacturXProfile.Extended, "EXTENDED", "Alternative", "factur-x.xml"), (FacturXProfile.XRechnung, "XRECHNUNG", "Alternative", "xrechnung.xml"),
        })
        {
            var (file, attached) = Read(With(Attachment.FacturX("<a/>"u8, profile)), Archive);
            Assert.Contains($"/F ({name}) /UF ({name})", Assert.Single(attached));
            Assert.Contains($"/AFRelationship /{role}", attached[0]);
            var words = XDocument.Parse(Encoding.UTF8.GetString(file.Stream(PrintedFile.Reference(file.Root, "Metadata"))).Trim('\uFEFF'));
            XNamespace fx = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#", aiim = "http://www.aiim.org/pdfa/ns/id/";
            Assert.Equal([said, name], [words.Descendants(fx + "ConformanceLevel").Single().Value, words.Descendants(fx + "DocumentFileName").Single().Value]);
            Assert.Equal("3", words.Descendants(aiim + "part").Single().Value);
        }
    }

    [Fact]
    public void An_invoice_needs_the_third_part_of_the_standard_and_is_one()
    {
        var invoice = Attachment.FacturX("<a/>"u8, FacturXProfile.Basic);
        foreach (var standard in new[] { PdfStandard.Pdf17, PdfStandard.PdfA2b }) Assert.Equal(DocumentRejection.WrongAttachment, With(invoice).Refuse(new() { Standard = standard }));
        Assert.Equal(DocumentRejection.WrongAttachment, With(Attachment.FacturX("<a/>"u8, (FacturXProfile)9)).Refuse(Archive));
        Assert.Equal(DocumentRejection.WrongAttachment, With(invoice, Attachment.FacturX("<a/>"u8, FacturXProfile.XRechnung)).Refuse(Archive));
        With(invoice, File("terms.txt")).Print(Archive);
    }

    [Fact]
    public void Nothing_else_in_an_invoice_can_be_taken_for_its_data()
    {
        var invoice = Attachment.FacturX("<a/>"u8, FacturXProfile.EN16931);
        foreach (var name in new[] { "xrechnung.xml", "XRechnung.xml", "zugferd-invoice.xml", "ZUGFeRD-invoice.xml", "Factur-X.xml" })
        {
            var other = File(name, "text/xml") with { Role = AttachmentRole.Supplement };
            foreach (var (document, where) in new[] { (With(invoice, other), "Attachments[1]"), (With(other, invoice), "Attachments[0]") })
            {
                var refused = Assert.IsType<PdfResult.Rejected>(document.ToPdf(Archive));
                Assert.Equal((DocumentRejection.WrongAttachment, where), (refused.Reason, refused.Where));
            }
            With(other).Print(Archive); // on its own it is a file like any other
        }
        With(File("terms.xml", "text/xml"), invoice, File("factur-x.txt")).Print(Archive);
    }

    [Fact]
    public void The_data_of_an_invoice_is_to_the_pages_what_its_profile_allows()
    {
        foreach (var profile in Enum.GetValues<FacturXProfile>())
        {
            var allowed = Enum.GetValues<AttachmentRole>().Where(role => With(Attachment.FacturX("<a/>"u8, profile) with { Role = role }).ToPdf(Archive) is PdfResult.Done);
            Assert.Equal(profile switch
            {
                FacturXProfile.Minimum or FacturXProfile.BasicWithoutLines => [AttachmentRole.Data],
                FacturXProfile.XRechnung => [AttachmentRole.Alternative],
                _ => [AttachmentRole.Source, AttachmentRole.Data, AttachmentRole.Alternative],
            }, allowed);
        }
    }

    [Fact]
    public void The_contents_are_copied_and_two_that_say_the_same_are_equal()
    {
        byte[] content = [1, 2, 3];
        var one = new Attachment("a", "b/c", content);
        content[0] = 9;
        Assert.Equal([1, 2, 3], one.Content.ToArray());
        Assert.Equal(new Attachment("a", "b/c", [1, 2, 3]), one);
        Assert.NotEqual(new Attachment("a", "b/c", content), one);
        Assert.Equal("Attachment { FileName = a, MediaType = b/c, Role = Unspecified, 3 bytes }", one.ToString());
    }
}
