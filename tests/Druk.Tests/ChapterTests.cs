using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Numbers of headings, titles of sections at the top of the page, and headings of groups in tables.</summary>
public class ChapterTests
{
    private static List<List<string>> Pages(Document document)
    {
        var file = document.Read();
        return [.. Enumerable.Range(1, file.Pages.Count).Select(page => file.Lines(page).ConvertAll(line => line.Replace('\u00A0', ' ')))];
    }

    private static string[] Numbers(IReadOnlyList<HeadingNumber> numbers, params int[] levels) =>
        [.. Pages(Document([.. levels.Select(level => new Heading(level, "x"))]) with { HeadingNumbers = numbers }).SelectMany(page => page).Select(line => line[..^1].Trim())];

    [Fact]
    public void Headings_are_counted()
    {
        Assert.Equal(["1.", "1.1", "1.2", "1.2.1", "2.", "2.1", ""], Numbers(["{1}.", "{1}.{2}", "{1}.{2}.{3}"], 1, 2, 2, 3, 1, 2, 4));
        Assert.Equal(["Part I", "a)", "b)", "Part II", "a)", "Part III", "Part IV"], Numbers(["Part {1:I}", "{2:a})"], 1, 2, 2, 1, 2, 1, 1));
        Assert.Equal(["I", "§ 1", "§ 2", "II", "§ 3", "1", "§ 4", "1"], Numbers(["{1:I}", new("§ {2}") { Restarts = false }, "{3}"], 1, 2, 2, 1, 2, 3, 2, 3));
        Assert.Equal(["0.1", "1.", "", "2."], Numbers(["{1}.", "{1}.{2}", ""], 2, 1, 3, 1));
        Assert.Equal(["Z", "AA", "AB", "ZZ", "AAA"], [.. new[] { 25, 26, 27, 701, 702 }.Select(i => Numbers(["{1:A}"], [.. Enumerable.Repeat(1, 703)])[i])]);
        Assert.Equal(["iv", "ix", "xiv", "xl", "xc", "xcix"], [.. new[] { 4, 9, 14, 40, 90, 99 }.Select(i => Numbers(["{1:i}"], [.. Enumerable.Repeat(1, 99)])[i - 1])]);
        Assert.Equal(["x"], Pages(Document(new Heading(1, "x")))[0]);
    }

    [Theory]
    [InlineData("{2}")]
    [InlineData("{0}")]
    [InlineData("{1")]
    [InlineData("{}")]
    [InlineData("{1:x}")]
    [InlineData("{1:Ia}")]
    public void A_number_written_in_no_known_way_is_refused(string format) => Assert.Equal(PdfRejection.WrongNumber, (Document(new Heading(1, "x")) with { HeadingNumbers = [format] }).Refuse());

    [Fact]
    public void A_number_is_the_same_everywhere()
    {
        var money = new Heading(2, "Money") { Id = "money" };
        var document = Document(new Heading(1, "Contents") { Numbered = false, Bookmark = false }, new Contents(), new Paragraph("see ", new NumberOf("money"), " and ", new NumberOf("end"), "."),
            new Heading(1, "Start"), new Table(Width.Auto, Width.Share()) { Header = [new(new Heading(2, "Who"), "")], Rows = [new(new Cell(new Column(money, "a")), "b"), new(new Heading(3, "How"), "c")] }, new Heading(1, "End") { Id = "end" }) with
        {
            HeadingNumbers = ["{1}.", "{1}.{2}", "{1}.{2}.{3}"], Title = "T", Language = "en",
        };
        var file = document.Read();
        var lines = file.Lines(1).ConvertAll(line => line.Replace('\u00A0', ' '));
        Assert.Equal(["Contents", "1. Start", "1.1 Who", "1.2 Money", "1.2.1 How", "2. End"], lines.Take(6).Select(line => line.TrimEnd('1').TrimEnd('.', ' ')));
        Assert.Equal("see 1.2 and 2.", lines[6]);
        Assert.Equal(["1. Start", "1.1 Who", "b", "1.2 Money", "a", "c", "1.2.1 How", "2. End"], lines.Skip(7));
        Assert.All(["1. Start", "1.1 Who", "1.2 Money", "1.2.1 How", "2. End"], title => Assert.Contains(file.Numbers, number => file.Object(number).Contains($"/Title ({title})")));
        Assert.Contains("H1'2.\u00A0End'", new PrintedFile(document.Print(new() { Accessible = true }).Bytes).Structure().ToString());

        Assert.Equal(PdfRejection.WrongLink, Document(new Paragraph(new NumberOf("money")), money).Refuse());
        Assert.Equal(PdfRejection.WrongLink, (Document(new Paragraph(new NumberOf("x")), money) with { HeadingNumbers = ["{1}", "{2}"] }).Refuse());
        Assert.Equal(PdfRejection.WrongLink, (Document(new Paragraph(new NumberOf("money")), money with { Numbered = false }) with { HeadingNumbers = ["{1}", "{2}"] }).Refuse());
    }

    [Fact]
    public void One_heading_in_many_places_has_a_number_in_each()
    {
        var one = new Heading(1, "x");
        var table = new Table(Width.Auto, Width.Auto) { Padding = 0, Rows = [new(one, one), new(one, one)] };
        Assert.Equal(["1 x", "2 x3 x", "4 x5 x", "6 x", "x", "7 x"], Pages(Document(one, table, one, new FirstThatFits(one), one) with { HeadingNumbers = ["{1}"] })[0]);
    }

    private static readonly PageSetup Titled = Small(8) with { Height = 200, Header = new Paragraph("[", new RunningTitle(), "|", new RunningTitle(2), "]"), Footer = new Paragraph(new PageNumber(), "/", new PageCount()) };

    [Fact]
    public void The_top_of_a_page_says_what_it_is_about()
    {
        var pages = Pages(Document(Lines("a", 3), new PageBreak(), new Heading(1, "One"), Lines("b", 3), new Heading(2, "Sub"), new PageBreak(), Lines("c", 2), new PageBreak(), "d", new Heading(2, "Next"), new Heading(2, "Last"), new PageBreak(), "e", new PageBreak(),
            "f", new Heading(1, "Two"), new PageBreak(), "g", new Heading(1, "Hidden") { Bookmark = false }) with { Page = Titled });
        Assert.Equal(["[|]", "[One|Sub]", "[One|Sub]", "[One|Next]", "[One|Last]", "[Two|Last]", "[Two|]"], pages.Select(page => page[0]));
        Assert.All(pages.Index(), page => Assert.Equal($"{page.Index + 1}/7", page.Item[^1]));
        Assert.Equal(["[1. One|]"], Pages(Document(new Heading(1, "One")) with { Page = Titled, HeadingNumbers = ["{1}."] }).Select(page => page[0]));

        Assert.Equal(PdfRejection.Misplaced, Document(new Paragraph(new RunningTitle())).Refuse());
        Assert.Equal(PdfRejection.WrongNumber, (Document("a") with { Page = new() { Footer = new Paragraph(new RunningTitle(7)) } }).Refuse());
    }

    [Fact]
    public void Titles_that_take_more_lines_are_still_true()
    {
        // Titles of one to five lines, so the heading of a page may be pushed off it by its own words at the top.
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var body = new List<Block>();
            for (var i = 0; i < 30; i++) body.Add(i % 2 == 0 && random.Next(3) > 0 ? new Heading(random.Next(1, 3), $"h{i}" + string.Concat(Enumerable.Repeat(" wordy", random.Next(0, 24)))) { Style = new() { Size = 10 }, KeepTogether = true } : Lines($"t{i}_", random.Next(1, 6)));
            var pages = Pages(Document(body) with { Page = Titled with { Height = 300, Header = new Column(new Paragraph("<", new RunningTitle(), ">"), new Paragraph("<", new RunningTitle(2), ">")) } });
            string[] carried = ["", ""];
            foreach (var page in pages)
            {
                var text = string.Join(' ', page.SkipLast(1));
                var ends = text.IndexOf('>', text.IndexOf('>') + 1) + 1;
                var said = text[..ends].Split('>').Take(2).Select(title => title.Trim(' ', '<')).ToArray();
                var here = System.Text.RegularExpressions.Regex.Matches(text[ends..], @"\bh(\d+)(?: wordy)*").Select(match => (Heading: (Heading)body[int.Parse(match.Groups[1].Value)], Said: match.Value)).ToArray();
                for (var level = 1; level <= 2; level++) Assert.True((here.FirstOrDefault(one => one.Heading.Level == level).Said ?? carried[level - 1]) == said[level - 1], $"seed {seed}, level {level}: '{said[level - 1]}' stands above '{string.Join(' ', page)}'");
                foreach (var (heading, words) in here)
                {
                    carried[heading.Level - 1] = words;
                    if (heading.Level == 1) carried[1] = "";
                }
            }
        }
    }

    [Fact]
    public void Headings_of_groups_come_back_on_the_next_page()
    {
        for (var seed = 0; seed < 600; seed++)
        {
            var random = new Random(seed);
            var levels = Enumerable.Range(0, 40).Select(_ => random.Next(9) switch { 0 => 1, 1 => 2, 2 when seed % 2 == 0 => 3, _ => 0 }).Append(0).ToArray();
            var table = new Table(Width.Share())
            {
                Padding = 0, Header = seed % 3 == 0 ? [new("head")] : [], Footer = seed % 5 == 0 ? part => [new($"sum{part.End}")] : null,
                Rows = [.. levels.Select((level, i) => new TableRow($"r{i}") { GroupLevel = level })],
            };
            var pages = Pages(Document(table) with { Page = Small(random.Next(10, 18)) });
            var next = 0;
            foreach (var page in pages)
            {
                var rows = page.Where(line => line[0] == 'r').Select(line => int.Parse(line[1..])).ToArray();
                var first = Array.FindIndex(rows, row => row >= next);
                // What the first new row belongs to, from the outside in.
                var open = new List<int>();
                for (int row = next - 1, below = levels[next] == 0 ? int.MaxValue : levels[next]; row >= 0; row--)
                    if (levels[row] > 0 && levels[row] < below) (below, open) = (levels[row], [row, .. open]);
                Assert.Equal(open, rows[..first]);
                Assert.Equal(Enumerable.Range(next, rows.Length - first), rows[first..]);
                next = rows[^1] + 1;
                if (next < levels.Length && rows[first..].Any(row => levels[row] == 0)) Assert.Equal(0, levels[rows[^1]]); // a heading is never the last
            }
            Assert.Equal(levels.Length, next);
        }
    }

    [Fact]
    public void Headings_of_groups_give_way_when_there_is_no_room()
    {
        var table = new Table(Width.Share()) { Padding = 0, Rows = [new(Lines("g", 5)) { GroupLevel = 1 }, new("a"), new(Lines("b", 5)), new("c")] };
        Assert.Equal(["g1 g2 g3 g4 g5 a", "b1 b2 b3 b4 b5 c"], Pages(Document(table) with { Page = Small(6) }).Select(page => string.Join(' ', page)));
        // One that is itself too high for a page says nothing on the next.
        Assert.Equal(["g1 g2 g3", "g4 g5 a", "b1 b2 b3", "b4 b5 c"], Pages(Document(table) with { Page = Small(4) }).Select(page => string.Join(' ', page)));
        Assert.Equal(PdfRejection.WrongTable, Document(table with { Rows = [new("a") { GroupLevel = -1 }] }).Refuse());
        Assert.Equal(PdfRejection.WrongTable, Document(new Table(20, 20) { Rows = [new(new Cell("a") { Rows = 2 }, "b"), new("c") { GroupLevel = 1 }] }).Refuse());
        // What comes back is not read again.
        var read = new PrintedFile((Document(new Table(Width.Share()) { Padding = 0, Rows = [new("g") { GroupLevel = 1 }, .. Enumerable.Range(1, 5).Select(i => new TableRow($"{i}"))] }) with { Page = Small(4), Title = "T", Language = "en" }).Print(new() { Accessible = true }).Bytes);
        Assert.Equal(2, read.Pages.Count);
        Assert.Equal("Document(Table(TR(TD'g') TR(TD'1') TR(TD'2') TR(TD'3') TR(TD'4') TR(TD'5')))", read.Structure().ToString());
    }

    [Fact]
    public void Random_documents_keep_all_their_words()
    {
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        Parallel.For(0, 1500, seed =>
        {
            var (document, _) = RefusalTests.Any(seed, picture);
            var plain = document.ToPdf();
            var numbered = document with { HeadingNumbers = ["{1}.", new("{1}.{2:a}") { Restarts = false }, "{3:I}"], Page = document.Page with { Header = new Paragraph(new RunningTitle(), new RunningTitle(3)) { MaxLines = 2 } } };
            var result = numbered.ToPdf(new() { MaxPages = 5000 });
            if (plain is not PdfResult.Done) return;
            if (result is PdfResult.Rejected { Reason: not PdfRejection.TooLarge } refused) Assert.Fail($"seed {seed}: {refused}");
            if (result is PdfResult.Done done) Assert.Equal(done.Bytes, Assert.IsType<PdfResult.Done>(numbered.ToPdf(new() { MaxPages = 5000 })).Bytes);
        });
    }
}
