using System.Text;
using System.Text.Json;
using Druk.Fonts;
using Druk.Pages;
using Druk.Tool;

namespace Druk.Tests;

/// <summary>The command line tool and the server for language models.</summary>
public sealed class ToolTests : IDisposable
{
    private const string Meta = "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\",\"io.modelcontextprotocol/clientCapabilities\":{}}";

    private readonly string _folder = Directory.CreateTempSubdirectory("druk-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private Files Confined => new(_folder, confined: true);

    private static Dictionary<string, string> Said(params (string Name, string Value)[] settings) => settings.ToDictionary(one => one.Name, one => one.Value);

    private PrintedFile Printed(string name) => new(File.ReadAllBytes(Path.Combine(_folder, name)));

    [Fact]
    public void A_text_becomes_a_file()
    {
        const string text = """
            # Report

            Sales rose[^1] by **12%** ✅️ 𒀀.

            ```chart
            {"kind": "bars", "names": ["May", "June"], "series": [{"name": "Sold", "values": [1200, 1500.5]}], "unit": "kg", "highlight": "May", "description": "More", "target": {"name": "Plan", "value": 1000}}
            ```

            ## Where

            - [x] here

            ```chart
            {"kind": "pie"}
            ```

            ## Why

            ```qr
            https://example.com
            ```

            [^1]: Again.
            """;
        var settings = Said(("contents", ""), ("numbered", ""), ("justify", ""), ("header", "Above"), ("footer", "Below"), ("author", "A. Writer"), ("page", "a5"), ("landscape", ""), ("accent", "#aa3300"), ("size", "9"), ("watermark", "DRAFT"), ("language", "en-GB"), ("font", "serif"), ("archive", ""));
        var outcome = Report.Make(Confined, Confined, text, "out/report.pdf", settings, false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.StartsWith("out/report.pdf: ", outcome.Text);
        Assert.Contains("There is no chart called 'pie'", outcome.Text);
        Assert.Contains("𒀀", outcome.Text);
        Assert.DoesNotContain("\uFE0F", outcome.Text, StringComparison.Ordinal);
        var said = string.Join('\n', Enumerable.Range(1, Printed("out/report.pdf").Pages.Count).SelectMany(page => Printed("out/report.pdf").Lines(page)));
        foreach (var part in new[] { "Report", "1 Where", "2 Why", "Above", "Below", "1 / ", "DRAFT", "{\"kind\": \"pie\"}", "Again.", "[x]here" }) Assert.True(said.Contains(part, StringComparison.Ordinal), $"{part} is not in\n{said}");
        Assert.True(Report.Make(Confined, Confined, "| a | b |\n|-|-|\n| 1 | 2 |", "table.docx", Said(), false).Done);
        Assert.True(Report.Make(Confined, Confined, "x", "photo.png", Said(), false).Done);
        outcome = Report.Make(Confined, Confined, "Made by ![us](photo.png) and ![us](photo.png)\n\n|a|b|c|d|e|f|\n|-|-|-|-|-|-|\n|1|2|3|4|5|by ![us](photo.png) here|\n\n![us](none.png) too", "small.pdf", Said(("page", "a5")), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.Equal(2, outcome.Text.Split("photo.png").Length); // told once
        Assert.Equal(3, Printed("small.pdf").Numbers.Count(number => Printed("small.pdf").Object(number).Contains("/Alt (us)", StringComparison.Ordinal)));
        Assert.Contains("none.png", outcome.Text, StringComparison.Ordinal);
        Assert.Equal("The text is not here", Printed(Made("The text is not here", "plain.pdf")).Lines(1)[0]);
    }

    [Fact]
    public void Pages_become_pictures()
    {
        const string text = "# One\n\n<!-- pagebreak -->\n\n# Two 𒀀\n\n<!-- pagebreak -->\n\n# Three\n\n<!-- pagebreak -->\n\n# Four\n\n<!-- pagebreak -->\n\n# Five";
        var outcome = Report.Make(Confined, Confined, "# One", "one.png", Said(("width", "300")), false);
        Assert.True(outcome.Done && outcome.Text.StartsWith("one.png: 1 page, ", StringComparison.Ordinal), outcome.Text);
        Assert.Equal(300, Picture.Load(File.ReadAllBytes(Path.Combine(_folder, "one.png"))).Width);
        outcome = Report.Make(Confined, Confined, text, "out/more.png", Said(), false);
        Assert.StartsWith("out/more-1.png to out/more-5.png: 5 pages, ", outcome.Text);
        Assert.Contains("𒀀", outcome.Text);
        Assert.Equal(5, Directory.GetFiles(Path.Combine(_folder, "out"), "more-*.png").Length);
        // One of them is there already, so none is written.
        File.Delete(Path.Combine(_folder, "out/more-1.png"));
        Assert.False(Report.Make(Confined, Confined, text, "out/more.png", Said(), false).Done);
        Assert.False(File.Exists(Path.Combine(_folder, "out/more-1.png")));

        // A model looks at some of them, with a file or without.
        outcome = Report.Make(Confined, Confined, text, "looked.pdf", Said(), false, "1,3-9");
        Assert.True(File.Exists(Path.Combine(_folder, "looked.pdf")));
        Assert.Contains("Pictures of pages 1, 3, 4, 5 of 5 follow.", outcome.Text);
        Assert.Equal(4, outcome.Pictures.Count);
        Assert.All(outcome.Pictures, picture => Assert.True(Picture.Load(picture) is { Width: <= 1000, Height: <= 1500 }));
        outcome = Report.Make(Confined, Confined, text, null, Said(("landscape", "")), false, "1-");
        Assert.Equal(4, outcome.Pictures.Count);
        Assert.Contains("ask for the others by their numbers", outcome.Text);
        Assert.Contains("the document has 5 pages", Report.Make(Confined, Confined, text, null, Said(), false, "8").Text);
        Assert.False(Report.Make(Confined, Confined, text, "wrong.pdf", Said(), false, "all").Done);
        Assert.False(File.Exists(Path.Combine(_folder, "wrong.pdf")));
        foreach (var (name, value) in new[] { ("width", "99"), ("width", "wide"), ("letterhead", "looked.pdf"), ("archive", "") }) Assert.False(Report.Make(Confined, Confined, text, "no.png", Said((name, value)), false).Done);
    }

    [Fact]
    public void A_model_sees_pages()
    {
        var answers = Talk(
            $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"make_document","arguments":{"markdown":"# Hello","look":"1"},{{{Meta}}}}}""",
            $$$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"make_document","arguments":{"markdown":"# Hello","look":1,"output":"b.png","width":200},{{{Meta}}}}}""",
            $$$"""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"make_document","arguments":{"markdown":"# Hello"},{{{Meta}}}}}""");
        foreach (var answer in answers.Take(2))
        {
            var content = answer.GetProperty("result").GetProperty("content");
            Assert.Equal(["text", "image"], content.EnumerateArray().Select(one => one.GetProperty("type").GetString()));
            Assert.Equal("image/png", content[1].GetProperty("mimeType").GetString());
            Assert.Equal(1000, Picture.Load(content[1].GetProperty("data").GetBytesFromBase64()).Width);
        }
        Assert.Equal(200, Picture.Load(File.ReadAllBytes(Path.Combine(_folder, "b.png"))).Width);
        Assert.True(answers[2].GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [Fact]
    public void Formulas_are_set_and_what_cannot_be_is_said()
    {
        var sum = string.Join("+", Enumerable.Range(1, 60).Select(i => $"x_{{{i}}}"));
        var outcome = Report.Make(Confined, Confined, $"# On $a^2$\n\nLet \\(x\\) be ${sum}$.\n\n$$\n\\frac{{a}}{{b}} \\text{{ if }} b\n$$\n\nand $\\foo$ for $5 or $6.", "formulas.pdf", Said(("archive", "")), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.Contains("Line 9: The formula '$\\foo$' is printed as it was written. Druk does not know \\foo", outcome.Text);
        Assert.Contains("is made smaller, because it is long for a line of text", outcome.Text);
        Assert.Contains("for $5 or $6.", string.Join('\n', Printed("formulas.pdf").Lines(1)));
        Assert.True(Report.Make(Confined, Confined, "Let $x$ be\n$$y$$", "formulas.docx", Said(), false).Done);
    }

    [Fact]
    public void Figures_are_made_of_code()
    {
        var losses = new List<string>();
        var figures = new Figures(new(10, 20, 30), "pl", block => new Document { Font = Liberation.Sans, Body = [block] }.ToPdf() is PdfResult.Rejected rejected ? rejected.Message : null);
        var chart = Assert.IsType<Druk.Charts.Chart>(figures.Make("Chart", """{"kind":"line","names":["a",2],"series":[{"name":"x","values":[1,null]},{"kind":"bars","values":[3,4]}],"unit":"%","labels":"all","height":90,"stacked":true,"highlight":"2",}""", losses));
        Assert.Equal((90, true, false, Druk.Charts.Labels.All), (chart.Height, chart.Stacked, chart.Sideways, chart.Labels));
        Assert.Equal("12\u00A0345,5%", chart.Format!(12345.5));
        Assert.Equal("1234,5%", chart.Format!(1234.5));
        Assert.IsType<Druk.Charts.Shares>(figures.Make("chart", """{"kind":"shares","names":["a","b"],"values":[1,2]}""", losses));
        Assert.Equal("abc", Assert.IsType<QrCode>(figures.Make("qr", " abc\n", losses)).Text);
        Assert.IsType<Barcode>(figures.Make("barcode", "5901234123457", losses));
        Assert.Null(figures.Make("json", "{}", losses));
        Assert.Empty(losses);
        string[] wrong = ["", "[]", "{}", "{\"kind\":1}", "{\"kind\":\"line\",\"names\":[]}", "{\"names\":[\"a\"],\"series\":[{\"values\":[\"1\"]}]}", "{\"kind\":\"shares\",\"names\":[\"a\"],\"values\":[1,2]}", "{\"kind\":\"shares\",\"names\":[\"a\"],\"series\":[1]}"];
        foreach (var one in wrong) Assert.Null(figures.Make("chart", one, losses));
        Assert.Equal(wrong.Length, losses.Count);
        // Nothing is passed over quietly.
        losses.Clear();
        const string Good = "\"names\":[\"a\",\"b\"],\"series\":[{\"name\":\"x\",\"values\":[1,2]}]";
        Assert.NotNull(figures.Make("chart", $"{{{Good}}}", losses));
        foreach (var (more, problem) in new[]
        {
            ("\"title\":\"A\"", "'title' is not known"), ("\"labels\":\"auto\"", "not 'auto'"), ("\"highlight\":\"c\"", "'c'"), ("\"target\":{\"name\":\"P\",\"value\":\"1\"}", "target"), ("\"height\":-5", "height"),
        }) Assert.True(figures.Make("chart", $"{{{Good},{more}}}", losses) is null && losses[^1].Contains(problem, StringComparison.Ordinal), $"{more}: {losses.LastOrDefault()}");
        foreach (var (whole, problem) in new[]
        {
            ("""{"names":["a","b"],"series":[{"name":"x","values":[1]}]}""", "2 names and 1 values"), ("""{"names":["a"],"series":[{"name":"x","kind":"lines","values":[1]}]}""", "'lines'"),
            ("""{"kind":"shares","names":["a"],"values":[null]}""", "has no value"), ("""{"kind":"shares","names":["a"],"values":[1],"height":9}""", "'height'"),
        }) Assert.True(figures.Make("chart", whole, losses) is null && losses[^1].Contains(problem, StringComparison.Ordinal), $"{whole}: {losses.LastOrDefault()}");
        Assert.Null(figures.Make("barcode", "zażółć", losses));
        Assert.StartsWith("The barcode of 'zażółć' is printed as the text", losses[^1]);
    }

    private string Made(string text, string name)
    {
        var outcome = Report.Make(Confined, Confined, text, name, Said(), true);
        Assert.True(outcome.Done, outcome.Text);
        return name;
    }

    [Theory]
    [InlineData("a.txt", "", "", "must end with .pdf, .docx or .png")]
    [InlineData("a.pdf", "size", "50", "from 6 to 20")]
    [InlineData("a.pdf", "size", "NaN", "from 6 to 20")]
    [InlineData("a.pdf", "accent", "red", "#1B5FAA")]
    [InlineData("a.pdf", "page", "b4", "There is no paper")]
    [InlineData("a.pdf", "font", "none.ttf", "There is no file")]
    [InlineData("a.pdf", "font", "none.ttc#Name", "There is no file")]
    [InlineData("a.pdf", "fallback", "text.md", "cannot be used")]
    [InlineData("a.pdf", "letterhead", "text.md", "cannot be opened")]
    [InlineData("a.docx", "letterhead", "text.md", "Only PDF")]
    [InlineData("a.docx", "archive", "", "Only PDF")]
    [InlineData("../a.pdf", "", "", "is outside the folder")]
    [InlineData("a.pdf", "accent", "###1B5FAA", "#1B5FAA")]
    public void What_cannot_be_is_said_and_nothing_is_written(string output, string setting, string value, string problem)
    {
        File.WriteAllText(Path.Combine(_folder, "text.md"), "# Text");
        var outcome = Report.Make(Confined, Confined, "# Text", output, setting.Length == 0 ? Said() : Said((setting, value)), true);
        Assert.False(outcome.Done);
        Assert.Contains(problem, outcome.Text);
        Assert.Single(Directory.GetFileSystemEntries(_folder));
        Assert.False(Report.Make(Confined, Confined, " \n", "a.pdf", Said(), true).Done);
    }

    [Fact]
    public void A_font_brings_those_beside_it()
    {
        File.WriteAllBytes(Path.Combine(_folder, "One-Regular.ttf"), Fonts("LiberationMono-Regular"));
        File.WriteAllBytes(Path.Combine(_folder, "One-Bold.ttf"), Fonts("LiberationMono-Bold"));
        var outcome = Report.Make(Confined, Confined, "a **b** *c*", "a.pdf", Said(("font", "One-Regular.ttf")), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.Contains("there is no italic and no bold italic one", outcome.Text);
        Assert.Equal(2, Printed("a.pdf").Text(1).Where(piece => piece.Text is "a" or "b" or "c").Select(piece => piece.Font).Distinct().Count());

        // The same from one file with several fonts, among them one of another family.
        File.WriteAllBytes(Path.Combine(_folder, "All.ttc"), FontTests.Collected(Fonts("LiberationSans-Bold"), Fonts("LiberationMono-Bold"), Fonts("LiberationMono-Italic"), Fonts("LiberationMono-Regular")));
        outcome = Report.Make(Confined, Confined, "a **b** *c*", "b.pdf", Said(("font", "All.ttc")), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.Contains("no bold italic one", outcome.Text);
        Assert.DoesNotContain("no italic", outcome.Text);
        Assert.Equal(["LiberationMono", "LiberationMono-Bold", "LiberationMono-Italic"], Printed("b.pdf").Text(1).Where(piece => piece.Text.Trim() is "a" or "b" or "c").Select(piece => piece.Font[(piece.Font.IndexOf('+') + 1)..]).Order(StringComparer.Ordinal));
        Assert.True(Report.Make(Confined, Confined, "a", "c.pdf", Said(("font", "All.ttc#LiberationSans-Bold")), false).Done);
        File.WriteAllBytes(Path.Combine(_folder, "Twice.TTC"), FontTests.Collected(Fonts("LiberationSans-Bold"), Fonts("LiberationSans-Bold")));
        Assert.True(Report.Make(Confined, Confined, "a", "e.pdf", Said(("font", "Twice.TTC#LiberationSans-Bold#2")), false).Done);
        outcome = Report.Make(Confined, Confined, "a", "d.pdf", Said(("font", "All.ttc#Arial")), false);
        Assert.Contains("There is no font 'Arial' in the file. There is: LiberationSans-Bold, LiberationMono-Bold", outcome.Text);

        static byte[] Fonts(string name)
        {
            using var stream = typeof(Liberation).Assembly.GetManifestResourceStream(name)!;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
    }

    [Fact]
    public void Files_outside_the_folder_do_not_exist()
    {
        var outside = Directory.CreateTempSubdirectory("druk-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "secret.txt"), "secret");
            Directory.CreateDirectory(Path.Combine(_folder, "in"));
            File.WriteAllText(Path.Combine(_folder, "in", "a.txt"), "a");
            string[] names = [Path.Combine(outside, "secret.txt"), "../" + Path.GetFileName(outside) + "/secret.txt", "in/../../" + Path.GetFileName(outside) + "/secret.txt", _folder + "x/a.txt", "", ".", "..", "a\0b", "in/a.txt:x"];
            foreach (var name in names) Assert.Null(Confined.Read(name, out _));
            Assert.NotNull(Confined.Read("in/a.txt", out _));
            Assert.NotNull(Confined.Read(Path.Combine(_folder, "in", "a.txt"), out _));
            Assert.NotNull(Confined.Beside("in/b.md").Read("a.txt", out _));
            Assert.Null(Confined.Beside("in/b.md").Read("../../a.txt", out _));
            File.WriteAllText(Path.Combine(_folder, "above.txt"), "a");
            Assert.NotNull(Confined.Beside("in/b.md").Read("../above.txt", out _));
            Assert.NotNull(Confined.Write("in/a.txt", [1], replace: false));
            Assert.Equal("a", File.ReadAllText(Path.Combine(_folder, "in", "a.txt")));
            Assert.Null(Confined.Write("in/a.txt", [1], replace: true));
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(_folder, "link"), outside);
                File.CreateSymbolicLink(Path.Combine(_folder, "nowhere.pdf"), Path.Combine(outside, "new.pdf"));
                File.CreateSymbolicLink(Path.Combine(_folder, "file.txt"), Path.Combine(outside, "secret.txt"));
            }
            catch (IOException)
            {
                return; // Windows asks for a right that not everybody has
            }
            Assert.Null(Confined.Read("link/secret.txt", out _));
            Assert.Null(Confined.Read("file.txt", out var problem));
            Assert.Contains("goes through a link", problem);
            Assert.NotNull(Confined.Write("link/new.txt", [1], replace: true));
            Assert.NotNull(Confined.Write("file.txt", [1], replace: true));
            Assert.NotNull(Confined.Write("nowhere.pdf", [1], replace: true));
            Assert.Equal("secret", File.ReadAllText(Path.Combine(outside, "secret.txt")));
            Assert.Single(Directory.GetFiles(outside));
            Assert.DoesNotContain("link", Confined.List(null).Text);
            Assert.DoesNotContain("file.txt", Confined.List(null).Text);
            Directory.Delete(Path.Combine(_folder, "link"));
        }
        finally
        {
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public void Files_are_listed_and_written_whole()
    {
        Assert.Equal("There are no files yet.", Confined.List(null).Text);
        Assert.Null(Confined.Write("in/b.txt", [1, 2], replace: false));
        Assert.Null(Confined.Write("a.txt", new byte[1234], replace: false));
        Assert.Equal("a.txt (1,234 bytes)\nin/b.txt (2 bytes)", Confined.List(null).Text);
        Assert.Equal("in/b.txt (2 bytes)", Confined.List("in").Text);
        Assert.False(Confined.List("..").Done);
        Assert.False(Confined.List("none").Done);
        Assert.Equal(2, Directory.GetFileSystemEntries(_folder).Length); // nothing is left behind
        Assert.Contains("already", Confined.Refuses("a.txt", replace: false));
        Assert.Contains("is a folder", Confined.Refuses("in", replace: true));
        Assert.Null(Confined.Refuses("a.txt", replace: true));
        File.WriteAllBytes(Path.Combine(_folder, "empty.pdf"), []);
        Assert.Null(Confined.Read("empty.pdf", out var problem));
        Assert.Contains("is empty", problem);
    }

    [Fact]
    public void Pictures_come_only_from_files_beside_the_text()
    {
        File.WriteAllText(Path.Combine(_folder, "a.svg"), """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><path d="M0 0H10V10Z"/></svg>""");
        var outcome = Report.Make(Confined, Confined, "![a](a%2esvg) and\n\n![a](a.svg)\n\n![b](//server/share/a.png)\n\n![c](%5c%5cserver%5cshare%5ca.png)\n\n![d](https://example.com/a.png)\n\n![e](data:image/png;base64,AAAA)", "a.pdf", Said(), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.Equal(4, outcome.Text.Split("Pictures are read only from files beside the text").Length - 1);
        Assert.Contains("a.svg", string.Join(' ', Confined.List(null).Text));
    }

    [Fact]
    public void Pages_are_picked()
    {
        Assert.Equal([0, 1, 2, 6, 8, 9], Joining.Pick("1-3, 7,9-", 10));
        Assert.Equal([4, 3, 2, 0, 0], Joining.Pick("5-3,1,1", 5));
        Assert.Equal([0, 1], Joining.Pick(null, 2));
        Assert.Equal([0, 1], Joining.Pick("-2", 5));
        Assert.Equal([0, 1, 2], Joining.Pick(" 1 - 3 ", 5));
        foreach (var wrong in new[] { "0", "6", "-", "a", "1-2-3", "1,,2", ",", "1.5", "99999999999", "+1" }) Assert.Null(Joining.Pick(wrong, 5));
        Assert.Equal(new Piece("a.pdf", "2-5,8"), Commands.Piece("a.pdf:2-5,8"));
        Assert.Equal(new Piece(@"C:\a.pdf"), Commands.Piece(@"C:\a.pdf"));
        Assert.Equal(new Piece(@"C:\a.pdf", "1"), Commands.Piece(@"C:\a.pdf:1"));
        Assert.Equal(new Piece("a:b.pdf"), Commands.Piece("a:b.pdf"));
    }

    [Fact]
    public void Files_are_joined_and_described()
    {
        Made("# One\n\n<!-- pagebreak -->\n\nTwo\n\n<!-- pagebreak -->\n\nThree", "a.pdf");
        Made("Paid", "stamp.pdf");
        Assert.True(Report.Make(Confined, Confined, "Small", "b.pdf", Said(("page", "a5"), ("landscape", ""), ("letterhead", "stamp.pdf")), false).Done);
        var outcome = Joining.Join(Confined, [new("a.pdf", "3-2"), new("b.pdf", Turn: 90)], "all.pdf", Said(("stamp", "stamp.pdf"), ("title", "All")), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.Equal(3, Assert.IsType<OpenResult.Opened>(PdfPages.Open(File.ReadAllBytes(Path.Combine(_folder, "all.pdf")))).Pages.Count);
        var about = Joining.Describe(Confined, "all.pdf", null).Text.Split('\n');
        Assert.Equal(["- pages 1-2: 210 × 297 mm (A4)", "- page 3: 148 × 210 mm (A5)"], about.Skip(1));
        Assert.False(Joining.Join(Confined, [new("a.pdf", "4")], "x.pdf", Said(), false).Done);
        Assert.False(Joining.Join(Confined, [new("a.pdf", Turn: 45)], "x.pdf", Said(), false).Done);
        Assert.False(Joining.Join(Confined, [new("a.pdf")], "all.pdf", Said(), false).Done);
        Assert.False(Joining.Join(Confined, [], "x.pdf", Said(), false).Done);
        Assert.False(Joining.Describe(Confined, "none.pdf", null).Done);
    }

    [Fact]
    public void What_changed_is_shown_and_said()
    {
        File.WriteAllText(Path.Combine(_folder, "old.md"), "# Contract\n\n## Payment\n\nThe buyer pays 40,000 within 14 days.\n\n## Place\n\nThis part goes away entirely.");
        const string text = "# Contract\n\n## Payment\n\nThe buyer pays 40,000 within 30 days.\n\n## Place\n";
        var outcome = Report.Make(Confined, Confined, text, "new.pdf", Said(("since", "old.md"), ("numbered", "")), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.Contains("\nChanged since 'old.md', 2 places:\n- 1 Payment: 14 -> 30\n- 2 Place: gone: This part goes away entirely.", outcome.Text);
        Assert.Contains(Printed("new.pdf").Lines(1), line => line.Contains("1430", StringComparison.Ordinal) || line.Contains("14 30", StringComparison.Ordinal));
        outcome = Report.Make(Confined, Confined, text, "new.docx", Said(("since", "old.md")), false);
        Assert.True(outcome.Done, outcome.Text);
        using (var word = System.IO.Compression.ZipFile.OpenRead(Path.Combine(_folder, "new.docx")))
        using (var reader = new StreamReader(word.GetEntry("word/document.xml")!.Open())) Assert.Contains("<w:del ", reader.ReadToEnd(), StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_folder, "same.md"), text);
        Assert.EndsWith("\nNothing has changed since 'same.md'.", Report.Make(Confined, Confined, text, "same.pdf", Said(("since", "same.md")), false).Text);
        Assert.False(Report.Make(Confined, Confined, text, "x.pdf", Said(("since", "none.md")), false).Done);
        Assert.False(Report.Make(Confined, Confined, text, "x.pdf", Said(("since", "../old.md")), false).Done);
    }

    [Fact]
    public void Files_become_a_bundle()
    {
        Made("# One\n\n<!-- pagebreak -->\n\nTwo", "a.pdf");
        Made("Three", "b.pdf");
        var outcome = Joining.Join(Confined, [new("a.pdf"), new("b.pdf", Name: "Faktura"), new("a.pdf", "2")], "all.pdf", Said(("contents", ""), ("language", "pl"), ("title", "Załączniki")), false);
        Assert.True(outcome.Done, outcome.Text);
        Assert.StartsWith("all.pdf: 5 pages, ", outcome.Text);
        Assert.Contains("\n- 1. a: pages 2-3\n- 2. Faktura: page 4\n- 3. a: page 5", outcome.Text);
        Assert.Equal(5, Assert.IsType<OpenResult.Opened>(PdfPages.Open(File.ReadAllBytes(Path.Combine(_folder, "all.pdf")))).Pages.Count);
        var page = new BundlePage { Enclosure = 1, Name = "a", Number = 2, Count = 5, NumberInBundle = 3, CountInBundle = 6, Size = new(595, 842) };
        Assert.Equal(("Załącznik 1, str. 2 z 5", "Enclosure 1, page 2 of 5"), (BundleWords.Polish.Stamp(page), new BundleWords().Stamp(page)));
        Assert.False(Joining.Join(Confined, [new("a.pdf")], "all.pdf", Said(("contents", "")), false).Done);
        foreach (var said in new[] { Said(("language", "pl")), Said(("max-size", "10")), Said(("contents", ""), ("max-size", "no")), Said(("contents", ""), ("max-size", "0")), Said(("contents", ""), ("language", "de")) })
            Assert.False(Joining.Join(Confined, [new("a.pdf")], "x.pdf", said, false).Done);

        var answer = Talk($$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"join_pdf","arguments":{"output":"m.pdf","files":[{"file":"a.pdf","name":"Contract"},{"file":"b.pdf"}],"contents":true,"max-size":2},{{{Meta}}}}}""")[0].GetProperty("result");
        Assert.False(answer.TryGetProperty("isError", out var wrong) && wrong.GetBoolean(), answer.ToString());
        Assert.Contains("1. Contract: pages 2-3", answer.ToString(), StringComparison.Ordinal);
    }

    private JsonElement[] Talk(params string[] messages)
    {
        using var output = new MemoryStream();
        new Server(Confined, "1.0").Run(new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\r\n", messages))), output);
        return [.. Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonDocument.Parse(line).RootElement)];
    }

    [Fact]
    public void A_model_is_not_told_where_the_folder_is()
    {
        // The way to it mostly has the name of a person in it.
        Directory.CreateDirectory(Path.Combine(_folder, "sub"));
        File.WriteAllText(Path.Combine(_folder, "sub", "text.md"), "# Text");
        var said = new List<string> { Talk($$$"""{"jsonrpc":"2.0","id":1,"method":"server/discover","params":{{{{Meta}}}}}""")[0].ToString() };
        foreach (var name in new[] { "../out.pdf", "sub", "none.txt", Path.GetTempPath(), "sub/text.md/more" })
        {
            said.Add(Confined.List(name).Text);
            said.Add(Report.Make(Confined, Confined, "# Text", name, Said(), false).Text);
            _ = Confined.Read(name, out var problem);
            said.Add(problem);
        }
        var own = Path.GetFileName(Path.TrimEndingDirectorySeparator(_folder));
        Assert.All(said, one => Assert.DoesNotContain(own, one, StringComparison.OrdinalIgnoreCase));

        // One that knows it may say it.
        foreach (var name in new[] { "", ".", _folder, _folder + Path.DirectorySeparatorChar }) Assert.Contains("sub/text.md", Confined.List(name).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_model_is_served_without_a_greeting()
    {
        var answers = Talk(
            $$$"""{"jsonrpc":"2.0","id":"d","method":"server/discover","params":{{{{Meta}}}}}""",
            $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{{{{Meta}}}}}""",
            $$$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"make_document","arguments":{"output":"a.pdf","markdown":"# Hello","numbered":true,"landscape":false,"size":11},{{{Meta}}}}}""",
            $$$"""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":2}}""",
            $$$"""{"jsonrpc":"2.0","id":3,"method":"ping","params":{{{{Meta}}}}}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":5,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"1900-01-01"}}}""",
            $$$"""{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"none",{{{Meta}}}}}""");
        Assert.Equal(["d", "1", "2", "3", "4", "5", "6"], answers.Select(answer => answer.GetProperty("id").ToString()));
        Assert.Equal("2026-07-28", answers[0].GetProperty("result").GetProperty("supportedVersions")[0].GetString());
        foreach (var answer in answers.Take(3))
        {
            Assert.Equal("complete", answer.GetProperty("result").GetProperty("resultType").GetString());
            Assert.Equal("druk", answer.GetProperty("result").GetProperty("_meta").GetProperty("io.modelcontextprotocol/serverInfo").GetProperty("name").GetString());
        }
        Assert.Equal(["make_document", "join_pdf", "describe_pdf", "read_docx", "revise_docx", "compare_docx", "list_files"], answers[1].GetProperty("result").GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()!));
        Assert.True(answers[1].GetProperty("result").GetProperty("ttlMs").GetInt32() > 0);
        Assert.False(answers[2].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal("Hello", Printed("a.pdf").Lines(1)[0]);
        Assert.Equal([-32601, -32602, -32022, -32602], answers.Skip(3).Select(answer => answer.GetProperty("error").GetProperty("code").GetInt32()));
        Assert.Equal("1900-01-01", answers[5].GetProperty("error").GetProperty("data").GetProperty("requested").GetString());
    }

    [Fact]
    public void Older_clients_are_served_too()
    {
        File.WriteAllText(Path.Combine(_folder, "text.md"), "\uFEFF# From a file");
        var answers = Talk(
            """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"x","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":1,"method":"ping"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"make_document","arguments":{"output":"a.pdf","source":"text.md"}}}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"join_pdf","arguments":{"output":"b.pdf","files":["a.pdf",{"file":"a.pdf","pages":"1","turn":180}]}}}""",
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"describe_pdf","arguments":{"file":"b.pdf"}}}""",
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"make_document","arguments":{"output":"a.pdf","markdown":"x"}}}""",
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"make_document","arguments":{"output":"c.pdf","markdown":"x","colour":"red"}}}""",
            """{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"make_document","arguments":{"output":"c.pdf"}}}""",
            """{"jsonrpc":"2.0","id":9,"method":"initialize","params":{"protocolVersion":"2030-01-01"}}""",
            "nonsense", "[]", "{}", "", """{"id":null,"method":"x"}""", """{"id":1,"result":{}}""",
            """{"id":20,"method":"tools/call","params":{"name":"join_pdf","arguments":{"output":"d.pdf","files":[{"file":"a.pdf","pages":1,"turn":"90"}]}}}""",
            """{"id":21,"method":"tools/call","params":{"name":"join_pdf","arguments":{"output":"e.pdf","files":[{"file":"a.pdf","rotate":90}]}}}""",
            """{"id":22,"method":"tools/call","params":{"name":"describe_pdf","arguments":{"file":"a.pdf","text":true}}}""",
            """{"id":23,"method":"tools/call","params":{"name":"join_pdf","arguments":{"output":"e.pdf","files":["a.pdf"],"replace":"yes"}}}""",
            """{"id":24,"method":"tools/call","params":{"name":"list_files","arguments":{}}}""");
        Assert.Equal("2025-06-18", answers[0].GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal("{}", answers[1].GetProperty("result").ToString());
        Assert.False(answers[2].GetProperty("result").TryGetProperty("resultType", out _));
        Assert.Equal([false, false, false, true, true, true], answers.Skip(3).Take(6).Select(answer => answer.GetProperty("result").GetProperty("isError").GetBoolean()));
        Assert.Contains("2 pages", answers[5].GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Contains("already", answers[6].GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Contains("no setting called 'colour'", answers[7].GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("2025-11-25", answers[9].GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal([-32700, -32600, -32600, -32600], answers.Skip(10).Take(4).Select(answer => answer.GetProperty("error").GetProperty("code").GetInt32()));
        Assert.Equal([false, true, true, true, false], answers.Skip(14).Select(answer => answer.GetProperty("result").GetProperty("isError").GetBoolean()));
        Assert.Contains("'rotate'", answers[15].GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Contains("d.pdf (", answers[18].GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("From a file", Printed("a.pdf").Lines(1)[0]);
    }

    [Fact]
    public void No_message_stops_the_server()
    {
        string[] values = ["null", "1", "-1.5e300", "\"\"", "\"a.pdf\"", "\"1-\"", "true", "[]", "{}", "[null]", "[{\"file\":\"a.pdf\"}]", "\"# A\\n\\n```chart\\n{}\\n```\"", "[[[]]]", "\"\\ud83d\\ude00\"", "99999999999999999999"];
        Made("a", "a.pdf");
        var names = Tools.All.SelectMany(tool => tool.Inputs.Select(input => input.Name)).Distinct().ToArray();
        var random = new Random(1);
        var messages = Enumerable.Range(0, 1500).Select(i =>
        {
            var said = string.Join(',', Enumerable.Range(0, random.Next(5)).Select(_ => names[random.Next(names.Length)]).Distinct().Where(name => name != "output").Select(name => $"\"{name}\":{values[random.Next(values.Length)]}").Append("\"output\":\"x.pdf\"").Append("\"replace\":true").DistinctBy(one => one.Split(':')[0]));
            return $$$"""{"jsonrpc":"2.0","id":{{{i}}},"method":"tools/call","params":{"name":"{{{Tools.All[random.Next(Tools.All.Length)].Name}}}","arguments":{{{(random.Next(20) == 0 ? values[random.Next(values.Length)] : "{" + said + "}")}}},{{{Meta}}}}}""";
        }).ToArray();
        var answers = Talk(messages);
        Assert.Equal(1500, answers.Length);
        Assert.All(answers.Index(), one => Assert.True(one.Item.TryGetProperty("result", out _), $"{messages[one.Index]}\n{one.Item}"));
        Assert.Contains(answers, answer => !answer.GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [Fact]
    public void A_contract_of_others_is_read_changed_and_compared()
    {
        Assert.True(Report.Make(Confined, Confined, "# Contract\n\nThe rent is 2,000.\n\n1. First.\n2. Second.\n", "sent.docx", Said(), false).Done);
        var read = Wording.Read(Confined, "sent.docx", 1, null, all: false);
        Assert.True(read.Done, read.Text);
        Assert.Contains("] The rent is 2,000.\n", read.Text, StringComparison.Ordinal);
        var number = int.Parse(read.Text.Split('\n').Single(line => line.Contains("The rent", StringComparison.Ordinal)).Split(']')[0][1..], System.Globalization.CultureInfo.InvariantCulture);

        string Edits(string old) => $$"""{"edits":[{"type":"words","paragraph":{{number}},"old":"{{old}}","new":"1,800","comment":"Too much."}]}""";
        Assert.Contains("does not say '3,000'", Wording.Revise(Confined, "sent.docx", "back.docx", Edits("3,000"), null, false).Text, StringComparison.Ordinal);
        var revised = Wording.Revise(Confined, "sent.docx", "back.docx", Edits("2,000"), "A. Tenant", false);
        Assert.True(revised.Done, revised.Text);
        Assert.StartsWith("back.docx: 1 change and 1 comment by A. Tenant.", revised.Text, StringComparison.Ordinal);
        Assert.False(Wording.Revise(Confined, "sent.docx", "back.docx", Edits("2,000"), null, false).Done); // there is one already
        Assert.False(Wording.Revise(Confined, "sent.docx", "SENT.docx".ToLowerInvariant(), Edits("2,000"), null, true).Done); // never over the file that is read
        Assert.Contains("~ comment of A. Tenant on \"1,800\": Too much.", Wording.Read(Confined, "back.docx", 1, null, all: false).Text, StringComparison.Ordinal);

        Assert.Contains("\n\nThe rent is {=={--2,000--}{++1,800++}{>>A. Tenant<<}==}{>>A. Tenant: Too much.<<}.\n\n1. First.\n2. Second.", Wording.Whole(Confined, "back.docx", isMarkdown: true).Text, StringComparison.Ordinal);
        Assert.Equal("Contract\nThe rent is 1,800.\n1. First.\n2. Second.", Wording.Whole(Confined, "back.docx", isMarkdown: false).Text);
        Assert.False(Wording.Whole(Confined, "none.docx", isMarkdown: true).Done);

        Assert.StartsWith("marked.docx: 1 change and 0 comments", Wording.Compare(Confined, "sent.docx", "back.docx", "marked.docx", null, false).Text, StringComparison.Ordinal);
        Assert.StartsWith("The words of both files are the same", Wording.Compare(Confined, "sent.docx", "sent.docx", "same.docx", null, false).Text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_folder, "same.docx")));
        Assert.False(Wording.Read(Confined, "../else.docx", 1, null, all: false).Done);

        // A long one comes in parts, and the next begins where the last one ends.
        Assert.True(Report.Make(Confined, Confined, string.Join("\n\n", Enumerable.Range(1, 1500).Select(i => $"Clause {i} says that the party pays within {i} days of the day of the invoice.")), "long.docx", Said(), false).Done);
        var (from, parts) = (1, new StringBuilder());
        for (var part = Wording.Read(Confined, "long.docx", 1, null, all: false).Text; ; part = Wording.Read(Confined, "long.docx", from, null, all: false).Text)
        {
            var end = part.IndexOf("=== The file goes on", StringComparison.Ordinal);
            parts.Append(end < 0 ? part : part[..end]);
            if (end < 0) break;
            Assert.True(part.Length < 61_000);
            from = int.Parse(part[end..].Split(' ')[^2].TrimEnd('.'), System.Globalization.CultureInfo.InvariantCulture);
        }
        Assert.Equal(Wording.Read(Confined, "long.docx", 1, null, all: true).Text, parts.ToString());
    }

    [Fact]
    public void A_file_of_others_keeps_its_kind_and_is_not_written_over()
    {
        Assert.True(Report.Make(Confined, Confined, "# Contract\n\n" + string.Concat(Enumerable.Range(1, 400).Select(i => $"Paragraph {i} of them. {new string('x', 300)}\n\n")), "sent.docx", Said(), false).Done);
        File.Copy(Path.Combine(_folder, "sent.docx"), Path.Combine(_folder, "macro.docm"));
        const string Edits = """{"edits":[{"type":"words","paragraph":2,"old":"Paragraph 1 ","new":"The first "}]}""";
        Assert.Contains(".docm", Wording.Revise(Confined, "macro.docm", "out.docx", Edits, null, false).Text, StringComparison.Ordinal);
        Assert.True(Wording.Revise(Confined, "macro.docm", "out.docm", Edits, null, false).Done);
        Assert.Contains("is the file that is read", Wording.Revise(Confined, "sent.docx", "sent.docx", Edits, null, true).Text, StringComparison.Ordinal);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) Assert.Contains("is the file that is read", Wording.Revise(Confined, "sent.docx", "SENT.docx", Edits, null, true).Text, StringComparison.Ordinal);

        // All parts of a long file together are the file, and the last one does not ask to go on.
        var (first, seen) = (1, new List<string>());
        for (var round = 0; round < 50; round++)
        {
            var read = Wording.Read(Confined, "sent.docx", first, null, all: false);
            Assert.True(read.Done, read.Text);
            var lines = read.Text.Split('\n');
            seen.AddRange(lines.Where(line => line.StartsWith('[')));
            if (!lines[^1].StartsWith("=== The file goes on", StringComparison.Ordinal)) break;
            first = int.Parse(lines[^1].Split(' ')[^2].TrimEnd('.'), System.Globalization.CultureInfo.InvariantCulture);
        }
        Assert.True(first > 1);
        Assert.Equal(Wording.Read(Confined, "sent.docx", 1, null, all: true).Text.Split('\n').Where(line => line.StartsWith('[')), seen);
    }
}
