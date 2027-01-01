using System.Xml.Linq;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Many documents printed as one, such as a letter to everybody on a list.</summary>
public class SeriesTests
{
    private static readonly PageSetup Paper = Small(8) with
    {
        Height = 200, FirstHeader = "first", Header = new Paragraph("on ", new RunningTitle()), Footer = new Paragraph(new PageNumber(), "/", new PageCount()),
    };

    private static List<Block> Anew(Block[] body, PageBreak? turn = null) => [(turn ?? new PageBreak()) with { StartsAnew = true }, .. body];

    private static List<List<string>> Pages(Document document)
    {
        var file = document.Read();
        return [.. Enumerable.Range(1, file.Pages.Count).Select(page => file.Lines(page).ConvertAll(line => line.Replace('\u00A0', ' ')))];
    }

    private static string[] Ends(Document document) => [.. Pages(document).Select(page => page.Count == 0 ? "" : $"{page[0]} {page[^1]}")];

    [Fact]
    public void Each_has_its_own_pages()
    {
        Block[] one = ["a"], two = ["b", new PageBreak(), new Heading(1, "T"), "c"], three = ["d", new PageBreak(), "e", new PageBreak(), "f"];
        var document = Document([.. one, .. Anew(two), .. Anew(three), .. Anew(one)]) with { Page = Paper };
        // The title of the second letter does not go on to the third.
        Assert.Equal(["first 1/1", "first 1/2", "on T 2/2", "first 1/3", "on 2/3", "on 3/3", "first 1/1"], Ends(document));
        var file = document.Read();
        Assert.Contains("/PageLabels <</Nums [0 <</S /D>> 1 <</S /D>> 3 <</S /D>> 6 <</S /D>> ]>>", file.Root, StringComparison.Ordinal);
        // Without it nothing is as it was before.
        Assert.Equal(["first 1/2", "on 2/2"], Ends(Document([.. one, new PageBreak(), .. one]) with { Page = Paper }));
    }

    [Fact]
    public void The_first_number_and_the_paper_may_change()
    {
        var other = Paper with { FirstNumber = 5, FirstHeader = null };
        Assert.Equal(["first 1/1", "on 5/2", "on 6/2", "on 5/1", "first 1/1"], Ends(Document(["a", .. Anew(["b", new PageBreak(), "c"], new(other)), .. Anew(["d"]), .. Anew(["e"], new(Paper))]) with { Page = Paper }));
        // A count with more digits needs more room, and only where it is so.
        var many = Document([.. Enumerable.Range(0, 12).SelectMany(i => (Block[])[new PageBreak(), "x"]).Skip(1), .. Anew(["y"])]) with { Page = Paper };
        Assert.Equal(["first 1/12", "first 1/1"], [Ends(many)[0], Ends(many)[12]]);
    }

    [Fact]
    public void Each_begins_on_the_right_when_it_has_to()
    {
        var right = new PageBreak { Side = PageSide.Right };
        // The empty page behind the first letter is in no letter, so nobody counts it.
        Assert.Equal(["first 1/1", "", "first 1/2", "on 2/2", "first 1/1"], Ends(Document(["a", .. Anew(["b", new PageBreak(), "c"], right), .. Anew(["d"], right)]) with { Page = Paper }));
        Assert.Equal(DocumentRejection.WrongNumber, Document(["a", .. Anew(["b"], new() { Side = PageSide.Left })]).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, (Document(["a", .. Anew(["b"], right)]) with { Page = Paper with { FirstNumber = 2 } }).Refuse());
        Assert.Equal(["first 1/1", "first 2/1"], Ends(Document(["a", .. Anew(["b"], new(Paper with { FirstNumber = 2 }) { Side = PageSide.Left })]) with { Page = Paper }));
    }

    private static Document Letters(int count, params Block[] more) => Document([.. Enumerable.Range(1, count).SelectMany(i => (Block[])[.. i == 1 ? [] : new Block[] { new PageBreak { StartsAnew = true } },
        new Heading(1, "Case"), new Paragraph($"Letter {i}", new Footnote("One.")), .. more, new Heading(1, "End"), new Paragraph("x", new Footnote("Two."))])]) with { HeadingNumbers = ["{1}."], Page = Paper with { Height = 400 } };

    [Fact]
    public void Headings_and_notes_are_counted_anew()
    {
        var pages = Pages(Letters(3));
        Assert.All(pages, page => Assert.Equal(["1. Case", "2. End"], page.Where(line => line.EndsWith("Case", StringComparison.Ordinal) || line.EndsWith("End", StringComparison.Ordinal))));
        Assert.All(pages, page => Assert.Equal(["1", "2", "1", "2"], page.Where(line => line is "1" or "2" or "3" or "4"))); // in the text and at the bottom
        // A point under no heading of its own letter is under none.
        var point = new List(new Paragraph("here") { Id = "x" }) { Marker = List.Numbers };
        Assert.Equal(DocumentRejection.WrongLink, (Document([new Heading(1, "A"), new Paragraph(new NumberOf("x")), .. Anew([point])]) with { HeadingNumbers = ["{1}."] }).Refuse());
    }

    [Fact]
    public void Word_does_the_same()
    {
        var done = DocxTests.Word(Letters(3));
        var body = DocxTests.Part(done, "word/document.xml");
        XNamespace W = body.Name.Namespace;
        var sections = body.Descendants(W + "sectPr").ToArray();
        Assert.Equal(3, sections.Length);
        Assert.All(sections, section => Assert.NotNull(section.Element(W + "titlePg")));
        Assert.Equal([null, "1", "1"], sections.Select(section => (string?)section.Element(W + "pgNumType")?.Attribute(W + "start")));
        Assert.Equal([null, "eachSect", "eachSect"], sections.Select(section => (string?)section.Element(W + "footnotePr")?.Element(W + "numRestart")?.Attribute(W + "val")));
        Assert.DoesNotContain(body.Descendants(W + "footnoteReference"), one => one.Attribute(W + "customMarkFollows") is not null);
        Assert.Contains("SECTIONPAGES", Footer(done), StringComparison.Ordinal);
        Assert.DoesNotContain(done.Changes, change => change.Kind == DocxChangeKind.PageCount);
        Assert.Contains(DocxTests.Word(Letters(2, new MultiColumn(2, "a", "b"))).Changes, change => change.Kind == DocxChangeKind.PageCount);
        Assert.Contains("NUMPAGES", Footer(DocxTests.Word(Letters(1))), StringComparison.Ordinal);

        string Footer(DocxResult.Done one)
        {
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(one.Bytes));
            return string.Concat(zip.Entries.Where(entry => entry.Name.StartsWith("footer", StringComparison.Ordinal)).SelectMany(entry => DocxTests.Part(one, entry.FullName).Descendants(W + "instrText")).Select(text => text.Value));
        }
    }

    [Fact]
    public void Every_letter_is_what_it_is_alone()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            var page = Paper with { Height = random.Next(120, 260), FirstNumber = random.Next(3) == 0 ? random.Next(1, 12) : null, EvenHeader = random.Next(2) == 0 ? new Paragraph("even") : null, Numbers = (NumberStyle)random.Next(3) };
            var letters = Enumerable.Range(0, random.Next(2, 5)).Select(_ => Enumerable.Range(0, random.Next(1, 14)).Select(_ => Any(random)).ToArray()).ToArray();
            Document Of(IEnumerable<Block> body) => Document([.. body]) with { HeadingNumbers = ["{1}.", "{1}.{2}"], Page = page };
            var together = Of(letters.SelectMany((letter, i) => i == 0 ? letter : (IEnumerable<Block>)Anew(letter)));
            Assert.Equal(letters.SelectMany(letter => Pages(Of(letter))), Pages(together));
        }

        static Block Any(Random random) => random.Next(9) switch
        {
            0 => new Heading(1, $"H{random.Next(10)}"),
            1 => new Heading(2, new Text("S"), new Footnote("Of a heading.")),
            2 => new PageBreak(),
            3 => new Paragraph("a", new Footnote(string.Join(' ', Enumerable.Repeat("note", random.Next(1, 30))))),
            4 => new List("one", new Paragraph("two", new Footnote("In a list.")), "three") { Marker = List.Numbers },
            5 => new Table(Width.Share(), Width.Share()) { Header = [new("x", "y")], Rows = [.. Enumerable.Range(0, random.Next(1, 9)).Select(i => new TableRow($"{i}", "z"))] },
            6 => new FirstThatFits(new Spacer(90), new Paragraph("b", new Footnote("Of a choice."))),
            _ => new Paragraph(string.Join(' ', Enumerable.Repeat("word", random.Next(1, 60)))),
        };
    }

    [Fact]
    public void A_letter_does_not_feel_how_long_the_one_before_it_is()
    {
        // The number of pages takes more lines in the header when it has three digits, so there are more pages before the second letter in the next round.
        var first = Paper with { Width = 60, Height = 600, FirstHeader = null, Header = new Paragraph([.. Enumerable.Repeat<Inline>(new PageCount(), 12)]), Footer = null };
        var second = Paper with { FirstHeader = "low", Header = "high\nhigh\nhigh\nhigh", Footer = new Paragraph(new PageNumber(), "/", new PageCount()) };
        Block[] letter = [.. Enumerable.Range(0, 40).Select(i => (Block)$"line {i}")];
        var alone = Pages(Document(letter) with { Page = second });
        // With this many lines it has 100 pages in one round and 108 in the next, which is less than the second letter has, so its pages come where others of it were.
        var together = Pages(Document([.. Enumerable.Repeat((Block)"a", 2680), .. Anew(letter, new(second))]) with { Page = first });
        Assert.Equal(108 + alone.Count, together.Count);
        Assert.Equal(alone, together.TakeLast(alone.Count));
    }

    [Fact]
    public void An_empty_page_between_two_letters_is_empty()
    {
        var stamped = Paper with { Watermark = new("SECRET"), Footer = null, Header = null, FirstHeader = null };
        var file = Document(["a", .. Anew(["b"], new(Paper) { Side = PageSide.Right })]) with { Page = stamped };
        Assert.Equal([2, 0], Pages(file).Take(2).Select(page => page.Count));
    }

    [Fact]
    public void Word_hears_what_it_cannot_do_and_what_it_must()
    {
        XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        // The first section of the second letter has no note, so the next one still has to begin with 1.
        var noted = new Paragraph("x", new Footnote("N."));
        var done = DocxTests.Word(Document([noted, .. Anew(["none", new MultiColumn(2, noted, "b"), noted])]) with { Page = Paper });
        Assert.Equal([null, "eachSect", "eachSect", null], DocxTests.Part(done, "word/document.xml").Descendants(W + "sectPr").Select(one => (string?)one.Element(W + "footnotePr")?.Element(W + "numRestart")?.Attribute(W + "val")));
        // A letter without a title would show the one of the letter before.
        Block[] titled = [new Heading(1, "T"), "a"];
        Assert.DoesNotContain(DocxTests.Word(Document([.. titled, .. Anew(titled)]) with { Page = Paper }).Changes, change => change.Kind == DocxChangeKind.RunningTitle);
        Assert.Contains(DocxTests.Word(Document([.. titled, .. Anew(["b"])]) with { Page = Paper }).Changes, change => change.Kind == DocxChangeKind.RunningTitle);
        // A first page with an even number.
        var even = Paper with { FirstNumber = 2, FirstHeader = null, Header = "odd", EvenHeader = "even", FirstFooter = "first" };
        done = DocxTests.Word(Document("a") with { Page = even });
        var id = DocxTests.Part(done, "word/document.xml").Descendants(W + "headerReference").Single(one => (string?)one.Attribute(W + "type") == "first").Attributes().Single(one => one.Name.LocalName == "id").Value;
        var target = DocxTests.Part(done, "word/_rels/document.xml.rels").Elements().Single(one => (string?)one.Attribute("Id") == id).Attribute("Target")!.Value;
        Assert.Equal("even", DocxTests.Part(done, "word/" + target).Value);
        Assert.StartsWith("even", Ends(Document("a") with { Page = even })[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Three_hundred_letters_share_their_fonts()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var all = Letters(300).ToPdf();
        Assert.InRange(clock.ElapsedMilliseconds, 0, (long)Patience(5).TotalMilliseconds);
        var (many, one) = (Assert.IsType<PdfResult.Done>(all), Assert.IsType<PdfResult.Done>(Letters(1).ToPdf()));
        Assert.Equal(300, many.Pages);
        Assert.InRange(many.Bytes.Length, one.Bytes.Length, one.Bytes.Length * 60);
    }

    [Fact]
    public void The_same_note_counts_in_every_letter_for_itself()
    {
        var shared = new Footnote("Shared.");
        Block[] letter = [new Paragraph("a", shared), new Paragraph("b", new Footnote("Own.")), new Paragraph("c", shared)];
        var document = Document([.. letter, .. Anew([new Paragraph("before", new Footnote("First.")), .. letter])]) with { Page = Paper with { Height = 400 } };
        var pages = Pages(document);
        Assert.Equal(["1", "2", "1", "1", "2"], pages[0].Where(line => line is "1" or "2" or "3" or "4")); // in the text and at the bottom
        Assert.Equal(["1", "2", "3", "2", "1", "2", "3"], pages[1].Where(line => line is "1" or "2" or "3" or "4"));
        Assert.All(pages, page => Assert.Single(page, line => line.EndsWith("Shared.", StringComparison.Ordinal)));
        // Word has a note of its own for every letter as well.
        var done = DocxTests.Word(document);
        var notes = DocxTests.Part(done, "word/footnotes.xml");
        XNamespace W = notes.Name.Namespace;
        Assert.Equal(["Shared.", "Own.", "First.", "Shared.", "Own."], notes.Elements(W + "footnote").Where(note => note.Attribute(W + "type") is null).Select(note => note.Descendants(W + "t").Last().Value));
        Assert.Equal(["1", "2", "3", "4", "5"], DocxTests.Part(done, "word/document.xml").Descendants(W + "footnoteReference").Select(note => note.Attribute(W + "id")!.Value));
    }

    [Fact]
    public void A_side_is_that_of_the_sheet_where_numbers_begin_anew()
    {
        var right = new PageBreak { Side = PageSide.Right };
        // The second letter asked for no side and is on the left with the number 1. The third begins on the next sheet, without an empty page.
        Assert.Equal(["first 1/1", "first 1/1", "first 1/1"], Ends(Document(["a", .. Anew(["b"]), .. Anew(["c"], right)]) with { Page = Paper }));
        Assert.Equal(["first 1/1", "first 1/2", "on 2/2", "", "first 1/1"], Ends(Document(["a", .. Anew(["b", new PageBreak(), "c"]), .. Anew(["d"], right)]) with { Page = Paper }));
        // So it stays in all that follows, whatever the numbers say.
        Assert.Equal(["first 1/1", "first 1/2", "on 2/2"], Ends(Document(["a", .. Anew(["b", right, "c"])]) with { Page = Paper }));
        Assert.Equal(["first 1/1", "first 1/3", "on 2/3", "on 3/3"], Ends(Document(["a", .. Anew(["b", right, "c", new PageBreak { Side = PageSide.Left }, "d"])]) with { Page = Paper }));
        // A file whose first page is on the left.
        Assert.Equal(["first 2/2", "on 101/2"], Ends(Document(["a", right with { Page = Paper with { FirstNumber = 101 } }]) with { Page = Paper with { FirstNumber = 2 } }));
    }
}
