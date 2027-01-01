using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Druk.Fonts;

namespace Druk.Tests;

/// <summary>A document of a language model that is changed, that refers to what the program has given, and in which something is still missing.</summary>
public class EditTests
{
    private static readonly DocumentLook Look = new() { Font = Liberation.Sans, Code = new() { Font = Liberation.Mono } };

    private const string Contract = """
        { "title": "Contract of sale", "subtitle": "", "language": "en-GB", "author": "", "date": "2026-12-31", "blocks": [
            { "type": "heading", "level": 1, "text": "Payment" },
            { "type": "paragraph", "text": "The buyer pays within **14 days** of the invoice. After 14 days there is interest.[^n1]" },
            { "type": "table", "title": "Instalments", "columns": [
                { "header": "No.", "type": "text", "unit": "", "align": "auto", "sum": false },
                { "header": "Amount", "type": "amount", "unit": "EUR", "align": "auto", "sum": true } ],
              "rows": [["1", "100.00"], ["2", "200.00"], ["3", "300.00"]], "total_label": "Total" },
            { "type": "list", "style": "numbers", "items": [{ "text": "First.", "level": 1 }, { "text": "Second.", "level": 1 }] },
            { "type": "paragraph", "text": "Signed in two copies." }
        ], "notes": [{ "id": "n1", "text": "By the law in force." }] }
        """;

    private static string Edits(params string[] edits) => $$"""{ "edits": [{{string.Join(", ", edits)}}] }""";

    private static string Words(int block, string old, string now) => $$"""{ "type": "words", "block": {{block}}, "old": {{JsonSerializer.Serialize(old)}}, "new": {{JsonSerializer.Serialize(now)}} }""";

    private static string Rows(int block, int first, int remove, string rows = "") => $$"""{ "type": "rows", "block": {{block}}, "first": {{first}}, "remove": {{remove}}, "rows": [{{rows}}] }""";

    private static string Blocks(int first, int remove, string blocks = "") => $$"""{ "type": "blocks", "first": {{first}}, "remove": {{remove}}, "blocks": [{{blocks}}] }""";

    private static string Paragraph(string text) => $$"""{ "type": "paragraph", "text": {{JsonSerializer.Serialize(text)}} }""";

    private static DocumentJsonResult.Done Done(DocumentJsonResult result) => result as DocumentJsonResult.Done ?? throw new Xunit.Sdk.XunitException(((DocumentJsonResult.Rejected)result).Message);

    private static DocumentProblem[] Problems(DocumentJsonResult result) => [.. Assert.IsType<DocumentJsonResult.Rejected>(result).Problems];

    [Fact]
    public void Only_what_a_model_names_is_changed()
    {
        var before = Done(DocumentJson.Read(Contract, Look));
        var after = Done(DocumentJson.Edit(before.Json, Edits(
            Words(1, "within **14 days**", "within **30 days**"),
            Rows(2, 1, 1, """["2", "250.00"], ["2a", "50.00"]"""),
            Rows(2, 3, 0, """["4", "400.00"]"""),
            Blocks(4, 1),
            Blocks(5, 0, Paragraph("Signed in three copies.") + ", " + Paragraph("Each side takes one.")),
            """{ "type": "field", "name": "title", "value": "Contract of delivery" }""",
            """{ "type": "note", "id": "n1", "text": "By the law in force on the day of payment." }"""), Look));

        var text = after.Document.ToMarkdown();
        Assert.Contains("within **30 days** of the invoice. After 14 days", text, StringComparison.Ordinal);
        Assert.Contains("| 2 | 250.00 |", text, StringComparison.Ordinal);
        Assert.Contains("1,100.00", text, StringComparison.Ordinal); // Druk adds up anew
        Assert.DoesNotContain("two copies", text, StringComparison.Ordinal);
        Assert.Contains("Signed in three copies.", text, StringComparison.Ordinal);
        Assert.Contains("on the day of payment", text, StringComparison.Ordinal);
        Assert.Equal("Contract of delivery", after.Document.Title);

        // What is compared is what has been changed, and the model has had no part in that.
        var compared = after.Document.ChangesSince(before.Document, author: "AI");
        Assert.Contains(compared.Changes, change => change is { Before: "14", After: "30" });
        Assert.IsType<PdfResult.Done>(compared.Document.ToPdf());

        // The JSON is whole, and can be changed again.
        Assert.Equal(text, Done(DocumentJson.Read(after.Json, Look)).Document.ToMarkdown());
        Assert.Contains("within **60 days**", Done(DocumentJson.Edit(after.Json, Edits(Words(1, "30", "60")), Look)).Document.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_model_sees_the_numbers_that_it_has_to_use()
    {
        var numbered = JsonNode.Parse(DocumentJson.Numbered("Here it is:\n" + Contract))!;
        Assert.Equal([0, 1, 2, 3, 4], numbered["blocks"]!.AsArray().Select(block => (int)block!["block"]!));
        Assert.Equal([0, 1, 2], numbered["blocks"]![2]!["rows"]!.AsArray().Select(row => (int)row!["row"]!));
        Assert.Equal("200.00", (string?)numbered["blocks"]![2]!["rows"]![1]!["cells"]![1]);
        Assert.Contains("żółć", DocumentJson.Numbered(Contract.Replace("Signed", "żółć", StringComparison.Ordinal)), StringComparison.Ordinal); // and not \u017c, which costs four times as much
        Assert.Throws<ArgumentException>(() => DocumentJson.Numbered("nothing"));
        Assert.Throws<ArgumentException>(() => DocumentJson.Numbered("{}"));

        // Some give blocks and rows back with the numbers that they have seen.
        var block = numbered["blocks"]![2]!.ToJsonString();
        Assert.Equal(Done(DocumentJson.Read(Contract, Look)).Document.ToMarkdown(), Done(DocumentJson.Edit(Contract, Edits(Blocks(2, 1, block)), Look)).Document.ToMarkdown());
        Assert.Contains("| 9 |", Done(DocumentJson.Edit(Contract, Edits(Rows(2, 0, 1, """{ "row": 0, "cells": ["9", "1.00"] }""")), Look)).Document.ToMarkdown(), StringComparison.Ordinal);
    }

    public static TheoryData<string, string, string> Wrong => new()
    {
        { Words(1, "15 days", "x"), "$.edits[0].old", "do not stand" },
        { Words(1, "14 days", "x"), "$.edits[0].old", "2 times" },
        { Words(9, "14", "x"), "$.edits[0].block", "0 to 4" },
        { """{ "type": "words", "old": "a", "new": "b" }""", "$.edits[0].block", "0 to 4" },
        { """{ "type": "words", "block": 1, "old": "", "new": "b" }""", "$.edits[0].old", "" },
        { Rows(1, 0, 1), "$.edits[0].block", "not a table" },
        { Rows(2, 2, 2), "$.edits[0].remove", "" },
        { Rows(2, 0, 2) + "," + Rows(2, 1, 1), "$.edits[1]", "same rows" },
        { Blocks(1, 2) + "," + Blocks(2, 1), "$.edits[1]", "same blocks" },
        { Blocks(0, 2) + "," + Blocks(1, 0, Paragraph("x")), "$.edits[1]", "same blocks" },
        { Blocks(1, 1) + "," + Words(1, "**14 days**", "x"), "$.edits[0]", "another change" },
        { Rows(2, 1, 0, """["only one"]"""), "$.edits[0]", "1 cell" },
        { Blocks(5, 0, """{ "type": "heading", "level": 1, "text": "" }"""), "$.edits[0].blocks[0].text", "" },
        { Words(1, "[^n1]", "[^n2]"), "$.edits[0].new", "n2" },
        { """{ "type": "note", "id": "n1", "text": "See [^n7]." }""", "$.edits[0].text", "n7" },
        { """{ "type": "field", "name": "date", "value": "tomorrow" }""", "$.edits[0].value", "" },
        { """{ "type": "field", "name": "colour", "value": "red" }""", "$.edits[0].name", "" },
        { """{ "type": "field", "name": "title", "value": "A" }, { "type": "field", "name": "title", "value": "B" }""", "$.edits[1]", "two changes" },
        { """{ "type": "swap" }""", "$.edits[0].type", "" },
        { """{ "type": "field", "name": "", "value": "A" }""", "$.edits[0].name", "title" },
        { """{ "type": "blocks", "first": 0 }""", "$.edits[0]", "takes nothing out" },
        { Rows(2, 0, 0), "$.edits[0]", "takes nothing out" },
        { """{ "type": "blocks", "first": 0, "remove": 1, "rows": [["1", "2"]] }""", "$.edits[0].rows", "has no rows" },
        { """{ "type": "rows", "block": 2, "first": 0, "remove": 1, "blocks": [{ "type": "paragraph", "text": "x" }] }""", "$.edits[0].blocks", "has no blocks" },
        { Words(2, "200.00", "250.00") + "," + Rows(2, 1, 1), "$.edits[1]", "$.edits[0] changes words in it" },
        { Rows(2, 1, 1) + "," + Words(2, "200.00", "250.00"), "$.edits[0]", "$.edits[1] changes words in it" },
        { """{ "type": "note", "id": "", "text": "x" }""", "$.edits[0].id", "" },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void A_change_that_cannot_be_made_is_told_with_its_place(string edits, string path, string words)
    {
        var result = DocumentJson.Edit(Contract, Edits(edits), Look);
        var problem = Problems(result)[0];
        Assert.Equal(path, problem.Path);
        Assert.Contains(words, problem.Message, StringComparison.Ordinal);
        Assert.StartsWith("None of the changes has been made yet.", ((DocumentJsonResult.Rejected)result).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void No_answer_with_changes_throws()
    {
        Assert.Equal("$", Problems(DocumentJson.Edit(Contract, "", Look))[0].Path);
        Assert.Equal("$", Problems(DocumentJson.Edit("nothing", Edits(), Look))[0].Path);
        Assert.Equal("$", Problems(DocumentJson.Edit("[]", Edits(), Look))[0].Path);
        Assert.Equal("$", Problems(DocumentJson.Edit("{}", Edits(), Look))[0].Path);
        Assert.Contains("stops in the middle", Problems(DocumentJson.Edit(Contract, Edits(Words(1, "14", "15"))[..40], Look))[0].Message, StringComparison.Ordinal);
        Assert.Equal(Done(DocumentJson.Read(Contract, Look)).Document.ToMarkdown(), Done(DocumentJson.Edit(Contract, Edits(), Look)).Document.ToMarkdown());

        var random = new Random(5);
        var edits = Edits(Words(1, "**14 days**", "30 days"), Rows(2, 1, 1, """["2", "250.00"]"""), Blocks(4, 1, Paragraph("x")), """{ "type": "field", "name": "title", "value": "A" }""", """{ "type": "note", "id": "n1", "text": "x" }""");
        string[] parts = ["{", "}", "[", "]", ",", ":", "\"", "0", "-1", "99999999999", "null", "true", "\\u0000", "words", "rows", "blocks"];
        for (var i = 0; i < 4000; i++)
        {
            var broken = edits;
            for (var j = random.Next(1, 4); j > 0; j--)
            {
                var at = random.Next(broken.Length);
                broken = random.Next(3) switch { 0 => broken.Remove(at, 1), 1 => broken.Insert(at, parts[random.Next(parts.Length)]), _ => broken[..at] + parts[random.Next(parts.Length)] + broken[(at + 1)..] };
            }
            if (DocumentJson.Edit(Contract, broken, Look) is DocumentJsonResult.Rejected { Problems.Count: 0 }) Assert.Fail(broken);
        }
        foreach (var value in new[] { "null", "1", "[]", "{}", "\"x\"", "[[]]", "[null]", "-5", "1e99" })
            foreach (var field in new[] { "type", "block", "old", "new", "first", "remove", "rows", "blocks", "name", "value", "id", "text" })
                foreach (var kind in new[] { "words", "rows", "blocks", "field", "note" })
                {
                    var edit = JsonNode.Parse("""{ "type": "words", "block": 2, "old": "1", "new": "2", "first": 0, "remove": 1, "rows": [["1", "2"]], "blocks": [], "name": "title", "value": "v", "id": "n1", "text": "t" }""")!;
                    (edit["type"], edit[field]) = (kind, JsonNode.Parse(value));
                    _ = DocumentJson.Edit(Contract, Edits(edit.ToJsonString()), Look);
                }
    }

    [Fact]
    public void Half_a_character_is_a_problem_and_no_exception()
    {
        var edits = Edits(Words(0, "Payment", "Paying"));
        foreach (var half in new[] { Contract.Replace("Signed", "\\uD800", StringComparison.Ordinal), Contract.Replace("\"total_label\"", "\"\\uDC00\"", StringComparison.Ordinal), Contract.Replace("\"n1\"", "\"\\uD800\"", StringComparison.Ordinal) })
        {
            Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Edit(half, edits, Look));
            Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Edit(half, Edits("""{ "type": "field", "name": "title", "value": "A" }"""), Look));
            Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Edit(Contract, edits.Replace("Paying", "\\uD800", StringComparison.Ordinal), Look));
        }
    }

    /// <summary>Models write an id with its marks, and in the text with spaces or escapes. It is one note all the same.</summary>
    [Theory]
    [InlineData("[^n1]", "[^n1]")]
    [InlineData("^n1", "[^ N1 ]")]
    [InlineData("n1", "[^\\u006e1]")]
    public void A_note_stays_however_its_name_is_written(string id, string mark)
    {
        var json = Contract.Replace("[^n1]", mark, StringComparison.Ordinal).Replace("\"id\": \"n1\"", $"\"id\": \"{id}\"", StringComparison.Ordinal);
        Assert.Contains("By the law in force.", Done(DocumentJson.Edit(json, Edits("""{ "type": "field", "name": "title", "value": "A" }"""), Look)).Document.ToMarkdown(), StringComparison.Ordinal);
        var other = Done(DocumentJson.Edit(json, Edits("""{ "type": "note", "id": "[^n1]", "text": "Another one." }"""), Look)).Document.ToMarkdown();
        Assert.Contains("Another one.", other, StringComparison.Ordinal);
        Assert.DoesNotContain("By the law", other, StringComparison.Ordinal);
    }

    [Fact]
    public void Words_that_stand_everywhere_are_not_all_written_anew()
    {
        var many = new string('a', 100_000);
        var time = Stopwatch.StartNew();
        Assert.Contains("more than 100", Problems(DocumentJson.Edit(Contract.Replace("Signed", many, StringComparison.Ordinal), Edits(Words(4, "a", many)), Look))[0].Message, StringComparison.Ordinal);
        // The rows of a long table are counted once, however many changes there are.
        var row = string.Join(", ", Enumerable.Repeat("[\"" + new string('b', 50) + "\", \"1\"]", 40_000));
        var large = Contract.Replace("""["1", "100.00"], ["2", "200.00"], ["3", "300.00"]""", row, StringComparison.Ordinal);
        Assert.IsType<DocumentJsonResult.Done>(DocumentJson.Edit(large, Edits([.. Enumerable.Range(0, 999).Select(i => Rows(2, i, 0, "[\"x\", \"1\"]"))]), Look));
        Assert.InRange(time.Elapsed, TimeSpan.Zero, Printing.Patience(20));
    }

    /// <summary>The changes are made here once more, on the tree of the JSON and one after another, and have to give the same.</summary>
    [Fact]
    public void Many_changes_at_once_do_what_each_of_them_says()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var (before, other) = (AnswerTests.Any(random), AnswerTests.Any(random));
            var blocks = before["blocks"]!.AsArray();
            var fresh = other["blocks"]!.AsArray();
            var (edits, wanted) = (new List<string>(), new List<JsonNode>());
            for (var i = 0; i <= blocks.Count; i++)
            {
                if (random.Next(3) == 0)
                {
                    var remove = random.Next(0, Math.Min(3, blocks.Count - i) + 1);
                    var coming = fresh.Skip(random.Next(fresh.Count)).Take(random.Next(3)).ToArray();
                    edits.Add(Blocks(i, remove, string.Join(", ", coming.Select(block => block!.ToJsonString()))));
                    wanted.AddRange(coming.Select(block => block!.DeepClone()));
                    i += remove;
                    if (remove > 0)
                    {
                        i--;
                        continue;
                    }
                }
                if (i == blocks.Count) break;
                var kept = blocks[i]!.DeepClone();
                if (kept["rows"] is JsonArray { Count: > 1 } rows && random.Next(2) == 0)
                {
                    var at = random.Next(rows.Count);
                    edits.Add(Rows(i, at, 1, rows[0]!.ToJsonString()));
                    rows[at] = rows[0]!.DeepClone();
                }
                wanted.Add(kept);
            }
            edits.Reverse(); // in any order
            if (random.Next(2) == 0) (before["notes"], other["notes"]) = (before["notes"]!.DeepClone(), null);
            if (DocumentJson.Edit(before.ToJsonString(), Edits([.. edits]), Look) is not DocumentJsonResult.Done done) continue; // it refers to a note that went away
            var made = JsonNode.Parse(done.Json)!["blocks"]!.AsArray();
            Assert.Equal(wanted.Count, made.Count);
            for (var i = 0; i < wanted.Count; i++) Assert.True(JsonNode.DeepEquals(wanted[i], made[i]), $"{seed}: {i}");
        }
    }

    [Fact]
    public void A_long_document_is_changed_quickly()
    {
        var json = Contract.Replace("""{ "type": "paragraph", "text": "Signed""", string.Concat(Enumerable.Range(0, 3000).Select(i => Paragraph($"Clause {i} says what is agreed upon here and nothing else at all.") + ",\n")) + """{ "type": "paragraph", "text": "Signed""", StringComparison.Ordinal);
        var edits = Edits([.. Enumerable.Range(0, 900).Select(i => Words(4 + 3 * i, "what is agreed", "what was agreed"))]);
        var time = Stopwatch.StartNew();
        Assert.Equal(900, Done(DocumentJson.Edit(json, edits, Look)).Document.ToMarkdown().Split("what was agreed").Length - 1);
        Assert.InRange(time.Elapsed, TimeSpan.Zero, Printing.Patience(5));

        var row = "[" + string.Join(", ", Enumerable.Repeat("[\"" + new string('a', 50) + "\", \"1\"]", 20_000)) + "]";
        var large = Contract.Replace("""[["1", "100.00"], ["2", "200.00"], ["3", "300.00"]]""", row.Insert(row.Length - 1, ", [\"b\", \"1\"]"), StringComparison.Ordinal);
        time.Restart();
        _ = DocumentJson.Edit(large, Edits([.. Enumerable.Range(0, 999).Select(i => Words(2, "b", "b"))]), Look);
        Assert.InRange(time.Elapsed, TimeSpan.Zero, Printing.Patience(20));
        Assert.Contains("more than 1000", Problems(DocumentJson.Edit(Contract, Edits([.. Enumerable.Repeat(Words(0, "Payment", "Payment"), 1200)]), Look))[^1].Message, StringComparison.Ordinal);
    }

    private static readonly DocumentLook Case = Look with
    {
        Sources =
        [
            new("s1", "Judgment of the court of first instance") { Details = "file I C 12/26, page 4" },
            new("s2", "Contract of 3 March 2026") { Address = "https://example.com/contract" },
            new("s3", "Witness statement"),
        ],
    };

    private static string Whole(params string[] blocks) => $$"""{ "title": "Case", "subtitle": "", "language": "en-GB", "author": "", "date": "", "blocks": [{{string.Join(", ", blocks)}}], "notes": [] }""";

    [Fact]
    public void Sources_are_those_of_the_program()
    {
        var done = Done(DocumentJson.Read(Whole(Paragraph("The buyer paid late.[^s2] The court said so too.[^S1][^s2]"), Paragraph("Nobody has a source for this."), """{ "type": "heading", "level": 1, "text": "End" }"""), Case));
        var text = done.Document.ToMarkdown();
        Assert.Contains("Sources", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("Contract of 3 March 2026", StringComparison.Ordinal) < text.IndexOf("Judgment of the court of first instance. file I C 12/26, page 4", StringComparison.Ordinal)); // in the order of the text
        Assert.Contains("https://example.com/contract", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Witness", text, StringComparison.Ordinal); // nobody refers to it
        Assert.Equal([("$.blocks[0].text", "s2"), ("$.blocks[0].text", "s1")], done.Citations.Select(one => (one.Path, one.Source.Id)));
        Assert.Equal(["$.blocks[1].text"], done.Uncited);

        // After a change they stand where the new JSON has them, whoever wrote them last.
        done = Done(DocumentJson.Edit(done.Json, Edits(Blocks(0, 0, Paragraph("A witness saw it.[^s3]")), Words(1, "a source for this", "one[^s1]")), Case));
        Assert.Equal([("$.blocks[0].text", "s3"), ("$.blocks[1].text", "s2"), ("$.blocks[1].text", "s1"), ("$.blocks[2].text", "s1")], done.Citations.Select(one => (one.Path, one.Source.Id)));
        Assert.Empty(done.Uncited);
        Assert.IsType<PdfResult.Done>(done.Document.ToPdf(new() { Standard = PdfStandard.PdfA2a }));
    }

    [Fact]
    public void The_model_says_where_the_list_of_sources_stands_and_not_what_is_in_it()
    {
        const string List = """{ "type": "sources", "title": "What this rests on", "items": [] }""";
        var text = Done(DocumentJson.Read(Whole(List, Paragraph("Paid late.[^s2]")), Case)).Document.ToMarkdown();
        Assert.True(text.IndexOf("What this rests on", StringComparison.Ordinal) < text.IndexOf("Contract of 3 March 2026", StringComparison.Ordinal));
        Assert.True(text.IndexOf("Contract of 3 March 2026", StringComparison.Ordinal) < text.IndexOf("Paid late", StringComparison.Ordinal));
        Assert.Contains("$.blocks[0]", Problems(DocumentJson.Read(Whole(List, Paragraph("No source.")), Case)).Select(one => one.Path));
        Assert.Contains("one already", Problems(DocumentJson.Read(Whole(List, List, Paragraph("Paid late.[^s2]")), Case))[0].Message.Replace("a list of sources", "one", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void A_source_that_nobody_has_given_is_a_problem()
    {
        var problem = Problems(DocumentJson.Read(Whole(Paragraph("The buyer paid late.[^s9]")), Case))[0];
        Assert.Equal("$.blocks[0].text", problem.Path);
        Assert.Contains("only these: s1, s2, s3", problem.Message, StringComparison.Ordinal);

        foreach (var wrong in new DocumentSource[] { new("", "T"), new("a]", "T"), new(" a", "T"), new("a", " "), new("a", "T") { Address = "javascript:alert(1)" }, new(null!, "T") })
            Assert.Throws<ArgumentException>(() => Look with { Sources = [wrong] });
        Assert.Throws<ArgumentException>(() => Look with { Sources = [new("a", "T"), new("A", "U")] });
    }

    [Fact]
    public void The_instructions_name_what_there_is()
    {
        Assert.Equal("", DocumentJson.Instructions(Look));
        var said = DocumentJson.Instructions(Case with { Blanks = ["date of signing", "name of the buyer"] });
        Assert.Contains("- [^s1] Judgment of the court of first instance (file I C 12/26, page 4)\n", said, StringComparison.Ordinal);
        Assert.Contains("{{date of signing}}, {{name of the buyer}}", said, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", said, StringComparison.Ordinal);
    }

    [Fact]
    public void What_is_missing_becomes_a_blank()
    {
        var json = $$$"""
            { "title": "Contract with {{buyer}}", "subtitle": "", "language": "en-GB", "author": "", "date": "{{date of signing}}", "blocks": [
                { "type": "paragraph", "text": "**{{ Buyer }}** lives in {{address of the buyer}}, and `{{code}}` is code." },
                { "type": "table", "title": "", "columns": [{ "header": "Name", "type": "text", "unit": "", "align": "auto", "sum": false }, { "header": "Price", "type": "amount", "unit": "EUR", "align": "auto", "sum": false }],
                  "rows": [["Chair", "{{price of a chair}}"], ["Table", "20.00"]], "total_label": "" }
            ], "notes": [] }
            """;
        var done = Done(DocumentJson.Read(json, Look));
        Assert.Equal(["buyer", "date of signing", "Buyer", "address of the buyer", "price of a chair"], done.Document.Blanks().Distinct());
        Assert.DoesNotContain("{{", done.Document.Title, StringComparison.Ordinal);
        Assert.Equal(DocumentRejection.NotFinal, Assert.IsType<PdfResult.Rejected>(done.Document.ToPdf(new() { Final = true })).Reason);

        var known = Look with { Blanks = ["buyer", "date of signing", "address of the buyer", "price of a chair"] };
        var filled = Done(DocumentJson.Read(json, known)).Document.Fill(new Dictionary<string, string> { ["buyer"] = "Jan Próbny", ["date of signing"] = "2 January 2027", ["address of the buyer"] = "Kraków", ["price of a chair"] = "€10.00" });
        Assert.Empty(filled.Blanks());
        Assert.Contains("**Jan Próbny** lives in Kraków, and `{{code}}` is code.", filled.ToMarkdown(), StringComparison.Ordinal);

        var problems = Problems(DocumentJson.Read(json, Look with { Blanks = ["buyer"] }));
        Assert.Equal(["$.date", "$.blocks[0].text", "$.blocks[1].rows[0][1]"], problems.Select(one => one.Path));
        Assert.All(problems, one => Assert.Contains("only these: {{buyer}}", one.Message, StringComparison.Ordinal));
        Assert.Contains("without it", Problems(DocumentJson.Read(json, Look with { Blanks = [] }))[0].Message, StringComparison.Ordinal);
    }

    /// <summary>What cannot be filled in later is told now, wherever it stands, and nothing is printed with its braces.</summary>
    [Fact]
    public void A_blank_where_nobody_can_fill_it_in_is_a_problem()
    {
        string[] Paths(string block, string heads = "\"author\": \"\", \"date\": \"\"") =>
            [.. Problems(DocumentJson.Read($$"""{ "title": "A", "subtitle": "", "language": "en", {{heads}}, "blocks": [{{block}}], "notes": [] }""", Look with { Blanks = ["day"] })).Select(one => one.Path)];
        Assert.Equal(["$.blocks[0].series[0].name", "$.blocks[0].unit", "$.blocks[0].description"],
            Paths("""{ "type": "chart", "kind": "bars", "title": "t", "unit": "{{day}}", "description": "{{day}}", "names": ["a"], "series": [{ "name": "{{day}}", "values": [1] }] }""").OrderByDescending(path => path.Contains("name", StringComparison.Ordinal)).ThenByDescending(path => path, StringComparer.Ordinal));
        Assert.Equal(["$.blocks[0].columns[0].unit"], Paths("""{ "type": "table", "title": "", "columns": [{ "header": "a", "type": "number", "unit": "{{day}}", "align": "auto", "sum": false }], "rows": [["1"]], "total_label": "" }"""));
        Assert.Equal(["$.blocks[0].text"], Paths("""{ "type": "paragraph", "text": "On {{*day*}} or {{day}}." }"""));
        Assert.Equal(["$.date"], Paths(Paragraph("x"), "\"author\": \"Jan\", \"date\": \"{{week}}\""));
        Assert.Equal(["$.author"], Paths(Paragraph("x"), "\"author\": \"{{week}}\", \"date\": \"2026-12-31\""));
    }

    [Fact]
    public void A_note_cannot_have_the_name_of_a_source()
    {
        var problem = Assert.Single(Problems(DocumentJson.Read("""{ "title": "A", "subtitle": "", "language": "en", "author": "", "date": "", "blocks": [{ "type": "paragraph", "text": "It is so.[^s1]" }], "notes": [{ "id": "s1", "text": "x" }] }""", Case)));
        Assert.Equal("$.notes[0].id", problem.Path);
        Assert.Contains("another one", problem.Message, StringComparison.Ordinal);
    }
}
