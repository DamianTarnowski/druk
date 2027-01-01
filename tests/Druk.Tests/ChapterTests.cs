using System.Text.RegularExpressions;
using System.Xml.Linq;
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
    public void A_number_written_in_no_known_way_is_refused(string format) => Assert.Equal(DocumentRejection.WrongNumber, (Document(new Heading(1, "x")) with { HeadingNumbers = [format] }).Refuse());

    [Fact]
    public void A_heading_that_goes_has_no_bookmark()
    {
        var gone = new TextStyle { Change = new(ChangeKind.Deleted) };
        var document = Document(new Heading(1, "Rate 5%"), new Heading(1, "Rate 90%") { Style = gone }, new Column(new Heading(1, "Rate 95%")) { Style = gone }, new Heading(1, "Payment"));
        foreach (var one in new[] { document, document.AcceptChanges() })
        {
            var file = one.Read();
            Assert.Equal(["Rate 5%", "Payment"], file.Numbers.Select(number => Regex.Match(file.Object(number), @"/Title \(([^)]*)\).*/Dest").Groups[1].Value).Where(title => title.Length > 0));
        }
    }

    [Fact]
    public void A_bookmark_says_only_what_stays()
    {
        static TextStyle Style(ChangeKind kind) => new() { Change = new(kind) };
        var document = Document(new Heading(1, "Fees") { Id = "fees" }, new Heading(1, "Rent") { Id = "rent" }, new Heading(1, "See ", new NumberOf("fees", Style(ChangeKind.Deleted)), new NumberOf("rent", Style(ChangeKind.Inserted)),
            new Link("https://example.com", " then", new Text(" now")) { Style = Style(ChangeKind.Deleted) }, new Blank("day", Style(ChangeKind.Deleted)), new Link("https://example.com", " or later"))) with { HeadingNumbers = ["{1}."], Title = "T" };
        var file = document.Read();
        Assert.Equal(["1. Fees", "2. Rent", "3. See 2 or later"], file.Numbers.Select(number => Regex.Match(file.Object(number), @"/Title \((\d[^)]*)\)").Groups[1].Value).Where(title => title.Length > 0));
        file = document.AcceptChanges().Read();
        Assert.Equal(["1. Fees", "2. Rent", "3. See 2 or later"], file.Numbers.Select(number => Regex.Match(file.Object(number), @"/Title \((\d[^)]*)\)").Groups[1].Value).Where(title => title.Length > 0));
    }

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

        Assert.Equal(DocumentRejection.WrongLink, Document(new Paragraph(new NumberOf("money")), money).Refuse());
        Assert.Equal(DocumentRejection.WrongLink, (Document(new Paragraph(new NumberOf("x")), money) with { HeadingNumbers = ["{1}", "{2}"] }).Refuse());
        Assert.Equal(DocumentRejection.WrongLink, (Document(new Paragraph(new NumberOf("money")), money with { Numbered = false }) with { HeadingNumbers = ["{1}", "{2}"] }).Refuse());
    }

    private static List Points(string? reference, Func<int, string>? marker, params Block[] items) => new(items) { Marker = marker, Reference = reference };

    private static NumberOf Of(string id, NumberPath path = NumberPath.FromHere) => new(id) { Path = path };

    /// <summary>Sections, subsections, points and letters as in a Polish contract, and what a text in each place says of the others.</summary>
    internal static Document Clauses(Block first, Block? inside = null, Block? later = null) => Document(first,
        new Heading(1, "Rent") { Id = "rent" },
        Points("ust. {0}", List.Numbers,
            new Column("The tenant pays:", Points("pkt {0}", n => $"{n})", new Paragraph("the rent") { Id = "sum" }, new Column("these too:", Points("lit. {0}", List.Letters, "water", new Paragraph("light") { Id = "light" }, inside ?? "gas")) { Id = "costs" })) { Id = "pays" },
            new Paragraph("Interest") { Id = "interest" }),
        new Heading(1, "End"),
        Points("ust. {0}", List.Numbers, later ?? "Nothing", new Paragraph("Last") { Id = "last" })) with { HeadingNumbers = ["§ {1}"], Title = "T", Language = "en" };

    private static string Said(Document document, string from) => Assert.Single(document.Read().Lines(1), line => line.Contains(from, StringComparison.Ordinal)).Replace('\u00A0', ' ');

    [Fact]
    public void A_point_is_called_what_somebody_needs_who_reads_it_there()
    {
        Block See() => new Paragraph("see ", Of("sum"), "; ", Of("light"), "; ", Of("costs"), "; ", Of("interest"), "; ", Of("last"), "; ", Of("rent"), ".");
        Assert.EndsWith("see § 1 ust. 1 pkt 1; § 1 ust. 1 pkt 2 lit. b; § 1 ust. 1 pkt 2; § 1 ust. 2; § 2 ust. 2; § 1.", Said(Clauses(See()), "see "));
        Assert.EndsWith("see pkt 1; lit. b; pkt 2; ust. 2; § 2 ust. 2; § 1.", Said(Clauses("x", See()), "see "));
        Assert.EndsWith("see § 1 ust. 1 pkt 1; § 1 ust. 1 pkt 2 lit. b; § 1 ust. 1 pkt 2; § 1 ust. 2; ust. 2; § 1.", Said(Clauses("x", null, See()), "see "));
        Assert.EndsWith("see § 1 ust. 1 pkt 2 lit. b; lit. b; § 1.", Said(Clauses("x", new Paragraph("see ", Of("light", NumberPath.Whole), "; ", Of("light", NumberPath.Own), "; ", Of("rent", NumberPath.Own), ".")), "see "));
        // One reference in two places, and one in a footer, say all of it.
        var one = Of("light");
        var both = Clauses(new Paragraph("first ", one), new Paragraph("then ", one)) with { Page = Small(20) with { Footer = new Paragraph("foot ", Of("sum")) } };
        Assert.EndsWith("first § 1 ust. 1 pkt 2 lit. b", Said(both, "first "));
        Assert.EndsWith("then § 1 ust. 1 pkt 2 lit. b", Said(both, "then "));
        Assert.EndsWith("foot § 1 ust. 1 pkt 1", Said(both, "foot "));
        // In a note, in a link and in one of several variants it stands where these do.
        Assert.Contains(Clauses("x", new Paragraph("gas", new Footnote("note ", Of("light")))).Read().Lines(1), line => line.EndsWith("note lit.\u00A0b", StringComparison.Ordinal));
        Assert.EndsWith("see lit. b", Said(Clauses("x", new Paragraph("see ", new Link("#light", Of("light")))), "see "));
        Assert.EndsWith("see lit. b", Said(Clauses("x", new FirstThatFits(new Paragraph("see ", Of("light")))), "see "));
    }

    [Fact]
    public void A_point_is_named_as_the_list_says()
    {
        string See(NumberOf asked, params Block[] body) => Said(Document([.. body, new Paragraph("see ", asked)]) with { HeadingNumbers = ["{1}."] }, "see ")[4..];
        var point = new Paragraph("here") { Id = "x" };
        Assert.Equal("2", See(Of("x"), Points(null, List.Numbers, "a", point)));
        Assert.Equal("b)", See(Of("x"), Points(null, List.Letters, "a", point)));
        Assert.Equal("(b)", See(Of("x"), Points("({0})", List.Letters, "a", point)));
        Assert.Equal("clause 2", See(Of("x"), Points("clause {0}", n => $"§ {n}.", "a", point)));
        Assert.Equal("7", See(Of("x"), Points(null, List.Numbers, "a", new Column("b", new Frame(point))) with { Start = 6 }));
        // As in English contracts, and under a heading that has no number any more.
        Block[] clauses = [new Heading(1, "Rent"), Points(".{0}", List.Numbers, "a", new Column("b", Points("({0})", List.Letters, point)))];
        Assert.Equal("1.2(a)", See(Of("x", NumberPath.Whole), clauses));
        Assert.Equal("(a)", See(Of("x", NumberPath.Own), clauses));
        Assert.Equal("1.2(a)", See(Of("x", NumberPath.Whole), new Heading(1, "Rent"), Points(null, n => $"1.{n}", "a", new Column("b", Points("({0})", List.Letters, point)))));
        Assert.Equal("1 12", See(Of("x", NumberPath.Whole), new Heading(1, "Rent"), new List(point) { Marker = List.Numbers, Start = 12 }));
        Assert.Equal("1 1)", See(Of("x", NumberPath.Whole), new Heading(1, "Rent"), Points(null, n => $"{n})", point))); // 1) is not a longer way to say 1
        Assert.Equal("ust. 1", See(Of("x"), new Heading(1, "Rent"), new Heading(1, "Annex") { Numbered = false }, Points("ust. {0}", List.Numbers, point)));
        Assert.Equal("1 ust. 1", See(Of("x", NumberPath.Whole), new Heading(1, "Rent"), new Heading(2, "Smaller") { Numbered = false }, Points("ust. {0}", List.Numbers, point)));
    }

    [Fact]
    public void A_reference_that_would_mislead_is_refused()
    {
        DocumentRejection See(NumberOf asked, params Block[] body) => (Document([.. body, new Paragraph("see ", asked)]) with { HeadingNumbers = ["{1}."] }).Refuse();
        var point = new Paragraph("here") { Id = "x" };
        Assert.Equal(DocumentRejection.WrongLink, See(Of("x"), Points(null, null, point))); // a dash
        Assert.Equal(DocumentRejection.WrongLink, See(Of("x"), Points(null, _ => "", point)));
        Assert.Equal(DocumentRejection.WrongLink, See(Of("x"), Points(null, null, new Column("a", Points(null, List.Numbers, point))))); // in which of the dashes?
        Assert.Equal(DocumentRejection.WrongLink, See(Of("x"), Points(null, List.Numbers, point), new Heading(1, "Other"))); // the reader would look for it under 1
        Assert.Equal(DocumentRejection.WrongLink, See(Of("x"), new FirstThatFits(Points(null, List.Numbers, point))));
        Assert.Equal(DocumentRejection.WrongLink, See(Of("y"), Points(null, List.Numbers, point)));
        Assert.Equal(DocumentRejection.WrongLink, See(new(null!), point));
        Assert.Equal(DocumentRejection.WrongNumber, See(Of("x"), Points("ust.", List.Numbers, point)));
        var twice = new Paragraph(Of("x"));
        Assert.Equal(DocumentRejection.WrongLink, See(Of("x", NumberPath.Own), Points(null, List.Numbers, point), new Heading(1, "One"), twice, new Heading(1, "Two"), twice));
        Assert.Equal("1", Said(Document(Points(null, List.Numbers, point), new Heading(1, "Other"), new Paragraph("see ", Of("x", NumberPath.Own))) with { HeadingNumbers = ["{1}."] }, "see ")[4..]);
    }

    [Fact]
    public void A_heading_that_went_holds_no_points()
    {
        TextStyle went = new() { Change = new(ChangeKind.Deleted) }, came = new() { Change = new(ChangeKind.Inserted) };
        Document Of(TextStyle? middle, TextStyle? last) => Document(new Heading(1, "A"), Points("ust. {0}", List.Numbers, "a"), new Heading(1, "B") { Style = middle },
            Points("ust. {0}", List.Numbers, new Paragraph("here") { Id = "x", Style = last }), new Heading(1, "C"), new Paragraph("see ", new NumberOf("x"))) with { HeadingNumbers = ["§ {1}"] };
        Assert.Equal("see § 2 ust. 1", Said(Of(null, null), "see "));
        Assert.Equal("see § 1 ust. 1", Said(Of(went, null), "see "));
        Assert.Equal("see § 2 ust. 1", Said(Of(went, went), "see "));
        Assert.Equal("see § 2 ust. 1", Said(Of(came, null), "see "));
        Assert.Equal("see § 1 ust. 1", Said(Of(came, went), "see "));
        // In Word the bookmark stands at the heading that stays.
        var body = DocxTests.Part(DocxTests.Word(Of(went, null)), "word/document.xml");
        XNamespace W = body.Name.Namespace;
        Assert.Contains("A", body.Descendants(W + "bookmarkStart").Where(one => ((string?)one.Attribute(W + "name"))!.StartsWith("_Ref", StringComparison.Ordinal)).Select(one => one.Parent!.Value));
        Assert.DoesNotContain("B", body.Descendants(W + "bookmarkStart").Where(one => ((string?)one.Attribute(W + "name"))!.StartsWith("_Ref", StringComparison.Ordinal)).Select(one => one.Parent!.Value));
    }

    [Fact]
    public void Numbers_that_cannot_be_are_refused_every_time()
    {
        var document = Document(new Heading(1, "A"), new Heading(1, "B"), Points(null, List.Numbers, new Paragraph("here") { Id = "x" }), new Paragraph(new NumberOf("x"), new NumberOf("x"), new NumberOf("y"))) with { HeadingNumbers = ["{1:Z}"] };
        Assert.Equal(DocumentRejection.WrongNumber, document.Refuse());
        Assert.Contains("here", document.ToMarkdown(), StringComparison.Ordinal);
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
        Assert.Equal(["[|]", "[One|Sub]", "[One|Sub]", "[One|Next]", "[One|Last]", "[Two|]", "[Two|]"], pages.Select(page => page[0]));
        Assert.All(pages.Index(), page => Assert.Equal($"{page.Index + 1}/7", page.Item[^1]));
        Assert.Equal(["[1. One|]"], Pages(Document(new Heading(1, "One")) with { Page = Titled, HeadingNumbers = ["{1}."] }).Select(page => page[0]));

        Assert.Equal(DocumentRejection.Misplaced, Document(new Paragraph(new RunningTitle())).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, (Document("a") with { Page = new() { Footer = new Paragraph(new RunningTitle(7)) } }).Refuse());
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
                for (var level = 1; level <= 2; level++) Assert.True((here.FirstOrDefault(one => one.Heading.Level == level).Said ?? (level == 2 && here.Any(one => one.Heading.Level == 1) ? "" : carried[level - 1])) == said[level - 1], $"seed {seed}, level {level}: '{said[level - 1]}' stands above '{string.Join(' ', page)}'");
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
        Assert.Equal(DocumentRejection.WrongTable, Document(table with { Rows = [new("a") { GroupLevel = -1 }] }).Refuse());
        Assert.Equal(DocumentRejection.WrongTable, Document(new Table(20, 20) { Rows = [new(new Cell("a") { Rows = 2 }, "b"), new("c") { GroupLevel = 1 }] }).Refuse());
        // What comes back is not read again.
        var read = new PrintedFile((Document(new Table(Width.Share()) { Padding = 0, Rows = [new("g") { GroupLevel = 1 }, .. Enumerable.Range(1, 5).Select(i => new TableRow($"{i}"))] }) with { Page = Small(4), Title = "T", Language = "en" }).Print(new() { Accessible = true }).Bytes);
        Assert.Equal(2, read.Pages.Count);
        Assert.Equal("Document(Table(TR(TD'g') TR(TD'1') TR(TD'2') TR(TD'3') TR(TD'4') TR(TD'5')))", read.Structure().ToString());
    }

    [Fact]
    public void Notes_stand_at_the_bottom_of_their_page()
    {
        var twice = new Footnote("twice");
        var file = (Document(new Heading(1, "Top", new Footnote("of the heading")), new Paragraph("a", new Footnote("first ", new Link("https://example.com", "link")), " b", new Footnote("star") { Mark = "*" }, " c", twice), new Paragraph("d", twice),
            new Table(Width.Auto, Width.Auto) { Rows = [new("x", new Cell(new Paragraph(new Link("https://example.com", "y", new Footnote("in a cell")))))] }) with { Page = Small(20), Title = "T", Language = "en" }).Print(new() { Accessible = true });
        var read = new PrintedFile(file.Bytes);
        var words = read.Text(1);
        var notes = words.Where(piece => piece.Size == 8).GroupBy(piece => piece.Top).OrderBy(line => line.Key).Select(line => string.Concat(line.OrderBy(piece => piece.X).Select(piece => piece.Text)).Trim('\u00A0')).ToArray();
        Assert.Equal(["of the heading", "first link", "star", "twice", "in a cell"], notes);
        Assert.True(words.Where(piece => piece.Size == 8).Min(piece => piece.Top) > words.Where(piece => piece.Text is "x" or "d").Max(piece => piece.Top));
        Assert.Equal("Document(H1('Top' Link'1' Note'1\u00A0of the heading') P('a' Link'2' Note('2\u00A0first ' Link'link') ' b' Link'*' Note'*\u00A0star' ' c' Link'3' Note'3\u00A0twice') P('d' Link'3') Table(TR(TD'x' TD(Link'y' Link'4' Note'4\u00A0in a cell'))))",
            read.Structure().ToString());
        Assert.Contains("/IDTree", read.Object(PrintedFile.Reference(read.Root, "StructTreeRoot")));
        // All seven numbers lead to a place in the file.
        Assert.Equal(6, PrintedFile.References(read.Object(read.Pages[0]), "Annots").Count(number => read.Object(number).Contains("/Dest")));
    }

    [Fact]
    public void Notes_and_text_share_the_page_and_nothing_is_lost()
    {
        var full = 0;
        for (var seed = 0; seed < 700; seed++)
        {
            var random = new Random(seed);
            var notes = 0;
            Inline[] Words(int count, bool noted) => [.. Enumerable.Range(0, count).SelectMany(i => noted && random.Next(12) == 0 ? new Inline[] { "word", new Footnote($"n{++notes}n" + string.Concat(Enumerable.Repeat(" small", random.Next(random.Next(20) == 0 ? 200 : 12)))), " " } : ["word "])];
            Block Any() => random.Next(4) switch
            {
                0 => new Table(Width.Share(), Width.Share()) { Header = random.Next(2) == 0 ? [new(new Paragraph(Words(2, true)), "h")] : [], Rows = [.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => new TableRow(new Paragraph(Words(random.Next(9), true)), new Paragraph(Words(random.Next(9), true))))] },
                1 => new Row(new Paragraph(Words(random.Next(30), true)), new Paragraph(Words(random.Next(30), true))),
                _ => new Paragraph(Words(random.Next(80), true)) { KeepTogether = random.Next(4) == 0 },
            };
            var body = Enumerable.Range(0, random.Next(1, 9)).Select(i => i == 4 ? new PageBreak() : Any()).ToArray();
            var document = Document(body) with { Page = Small(random.Next(8, 25)) with { Footer = random.Next(2) == 0 ? new Paragraph("page ", new PageNumber(), " of ", new PageCount()) : null } };
            var file = document.Read();
            var (before, started) = ("", new HashSet<string>());
            var text = "";
            for (var page = 1; page <= file.Pages.Count; page++)
            {
                var pieces = file.Text(page);
                var small = pieces.Where(piece => piece.Size is > 7.9 and < 8.1).ToArray();
                var large = pieces.Where(piece => piece.Size > 9.9 && !piece.Text.Contains("page")).ToArray();
                if (small.Length > 0 && large.Length > 0) Assert.True(small.Min(piece => piece.Top) > large.Where(piece => piece.Text.Contains('w') || piece.Text.Contains('h')).Select(piece => piece.Top).DefaultIfEmpty(0).Max(), $"seed {seed}, page {page}: a note stands among the text");
                Assert.All(pieces, piece => Assert.True(piece.Top < document.Page.Height - 9, $"seed {seed}, page {page}: '{piece.Text}' is below the page"));
                text += string.Concat(small.Select(piece => piece.Text));
                // The number and its note are on one page, unless a note before took too much.
                var numbers = pieces.Where(piece => piece.Size is > 6 and < 7 && char.IsAsciiDigit(piece.Text[0])).Select(piece => piece.Text).ToArray();
                foreach (var number in numbers) if (small.Any(piece => piece.Text.Contains($"n{number}n"))) started.Add(number);
                full += numbers.Length;
            }
            Assert.Equal(notes, Enumerable.Range(1, notes).Count(note => text.Contains($"n{note}n")));
        }
        Assert.True(full > 3000);
    }

    [Fact]
    public void Notes_take_no_more_room_than_they_need()
    {
        // Ten lines of text, each with a note: on a page there is room for as many as go there together with their notes.
        var note = new Footnote("n");
        var page = Small(20);
        var lines = Enumerable.Range(1, 40).Select(i => new Paragraph($"line{i}", new Footnote($"note{i}"))).ToArray();
        var file = (Document(lines) with { Page = page, Gap = 0 }).Read();
        for (var i = 1; i < file.Pages.Count; i++)
        {
            var text = file.Lines(i);
            var here = text.Count(line => line.StartsWith("line", StringComparison.Ordinal));
            Assert.Equal(here, text.Count(line => line.Contains("note")));
            var noteLine = LineHeight * 0.8;
            Assert.Equal((int)Math.Floor((page.Height - 20 - 10.5 + 2) / (LineHeight + noteLine + 2)), here);
        }
    }

    [Fact]
    public void A_long_note_leaves_the_page_to_the_text_before_it()
    {
        // The note at line 18 takes half a page. The page ends before that line, and not where there would be room for the note as well.
        var note = new Footnote(string.Join('\n', Enumerable.Range(1, 12).Select(i => $"s{i}")));
        var lines = Enumerable.Range(1, 30).Select(i => new Paragraph(i == 18 ? [$"t{i}", note] : [new Text($"t{i}")])).ToArray();
        var file = (Document(lines) with { Page = Small(20), Gap = 0 }).Read();
        Assert.Equal(Enumerable.Range(1, 17).Select(i => $"t{i}"), file.Lines(1));
        Assert.Contains(file.Lines(2), line => line.EndsWith("s12", StringComparison.Ordinal));
        // Something that cannot be divided does not drive away the notes of the text below it.
        var tall = new Frame(new Spacer(LineHeight * 11)) { Background = Colour.Grey(200), KeepTogether = true, MinHeight = LineHeight * 11 };
        var mixed = (Document([tall, .. Enumerable.Range(1, 9).Select(i => new Paragraph($"t{i}", new Footnote("s\ns")))]) with { Page = Small(20), Gap = 0 }).Read().Text(1);
        Assert.InRange(mixed.Count(piece => piece.Text.StartsWith('t')), 2, 5);
        Assert.Equal(mixed.Count(piece => piece.Text.StartsWith('t')) * 2, mixed.Count(piece => piece.Text.EndsWith('s')));
    }

    [Fact]
    public void Notes_do_not_stand_on_the_table_above_them()
    {
        // The last row has empty room at its end, which is left out for the note.
        var table = new Table(Width.Share()) { Padding = 0, Outline = new(1, Colour.Black), Rows = [new(new Cell(new Column(new Paragraph("a", new Footnote("b\nb\nb\nb")), new Spacer(LineHeight * 10))) { Background = Colour.Grey(230) })] };
        var file = (Document(table) with { Page = Small(13) }).Read();
        var content = System.Text.Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[0]), "Contents")));
        var boxes = System.Text.RegularExpressions.Regex.Matches(content, @"(\S+) (\S+) (\S+) (\S+) re").Select(match => (Bottom: Number(match, 2), Height: Number(match, 4))).ToArray();
        var line = boxes.MinBy(box => Math.Abs(box.Height - 0.5)).Bottom; // of the notes
        Assert.All(boxes.Where(box => box.Height > 20), box => Assert.True(box.Bottom > line, $"{box} reaches below {line}"));

        static double Number(System.Text.RegularExpressions.Match match, int group) => double.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void A_note_stands_once_on_a_page_however_many_times_its_number_does()
    {
        var note = new Footnote(string.Join('\n', Enumerable.Range(1, 30).Select(i => $"s{i}")));
        var file = (Document([new Paragraph("a", note), .. Enumerable.Range(1, 12).Select(i => new Paragraph($"b{i}", note, "\n\n"))]) with { Page = Small(20) }).Read();
        for (var page = 1; page <= file.Pages.Count; page++) Assert.All(file.Text(page).Where(piece => piece.Text.StartsWith('s')).GroupBy(piece => piece.Text), copies => Assert.Single(copies));
        // On pages of two widths it is still one thing to read.
        var wide = new PrintedFile((Document(new Paragraph("a", new Footnote("s") is var one ? one : one), new PageBreak(new() { Width = 500 }), new Paragraph("b", one)) with { Title = "T", Language = "en" }).Print(new() { Accessible = true }).Bytes);
        Assert.Equal("Document(P('a' Link'1' Note'1\u00A0s') P('b' Link'1'))", wide.Structure().ToString());
    }

    [Fact]
    public void Only_notes_that_are_printed_are_counted()
    {
        var choice = new FirstThatFits(new Paragraph(string.Concat(Enumerable.Repeat("long ", 40)), new Footnote("x"), new Footnote("y")), new Paragraph("short", new Footnote("z"))) { MaxHeight = 20 };
        Assert.Equal(["1"], (Document(choice) with { Page = Small(20) }).Read().Text(1).Where(piece => piece.Size is > 6 and < 7).Select(piece => piece.Text)); // the number in the text
        // A mistake in one note says nothing about the next.
        var refused = Assert.IsType<PdfResult.Rejected>(Document(new Paragraph("a", new Footnote(new PageNumber())), new Paragraph("b", new Footnote("fine"))).ToPdf());
        Assert.Empty(refused.Others);
    }

    [Fact]
    public void Headings_of_groups_return_after_a_page_without_them()
    {
        var table = new Table(Width.Share()) { Padding = 0, Rows = [new("g") { GroupLevel = 1 }, .. Enumerable.Range(1, 5).Select(i => new TableRow($"r{i}")), new(Lines("b", 6)), .. Enumerable.Range(6, 7).Select(i => new TableRow($"r{i}"))] };
        Assert.Equal(["g r1 r2 r3 r4 r5", "b1 b2 b3 b4 b5 b6", "g r6 r7 r8 r9 r10", "g r11 r12"], Pages(Document(table) with { Page = Small(6) }).Select(page => string.Join(' ', page)));
    }

    [Fact]
    public void A_heading_that_comes_back_with_its_table_is_no_new_one()
    {
        var table = new Table(Width.Share()) { Padding = 0, Header = [new(new Heading(2, "two") { Style = new() { Size = 10 } })], Rows = [new(new Heading(3, "three") { Style = new() { Size = 10 } }), .. Enumerable.Range(1, 20).Select(i => new TableRow($"r{i}"))] };
        var pages = Pages(Document(table) with { Page = Small(12) with { Header = new Paragraph("<", new RunningTitle(3), ">") } });
        Assert.All(pages, page => Assert.Equal("<three>", page[0]));
    }

    [Fact]
    public void Notes_that_cannot_be_are_refused()
    {
        var note = new Footnote("n");
        Assert.Equal(DocumentRejection.Misplaced, Document(new Paragraph(new Footnote("a", new Footnote("b")))).Refuse());
        Assert.Equal(DocumentRejection.Misplaced, (Document(new Paragraph(note)) with { Page = new() { Footer = new Paragraph(note) } }).Refuse());
        Assert.Equal(DocumentRejection.Misplaced, Document(new Table(100) { Rows = [new("a")], Footer = _ => [new(new Paragraph(new Footnote("b")))] }).Refuse());
        Assert.Equal("Body[1].Blocks[0]", Assert.IsType<PdfResult.Rejected>(Document("a", new Column(new Paragraph("b", new Footnote("\u6f22")))).ToPdf()).Where);
        // A note of many pages, and one that finds no room on the page of its number.
        var long_ = Document(new Paragraph("a", new Footnote(string.Join('\n', Enumerable.Range(1, 100).Select(i => $"r{i}")))), "b") with { Page = Small(12) };
        Assert.Equal(Enumerable.Range(1, 100).Select(i => $"r{i}"), Enumerable.Range(1, long_.Print().Pages).SelectMany(page => long_.Read().Lines(page)).Select(line => line.Split('\u00A0')[^1]).Where(line => line[0] == 'r'));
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
            if (result is PdfResult.Rejected { Reason: not DocumentRejection.TooLarge } refused) Assert.Fail($"seed {seed}: {refused}");
            if (result is PdfResult.Done done) Assert.Equal(done.Bytes, Assert.IsType<PdfResult.Done>(numbered.ToPdf(new() { MaxPages = 5000 })).Bytes);
        });
    }
}
