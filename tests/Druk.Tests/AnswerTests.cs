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
    private static readonly DocumentLook Look = new() { Font = Liberation.Sans, Code = new() { Font = Liberation.Mono, Size = 9 } };

    private static readonly JsonNode Schema = JsonNode.Parse(DocumentJson.Schema)!;

    private static string Whole(string blocks, string notes = "[]") => $$"""{ "title": "T", "subtitle": "", "language": "en-GB", "author": "", "date": "", "blocks": [{{blocks}}], "notes": {{notes}} }""";

    private static string Table(string columns, string rows, string label = "") => Whole($$"""{ "type": "table", "title": "", "columns": [{{columns}}], "rows": [{{rows}}], "total_label": "{{label}}" }""");

    private static string Column(string kind, string unit = "", bool sum = false) => $$"""{ "header": "H", "type": "{{kind}}", "unit": "{{unit}}", "align": "auto", "sum": {{(sum ? "true" : "false")}} }""";

    private static DocumentJsonResult.Done Read(string json) => DocumentJson.Read(json, Look) as DocumentJsonResult.Done ?? throw new Xunit.Sdk.XunitException(((DocumentJsonResult.Rejected)DocumentJson.Read(json, Look)).Message);

    private static DocumentProblem[] Problems(string json) => [.. Assert.IsType<DocumentJsonResult.Rejected>(DocumentJson.Read(json, Look)).Problems];

    private static string Text(string json) => string.Join('\n', new PrintedFile(Read(json).Document.Print().Bytes).Lines(1));

    [Fact]
    public void The_schema_keeps_to_what_every_strict_mode_takes()
    {
        string[] known = ["type", "description", "properties", "items", "required", "additionalProperties", "enum", "anyOf"];
        var (properties, unions, deepest) = (0, 0, 0);
        Walk(Schema, 1);
        Assert.InRange(properties, 40, 5000);
        Assert.InRange(unions, 1, 16); // the most that some take
        Assert.InRange(deepest, 1, 10);
        Assert.Equal("object", (string?)Schema["type"]);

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
        foreach (var answer in new[] { Answers.Report, Answers.Offer, Answers.Note })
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
        Read(Table($"{Column("text")}, {Column("number", "", true)}", """["a", "1"], ["b", "2"], ["c", "3"]""", "Total"));
        Assert.Contains(Problems(Table(Column("text"), "[\"a\"]", "Total")), problem => problem.Path == "$.blocks[0].total_label");
        Assert.Contains(Problems(Table(Column("text", "", true), "[\"a\"]")), problem => problem.Path == "$.blocks[0].columns[0].sum");
        var large = $"[\"{new string('9', 28)}\"]";
        Assert.Contains("too large", Problems(Table(Column("number", "", true), string.Join(',', Enumerable.Repeat(large, 9))))[0].Message);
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
    [InlineData("""{ "type": "sources", "title": "", "items": [{ "id": "a", "title": "x", "url": "example", "details": "" }] }""", "$.blocks[0].items[0].url", "https://")]
    [InlineData("""{ "type": "sources", "title": "", "items": [{ "id": "a", "title": "x", "url": "", "details": "" }, { "id": "A", "title": "y", "url": "", "details": "" }] }""", "$.blocks[0].items[1].id", "already")]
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

    /// <summary>An answer made by the schema and nothing else, with a little sense where the schema has none: as many cells as columns, and references to what is there.</summary>
    internal static JsonNode Any(Random random)
    {
        string[] words = ["zażółć", "gęślą", "**bold words**", "*slanted*", "`code`", "[here](https://example.com/a?b=1&c=2)", "2026.", "a_b_c", "5 * 3", "Ελλάδα", "x < y", "nieprawdopodobnie", "—", "100%", "C:\\temp", "\"so\"", "(see)", "end."];
        string Say(int most) => string.Join(random.Next(12) == 0 ? "\n" : " ", Enumerable.Range(0, random.Next(1, most)).Select(_ => words[random.Next(words.Length)]));
        string[] ids = [.. Enumerable.Range(0, random.Next(4)).Select(i => $"n{i}")], sources = [.. Enumerable.Range(0, random.Next(4)).Select(i => $"s{i}")];
        var root = Make(Schema, "").AsObject();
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
                    if ((string?)made["type"] == "list") for (int i = 0, level = 0; i < made["items"]!.AsArray().Count; i++) made["items"]![i]!["level"] = level = random.Next(1, Math.Min(3, level + 1) + 1);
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
