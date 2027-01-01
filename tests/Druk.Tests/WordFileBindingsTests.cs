using System.IO.Compression;
using Druk.Docx;

namespace Druk.Tests;

public sealed partial class WordFileTests
{
    private const string Store = "{11111111-2222-3333-4444-555555555555}";

    private static string Bound(string path, string text, string kind = "<w:text/>", string names = "xmlns:a='urn:contract'", string store = Store) =>
        $"<w:sdt><w:sdtPr><w:dataBinding w:prefixMappings=\"{names}\" w:xpath=\"{path}\" w:storeItemID=\"{store}\"/>{kind}</w:sdtPr><w:sdtContent>{R(text)}</w:sdtContent></w:sdt>";

    /// <summary>Puts data into a file, as a server does it that fills in contracts.</summary>
    private static byte[] WithData(byte[] file, string data)
    {
        using var all = new MemoryStream();
        all.Write(file);
        using (var zip = new ZipArchive(all, ZipArchiveMode.Update, leaveOpen: true))
        {
            void Write(string name, string text)
            {
                using var to = new StreamWriter(zip.CreateEntry(name).Open());
                to.Write(text);
            }

            const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var old = zip.GetEntry("word/_rels/document.xml.rels");
            string relations;
            if (old is null) relations = "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"></Relationships>";
            else
            {
                using (var from = new StreamReader(old.Open())) relations = from.ReadToEnd();
                old.Delete();
            }
            Write("word/_rels/document.xml.rels", relations.Replace("</Relationships>", $"<Relationship Id=\"rData\" Type=\"{Relations}/customXml\" Target=\"../customXml/item1.xml\"/></Relationships>", StringComparison.Ordinal));
            Write("customXml/item1.xml", data);
            Write("customXml/_rels/item1.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"{Relations}/customXmlProps\" Target=\"itemProps1.xml\"/></Relationships>");
            Write("customXml/itemProps1.xml", $"<ds:datastoreItem ds:itemID=\"{Store}\" xmlns:ds=\"http://schemas.openxmlformats.org/officeDocument/2006/customXml\"/>");
        }
        return all.ToArray();
    }

    [Theory]
    [InlineData("/a:contract[1]/a:rent[1]", "1 500.00")]
    [InlineData("/a:contract/a:party[2]/a:name", "Bob Sample")]
    [InlineData("/a:contract/a:party[2]/@code", "B-2")]
    [InlineData("/a:contract/a:party[@code='B-2']/a:name[1]", "Bob Sample")]
    [InlineData("/*[local-name()='contract']/*[local-name()='rent']", "1 500.00")]
    [InlineData("/*[name()='c:contract' and @no='7']/*[name()='c:rent'][1]", "1 500.00")]
    [InlineData("/a:contract/a:rent/text()", "1 500.00")]
    // What is not there, what holds other elements, other paths than those that Word writes, and broken ones leave the text as it is.
    [InlineData("/a:contract/a:party[3]/a:name", null)]
    [InlineData("/a:contract/a:party", null)]
    [InlineData("/a:contract/a:empty", null)]
    [InlineData("/b:contract/b:rent", null)]
    [InlineData("/contract/rent", null)]
    [InlineData("//a:rent", null)]
    [InlineData("/a:contract/a:rent | /a:contract/a:empty", null)]
    [InlineData("/a:contract/a:party[position()=2]/a:name", null)]
    [InlineData("/a:contract/a:party[@code='B-2/a:name", null)]
    [InlineData("/a:contract/a:party[", null)]
    [InlineData("a:contract", null)]
    [InlineData("/", null)]
    [InlineData("", null)]
    public void Controls_say_what_the_data_of_the_file_says(string path, string? says)
    {
        const string Data = "<c:contract no=\"7\" xmlns:c=\"urn:contract\"><c:rent>1 500.00</c:rent><c:party code=\"A-1\"><c:name>Ada Example</c:name></c:party><c:party code=\"B-2\"><c:name>Bob Sample</c:name></c:party><c:empty/></c:contract>";
        var file = Open(WithData(Made(Runs(R("It is "), Bound(path, "old"), R("."))), Data));
        Assert.Equal($"It is {says ?? "old"}.", file.ToText());
        Assert.Equal($"It is {says ?? "old"}.", file.Paragraphs[0].Text);
    }

    [Fact]
    public void Lines_choices_and_marked_words_in_bound_controls()
    {
        const string Data = "<contract><address>1 High Street\nSampleton</address><kind>2</kind><day>2026-03-01</day></contract>";
        string Says(string control) => Open(WithData(Made(Runs(R("> "), control)), Data)).ToText();
        Assert.Equal("> 1 High Street Sampleton", Says(Bound("/contract/address", "old", names: "")));
        Assert.Equal("> 1 High Street Sampleton", Says(Bound("/contract/address", "old", "", "")));
        Assert.Equal("> 1 High Street\nSampleton", Says(Bound("/contract/address", "old", "<w:text w:multiLine=\"1\"/>", "")));
        const string Choice = "<w:dropDownList><w:listItem w:displayText=\"Lease\" w:value=\"1\"/><w:listItem w:displayText=\"Loan\" w:value=\"2\"/></w:dropDownList>";
        Assert.Equal("> Loan", Says(Bound("/contract/kind", "Lease", Choice, "")));
        // The words of a date need its language, so they stay, and so does what somebody has marked as a change.
        Assert.Equal("> 1 March", Says(Bound("/contract/day", "1 March", "<w:date/>", "")));
        Assert.Equal("> old", Says(Bound("/contract/kind", "x", names: "").Replace(R("x"), $"<w:ins w:id=\"9\" w:author=\"Ada\">{R("old")}</w:ins>", StringComparison.Ordinal)));
        // Another store, and data that are no XML at all.
        Assert.Equal("> old", Says(Bound("/contract/kind", "old", names: "", store: "{99999999-2222-3333-4444-555555555555}")));
        Assert.Equal("> old", Open(WithData(Made(Runs(R("> "), Bound("/contract/kind", "old", names: ""))), "<contract><kind>2</contract>")).ToText());
    }
}
