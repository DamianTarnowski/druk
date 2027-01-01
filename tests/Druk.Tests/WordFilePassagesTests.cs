namespace Druk.Tests;

public sealed partial class WordFileTests
{
    private const string Lists = """<w:abstractNum w:abstractNumId="0"><w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/></w:lvl><w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%2."/></w:lvl></w:abstractNum><w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num>""";

    private static string Long(string word, int letters) => string.Concat(Enumerable.Repeat(word + " ", letters / (word.Length + 1))).TrimEnd() + ".";

    [Fact]
    public void A_contract_is_cut_at_its_clauses()
    {
        var body = P("Lease of 1 March 2026") + P("§ 1") + P("Premises") + Item(Long("room", 90)) + Item(Long("floor", 90)) + P("§ 2") + P("Rent") + Item(Long("rent", 90)) + Item(Long("late", 60), 1) + Item(Long("fee", 120), 1);
        var file = Open(Made(body, numbering: Lists));
        var its = file.ToPassages(260, new() { Markdown = true });
        Assert.Equal(["Lease of 1 March 2026\n\n§ 1\n\nPremises\n\n1. " + Long("room", 90) + "\n2. " + Long("floor", 90), "§ 2\n\nRent\n\n3. " + Long("rent", 90) + "\n   1. " + Long("late", 60), "2. " + Long("fee", 120)], its.Select(one => one.Text));
        Assert.Equal([(1, 5), (6, 9), (10, 10)], its.Select(one => (one.First, one.Last)));
        // What goes on says under which clause, with the name that stands in the line under its number.
        Assert.Equal([[], [], ["§ 2 Rent"]], its.Select(one => one.Above));
        // All in one, and the same text then.
        Assert.Equal(file.ToText(), Assert.Single(file.ToPassages()).Text);
        Assert.Empty(Open(Made(P(""))).ToPassages());
        Assert.Throws<ArgumentOutOfRangeException>(() => file.ToPassages(199));
    }

    [Fact]
    public void Rows_and_notes_go_with_what_they_besizeto()
    {
        static string Table(int rows) => "<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid>" + string.Concat(Enumerable.Range(0, rows + 1).Select(row => $"<w:tr><w:tc>{P(row == 0 ? "Month" : $"Month {row}")}</w:tc><w:tc>{P(row == 0 ? "Amount" : $"{row}00.00")}</w:tc></w:tr>")) + "</w:tbl>";
        var its = Open(Made(Table(30))).ToPassages(200, new() { Markdown = true });
        Assert.InRange(its.Count, 4, 8);
        Assert.All(its, one => Assert.StartsWith("| Month | Amount |\n|---|---|\n| Month ", one.Text, StringComparison.Ordinal));
        Assert.Equal(30, its.Sum(one => one.Text.Split('\n').Length - 2));
        Assert.All(Open(Made(Table(30))).ToPassages(200), one => Assert.StartsWith("Month | Amount\nMonth ", one.Text, StringComparison.Ordinal));
        // The first row does not stand at the end of a passage, without any of the others.
        for (var length = 100; length < 200; length += 5) Assert.DoesNotContain(Open(Made(P(Long("rent", length)) + Table(30))).ToPassages(200), one => one.Text.EndsWith("Month | Amount", StringComparison.Ordinal));

        // Also a first row of which a passage has hardly room for two, since without it nobody knows what 30 is.
        var prices = string.Concat(Enumerable.Range(1, 9).Select(row => $"<w:tr><w:tc>{P($"Parking space {row}")}</w:tc><w:tc>{P("30")}</w:tc></w:tr>"));
        var schedule = Open(Made($"<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc>{P("Service")}</w:tc><w:tc>{P("Total price in EUR per calendar month")}</w:tc></w:tr>{prices}</w:tbl>")).ToPassages(200, new() { Markdown = true });
        Assert.All(schedule, one => Assert.StartsWith("| Service | Total price in EUR per calendar month |\n|---|---|\n| Parking", one.Text, StringComparison.Ordinal));

        const string Note = "<w:r><w:footnoteReference w:id=\"1\"/></w:r>";
        var file = Open(Made(P(Long("before", 150)) + Runs(R("Net of tax"), Note, R(".")) + P(Long("after", 150)), footnotes: $"<w:footnote w:id=\"1\">{P("At 23%.")}</w:footnote>"));
        var three = file.ToPassages(200);
        Assert.Equal("Net of tax[^1].\n[^1]: At 23%.", Assert.Single(three, one => one.Text.Contains("[^1]", StringComparison.Ordinal)).Text.Split("before.\n")[^1]);
        // Also where the paragraph itself is cut: a sentence more or less, and the note is where its mark is.
        var rent = Open(Made(Runs(R(Long("before", 100) + " Rent excludes utilities"), Note, R(". " + string.Join(' ', Enumerable.Range(1, 9).Select(one => $"Payment number {one} is due.")))), footnotes: $"<w:footnote w:id=\"1\">{P("Water is included in the rent, and heating is not.")}</w:footnote>"));
        var cut = rent.ToPassages(200);
        Assert.Contains("utilities[^1].", cut[0].Text, StringComparison.Ordinal);
        Assert.EndsWith("\n[^1]: Water is included in the rent, and heating is not.", cut[0].Text, StringComparison.Ordinal);
        Assert.All(cut, one => Assert.InRange(one.Text.Length, 20, 200));
        Assert.DoesNotContain("[^1]", string.Concat(cut.Skip(1).Select(one => one.Text)), StringComparison.Ordinal);
        // Two notes that would leave no room for words do not get all of it.
        var two = Open(Made(Runs(R("Rent"), Note, R(" and fee"), Note.Replace("\"1\"", "\"2\"", StringComparison.Ordinal), R(" are due. " + Long("after", 300))), footnotes: $"<w:footnote w:id=\"1\">{P(Long("one", 80))}</w:footnote><w:footnote w:id=\"2\">{P(Long("two", 80))}</w:footnote>")).ToPassages(200);
        Assert.StartsWith("Rent[^1] and fee[^2] are due.", two[0].Text, StringComparison.Ordinal);
        Assert.All(two, one => Assert.InRange(one.Text.Length, 40, 200));
        // And no mark is torn from its word, also where somebody has put a space between them.
        for (var length = 150; length < 200; length++)
            Assert.DoesNotContain(Open(Made(Runs(R(Long("before", length) + " utilities "), Note, R(" " + Long("after", 90))), footnotes: $"<w:footnote w:id=\"1\">{P("Water.")}</w:footnote>")).ToPassages(200), one => one.Text.StartsWith("[^1] ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_sentence_that_begins_with_a_reference_is_no_heading()
    {
        var its = Open(Made(P("§ 5") + P("Charges") + P("§ 2 of this agreement applies to any outstanding charges.") + P(Long("rent", 900)))).ToPassages(400);
        Assert.True(its.Count > 2);
        Assert.All(its.Skip(1), one => Assert.Equal(["§ 5 Charges"], one.Above));
    }

    [Fact]
    public void What_is_typed_behind_the_sign_of_a_clause_says_whether_it_is_one()
    {
        static IReadOnlyList<string> Above(params string[] lines) => Open(Made(string.Concat(lines.Select(one => P(one))) + P(Long("rent", 900)))).ToPassages(400)[^1].Above;
        Assert.Equal(["§ 2 Termination:"], Above("§ 1 Rent", "§ 2 Termination:"));
        Assert.Equal(["§ 2 Termination."], Above("§ 1 Rent", "§ 2 Termination."));
        Assert.Equal(["§ 2 The tenant may leave at any time."], Above("§ 1 Rent", "§ 2 The tenant may leave at any time."));
        Assert.Equal(["§ 5 Rent"], Above("§ 5 Rent", "§ 2 of this agreement applies."));
        Assert.Equal(["§ 5 Rent"], Above("§ 5 Rent", "§ 2 Umowy nie ma tu zastosowania."));
        // Also when it is the first one, or the one that would come next.
        foreach (var refers in new[] { "§ 1 Umowy nie ma tu zastosowania.", "§ 6 Umowy z wykonawcą nie ma tu zastosowania.", "§ 6 Umowy Strony zmieniają w ten sposób, że otrzymuje on nowe brzmienie.", "§ 6 Umowy otrzymuje następujące brzmienie.", "§ 6 Umowy nie może stanowić podstawy roszczeń.", "§ 6 Umowy nie stosuje się.", "§ 6 Regulaminu stosuje się odpowiednio.", "§ 1 Abs. 2 gilt nicht." }) Assert.Equal(["§ 5 Rent"], Above("§ 5 Rent", refers));
        foreach (var clause in new[] { "§ 6 Umowy ramowe zawiera się na piśmie.", "§ 6 Umowy nie mogą być zmieniane ustnie.", "§ 6 Umowy są jawne dla obu stron.",
            "§ 6 Umowy z podwykonawcami wymagają uprzedniej pisemnej zgody zamawiającego.", "§ 6 Umowy o pracę zawiera się na piśmie.", "§ 6 Umowy najmu nie mogą być zmieniane ustnie.",
            "§ 6 Umowy nie tracą ważności z chwilą zmiany właściciela.", "§ 6 Umowy nie wiążą następców.", "§ 6 Umowy nie stanowią podstawy roszczeń." }) Assert.Equal([clause], Above("§ 5 Rent", clause));
    }

    [Fact]
    public void The_note_of_a_first_row_goes_with_every_part_of_a_long_one()
    {
        static string Row(params string[] cells) => $"<w:tr>{string.Concat(cells.Select(one => $"<w:tc>{one}</w:tc>"))}</w:tr>";
        var price = $"<w:p>{R("EUR")}<w:r><w:footnoteReference w:id=\"1\"/></w:r></w:p>";
        var file = Open(Made($"<w:tbl><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid>{Row(P("Service"), price, P("Scope"))}{Row(P("Hosting"), P("20"), P("All."))}{Row(P("Support"), P("90"), P(Long("help", 1500)))}</w:tbl>{P("End.")}", footnotes: $"<w:footnote w:id=\"1\">{P("Per user, without the fee of EUR 700.")}</w:footnote>"));
        foreach (var isMarkdown in new[] { false, true })
        {
            var made = file.ToPassages(500, new() { Markdown = isMarkdown }).Where(one => one.Text.Contains("Support", StringComparison.Ordinal)).ToList();
            Assert.True(made.Count > 2);
            Assert.All(made, one => Assert.Contains("[^1]: Per user, without the fee of EUR 700.", one.Text, StringComparison.Ordinal));
            Assert.All(made, one => Assert.InRange(one.Text.Length, 1, 500));
        }
    }

    [Fact]
    public void The_note_of_a_first_row_is_said_with_it_every_time()
    {
        var rows = string.Concat(Enumerable.Range(1, 30).Select(i => $"<w:tr><w:tc>{P($"Service {i}")}</w:tc><w:tc>{P($"{i * 10}")}</w:tc></w:tr>"));
        var first = $"<w:tr><w:tc>{P("Service")}</w:tc><w:tc><w:p>{R("EUR")}<w:r><w:footnoteReference w:id=\"1\"/></w:r></w:p></w:tc></w:tr>";
        var file = Open(Made($"<w:tbl><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid>{first}{rows}</w:tbl>{P("End.")}", footnotes: $"<w:footnote w:id=\"1\">{P("Per user, without tax.")}</w:footnote>"));
        foreach (var isMarkdown in new[] { false, true })
        {
            var made = file.ToPassages(200, new() { Markdown = isMarkdown }).Where(one => one.Text.Contains("Service ", StringComparison.Ordinal)).ToList();
            Assert.True(made.Count > 2);
            Assert.All(made, one => Assert.Contains("[^1]: Per user, without tax.", one.Text, StringComparison.Ordinal));
            Assert.All(made, one => Assert.InRange(one.Text.Length, 1, 200));
            Assert.Equal(30, made.Sum(one => System.Text.RegularExpressions.Regex.Count(one.Text, @"Service \d+")));
        }
    }

    [Fact]
    public void A_long_row_keeps_its_columns()
    {
        static string Cell(string inner) => $"<w:tc>{inner}</w:tc>";
        var scope = string.Join(' ', Enumerable.Range(1, 14).Select(one => $"Work number {one} | is done."));
        var table = $"<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>{Cell(P("Service"))}{Cell(P("Scope"))}{Cell(P("Price"))}</w:tr><w:tr>{Cell(P("Cleaning"))}{Cell(P("Daily"))}{Cell(P("300"))}</w:tr><w:tr>{Cell(P("Maintenance"))}{Cell(P(scope))}{Cell(P("700"))}</w:tr></w:tbl>";
        var file = Open(Made(table));
        foreach (var isMarkdown in new[] { true, false })
        {
            var its = file.ToPassages(200, new() { Markdown = isMarkdown });
            Assert.All(its, one => Assert.InRange(one.Text.Length, 20, 200));
            Assert.All(its, one => Assert.StartsWith(isMarkdown ? "| Service | Scope | Price |\n|---|---|---|\n| " : "Service | Scope | Price\n", one.Text, StringComparison.Ordinal));
            if (isMarkdown) Assert.All(its, one => Assert.All(one.Text.Split('\n'), row => Assert.Equal(4, row.Replace("\\|", "", StringComparison.Ordinal).Count(sign => sign == '|'))));
            Assert.Contains("| 700", its[^1].Text, StringComparison.Ordinal);
            Assert.Equal((7, 9), (its[^1].First, its[^1].Last));
            if (isMarkdown) Assert.All(its.Skip(1), one => Assert.Contains("| Maintenance | ", one.Text, StringComparison.Ordinal)); // what the row is about
            Assert.Equal(14, its.Sum(one => one.Text.Split("Work number").Length - 1));
        }
        // A note of a row takes room as well, and does not make a plain text of it. In all lengths, since each may be the one that just does not fit.
        const string Note = "<w:r><w:footnoteReference w:id=\"1\"/></w:r>";
        for (var length = 20; length < 260; length += 3)
            foreach (var (size, behind) in new[] { (20, 0), (60, 1), (150, 2) })
            {
                string With(int column, string text) => Cell(Runs(R(text), behind == column ? Note : ""));
                var priced = Open(Made($"<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>{Cell(P("Service"))}{Cell(P("Scope"))}{Cell(P("EUR"))}</w:tr><w:tr>{With(0, "Cleaning")}{With(1, Long("daily", length))}{With(2, "700")}</w:tr></w:tbl>", footnotes: $"<w:footnote w:id=\"1\">{P(Long("net", size))}</w:footnote>")).ToPassages(200, new() { Markdown = true });
                Assert.All(priced, one => Assert.InRange(one.Text.Length, 20, 200));
                Assert.All(priced.Where(one => !one.Text.StartsWith("[^1]", StringComparison.Ordinal)), one => Assert.StartsWith("| Service | Scope | EUR |\n|---|---|---|\n| Cleaning", one.Text, StringComparison.Ordinal));
                Assert.Single(priced, one => one.Text.Split("\n\n")[0].Split('\n')[^1] is ['|', .., '|'] row && row.Replace("[^1]", "", StringComparison.Ordinal).EndsWith(" | 700 |", StringComparison.Ordinal));
                if (size >= 100) continue;
                // It is there where its mark comes first, and again with a cell that is said again, if there is room.
                Assert.Contains("\n[^1]: ", priced.First(one => one.Text.Contains("[^1]", StringComparison.Ordinal)).Text, StringComparison.Ordinal);
                Assert.All(priced.Where(one => one.Text.Contains("[^1]: ", StringComparison.Ordinal)), one => Assert.Contains("[^1]", one.Text.Split("\n\n")[0], StringComparison.Ordinal));
            }
        // Where a cell goes over two columns, the next one still stands under its own.
        var merged = $"<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>{Cell(P("Item"))}{Cell(P("EUR once"))}{Cell(Runs(R("EUR/month"), Note))}</w:tr><w:tr><w:tc><w:tcPr><w:gridSpan w:val=\"2\"/></w:tcPr>{P("Maintenance")}</w:tc>{Cell(P("700"))}</w:tr>{string.Concat(Enumerable.Range(1, 9).Select(one => $"<w:tr>{Cell(P($"Service {one}"))}{Cell(P(""))}{Cell(P("30"))}</w:tr>"))}</w:tbl>";
        var tariff = Open(Made(merged, footnotes: $"<w:footnote w:id=\"1\">{P("Without VAT.")}</w:footnote>"));
        Assert.StartsWith("Item | EUR once | EUR/month[^1]\nMaintenance |  | 700\nService 1 |  | 30\n", tariff.ToText(), StringComparison.Ordinal);
        // And the note of the first row stands under it each time.
        foreach (var isMarkdown in new[] { true, false }) Assert.All(tariff.ToPassages(200, new() { Markdown = isMarkdown }), one => Assert.EndsWith("\n[^1]: Without VAT.", one.Text, StringComparison.Ordinal));
        // What ends with a backslash is a cell like any other, a line in the words is none between two cells, and a form with a long gap is no hundred of them.
        var scopes = string.Join(' ', Enumerable.Repeat("Copies go to the customer.", 9));
        string Row(params string[] cells) => $"<w:tr>{string.Concat(cells.Select(one => Cell(P(one))))}</w:tr>";
        var three = $"<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid>{Row("Item", "Terms", "Folder")}";
        var folder = Open(Made($"{three}{Row("Plan A | Premium", scopes, @"\\office\invoices\")}</w:tbl>")).ToPassages(200);
        Assert.All(folder, one => Assert.StartsWith("Item | Terms | Folder\nPlan A | Premium | Copies", one.Text, StringComparison.Ordinal));
        Assert.EndsWith(@" | \\office\invoices\", folder[^1].Text, StringComparison.Ordinal);
        var form = Open(Made($"{three}{Row("A12", "Signed at" + new string(' ', 250) + "on 1 March 2026.", "700")}</w:tbl>")).ToPassages(200, new() { Markdown = true });
        Assert.Equal(["| A12 | Signed at |  |", "| A12 | on 1 March 2026. | 700 |"], form.Select(one => one.Text.Split('\n')[^1]));
        // A first row that is as long, as in a contract in two languages, keeps its columns too.
        var both = Open(Made($"{three}{Row("x", "y", "z")}</w:tbl>".Replace(Row("Item", "Terms", "Folder"), Row("1.", scopes, scopes), StringComparison.Ordinal))).ToPassages(200, new() { Markdown = true });
        Assert.All(both, one => Assert.StartsWith("| | | |\n|---|---|---|\n| ", one.Text, StringComparison.Ordinal));
        var under = Open(Made(P("§ 1") + P("Copies") + $"{three}{Row("x", "y", "z")}</w:tbl>".Replace(Row("Item", "Terms", "Folder"), Row("Kopie", scopes, scopes), StringComparison.Ordinal))).ToPassages(200, new() { Markdown = true });
        Assert.StartsWith("§ 1\n\nCopies\n\n| | | |\n|---|---|---|\n| Kopie | Copies go to the customer.", under[0].Text, StringComparison.Ordinal);
        Assert.Equal((1, 5), (under[0].First, under[0].Last));
        Assert.All(under.Skip(1), one => Assert.StartsWith("| | | |\n|---|---|---|\n| ", one.Text, StringComparison.Ordinal));
        Assert.All(under.Skip(1), one => Assert.Equal("§ 1 Copies", Assert.Single(one.Above)));
    }

    [Fact]
    public void A_long_paragraph_is_cut_between_sentences_and_changes_stay_changes()
    {
        var sentences = string.Join(' ', Enumerable.Range(1, 40).Select(one => $"Sentence number {one} says a thing."));
        var its = Open(Made(P(sentences))).ToPassages(200);
        Assert.All(its, one => Assert.True(one.Text.Length <= 200 && one.Text.StartsWith("Sentence", StringComparison.Ordinal) && one.Text.EndsWith("thing.", StringComparison.Ordinal)));
        Assert.Equal(sentences, string.Join(' ', its.Select(one => one.Text)));
        // A dot behind a short word is no end, and neither is one before a digit or a small letter.
        var names = string.Join(' ', Enumerable.Repeat("The tenant is Nowak sp. z o.o. Kielce, ul. Lipowa 5, under art. 12 of the act and no. 7 of the list.", 8));
        Assert.All(Open(Made(P(names))).ToPassages(260), one => Assert.EndsWith("the list.", one.Text, StringComparison.Ordinal));
        // A heading is never alone when there is a text under it.
        var under = Open(Made(P("§ 7") + P("Payment") + P(sentences) + P("§ 8") + P("Law") + P("English law."))).ToPassages(200);
        Assert.StartsWith("§ 7\nPayment\nSentence number 1 says", under[0].Text, StringComparison.Ordinal);
        Assert.Equal(("§ 8\nLaw\nEnglish law.", 4, 6), (under[^1].Text, under[^1].First, under[^1].Last));
        Assert.Equal(("Sentence", "§ 7 Payment"), (under[1].Text[..8], Assert.Single(under[1].Above)));
        Assert.Equal((1, 3), (under[0].First, under[0].Last));
        Assert.All(under.Skip(1).SkipLast(1), one => Assert.Equal((3, 3), (one.First, one.Last)));
        Assert.All(under, one => Assert.InRange(one.Text.Length, 20, 200));
        // A paragraph that is struck out counts for itself, so it does not tear the heading from the one before it.
        var gone = Open(Made(P("§ 7") + P(Long("rent", 90)) + $"<w:p><w:pPr><w:rPr><w:del w:id=\"8\" w:author=\"Ada\"/></w:rPr></w:pPr><w:del w:id=\"9\" w:author=\"Ada\"><w:r><w:delText>{Long("late", 90)}</w:delText></w:r></w:del></w:p>" + P(Long("fee", 90)))).ToPassages(200, new() { Changes = true });
        Assert.Equal([(1, 2), (3, 4)], gone.Select(one => (one.First, one.Last)));
        // New words that go on in the next part are marked as new there too.
        var made = Open(Made(Runs(R("Old words. "), $"<w:ins w:id=\"5\" w:author=\"Ada\">{R(sentences)}</w:ins>"))).ToPassages(200, new() { Changes = true });
        Assert.StartsWith("Old words. {++Sentence", made[0].Text, StringComparison.Ordinal);
        Assert.All(made.Skip(1), one => Assert.StartsWith("{++Sentence", one.Text, StringComparison.Ordinal));
        Assert.All(made.SkipLast(1), one => Assert.EndsWith("thing.++}", one.Text, StringComparison.Ordinal));
        Assert.EndsWith("++}{>>Ada<<}", made[^1].Text, StringComparison.Ordinal);
        // A heading of which Word hides a part is one all the same, and says what is to be seen.
        static string Head(string inner) => $"<w:p><w:pPr><w:outlineLvl w:val=\"0\"/></w:pPr>{inner}</w:p>";
        var ends = Open(Made(Head(R("Rent")) + P(sentences) + Head(R("Termination") + "<w:r><w:rPr><w:vanish/></w:rPr><w:t xml:space=\"preserve\"> internal</w:t></w:r>") + P(sentences))).ToPassages(200);
        Assert.Equal(["Rent", "Termination"], ends.SelectMany(one => one.Above).Distinct());
        Assert.Empty(Assert.Single(ends, one => one.Text.StartsWith("Termination\n", StringComparison.Ordinal)).Above);
        // The numbers are those of paragraphs of which there is a word, whatever is empty, hidden or gone around them.
        var hides = $"<w:p/><w:p><w:r><w:rPr><w:vanish/></w:rPr><w:t>Ask Ada.</w:t></w:r></w:p>";
        var lost = $"<w:p><w:pPr><w:rPr><w:del w:id=\"8\" w:author=\"Ada\"/></w:rPr></w:pPr><w:del w:id=\"9\" w:author=\"Ada\"><w:r><w:delText>Old rent.</w:delText></w:r></w:del></w:p>";
        var parts = Open(Made(P(sentences) + hides + lost + P(sentences) + hides)).ToPassages(200);
        Assert.Equal([(1, 1), (5, 5)], parts.Select(one => (one.First, one.Last)).Distinct());
        // A row that is gone, with a word that is hidden, in a frame of one column.
        var hiding = "<w:r><w:rPr><w:vanish/></w:rPr><w:t>code</w:t></w:r>";
        var frame = Open(Made($"<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc>{P("Rent EUR 700.")}</w:tc></w:tr><w:tr><w:trPr><w:del w:id=\"7\" w:author=\"Ada\"/></w:trPr><w:tc>{Runs(R("Deposit EUR 500"), hiding)}</w:tc></w:tr></w:tbl>"));
        foreach (var options in new WordTextOptions[] { new(), new() { Changes = true, Comments = true }, new() { Markdown = true, Changes = true } })
            Assert.Equal(frame.ToText(options), Assert.Single(frame.ToPassages(200, options)).Text);
        // The name of a folder at the end of a change or a comment does not hide where that ends.
        var path = @"\\office\old\";
        var portal = Open(Made(Runs(R("Reports go to "), $"<w:del w:id=\"9\" w:author=\"Ada\"><w:r><w:delText>{path}</w:delText></w:r></w:del>", R(". The fee is EUR 700. " + sentences))));
        foreach (var isMarkdown in new[] { true, false })
        {
            var those = portal.ToPassages(200, new() { Markdown = isMarkdown, Changes = true });
            Assert.Contains(@"old\\--}{>>Ada<<}. The fee", those[0].Text, StringComparison.Ordinal);
            Assert.All(those.Skip(1), one => Assert.StartsWith("Sentence", one.Text, StringComparison.Ordinal));
        }
        // The headings of a box of text stand over what is in it, and not over what comes behind.
        static string Boxed(string inner) => $"<w:p>{R("The rent is due monthly.")}<w:r><w:pict><v:shape xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:textbox><w:txbxContent>{inner}</w:txbxContent></v:textbox></v:shape></w:pict></w:r></w:p>";
        var boxed = Open(Made(Head(R("Rent")) + Boxed(Head(R("Deposit")) + P(sentences)) + P(sentences) + Head(R("Law")) + P(sentences))).ToPassages(200);
        Assert.Equal(["", "Rent", "Rent > Deposit", "Rent", "", "Law"], boxed.Select(one => string.Join(" > ", one.Above)).Aggregate(new List<string>(), (all, one) => { if (all.Count == 0 || all[^1] != one) all.Add(one); return all; }));
        // A long gap is passed in one go.
        var gap = Open(Made(P("Signed at" + new string(' ', 30_000) + "on 1 March 2026."))).ToPassages(200);
        Assert.Equal(["Signed at", "on 1 March 2026."], gap.Select(one => one.Text));
        Assert.All(Open(Made(P(string.Concat(Enumerable.Repeat(@"yearly\ ", 60))))).ToPassages(200), one => Assert.EndsWith(@"yearly\", one.Text, StringComparison.Ordinal));
        for (var length = 150; length < 200; length++) Assert.EndsWith("March 2026.", Open(Made(P("Signed" + new string(' ', length) + "on 1 March 2026."))).ToPassages(200)[^1].Text, StringComparison.Ordinal);
        Assert.All(Enumerable.Range(150, 50), length => Assert.DoesNotContain(Open(Made(P("Signed" + new string(' ', length) + "internationally on that day."))).ToPassages(200), one => one.Text.Contains("intern", StringComparison.Ordinal) && !one.Text.Contains("internationally", StringComparison.Ordinal)));
        // No spaces at all, signs of two halves, and a word that is longer than all.
        foreach (var text in new[] { new string('x', 5000), string.Concat(Enumerable.Repeat("\U0001F600", 2500)), new string(' ', 300) + "x", string.Concat(Enumerable.Repeat("{++", 1500)) })
            foreach (var options in new WordTextOptions[] { new(), new() { Markdown = true, Changes = true } })
            {
                var many = Open(Made(P(text))).ToPassages(200, options);
                Assert.All(many, one => Assert.InRange(one.Text.Length, 1, 200));
                Assert.All(many, one => Assert.False(char.IsLowSurrogate(one.Text[0]) || char.IsHighSurrogate(one.Text[^1])));
                Assert.Equal(text.Trim().Count(one => one != ' '), string.Concat(many.Select(one => one.Text)).Count(one => one is not (' ' or '\\')));
            }
    }

    private const string Joins = "<w:pPr><w:rPr><w:del w:id=\"7\" w:author=\"Ada\"/></w:rPr></w:pPr>";

    [Fact]
    public void A_passage_names_only_the_paragraphs_whose_words_it_has()
    {
        // Two deadlines in paragraphs that are one, since the end of the first is marked as deleted. Who changes the second must not find the first.
        var (deposit, notice) = ("The deposit is paid back within 30 days. " + Long("deposit", 500).Trim(), " The notice period is 30 days. " + Long("notice", 500).Trim());
        foreach (var isMarkdown in new[] { false, true })
        foreach (var number in new[] { "", "7. " })
        {
            var file = Open(Made(P("Lease") + $"<w:p>{Joins}{R(number + deposit)}</w:p>{P(notice)}{P("End.")}"));
            var its = file.ToPassages(300, new() { Markdown = isMarkdown });
            Assert.All(its, one =>
            {
                var (first, last) = (one.Text.Contains("deposit", StringComparison.Ordinal), one.Text.Contains("notice", StringComparison.Ordinal));
                if (first || last) Assert.Equal((one.Text.StartsWith("Lease", StringComparison.Ordinal) ? 1 : first ? 2 : 3, one.Text.EndsWith("End.", StringComparison.Ordinal) ? 4 : last ? 3 : 2), (one.First, one.Last));
            });
            Assert.Contains(its, one => (one.First, one.Last) == (3, 3));
            Assert.Equal([(1, 4)], file.ToPassages(4000, new() { Markdown = isMarkdown }).Select(one => (one.First, one.Last)));
            // And where a passage has the end of one and the beginning of the other.
            Assert.Contains(Enumerable.Range(0, 20).SelectMany(step => file.ToPassages(300 + 20 * step, new() { Markdown = isMarkdown })), one => (one.First, one.Last) == (2, 3) && one.Text.Contains("deposit", StringComparison.Ordinal) && one.Text.Contains("notice", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_end_of_a_line_stays_where_two_paragraphs_become_one()
    {
        const string Break = "<w:r><w:br/></w:r>";
        foreach (var (first, second) in new[] { (Break, ""), ("", Break), (R(" ") + Break, ""), ("", R(" ") + Break), ($"{Break}</w:p><w:p>{Joins}", ""), ($"</w:p><w:p>{Joins}{Break}", "") })
        {
            var file = Open(Made($"<w:p>{Joins}{R("§ 4 Deposit EUR 500")}{first}</w:p><w:p>{second}{R("2 equal instalments")}</w:p>{P(Long("rent", 900))}"));
            Assert.StartsWith("§ 4 Deposit EUR 500\n2 equal instalments\n", file.ToText().Replace(" \n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
            var its = file.ToPassages(400);
            Assert.All(its.Skip(1), one => Assert.Equal("§ 4 Deposit EUR 500 2 equal instalments", string.Join(' ', Assert.Single(one.Above).Split(' ', StringSplitOptions.RemoveEmptyEntries))));
            Assert.DoesNotContain("5002", file.ToText(new() { Markdown = true }), StringComparison.Ordinal);
        }
        // Only what stands between words counts, and without any all is one.
        Assert.StartsWith("EUR 5002 equal\n", Open(Made($"<w:p>{Joins}{Break}{R("EUR 500")}</w:p><w:p>{R("2 equal")}{Break}</w:p>{P("End.")}")).ToText(), StringComparison.Ordinal);
        Assert.Contains("EUR 5002 equal |", Open(Made($"<w:tbl><w:tr><w:tc><w:p>{Joins}{R("EUR 500")}</w:p><w:p>{R("2 equal")}</w:p></w:tc><w:tc>{P("Rent")}</w:tc></w:tr></w:tbl>{P("End.")}")).ToText(new() { Markdown = true }), StringComparison.Ordinal);
        Assert.Contains("EUR 500<br>2 equal |", Open(Made($"<w:tbl><w:tr><w:tc><w:p>{Joins}{R("EUR 500")}{Break}</w:p><w:p>{R("2 equal")}</w:p></w:tc><w:tc>{P("Rent")}</w:tc></w:tr></w:tbl>{P("End.")}")).ToText(new() { Markdown = true }), StringComparison.Ordinal);
    }

    [Fact]
    public void A_paragraph_in_which_nobody_sees_a_word_is_no_part_of_a_passage()
    {
        foreach (var unseen in new[] { R(" "), "<w:r><w:tab/></w:r>", "<w:r><w:br/></w:r>", $"<w:r><w:rPr><w:vanish/></w:rPr><w:t>The deposit is paid back within 30 days.</w:t></w:r>{R(" ")}" })
        foreach (var isMarkdown in new[] { false, true })
        {
            var file = Open(Made($"<w:p>{Joins}{unseen}</w:p>{P(Long("rent", 900) + " The notice period is 30 days.")}"));
            Assert.All(file.ToPassages(400, new() { Markdown = isMarkdown }), one => Assert.Equal((2, 2), (one.First, one.Last)));
            Assert.Equal((2, 2), Assert.Single(file.ToPassages(4000, new() { Markdown = isMarkdown }).Select(one => (one.First, one.Last))));
        }
    }

    [Fact]
    public void A_heading_over_a_passage_says_what_it_says_in_the_text()
    {
        var half = M($"<m:f><m:num>{T("1")}</m:num><m:den>{T("2")}</m:den></m:f>");
        const string Above = "<w:r><w:sym w:font=\"Symbol\" w:char=\"F0B3\"/></w:r>", Note = "<w:r><w:footnoteReference w:id=\"1\"/></w:r>";
        IReadOnlyList<WordPassage> Under(string heading) => Open(Made(heading + P(Long("rent", 900)), footnotes: $"<w:footnote w:id=\"1\">{P("A note.")}</w:footnote>")).ToPassages(400);
        foreach (var (heading, says) in new[]
        {
            ($"<w:p>{Joins}{R("§ 4 Late interest of 1")}</w:p><w:p>{half}{R("% per month")}</w:p>", "§ 4 Late interest of 1 1/2% per month"),
            ($"<w:p>{R("§ 4 Late interest of 1")}{half}{R("% per month")}</w:p>", "§ 4 Late interest of 1 1/2% per month"),
            ($"<w:p>{R("§ 4 Invoices ")}{Above}{R(" EUR 10,000")}</w:p>", "§ 4 Invoices ≥ EUR 10,000"),
            ($"<w:p>{R("§ 4 Invoices")}{Note}</w:p>", "§ 4 Invoices"),
        })
        {
            var its = Under(heading);
            Assert.StartsWith(says, its[0].Text, StringComparison.Ordinal);
            Assert.All(its.Skip(1).Where(one => one.Text.Contains("rent", StringComparison.Ordinal)), one => Assert.Equal(says, Assert.Single(one.Above)));
            // The note is said once, and not because a heading was read twice.
            Assert.Equal(heading.Contains(Note, StringComparison.Ordinal) ? 1 : 0, its.Sum(one => one.Text.Split("[^1]: A note.").Length - 1));
        }
    }

    [Fact]
    public void Blanks_at_the_end_of_a_line_are_not_words()
    {
        const string Break = "<w:r><w:br/></w:r>", Unseen = "<w:r><w:rPr><w:vanish/></w:rPr><w:t>The deposit is paid back within 30 days.</w:t></w:r>";
        foreach (var blank in new[] { R(" ") + Break, Break + R(" "), R(" ") + Break + R(" "), R(" ") + Break + Unseen + R(" "), R("\u00A0") + Break, $"{R(" ")}{Break}</w:p><w:p>{Joins}{R(" ")}{Break}" })
        foreach (var isMarkdown in new[] { false, true })
        {
            var file = Open(Made($"<w:p>{Joins}{blank}</w:p>{P("1. The tenant must give notice within 30 days.")}{P("End.")}"));
            Assert.StartsWith("1. The tenant", file.ToText(new() { Markdown = isMarkdown }), StringComparison.Ordinal);
            var last = file.Paragraphs.Count;
            Assert.Equal((last - 1, last), Assert.Single(file.ToPassages(4000, new() { Markdown = isMarkdown }).Select(one => (one.First, one.Last))));
            // Between two words the line still ends there, but what is blank is no word of its paragraph.
            file = Open(Made($"<w:p>{Joins}{R("The rent is EUR 500.")}</w:p><w:p>{Joins}{blank}</w:p>{P("1. The tenant must give notice within 30 days.")}"));
            Assert.Matches(isMarkdown ? @"^The rent is EUR 500\.[ \u00A0]*(\\\n)+[ \u00A0]*1\\?\. The tenant" : @"^The rent is EUR 500\.[ \u00A0]*\n+[ \u00A0]*1\. The tenant", file.ToText(new() { Markdown = isMarkdown }));
        }
        Assert.Equal("The rent.\nEnd.", Open(Made($"<w:p>{R("The rent.")}{Break}{R("  ")}</w:p>{P("End.")}")).ToText().Trim());
    }

    [Fact]
    public void A_note_that_is_a_passage_of_its_own_has_the_number_of_the_words_it_belongs_to()
    {
        const string Break = "<w:r><w:br/></w:r>", Call = "<w:r><w:footnoteReference w:id=\"1\"/></w:r>", Next = "<w:r><w:footnoteReference w:id=\"2\"/></w:r>";
        var notes = $"<w:footnote w:id=\"1\">{P("Notice is given in writing. " + Long("writing", 158).Trim())}</w:footnote><w:footnote w:id=\"2\">{P("Short.")}</w:footnote>";
        foreach (var isMarkdown in new[] { false, true })
        foreach (var (first, second) in new[]
        {
            ($"<w:p>{Joins}{R("The deposit is paid back within 30 days.")}{Break}</w:p>", 2), // two that are one
            (P("The deposit is paid back within 30 days."), 2),
            ($"<w:p><w:pPr><w:outlineLvl w:val=\"0\"/></w:pPr>{R("Notice")}</w:p>", 2),
        })
        {
            var its = Open(Made(first + $"<w:p>{R("The notice period is 30 days")}{Call}{R(".")}</w:p>" + P("End."), footnotes: notes)).ToPassages(200, new() { Markdown = isMarkdown });
            var note = Assert.Single(its, one => one.Text.StartsWith("[^1]", StringComparison.Ordinal));
            Assert.Equal((second, second), (note.First, note.Last));
        }
        // Two notes in one passage have the numbers of both.
        var both = Open(Made(P("Rent.") + $"<w:p>{R("The notice period is 30 days")}{Call}{R(".")}</w:p><w:p>{R("The deposit")}{Next}{R(" " + Long("deposit", 100).Trim())}</w:p>", footnotes: notes)).ToPassages(200);
        Assert.All(both.Where(one => one.Text.StartsWith("[^1]", StringComparison.Ordinal)), one => Assert.Equal(one.Text.Contains("[^2]:", StringComparison.Ordinal) ? (2, 3) : (2, 2), (one.First, one.Last)));
    }
}
