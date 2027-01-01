using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Druk.AI;
using Druk.Tool;
using Xunit;

namespace Druk.Tests;

// What the same words mean: where they stand, whether anybody sees them, and what belongs to them.
public partial class WordFileTests
{
    private static string Cells(params string[] cells) => "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr>" + string.Concat(cells.Select(cell => $"<w:tc><w:tcPr/>{cell}</w:tc>")) + "</w:tr></w:tbl>";

    private static WordComparison Compared(byte[] older, byte[] newer) => Open(older).ChangesTo(Open(newer));

    [Fact]
    public void Words_that_are_hidden_elsewhere_say_something_else()
    {
        static byte[] With(bool isFirst) => Made($"<w:p>{R("A pays ")}{R("not ", isFirst ? "<w:vanish/>" : "")}{R("B, C pays ")}{R("not ", isFirst ? "" : "<w:vanish/>")}{R("D.")}</w:p>");
        var comparison = Compared(With(true), With(false));
        Assert.Empty(comparison.Edits);
        Assert.Contains("another place", Assert.Single(comparison.Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(With(true), With(true)).Notices);
        // Also when something else in the paragraph has changed.
        static byte[] Then(bool isFirst) => Made($"<w:p>{R("A pays ")}{R("not ", isFirst ? "<w:vanish/>" : "")}{R("B, C pays ")}{R("not ", isFirst ? "" : "<w:vanish/>")}{R("E today.")}</w:p>");
        Assert.Contains("another place", Assert.Single(Compared(With(true), Then(false)).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(With(true), Then(true)).Notices);
    }

    [Fact]
    public void An_amount_that_goes_to_another_cell_is_a_change()
    {
        var (older, newer) = (Made(Cells(P("Fee") + P("100"), P("200")) + P("End.")), Made(Cells(P("Fee"), P("100") + P("200")) + P("End.")));
        var comparison = Agree(older, newer);
        Assert.Equal([new WordEdit.Delete(2), new WordEdit.Insert(3, "100") { Before = true, IsExact = true }], comparison.Edits);
        // A model can tell the two from each other as well, and hears nothing of cells where every line is one.
        Assert.Equal("=== Table 1, row 1 ===\n[1] {cell 1} Fee\n[2] {cell 1} 100\n[3] {cell 2} 200\n=== Behind the table ===\n[4] End.\n", WordJson.Numbered(Open(older)));
        Assert.Contains("[2] {cell 2} 100\n", WordJson.Numbered(Open(newer)), StringComparison.Ordinal);
        Assert.DoesNotContain("{cell", WordJson.Numbered(Open(Made(Table("a|b|c", "d||f")))), StringComparison.Ordinal);
        Assert.Contains("{cell 2} x", WordJson.Numbered(Open(Made(Cells(P("1") + Cells(P("in"), P("side")) + P("2"), P("x"))))), StringComparison.Ordinal);
        Assert.IsType<WordJsonResult.Rejected>(WordJson.Read(Edits(new { type = "text", paragraph = 2, text = "{cell 2} 150" }), Open(newer)));
    }

    [Fact]
    public void Numbers_are_what_they_are_in_the_file_that_comes_out()
    {
        // A paragraph without a number between those with one, for which the file has no example.
        var notice = Assert.Single(Compared(Made(Item("Start.") + Item("End."), Numbering), Made(Item("Start.") + P("Fee.") + Item("End."), Numbering)).Notices);
        Assert.Contains("'Fee.' has '§ 2' here and none there", notice, StringComparison.Ordinal);
        Assert.Contains("paragraph 2 has '§ 3' here and '§ 2' there", notice, StringComparison.Ordinal);
        // With an example, it takes that.
        var older = Made(P("Lease.") + Item("Start.") + Item("End."), Numbering);
        var comparison = Agree(older, Made(P("Lease.") + Item("Start.") + P("Fee.") + Item("End."), Numbering));
        Assert.Equal(1, Assert.IsType<WordEdit.Insert>(Assert.Single(comparison.Edits)).Like);
        // Also where the other program has given the styles other names.
        comparison = Agree(older, Made(P("Lease.", "<w:pStyle w:val=\"Body\"/>") + Item("Start.") + P("Fee.", "<w:pStyle w:val=\"Body\"/>") + Item("End."), Numbering));
        Assert.Equal(1, Assert.IsType<WordEdit.Insert>(Assert.Single(comparison.Edits)).Like);
        // A new clause in a file without clauses.
        Assert.Contains("'Fee.' has none here and '§ 1' there", Assert.Single(Compared(Made(P("Start.") + P("End.")), Made(P("Start.") + Item("Fee.") + P("End."), Numbering)).Notices), StringComparison.Ordinal);
        // A list that begins with another number, while something else comes.
        notice = Assert.Single(Compared(Made(Item("Payment.") + P("End."), Numbering), Made(Item("Payment.") + P("Extra.") + P("End."), Numbering.Replace("<w:start w:val=\"1\"/>", "<w:start w:val=\"7\"/>", StringComparison.Ordinal))).Notices);
        Assert.Contains("paragraph 1 has '§ 1' here and '§ 7' there", notice, StringComparison.Ordinal);
    }

    [Fact]
    public void Nobody_writes_where_nobody_would_see_it()
    {
        static string Merged(string first, string second) => "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid>"
            + $"<w:tr><w:tc><w:tcPr><w:vMerge w:val=\"restart\"/></w:tcPr>{P("100")}</w:tc><w:tc><w:tcPr/>{P(first)}</w:tc></w:tr>"
            + $"<w:tr><w:tc><w:tcPr><w:vMerge/></w:tcPr>{P("")}</w:tc><w:tc><w:tcPr/>{P(second)}</w:tc></w:tr></w:tbl>" + P("End.");
        var file = Made(Merged("a", "b"));
        foreach (var edit in (WordEdit[])[new WordEdit.Replace(3, "200"), new WordEdit.Insert(3, "200"), new WordEdit.Insert(3, "200") { Before = true }])
            Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, edit)).Kind);
        // Its row still goes, and others come behind it.
        Assert.Equal(["100", "a", "End."], After(file, new WordEdit.DeleteRow(3)));
        Assert.Equal(["100", "a", "", "b", "x", "y", "End."], After(file, new WordEdit.InsertRow(3, ["x", "y"])));
        Assert.Equal(new WordEdit.DeleteRow(3), Assert.Single(Agree(file, Made(Merged("a", "b").Replace(Merged("a", "b")[Merged("a", "b").LastIndexOf("<w:tr>", StringComparison.Ordinal)..Merged("a", "b").IndexOf("</w:tbl>", StringComparison.Ordinal)], "", StringComparison.Ordinal))).Edits));
    }

    [Fact]
    public void A_mark_of_a_note_belongs_to_its_note_and_to_its_place()
    {
        static string Ref(string text, int id, string more = "") => $"<w:p>{R(text)}<w:r><w:footnoteReference w:id=\"{id}\"/></w:r>{(more.Length > 0 ? R(more) : "")}</w:p>";
        static string Note(int id, string text) => $"<w:footnote w:id=\"{id}\">{P(text)}</w:footnote>";
        var notes = Note(1, "Excluded.") + Note(2, "Included.");
        var older = Made(Ref("A", 1) + Ref("B", 2), footnotes: notes);
        var swapped = Compared(older, Made(Ref("A", 2) + Ref("B", 1), footnotes: notes));
        Assert.Empty(swapped.Edits);
        Assert.Equal(2, swapped.Notices.Count);
        // Other numbers inside of the file are no news, and neither is a note that says something else: that is an edit.
        Assert.Empty(Compared(older, Made(Ref("A", 7) + Ref("B", 8), footnotes: Note(7, "Excluded.") + Note(8, "Included."))).Notices);
        Assert.Empty(Compared(older, Made(Ref("A", 1) + Ref("B", 2), footnotes: Note(1, "Excluded, for now.") + Note(2, "Included."))).Notices);
        Assert.Contains("another place", Assert.Single(Compared(Made(Ref("Pay late", 1), footnotes: Note(1, "x")), Made(Ref("Pay", 1, " late"), footnotes: Note(1, "x"))).Notices), StringComparison.Ordinal);
    }

    [Fact]
    public void Another_picture_is_told_of()
    {
        static byte[] With(string address, string text = "Scan here") => Assert.IsType<DocxResult.Done>(new Document { Font = Fonts.Liberation.Sans, Body = [text, new QrCode(address)] }.ToDocx()).Bytes;
        var older = With("https://example.org/a");
        Assert.Contains("picture", Assert.Single(Compared(older, With("https://example.org/b")).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(older, With("https://example.org/a", "Scan this")).Notices);
        // Where the words around a picture are all others, it stays with them.
        static string In(string text, string id) => $"<w:p>{R(text)}<w:r><w:sym w:font=\"Wingdings\" w:char=\"{id}\"/></w:r></w:p>";
        Assert.Equal(new WordEdit.Replace(2, "Quite other words") { IsExact = true }, Assert.Single(Agree(Made(P("One.") + In("Signed here", "F0FE") + P("End.")), Made(P("One.") + In("Quite other words", "F0FE") + P("End."))).Edits));
    }

    [Fact]
    public void Paragraphs_that_are_one_already_are_compared_as_one()
    {
        var older = Made(P("The tenant pays ", Ends) + P("within 30 days.") + P("End."));
        Assert.Empty(Agree(older, older).Edits);
        Assert.Empty(Agree(older, Made(P("The tenant pays within 30 days.") + P("End."))).Edits);
        Assert.Equal(new WordEdit.Replace(2, "within 14 days.") { IsExact = true }, Assert.Single(Agree(older, Made(P("The tenant pays within 14 days.") + P("End."))).Edits));
        Assert.Equal(new WordEdit.Replace(1, "The landlord pays ") { IsExact = true }, Assert.Single(Agree(older, Made(P("The landlord pays within 30 days.") + P("End."))).Edits));
        // Two again in the other file, or gone.
        Agree(older, Made(P("The tenant pays ") + P("within 30 days.") + P("End.")));
        Agree(older, Made(P("End.")));
        Agree(older, Made(P("New.") + P("The tenant pays within 30 days.") + P("New as well.") + P("End.")));
        Agree(Made(P("red", Ends) + P("blue") + P("End.")), Made(P("red") + P("blue") + P("End.")));
    }

    [Fact]
    public void A_box_that_is_taken_out_says_nothing_any_more()
    {
        var box = $"<w:r><w:pict><v:shape xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:textbox><w:txbxContent>{P("Withdrawn")}</w:txbxContent></v:textbox></v:shape></w:pict></w:r>";
        var file = Open(Made($"<w:p>{R("Text")}<w:del w:id=\"1\" w:author=\"Other\">{box}</w:del></w:p>"));
        Assert.Equal("", file.Paragraphs.Single(one => one.Place == WordPlace.TextBox).Text);
        Assert.Equal("Withdrawn", Assert.Single(file.Changes).Text);
        Assert.Equal("Withdrawn", Open(Made($"<w:p>{R("Text")}{box}</w:p>")).Paragraphs[1].Text);
    }

    /// <summary>What Word shows of it depends on names that stand at the beginning of the file, far from the paragraph.</summary>
    [Fact]
    public void Names_from_the_beginning_of_the_file_count_in_a_paragraph_that_changes()
    {
        var file = Made($"<w:p><mc:AlternateContent><mc:Choice Requires=\"w14\">{R("LONG")}</mc:Choice><mc:Fallback>{R("X")}</mc:Fallback></mc:AlternateContent>{R(" abcdef")}</w:p>");
        file = Replaced(file, "<w:document ", "<w:document xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" ");
        Assert.Equal("LONG abcdef", Open(file).Paragraphs[0].Text);
        foreach (var (old, now) in new[] { ("abc", "LONG ZZZdef"), ("def", "LONG abcZZZ") })
        {
            var made = Bytes(file, new WordEdit.Replace(1, "ZZZ") { Old = old });
            Assert.Equal(now, Open(made).Paragraphs[0].Text);
            Assert.Equal(1, Entry(made, "word/document.xml").Split("xmlns:w14").Length - 1);
        }
    }

    [Fact]
    public void A_comment_on_words_that_somebody_has_put_in_is_about_these_words()
    {
        var file = Made($"<w:p>{R("We ")}<w:ins w:id=\"5\" w:author=\"Other\">{R("pay 100 now")}</w:ins>{R(" and later.")}</w:p>");
        var made = Bytes(file, new WordEdit.Remark(1, "Check.") { Quote = "100" });
        Assert.Equal("100", Assert.Single(Open(made).Comments).Quote);
        Assert.Equal("pay 100 now", Assert.Single(Open(made).Changes).Text); // still one change, by the same hand
        Assert.Equal(Decided(file, false), Decided(made, false));
        Assert.Equal(Decided(file, true), Decided(made, true));
        Assert.Equal("pay 100 now", Assert.Single(Revised(file, new WordEdit.Remark(1, "Check.") { Quote = "pay 100 now" }).Comments).Quote);
        Assert.Equal("We pay", Assert.Single(Revised(file, new WordEdit.Remark(1, "Check.") { Quote = "We pay" }).Comments).Quote);
    }

    [Fact]
    public void A_tab_that_became_a_space_is_a_change_of_its_own()
    {
        var older = Made($"<w:p>{R("A")}<w:r><w:tab/></w:r>{R("B C D")}</w:p>");
        Assert.Equal("A B C E", Revised(older, [.. Compared(older, Made(P("A B C E"))).Edits]).Paragraphs[0].Text);
        // Of a model, which writes only plain spaces, nobody thinks that it meant that.
        Assert.Equal("A\tB C E", Revised(older, new WordEdit.Replace(1, "A B C E")).Paragraphs[0].Text);
    }

    [Fact]
    public void A_file_in_no_vocabulary_of_Word_is_none()
    {
        var file = Replaced(Made(P("Word")), null, "<document><body><p><r><t>Word</t></r></p></body></document>");
        Assert.Equal(WordRejection.Damaged, Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(file)).Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_change_of_no_kind_is_not_passed_over(string type)
    {
        var file = Open(Made(P("We pay 100.")));
        var wrong = Assert.IsType<WordJsonResult.Rejected>(WordJson.Read(Edits(new { type, paragraph = 1, old = "pay", @new = "owe" }, new { type = "words", paragraph = 1, old = "100", @new = "200" }), file));
        Assert.Equal("$.edits[0].type", Assert.Single(wrong.Problems).Path);
    }

    [Fact]
    public void A_backslash_is_no_end_of_a_line()
    {
        var plain = WordJson.Numbered(Open(Made(P(@"C:\new\test"))));
        Assert.StartsWith("[1] C:\\new\\test\n~ a backslash", plain, StringComparison.Ordinal);
        Assert.Equal("[1] C:\\new\\test\n", WordJson.Numbered(Open(Made($"<w:p>{R("C:")}<w:r><w:br/></w:r>{R("ew")}<w:r><w:tab/></w:r>{R("est")}</w:p>"))));
        Assert.StartsWith("[1] \\n⏎x\n", WordJson.Numbered(Open(Made($"<w:p>{R("\\n")}<w:r><w:br/></w:r>{R("x")}</w:p>"))), StringComparison.Ordinal);
    }

    [Fact]
    public void Many_new_rows_take_little_time()
    {
        static byte[] With(int rows) => Made("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid>" + string.Concat(Enumerable.Range(1, rows).Select(i => $"<w:tr><w:tc><w:tcPr/>{P($"Item {i}")}</w:tc></w:tr>")) + "</w:tbl>" + P("End."));
        var (older, newer) = (Open(With(4000)), Open(With(8000)));
        var watch = Stopwatch.StartNew();
        Assert.Equal(4000, older.ChangesTo(newer).Edits.Count);
        Assert.True(watch.Elapsed < Printing.Patience(10), $"It took {watch.Elapsed}.");
    }

    /// <summary>Word opens no file with the mark of a comment in one of these controls, nor with a second paragraph in one.</summary>
    [Theory]
    [InlineData("text")]
    [InlineData("date")]
    [InlineData("dropDownList")]
    [InlineData("comboBox")]
    public void A_control_for_one_thing_takes_neither_a_comment_nor_a_second_paragraph(string kind)
    {
        string Control(string inner) => $"<w:sdt><w:sdtPr><w:{kind}/></w:sdtPr><w:sdtContent>{inner}</w:sdtContent></w:sdt>";
        // In a line the mark stands behind the control, and the words it is about are still those inside.
        var line = Made($"<w:p>{R("Tenant: ")}{Control(R("A. Name"))}{R(" signs.")}</w:p>");
        var made = Bytes(line, new WordEdit.Remark(1, "Who?") { Quote = "A. Name" });
        Assert.Equal("A. Name", Assert.Single(Open(made).Comments).Quote);
        Assert.Empty(XElement.Parse(Entry(made, "word/document.xml")).Descendants(W + "sdt").Descendants(W + "commentReference"));
        // Where it holds the whole paragraph, there is no place for the mark.
        foreach (var body in new[] { Control(P("A. Name")) + P("End."), Cells(Control(P("A. Name")), P("x")) + P("End."), $"<w:tbl><w:tblPr/><w:tblGrid/><w:tr>{Control($"<w:tc><w:tcPr/>{P("A. Name")}</w:tc>")}</w:tr></w:tbl>" + P("End.") })
        {
            var file = Made(body);
            Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Remark(1, "Who?"))).Kind);
            Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Insert(1, "B. Name"))).Kind);
            Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(file, new WordEdit.Insert(1, "B. Name") { Before = true })).Kind);
        }
        if (kind != "text") return;
        Assert.Equal(WordProblemKind.Locked, Assert.Single(Problems(Made(Control(P("A. Name")) + P("End.")), new WordEdit.Replace(1, "B. Name") { Comment = "Who?" })).Kind);
        // A row that goes has its comment in another cell.
        var row = Made("<w:tbl><w:tblPr/><w:tblGrid/><w:tr><w:tc><w:tcPr/>" + Control(P("A. Name")) + "</w:tc><w:tc><w:tcPr/>" + P("x") + "</w:tc></w:tr><w:tr><w:tc><w:tcPr/>" + P("y") + "</w:tc><w:tc><w:tcPr/>" + P("z") + "</w:tc></w:tr></w:tbl>" + P("End."));
        made = Bytes(row, new WordEdit.DeleteRow(1) { Comment = "Why?" });
        Assert.Empty(XElement.Parse(Entry(made, "word/document.xml")).Descendants(W + "sdt").Descendants(W + "commentReference"));
        Assert.Equal(2, Assert.Single(Open(made).Comments).Paragraph);
    }

    [Fact]
    public void Signs_above_a_word_go_with_it()
    {
        var file = Made($"<w:p>{R("Read ")}<w:r><w:ruby><w:rubyPr><w:rubyAlign w:val=\"center\"/><w:hps w:val=\"10\"/><w:hpsRaise w:val=\"18\"/><w:hpsBaseText w:val=\"21\"/><w:lid w:val=\"ja-JP\"/></w:rubyPr><w:rt>{R("above")}</w:rt><w:rubyBase>{R("word")}</w:rubyBase></w:ruby></w:r>{R(" here.")}</w:p>" + P("End."));
        var deleted = XElement.Parse(Entry(Bytes(file, new WordEdit.Delete(1)), "word/document.xml")).Descendants(W + "ruby").Single();
        Assert.Empty(deleted.Descendants(W + "t"));
        Assert.Equal(["above", "word"], deleted.Descendants(W + "delText").Select(one => one.Value));
    }

    [Fact]
    public async Task Words_that_were_moved_away_are_known_to_every_thread()
    {
        var bytes = Made("<w:p>" + R("One.") + "<w:moveFromRangeStart w:id=\"7\" w:author=\"Other\" w:name=\"move1\"/></w:p>" + string.Concat(Enumerable.Range(0, 3000).Select(_ => P("Between."))) + "<w:p><w:moveFromRangeEnd w:id=\"7\"/>" + R("Last.") + "</w:p>");
        for (var round = 0; round < 20; round++)
        {
            var file = Open(bytes);
            var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => file.Check([new WordEdit.Insert(1, "New.")]).Count)));
            Assert.All(all, count => Assert.Equal(1, count));
        }
    }

    [Fact]
    public void The_tool_refuses_a_name_that_no_file_can_have()
    {
        var folder = Directory.CreateTempSubdirectory("druk").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "a.docx"), Made(P("We pay 100.")));
            foreach (var author in new[] { "X\uFFFF", "X\ud800", "X\n", "\ud83d\ude00\u0001" }) Assert.False(Wording.Revise(new(folder, true), "a.docx", "b.docx", Edits(new { type = "words", paragraph = 1, old = "100", @new = "200" }), author, false).Done);
            Assert.True(Wording.Revise(new(folder, true), "a.docx", "b.docx", Edits(new { type = "words", paragraph = 1, old = "100", @new = "200" }), "Zoë 😀", false).Done);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private const string Symbol = "<w:r><w:sym w:font=\"Wingdings\" w:char=\"F0FE\"/></w:r>";

    [Fact]
    public void Hidden_words_in_a_new_paragraph_are_told_of()
    {
        var hidden = $"<w:p>{R("You must ")}{R("not ", "<w:vanish/>")}{R("pay.")}</w:p>";
        Assert.Contains("would see them: 'not '", Assert.Single(Compared(Made(P("Start.") + P("End.")), Made(P("Start.") + hidden + P("End."))).Notices), StringComparison.Ordinal);
        var row = Cells(P("Fee"), P("10"));
        var other = row.Replace("</w:tbl>", $"<w:tr><w:tc><w:tcPr/>{P("Tax")}</w:tc><w:tc><w:tcPr/><w:p>{R("100", "<w:vanish/>")}</w:p></w:tc></w:tr></w:tbl>", StringComparison.Ordinal);
        var comparison = Compared(Made(row + P("End.")), Made(other + P("End.")));
        Assert.IsType<WordEdit.InsertRow>(Assert.Single(comparison.Edits));
        Assert.Contains("would see them: '100'", Assert.Single(comparison.Notices), StringComparison.Ordinal);
    }

    [Fact]
    public void A_mark_that_goes_or_stays_while_the_words_around_it_change_is_told_of()
    {
        const string Mark = "<w:r><w:footnoteReference w:id=\"1\"/></w:r>";
        static byte[] With(string inner) => Made($"<w:p>{inner}</w:p>", footnotes: $"<w:footnote w:id=\"1\">{P("Excludes tax.")}</w:footnote>");
        // All of these words are others, so nobody can tell by them where the mark was.
        Assert.NotEmpty(Compared(With(R("Owner") + Mark), With(Mark + R("Tenant"))).Notices);
        // What counts is the file with the changes in it.
        var (older, newer) = (With(R("A") + Mark + R("B")), With(R("X") + Mark + R("Y")));
        var comparison = Compared(older, newer);
        var made = Revised(older, [.. comparison.Edits]);
        var isThere = Seen(made).Contains("X[1]Y", StringComparison.Ordinal);
        Assert.Equal(isThere, comparison.Notices.Count == 0);
        Assert.Empty(Compared(With(R("The owner pays") + Mark + R(" the tax.")), With(R("The tenant pays") + Mark + R(" the tax."))).Notices);

        static string Seen(WordFile file) => string.Concat(file.Document.Root.Descendants().Where(one => !one.Ancestors(W + "del").Any()).Select(one => one.Name == W + "t" ? one.Value : one.Name == W + "footnoteReference" ? "[1]" : ""));
    }

    [Fact]
    public void Something_new_that_is_no_text_is_told_of()
    {
        var comparison = Compared(Made(P("Start.") + P("End.")), Made(P("Start.") + $"<w:p>{Symbol}</w:p>" + P("End.")));
        Assert.Empty(comparison.Edits); // and there is no empty paragraph in its place
        Assert.Contains("Behind paragraph 1", Assert.Single(comparison.Notices), StringComparison.Ordinal);
        comparison = Compared(Made(P("Start.") + P("End.")), Made(P("Start.") + $"<w:p>{R("Yes ")}{Symbol}</w:p>" + P("End.")));
        Assert.Equal("Yes ", Assert.IsType<WordEdit.Insert>(Assert.Single(comparison.Edits)).Text);
        Assert.Contains("no text", Assert.Single(comparison.Notices), StringComparison.Ordinal);
        // An empty paragraph is only that.
        comparison = Compared(Made(P("Start.") + P("End.")), Made(P("Start.") + "<w:p/>" + P("End.")));
        Assert.Single(comparison.Edits);
        Assert.Empty(comparison.Notices);
    }

    [Fact]
    public void Another_number_before_a_picture_is_told_of()
    {
        static byte[] With(int start) => Made($"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr>{Symbol}</w:p>" + P("End."), Numbering.Replace("<w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"§ %1\"/>", $"<w:start w:val=\"{start}\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"§ %1\"/>", StringComparison.Ordinal));
        Assert.Contains("has '§ 1' here and '§ 7' there", Assert.Single(Compared(With(1), With(7)).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(With(7), With(7)).Notices);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(12)]
    [InlineData(400)]
    public void All_changes_that_are_given_can_be_made(int count)
    {
        // Behind a paragraph whose end is marked there is no place for any of them.
        var older = Made(P("Start.", "<w:rPr><w:ins w:id=\"9\" w:author=\"Other\"/></w:rPr>"));
        var comparison = Compared(older, Made(P("Start.") + string.Concat(Enumerable.Range(1, count).Select(i => P($"Added {i}.")))));
        Assert.Empty(Open(older).Check(comparison.Edits));
        Assert.True(comparison.Edits.Count == count || comparison.Notices.Count > 0);
        Assert.InRange(comparison.Notices.Count, 0, 101);
    }

    [Fact]
    public void A_change_may_have_two_reasons_against_it()
    {
        static string Bound(string text) => $"<w:p><w:sdt><w:sdtPr><w:dataBinding w:xpath=\"/a\" w:storeItemID=\"{{0}}\"/></w:sdtPr><w:sdtContent>{R(text)}</w:sdtContent></w:sdt></w:p>";
        var older = Made(Table("a|b|c").Replace("</w:tbl>", $"<w:tr><w:tc><w:tcPr/>{Bound("One")}</w:tc><w:tc><w:tcPr/>{Bound("Two")}</w:tc><w:tc><w:tcPr/>{P("x")}</w:tc></w:tr></w:tbl>", StringComparison.Ordinal) + P("End."));
        Assert.Equal(2, Open(older).Check([new WordEdit.DeleteRow(4)]).Count);
        var comparison = Compared(older, Made(Table("a|b|c") + P("End.")));
        Assert.Empty(comparison.Edits);
        Assert.Contains("cannot be taken out as a change", Assert.Single(comparison.Notices), StringComparison.Ordinal);
    }

    [Fact]
    public void A_damaged_list_of_pictures_is_a_notice()
    {
        var drawing = "<w:p><w:r><w:drawing><a:blip xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" r:embed=\"x\"/></w:drawing></w:r></w:p>";
        var file = Made(P("Start.") + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"h\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"/></w:sectPr>", links: "<Relationship Id=\"h\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/header\" Target=\"header.xml\"/>");
        using var made = new MemoryStream();
        made.Write(file);
        using (var zip = new ZipArchive(made, ZipArchiveMode.Update, true))
            foreach (var (name, text) in new[] { ("word/header.xml", $"<w:hdr xmlns:w=\"{W}\">{drawing}{drawing}</w:hdr>"), ("word/_rels/header.xml.rels", "<broken") })
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        var comparison = Compared(made.ToArray(), made.ToArray());
        Assert.Empty(comparison.Edits);
        Assert.Contains("Some pictures could not be compared", Assert.Single(comparison.Notices), StringComparison.Ordinal);
    }
}
