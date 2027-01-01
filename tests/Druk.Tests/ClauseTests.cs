using System.Text.Json.Nodes;
using Druk.Fonts;

namespace Druk.Tests;

/// <summary>Contracts by language models, whose clauses have names and get their numbers from Druk.</summary>
public class ClauseTests
{
    private static readonly DocumentLook Look = new() { Font = Liberation.Sans, Code = new() { Font = Liberation.Mono }, Clauses = ClauseLook.Polish };

    private static string Whole(string blocks) => $$"""{ "title": "T", "subtitle": "", "language": "pl", "author": "", "date": "", "blocks": [{{blocks}}], "notes": [{ "id": "n", "text": "In a note [[light]]." }] }""";

    private static string Heading(string id, string text = "H", int level = 1, bool unnumbered = false) => $$"""{ "type": "heading", "id": "{{id}}", "level": {{level}}, "unnumbered": {{(unnumbered ? "true" : "false")}}, "text": "{{text}}" }""";

    /// <summary>Clauses out of lines such as <c>2 sum: the rent</c>: the level, the name if there is one, and the text.</summary>
    private static string Clauses(params string[] lines) => $$"""{ "type": "clauses", "items": [{{string.Join(", ", lines.Select(line => $$"""{ "id": "{{line[1..line.IndexOf(':', StringComparison.Ordinal)].Trim()}}", "level": {{line[0]}}, "text": "{{line[(line.IndexOf(':', StringComparison.Ordinal) + 2)..]}}" }"""))}}] }""";

    private static string Paragraph(string text) => $$"""{ "type": "paragraph", "text": "{{text}}" }""";

    private static DocumentJsonResult.Done Read(string json, DocumentLook? look = null) => DocumentJson.Read(json, look ?? Look) as DocumentJsonResult.Done ?? throw new Xunit.Sdk.XunitException(((DocumentJsonResult.Rejected)DocumentJson.Read(json, look ?? Look)).Message);

    private static string Problem(params string[] blocks) => Assert.Single(Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Read(Whole(string.Join(", ", [.. blocks, Paragraph("Note[^n]"), Clauses("1 light: x")])), Look)).Problems).Message;

    private static List<string> Lines(string json, DocumentLook? look = null) => new PrintedFile(Read(json, look).Document.Print().Bytes).Lines(1).ConvertAll(Close);

    /// <summary>Without spaces, because none is printed between a number and its clause.</summary>
    private static string Close(string line) => line.Replace("\u00A0", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);

    private static readonly string Contract = Whole(string.Join(", ",
        Paragraph("Before all of it, see [[sum]]."),
        Heading("rent", "Rent"),
        Clauses("1 : Pay by [[light]], *[[ SUM ]]* and [[#rent]].", "1 pays: To pay:", "2 sum: the rent,", "2 : both:", "3 : water,", "3 light: light[^n]."),
        """{ "type": "table", "title": "", "columns": [{ "header": "See", "type": "text", "unit": "", "align": "auto", "sum": false }], "rows": [["cell [[after]]"]], "total_label": "" }""",
        Clauses("1 after: After the table, `[[sum]]` and [as in [[sum]]](https://example.com)."),
        Heading("", "Part", 2),
        Clauses("1 : After a smaller heading."),
        Heading("end", "End"),
        Clauses("1 : From elsewhere: [[light]], [[after]], [[end]]."),
        Heading("", "Annex", unnumbered: true),
        Clauses("1 own: Own.", "1 : As in [[own]].")));

    [Fact]
    public void Clauses_are_counted_and_called_by_their_numbers()
    {
        var lines = Lines(Contract);
        Assert.Equal([.. new[] { "Before all of it, see § 1 ust. 2 pkt 1.", "§ 1 Rent", "1. Pay by ust. 2 pkt 2 lit. b, ust. 2 pkt 1 and § 1.", "2. To pay:", "1) the rent,", "2) both:", "a) water,", "1", "b) light.", "See", "cell ust. 3",
            "3. After the table, [[sum]] and as in ust. 2 pkt 1.", "Part", "4. After a smaller heading.", "§ 2 End", "1. From elsewhere: § 1 ust. 2 pkt 2 lit. b, § 1 ust. 3, § 2.", "Annex", "1. Own.", "2. As in ust. 1." }.Select(Close)],
            lines.Skip(1).Take(19));
        Assert.Contains(lines, line => line.EndsWith(Close("In a note lit. b."), StringComparison.Ordinal));

        lines = Lines(Contract, Look with { Clauses = ClauseLook.English });
        Assert.Contains(Close("1.2 To pay:"), lines);
        Assert.Contains(Close("2.1 From elsewhere: 1.2(b)(ii), 1.3, 2."), lines);

        Assert.Contains(Close("2. As in 1."), lines); // in an annex

        var roman = new ClauseLook("Article {0:I}", new ClauseLevel(List.Numbers, "section {0}"), new ClauseLevel(List.Letters), new ClauseLevel(n => $"{n}/", "no. {0}"));
        Assert.Contains(Close("1. From elsewhere: Article I section 2 b) no. 2, Article I section 3, Article II."), Lines(Contract, Look with { Clauses = roman }));
    }

    [Fact]
    public void A_reference_can_be_clicked_and_goes_to_Word()
    {
        var document = Read(Contract).Document;
        var file = new PrintedFile(document.Print().Bytes);
        Assert.Contains(file.Numbers, number => file.Object(number).Contains("/Subtype /Link", StringComparison.Ordinal));
        var word = DocxTests.Word(document);
        Assert.Contains("REF _Ref", string.Concat(DocxTests.Part(word, "word/document.xml")!.Descendants().Where(one => one.Name.LocalName == "instrText").Select(one => one.Value)), StringComparison.Ordinal);
        Assert.Contains("§ 1 ust. 2 pkt 2 lit. b", document.ToMarkdown().Replace('\u00A0', ' '), StringComparison.Ordinal);
    }

    [Fact]
    public void A_reference_that_leads_nowhere_is_a_problem()
    {
        Assert.Contains("no clause and no heading has this id. There are only these: a, light.", Problem(Heading("a"), Paragraph("See [[b]].")), StringComparison.Ordinal);
        Assert.Contains("Write only [[light]].", Problem(Paragraph("See § 1 ust. [[light]].")), StringComparison.Ordinal);
        Assert.Contains("Write only [[light]].", Problem(Paragraph("See **§ [[light]]**.")), StringComparison.Ordinal);
        Assert.Contains("a heading of a lower level", Problem(Heading("a", level: 2), Paragraph("See [[a]].")), StringComparison.Ordinal);
        Assert.Contains("under a heading without a number", Problem(Paragraph("See [[a]]."), Heading("a", unnumbered: true)), StringComparison.Ordinal);
        Assert.Contains("under a heading without a number", Problem(Heading("", unnumbered: true), Clauses("1 a: x"), Heading(""), Paragraph("See [[a]].")), StringComparison.Ordinal);
        Assert.Contains("under a heading without a number", Problem(Clauses("1 a: x"), Heading(""), Paragraph("See [[a]].")), StringComparison.Ordinal);
        Assert.Contains("The id 'A' stands in $.blocks[0] as well.", Problem(Heading("a"), Heading("b"), Clauses("1 A: x")), StringComparison.Ordinal);
        Assert.Contains("The id 'a' stands in $.blocks[0].items[0] as well.", Problem(Clauses("1 a: x", "1 a: y")), StringComparison.Ordinal);
        Assert.Contains("There has to be a short name, such as payment", Problem(Heading("a]b")), StringComparison.Ordinal);
        Assert.Contains("The first clause of a block has the level 1.", Problem(Clauses("2 : x")), StringComparison.Ordinal);
        Assert.Contains("A clause of level 3 has to stand under one of level 2.", Problem(Clauses("1 : x", "3 : x")), StringComparison.Ordinal);
        Assert.Contains("There are 3 levels of clauses here.", Problem(Clauses("1 : x", "2 : x", "3 : x", "4 : x")), StringComparison.Ordinal);
        Assert.Contains("The list is empty.", Problem(Clauses()), StringComparison.Ordinal);
        // A word that only ends like that of a level is another word.
        Assert.Contains(Close("robust. ust. 1"), string.Join('\n', Lines(Whole(string.Join(", ", Paragraph("robust. [[light]][^n]"), Clauses("1 light: x"))))), StringComparison.Ordinal);
        // A section and a clause in it with one name: it is that of the section.
        var both = Read(Whole(string.Join(", ", Heading("a"), Clauses("1 a: x", "1 light: y"), Heading(""), Paragraph("See [[a]].[^n]"))));
        Assert.Equal(("$.blocks[1].items[0].id", "The section has the id 'a' as well, so [[a]] means the section."), Assert.Single(both.Notices) is var notice ? (notice.Path, notice.Message) : default);
        Assert.Contains("See§1.", new PrintedFile(both.Document.Print().Bytes).Lines(1).ConvertAll(Close));
        // Who has not asked for clauses gets none.
        var plain = Look with { Clauses = null };
        Assert.Contains("There is no block of the type 'clauses'.", Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Read(Whole(Paragraph("x[^n]") + ", " + Clauses("1 : x")), plain)).Message, StringComparison.Ordinal);
        Assert.Contains("See[[light]].", string.Concat(Lines(Whole(Paragraph("See [[light]].[^n]")), plain)), StringComparison.Ordinal);
    }

    [Fact]
    public void Signs_around_a_name_are_seen()
    {
        foreach (var said in new[] { "[[`light`]]", "[[*light*]]", "x [[**light**]] y", "[as in [[*light*]]](https://example.com)" })
            Assert.Contains("without Markdown", Problem(Paragraph(said)), StringComparison.Ordinal);
        // A bracket is no word that would be there twice.
        var look = Look with { Clauses = new("Article {0}", new ClauseLevel(List.Numbers, "({0})"), new ClauseLevel(List.Letters, "[{0}]")) };
        Assert.Contains(Close("Pay at once (Article 1 (1)), or later [Article 1 (1)]."), Lines(Whole(string.Join(", ", Paragraph("Pay at once ([[light]]), or later [ [[light]]]."), Heading("a"), Clauses("1 light: x[^n]"))), look).ConvertAll(Close));
    }

    [Fact]
    public void Very_many_references_in_one_text_take_little()
    {
        var text = string.Concat(Enumerable.Repeat("[[light]] ", 100_000));
        var before = GC.GetAllocatedBytesForCurrentThread();
        _ = DocumentJson.Read(Whole(string.Join(", ", Heading("a"), Clauses("1 light: x[^n]"), Paragraph(text))), Look);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2_000_000_000); // 200 GB when each of them looks at all that is before it
    }

    [Fact]
    public void A_clause_that_is_put_in_moves_the_numbers()
    {
        var before = Read(Contract);
        var answer = """{ "edits": [{ "type": "words", "block": 2, "old": "Pay by", "new": "Pay at once by" }, { "type": "blocks", "first": 2, "remove": 0, "blocks": [""" + Clauses("1 : New, see [[after]].") + "] }] }";
        var after = Assert.IsType<DocumentJsonResult.Done>(DocumentJson.Edit(before.Json, answer, Look));
        var changes = after.Document.ChangesSince(before.Document).Changes;
        Assert.Contains(changes, change => change is { Before: "", After: not "" } && change.After.Replace('\u00A0', ' ').StartsWith("New, see ust. 4.", StringComparison.Ordinal));
        Assert.Contains(Close("1. From elsewhere: § 1 ust. 3 pkt 2 lit. b, § 1 ust. 4, § 2."), new PrintedFile(after.Document.Print().Bytes).Lines(1).ConvertAll(Close));
    }

    [Fact]
    public void Ways_of_counting_that_make_no_sense_are_not_taken()
    {
        var level = new ClauseLevel(List.Numbers);
        foreach (var heading in new[] { "§", "§ {1}", "{0", "{}", "{0}{0}", "{0} {1}", "{0:x}", "{00}", "} {0}", "a} {0}" }) Assert.Throws<ArgumentException>(() => new ClauseLook(heading, level));
        Assert.Throws<ArgumentNullException>(() => new ClauseLook(null!, level));
        Assert.Throws<ArgumentNullException>(() => new ClauseLook("{0}", (IReadOnlyList<ClauseLevel>)null!));
        Assert.Throws<ArgumentNullException>(() => new ClauseLook("{0}", level, null!));
        Assert.Throws<ArgumentException>(() => new ClauseLook("{0}"));
        Assert.Throws<ArgumentException>(() => new ClauseLook("{0}", [.. Enumerable.Repeat(level, 7)]));
        Assert.Throws<ArgumentNullException>(() => new ClauseLevel((Func<int, string>)null!));
        Assert.Throws<ArgumentException>(() => new ClauseLevel(List.Numbers, "ust."));
        var schema = DocumentJson.SchemaFor(Look with { Clauses = new("§ {0:A} \"x\"", new ClauseLevel(n => $"\\{n}\"", "\"{0}\"")) });
        Assert.Contains("numbers those of level 1 as § A \"x\", § B \"x\", § C \"x\": do not write the number.", JsonNode.Parse(schema)!["properties"]!["blocks"]!["items"]!["anyOf"]![0]!["properties"]!["level"]!["description"]!.ToString(), StringComparison.Ordinal);
        Assert.Contains("such as § 3 ust. 2 pkt 1, or ust. 2 pkt 1 in the same section. Write no such words", (string?)JsonNode.Parse(DocumentJson.SchemaFor(Look))!["description"], StringComparison.Ordinal);
        Assert.Contains("such as 3.2(a). Write only the word for it before, as in clause [[id]]", (string?)JsonNode.Parse(DocumentJson.EditSchemaFor(Look with { Clauses = ClauseLook.English }))!["description"], StringComparison.Ordinal);
    }

    [Fact]
    public void Any_contract_by_the_schema_prints()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            var look = Look with { Clauses = random.Next(2) == 0 ? ClauseLook.Polish : ClauseLook.English };
            var root = AnswerTests.Any(random, look);
            // Names for some of what has numbers, and texts that refer to them from everywhere.
            var (names, counts) = (new List<string>(), false);
            foreach (var block in root["blocks"]!.AsArray())
            {
                if ((string?)block!["type"] == "heading")
                {
                    if ((int)block["level"]! == 1) counts = !(bool)block["unnumbered"]!;
                    Named(block, (int)block["level"]! == 1 && counts);
                }
                if ((string?)block["type"] == "clauses") foreach (var item in block["items"]!.AsArray()) Named(item!, counts);
            }
            if (names.Count > 0)
                foreach (var block in root["blocks"]!.AsArray().Where(block => (string?)block!["type"] is "paragraph" or "heading" or "callout" or "quote"))
                    block!["text"] = (string?)block["text"] + $" x [[{names[random.Next(names.Count)]}]]";
            var json = root.ToJsonString();
            var result = DocumentJson.Read(json, look);
            Assert.True(result is DocumentJsonResult.Done, $"Seed {seed}: {(result as DocumentJsonResult.Rejected)?.Message}");
            var document = ((DocumentJsonResult.Done)result).Document;
            var printed = document.ToPdf(new() { Accessible = true });
            Assert.True(printed is PdfResult.Done, $"Seed {seed}: {printed}");
            Assert.IsType<DocxResult.Done>(document.ToDocx());
            Assert.DoesNotContain("[[", document.ToMarkdown().Replace("`[[", "", StringComparison.Ordinal), StringComparison.Ordinal);

            void Named(JsonNode one, bool counted)
            {
                one["id"] = random.Next(2) == 0 ? $"c{names.Count}" : "";
                if (!counted) one["id"] = "";
                else if ((string?)one["id"] is { Length: > 0 } id) names.Add(id);
            }
        }
    }

    [Fact]
    public void Broken_contracts_never_throw()
    {
        var random = new Random(8);
        string[] scraps = ["[[", "]]", "[[sum]]", "[[light]]", "]", "[", "\"", "\\u0000", "\\ud800", "null", "1", "7", "-1", "{", "}", "true", "\"id\":\"sum\",", "\"level\":", "\"items\":[", "unnumbered", "§", "ust. "];
        var read = 0;
        for (var i = 0; i < 2000; i++)
        {
            var json = new System.Text.StringBuilder(Contract);
            for (var changes = random.Next(1, 4); changes > 0; changes--)
            {
                var at = random.Next(json.Length);
                json.Remove(at, Math.Min(random.Next(4) == 0 ? random.Next(60) : random.Next(3), json.Length - at));
                if (random.Next(3) > 0) json.Insert(Math.Min(at, json.Length), scraps[random.Next(scraps.Length)]);
            }
            if (DocumentJson.Read(json.ToString(), Look) is not DocumentJsonResult.Done done) continue;
            read++;
            Assert.True(done.Document.ToPdf() is PdfResult.Done or PdfResult.Rejected { Reason: DocumentRejection.MissingCharacter }, $"{i}: {done.Document.ToPdf()} {json}");
        }
        Assert.InRange(read, 100, 1900);
    }
}
