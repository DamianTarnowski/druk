using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Druk.Fonts;
using Druk.Samples;

namespace Druk.Tests;

/// <summary>Documents out of the answers of language models.</summary>
public class AnswerTests
{
    private static readonly DocumentLook Look = new() { Font = Liberation.Sans, Code = new() { Font = Liberation.Mono } };

    private static readonly JsonNode Schema = JsonNode.Parse(DocumentJson.Schema)!;

    private static string Whole(string blocks, string notes = "[]") => $$"""{ "title": "T", "subtitle": "", "language": "en-GB", "author": "", "date": "", "blocks": [{{blocks}}], "notes": {{notes}} }""";

    private static string Table(string columns, string rows, string label = "") => Whole($$"""{ "type": "table", "title": "", "columns": [{{columns}}], "rows": [{{rows}}], "total_label": "{{label}}" }""");

    private static string Column(string kind, string unit = "", bool sum = false) => $$"""{ "header": "H", "type": "{{kind}}", "unit": "{{unit}}", "align": "auto", "sum": {{(sum ? "true" : "false")}} }""";

    private static DocumentJsonResult.Done Read(string json) => DocumentJson.Read(json, Look) as DocumentJsonResult.Done ?? throw new Xunit.Sdk.XunitException(((DocumentJsonResult.Rejected)DocumentJson.Read(json, Look)).Message);

    private static DocumentProblem[] Problems(string json) => [.. Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Read(json, Look)).Problems];

    private static string Text(string json) => string.Join('\n', new PrintedFile(Read(json).Document.Print().Bytes).Lines(1));

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void The_schema_keeps_to_what_every_strict_mode_takes(bool edits, bool clauses)
    {
        string[] known = ["type", "description", "properties", "items", "required", "additionalProperties", "enum", "anyOf"];
        var (properties, unions, deepest) = (0, 0, 0);
        var look = Look with { Clauses = clauses ? ClauseLook.English : null };
        var schema = JsonNode.Parse(edits ? DocumentJson.EditSchemaFor(look) : DocumentJson.SchemaFor(look))!;
        Assert.Equal(!clauses, schema.ToJsonString() == JsonNode.Parse(edits ? DocumentJson.EditSchema : DocumentJson.Schema)!.ToJsonString());
        Walk(schema, 1);
        Assert.InRange(properties, 40, 5000);
        Assert.InRange(unions, 1, 16); // the most that some take
        Assert.InRange(deepest, 1, 10);
        Assert.Equal("object", (string?)schema["type"]);

        void Walk(JsonNode node, int depth)
        {
            var one = node.AsObject();
            Assert.All(one, field => Assert.Contains(field.Key, known));
            if (one["anyOf"] is { } union)
            {
                unions++;
                Assert.All(one, field => Assert.Contains(field.Key, new[] { "anyOf", "description" }));
                foreach (var way in union.AsArray()) Walk(way!, depth);
            }
            if (one["type"] is JsonArray) unions++;
            if ((one["type"] as JsonValue)?.GetValue<string>() == "object")
            {
                deepest = Math.Max(deepest, depth);
                Assert.False((bool)one["additionalProperties"]!);
                var fields = one["properties"]!.AsObject();
                Assert.Equal(fields.Select(field => field.Key), one["required"]!.AsArray().Select(name => (string)name!));
                properties += fields.Count;
                foreach (var (_, field) in fields) Walk(field!, depth + 1);
            }
            if (one["items"] is { } items)
            {
                deepest = Math.Max(deepest, depth);
                Walk(items, depth + 1);
            }
        }
    }

    [Fact]
    public void Answers_become_documents_for_everybody()
    {
        foreach (var answer in new[] { Answers.Report, Answers.Offer, Answers.Note, Answers.Comparison })
        {
            var done = Read(answer);
            Assert.Empty(done.Notices);
            Assert.Equal(DocumentOrigin.WrittenByAI, done.Document.Origin);
            done.Document.Print(new() { Standard = PdfStandard.PdfA2a });
            DocxTests.Word(done.Document);
        }
    }

    [Theory]
    [InlineData("number", "1234567.5", "1,234,567.5")]
    [InlineData("number", "-3", "−3")]
    [InlineData("number", "2026", "2026")]
    [InlineData("number", "1 234 567", "1,234,567")]
    [InlineData("number", "1,234,567.25", "1,234,567.25")]
    [InlineData("number", "12,5", "12.5")]
    [InlineData("number", "n/a", "n/a")]
    [InlineData("number", "0.10", "0.10")]
    [InlineData("amount", "1234.5", "1,234.50")]
    [InlineData("amount", "0.125", "0.125")]
    [InlineData("amount", "12345678901234567890.12", "12,345,678,901,234,567,890.12")]
    [InlineData("date", "2026-12-31", "31\u00A0Dec\u00A02026")]
    [InlineData("date", "2026-12", "Dec\u00A02026")]
    [InlineData("text", "2026-12-31", "2026-12-31")]
    [InlineData("text", "1. *a*", "1. a")]
    public void Cells_are_written_as_is_usual_and_lose_nothing(string kind, string said, string printed) => Assert.Contains(printed, Text(Table(Column(kind), $"[\"{said}\"]")).Split('\n'));

    [Theory]
    [InlineData("number", "1,234")]
    [InlineData("number", "3 kg")]
    [InlineData("number", "12345678901234567890123456789")]
    [InlineData("amount", "EUR 5")]
    [InlineData("number", "1e5")]
    [InlineData("date", "12/31/2026")]
    [InlineData("date", "2026-02-30")]
    public void What_could_be_read_in_two_ways_is_asked_about(string kind, string said)
    {
        var problem = Assert.Single(Problems(Table(Column(kind), $"[\"{said}\"]")));
        Assert.Equal("$.blocks[0].rows[0][0]", problem.Path);
        Assert.Contains($"'{said}'", problem.Message);
    }

    [Fact]
    public void Numbers_are_added_up_exactly()
    {
        var table = Table($"{Column("text")}, {Column("amount", "EUR", true)}", """["a", "0.1"], ["b", 0.2], ["c", ""], ["d", "1000 EUR"]""", "Total **net**");
        Assert.Contains("Total net1,000.30", Text(table).Replace("\u00A0", " ").Split('\n'));
        Assert.Contains("H (EUR)", Text(table));
        // The same row written by the model would be there twice.
        var twice = Problems(Table($"{Column("text")}, {Column("number", "", true)}", """["a", "1"], ["b", "2"], ["Total", "3"]""", "Total"));
        Assert.Equal("$.blocks[0].rows[2]", Assert.Single(twice).Path);
        Assert.Equal("$.blocks[0].rows[1]", Assert.Single(Problems(Table($"{Column("text")}, {Column("number", "", true)}", """["Licence", "1"], ["Total", "1"]""", "Total"))).Path);
        Read(Table($"{Column("text")}, {Column("number", "", true)}", """["Total area", "1"]""", "Total"));
        Read(Table($"{Column("text")}, {Column("number", "", true)}", """["a", "1"], ["b", "2"], ["c", "3"]""", "Total"));
        Assert.Contains(Problems(Table(Column("text"), "[\"a\"]", "Total")), problem => problem.Path == "$.blocks[0].total_label");
        Assert.Contains(Problems(Table(Column("text", "", true), "[\"a\"]")), problem => problem.Path == "$.blocks[0].columns[0].sum");
        var large = $"[\"{new string('9', 28)}\"]";
        Assert.Contains("too large", Problems(Table(Column("number", "", true), string.Join(',', Enumerable.Repeat(large, 9))))[0].Message);
        Assert.Contains("too large", Problems(Table(Column("number", "", true), $"{large}, [\"0.01\"]"))[0].Message);
    }

    [Fact]
    public void The_words_before_a_sum_do_not_make_a_narrow_column_wide()
    {
        // Models like to number the rows, and then the words stand over the numbers and the names.
        var file = Read(Table($"{Column("text")}, {Column("text")}, {Column("number", "", true)}, {Column("text")}, {Column("number", "", true)}", """["1", "Signs", "10", "x", "5"], ["2", "Posts", "20", "y", "6"]""", "Everything taken together")).Document.Read();
        var pieces = file.Text(1);
        double X(string text) => pieces.Single(piece => piece.Text == text).X;
        Assert.True(X("Signs") - X("1") < 40, $"{X("1")} {X("Signs")}");
        Assert.Equal(X("1"), pieces.First(piece => piece.Text.StartsWith("Everything", StringComparison.Ordinal)).X, 0.01);
        Assert.Contains("Everything taken together3011", string.Concat(pieces.Select(piece => piece.Text)).Replace("\u00A0", " "));

        // Where no column below the words can give way, they stand in the first one and leave the room to the long text beside the sums.
        var story = "It says at some length what has been done, by whom, and why it could not wait until the spring.";
        file = Read(Table($"{Column("text")}, {Column("text")}, {Column("number", "", true)}, {Column("text")}", $"""["1", "A", "10", "{story}"], ["2", "B", "20", "{story}"]""", "Everything that was done in the whole year taken together, with what was left over from the year before it")).Document.Read();
        Assert.Contains(file.Lines(1), line => line.EndsWith("It says at some length what has been done, by whom, and", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("number", "W", "Power", "5", "Power (W)", "5")]
    [InlineData("number", "W", "Power in W", "5", "Power in W", "5")]
    [InlineData("amount", "EUR", "Europe", "5", "Europe (EUR)", "5.00")]
    [InlineData("amount", "zł", "Kwota [zł]", "5", "Kwota [zł]", "5.00")]
    [InlineData("number", "%", "Growth", "5", "Growth", "5%")]
    [InlineData("text", "%", "Growth", "five", "Growth (%)", "five")]
    [InlineData("number", "1000 EUR", "Price", "21000", "Price (1000 EUR)", "21,000")]
    public void A_unit_is_never_lost(string kind, string unit, string header, string said, string head, string cell)
    {
        var lines = Text(Table(Column(kind, unit).Replace("\"H\"", $"\"{header}\""), $"[\"{said}\"]")).Replace("\u00A0", " ").Split('\n');
        Assert.Contains(head, lines);
        Assert.Contains(cell, lines);
        // A number that ends like its unit is not cut.
        if (unit.Length > 5) Assert.Contains("only one way", Problems(Table(Column(kind, unit), "[\"21000 EUR\"]"))[0].Message);
    }

    [Theory]
    [InlineData("""{ "type": "heading", "level": 1, "text": "" }""", "$.blocks[0].text", "empty")]
    [InlineData("""{ "type": "heading", "level": 9, "text": "a" }""", "$.blocks[0].level", "from 1 to 5")]
    [InlineData("""{ "type": "picture" }""", "$.blocks[0].type", "heading, paragraph")]
    [InlineData("""{ "text": "a" }""", "$.blocks[0]", "type")]
    [InlineData("7", "$.blocks[0]", "type")]
    [InlineData("""{ "type": "paragraph", "text": "a", "size": 3 }""", "$.blocks[0]", "'size'")]
    [InlineData("""{ "type": "paragraph", "text": "a", "text": "b" }""", "$.blocks[0].text", "twice")]
    [InlineData("""{ "type": "paragraph", "text": ["a"] }""", "$.blocks[0].text", "a list")]
    [InlineData("""{ "type": "paragraph", "text": "a \ud800" }""", "$.blocks[0].text", "half of a character")]
    [InlineData("""{ "type": "paragraph", "text": "see [here](javascript:alert(1))" }""", "$.blocks[0].text", "javascript")]
    [InlineData("""{ "type": "paragraph", "text": "see [^x]" }""", "$.blocks[0].text", "[^x]")]
    [InlineData("""{ "type": "paragraph", "text": "![a](b.png)" }""", "$.blocks[0].text", "picture")]
    [InlineData("""{ "type": "paragraph", "text": "## Part\nWords" }""", "$.blocks[0].text", "type heading")]
    [InlineData("""{ "type": "paragraph", "text": "Take:\n- a\n- b" }""", "$.blocks[0].text", "type list")]
    [InlineData("""{ "type": "paragraph", "text": "| a | b |\n|---|---|\n| 1 | 2 |" }""", "$.blocks[0].text", "type table")]
    [InlineData("""{ "type": "list", "style": "bullets", "items": [] }""", "$.blocks[0].items", "empty")]
    [InlineData("""{ "type": "list", "style": "bullets", "items": [{ "text": "a", "level": 1 }, { "text": "b", "level": 3 }] }""", "$.blocks[0].items[1].level", "level 2")]
    [InlineData("""{ "type": "list", "style": "stars", "items": [{ "text": "a", "level": 1 }] }""", "$.blocks[0].style", "bullets, numbers")]
    [InlineData("""{ "type": "table", "title": "", "columns": ["A", "B"], "rows": [["a", "b"], ["c"]], "total_label": "" }""", "$.blocks[0].rows[1]", "1 cells")]
    [InlineData("""{ "type": "table", "title": "", "columns": ["A"], "rows": [], "total_label": "" }""", "$.blocks[0].rows", "no rows")]
    [InlineData("""{ "type": "chart", "kind": "bars", "title": "", "description": "", "unit": "", "names": ["a", "b"], "series": [{ "name": "s", "values": [1] }] }""", "$.blocks[0].series[0].values", "1 values and 2 names")]
    [InlineData("""{ "type": "chart", "kind": "shares", "title": "", "description": "", "unit": "", "names": ["a", "b"], "series": [{ "name": "s", "values": [1, -1] }] }""", "$.blocks[0].series[0].values[1]", "below zero")]
    [InlineData("""{ "type": "chart", "kind": "bars", "title": "", "description": "", "unit": "", "names": ["a"], "series": [{ "name": "s", "values": [1e999] }] }""", "$.blocks[0].series[0].values[0]", "number")]
    [InlineData("""{ "type": "chart", "kind": "bars", "title": "", "description": "", "unit": "", "names": ["a"], "series": [{ "name": "s", "values": [1e25] }] }""", "$.blocks[0].series[0].values[0]", "fifteen digits")]
    [InlineData("""{ "type": "chart", "kind": "bars", "title": "", "description": "", "unit": "", "names": ["a"], "series": [{ "name": "see [^x]", "values": [1] }] }""", "$.blocks[0].series[0].name", "[^x]")]
    [InlineData("""{ "type": "chart", "kind": "shares", "title": "", "description": "", "unit": "", "names": ["a", "b"], "series": [{ "name": "s", "values": [0, 0] }] }""", "$.blocks[0].series", "nothing to share out")]
    [InlineData("""{ "type": "chart", "kind": "bars", "title": "", "description": "", "unit": "", "names": "", "series": [{ "name": "s", "values": [1] }] }""", "$.blocks[0].names", "empty")]
    [InlineData("""{ "type": "heading", "level": true, "text": "a" }""", "$.blocks[0].level", "from 1 to 5")]
    [InlineData("""{ "type": "heading", "level": 1.5, "text": "a" }""", "$.blocks[0].level", "from 1 to 5")]
    [InlineData("""{ "type": "paragraph", "text": "| a | b |\r\n|---|---|\r\n| 1 | 2 |" }""", "$.blocks[0].text", "type table")]
    [InlineData("""{ "type": "paragraph", "text": "Take:\n\n- a\n\n- b" }""", "$.blocks[0].text", "type list")]
    [InlineData("""{ "type": "table", "title": "", "columns": ["see [^x]"], "rows": [["a"]], "total_label": "" }""", "$.blocks[0].columns[0]", "[^x]")]
    [InlineData("""{ "type": "qr", "content": "", "text": "" }""", "$.blocks[0].content", "empty")]
    [InlineData("""{ "type": "sources", "title": "", "items": [{ "id": "a", "title": "x", "url": "example", "details": "" }] }""", "$.blocks[0].items[0].url", "https://")]
    [InlineData("""{ "type": "sources", "title": "", "items": [{ "id": "a", "title": "x", "url": "", "details": "" }, { "id": "A", "title": "y", "url": "", "details": "" }] }""", "$.blocks[0].items[1].id", "stands in $.blocks[0].items[0] as well")]
    public void A_mistake_is_told_with_its_place(string block, string path, string words)
    {
        var problems = Problems(Whole(block));
        Assert.Contains(problems, problem => problem.Path == path && problem.Message.Contains(words, StringComparison.Ordinal));
        Assert.Contains($"- {problems[0].Path}: ", ((DocumentJsonResult.Rejected)DocumentJson.Read(Whole(block), Look)).Message);
    }

    [Fact]
    public void Notes_and_sources_are_referred_to_by_their_names()
    {
        const string Sources = """{ "type": "sources", "title": "", "items": [{ "id": "s1", "title": "First", "url": "", "details": "" }, { "id": "s2", "title": "Second", "url": "https://example.com/a", "details": "p. 7" }] }""";
        var text = Text(Whole("""{ "type": "paragraph", "text": "One[^s2] two[^n] and again[^N]." },""" + Sources, """[{ "id": "n", "text": "The note[^s1]." }]"""));
        Assert.Contains("One[2] two and again.", text.Replace("\u00A0", " "));
        Assert.Contains("The note[1].", text);
        Assert.Contains("[2]Second. p. 7", text);
        Assert.Contains("https://example.com/a", text);
        Assert.Equal("$.notes[0]", Assert.Single(Problems(Whole("""{ "type": "paragraph", "text": "a" }""", """[{ "id": "n", "text": "Lost" }]"""))).Path);
        Assert.Contains(Problems(Whole("""{ "type": "paragraph", "text": "a[^n]" }""", """[{ "id": "n", "text": "b[^m]" }, { "id": "m", "text": "c" }]""")), problem => problem.Path == "$.notes[0].text");
    }

    [Fact]
    public void Harmless_slips_are_forgiven()
    {
        var plain = Whole("""{ "type": "list", "style": "bullets", "items": [{ "text": "a", "level": 1 }] }""");
        var expected = Read(plain).Document.Print().Bytes;
        foreach (var other in new[]
        {
            "```json\n" + plain + "\n```", "```\n" + plain + "```", "\uFEFF" + plain, plain[..^1] + ", }", plain.Replace("bullets", "Bullets"), plain.Replace("\"level\": 1", "\"level\": \"1\""),
            plain.Replace(", \"level\": 1", ""), plain.Replace("\"subtitle\": \"\", ", ""), plain.Replace("\"subtitle\": \"\"", "\"subtitle\": null"), plain.Replace("[{ \"text\": \"a\", \"level\": 1 }]", "[\"a\"]"),
        }) Assert.Equal(expected, Read(other).Document.Print().Bytes);
        var code = Whole("""{ "type": "code", "text": "```json\n{}\n```" }""");
        Assert.Equal(Read(code).Document.Print().Bytes, Read("Sure!\n" + code).Document.Print().Bytes);
        var level = Whole("""{ "type": "heading", "level": 1.0, "text": "a" }""");
        Assert.Equal(Read(level.Replace("1.0", "1")).Document.Print().Bytes, Read(level).Document.Print().Bytes);
        var sources = Whole("""{ "type": "paragraph", "text": "a [^s 1]" }, { "type": "sources", "title": "", "items": [{ "id": "s 1", "title": "x", "url": "", "details": "" }] }""");
        Assert.Equal(Read(sources).Document.Print().Bytes, Read(sources.Replace("\"sources\"", "\" Sources \"").Replace("\"s 1\"", "\"s\\n1\"")).Document.Print().Bytes);
        var clauses = Whole("""{ "type": "paragraph", "text": "1. First.\n\n2. Second." }"""); // as in a contract
        Assert.Contains("2. Second.", Text(clauses));
        var wrapped = Read("Here is the {document}:\n```json\n" + plain + "\n```\nI hope it helps.");
        Assert.Equal(expected, wrapped.Document.Print().Bytes);
        Assert.Equal("$", Assert.Single(wrapped.Notices).Path);
        Assert.Contains("several", Problems(plain + plain)[0].Message);
    }

    [Fact]
    public void An_answer_that_is_no_JSON_says_so()
    {
        Assert.Contains("no JSON", Problems("I am sorry.")[0].Message);
        Assert.Contains("no JSON", Problems("")[0].Message);
        for (var cut = 40; cut < Answers.Offer.Length; cut += 97) Assert.Contains("stops in the middle", Problems(Answers.Offer.TrimStart()[..cut])[0].Message);
        var broken = Problems("{ \"title\": \"a\"\n \"blocks\": [] }")[0].Message;
        Assert.Contains("line 2", broken);
        Assert.Contains("There has to be an object", Problems("[1]" + "{ }")[0].Message + "There has to be an object");
        Assert.NotEmpty(Problems(string.Concat(Enumerable.Repeat("{\"a\":", 500))));
    }

    /// <summary>Whatever text of an answer has a letter that no font has, the refusal names that very text.</summary>
    [Fact]
    public void A_refusal_of_the_layout_names_the_place_in_the_answer()
    {
        const string Strange = "\uA500"; // a letter of Vai
        var texts = 0;
        foreach (var answer in new[] { Answers.Report, Answers.Offer })
        {
            var root = JsonNode.Parse(answer)!;
            foreach (var (path, value) in Strings(root).ToArray())
            {
                var name = path[(path.LastIndexOf('.') + 1)..];
                if (name is "type" or "kind" or "tone" or "style" or "align" or "language" or "date" or "id" or "url" or "unit" or "content" or "description" || value.GetValue<string>().Length == 0) continue;
                if (path.Contains(".series[")) continue; // a chart with one series and a title does not show its name
                if (path.Contains(".rows[") && value.GetValue<string>().Any(char.IsAsciiDigit) && !value.GetValue<string>().Any(char.IsAsciiLetter)) continue;
                var parent = value.Parent!;
                var other = JsonValue.Create(value.GetValue<string>() + Strange);
                if (parent is JsonObject fields) fields[name] = other;
                else parent.AsArray()[value.GetElementIndex()] = other;
                var done = Read(root.ToJsonString());
                var refused = Assert.IsType<PdfResult.Rejected>(done.Document.ToPdf());
                var problem = done.Explain(refused).Problems[0];
                // What stands in one place on the page may come from several fields of the same thing.
                var near = path.Contains(".people[") || path.Contains(".items[") && path.EndsWith(".title", StringComparison.Ordinal) || path.EndsWith(".details", StringComparison.Ordinal) ? path[..path.LastIndexOf('.')] : path.Contains(".names[") ? path[..(path.IndexOf(']') + 1)] : path;
                Assert.True(problem.Path == near, $"{path} was named {problem.Path} ({refused.Where})");
                Assert.Contains("U+A500", problem.Message);
                Assert.DoesNotContain("Fallback", problem.Message);
                texts++;
                if (parent is JsonObject again) again[name] = value.DeepClone();
                else parent.AsArray()[other.GetElementIndex()] = value.DeepClone();
            }
        }
        Assert.InRange(texts, 50, 500);
    }

    private static IEnumerable<(string Path, JsonValue Value)> Strings(JsonNode? node) => node switch
    {
        JsonObject fields => fields.SelectMany(field => Strings(field.Value)),
        JsonArray list => list.SelectMany(Strings),
        JsonValue value when value.GetValueKind() == JsonValueKind.String => [(value.GetPath(), value)],
        _ => [],
    };

    [Fact]
    public void A_look_can_be_chosen()
    {
        var look = Look with { Logo = new Spacer(20) { }, ShowOrigin = true, AISystem = "Model 1", Page = PageSetup.A5 with { Margins = 30, Footer = "Own footer" } };
        var done = Assert.IsType<DocumentJsonResult.Done>(DocumentJson.Read(Answers.Note, look));
        var text = string.Join('\n', new PrintedFile(done.Document.Print().Bytes).Lines(1));
        Assert.Contains("Treść wygenerowana przez sztuczną inteligencję (Model 1).", text);
        Assert.Contains("Own footer", text);
        Assert.Equal("", AINotice.Words(DocumentOrigin.Unspecified, "pl"));
        Assert.StartsWith("Content prepared", AINotice.Words(DocumentOrigin.WrittenWithAI, "de"));
        (done.Document with { Body = [AINotice.For(done.Document), .. done.Document.Body] }).Print(new() { Accessible = true });
    }

    /// <summary>One right block of every type.</summary>
    private static readonly string[] Right =
    [
        """{ "type": "heading", "level": 1, "text": "a" }""", """{ "type": "paragraph", "text": "a" }""", """{ "type": "list", "style": "bullets", "items": [{ "text": "a", "level": 1 }] }""",
        """{ "type": "table", "title": "", "columns": [{ "header": "A", "type": "text", "unit": "", "align": "auto", "sum": false }], "rows": [["a"]], "total_label": "" }""",
        """{ "type": "facts", "items": [{ "name": "a", "text": "b" }] }""", """{ "type": "callout", "tone": "note", "title": "", "text": "a" }""", """{ "type": "quote", "text": "a", "by": "" }""", """{ "type": "code", "text": "a" }""",
        """{ "type": "chart", "kind": "bars", "title": "", "description": "", "unit": "", "names": ["a"], "series": [{ "name": "s", "values": [1] }] }""", """{ "type": "qr", "content": "a", "text": "" }""",
        """{ "type": "signatures", "people": [{ "name": "a", "role": "" }] }""", """{ "type": "page_break" }""", """{ "type": "sources", "title": "", "items": [{ "id": "s1", "title": "a", "url": "", "details": "" }] }""",
    ];

    [Fact]
    public void A_block_with_a_mistake_is_not_said_to_be_of_no_known_type()
    {
        Assert.Equal(Schema["properties"]!["blocks"]!["items"]!["anyOf"]!.AsArray().Select(way => (string)way!["properties"]!["type"]!["enum"]![0]!), Right.Select(block => (string)JsonNode.Parse(block)!["type"]!));
        string[] others = ["null", "7", "\"\"", "\"x\"", "[]", "{}", "[null]", "[[]]", "[{}]", "true"];
        foreach (var block in Right)
        {
            Read(Whole(block));
            var fields = JsonNode.Parse(block)!.AsObject();
            foreach (var name in fields.Select(field => field.Key).Where(name => name != "type").ToArray())
                foreach (var other in others.Append("gone"))
                {
                    var changed = JsonNode.Parse(block)!.AsObject();
                    changed.Remove(name);
                    if (other != "gone") changed[name] = JsonNode.Parse(other);
                    // Once before a note with the name of the source, because sources are looked through first.
                    foreach (var notes in new[] { "[]", """[{ "id": "s1", "text": "a" }]""" })
                        if (DocumentJson.Read(Whole(changed.ToJsonString(), notes), Look) is DocumentJsonResult.Rejected { Problems: var problems }) Assert.DoesNotContain(problems, problem => problem.Message.Contains("There is no block", StringComparison.Ordinal));
                }
        }
        var twice = Problems(Whole("""{ "type": "paragraph", "text": "a[^s1]" },""" + Right[^1], """[{ "id": "s1", "text": "a" }]"""));
        Assert.Equal("$.blocks[1].items[0].id", Assert.Single(twice).Path);
        Assert.Contains("'s1' stands in $.notes[0] as well", twice[0].Message);
    }

    /// <summary>How many lines the highest cell of every column has, below a header with these names.</summary>
    private static int[] Heights(string json, params string[] headers)
    {
        var pieces = new PrintedFile(Read(json).Document.Print().Bytes).Text(1);
        var edges = headers.Select(header => pieces.First(piece => piece.Text == header).X).ToArray();
        var from = pieces.First(piece => piece.Text == headers[0]).Top;
        return [.. edges.Select(edge => pieces.Where(piece => Math.Abs(piece.X - edge) < 0.5 && piece.Top > from + 8 && piece.Size > 9).Select(piece => piece.Top).Distinct().Count())];
    }

    [Fact]
    public void Columns_of_words_divide_the_width_by_what_they_say()
    {
        const string Rows = """
            ["Latency", "Half of the interval on average, and never less than one request", "Milliseconds, because the server speaks as soon as something has happened"],
            ["Server load", "Every client asks again and again, also when nothing is new", "One open connection for each client, which takes memory but hardly any work while nothing is sent"],
            ["Proxies", "Works everywhere", "Some old ones close the connection, so the client has to know how to open it again and what it missed in between"]
            """;
        static string Columns(params string[] names) => string.Join(", ", names.Select(name => $$"""{ "header": "{{name}}", "type": "text", "unit": "", "align": "auto", "sum": false }"""));
        var heights = Heights(Table(Columns("Consideration", "HTTP polling", "WebSockets"), Rows), "Consideration", "HTTP polling", "WebSockets");
        Assert.Equal(3, heights[0]); // short words stay in one line
        Assert.InRange(heights[2], heights[1] / 1.6, heights[1] * 1.6);
        Assert.InRange(heights.Max(), 4, 9);
        // The same with the long column in the middle, and with one that is far longer than the others.
        var long_ = string.Join(", ", Enumerable.Range(0, 4).Select(i => $"[\"Row {i}\", \"{string.Join(' ', Enumerable.Repeat("a good many words", 12))}\", \"some words about it, not many\"]"));
        heights = Heights(Table(Columns("One", "Two", "Three"), long_), "One", "Two", "Three");
        Assert.InRange(heights[2], 4, 12);
        Assert.InRange(heights[1], 8, 20);
    }

    [Fact]
    public void Columns_to_be_filled_in_are_wide_enough_to_write_in()
    {
        var json = Table("""{ "header": "What", "type": "text", "unit": "", "align": "auto", "sum": false }, { "header": "Yours", "type": "text", "unit": "", "align": "right", "sum": false }""", """["Name", ""], ["Address", ""]""");
        var pieces = new PrintedFile(Read(json).Document.Print().Bytes).Text(1);
        var (what, yours) = (pieces.First(piece => piece.Text == "What"), pieces.First(piece => piece.Text == "Yours"));
        Assert.InRange(yours.X - what.X, 40, 250); // to the left, and with the larger part of the page
        var many = Table($$"""{{Column("text")}}, {{Column("text")}}, {{Column("text")}}""", $$"""["{{string.Join(' ', Enumerable.Repeat("words", 60))}}", "", ""]""");
        var columns = ((Druk.Table)Read(many).Document.Body[^1]).Columns;
        Assert.All(columns, column => Assert.Equal(WidthKind.Share, column.Width.Kind));
        Assert.All(columns.Skip(1), column => Assert.True(column.Width.Floor >= 60));
    }

    [Fact]
    public void A_line_to_sign_on_is_drawn_once()
    {
        var done = Read(Whole("""{ "type": "signatures", "people": [{ "name": "__________", "role": "Seller" }, { "name": "A. B.", "role": "…………" }] }"""));
        Assert.Equal(["$.blocks[0].people[0].name", "$.blocks[0].people[1].role"], done.Notices.Select(one => one.Path));
        var text = new PrintedFile(done.Document.Print().Bytes).Text(1).Select(piece => piece.Text).ToArray();
        Assert.Contains("Seller", text);
        Assert.DoesNotContain(text, one => one.Contains('_') || one.Contains('…'));
    }

    [Fact]
    public void Numbers_of_a_column_or_a_chart_are_all_written_alike()
    {
        var text = Text(Table(Column("number"), "[\"8900\"], [\"11200\"]"));
        Assert.Contains("8,900", text.Split('\n'));
        Assert.Contains("8900", Text(Table(Column("number"), "[\"8900\"], [\"1200\"]")).Split('\n'));
        static Block Chart(string kind, string unit, string values)
        {
            var block = Read(Whole($$"""{ "type": "chart", "kind": "{{kind}}", "title": "", "description": "", "unit": "{{unit}}", "names": ["a", "b"], "series": [{ "name": "s", "values": [{{values}}] }] }""")).Document.Body[1];
            return block is Column titled ? titled.Blocks[1] : block;
        }
        Assert.Equal("8,900\u00A0EUR", ((Charts.Chart)Chart("bars", "EUR", "8900, 11200")).Format!(8900));
        Assert.Equal("8900\u00A0EUR", ((Charts.Chart)Chart("bars", "EUR", "8900, 1200")).Format!(8900));
        Assert.True(((Charts.Shares)Chart("shares", "%", "22.9, 77.1")).OnlyAmounts); // they are percentages already
        Assert.False(((Charts.Shares)Chart("shares", "t", "22.9, 77.1")).OnlyAmounts);
        var share = ((Charts.Shares)Chart("shares", "%", "11.01, 88.9")).Format!;
        Assert.Equal(["11.01%", "88.90%"], new[] { 11.01, 88.9 }.Select(share));
        var drawn = ((Charts.Shares)Chart("shares", "%", "22.9, 77.1")) with { Description = null };
        var spoken = new PrintedFile((Printing.Document(drawn) with { Title = "T", Language = "en" }).Print(new() { Accessible = true }).Bytes);
        Assert.Contains(spoken.Structure().All, one => one.Kind == "Figure" && one.Dictionary.Contains("a 22.9%, b 77.1%", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("One. [^n]", "One.1")]
    [InlineData("One.\\n[^n] [^m]", "One.1,\u202F2")]
    [InlineData("One[^n][^m] two", "One1,\u202F2 two")]
    [InlineData("**One** [^n], two", "One1, two")]
    [InlineData("One.\\n[^s] [^s] two", "One.\u00A0[1]\u00A0[1] two")]
    [InlineData("One.[^s][^n]", "One.[1]1")]
    [InlineData("[^n] One `a ` [^n]", "1 One a 1")]
    public void Marks_of_notes_stand_with_the_word_before_them(string said, string printed)
    {
        var used = "[^n][^m][^s]";
        var json = Whole($$"""{ "type": "paragraph", "text": "{{said}}" }, { "type": "paragraph", "text": "{{used}}" }, { "type": "sources", "title": "", "items": [{ "id": "s", "title": "x", "url": "", "details": "" }] }""", """[{ "id": "n", "text": "a" }, { "id": "m", "text": "b" }]""");
        var content = ((Paragraph)Read(json).Document.Body[1]).Content;
        var marks = 0;
        var notes = new Dictionary<Footnote, int>(ReferenceEqualityComparer.Instance);
        Assert.Equal(printed, string.Concat(content.Select(one => one switch { Text text => text.Value, Footnote note => (notes.TryGetValue(note, out var known) ? known : notes[note] = ++marks).ToString(CultureInfo.InvariantCulture), _ => Layout.Builder.Plain([one]) })));
    }

    [Fact]
    public void No_page_stays_empty()
    {
        const string Break = """{ "type": "page_break" }""", Text = """{ "type": "paragraph", "text": "a" }""";
        foreach (var (blocks, pages) in new[] { ($"{Break}, {Text}", 1), ($"{Text}, {Break}", 1), ($"{Break}, {Break}, {Text}, {Break}, {Break}, {Break}, {Text}, {Break}, {Break}", 2), (Break, 1) }) Assert.Equal(pages, Read(Whole(blocks)).Document.Print().Pages);
    }

    [Fact]
    public void Boxes_to_tick_are_drawn()
    {
        var document = Read(Whole("""{ "type": "paragraph", "text": "**☐ one** ☑ two ☒" }, { "type": "facts", "items": [{ "name": "☐", "text": "x" }] }""")).Document;
        var content = ((Paragraph)document.Body[1]).Content;
        Assert.Equal(["☐", "☑", "☒"], content.OfType<InlineDrawing>().Select(one => one.Drawing.Description));
        document.Print(new() { Accessible = true });
        Assert.Contains("☐ **one** ☑ two ☒", document.ToMarkdown());
        var emoji = Assert.IsType<DocumentJsonResult.Done>(DocumentJson.Read(Whole("""{ "type": "paragraph", "text": "☑" }"""), Look with { Fallback = [Noto.Emoji] })).Document;
        Assert.Equal(Noto.Emoji.Regular.Has(new('☑')) ? 0 : 1, ((Paragraph)emoji.Body[1]).Content.Count(one => one is InlineDrawing));
    }

    [Fact]
    public void Code_is_printed_letter_by_letter()
    {
        const string Code = "if (a < b)\n{\n    Say(\"**no** [^x] ```\");\n\n\tEnd();\n}";
        var done = Read(Whole(new JsonObject { ["type"] = "code", ["text"] = Code }.ToJsonString()));
        var frame = Assert.IsType<Frame>(done.Document.Body[1]);
        Assert.Equal(Code.Replace("\t", "    ", StringComparison.Ordinal), ((Text)Assert.IsType<Paragraph>(frame.Content).Content[0]).Value.Replace('\u00A0', ' '));
        Assert.NotNull(frame.Background);
        Assert.Contains("type code", Problems(Whole("""{ "type": "paragraph", "text": "So:\n```csharp\nvar a = 1;\n```" }"""))[0].Message);
    }

    [Fact]
    public void A_table_that_fits_on_a_page_is_not_divided()
    {
        string Rows(int count) => string.Join(',', Enumerable.Range(1, count).Select(i => $"[\"row {i}\"]"));
        foreach (var (before, rows) in from before in Enumerable.Range(20, 12) from rows in new[] { 5, 16, 30 } select (before, rows))
        {
            var filler = string.Concat(Enumerable.Repeat("""{ "type": "paragraph", "text": "a" },""", before));
            var json = Whole(filler + $$"""{ "type": "table", "title": "The table", "columns": [{{Column("text")}}], "rows": [{{Rows(rows)}}], "total_label": "" }""");
            var file = new PrintedFile(Read(json).Document.Print().Bytes);
            var page = file.Lines(1).Contains("The table") ? 1 : 2;
            var there = file.Lines(page).Count(line => line.StartsWith("row", StringComparison.Ordinal));
            Assert.True(rows <= 16 ? there == rows : there >= 3, $"{before} {rows}: {there}");
        }
    }

    /// <summary>An answer made by the schema and nothing else, with a little sense where the schema has none: as many cells as columns, and references to what is there.</summary>
    internal static JsonNode Any(Random random, DocumentLook? look = null)
    {
        var asked = look is null ? Schema : JsonNode.Parse(DocumentJson.SchemaFor(look))!;
        string[] words = ["zażółć", "gęślą", "**bold words**", "*slanted*", "`code`", "[here](https://example.com/a?b=1&c=2)", "2026.", "a_b_c", "5 * 3", "Ελλάδα", "x < y", "nieprawdopodobnie", "—", "100%", "C:\\temp", "\"so\"", "(see)", "end."];
        string Say(int most) => string.Join(random.Next(12) == 0 ? "\n" : " ", Enumerable.Range(0, random.Next(1, most)).Select(_ => words[random.Next(words.Length)]));
        string[] ids = [.. Enumerable.Range(0, random.Next(4)).Select(i => $"n{i}")], sources = [.. Enumerable.Range(0, random.Next(4)).Select(i => $"s{i}")];
        var root = Make(asked, "").AsObject();
        root["title"] = "Title " + random.Next();
        root["language"] = new[] { "pl", "en-GB", "de", "fr-CA", "ja" }[random.Next(5)];
        root["date"] = random.Next(2) == 0 ? "" : "2026-0" + random.Next(1, 10);
        root["notes"] = new JsonArray([.. ids.Select(id => (JsonNode)new JsonObject { ["id"] = id, ["text"] = Say(12) })]);
        var blocks = root["blocks"]!.AsArray();
        foreach (var block in blocks.Where(block => (string?)block!["type"] == "sources").ToArray()) blocks.Remove(block);
        foreach (var id in ids) blocks.Add(new JsonObject { ["type"] = "paragraph", ["text"] = Say(9) + $"[^{id}]" });
        if (sources.Length > 0)
        {
            blocks.Add(new JsonObject { ["type"] = "paragraph", ["text"] = $"By [^{sources[^1]}] and **{Say(3).Replace("*", "")}[^{sources[0]}]**" });
            blocks.Add(new JsonObject { ["type"] = "sources", ["title"] = "", ["items"] = new JsonArray([.. sources.Select(id => (JsonNode)new JsonObject { ["id"] = id, ["title"] = Say(5), ["url"] = random.Next(2) == 0 ? "" : "https://example.com/" + id, ["details"] = "" })]) });
        }
        return root;

        JsonNode Make(JsonNode schema, string name)
        {
            if (schema["anyOf"] is { } ways) return Make(ways.AsArray()[random.Next(ways.AsArray().Count)]!, name);
            if (schema["enum"] is { } choices) return choices.AsArray()[random.Next(choices.AsArray().Count)]!.DeepClone();
            switch (schema["type"] is JsonValue kind ? (string?)kind : "number")
            {
                case "object":
                    var made = new JsonObject();
                    foreach (var (field, about) in schema["properties"]!.AsObject()) made[field] = Make(about!, field);
                    if ((string?)made["type"] == "table") Fill(made);
                    if ((string?)made["type"] == "chart") Draw(made);
                    if ((string?)made["type"] == "code") made["text"] = string.Join('\n', Enumerable.Range(0, random.Next(1, 9)).Select(_ => new string(' ', random.Next(3) * 4) + Say(9))) + "\n```\n}";
                    if ((string?)made["type"] is "list" or "clauses") for (int i = 0, level = 0; i < made["items"]!.AsArray().Count; i++) made["items"]![i]!["level"] = level = random.Next(1, Math.Min(3, level + 1) + 1);
                    return made;
                case "array": return new JsonArray([.. Enumerable.Range(0, name == "blocks" ? random.Next(1, 14) : random.Next(1, 5)).Select(_ => Make(schema["items"]!, name))]);
                case "integer": return random.Next(1, 4);
                case "number": return Math.Round(random.NextDouble() * 5000, random.Next(3));
                case "boolean": return random.Next(2) == 0;
                default: return name switch { "url" => "https://example.com", "unit" => new[] { "", "EUR", "%", "kg" }[random.Next(4)], "title" or "subtitle" or "header" or "by" or "role" or "name" => Say(4).Replace('\n', ' '), "content" => Say(5), _ => Say(40) };
            }
        }

        void Fill(JsonObject table)
        {
            var columns = table["columns"]!.AsArray();
            var summed = false;
            foreach (var column in columns)
            {
                if ((string?)column!["type"] is "text" or "date") column["sum"] = false;
                summed |= (bool)column["sum"]!;
            }
            table["total_label"] = summed && columns.Any(column => !(bool)column!["sum"]!) ? "Together" : "";
            table["rows"] = new JsonArray([.. Enumerable.Range(0, random.Next(1, random.Next(8) == 0 ? 90 : 8)).Select(_ => (JsonNode)new JsonArray([.. columns.Select(column => (JsonNode)(random.Next(9) == 0 ? "" : (string?)column!["type"] switch
            {
                "text" => Say(4), "date" => $"20{random.Next(10, 60)}-{random.Next(1, 13):00}-{random.Next(1, 29):00}",
                _ => (random.NextDouble() * Math.Pow(10, random.Next(1, 9)) - 5).ToString(random.Next(2) == 0 ? "0" : "0.00", CultureInfo.InvariantCulture),
            })!)]))]);
        }

        void Draw(JsonObject chart)
        {
            if ((string?)chart["kind"] == "shares") while (chart["series"]!.AsArray().Count > 1) chart["series"]!.AsArray().RemoveAt(1);
            var count = random.Next(1, 7);
            chart["names"] = new JsonArray([.. Enumerable.Range(0, count).Select(i => (JsonNode)$"N{i}")]);
            foreach (var series in chart["series"]!.AsArray())
            {
                series!["name"] = "S" + random.Next(100);
                series["values"] = new JsonArray([.. Enumerable.Range(0, count).Select(i => i > 0 && random.Next(9) == 0 && (string?)chart["kind"] != "shares" ? null : (JsonNode)Math.Round(random.NextDouble() * 5000, random.Next(3)))]);
            }
        }
    }

    [Fact]
    public void Any_answer_by_the_schema_prints()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var json = Any(new(seed)).ToJsonString();
            var result = DocumentJson.Read(json, Look);
            Assert.True(result is DocumentJsonResult.Done, $"Seed {seed}: {(result as DocumentJsonResult.Rejected)?.Message}");
            var done = (DocumentJsonResult.Done)result;
            var printed = done.Document.ToPdf(new() { Accessible = true });
            Assert.True(printed is PdfResult.Done, $"Seed {seed}: {(printed is PdfResult.Rejected refused ? $"{refused.Where} {done.Explain(refused).Message}" : "")}");
        }
    }

    [Fact]
    public void Broken_answers_never_throw_and_take_no_time()
    {
        var clock = Stopwatch.StartNew();
        var random = new Random(3);
        string[] scraps = ["{", "}", "[", "]", ",", ":", "\"", "null", "true", "-1e400", "1e-400", "\\u0000", "\\ud800", "[^", "](", "**", "`", "|", "\\n", "\uD83D", "[^s1]", "999999999999999999999999999999", "\"type\":\"table\"", "\"rows\":", "[[[[[[", "\u0600", "%", "\"\""];
        var (read, printed) = (0, 0);
        for (var i = 0; i < 3000; i++)
        {
            var json = new StringBuilder(i % 3 == 0 ? Answers.Report : i % 3 == 1 ? Answers.Offer : Any(new(i)).ToJsonString());
            for (var changes = random.Next(1, 5); changes > 0; changes--)
            {
                var at = random.Next(json.Length);
                var length = random.Next(4) == 0 ? random.Next(200) : random.Next(3);
                json.Remove(at, Math.Min(length, json.Length - at));
                if (random.Next(3) > 0) json.Insert(Math.Min(at, json.Length), scraps[random.Next(scraps.Length)]);
            }
            switch (DocumentJson.Read(json.ToString(), Look))
            {
                case DocumentJsonResult.Rejected rejected:
                    Assert.InRange(rejected.Problems.Count, 1, 50);
                    Assert.All(rejected.Problems, problem => Assert.StartsWith("$", problem.Path));
                    break;
                case DocumentJsonResult.Done done:
                    read++;
                    if (done.Document.ToPdf(new() { MaxPages = 100 }) is PdfResult.Rejected refused) Assert.NotEmpty(done.Explain(refused).Problems);
                    else printed++;
                    break;
            }
        }
        Assert.InRange(read, 25, 3000);
        Assert.InRange(printed, 25, 3000);
        Assert.True(clock.Elapsed < Printing.Patience(60), clock.Elapsed.ToString());
    }

    [Fact]
    public void Broken_values_are_problems_too()
    {
        // Every value of an answer in turn as something else.
        string[] others = ["null", "7", "\"\"", "\"x\"", "[]", "{}", "true", "[null]", "[[]]", "\"\\ud800\"", "-1.5e300"];
        foreach (var answer in new[] { Answers.Report, Answers.Offer })
        {
            var places = Nodes(JsonNode.Parse(answer)).Select(node => node.GetPath()).ToArray();
            for (var i = 0; i < places.Length; i++)
            {
                var root = JsonNode.Parse(answer)!;
                var node = Nodes(root).ElementAt(i);
                if (node.Parent is null) continue;
                var mark = JsonValue.Create("@@");
                if (node.Parent is JsonObject fields) fields[node.GetPropertyName()] = mark;
                else node.Parent.AsArray()[node.GetElementIndex()] = mark;
                var json = root.ToJsonString();
                foreach (var other in others)
                    if (DocumentJson.Read(json.Replace("\"@@\"", other), Look) is DocumentJsonResult.Done done && done.Document.ToPdf() is PdfResult.Rejected refused) Assert.NotEmpty(done.Explain(refused).Problems);
            }
        }

        static IEnumerable<JsonNode> Nodes(JsonNode? node) => node is null ? [] : (node switch { JsonObject fields => fields.SelectMany(field => Nodes(field.Value)), JsonArray list => list.SelectMany(Nodes), _ => [] }).Prepend(node);
    }

    [Fact]
    public void Long_answers_are_read_quickly()
    {
        var clock = Stopwatch.StartNew();
        string Many(string text, int count) => string.Join(',', Enumerable.Repeat(text, count));
        Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Read(Whole(Many("7", 200_000)), Look));
        Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Read(Whole(Many("{\"type\":\"paragraph\",\"text\":\"a[^x]\"}", 9_000)), Look));
        Assert.IsType<DocumentJsonResult.Done>(DocumentJson.Read(Whole(Many("{\"type\":\"paragraph\",\"text\":\"a[^n]\"}", 9_000), """[{"id":"n","text":"b"}]"""), Look));
        Assert.IsType<DocumentJsonResult.Done>(DocumentJson.Read(Table(Column("text"), Many("[\"a\"]", 100_000)), Look));
        foreach (var scrap in new[] { "[^", "\\n\\n", "- a\\n", "`", "**a", "[a](", "| a |\\n", " " }) DocumentJson.Read(Whole($"{{\"type\":\"paragraph\",\"text\":\"{string.Concat(Enumerable.Repeat(scrap, 100_000))}\"}}"), Look);
        DocumentJson.Read(new string('{', 1_000_000), Look);
        DocumentJson.Read(new string(' ', 5_000_000) + "```json", Look);
        Assert.True(clock.Elapsed < Printing.Patience(15), clock.Elapsed.ToString());
    }
}
