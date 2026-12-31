using System.Text;
using System.Xml.Linq;
using Druk.Samples;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Two versions of a document in one, remarks, and places that are still to be filled in.</summary>
public class ChangeTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>A document as one string, a line for each block, with [-what is gone-] and {+what is new+}.</summary>
    private static string Show(Document document) => string.Join('\n', document.Body.Select(block => Show(block, null)));

    private static string Show(Block? block, TextChange? around) => block switch
    {
        null => "",
        Paragraph one => Show(one.Content, one.Style?.Change ?? around),
        Heading one => "#" + Show(one.Content, one.Style?.Change ?? around),
        Column one => string.Join('\n', one.Blocks.Select(inside => Show(inside, one.Style?.Change ?? around))),
        List one => "(" + string.Join("; ", one.Items.Select(inside => Show(inside, one.Style?.Change ?? around))) + ")",
        Frame one => "<" + Show(one.Content, one.Style?.Change ?? around) + ">",
        Row one => string.Join(" & ", one.Items.Select(item => Show(item.Content, around))),
        Table one => string.Join('\n', one.Header.Concat(one.Rows).Concat(one.Footer?.Invoke(new(0, one.Rows.Count, true)) ?? [])
            .Select(row => string.Join(" | ", row.Cells.Select(cell => Show(cell?.Content, cell?.Style?.Change ?? row.Style?.Change ?? one.Style?.Change ?? around))))),
        _ => Mark(block.GetType().Name, around),
    };

    private static string Show(IReadOnlyList<Inline> content, TextChange? around) => string.Concat(content.Select(inline => inline switch
    {
        Text one => Mark(one.Value, one.Style?.Change ?? around),
        Link one => "<" + Show(one.Content, one.Style?.Change ?? around) + ">",
        Footnote one => Mark("^", one.Change ?? around) + "(" + Show(one.Content, one.Change ?? around) + ")",
        Blank one => Mark($"[{one.Name}]", one.Style?.Change ?? around),
        NumberOf one => Mark("§" + one.Id, one.Style?.Change ?? around),
        _ => Mark(inline.GetType().Name, around),
    })).Replace("-][-", "").Replace("+}{+", "");

    private static string Mark(string text, TextChange? change) => change?.Kind switch { ChangeKind.Deleted => $"[-{text}-]", ChangeKind.Inserted => $"{{+{text}+}}", _ => text };

    private static string Compare(Block before, Block after) => Show(Document(after).ChangesSince(Document(before)).Document);

    [Theory]
    [InlineData("The rent is 1 200,00 zł a month.", "The rent is 1 350,00 zł a month.", "The rent is [-1 200,00-]{+1 350,00+} zł a month.")]
    [InlineData("Paid within 14 days.", "Paid within 30 days of the invoice.", "Paid within [-14-]{+30+} days{+ of the invoice+}.")]
    [InlineData("One two three", "One three", "One [-two -]three")]
    [InlineData("On 12.03.2026 at 10:30", "On 13.03.2026 at 10:30", "On [-12.03.2026-]{+13.03.2026+} at 10:30")]
    [InlineData("The seller gives the keys to the buyer on the day of signing.", "The seller hands over all documents to the buyer after payment.",
        "The seller [-gives the keys-]{+hands over all documents+} to the buyer [-on the day of signing-]{+after payment+}.")]
    [InlineData("Same", "Same", "Same")]
    [InlineData("no\u00A0break", "no break", "no break")]
    [InlineData("zażółć gęślą jaźń", "zażółć gęślą jaźnie", "zażółć gęślą [-jaźń-]{+jaźnie+}")]
    public void Words_are_compared_as_people_read_them(string before, string after, string shown) => Assert.Equal(shown, Compare(before, after).Replace('\u00A0', ' '));

    [Fact]
    public void Paragraphs_come_and_go()
    {
        var before = Document(new Heading(1, "Terms"), "The first paragraph stays as it is.", "This one is taken out of the contract.", "The third paragraph speaks of 14 days.", "The last one stays too.");
        var after = Document(new Heading(1, "Terms"), "The first paragraph stays as it is.", "The third paragraph speaks of 30 days.", "Something entirely different comes here now.", "The last one stays too.");
        var made = after.ChangesSince(before, "Anna", new(2026, 12, 31, 18, 0, 0, TimeSpan.FromHours(1)));
        Assert.Equal("""
            #Terms
            The first paragraph stays as it is.
            [-This one is taken out of the contract.-]
            The third paragraph speaks of [-14-]{+30+} days.
            {+Something entirely different comes here now.+}
            The last one stays too.
            """.ReplaceLineEndings("\n"), Show(made.Document));
        Assert.Equal([
            new("This one is taken out of the contract.", "") { Where = "Body[2]", Section = "Terms" },
            new("14", "30") { Where = "Body[3]", Section = "Terms", Text = "The third paragraph speaks of 30 days." },
            new("", "Something entirely different comes here now.") { Where = "Body[4]", Section = "Terms" },
        ], made.Changes);
        Assert.Equal("Anna", ((Paragraph)made.Document.Body[2]).Style!.Change!.Author);
        Assert.Equal(after, made.Document.AcceptChanges());
        Assert.Equal(before, made.Document.RejectChanges());
        Assert.Equal(after.Print().Bytes, made.Document.AcceptChanges().Print().Bytes);
    }

    [Fact]
    public void The_same_document_has_no_changes()
    {
        foreach (var make in (Func<Document>[])[Samples.Charts.Make, Graphics.Make, Handbook.Make, Inspection.Make, () => Samples.Invoice.Make(), Letter.Make, Proposal.Make, () => Report.Make(3, 40), Statement.Make, StructuredInvoice.Make])
        {
            var made = make().ChangesSince(make());
            Assert.True(made.Changes.Count == 0, $"{make().Title}: {string.Join(", ", made.Changes)}");
            Assert.Equal(make().Print().Bytes, made.Document.Print().Bytes);
        }
    }

    [Fact]
    public void Lists_tables_and_frames_are_compared_inside()
    {
        Assert.Equal("(one thing; [-two things here-]; {+another matter altogether+}; three)", Compare(new List("one thing", "two things here", "three"), new List("one thing", "another matter altogether", "three")));
        Assert.Equal("<price [-5-]{+6+} zł>", Compare(new Frame(new Paragraph("price 5 zł")), new Frame(new Paragraph("price 6 zł"))));
        Assert.Equal("left & [-a-]{+b+}", Compare(new Row(new RowItem("left", Width.Share()), "a"), new Row(new RowItem("left", Width.Share()), "b")));
        Table Make(params (string, int)[] rows) => new(Width.Share(), Width.Auto)
        {
            Header = [new("What", "How much")],
            Rows = [.. rows.Select(row => new TableRow(row.Item1, $"{row.Item2}"))],
            Footer = part => [new("Sum", $"{rows[part.SoFar].Sum(row => row.Item2)}")],
        };
        var (before, after) = (Make(("chair", 5), ("table", 7), ("lamp", 1)), Make(("chair", 5), ("lamp", 2), ("sofa", 40)));
        var made = Document(after).ChangesSince(Document(before));
        Assert.Equal("""
            What | How much
            chair | 5
            [-table-] | [-7-]
            lamp | [-1-]{+2+}
            {+sofa+} | {+40+}
            Sum | [-13-]{+47+}
            """.ReplaceLineEndings("\n"), Show(made.Document));
        Assert.Equal(["table | 7", "1", "", "13"], made.Changes.Select(change => change.Before));
        Assert.Equal(["", "2", "sofa | 40", "47"], made.Changes.Select(change => change.After));
        // Page by page, each version has the sums of its own rows.
        foreach (var (document, sums) in new[] { (made.Document.AcceptChanges(), "Sum47"), (made.Document.RejectChanges(), "Sum13") }) Assert.Equal(sums, document.Read().Lines(1)[^1].Replace(" ", ""));
        var narrow = made.Document with { Page = Small(6) };
        var pages = narrow.Read();
        Assert.True(pages.Pages.Count > 1);
        Assert.Contains("Sum125", pages.Lines(1)[^1].Replace(" ", "")); // 12 for the chair and the table that is gone, 5 for the chair alone
    }

    [Fact]
    public void A_table_with_other_columns_is_another_table()
    {
        var made = Document(new Table(Width.Auto) { Rows = [new("a")] }).ChangesSince(Document(new Table(Width.Auto, Width.Auto) { Rows = [new("a", "b")] }));
        Assert.Equal("[-a-] | [-b-]\n{+a+}", Show(made.Document));
        made.Document.Print();
    }

    [Fact]
    public void Rows_that_a_cell_holds_together_stay_together()
    {
        static Table Make(params (string Name, string[] Lines)[] groups) => new(Width.Auto, Width.Share())
        {
            Rows = [.. groups.SelectMany(group => group.Lines.Select((line, i) => i == 0 ? new TableRow(new Cell(group.Name) { Rows = group.Lines.Length }, line) : new TableRow(line)))],
        };
        var made = Document(Make(("north", ["a", "b"]), ("south", ["c", "d x"]))).ChangesSince(Document(Make(("east", ["q", "w", "e"]), ("south", ["c", "d y"])))).Document;
        Assert.Equal("[-east-] | [-q-]\n[-w-]\n[-e-]\n{+north+} | {+a+}\n{+b+}\nsouth | c\nd [-y-]{+x+}", Show(made));
        made.Print();
        DocxTests.Word(made);
    }

    [Fact]
    public void Numbers_count_in_the_version_they_belong_to()
    {
        static Document Make(params string[] sections) => Document([.. sections.SelectMany(name => new Block[] { new Heading(1, name), new List($"{name} one is long enough", $"{name} two is long enough") { Marker = List.Numbers } })]) with { HeadingNumbers = ["§ {1}"] };
        var made = Make("Parties", "Payment", "End").ChangesSince(Make("Parties", "Secrets", "Payment", "End")).Document;
        var lines = made.Read().Lines(1).ConvertAll(line => line.Replace('\u00A0', ' '));
        Assert.Equal(["§ 1 Parties", "§ 2 Secrets", "§ 2 Payment", "§ 3 End"], lines.Where(line => line.StartsWith('§')));
        var items = Document(new List("a first item", "a second item", "a third item") { Marker = List.Numbers }).ChangesSince(Document(new List("a first item", "x y z", "a second item", "a third item") { Marker = List.Numbers }));
        Assert.Equal(["1.a first item", "2.x y z", "2.a second item", "3.a third item"], items.Document.Read().Lines(1));
        // Word counts everything until somebody accepts it, and then again.
        var body = DocxTests.Part(DocxTests.Word(items.Document), "word/document.xml");
        Assert.Equal(4, body.Descendants(W + "numPr").Count());
    }

    [Fact]
    public void Notes_links_and_references_survive()
    {
        var before = Document(new Heading(1, "Start") { Id = "start" }, new Heading(1, "Middle") { Id = "gone" },
            new Paragraph("See ", new NumberOf("gone"), " and ", new Link("#gone", "there"), " or ", new Link("https://example.com", "outside"), new Footnote("A note of five words."), "."));
        var after = Document(new Heading(1, "Start") { Id = "start" },
            new Paragraph("See ", new NumberOf("start"), " and ", new Link("#start", "there"), " or ", new Link("https://example.com", "outside the house"), new Footnote("A note of six words."), "."));
        (before, after) = (before with { HeadingNumbers = ["{1}"] }, after with { HeadingNumbers = ["{1}"] });
        var made = after.ChangesSince(before);
        Assert.Equal("#Start\n#[-Middle-]\nSee [-2-]{+§start+} and [-there-]<{+there+}> or <outside{+ the house+}>^(A note of [-five-]{+six+} words.).", Show(made.Document));
        made.Document.Print(new() { Standard = PdfStandard.PdfA2b });
        DocxTests.Word(made.Document);
        Assert.Equal(after, made.Document.AcceptChanges());
    }

    [Fact]
    public void Any_two_versions_give_both_back()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var (before, after) = Pair(seed);
            var made = after.ChangesSince(before);
            Same(Plain(after), Plain(made.Document.AcceptChanges()), $"{seed}, new");
            Same(Spaces(Plain(before)).Replace("#", ""), Spaces(Plain(made.Document.RejectChanges())).Replace("#", ""), $"{seed}, old");
            if (Spaces(Plain(before)) == Spaces(Plain(after))) Assert.Empty(made.Changes);
            else if (Spaces(Plain(before)).Replace("#", "") != Spaces(Plain(after)).Replace("#", "")) Assert.NotEmpty(made.Changes); // a heading that became a paragraph only looks different
            if (seed % 5 > 0) continue;
            made.Document.Print(new() { Accessible = true });
            if (seed % 20 == 0) DocxTests.Word(made.Document);
        }

        static void Same(string wanted, string found, string about)
        {
            var at = wanted.Zip(found).TakeWhile(pair => pair.First == pair.Second).Count();
            Assert.True(wanted == found, $"{about}: '{wanted[Math.Max(0, at - 40)..Math.Min(wanted.Length, at + 40)]}' and '{found[Math.Max(0, at - 40)..Math.Min(found.Length, at + 40)]}'");
        }

        // What it says, without what only the marks brought: columns around things and nothing in the place of nothing.
        static string Plain(Document document) => string.Join('\n', Show(document).Split('\n').Where(line => line.Length > 0)).Replace('\u00A0', ' ');

        // Two spaces instead of one are no change, and the marked document has those of the new version.
        static string Spaces(string text) => System.Text.RegularExpressions.Regex.Replace(text, " +", " ");
    }

    private static readonly string[] Some = ["the", "seller", "buyer", "pays", "1 200,00", "zł", "within", "14", "days", "of", "signing", ",", ".", "§", "contract", "żółć", "\u00A0", "a-b"];

    /// <summary>Two versions of something that nobody would write.</summary>
    internal static (Document Before, Document After) Pair(int seed)
    {
        var random = new Random(seed);
        var body = Blocks(random, 3);
        var other = Edit(random, body);
        return (Document([.. body]) with { Title = "T", Language = "en" }, Document([.. other]) with { Title = "T", Language = "en" });
    }

    private static string Text(Random random, int most) => string.Join(' ', Enumerable.Range(0, random.Next(1, most)).Select(_ => Some[random.Next(Some.Length)]));

    private static List<Block> Blocks(Random random, int depth) => [.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => Make(random, depth))];

    private static Block Make(Random random, int depth) => random.Next(depth > 0 ? 9 : 3) switch
    {
        0 => new Heading(random.Next(1, 4), Text(random, 5)),
        1 or 2 or 3 => new Paragraph(Text(random, 20), new Text(Text(random, 5), TextStyle.Strong), " ", new Link("https://example.com", Text(random, 4)), " ", Text(random, 9)),
        4 => new List([.. Blocks(random, depth - 1)]) { Marker = random.Next(2) == 0 ? List.Numbers : null },
        5 => new Frame(new Column([.. Blocks(random, depth - 1)])),
        6 => new Table(Width.Share(), Width.Share()) { Rows = [.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => new TableRow(Text(random, 5), Text(random, 3)))] },
        7 => new Row(Text(random, 5), Text(random, 5)),
        _ => new Column([.. Blocks(random, depth - 1)]),
    };

    private static List<Block> Edit(Random random, List<Block> blocks)
    {
        var made = new List<Block>();
        foreach (var block in blocks)
        {
            var what = random.Next(10);
            if (what == 0) continue;
            if (what == 1) made.Add(Make(random, 1));
            made.Add(what < 6 ? block : block switch
            {
                Paragraph one => new Paragraph([.. one.Content.SelectMany(inline => random.Next(4) == 0 ? new[] { inline, new Text(Text(random, 4)) } : random.Next(6) == 0 ? [] : [inline])]),
                List one => new List([.. Edit(random, [.. one.Items])]) { Marker = one.Marker },
                Table one => new Table(one.Columns) { Rows = [.. one.Rows.Where(_ => random.Next(4) > 0), new(Text(random, 4), Text(random, 4))] },
                Frame one => new Frame(new Column([.. Edit(random, [.. ((Column)one.Content).Blocks])])),
                _ => Make(random, 2),
            });
        }
        return made;
    }

    [Fact]
    public void What_is_too_much_to_compare_is_shown_whole()
    {
        Block block = "x";
        Block other = "y";
        for (var i = 0; i < 60; i++) (block, other) = (new Column(block, block), new Column(other, other)); // more paragraphs than there are atoms
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Document(block).ChangesSince(Document(other)).Document.AcceptChanges().RejectChanges();
        Assert.Empty(Document(block).Blanks());
        var before = Document([.. Enumerable.Range(0, 4000).Select(i => (Block)$"paragraph {i} of the old text {i * 7}")]);
        var after = Document([.. Enumerable.Range(0, 4000).Select(i => (Block)$"clause {i} in a new text {i * 11}")]);
        after.ChangesSince(before);
        var words = string.Join(' ', Enumerable.Range(0, 200_000).Select(i => "w" + i % 977));
        Document(words).ChangesSince(Document(words.Replace("w5", "v5")));
        Assert.True(watch.Elapsed < Patience(12), $"{watch.Elapsed}");
    }

    [Fact]
    public void Remarks_are_annotations_and_comments()
    {
        var time = new DateTimeOffset(2026, 12, 31, 18, 5, 0, TimeSpan.FromHours(1));
        var remark = new Comment("Check the date.\nIt is a Sunday.") { Author = "Jan Kowalski", Time = time };
        var document = Document(new Paragraph("Signed on ", new Text("3 May", new() { Comment = remark }), " in Warsaw."), new Paragraph("All of this.") { Style = new() { Comment = new("Why?") } }) with { Title = "T", Language = "en", Author = "Anna" };
        var file = new PrintedFile(document.Print(new() { Standard = PdfStandard.PdfA2a }).Bytes);
        var notes = file.Numbers.Select(file.Object).Where(one => one.Contains("/Subtype /Highlight")).ToList();
        Assert.Equal(2, notes.Count);
        Assert.True(notes[0].Contains("/M (D:20261231180500+01'00)"), notes[0]);
        Assert.Contains("/T (Jan Kowalski)", notes[0]);
        Assert.Contains("/T (Anna)", notes[1]);
        Assert.Contains("Annot", file.Structure().ToString());
        var word = DocxTests.Word(document);
        var comments = DocxTests.Part(word, "word/comments.xml").Elements(W + "comment").ToList();
        Assert.Equal(["Check the date.|It is a Sunday.", "Why?"], comments.Select(one => string.Join('|', one.Elements(W + "p").Select(line => line.Value))));
        Assert.Equal(["Jan Kowalski", "Anna"], comments.Select(one => one.Attribute(W + "author")!.Value));
        Assert.Equal("2026-12-31T18:05:00Z", comments[0].Attribute(W + "date")!.Value);
        Assert.Equal(2, DocxTests.Part(word, "word/document.xml").Descendants(W + "commentReference").Count());
    }

    [Fact]
    public void Tracked_changes_are_those_of_Word()
    {
        var before = Document("Payment within 14 days.", "Goes away for good.", new Table(Width.Auto) { Rows = [new("first row"), new("second line")] });
        var after = Document("Payment within 30 days.", "Entirely new sentence.", new Table(Width.Auto) { Rows = [new("first row"), new("another thing")] }) with { Author = "Office" };
        var made = after.ChangesSince(before, "Anna").Document;
        var body = DocxTests.Part(DocxTests.Word(made, new() { TrackChanges = true }), "word/document.xml");
        Assert.Equal(["14", "Goes away for good.", "second line"], body.Descendants(W + "del").Where(one => one.Value.Length > 0).Select(one => one.Value));
        Assert.Equal(["30", "Entirely new sentence.", "another thing"], body.Descendants(W + "ins").Where(one => one.Value.Length > 0).Select(one => one.Value));
        Assert.All(body.Descendants(W + "del").Concat(body.Descendants(W + "ins")), one => Assert.Equal("Anna", one.Attribute(W + "author")!.Value));
        Assert.All(body.Descendants(W + "del"), one => Assert.Empty(one.Descendants(W + "t")));
        Assert.Single(body.Descendants(W + "trPr").Elements(W + "del"));
        Assert.Single(body.Descendants(W + "trPr").Elements(W + "ins"));
        Assert.Equal(body.Descendants().Attributes(W + "id").Count(), body.Descendants().Attributes(W + "id").Select(one => one.Value).Distinct().Count());
    }

    [Fact]
    public void Blanks_are_found_and_filled_in()
    {
        var template = Document(new Paragraph("Dear ", new Blank("name", TextStyle.Strong), ", you owe ", new Blank("amount"), "."), new Table(Width.Share()) { Rows = [new(new Blank("date") { Text = "........" })], Footer = _ => [new(new Blank("sum"))] })
            with { Page = new() { Footer = new Paragraph(new Blank("number")) } };
        Assert.Equal(["name", "amount", "date", "sum", "number"], template.Blanks());
        Assert.Contains("Dear [name], you owe [amount].", template.Read().Lines(1));
        Assert.Contains("........", template.Read().Lines(1));
        Assert.Equal(PdfRejection.NotFinal, template.Refuse(new() { Final = true }));
        var values = new Dictionary<string, string> { ["name"] = "Anna", ["amount"] = "5 zł", ["date"] = "3 May", ["sum"] = "5", ["number"] = "1/2026" };
        var some = template.Fill(name => name == "name" ? new Text(values[name]) : null);
        Assert.Equal(["amount", "date", "sum", "number"], some.Blanks());
        Assert.Equal(new Text("Anna", TextStyle.Strong), ((Paragraph)some.Body[0]).Content[1]);
        Assert.Equal(["sum"], template.Fill(values.Where(one => one.Key != "sum").ToDictionary()).Blanks());
        Assert.Equal(["sum"], template.Fill(new Dictionary<string, string>(values) { ["sum"] = null! }).Blanks());
        var full = template.Fill(values);
        Assert.Empty(full.Blanks());
        full.Print(new() { Final = true });
        var body = DocxTests.Part(DocxTests.Word(template), "word/document.xml");
        Assert.Equal(["name", "amount", "date", "sum"], body.Descendants(W + "sdt").Select(one => one.Descendants(W + "alias").Single().Attribute(W + "val")!.Value));
    }

    [Fact]
    public void Nothing_unfinished_goes_out()
    {
        var final = new PdfOptions { Final = true };
        Assert.Equal(PdfRejection.NotFinal, Document(new Paragraph(new Text("x", new() { Change = new(ChangeKind.Inserted) }))).Refuse(final));
        Assert.Equal(PdfRejection.NotFinal, Document(new Paragraph(new Text("x", new() { Comment = new("y") }))).Refuse(final));
        var refused = Assert.IsType<PdfResult.Rejected>(Document("a", new List("b", new Paragraph(new Blank("c"))), new Paragraph(new Blank("d"))).ToPdf(final));
        Assert.Equal("Body[1].Items[1]", refused.Where);
        Assert.Equal("Body[2]", Assert.Single(refused.Others).Where);
        Document("a").Print(final);
    }

    [Fact]
    public void Pictures_come_and_go()
    {
        static Document Make(string code) => Document("Before.", new QrCode(code) { SpaceBefore = 5 }, new QrCode("stays"), "After.") with { Title = "T", Language = "en" };
        var made = Make("new").ChangesSince(Make("old"));
        Assert.Equal("Before.\n[-QrCode-]\n{+QrCode+}\nQrCode\nAfter.", Show(made.Document));
        made.Document.Print(new() { Accessible = true });
        var body = DocxTests.Part(DocxTests.Word(made.Document), "word/document.xml");
        Assert.Single(body.Descendants(W + "del").Descendants(W + "drawing"));
        Assert.Single(body.Descendants(W + "ins").Descendants(W + "drawing"));
    }

    [Fact]
    public void Highlighted_text_has_its_colour_in_both_files()
    {
        var document = Document(new Paragraph("plain ", new Text("marked", new() { Highlight = new(255, 255, 0) })));
        Assert.Contains("1 1 0 rg", Operations(document));
        Assert.Equal("FFFF00", DocxTests.Part(DocxTests.Word(document), "word/document.xml").Descendants(W + "shd").Single().Attribute(W + "fill")!.Value);

        static string Operations(Document document)
        {
            var file = document.Read();
            return Encoding.ASCII.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[0]), "Contents")));
        }
    }

    /// <summary>An old amount and the new one have nothing between them, and neither of them is torn apart for that.</summary>
    [Fact]
    public void Amounts_stay_whole_beside_each_other()
    {
        for (var width = 60; width < 200; width += 5)
        {
            Document Said(string amount) => Document(new Paragraph($"Kaucja wynosi {amount} zł i jest płatna z góry.")) with { Language = "pl", Page = new() { Width = width + 40, Height = 300, Margins = 20 } };
            var lines = Said("13 500,00").ChangesSince(Said("12 600,00")).Document.Read().Lines(1);
            Assert.DoesNotContain(lines, line => line.EndsWith("12", StringComparison.Ordinal) || line.EndsWith("13", StringComparison.Ordinal) || line.StartsWith("500,00", StringComparison.Ordinal) || line.StartsWith("zł", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Marks_of_another_kind_are_told()
    {
        static Document Make(Func<int, string>? marker, int start = 1) => Document(new List("The seller brings the signs.", "The buyer pays.") { Marker = marker, Start = start });

        var change = Assert.Single(Make(null).ChangesSince(Make(List.Numbers)).Changes);
        Assert.Equal(("1.", "–", "Body[0].Marker"), (change.Before, change.After, change.Where));
        Assert.Equal(("1.", "1)"), Assert.Single(Make(number => $"{number})").ChangesSince(Make(List.Numbers)).Changes) is var other ? (other.Before, other.After) : default);
        // A clause before it moves them all on, and that is no change of theirs.
        Assert.Empty(Make(number => $"3.{number}", 12).ChangesSince(Make(number => $"2.{number}")).Changes);
    }

    [Fact]
    public void A_note_that_came_is_told_with_its_words()
    {
        Document Said(params Inline[] content) => Document(new Paragraph(content));
        var change = Assert.Single(Said("There is interest.", new Footnote("By the law in force.")).ChangesSince(Said("There is interest.")).Changes);
        Assert.Equal(("", "[By the law in force.]"), (change.Before, change.After));
    }

    /// <summary>
    /// The mark at the end of a paragraph cannot go where nothing follows that could join it, so the paragraph before gives its own, as Word does. Then a program that
    /// accepts or rejects comes to one of the two versions and leaves nothing empty behind.
    /// </summary>
    [Theory]
    [InlineData("a", "a b")]
    [InlineData("a", "a b c")]
    [InlineData("a b", "a")]
    [InlineData("a b c", "a")]
    [InlineData("a b", "a c")]
    [InlineData("a b c", "a d e")]
    [InlineData("a b c", "a d")]
    [InlineData("b", "c d")]
    [InlineData("a b x", "a c x")]
    public void The_last_paragraph_leaves_its_mark_to_the_one_before(string before, string after)
    {
        Document Said(string words) => Document([.. words.Split(' ').Select(word => (Block)new Paragraph($"{word}{word}{word} {word}{word}"))]);
        var both = Said(after).ChangesSince(Said(before)).Document;
        var paragraphs = Paragraphs(DocxTests.Word(both).Bytes);
        Assert.Null(paragraphs[^1].Mark);
        foreach (var (kind, version) in new[] { ("del", after), ("ins", before) })
        {
            // Text and marks of this kind go; a paragraph without its mark joins the next.
            var (made, open) = (new List<string>(), "");
            foreach (var (text, mark) in paragraphs)
            {
                open += string.Concat(text.Where(run => run.Kind != kind).Select(run => run.Text));
                if (mark == kind) continue;
                made.Add(open);
                open = "";
            }
            Assert.Equal(version.Split(' ').Select(word => $"{word}{word}{word} {word}{word}"), made);
        }
    }

    private static List<(List<(string Text, string? Kind)> Text, string? Mark)> Paragraphs(byte[] docx)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx));
        using var stream = zip.GetEntry("word/document.xml")!.Open();
        return [.. XDocument.Load(stream).Descendants(W + "p").Select(p => (
            p.Descendants().Where(one => one.Name == W + "t" || one.Name == W + "delText").Select(one => (one.Value, one.Ancestors().FirstOrDefault(up => up.Name == W + "ins" || up.Name == W + "del")?.Name.LocalName)).ToList(),
            p.Element(W + "pPr")?.Element(W + "rPr")?.Elements().FirstOrDefault(one => one.Name == W + "ins" || one.Name == W + "del")?.Name.LocalName))];
    }
}
