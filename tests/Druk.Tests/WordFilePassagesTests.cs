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
    public void Rows_and_notes_go_with_what_they_belong_to()
    {
        static string Table(int rows) => "<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid>" + string.Concat(Enumerable.Range(0, rows + 1).Select(row => $"<w:tr><w:tc>{P(row == 0 ? "Month" : $"Month {row}")}</w:tc><w:tc>{P(row == 0 ? "Amount" : $"{row}00.00")}</w:tc></w:tr>")) + "</w:tbl>";
        var its = Open(Made(Table(30))).ToPassages(200, new() { Markdown = true });
        Assert.InRange(its.Count, 4, 8);
        Assert.All(its, one => Assert.StartsWith("| Month | Amount |\n|---|---|\n| Month ", one.Text, StringComparison.Ordinal));
        Assert.Equal(30, its.Sum(one => one.Text.Split('\n').Length - 2));
        Assert.All(Open(Made(Table(30))).ToPassages(200), one => Assert.StartsWith("Month | Amount\nMonth ", one.Text, StringComparison.Ordinal));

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
        // No spaces at all, signs of two halves, and a word that is longer than all.
        foreach (var text in new[] { new string('x', 5000), string.Concat(Enumerable.Repeat("\U0001F600", 2500)), new string(' ', 300) + "x", string.Concat(Enumerable.Repeat("{++", 1500)) })
            foreach (var options in new WordTextOptions[] { new(), new() { Markdown = true, Changes = true } })
            {
                var parts = Open(Made(P(text))).ToPassages(200, options);
                Assert.All(parts, one => Assert.InRange(one.Text.Length, 1, 200));
                Assert.All(parts, one => Assert.False(char.IsLowSurrogate(one.Text[0]) || char.IsHighSurrogate(one.Text[^1])));
                Assert.Equal(text.Trim().Count(one => one != ' '), string.Concat(parts.Select(one => one.Text)).Count(one => one is not (' ' or '\\')));
            }
    }
}
