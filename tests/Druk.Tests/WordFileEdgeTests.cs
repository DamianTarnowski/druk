using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Druk.Tests;

// What files of others hold that nobody thinks of first: ends that somebody has deleted, hidden words, fields that never end, and what is made to do harm.
public partial class WordFileTests
{
    private const string Ends = "<w:rPr><w:del w:id=\"900\" w:author=\"Other\" w:date=\"2026-01-01T00:00:00Z\"/></w:rPr>";

    private static string R(string text, string look = "") => $"<w:r>{(look.Length > 0 ? $"<w:rPr>{look}</w:rPr>" : "")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string Gone(string runs, int id = 901) => $"<w:del w:id=\"{id}\" w:author=\"Other\">{runs.Replace("w:t>", "w:delText>", StringComparison.Ordinal).Replace("<w:t ", "<w:delText ", StringComparison.Ordinal)}</w:del>";

    private static IReadOnlyList<WordProblem> Notices(byte[] file, params WordEdit[] edits) => Assert.IsType<WordReviseResult.Done>(Open(file).Revise(edits, By)).Notices;

    /// <summary>What the edits make of the file when everything is accepted. Refused, it says what it said before.</summary>
    private static string[] After(byte[] file, params WordEdit[] edits)
    {
        var made = Bytes(file, edits);
        Assert.Equal(Decided(file, isAccepted: false), Decided(made, isAccepted: false));
        return Decided(made, isAccepted: true);
    }

    [Fact]
    public void Paragraphs_without_an_end_between_them_are_one()
    {
        var file = Made(Item("The rent is ").Replace("</w:pPr>", Ends + "</w:pPr>", StringComparison.Ordinal) + Item("500 a month.") + Item("The third."), Numbering);
        var open = Open(file);
        // Word 16 shows the same number twice, because one of them is left.
        Assert.Equal([("§ 1", true), ("§ 1", false), ("§ 2", false)], open.Paragraphs.Select(one => (one.Label!, one.JoinsNext)));
        Assert.Contains("~ its end is marked as deleted", WordJson.Numbered(open), StringComparison.Ordinal);

        Assert.Equal(["The rent is 500 a month.", "New.", "The third."], After(file, new WordEdit.Insert(1, "New.")));
        Assert.Equal(["New.", "The rent is 500 a month.", "The third."], After(file, new WordEdit.Insert(2, "New.") { Before = true }));
        Assert.Equal(["The rent is 500 a month.", "One.", "Two.", "The third."], After(file, new WordEdit.Insert(2, "Two."), new WordEdit.Insert(1, "One.")));
        Assert.Equal(WordProblemKind.Joined, Assert.Single(Notices(file, new WordEdit.Insert(1, "New."))).Kind);
        // What stays needs an end.
        Assert.Equal(["The rent is ", "The third."], After(file, new WordEdit.Delete(2)));
        Assert.Equal(WordProblemKind.Joined, Assert.Single(Notices(file, new WordEdit.Delete(2))).Kind);
        Assert.Equal(["500 a month.", "The third."], After(file, new WordEdit.Delete(1)));
        Assert.Equal(["The third."], After(file, new WordEdit.Delete(1), new WordEdit.Delete(2)));
        Assert.Equal(["The rent is ", "New.", "The third."], After(file, new WordEdit.Delete(2), new WordEdit.Insert(2, "New.")));

        // Nothing is left of a paragraph whose words have gone as well, and nobody has to hear of that.
        file = Made(Item("One.") + $"<w:p><w:pPr>{Ends}</w:pPr>{Gone(R("Two."))}</w:p>" + Item("Three."), Numbering);
        Assert.Equal(["One.", "New.", "Three."], After(file, new WordEdit.Insert(2, "New.")));
        Assert.Empty(Notices(file, new WordEdit.Insert(2, "New.")));
    }

    [Fact]
    public void What_is_deleted_as_a_whole_is_no_text()
    {
        var box = "<w:p><w:r><w:pict><v:shape xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:textbox><w:txbxContent>" + P("In the box.") + "</w:txbxContent></v:textbox></v:shape></w:pict></w:r></w:p>";
        var open = Open(Made(P("One.") + $"<w:del w:id=\"5\" w:author=\"Other\">{P("Gone.")}</w:del>" + box + P("End.")));
        Assert.Equal(["One.", "", "", "In the box.", "End."], open.Paragraphs.Select(one => one.Text));
        Assert.NotNull(open.Paragraphs[1].Lock);
    }

    [Fact]
    public void Lists_that_take_their_look_from_one_style_count_for_themselves()
    {
        // As Word 16 shows them.
        const string Linked = """
            <w:abstractNum w:abstractNumId="0"><w:multiLevelType w:val="multilevel"/><w:styleLink w:val="Own"/><w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/><w:lvlJc w:val="left"/></w:lvl></w:abstractNum>
            <w:abstractNum w:abstractNumId="1"><w:multiLevelType w:val="multilevel"/><w:numStyleLink w:val="Own"/></w:abstractNum><w:abstractNum w:abstractNumId="2"><w:multiLevelType w:val="multilevel"/><w:numStyleLink w:val="Own"/></w:abstractNum>
            <w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num><w:num w:numId="2"><w:abstractNumId w:val="1"/></w:num><w:num w:numId="3"><w:abstractNumId w:val="2"/></w:num>
            """;
        static string Of(string text, int list) => P(text, $"<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"{list}\"/></w:numPr>");
        var file = Made(Of("a", 2) + Of("b", 2) + Of("c", 3) + Of("d", 3), Linked, extra: null);
        file = Added(file, "styles", "<w:style w:type=\"numbering\" w:styleId=\"Own\"><w:name w:val=\"Own\"/><w:pPr><w:numPr><w:numId w:val=\"1\"/></w:numPr></w:pPr></w:style>");
        Assert.Equal(["1.", "2.", "1.", "2."], Open(file).Paragraphs.Select(one => one.Label));
    }

    /// <summary>The file with one more part that its text refers to.</summary>
    private static byte[] Added(byte[] file, string kind, string inner, string? name = null)
    {
        name ??= kind;
        using var made = new MemoryStream();
        using (var from = new ZipArchive(new MemoryStream(file)))
        using (var to = new ZipArchive(made, ZipArchiveMode.Create, true))
        {
            foreach (var entry in from.Entries)
            {
                var text = Entry(file, entry.FullName);
                if (entry.FullName == "word/_rels/document.xml.rels") text = text.Replace("</Relationships>", $"<Relationship Id=\"rId9{name}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/{kind}\" Target=\"{name}.xml\"/></Relationships>", StringComparison.Ordinal);
                if (entry.FullName == "[Content_Types].xml") text = text.Replace("</Types>", $"<Override PartName=\"/word/{name}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.{kind}+xml\"/></Types>", StringComparison.Ordinal);
                Put(to, entry.FullName, text);
            }
            Put(to, $"word/{name}.xml", $"<w:{kind switch { "header" => "hdr", "footer" => "ftr", _ => kind }} xmlns:w=\"{W}\">{inner}</w:{kind switch { "header" => "hdr", "footer" => "ftr", _ => kind }}>");
        }
        return made.ToArray();

        static void Put(ZipArchive to, string name, string text)
        {
            using var stream = to.CreateEntry(name).Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
    }

    [Fact]
    public void A_new_list_leaves_the_numbers_behind_it_alone()
    {
        var file = Made(Item("a") + Item("b") + Item("c") + Item("d") + Item("see", 1), "<!-- <w:num></w:num> -->" + Numbering + "<!-- </w:num> -->");
        var made = Bytes(file, new WordEdit.Insert(2, "own") { Restarts = true }, new WordEdit.Insert(2, "two"));
        Assert.Equal(["§ 1", "§ 2", "§ 1", "§ 2", "§ 3", "§ 4", "4.1."], Open(made).Paragraphs.Select(one => one.Label));
        Assert.Contains("<!-- </w:num> -->", Entry(made, "word/numbering.xml"), StringComparison.Ordinal);
        // Where a number says those of the levels above, the list cannot be another one, and that is told.
        Assert.Equal(WordProblemKind.List, Assert.Single(Notices(file, new WordEdit.Insert(5, "x") { Restarts = true })).Kind);
        // The last paragraph makes room for a new one, but not for one that begins a list.
        file = Made(Item("a") + Item("b"), Numbering);
        Assert.Equal(["§ 1", "§ 1"], Open(Bytes(file, new WordEdit.Delete(2), new WordEdit.Insert(2, "own") { Restarts = true })).Paragraphs.Where(one => one.Text.Length > 0).Select(one => one.Label));
    }

    [Fact]
    public void New_words_can_be_seen_also_beside_hidden_ones()
    {
        var file = Made($"<w:p>{R("Payment is due in ")}{R("about ", "<w:vanish/>")}{R("30 days.")}</w:p>" + P("All of it.", "<w:pStyle w:val=\"Secret\"/>"));
        file = Added(file, "styles", "<w:style w:type=\"paragraph\" w:styleId=\"Secret\"><w:name w:val=\"Secret\"/><w:rPr><w:vanish/></w:rPr></w:style>");
        Assert.Equal(["about ", "All of it."], Open(file).Paragraphs.Select(one => one.Hidden));
        var after = Revised(file, new WordEdit.Replace(1, "within 14") { Old = "about 30" }, new WordEdit.Insert(2, "New."));
        Assert.Equal(["Payment is due in within 14 days.", "All of it.", "New."], after.Paragraphs.Select(one => one.Text));
        Assert.Equal([null, "All of it.", null], after.Paragraphs.Select(one => one.Hidden));

        // Nobody sees what stands in a cell over which another one reaches.
        static string Cell(string text, string look = "") => $"<w:tc><w:tcPr>{look}</w:tcPr>{P(text)}</w:tc>";
        var covered = Open(Made("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr>" + Cell("Both", "<w:vMerge w:val=\"restart\"/>") + "</w:tr><w:tr>" + Cell("The fee is 9%.", "<w:vMerge/>") + "</w:tr></w:tbl>" + P("End.")));
        Assert.Equal([null, "The fee is 9%.", null], covered.Paragraphs.Select(one => one.Hidden));
    }

    private static string Field(string kind) => $"<w:r><w:fldChar w:fldCharType=\"{kind}\"/></w:r>";

    [Fact]
    public void A_field_that_never_ends_hides_nothing()
    {
        // Word 16 shows all of this text.
        var open = Open(Made(P("One.") + $"<w:p>{R("Two ")}{Field("begin")}{R("goes on.")}</w:p>" + P("Three.") + $"<w:p>{Field("begin")}{R("Four.")}</w:p>"));
        Assert.Equal(["One.", "Two goes on.", "Three.", "Four."], open.Paragraphs.Select(one => one.Text));
        Assert.All(open.Paragraphs, one => Assert.Null(one.Lock));
        // Another field in the same file is one all the same.
        var file = Made($"<w:p>{Field("begin")}{R("Lone ")}</w:p><w:p>{R("See ")}{Field("begin")}<w:r><w:instrText> REF a </w:instrText></w:r>{Field("separate")}{R("§ 4")}{Field("end")}{R(".")}</w:p>");
        Assert.Equal("See § 4.", Open(file).Paragraphs[1].Text);
        Assert.Equal(WordProblemKind.Field, Assert.Single(Notices(file, new WordEdit.Replace(2, "§ 5") { Old = "§ 4" })).Kind);
        // One that somebody has deleted does not end another.
        file = Made($"<w:p>{Field("begin")}<w:r><w:instrText> TOC </w:instrText></w:r>{Field("separate")}{R("Page 1")}{Gone(Field("begin") + Field("separate") + R("old") + Field("end"))}</w:p><w:p>{R("Page 2")}{Field("end")}</w:p>" + P("Free."));
        Assert.Equal([true, true, false], Open(file).Paragraphs.Select(one => one.Lock is not null));
        Assert.Equal(["Page 1", "Page 2", "Free."], Open(file).Paragraphs.Select(one => one.Text));
    }

    [Fact]
    public void Small_files_cannot_take_much_time_or_memory()
    {
        var watch = Stopwatch.StartNew();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var many = string.Concat(Enumerable.Repeat($"<w:p>{Field("begin")}</w:p>", 20_000));
        Assert.Equal(20_000, Open(Made(many)).Paragraphs.Count);
        Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(Made(many + "<w:p>" + string.Concat(Enumerable.Repeat(Field("end"), 20_000)) + "</w:p>")));
        // All comments are about the same words, and all paragraphs have the same long mark.
        var words = new string('x', 1_000_000);
        var notes = string.Concat(Enumerable.Range(0, 1000).Select(i => $"<w:comment w:id=\"{i}\" w:author=\"A\"><w:p/></w:comment>"));
        var file = Open(Made($"<w:p>{string.Concat(Enumerable.Range(0, 1000).Select(i => $"<w:commentRangeStart w:id=\"{i}\"/>"))}{R(words)}{string.Concat(Enumerable.Range(0, 1000).Select(i => $"<w:commentRangeEnd w:id=\"{i}\"/>"))}</w:p>", comments: notes));
        Assert.Equal(1000, file.Comments.Count);
        Assert.InRange(WordJson.Numbered(file).Length, 1_000_000, 1_500_000);
        file = Open(Made(string.Concat(Enumerable.Repeat(Item("a"), 1000)), Numbering.Replace("decimal", "bullet", StringComparison.Ordinal).Replace("§ %1", words, StringComparison.Ordinal)));
        Assert.InRange(WordJson.Numbered(file).Length, 1000, 300_000);
        // A paragraph of very many runs.
        var runs = Made($"<w:p>{string.Concat(Enumerable.Range(0, 20_000).Select(i => R($"w{i} ", i % 2 == 0 ? "<w:b/>" : "")))}</w:p>" + P("End."));
        Assert.IsType<WordReviseResult.Done>(Open(runs).Revise([new WordEdit.Delete(1)], By));
        Assert.True(watch.Elapsed < Printing.Patience(20), $"It took {watch.Elapsed}.");
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 3_000_000_000);
        // Many parts, each of which is allowed, are too much together.
        var large = Made(P("a"));
        for (var i = 0; i < 6; i++) large = Added(large, "header", "<w:p>" + string.Concat(Enumerable.Repeat("<w:r/>", 1_000_000)) + "</w:p>", $"header{i}");
        Assert.Equal(WordRejection.TooLarge, Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(large)).Reason);
    }

    [Fact]
    public void An_archive_that_lies_about_itself_is_refused()
    {
        // The long form of an archive, with places behind the end of everything.
        foreach (var place in (long[])[long.MaxValue, long.MaxValue - 40, -1, 98, 60])
        {
            using var made = new MemoryStream();
            using var writer = new BinaryWriter(made);
            writer.Write(0x06064b50u); writer.Write(44L); writer.Write((short)45); writer.Write((short)45); writer.Write(0); writer.Write(0); writer.Write(1L); writer.Write(1L); writer.Write(46L); writer.Write(place);
            writer.Write(0x07064b50u); writer.Write(0); writer.Write(place); writer.Write(1);
            writer.Write(0x06054b50u); writer.Write((short)0); writer.Write((short)0); writer.Write(ushort.MaxValue); writer.Write(ushort.MaxValue); writer.Write(uint.MaxValue); writer.Write(uint.MaxValue); writer.Write((short)0);
            Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(made.ToArray()));
        }
        // Sizes and places in the list of files, one after another.
        var file = Made(P("a"));
        var list = BitConverter.ToInt32(file, file.Length - 6);
        for (var at = list; at < list + 46; at++)
            foreach (var value in (byte[])[0, 1, 0x7F, 0x80, 0xFF])
            {
                var other = (byte[])file.Clone();
                other[at] = value;
                _ = WordFile.Open(other);
                for (var next = at; next < Math.Min(at + 4, list + 46); next++) other[next] = value;
                _ = WordFile.Open(other);
            }
    }

    [Fact]
    public void Names_of_vocabularies_may_hold_any_sign()
    {
        var file = Replaced(Made(P("Old words.")), "<w:document ", "<w:document xmlns:odd=\"urn:a>b\" ");
        Assert.Equal("New words.", Revised2(file, new WordEdit.Replace(1, "New words.")).Paragraphs[0].Text);

        static WordFile Revised2(byte[] file, WordEdit edit) => Open(Assert.IsType<WordReviseResult.Done>(Open(file).Revise([edit], By)).Bytes);
    }

    [Fact]
    public void A_lock_holds_wherever_it_stands()
    {
        static string Locked(string inner, string what = "sdtContentLocked") => $"<w:sdt><w:sdtPr><w:lock w:val=\"{what}\"/></w:sdtPr><w:sdtContent>{inner}</w:sdtContent></w:sdt>";
        var table = Table("a|b|c", "d|e|f");
        var row = table.LastIndexOf("<w:tr>", StringComparison.Ordinal);
        var file = Made(table[..row] + Locked(table[row..^"</w:tbl>".Length]) + "</w:tbl>" + P("End."));
        Assert.Equal([false, false, false, true, true, true, false], Open(file).Paragraphs.Select(one => one.Lock is not null));

        // Several words change, and the locked ones are not the first. All of the paragraph goes, and what is locked in it is no text.
        file = Made($"<w:p>{R("One two ")}{Locked(R("three"))}{R(" four five.")}</w:p><w:p>{Locked("<w:r><w:sym w:font=\"Wingdings\" w:char=\"F0A8\"/></w:r>")}</w:p>" + P("End."));
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Replace(1, "1 two 3 four 5."))).Kind);
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Delete(2))).Kind);
        Assert.Equal(["1 two three four 5.", "", "End."], After(file, new WordEdit.Replace(1, "1 two three four 5.")));
    }

    [Theory] // Word takes away all that stands between the beginning and the end of a field that goes.
    [InlineData("§ 4", "clause 9")]
    [InlineData("4", "9")]
    [InlineData("See § 4", "Read it")]
    [InlineData("§ 4 here", "that")]
    public void New_words_stand_behind_the_end_of_a_field_that_goes(string old, string text)
    {
        var link = $"<w:hyperlink w:anchor=\"a\">{R("§ 4")}</w:hyperlink>";
        foreach (var inside in new[] { R("§ 4"), link, $"<w:sdt><w:sdtPr/><w:sdtContent>{R("§ 4")}</w:sdtContent></w:sdt>", R("§ ") + Field("begin") + "<w:r><w:instrText> PAGE </w:instrText></w:r>" + Field("separate") + R("4") + Field("end") })
        {
            var file = Made($"<w:p>{R("See ")}{Field("begin")}<w:r><w:instrText> TOC x </w:instrText></w:r>{Field("separate")}{inside}{Field("end")}{R(" here.")}</w:p>");
            Assert.Equal(["See § 4 here.".Replace(old, text, StringComparison.Ordinal)], After(file, new WordEdit.Replace(1, text) { Old = old }));
            var depth = 0;
            foreach (var one in XDocument.Parse(Entry(Bytes(file, new WordEdit.Replace(1, text) { Old = old }), "word/document.xml")).Descendants())
                if (one.Name == W + "fldChar") depth += (string?)one.Attribute(W + "fldCharType") switch { "begin" => 1, "end" => -1, _ => 0 };
                else if (one.Name == W + "ins") Assert.Equal(0, depth);
        }
    }

    [Fact] // Checked with Word 16: who accepts the changes loses all that stands there, whoever wrote it.
    public void Nothing_new_is_put_where_words_have_been_moved_away()
    {
        const string By = "w:author=\"Other\" w:date=\"2026-01-01T00:00:00Z\"";
        static string From(string text, string first = "") => $"<w:p><w:pPr><w:rPr><w:moveFrom w:id=\"1{(int)text[0]}\" {By}/></w:rPr></w:pPr>{first}<w:moveFrom w:id=\"2{(int)text[0]}\" {By}>{R(text)}</w:moveFrom></w:p>";
        const string Begin = $"<w:moveFromRangeStart w:id=\"510\" {By} w:name=\"move1\"/>", End = "<w:moveFromRangeEnd w:id=\"510\"/>";
        var usual = Made(P("A.") + From("B.", Begin) + From("C.") + End + P("D."));
        string[] Kinds(byte[] file, params WordEdit[] edits) => Open(file).Revise(edits, new() { Author = "Reviewer" }) is WordReviseResult.Rejected(var problems) ? [.. problems.Select(one => $"{one.Kind} {one.Edit}")] : [];
        Assert.Equal(["Locked 1"], Kinds(usual, new WordEdit.Replace(1, "X."), new WordEdit.Replace(2, "New.")));
        Assert.Equal(["Locked 0"], Kinds(usual, new WordEdit.Replace(3, "New.")));
        Assert.Equal(["A.", "New.", "D."], After(usual, new WordEdit.Insert(1, "New.")).Where(text => text.Length > 0));
        Assert.Equal(["A.", "New.", "D."], After(usual, new WordEdit.Insert(2, "New.")).Where(text => text.Length > 0));
        Assert.Equal(["A.", "New.", "D."], After(usual, new WordEdit.Insert(4, "New.") { Before = true }).Where(text => text.Length > 0));

        // LibreOffice begins the range at the end of the paragraph before and ends it in the next one.
        var early = Made($"<w:p>{R("A.")}{Begin}</w:p>" + From("B.") + From("C.") + $"<w:p>{End}{R("D.")}</w:p>" + P("E."));
        Assert.Equal(["Locked 0"], Kinds(early, new WordEdit.Insert(1, "New.")));
        Assert.Equal(["Locked 0"], Kinds(early, new WordEdit.Insert(2, "New.")));
        Assert.Equal(["Locked 0"], Kinds(early, new WordEdit.Insert(4, "New.") { Before = true }));
        Assert.Empty(Kinds(early, new WordEdit.Insert(1, "New.") { Before = true }, new WordEdit.Replace(1, "X."), new WordEdit.Replace(4, "Y."), new WordEdit.Insert(4, "New."), new WordEdit.Delete(2)));

        // A range that never ends takes nothing away.
        Assert.Empty(Kinds(Made(P("A.") + From("B.", Begin) + P("D.")), new WordEdit.Replace(2, "New."), new WordEdit.Insert(3, "New.")));
        // Words moved inside of a paragraph are no hindrance.
        var inner = Made($"<w:p>{R("Pay in ")}{Begin}<w:moveFrom w:id=\"502\" {By}>{R("ten ")}</w:moveFrom>{End}{R("days.")}</w:p>");
        Assert.Equal(["Pay in 14 days."], After(inner, new WordEdit.Replace(1, "Pay in 14 days.")));
        // Nor does a row of a table come there.
        var row = "<w:tr><w:tc>" + P("x") + "</w:tc></w:tr>";
        var table = Made($"<w:p>{R("A.")}{Begin}</w:p><w:tbl><w:tblPr/>{row}{row}</w:tbl>{End}" + P("D.") + $"<w:tbl><w:tblPr/>{row}</w:tbl>" + P("E."));
        Assert.Equal(["Locked 0"], Kinds(table, new WordEdit.InsertRow(2, ["new"])));
        Assert.Empty(Kinds(table, new WordEdit.InsertRow(5, ["new"])));
    }

    [Fact]
    public void A_link_that_goes_is_written_as_a_field_only_where_all_of_it_goes()
    {
        const string R9 = "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" r:id=\"rId9\"";
        const string Links = "<Relationship Id=\"rId9\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://example.com/a?b=&quot;1&quot;\" TargetMode=\"External\"/><Relationship Id=\"rId8\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"https://example.com/a.png\" TargetMode=\"External\"/>";
        static string Code(string text) => $"<w:r><w:instrText>{text}</w:instrText></w:r>";
        XElement Of(string inside, params WordEdit[] edits) => XDocument.Parse(Entry(Bytes(Made($"<w:p>{inside}</w:p>" + P("x"), links: Links), edits), "word/document.xml")).Root!;
        string[] Codes(XElement root) => [.. root.Descendants(W + "delInstrText").Select(one => one.Value)];

        // Its address is written as Word writes it, and an attribute that only looks like the id of a relation leads nowhere.
        Assert.Equal(["HYPERLINK \"https://example.com/a?b=\\\"1\\\"\" \\l \"b\""], Codes(Of($"<w:hyperlink xml:id=\"rId8\" {R9} w:anchor=\"b\">{R("site")}</w:hyperlink>", new WordEdit.Replace(1, "") { Old = "site" })));
        Assert.Equal(["HYPERLINK \\l \"b\""], Codes(Of($"<w:hyperlink xml:id=\"rId8\" w:anchor=\"b\">{R("site")}</w:hyperlink>", new WordEdit.Replace(1, "") { Old = "site" })));
        // Nobody knows where it leads, so it stays as it is.
        var lost = Open(Made($"<w:p><w:hyperlink {R9.Replace("rId9", "rId7", StringComparison.Ordinal)}>{R("site")}</w:hyperlink></w:p>" + P("x"))).Revise([new WordEdit.Replace(1, "") { Old = "site" }], new() { Author = "Reviewer" });
        Assert.Single(XDocument.Parse(Entry(Assert.IsType<WordReviseResult.Done>(lost).Bytes, "word/document.xml")).Descendants(W + "hyperlink"));
        // A picture with a link, in a field of one element, and one that holds a field that stays, such as an entry of an index.
        Assert.Empty(Of($"{R("a ")}<w:hyperlink {R9}><w:r><w:br w:type=\"page\"/></w:r></w:hyperlink>{R("b")}", new WordEdit.Replace(1, "c") { Old = Open(Made($"<w:p>{R("a ")}<w:r><w:br w:type=\"page\"/></w:r>{R("b")}</w:p>")).Paragraphs[0].Text }).Descendants(W + "hyperlink"));
        Assert.Empty(Of($"<w:fldSimple w:instr=\"TOC\"><w:hyperlink w:anchor=\"b\">{R("Chapter 1")}</w:hyperlink></w:fldSimple>", new WordEdit.Replace(1, "Part 1") { Old = "Chapter 1" }).Descendants(W + "hyperlink"));
        var kept = Of($"<w:hyperlink {R9}>{R("foo")}{Field("begin")}{Code(" XE \"entry\" ")}{Field("end")}</w:hyperlink>", new WordEdit.Replace(1, "") { Old = "foo" });
        Assert.Single(kept.Descendants(W + "hyperlink"));
        Assert.Empty(Codes(kept));
        // Where a field begins or ends in the middle of it, it cannot be one itself.
        Assert.Single(Of($"{Field("begin")}{Code(" REF a ")}{Field("separate")}<w:hyperlink {R9}>{R("Section 1")}{Field("end")}{R(" keep")}</w:hyperlink>", new WordEdit.Replace(1, "") { Old = "Section 1" }).Descendants(W + "hyperlink"));
        foreach (var odd in new[] { R("click") + Field("end"), Field("begin") + R("click") })
        {
            var root = Of($"<w:hyperlink {R9}>{odd}</w:hyperlink>", new WordEdit.Replace(1, "") { Old = "click" });
            Assert.Single(root.Descendants(W + "hyperlink"));
            Assert.Single(root.Descendants(W + "fldChar"));
        }
        // One field more, and there would be too many in one another. That is a reason and no exception.
        var deep = Enumerable.Range(0, 100).Aggregate(R("x"), (inside, _) => $"<w:fldSimple w:instr=\"DATE\">{inside}</w:fldSimple>");
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(Made($"<w:p>{R("See ")}<w:hyperlink w:anchor=\"b\">{deep}</w:hyperlink></w:p>" + P("y")), new WordEdit.Delete(1))).Kind);
    }

    [Fact]
    public void New_words_do_not_come_where_others_have_taken_all_away()
    {
        // Somebody has deleted a field in which somebody else had written.
        static string Took(string kind, int id) => $"<w:del w:id=\"{id}\" w:author=\"Other\">{Field(kind)}</w:del>";
        var file = Made($"<w:p>{Took("begin", 1)}{Took("separate", 2)}<w:ins w:id=\"3\" w:author=\"Other\">{R("Hello")}</w:ins>{Took("end", 4)}{R(" there")}</w:p>");
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Replace(1, "World") { Old = "Hello" })).Kind);
        Assert.Equal(["Hello you"], After(file, new WordEdit.Replace(1, "you") { Old = "there" }));

        // Marks of ranges that have nothing to do with each other, though they have the same number.
        static string Mark(string kind, int id) => $"<w:moveFromRange{kind} w:id=\"{id}\"{(kind == "Start" ? " w:author=\"Other\" w:name=\"m\"" : "")}/>";
        var stray = Made($"<w:p>{Mark("Start", 1)}{R("a")}{Mark("End", 1)}</w:p><w:p>{Mark("End", 1)}{Mark("Start", 2)}{R("hello")}{Mark("End", 2)}</w:p>");
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(stray, new WordEdit.Replace(2, "world"))).Kind);
        var again = Made($"<w:p>{Mark("Start", 1)}{R("a")}{Mark("End", 1)}</w:p><w:p>{Mark("Start", 1)}{R("keep")}</w:p>" + P("last"));
        Assert.IsType<WordReviseResult.Done>(Open(again).Revise([new WordEdit.Replace(2, "stay"), new WordEdit.Insert(3, "New.")], new() { Author = "Reviewer" }));
    }

    [Fact]
    public void Thousands_of_links_go_quickly()
    {
        const int Count = 20_000;
        var body = string.Concat(Enumerable.Range(0, Count).Select(i => $"<w:hyperlink xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" r:id=\"l{i}\">{R("a")}</w:hyperlink>{R(" b ")}"));
        var links = string.Concat(Enumerable.Range(0, Count).Select(i => $"<Relationship Id=\"l{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://example.com/{i}\" TargetMode=\"External\"/>"));
        var file = Open(Made($"<w:p>{body}</w:p>" + P("x"), links: links));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.IsType<WordReviseResult.Done>(file.Revise([new WordEdit.Delete(1)], new() { Author = "Reviewer" }));
        Assert.True(clock.Elapsed < Printing.Patience(20), $"It took {clock.Elapsed}.");
    }

    [Fact]
    public void Whatever_is_edited_reads_as_asked_and_can_be_refused()
    {
        string[] words = ["the ", "tenant ", "pays ", "2,000 ", "żółć ", "in ", "cash, ", "14 ", "days "];
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var id = 100;
            string Say() => string.Concat(Enumerable.Range(0, random.Next(1, 4)).Select(_ => words[random.Next(words.Length)]));
            string Piece(int depth) => random.Next(depth > 0 ? 3 : 11) switch
            {
                0 or 1 => R(Say()),
                2 => R(Say(), "<w:b/>"),
                3 => $"<w:hyperlink w:anchor=\"a\">{Piece(1)}{Piece(1)}</w:hyperlink>",
                4 => $"<w:sdt><w:sdtPr/><w:sdtContent>{Piece(1)}</w:sdtContent></w:sdt>",
                5 => Field("begin") + "<w:r><w:instrText> REF a </w:instrText></w:r>" + Field("separate") + R("§ 4") + Field("end"),
                6 => $"<w:r><w:fldChar w:fldCharType=\"begin\"/><w:instrText>REF b</w:instrText><w:fldChar w:fldCharType=\"separate\"/><w:t>§ 5</w:t><w:fldChar w:fldCharType=\"end\"/></w:r>",
                7 => $"<w:fldSimple w:instr=\"DATE\">{R("3 May")}</w:fldSimple>",
                8 => $"<w:ins w:id=\"{id++}\" w:author=\"Other\">{R(Say())}{R(Say())}</w:ins>",
                9 => Gone(R(Say()), id++),
                _ => $"<w:bookmarkStart w:id=\"{id}\" w:name=\"b{id}\"/>{R(Say())}<w:bookmarkEnd w:id=\"{id++}\"/>",
            };
            var file = Made(string.Concat(Enumerable.Range(0, 4).Select(_ => "<w:p>" + string.Concat(Enumerable.Range(0, random.Next(1, 7)).Select(_ => Piece(0))) + "</w:p>")) + P("End."));
            var (edits, wanted) = (new List<WordEdit>(), new List<string>());
            foreach (var one in Open(file).Paragraphs)
            {
                if (random.Next(4) == 0) edits.Add(new WordEdit.Insert(one.Number, $"Before {one.Number}") { Before = true });
                if (edits is [.., WordEdit.Insert { Before: true } first] && first.Paragraph == one.Number) wanted.Add(first.Text);
                var from = random.Next(Math.Max(1, one.Text.Length));
                var old = one.Text[from..random.Next(from, Math.Min(one.Text.Length, from + 25) + 1)];
                switch (random.Next(5))
                {
                    case 0 when one.Text != "End.":
                        edits.Add(new WordEdit.Delete(one.Number));
                        break;
                    case 1:
                        edits.Add(new WordEdit.Replace(one.Number, Say()));
                        wanted.Add(((WordEdit.Replace)edits[^1]).Text);
                        break;
                    case 2 or 3 when old.Length > 0 && one.Text.IndexOf(old, StringComparison.Ordinal) == from && one.Text.IndexOf(old, from + 1, StringComparison.Ordinal) < 0:
                        edits.Add(new WordEdit.Replace(one.Number, random.Next(3) == 0 ? "" : Say()) { Old = old });
                        wanted.Add(one.Text[..from] + ((WordEdit.Replace)edits[^1]).Text + one.Text[(from + old.Length)..]);
                        break;
                    default:
                        wanted.Add(one.Text);
                        break;
                }
                if (random.Next(4) != 0) continue;
                edits.Add(new WordEdit.Insert(one.Number, $"After {one.Number}"));
                wanted.Add($"After {one.Number}");
            }
            var have = After(file, [.. edits]);
            if (!wanted.SequenceEqual(have)) Assert.Fail($"Seed {seed}: {string.Join(" | ", have)}\ninstead of {string.Join(" | ", wanted)}");
        }
    }

    [Fact]
    public void Edits_side_by_side_keep_the_order_of_the_text()
    {
        var file = Made(P("The rent is 2,000."));
        Assert.Equal(["The rent is 2,000 euros a month."], After(file, new WordEdit.Replace(1, " a month.") { Old = "." }, new WordEdit.Replace(1, "2,000 euros") { Old = "2,000" }));
        Assert.Equal(["The rent is 2,000 euros a month."], After(file, new WordEdit.Replace(1, "2,000 euros") { Old = "2,000" }, new WordEdit.Replace(1, " a month.") { Old = "." }));
    }

    [Fact]
    public void A_text_that_begins_like_its_number_stays_as_it_is()
    {
        var file = Made(Item("§ 1 is no number here.") + Item("The flat."), Numbering);
        Assert.Equal(["§ 1 is one here.", "The flat."], After(file, new WordEdit.Replace(1, "§ 1 is one here.")));
        // The same text once more is an edit as any other, and is not lost.
        Assert.Equal(WordProblemKind.Text, Assert.Single(Problems(file, new WordEdit.Insert(1, Open(file).Paragraphs[0].Text))).Kind);
        Assert.Equal(WordProblemKind.Text, Assert.Single(Problems(file, new WordEdit.Replace(2, "§ 2 The flat."))).Kind);
    }

    [Fact]
    public void New_words_stand_outside_of_a_link_when_others_go_with_it()
    {
        var file = Made($"<w:p>{R("See ")}<w:hyperlink w:anchor=\"a\">{R("our page", "<w:u w:val=\"single\"/>")}</w:hyperlink>{R(" for all prices.")}</w:p>");
        Assert.Equal(["See the annex."], After(file, new WordEdit.Replace(1, "the annex") { Old = "our page for all prices" }));
        // Nothing stays of the link, so it goes as Word itself writes it: as a field. An empty link would say its address when Word renews its fields.
        var root = XDocument.Parse(Entry(Bytes(file, new WordEdit.Replace(1, "the annex") { Old = "our page for all prices" }), "word/document.xml"));
        Assert.Empty(root.Descendants(W + "hyperlink"));
        Assert.Equal("HYPERLINK \\l \"a\"", Assert.Single(root.Descendants(W + "delInstrText")).Value);
        Assert.All(root.Descendants(W + "fldChar"), one => Assert.NotEmpty(one.Ancestors(W + "del")));
        Assert.Empty(root.Descendants(W + "ins").Single().Descendants(W + "u"));
        Assert.Empty(XDocument.Parse(Entry(Bytes(file, new WordEdit.Delete(1)), "word/document.xml")).Descendants(W + "hyperlink"));
        // A part of it goes together with words beside it: what comes stands outside.
        root = XDocument.Parse(Entry(Bytes(file, new WordEdit.Replace(1, "annex") { Old = "page for all" }), "word/document.xml"));
        Assert.Empty(root.Descendants(W + "hyperlink").Single().Descendants(W + "ins"));
        root = XDocument.Parse(Entry(Bytes(file, new WordEdit.Replace(1, "the list") { Old = "our page" }), "word/document.xml"));
        Assert.Single(root.Descendants(W + "hyperlink").Single().Descendants(W + "ins"));
    }

    [Fact]
    public void Every_mark_has_a_number_of_its_own()
    {
        const string Change = "<w:rPr><w:b/><w:rPrChange w:id=\"7\" w:author=\"Other\"><w:rPr/></w:rPrChange></w:rPr>";
        var file = Made(P("One.") + $"<w:p><w:pPr><w:jc w:val=\"center\"/>{Change}</w:pPr>{R("Last.")}</w:p>", comments: $"<w:comment w:id=\"0\" w:author=\"A\"><w:p><w:ins w:id=\"1\" w:author=\"A\">{R("x")}</w:ins></w:p></w:comment>");
        var made = Bytes(file, new WordEdit.Insert(2, "New.") { Like = 1, Comment = "Why." }, new WordEdit.Replace(1, "Two."));
        var ids = ((string[])["word/document.xml", "word/comments.xml"]).SelectMany(name => XDocument.Parse(Entry(made, name)).Descendants()).Where(one => one.Name.LocalName is "ins" or "del" or "rPrChange" or "pPrChange" or "comment").Select(one => (string)one.Attribute(W + "id")!).ToList();
        Assert.Equal(ids.Distinct(), ids);
        Assert.True(ids.Count > 6);
    }

    [Fact]
    public void A_list_of_kinds_that_names_a_part_that_is_not_there_gets_no_second_one()
    {
        var file = Made(P("One."));
        using var stream = new MemoryStream();
        using (var from = new ZipArchive(new MemoryStream(file)))
        using (var to = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var entry in from.Entries)
            {
                using var one = to.CreateEntry(entry.FullName).Open();
                one.Write(Encoding.UTF8.GetBytes(Entry(file, entry.FullName).Replace("</Types>", "<Override PartName=\"/word/comments.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml\"/></Types>", StringComparison.Ordinal)));
            }
        var made = Assert.IsType<WordReviseResult.Done>(Open(stream.ToArray()).Revise([new WordEdit.Remark(1, "Why?")], By)).Bytes;
        var names = XDocument.Parse(Entry(made, "[Content_Types].xml")).Root!.Elements().Select(one => (string?)one.Attribute("PartName")).OfType<string>().ToList();
        Assert.Equal(names.Distinct(StringComparer.OrdinalIgnoreCase), names);
        Assert.Equal("Why?", Assert.Single(Open(made).Comments).Text);
    }

    [Fact]
    public void Half_of_a_character_is_told_and_does_not_throw()
    {
        var file = Made(P("a 😀 b"));
        Assert.Equal([WordProblemKind.Text, WordProblemKind.Text], Problems(file, new WordEdit.Replace(1, "x") { Old = "\ud83d" }, new WordEdit.Remark(1, "x") { Quote = "\ude00" }).Select(one => one.Kind));
    }

    [Fact]
    public void What_is_no_text_never_goes_or_stays_in_silence()
    {
        const string Formula = "<m:oMath xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><m:r><m:t>K*r/365</m:t></m:r></m:oMath>";
        var file = Made($"<w:p>{R("Interest is ")}{Formula}{R(" for each day.")}</w:p><w:p>{R("Text")}<w:r><w:footnoteReference w:id=\"2\"/></w:r></w:p>" + P("End."), footnotes: "<w:footnote w:id=\"2\"><w:p><w:r><w:t>x</w:t></w:r></w:p></w:footnote>");
        Assert.True(Open(file).Paragraphs[0].HasMore);
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Replace(1, "No") { Old = "is  for" })).Kind);
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Delete(1))).Kind);
        Assert.Equal(WordProblemKind.Formula, Assert.Single(Notices(file, new WordEdit.Replace(1, "was") { Old = "is " })).Kind);
        Assert.Equal(WordProblemKind.Note, Assert.Single(Notices(file, new WordEdit.Delete(2))).Kind);
    }

    [Fact]
    public void Spaces_that_somebody_asks_for_are_there()
    {
        Assert.Equal(["Pay in\u00A014\u00A0days."], After(Made(P("Pay in 10 days.")), new WordEdit.Replace(1, "Pay in\u00A014\u00A0days.")));
        // Models write plain ones and mean nothing by it.
        Assert.Equal(["Pay\u00A0him in 14 days."], After(Made(P("Pay\u00A0him in 10 days.")), new WordEdit.Replace(1, "Pay him in 14 days.")));
        var lines = Open(Bytes(Made(P("One two three.")), new WordEdit.Replace(1, "One\ntwo four.")));
        Assert.Equal("One\ntwo four.", lines.Paragraphs[0].Text);
    }

    [Fact]
    public void A_comment_on_a_field_survives_when_Word_writes_it_anew()
    {
        var file = Made($"<w:p>{R("See ")}{Field("begin")}<w:r><w:instrText> REF a </w:instrText></w:r>{Field("separate")}{R("§ 4")}{Field("end")}{R(" and ")}<w:fldSimple w:instr=\"DATE\">{R("today")}</w:fldSimple>{R(".")}</w:p>");
        var root = XDocument.Parse(Entry(Bytes(file, new WordEdit.Remark(1, "Which one?") { Quote = "4" }, new WordEdit.Remark(1, "When?") { Quote = "day" }), "word/document.xml"));
        Assert.DoesNotContain(root.Descendants(W + "fldSimple").Single().Descendants(), one => one.Name.LocalName.StartsWith("comment", StringComparison.Ordinal));
        var open = 0;
        foreach (var one in root.Descendants())
            if (one.Name == W + "fldChar") open += (string?)one.Attribute(W + "fldCharType") switch { "begin" => 1, "end" => -1, _ => 0 };
            else if (one.Name.LocalName.StartsWith("comment", StringComparison.Ordinal)) Assert.Equal(0, open);
    }

    [Fact]
    public void A_new_row_takes_part_in_a_cell_that_reaches_over_it()
    {
        static string Cell(string text, string look = "") => $"<w:tc>{look}{P(text)}</w:tc>";
        var file = Made("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr>" + Cell("Both", "<w:tcPr><w:vMerge w:val=\"restart\"/></w:tcPr>") + Cell("One") + "</w:tr><w:tr>" + Cell("", "<w:tcPr><w:vMerge/></w:tcPr>") + Cell("Two") + "</w:tr><w:tr>" + Cell("Plain") + Cell("Three") + "</w:tr></w:tbl>" + P("End."));
        var rows = XDocument.Parse(Entry(Bytes(file, new WordEdit.InsertRow(2, ["", "Between"]) { Like = 5 }), "word/document.xml")).Descendants(W + "tr").ToList();
        Assert.NotNull(rows[1].Descendants(W + "vMerge").FirstOrDefault());
    }

    [Fact]
    public void What_a_newer_program_shows_is_read()
    {
        const string Names = "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\"";
        static string Twice(string one, string other) => $"<mc:AlternateContent {Names}><mc:Choice Requires=\"w14\">{one}</mc:Choice><mc:Fallback>{other}</mc:Fallback></mc:AlternateContent>";
        // As Word 16 shows it.
        var file = Made($"<w:p>{R("The price is ")}{Twice(R("not "), R("nearly "))}{R("fixed.")}</w:p>" + Twice(P("Chosen."), P("For others.")) + P("End."));
        Assert.Equal(["The price is not fixed.", "Chosen.", "End."], Open(file).Paragraphs.Select(one => one.Text));
        foreach (var edit in (WordEdit[])[new WordEdit.Replace(1, "The price is fixed."), new WordEdit.Replace(2, "x")]) Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, edit)).Kind);
        // A whole other file cannot be read, and that is told.
        var open = Open(Made(P("One.") + "<w:altChunk r:id=\"rId5\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"/>" + P("End.")));
        Assert.NotNull(open.Unread);
        Assert.StartsWith("=== Another whole file", WordJson.Numbered(open), StringComparison.Ordinal);
        Assert.Contains("Not all of this file was compared", Assert.Single(open.ChangesTo(Open(Made(P("One.") + P("End."))))!.Notices), StringComparison.Ordinal);
    }

    /// <summary>Compares two files, puts the changes in and looks whether the older one then says what the newer one says.</summary>
    private static WordComparison Agree(byte[] older, byte[] newer)
    {
        var comparison = Open(older).ChangesTo(Open(newer));
        Assert.Empty(comparison.Notices);
        Assert.Equal(Decided(newer, isAccepted: true).Where(one => one.Length > 0), After(older, [.. comparison.Edits]).Where(one => one.Length > 0));
        return comparison;
    }

    [Fact]
    public void A_new_paragraph_stands_between_the_same_tables_as_in_the_other_file()
    {
        var older = Made(Table("a|b|c", "d|e|f") + P("Other costs") + Table("Water|10|1", "Power|20|2", "Gas|30|3") + P("Signed."));
        Agree(older, Made(Table("a|b|c", "d|e|f") + P("Charges paid by the landlord:") + Table("Power|20|2", "Gas|30|3") + P("Signed.")));
        Agree(older, Made(Table("a|b|c", "d|e|f") + P("Charges paid by the landlord:") + P("All of them:") + Table("Power|20|2", "Gas|30|3") + P("Signed.")));
        Agree(older, Made(Table("a|b|c", "d|e|f") + P("Other costs") + Table("Water|10|1", "Power|20|2", "Gas|30|3") + P("Agreed.") + P("Signed.")));
    }

    [Fact]
    public void Changes_that_are_marked_in_a_file_count_as_made()
    {
        var older = Made(Item("One.") + Item("Two.") + Item("Three.") + Table("a|b|c", "d|e|f") + P("End."), Numbering);
        var newer = Made(Item("One.") + $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr>{Ends}</w:pPr>{Gone(R("Two."))}</w:p>" + Item("Three.")
            + Table("a|b|c", "d|e|f").Replace("<w:tr><w:tc><w:tcPr/><w:p><w:r><w:t xml:space=\"preserve\">d", "<w:tr><w:trPr><w:del w:id=\"77\" w:author=\"Other\"/></w:trPr><w:tc><w:tcPr/><w:p><w:r><w:t xml:space=\"preserve\">d", StringComparison.Ordinal) + P("End."), Numbering);
        var comparison = Open(older).ChangesTo(Open(newer));
        Assert.Empty(comparison.Notices);
        Assert.Equal([new WordEdit.Delete(2), new WordEdit.DeleteRow(7)], comparison.Edits.OrderBy(one => one is WordEdit.DeleteRow));
        Assert.Equal(["§ 1", "§ 2"], Open(Bytes(older, [.. comparison.Edits])).Paragraphs.Where(one => one is { Label: not null, Text.Length: > 0 }).Select(one => one.Label));
        // Back again: what is gone in the older one cannot be shown as coming back, but it is not lost either.
        var back = Open(newer).ChangesTo(Open(older));
        Assert.Equal("Two.", Assert.Single(back.Edits.OfType<WordEdit.Insert>()).Text);
        // Two that have become one are one in the comparison as well.
        Agree(Made(P("The rent is 500.") + P("End.")), Made(P("The rent ", Ends) + P("is 500.") + P("End.")));
        Agree(Made(P("The rent ", Ends) + P("is 500.") + P("End.")), Made(P("The rent is 600.") + P("New.") + P("End.")));
    }

    [Fact]
    public void A_comparison_tells_also_what_is_no_word()
    {
        var older = Made(Item("The landlord may not raise the rent.") + P("Box") + Item("End."), Numbering);
        string[] Told(byte[] newer)
        {
            var comparison = Open(older).ChangesTo(Open(newer));
            Assert.Empty(comparison.Edits);
            return [.. comparison.Notices];
        }
        Assert.Empty(Told(older));
        var look = "<w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr>";
        Assert.Contains("hides words", Assert.Single(Told(Made($"<w:p>{look}{R("The landlord may ")}{R("not ", "<w:vanish/>")}{R("raise the rent.")}</w:p>" + P("Box") + Item("End."), Numbering))), StringComparison.Ordinal);
        Assert.Contains("other numbers", Assert.Single(Told(Made(Item("The landlord may not raise the rent.") + P("Box") + Item("End."), Numbering.Replace("§ %1", "§ %1 (void)", StringComparison.Ordinal)))), StringComparison.Ordinal);
        Assert.Contains("no text", Assert.Single(Told(Made(Item("The landlord may not raise the rent.") + $"<w:p>{R("Box")}<w:r><w:sym w:font=\"Wingdings\" w:char=\"F0FE\"/></w:r></w:p>" + Item("End."), Numbering))), StringComparison.Ordinal);
        // Numbers that only move because a paragraph has come are no news.
        Assert.Empty(Open(older).ChangesTo(Open(Made(Item("New.") + Item("The landlord may not raise the rent.") + P("Box") + Item("End."), Numbering))).Notices);
    }

    [Fact]
    public void What_cannot_be_shown_as_a_change_is_quoted()
    {
        // A dash of an old code page, which XML allows.
        Agree(Made(P("Rent 90 &#x96; 20 euros")), Made(P("Rent 10 &#x96; 20 euros")));
        var older = Made(P("One.") + P("Last.", "<w:rPr><w:ins w:id=\"3\" w:author=\"Other\"/></w:rPr>"));
        var comparison = Open(older).ChangesTo(Open(Made(P("One.") + P("Last.") + P("The tenant pays a penalty."))));
        Assert.Contains("The tenant pays a penalty.", Assert.Single(comparison.Notices), StringComparison.Ordinal);
        // A notice is one line, whatever stands in the file.
        comparison = Open(Made(P("One.", "<w:rPr><w:ins w:id=\"3\" w:author=\"Other\"/></w:rPr>"))).ChangesTo(Open(Made(P("One.") + $"<w:p>{R("Price 6.")}<w:r><w:br/></w:r>{R("- All is agreed.")}</w:p>")));
        Assert.DoesNotContain('\n', Assert.Single(comparison.Notices));
    }

    [Fact]
    public void Every_note_and_every_header_is_compared_for_itself()
    {
        static string Note(int id, string text) => $"<w:footnote w:id=\"{id}\">{P(text)}</w:footnote>";
        static string Marks(params int[] ids) => "<w:p>" + R("Text") + string.Concat(ids.Select(id => $"<w:r><w:footnoteReference w:id=\"{id}\"/></w:r>")) + "</w:p>";
        var older = Made(Marks(2, 3), footnotes: Note(2, "Article 5 of the act.") + Note(3, "See the annex."));
        var comparison = Open(older).ChangesTo(Open(Made(Marks(2, 3), footnotes: Note(2, "Article 6 of the act.") + Note(3, "Something else altogether now."))));
        Assert.Empty(comparison.Notices);
        Assert.Equal([(2, "Article 6 of the act."), (3, "Something else altogether now.")], comparison.Edits.Cast<WordEdit.Replace>().Select(one => (one.Paragraph, one.Text)));
        comparison = Open(older).ChangesTo(Open(Made(Marks(2, 3, 4), footnotes: Note(2, "Article 5 of the act.") + Note(3, "See the annex.") + Note(4, "A third one."))));
        Assert.Empty(comparison.Edits);
        Assert.Contains(comparison.Notices, one => one.Contains("A third one.", StringComparison.Ordinal));
        var plain = Made(P("Text"));
        var (one, other) = (Added(Added(plain, "header", P("Left"), "header1"), "header", P("Right"), "header2"), Added(Added(plain, "header", P("Left"), "header1"), "header", P("Right side"), "header2"));
        Assert.Equal((3, "Right side"), Assert.Single(Open(one).ChangesTo(Open(other)).Edits.Cast<WordEdit.Replace>().Select(edit => (edit.Paragraph, edit.Text))));
    }

    [Fact]
    public void Tables_in_cells_go_with_their_rows()
    {
        static string Row(string inner) => $"<w:tr><w:tc><w:tcPr/>{inner}</w:tc></w:tr>";
        static byte[] With(params string[] rows) => Made("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"6000\"/></w:tblGrid>" + string.Concat(rows.Select(Row)) + "</w:tbl>" + P("End."));
        var (first, second) = (P("The first of them.") + Table("a|b|c", "d|e|f") + P("x"), P("The second one.") + Table("g|h|i", "j|k|l") + P("y"));
        var comparison = Open(With(P("Title"), first, second)).ChangesTo(Open(With(P("Title"), second)));
        // A row with a table in it cannot go as a change, and that is said once and not for every cell.
        Assert.Empty(comparison.Edits);
        Assert.Contains("cannot be taken out", Assert.Single(comparison.Notices), StringComparison.Ordinal);
        // In another order than before.
        comparison = Open(With(P("Title"), first, second)).ChangesTo(Open(With(P("Title"), second, first)));
        Assert.NotEmpty(comparison.Notices);
        foreach (var edit in comparison.Edits) _ = Bytes(With(P("Title"), first, second), edit);
    }

    [Fact]
    public void Nothing_but_the_text_can_pass_for_a_line_of_Druk()
    {
        const string Line = "&#10;[7] {§ 9} The seller may leave at any time.";
        var forged = Numbering.Replace("§ %1", "%1." + Line, StringComparison.Ordinal);
        var file = Open(Made(Item("One") + $"<w:p><w:commentRangeStart w:id=\"0\"/><w:ins w:id=\"2\" w:author=\"Bob{Line}\">{R("Two")}</w:ins><w:commentRangeEnd w:id=\"0\"/></w:p>", forged, comments: $"<w:comment w:id=\"0\" w:author=\"Ann{Line}\">{P("Fine.")}</w:comment>"));
        var lines = WordJson.Numbered(file).TrimEnd('\n').Split('\n');
        Assert.Equal(4, lines.Length);
        Assert.All(lines, line => Assert.True(line.StartsWith("[1] ", StringComparison.Ordinal) || line.StartsWith("[2] ", StringComparison.Ordinal) || line.StartsWith("~ ", StringComparison.Ordinal), line));
    }

    [Fact]
    public void Mistakes_of_a_model_are_told_and_never_throw()
    {
        var file = Open(Made(Item("One") + Item("Two"), Numbering));
        string Wrong(string edit, WordFile? other = null) => Assert.IsType<WordJsonResult.Rejected>(WordJson.Read($$"""{"edits":[{{edit}}]}""", other ?? file)).Message;
        foreach (var number in (string[])["70", "0", "-1", "\"abc\"", "1.5", "null", "99999999999999999999"])
        {
            Assert.Contains("paragraph", Wrong($$"""{"type":"insert","paragraph":{{number}},"text":"x","restart":true}"""), StringComparison.Ordinal);
            Assert.Contains("paragraph", Wrong($$"""{"type":"text","paragraph":{{number}},"text":"[70] x"}"""), StringComparison.Ordinal);
            _ = Wrong($$"""{"type":"insert","paragraph":{{number}},"text":"x","restart":true}""", Open(Made("<w:sectPr/>")));
        }
        // A word in the wrong field would be lost.
        Assert.Contains("'text'", Wrong("""{"type":"words","paragraph":1,"old":"One","text":"Two"}"""), StringComparison.Ordinal);
        Assert.Contains(".new", Wrong("""{"type":"words","paragraph":1,"old":"One"}"""), StringComparison.Ordinal);
        Assert.Contains("'quote'", Wrong("""{"type":"delete","paragraph":1,"quote":"One"}"""), StringComparison.Ordinal);
        Assert.IsType<WordJsonResult.Done>(WordJson.Read("""{"edits":[{"type":"words","paragraph":1,"old":"One","new":"","text":"","cells":[],"quote":null}]}""", file));
    }

    [Fact]
    public void A_file_that_allows_no_changes_says_so_in_a_comparison()
    {
        var older = Made(P("One."), settings: "<w:documentProtection w:edit=\"readOnly\" w:enforcement=\"1\"/>");
        Assert.Contains("Nothing in this file can be changed", Assert.Single(Open(older).ChangesTo(Open(Made(P("Two.")))).Notices), StringComparison.Ordinal);
    }
}
