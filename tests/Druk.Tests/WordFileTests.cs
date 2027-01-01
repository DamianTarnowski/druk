using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Druk.Fonts;

namespace Druk.Tests;

/// <summary>Word files that somebody else has made: what is read from them, and changes that Word shows as such.</summary>
public partial class WordFileTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly WordReviseOptions By = new() { Author = "Reviewer", Time = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero) };

    private const string Numbering = """
        <w:abstractNum w:abstractNumId="0"><w:multiLevelType w:val="multilevel"/>
          <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="§ %1"/><w:lvlJc w:val="left"/></w:lvl>
          <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1.%2."/><w:lvlJc w:val="left"/></w:lvl>
          <w:lvl w:ilvl="2"><w:start w:val="1"/><w:numFmt w:val="lowerLetter"/><w:lvlText w:val="%3)"/><w:lvlJc w:val="left"/></w:lvl>
        </w:abstractNum>
        <w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num>
        """;

    /// <summary>A Word file with this text and, if they are given, these other parts.</summary>
    private static byte[] Made(string body, string? numbering = null, string? settings = null, string? comments = null, string? footnotes = null, string? extra = null, string links = "", string? styles = null)
    {
        (string Name, string? Inner)[] parts = [.. new (string Name, string? Inner)[] { ("numbering", numbering), ("settings", settings), ("comments", comments), ("footnotes", footnotes), ("styles", styles) }.Where(part => part.Inner is not null)];
        const string Kind = "application/vnd.openxmlformats-officedocument.wordprocessingml", Relation = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Package = "http://schemas.openxmlformats.org/package/2006";
        var files = new List<(string Name, string Text)>
        {
            ("[Content_Types].xml", $"""<Types xmlns="{Package}/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="{Kind}.document.main+xml"/>{string.Concat(parts.Select(part => $"""<Override PartName="/word/{part.Name}.xml" ContentType="{Kind}.{part.Name}+xml"/>"""))}</Types>"""),
            ("_rels/.rels", $"""<Relationships xmlns="{Package}/relationships"><Relationship Id="rId1" Type="{Relation}/officeDocument" Target="word/document.xml"/></Relationships>"""),
            ("word/_rels/document.xml.rels", $"""<Relationships xmlns="{Package}/relationships">{string.Concat(parts.Select((part, i) => $"""<Relationship Id="rId{i + 1}" Type="{Relation}/{part.Name}" Target="{part.Name}.xml"/>"""))}{links}</Relationships>"""),
            ("word/document.xml", $"""<w:document xmlns:w="{W}"><w:body>{body}</w:body></w:document>"""),
        };
        files.AddRange(parts.Select(part => ($"word/{part.Name}.xml", $"""<w:{part.Name} xmlns:w="{W}">{part.Inner}</w:{part.Name}>""")));
        if (extra is not null) files.Add((extra, "<kept/>"));
        using var made = new MemoryStream();
        using (var zip = new ZipArchive(made, ZipArchiveMode.Create, true))
            foreach (var (name, text) in files)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + text));
            }
        return made.ToArray();
    }

    private static string P(string text, string look = "") => $"<w:p>{(look.Length > 0 ? $"<w:pPr>{look}</w:pPr>" : "")}<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r></w:p>";

    private static string Item(string text, int level = 0) => P(text, $"<w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"1\"/></w:numPr>");

    private static WordFile Open(byte[] file) => WordFile.Open(file) is WordOpenResult.Opened(var opened) ? opened : throw new Xunit.Sdk.XunitException($"Refused: {WordFile.Open(file)}");

    /// <summary>The file with the edits in it. What comes out is a file that Microsoft's own library finds right.</summary>
    private static WordFile Revised(byte[] file, params WordEdit[] edits) => Open(Bytes(file, edits));

    private static byte[] Bytes(byte[] file, params WordEdit[] edits)
    {
        var done = Open(file).Revise(edits, By) as WordReviseResult.Done ?? throw new Xunit.Sdk.XunitException(string.Join('\n', Problems(file, edits).Select(one => one.ToString())));
        DocxTests.Validate(done.Bytes, "");
        return done.Bytes;
    }

    private static IReadOnlyList<WordProblem> Problems(byte[] file, params WordEdit[] edits) => Assert.IsType<WordReviseResult.Rejected>(Open(file).Revise(edits, By)).Problems;

    private static string Entry(byte[] file, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    /// <summary>The words of a file after everything that is marked as changed has been accepted or refused, read without Druk.</summary>
    private static string[] Decided(byte[] file, bool isAccepted)
    {
        var root = XDocument.Parse(Entry(file, "word/document.xml"), LoadOptions.PreserveWhitespace).Root!;
        string[] gone = isAccepted ? ["del", "moveFrom"] : ["ins", "moveTo"];
        root.Descendants(W + "tr").Where(row => row.Element(W + "trPr")?.Element(W + gone[0]) is not null).ToList().ForEach(row => row.Remove());
        var said = new List<string>();
        var line = new StringBuilder();
        foreach (var paragraph in root.Descendants(W + "p"))
        {
            foreach (var one in paragraph.Descendants().Where(one => one.Name == W + "t" || one.Name == W + "delText"))
                if (!one.Ancestors().Any(up => gone.Any(name => up.Name == W + name))) line.Append(one.Value);
            // The end of a paragraph that goes lets the next one follow on the same line.
            if (paragraph.Element(W + "pPr")?.Element(W + "rPr")?.Elements().Any(mark => gone.Any(name => mark.Name == W + name)) == true) continue;
            said.Add(line.ToString());
            line.Clear();
        }
        return [.. said];
    }

    private static readonly string Contract = P("Contract of lease") + Item("The flat") + Item("The landlord lets the flat to the tenant.", 1) + Item("The flat has two rooms.", 1) + Item("The rent") + Item("The rent is 2,000 a month.", 1)
        + "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/>" + P("Rent") + "</w:tc><w:tc><w:tcPr/>" + P("2,000") + "</w:tc></w:tr></w:tbl>" + P("Signed in two copies.") + "<w:sectPr/>";

    [Fact]
    public void A_file_of_others_says_its_paragraphs_with_the_numbers_that_Word_writes()
    {
        var file = Open(Made(Contract, Numbering));
        Assert.Equal([null, "§ 1", "1.1.", "1.2.", "§ 2", "2.1.", null, null, null], file.Paragraphs.Select(one => one.Label));
        Assert.Equal("The rent is 2,000 a month.", file.Paragraphs[5].Text);
        Assert.Equal(new WordCell(1, 1, 2), file.Paragraphs[7].Cell);
        Assert.Equal(Enumerable.Range(1, 9), file.Paragraphs.Select(one => one.Number));
        Assert.Empty(file.Changes);
        Assert.Empty(file.Comments);
        Assert.Null(file.Lock);
    }

    [Fact]
    public void Every_kind_of_edit_is_a_change_that_can_be_accepted_or_refused()
    {
        var before = Made(Contract, Numbering);
        var after = Bytes(before,
            new WordEdit.Replace(6, "2,400") { Old = "2,000", Comment = "Prices have gone up." },
            new WordEdit.Delete(4),
            new WordEdit.Insert(6, "It is paid by the tenth."),
            new WordEdit.Insert(6, "Later there is interest."),
            new WordEdit.Insert(9, "The parties have read this.") { Before = true },
            new WordEdit.Replace(9, "Signed in three copies."),
            new WordEdit.Remark(3, "Which flat?") { Quote = "the flat" });

        string[] old = ["Contract of lease", "The flat", "The landlord lets the flat to the tenant.", "The flat has two rooms.", "The rent", "The rent is 2,000 a month.", "Rent", "2,000", "Signed in two copies."];
        Assert.Equal(old, Decided(after, isAccepted: false));
        Assert.Equal(["Contract of lease", "The flat", "The landlord lets the flat to the tenant.", "The rent", "The rent is 2,400 a month.", "It is paid by the tenth.", "Later there is interest.", "Rent", "2,000", "The parties have read this.", "Signed in three copies."], Decided(after, isAccepted: true));

        var file = Open(after);
        Assert.All(file.Changes, change => Assert.Equal(("Reviewer", new DateTime(2026, 12, 31, 12, 0, 0)), (change.Author, change.Time!.Value)));
        Assert.Equal([("the flat", "Which flat?"), ("2,400", "Prices have gone up.")], file.Comments.Select(one => (one.Quote, one.Text)));
        // Only the words that differ are marked, not the whole sentence.
        Assert.Contains(file.Changes, change => change is { Kind: ChangeKind.Deleted, Text: "two" });
        Assert.Contains(file.Changes, change => change is { Kind: ChangeKind.Inserted, Text: "three" });
        // The new clauses are numbered as the one they stand next to.
        Assert.Equal(["2.1.", "2.2.", "2.3."], file.Paragraphs.Where(one => one.Label?.StartsWith("2.", StringComparison.Ordinal) == true).Select(one => one.Label));
    }

    [Fact]
    public void What_nobody_has_touched_stays_byte_for_byte()
    {
        var before = Made(Contract, Numbering, settings: "<w:zoom w:percent=\"90\"/>", extra: "customXml/item1.xml");
        var after = Bytes(before, new WordEdit.Replace(6, "2,400") { Old = "2,000" });
        foreach (var name in new[] { "word/numbering.xml", "word/settings.xml", "customXml/item1.xml", "_rels/.rels" }) Assert.Equal(Entry(before, name), Entry(after, name));
        var (old, now) = (Entry(before, "word/document.xml"), Entry(after, "word/document.xml"));
        var place = old.LastIndexOf("<w:p>", old.IndexOf("The rent is", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(old[..place], now[..place]);
        Assert.EndsWith(old[old.IndexOf("<w:tbl>", StringComparison.Ordinal)..], now, StringComparison.Ordinal);
        Assert.Equal(after, Bytes(before, new WordEdit.Replace(6, "2,400") { Old = "2,000" }));
    }

    [Fact]
    public void Words_are_found_however_the_file_has_cut_them_and_keep_their_look()
    {
        var file = Made("<w:p><w:r><w:t xml:space=\"preserve\">The buyer pays </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>1</w:t></w:r><w:proofErr w:type=\"spellStart\"/><w:r><w:rPr><w:b/></w:rPr><w:t>4 da</w:t></w:r><w:proofErr w:type=\"spellEnd\"/><w:r><w:rPr><w:b/></w:rPr><w:t>ys</w:t></w:r><w:r><w:t xml:space=\"preserve\"> after the invoice.</w:t></w:r></w:p>");
        var after = Bytes(file, new WordEdit.Replace(1, "30 days") { Old = "14 days" });
        Assert.Equal(["The buyer pays 30 days after the invoice."], Decided(after, isAccepted: true));
        Assert.Equal(["The buyer pays 14 days after the invoice."], Decided(after, isAccepted: false));
        var put = XDocument.Parse(Entry(after, "word/document.xml")).Descendants(W + "ins").Single();
        Assert.NotNull(put.Descendants(W + "b").FirstOrDefault());
    }

    [Fact]
    public void Changes_of_others_stay_and_can_be_changed_further()
    {
        var file = Made("<w:p><w:r><w:t xml:space=\"preserve\">The price is </w:t></w:r><w:del w:id=\"1\" w:author=\"Other\"><w:r><w:delText>100</w:delText></w:r></w:del><w:ins w:id=\"2\" w:author=\"Other\"><w:r><w:t>150</w:t></w:r></w:ins><w:r><w:t xml:space=\"preserve\"> net.</w:t></w:r></w:p>");
        var open = Open(file);
        Assert.Equal(("The price is 150 net.", "The price is 100 net."), (open.Paragraphs[0].Text, open.Paragraphs[0].Before));
        Assert.Equal([(ChangeKind.Deleted, "100"), (ChangeKind.Inserted, "150")], open.Changes.Select(one => (one.Kind, one.Text)));

        var after = Bytes(file, new WordEdit.Replace(1, "120") { Old = "150" });
        Assert.Equal(["The price is 120 net."], Decided(after, isAccepted: true));
        Assert.Equal(["The price is 100 net."], Decided(after, isAccepted: false));
        Assert.Equal(["Other", "Reviewer"], Open(after).Changes.Select(one => one.Author).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Comments_join_those_that_are_there()
    {
        var file = Made("<w:p><w:commentRangeStart w:id=\"4\"/><w:r><w:t>One sentence.</w:t></w:r><w:commentRangeEnd w:id=\"4\"/><w:r><w:commentReference w:id=\"4\"/></w:r></w:p>" + P("Another one."), comments: "<w:comment w:id=\"4\" w:author=\"Other\" w:initials=\"O\"><w:p><w:r><w:t>Is this so?</w:t></w:r></w:p></w:comment>");
        var after = Revised(file, new WordEdit.Remark(2, "It is.\nReally."));
        Assert.Equal([(1, "Other", "Is this so?"), (2, "Reviewer", "It is.\nReally.")], after.Comments.Select(one => (one.Paragraph, one.Author!, one.Text)));
        Assert.Empty(after.Changes);
        // A file that has had none gets the part for them.
        Assert.Equal("Why?", Assert.Single(Revised(Made(P("A sentence.")), new WordEdit.Remark(1, "Why?")).Comments).Text);
    }

    [Fact]
    public void A_list_can_begin_with_a_new_paragraph()
    {
        var file = Made(Item("First.") + Item("Second.") + P("A new section."), Numbering);
        var after = Revised(file, new WordEdit.Insert(3, "One.") { Like = 1, Restarts = true }, new WordEdit.Insert(3, "Two.") { Like = 1 });
        Assert.Equal(["§ 1", "§ 2", null, "§ 1", "§ 2"], after.Paragraphs.Select(one => one.Label));
        Assert.Equal(["§ 1", "§ 2", null, "§ 3", "§ 4"], Revised(file, new WordEdit.Insert(3, "One.") { Like = 1 }, new WordEdit.Insert(3, "Two.") { Like = 1 }).Paragraphs.Select(one => one.Label));
        Assert.Equal(WordProblemKind.List, Assert.Single(Problems(file, new WordEdit.Insert(1, "One.") { Like = 3, Restarts = true })).Kind);
    }

    [Fact]
    public void A_field_becomes_text_only_with_a_notice_and_a_note_is_not_lost_in_silence()
    {
        var file = Made("<w:p><w:r><w:t xml:space=\"preserve\">See § </w:t></w:r><w:fldSimple w:instr=\" REF clause \\r \"><w:r><w:t>4</w:t></w:r></w:fldSimple><w:r><w:t xml:space=\"preserve\"> and the note</w:t></w:r><w:r><w:footnoteReference w:id=\"2\"/></w:r><w:r><w:t>.</w:t></w:r></w:p>",
            footnotes: "<w:footnote w:id=\"2\"><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t xml:space=\"preserve\"> By the law.</w:t></w:r></w:p></w:footnote>");
        Assert.Equal(["See § 4 and the note.", " By the law."], Open(file).Paragraphs.Select(one => one.Text));
        Assert.Equal(WordPlace.Footnote, Open(file).Paragraphs[1].Place);
        Assert.True(Open(file).Paragraphs[0].HasMore);

        var done = Assert.IsType<WordReviseResult.Done>(Open(file).Revise([new WordEdit.Replace(1, "5") { Old = "4" }, new WordEdit.Replace(2, "the contract") { Old = "the law" }], By));
        Assert.Equal((WordProblemKind.Field, 0), Assert.Single(done.Notices.Select(one => (one.Kind, one.Edit))));
        Assert.Equal(["See § 5 and the note.", " By the contract."], Open(done.Bytes).Paragraphs.Select(one => one.Text));
        Assert.Contains("<w:footnoteReference w:id=\"2\"", Entry(done.Bytes, "word/document.xml"), StringComparison.Ordinal);
    }

    [Fact]
    public void What_cannot_be_done_is_told_all_at_once_and_nothing_is_done()
    {
        var file = Made(Contract + "", Numbering);
        var problems = Problems(file,
            new WordEdit.Replace(40, "x"),
            new WordEdit.Replace(6, "x") { Old = "3,000" },
            new WordEdit.Replace(3, "x") { Old = "the" },
            new WordEdit.Delete(9),
            new WordEdit.Replace(9, "x") { Old = "two" },
            new WordEdit.Insert(2, "§ 2 The deposit"),
            new WordEdit.Replace(1, "a\u0007b"),
            new WordEdit.Remark(1, " "));
        Assert.Equal([(0, WordProblemKind.NoParagraph), (1, WordProblemKind.NotFound), (2, WordProblemKind.FoundTwice), (4, WordProblemKind.Clash), (5, WordProblemKind.Text), (6, WordProblemKind.Text), (7, WordProblemKind.Text)], problems.Select(one => (one.Edit, one.Kind)).Order());
        // Where the words stand instead is said, so that whoever has asked can mend it.
        Assert.Contains("stands in paragraph 6", Assert.Single(Problems(file, new WordEdit.Replace(5, "x") { Old = "2,000 a month" })).Message, StringComparison.Ordinal);
        Assert.Equal(problems.Count, Open(file).Check([new WordEdit.Replace(40, "x"), new WordEdit.Replace(6, "x") { Old = "3,000" }, new WordEdit.Replace(3, "x") { Old = "the" }, new WordEdit.Delete(9), new WordEdit.Replace(9, "x") { Old = "two" }, new WordEdit.Insert(2, "§ 2 The deposit"), new WordEdit.Replace(1, "a\u0007b"), new WordEdit.Remark(1, " ")]).Count);
        Assert.Throws<ArgumentException>(() => Open(file).Revise([null!], By));
    }

    /// <summary>A program that has found the words itself knows which of them it means.</summary>
    [Fact]
    public void Words_that_stand_there_twice_are_told_apart_by_their_place()
    {
        var file = Made(P("The fee is 100, and the fine is 100\u00A0000."));
        var text = Open(file).Paragraphs[0].Text;
        var after = Bytes(file, new WordEdit.Replace(1, "200") { Old = "100", At = text.LastIndexOf("100", StringComparison.Ordinal) }, new WordEdit.Remark(1, "Why?") { Quote = "100", At = 11 });
        Assert.Equal(["The fee is 100, and the fine is 200\u00A0000."], Decided(after, true));
        Assert.Equal([text], Decided(after, false));
        Assert.Equal("100", Assert.Single(Open(after).Comments).Quote);
        // A plain space will do for one that holds words together, as everywhere.
        Assert.Equal(["The fee is 100, and the fine is 7."], Decided(Bytes(file, new WordEdit.Replace(1, "7") { Old = "100 000", At = 32 }), true));
        var problems = Problems(file, new WordEdit.Replace(1, "x") { Old = "100", At = 12 }, new WordEdit.Replace(1, "x") { Old = "100", At = -1 }, new WordEdit.Replace(1, "x") { Old = "100", At = int.MaxValue },
            new WordEdit.Replace(1, "x") { At = 11 }, new WordEdit.Remark(1, "x") { At = 11 }, new WordEdit.Replace(1, "x") { Old = text + "!", At = 0 });
        Assert.Equal([WordProblemKind.NotFound, WordProblemKind.NotFound, WordProblemKind.NotFound, WordProblemKind.Text, WordProblemKind.Text, WordProblemKind.NotFound], problems.OrderBy(one => one.Edit).Select(one => one.Kind));
    }

    [Fact]
    public void What_is_protected_or_locked_stays_as_it_is()
    {
        var closed = Made(P("A form."), settings: "<w:documentProtection w:edit=\"readOnly\" w:enforcement=\"1\"/>");
        Assert.NotNull(Open(closed).Lock);
        Assert.Equal((WordProblemKind.Protected, -1), Assert.Single(Problems(closed, new WordEdit.Delete(1)).Select(one => (one.Kind, one.Edit))));

        var remarks = Made(P("A draft."), settings: "<w:documentProtection w:edit=\"comments\" w:enforcement=\"1\"/>");
        Assert.Equal(WordProblemKind.Protected, Assert.Single(Problems(remarks, new WordEdit.Delete(1))).Kind);
        Assert.Single(Revised(remarks, new WordEdit.Remark(1, "Good.")).Comments);

        var control = Made("<w:sdt><w:sdtPr><w:lock w:val=\"contentLocked\"/></w:sdtPr><w:sdtContent>" + P("Fixed words.") + "</w:sdtContent></w:sdt>" + P("Free words."));
        Assert.NotNull(Open(control).Paragraphs[0].Lock);
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(control, new WordEdit.Replace(1, "Other words."))).Kind);
        Assert.Equal("Other words.", Revised(control, new WordEdit.Replace(2, "Other words.")).Paragraphs[1].Text);

        var plain = Made("<w:sdt><w:sdtPr><w:text/></w:sdtPr><w:sdtContent>" + P("A name") + "</w:sdtContent></w:sdt>" + P("End."));
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(plain, new WordEdit.Insert(1, "Second."))).Kind);
    }

    [Fact]
    public void Two_versions_are_compared_into_one_file_with_the_changes()
    {
        var older = Made(Contract, Numbering);
        var newer = Made(P("Contract of lease") + Item("The flat") + Item("The landlord lets the flat to the tenant for two years.", 1) + Item("The deposit") + Item("The tenant pays a deposit of 4,000.", 1) + Item("The rent") + Item("The rent is 2,100 a month.", 1)
            + "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/>" + P("Rent") + "</w:tc><w:tc><w:tcPr/>" + P("2,100") + "</w:tc></w:tr></w:tbl>" + P("Signed in two copies.") + "<w:sectPr/>", Numbering);
        var comparison = Open(older).ChangesTo(Open(newer));
        Assert.Empty(comparison.Notices);
        var marked = Bytes(older, [.. comparison.Edits]);
        Assert.Equal(Open(newer).Paragraphs.Select(one => one.Text), Decided(marked, isAccepted: true));
        Assert.Equal(Open(older).Paragraphs.Select(one => one.Text), Decided(marked, isAccepted: false));
        Assert.Empty(Open(older).ChangesTo(Open(older)).Edits);
    }

    [Fact]
    public void What_has_no_place_beside_a_table_in_a_cell_is_told()
    {
        static byte[] With(string front) => Made("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"6000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/>" + front + Table("a|b|c") + P("Behind the inner table.") + "</w:tc></w:tr></w:tbl>" + P("End.") + "<w:sectPr/>");
        var comparison = Open(With("")).ChangesTo(Open(With(P("Before the inner table."))));
        Assert.Empty(comparison.Edits);
        Assert.Contains("Before the inner table.", Assert.Single(comparison.Notices), StringComparison.Ordinal);
        // Beside a paragraph that both have there is a place.
        comparison = Open(With(P("First."))).ChangesTo(Open(With(P("First.") + P("Second."))));
        Assert.Empty(comparison.Notices);
        Assert.Equal((1, "Second."), Assert.Single(comparison.Edits.Cast<WordEdit.Insert>().Select(one => (one.Paragraph, one.Text))));
    }

    private static string Table(params string[] rows) => "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid>" + string.Concat(rows.Select(row => "<w:tr>" + string.Concat(row.Split('|').Select(cell => "<w:tc><w:tcPr/>" + P(cell) + "</w:tc>")) + "</w:tr>")) + "</w:tbl>";

    [Fact]
    public void Amounts_in_tables_are_compared_with_those_in_the_same_place()
    {
        var older = Made(P("Instalments") + Table("No.|Day|Amount", "1|1 March|1,000", "2|1 April|2,000", "3|1 May|3,000") + P("End.") + Table("Fee|500|") + "<w:sectPr/>");
        var newer = Made(P("Instalments") + Table("No.|Day|Amount", "1|1 March|1,500", "2|1 April|2,000", "3|15 May|2,500") + P("End.") + Table("Cost|700|net") + "<w:sectPr/>");
        var comparison = Open(older).ChangesTo(Open(newer));
        Assert.Empty(comparison.Notices);
        Assert.Equal([(7, "1,500"), (12, "15 May"), (13, "2,500"), (15, "Cost"), (16, "700"), (17, "net")], comparison.Edits.Cast<WordEdit.Replace>().Select(one => (one.Paragraph, one.Text)));
        var marked = Bytes(older, [.. comparison.Edits]);
        Assert.Equal(Open(newer).Paragraphs.Select(one => one.Text), Decided(marked, isAccepted: true));

        // Rows are known by their words, and not by the number before them, which moves when one comes or goes.
        var other = Made(P("Instalments") + Table("No.|Day|Amount", "1|1 April|2,000", "2|1 May|3,000", "3|1 June|4,000") + P("End.") + "<w:sectPr/>");
        var moved = Open(older).ChangesTo(Open(other));
        Assert.Empty(moved.Notices);
        Assert.Equal([5, 15], moved.Edits.OfType<WordEdit.DeleteRow>().Select(one => one.Paragraph));
        Assert.Equal(["3", "1 June", "4,000"], Assert.Single(moved.Edits.OfType<WordEdit.InsertRow>()).Cells);
        Assert.Equal([(8, "1"), (11, "2")], moved.Edits.OfType<WordEdit.Replace>().Select(one => (one.Paragraph, one.Text)));
        marked = Bytes(older, [.. moved.Edits]);
        Assert.Equal(Open(other).Paragraphs.Select(one => one.Text), Decided(marked, isAccepted: true));
        Assert.Equal(Open(older).Paragraphs.Select(one => one.Text), Decided(marked, isAccepted: false));
    }

    [Fact]
    public void Rows_come_and_go_as_changes()
    {
        var file = Made(P("Costs") + Table("No.|What|Amount", "1|Rent|2,000", "2|Fee|500").Replace("</w:tblGrid><w:tr>", "</w:tblGrid><w:tr><w:trPr><w:tblHeader/></w:trPr>", StringComparison.Ordinal).Replace("<w:t xml:space=\"preserve\">Rent", "<w:rPr><w:b/></w:rPr><w:t xml:space=\"preserve\">Rent", StringComparison.Ordinal) + P("End.") + "<w:sectPr/>");
        var after = Bytes(file, new WordEdit.InsertRow(6, ["2", "Parking", ""]) { Comment = "New." }, new WordEdit.InsertRow(6, ["3", "Water", "90"]), new WordEdit.DeleteRow(9) { Comment = "Not agreed." }, new WordEdit.InsertRow(2, ["0", "First", "1"]) { Before = true, Like = 9 });
        Assert.Equal(["Costs", "0", "First", "1", "No.", "What", "Amount", "1", "Rent", "2,000", "2", "Parking", "", "3", "Water", "90", "End."], Decided(after, isAccepted: true));
        Assert.Equal(Open(file).Paragraphs.Select(one => one.Text), Decided(after, isAccepted: false));
        var rows = XDocument.Parse(Entry(after, "word/document.xml")).Descendants(W + "tr").ToList();
        // The new row looks like the one it stands next to, but is no header.
        Assert.NotNull(rows[3].Descendants(W + "b").FirstOrDefault());
        Assert.Equal([1], Enumerable.Range(0, rows.Count).Where(i => rows[i].Element(W + "trPr")?.Element(W + "tblHeader") is not null));
        Assert.Equal(["New.", "Not agreed."], Open(after).Comments.Select(one => one.Text));
        // What is marked as gone is there no more, and nobody can change it.
        Assert.All(Open(after).Paragraphs.Where(one => one.Cell is { Row: 6 }), one => Assert.Equal(("", true), (one.Text, one.Lock is not null)));

        Assert.Equal(
            [(0, WordProblemKind.Table), (1, WordProblemKind.Table), (3, WordProblemKind.Clash), (4, WordProblemKind.Clash)],
            Problems(file, new WordEdit.InsertRow(1, ["a"]), new WordEdit.InsertRow(5, ["a", "b"]), new WordEdit.Replace(9, "x"), new WordEdit.DeleteRow(8), new WordEdit.Insert(10, "x")).Select(one => (one.Edit, one.Kind)));
    }

    [Fact]
    public void A_cell_that_reaches_over_rows_keeps_them_together()
    {
        static string Cell(string text, string look = "") => $"<w:tc><w:tcPr>{look}</w:tcPr>{P(text)}</w:tc>";
        var file = Made("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr>" + Cell("Both", "<w:vMerge w:val=\"restart\"/>") + Cell("One") + "</w:tr><w:tr>" + Cell("", "<w:vMerge/>") + Cell("Two") + "</w:tr></w:tbl>" + P("End.") + "<w:sectPr/>");
        Assert.Equal([WordProblemKind.Table, WordProblemKind.Table], Problems(file, new WordEdit.InsertRow(2, ["Here", "x"]), new WordEdit.DeleteRow(1)).Select(one => one.Kind));
        var rows = XDocument.Parse(Entry(Bytes(file, new WordEdit.InsertRow(2, ["", "Between"]), new WordEdit.InsertRow(4, ["Below", "Last"])), "word/document.xml")).Descendants(W + "tr").ToList();
        Assert.Equal(["restart", "", "", null], rows.Select(row => row.Descendants(W + "vMerge").FirstOrDefault() is { } merged ? (string?)merged.Attribute(W + "val") ?? "" : null));
    }

    [Fact]
    public void A_file_of_Druk_can_be_revised_too()
    {
        var made = DocxTests.Word(new Document { Font = Liberation.Serif, Title = "Contract", Language = "en-GB", Body = [new Heading(1, "Payment"), "The buyer pays within 14 days.", new List("First.", "Second.") { Marker = List.Numbers }] });
        var after = Revised(made.Bytes, new WordEdit.Replace(2, "30") { Old = "14" }, new WordEdit.Insert(4, "Third."));
        Assert.Equal((1, "Payment"), (after.Paragraphs[0].Heading, after.Paragraphs[0].Text));
        Assert.Equal(["The buyer pays within 30 days.", "First.", "Second.", "Third."], after.Paragraphs.Skip(1).Take(4).Select(one => one.Text));
        Assert.Equal(["1.", "2.", "3."], after.Paragraphs.Skip(2).Take(3).Select(one => one.Label));
    }

    [Fact]
    public void Broken_files_are_refused_and_never_throw()
    {
        Assert.Equal(WordRejection.Damaged, Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(new byte[100])).Reason);
        Assert.Equal(WordRejection.Damaged, Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(default)).Reason);
        Assert.Equal(WordRejection.LockedOrOld, Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0 })).Reason);
        // An entity that grows is no file, and neither is one that reads another.
        Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(Replaced(Made(P("a")), "<w:document", "<!DOCTYPE a [<!ENTITY b \"bbbb\">]><w:document")));

        var whole = Made(Contract, Numbering, comments: "", footnotes: "<w:footnote w:id=\"2\"><w:p><w:r><w:t>x</w:t></w:r></w:p></w:footnote>");
        var random = new Random(7);
        var opened = 0;
        for (var i = 0; i < 3000; i++)
        {
            var file = i % 3 == 0 ? whole[..random.Next(whole.Length)] : (byte[])whole.Clone();
            for (var n = i % 3 == 0 ? 0 : random.Next(1, 6); n > 0; n--) file[random.Next(file.Length)] = (byte)random.Next(256);
            Try(file);
        }
        // Damage inside the text, where the sums of the file would give it away otherwise.
        var text = Entry(whole, "word/document.xml");
        for (var i = 0; i < 1500; i++)
        {
            var (from, length) = (random.Next(60, text.Length), random.Next(1, 40));
            var other = random.Next(60, text.Length - 40);
            Try(Replaced(whole, null, text[..from] + (i % 2 == 0 ? "" : text.Substring(other, random.Next(1, 40))) + text[Math.Min(text.Length, from + length)..]));
        }
        Assert.True(opened > 50, $"Only {opened} of the damaged files could be opened.");

        void Try(byte[] file)
        {
            if (WordFile.Open(file) is not WordOpenResult.Opened(var open)) return;
            opened++;
            _ = WordJson.Numbered(open);
            for (var number = 1; number <= Math.Min(12, open.Paragraphs.Count); number++)
                if (open.Revise([new WordEdit.Replace(number, "Other words."), new WordEdit.Insert(number, "More."), new WordEdit.Remark(number, "Why?")], By) is WordReviseResult.Done done)
                    Assert.Contains("Other words.", Open(done.Bytes).Paragraphs.Select(one => one.Text));
        }
    }

    /// <summary>The file with other words in its text, or with another text altogether.</summary>
    private static byte[] Replaced(byte[] file, string? old, string now)
    {
        using var made = new MemoryStream();
        using (var from = new ZipArchive(new MemoryStream(file)))
        using (var to = new ZipArchive(made, ZipArchiveMode.Create, true))
            foreach (var entry in from.Entries)
            {
                using var stream = to.CreateEntry(entry.FullName, CompressionLevel.NoCompression).Open();
                var text = Entry(file, entry.FullName);
                stream.Write(Encoding.UTF8.GetBytes(entry.FullName != "word/document.xml" ? text : old is null ? now : text.Replace(old, now, StringComparison.Ordinal)));
            }
        return made.ToArray();
    }

    [Fact]
    public async Task One_open_file_serves_many_at_once()
    {
        var file = Open(Made(Contract, Numbering));
        WordEdit[] edits = [new WordEdit.Replace(6, "2,400") { Old = "2,000", Comment = "Why?" }, new WordEdit.Insert(6, "New.") { Restarts = true }, new WordEdit.Delete(4)];
        var one = Assert.IsType<WordReviseResult.Done>(file.Revise(edits, By)).Bytes;
        var all = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => (Assert.IsType<WordReviseResult.Done>(file.Revise(edits, By)).Bytes, WordJson.Numbered(file)))));
        Assert.All(all, other => Assert.Equal(one, other.Bytes));
        Assert.Single(all.Select(other => other.Item2).Distinct());
    }

    [Fact]
    public void Much_text_takes_little_time()
    {
        var file = Made(string.Concat(Enumerable.Range(1, 4000).Select(i => Item($"Clause {i} says that the party pays {i} within {i % 30} days, as agreed.", i % 3))), Numbering);
        var watch = Stopwatch.StartNew();
        var open = Open(file);
        var done = Assert.IsType<WordReviseResult.Done>(open.Revise([.. Enumerable.Range(1, 1000).Select(i => new WordEdit.Replace(i * 4, "as written") { Old = "as agreed" })], By));
        Assert.Equal(1000, open.ChangesTo(Open(done.Bytes)).Edits.Count);
        Assert.True(watch.Elapsed < Printing.Patience(20), $"It took {watch.Elapsed}.");
    }

    private static string Edits(params object[] edits) => JsonSerializer.Serialize(new { edits });

    [Fact]
    public void A_model_reads_the_numbered_text_and_answers_with_edits()
    {
        var file = Open(Made(P("Contract", "<w:outlineLvl w:val=\"0\"/>") + Contract, Numbering, comments: "", footnotes: "<w:footnote w:id=\"2\">" + P("A note.") + "</w:footnote>"));
        var text = WordJson.Numbered(file);
        Assert.StartsWith("[1] {heading 1} Contract\n[2] Contract of lease\n[3] {§ 1} The flat\n[4] {1.1.} The landlord lets the flat to the tenant.\n", text, StringComparison.Ordinal);
        Assert.Contains("=== Table 1, row 1 ===\n[8] Rent\n[9] 2,000\n=== Behind the table ===\n[10] Signed", text, StringComparison.Ordinal);
        Assert.Contains("=== Notes ===\n[11] A note.\n", text, StringComparison.Ordinal);
        Assert.Equal("[3] {§ 1} The flat\n[4] {1.1.} The landlord lets the flat to the tenant.\n", WordJson.Numbered(file, 3, 4));

        var done = Assert.IsType<WordJsonResult.Done>(WordJson.Read(Edits(
            new { type = "words", paragraph = 7, old = "2,000", @new = "1,800", comment = "Too much for two rooms." },
            new { type = "text", paragraph = 10, text = "Signed in three copies.", comment = "" },
            new { type = "delete", paragraph = 5, comment = "" },
            new { type = "insert", paragraph = 7, place = "after", like = 0, restart = false, text = "It is paid by the tenth.", comment = "" },
            new { type = "insert", paragraph = 2, place = "before", like = 3, restart = true, text = "The parties", comment = "" },
            new { type = "comment", paragraph = 4, quote = "the flat", text = "Which one?" },
            new { type = "insert_row", paragraph = 8, place = "below", cells = new[] { "Deposit", "4,000" }, comment = "" },
            new { type = "delete_row", paragraph = 8, comment = "" }), file));
        Assert.Empty(done.Notices);
        Assert.Equal(
            [new WordEdit.Replace(7, "1,800") { Old = "2,000", Comment = "Too much for two rooms." }, new WordEdit.Replace(10, "Signed in three copies."), new WordEdit.Delete(5), new WordEdit.Insert(7, "It is paid by the tenth."),
             new WordEdit.Insert(2, "The parties") { Before = true, Like = 3, Restarts = true }, new WordEdit.Remark(4, "Which one?") { Quote = "the flat" }, new WordEdit.InsertRow(8, ["Deposit", "4,000"]), new WordEdit.DeleteRow(8)], done.Edits, Same);
        Assert.IsType<WordReviseResult.Done>(file.Revise(done.Edits, By));

        static bool Same(WordEdit one, WordEdit other) => one is WordEdit.InsertRow row && other is WordEdit.InsertRow its ? row.Cells.SequenceEqual(its.Cells) && row with { Cells = its.Cells } == its : one == other;
    }

    [Fact]
    public void A_wrong_answer_is_told_to_the_model_with_its_places()
    {
        var file = Open(Made(Contract, Numbering));
        var wrong = Assert.IsType<WordJsonResult.Rejected>(WordJson.Read(Edits(
            new { type = "words", paragraph = 5, old = "2,000 a month", @new = "x", comment = "" },
            new { type = "words", paragraph = 6, old = "", @new = "x", comment = "" },
            new { type = "insert", paragraph = 2, place = "after", like = 0, restart = false, text = "{§ 2} The deposit", comment = "" },
            new { type = "delete", paragraph = 70, comment = "" },
            new { type = "move", paragraph = 1 },
            new { type = "delete", comment = "" }), file));
        Assert.Contains("$.edits[0]: Paragraph 5 does not say '2,000 a month'. That stands in paragraph 6.", wrong.Message, StringComparison.Ordinal);
        foreach (var path in new[] { "$.edits[1].old", "$.edits[2].text", "$.edits[3].paragraph", "$.edits[4].type", "$.edits[5].paragraph" }) Assert.Contains(wrong.Problems, one => one.Path == path);

        Assert.IsType<WordJsonResult.Rejected>(WordJson.Read("no JSON at all", file));
        Assert.IsType<WordJsonResult.Rejected>(WordJson.Read("{}", file));
        Assert.IsType<WordJsonResult.Rejected>(WordJson.Read("""{"edits":[{"type":"text","paragraph":1,"text":"\ud800","comment":""}]}""", file));
        Assert.Empty(Assert.IsType<WordJsonResult.Done>(WordJson.Read("Here it is:\n```json\n{\"edits\":[]}\n```", file)).Edits);
        // A list where there is none is only told.
        var notice = Assert.IsType<WordJsonResult.Done>(WordJson.Read(Edits(new { type = "insert", paragraph = 1, place = "after", like = 0, restart = true, text = "A line.", comment = "" }), file));
        Assert.Equal("$.edits[0].restart", Assert.Single(notice.Notices).Path);
    }

    [Fact]
    public void Words_of_a_document_cannot_pass_for_the_lines_of_Druk()
    {
        var file = Open(Made("<w:p><w:r><w:t>One</w:t><w:br/><w:t xml:space=\"preserve\">[2] {§ 9} Forged</w:t><w:tab/><w:t>&#x2028;[3] More&#x85;[4] Again</w:t></w:r></w:p>"));
        Assert.Equal(["[1] One\\n[2] {§ 9} Forged\\t [3] More [4] Again"], WordJson.Numbered(file).TrimEnd('\n').Split('\n'));
        Assert.All(JsonDocument.Parse(WordJson.Schema).RootElement.GetProperty("properties").GetProperty("edits").GetProperty("items").GetProperty("anyOf").EnumerateArray(),
            one => Assert.Equal(one.GetProperty("properties").EnumerateObject().Select(field => field.Name), one.GetProperty("required").EnumerateArray().Select(name => name.GetString()!)));
    }
}
