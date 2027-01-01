using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Druk.Fonts;
using Druk.Live;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Pages as SVG and the live preview. How the pages look is for eng/judge.py, which compares them with the PDF.</summary>
public class PreviewTests
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg", Link = "http://www.w3.org/1999/xlink";

    private static SvgResult.Done Draw(Document document, SvgOptions? options = null)
    {
        var result = document.ToSvg(options);
        return Assert.IsType<SvgResult.Done>(result);
    }

    private static XElement Page(Document document, SvgOptions? options = null) => Check(Draw(document, options).Pages[0]);

    /// <summary>Whether it is a picture that is safe wherever it is shown: XML, every name there once, nothing that runs and nothing from outside.</summary>
    private static XElement Check(SvgPage page)
    {
        var root = XDocument.Parse(page.ToString(), LoadOptions.PreserveWhitespace).Root!;
        Assert.Equal(Svg + "svg", root.Name);
        var names = root.DescendantsAndSelf().Attributes("id").Select(id => id.Value).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        foreach (var element in root.DescendantsAndSelf())
        {
            Assert.Equal(Svg, element.Name.Namespace);
            Assert.Contains(element.Name.LocalName, (string[])["svg", "defs", "g", "path", "use", "image", "text", "a", "rect", "title", "clipPath", "mask", "linearGradient", "radialGradient", "stop"]);
            Assert.DoesNotContain(element.Attributes(), attribute => attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase) || attribute.Name.LocalName == "style");
            if (element.Attribute(Link + "href")?.Value is not { } lead) continue;
            if (element.Name == Svg + "use") Assert.Contains(lead[1..], names);
            else if (element.Name == Svg + "image") Assert.Matches("^data:image/(png|jpeg);base64,", lead);
            else Assert.Equal(Svg + "a", element.Name);
        }
        foreach (var name in root.Descendants().Attributes().Select(one => one.Value).Where(value => value.StartsWith("url(", StringComparison.Ordinal))) Assert.Contains(name[5..^1], names);
        return root;
    }

    // Pages

    [Fact]
    public void Samples_are_pictures_on_their_own()
    {
        foreach (var (name, document) in FileTests.Samples())
        {
            var done = Draw(document);
            var printed = (document with { Attachments = [] }).Print();
            Assert.Equal(printed.Pages, done.TotalPages);
            Assert.Equal(Enumerable.Range(1, done.TotalPages), done.Pages.Select(page => page.Number));
            foreach (var page in done.Pages.Take(20)) Check(page);
            Assert.True(done.Pages.Select(page => page.Bytes).SequenceEqual(Draw(document).Pages.Select(page => page.Bytes), ByBytes), name);
        }
    }

    private static readonly IEqualityComparer<byte[]> ByBytes = EqualityComparer<byte[]>.Create((one, other) => one.AsSpan().SequenceEqual(other));

    [Fact]
    public void Documents_of_anything_are_drawn_or_refused_as_the_PDF_is()
    {
        var picture = Picture.Load(PngMaker.Make(6, 8, false, 9, 9, false, new(8)).File);
        Parallel.For(0, 400, seed =>
        {
            var (document, _) = RefusalTests.Any(seed, picture);
            var options = new PdfOptions { MaxPages = 300 };
            switch (document.ToPdf(options), document.ToSvg(new() { MaxPages = 300, ShowBlocks = seed % 2 == 0 }))
            {
                case (PdfResult.Done pdf, SvgResult.Done svg):
                    Assert.Equal(pdf.Pages, svg.TotalPages);
                    foreach (var page in svg.Pages.Take(5)) Check(page);
                    break;
                case (PdfResult.Rejected pdf, SvgResult.Rejected svg):
                    Assert.Equal((pdf.Reason, pdf.Message, pdf.Where, pdf.Others.Count), (svg.Reason, svg.Message, svg.Where, svg.Others.Count));
                    break;
                default:
                    Assert.Fail($"seed {seed}: one is refused and the other is not");
                    break;
            }
        });
    }

    [Fact]
    public void Nothing_left_out_by_a_program_makes_an_exception()
    {
        var gradient = new Paint.Linear(0, 0, 9, 9, new Paint.Stop(0, Colour.Black), new Paint.Stop(1, Colour.White with { Opacity = 0.2 }));
        var document = Document(new Heading(1, "a") { Id = "x" }, new Paragraph(new Druk.Link("#x", "c"), new Druk.Link("https://example.com/", "d")), new Drawing(50, 50, new Shape.Label("w", 5, 20), new Shape.Group(new Shape.Rectangle(1, 1, 9, 9) { Fill = gradient }) { Opacity = 0.5, Clip = new Shape.Polyline((1, 1), (20, 20), (1, 20)) }),
            new Image(Picture.Load(PngMaker.Make(6, 8, false, 4, 4, false, new(1)).File))) with { Title = "t", Language = "pl", Page = new() { Header = "h", Watermark = new("u") } };
        Page(document);
        foreach (var broken in RefusalTests.Without(document).Cast<Document>()) Assert.Equal(broken.ToPdf() is PdfResult.Done, broken.ToSvg() is SvgResult.Done);
    }

    [Fact]
    public void Words_from_the_document_stay_words()
    {
        const string Evil = "\"/></text><script>alert(1)</script>&lt;'";
        var root = Page(Document(new Paragraph(Evil), new Paragraph(new Druk.Link("https://example.com/?a=1&b=\"<2>", "x")) { Id = Evil }) with { Title = Evil }, new() { ShowBlocks = true });
        Assert.Equal(Evil, string.Concat(root.Elements(Svg + "text").First().Value));
        Assert.Equal(Evil + " (1/1)", root.Attribute("aria-label")!.Value);
        Assert.Equal("Body[1] #" + Evil, root.Descendants(Svg + "title").Last().Value);
        Assert.StartsWith("https://example.com/?a=1&b=", root.Descendants(Svg + "a").Single().Attribute(Link + "href")!.Value, StringComparison.Ordinal);
        Assert.IsType<SvgResult.Rejected>(Document(new Paragraph(new Druk.Link("javascript:alert(1)", "x"))).ToSvg());
    }

    [Fact]
    public void Words_lie_over_their_letters_and_can_be_left_out()
    {
        var root = Page(Document("Zażółć gęślą jaźń", "of 7"));
        Assert.Equal(["Zażółć gęślą jaźń", "of 7"], root.Elements(Svg + "text").Select(text => text.Value));
        Assert.All(root.Elements(Svg + "text"), text => Assert.Equal("0", text.Attribute("fill-opacity")!.Value));
        Assert.Empty(Page(Document("a"), new() { Text = false }).Descendants(Svg + "text"));
    }

    [Fact]
    public void Links_lead_from_page_to_page()
    {
        var document = Document(new Paragraph(new Druk.Link("#end", "there")), new PageBreak(), new Paragraph("here") { Id = "end" });
        var pages = Draw(document, new() { Prefix = "one-\"&" }).Pages; // only what a name may have is left
        Assert.Equal("#one-page-2", Check(pages[0]).Descendants(Svg + "a").Single().Attribute(Link + "href")!.Value);
        Assert.Equal("one-page-2", Check(pages[1]).Attribute("id")!.Value);
        var names = pages.SelectMany(page => Check(page).DescendantsAndSelf().Attributes("id")).Select(id => id.Value).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void Only_the_pages_asked_for_are_drawn()
    {
        var document = Document(new Paragraph("a"), new PageBreak(), new Paragraph("b"), new PageBreak(), new Paragraph("c")) with { Page = new() { Width = 200, Height = 100, Margins = 10 } };
        int[] Numbers(Range range) => [.. Draw(document, new() { Pages = range }).Pages.Select(page => page.Number)];
        Assert.Equal([1], Numbers(..1));
        Assert.Equal([2, 3], Numbers(1..));
        Assert.Equal([3], Numbers(^1..));
        Assert.Equal([1, 2, 3], Numbers(..50));
        Assert.Empty(Numbers(7..9));
        Assert.Empty(Numbers(2..1));
        Assert.Equal(3, Draw(document, new() { Pages = ..1 }).TotalPages);
        var page = Draw(document).Pages[0];
        Assert.Equal((200, 100), (page.Width, page.Height));
        Assert.Equal(("200pt", "100pt", "0 0 200 100"), Check(page) is var root ? (root.Attribute("width")!.Value, root.Attribute("height")!.Value, root.Attribute("viewBox")!.Value) : default);
    }

    [Fact]
    public void Pages_that_take_too_much_are_refused()
    {
        var picture = Picture.Load(PngMaker.Make(6, 8, false, 300, 300, false, new(1)).File);
        var document = Document([.. Enumerable.Range(0, 30).SelectMany(_ => (Block[])[new Image(picture), new PageBreak()])]);
        Assert.Equal(DocumentRejection.TooLarge, Assert.IsType<SvgResult.Rejected>(document.ToSvg(new() { MaxBytes = 2_000_000 })).Reason);
        Assert.Single(Draw(document, new() { MaxBytes = 2_000_000, Pages = ..1 }).Pages);
        Assert.Equal(DocumentRejection.WrongNumber, Assert.IsType<SvgResult.Rejected>(document.ToSvg(new() { Paper = Colour.White with { Opacity = 7 } })).Reason);
    }

    [Fact]
    public void Paper_may_be_left_out()
    {
        Assert.Equal("#ffffff", Page(Document("a")).Elements(Svg + "path").First().Attribute("fill")!.Value);
        Assert.Empty(Page(Document("a"), new() { Paper = null }).Elements(Svg + "path"));
    }

    [Fact]
    public void Blocks_say_where_they_are()
    {
        var table = new Table(50, 50) { Id = "sums", Rows = [new("a", "b"), new("c", new Cell(new Paragraph("d") { Id = "total" }))] };
        var titles = Page(Document("x", table), new() { ShowBlocks = true }).Descendants(Svg + "title").Select(title => title.Value).ToArray();
        Assert.Equal(["Body[0]", "Body[1] #sums", "Body[1].Rows[0].Cells[0]", "Body[1].Rows[0].Cells[1]", "Body[1].Rows[1].Cells[0]", "Body[1].Rows[1].Cells[1] #total"], titles.Order(StringComparer.Ordinal));
        Assert.True(Array.IndexOf(titles, "Body[1] #sums") < Array.IndexOf(titles, "Body[1].Rows[0].Cells[0]")); // what is inside lies over what is around it
        Assert.Empty(Page(Document("x", table)).Descendants(Svg + "title"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Damaged_fonts_are_drawn_or_refused(bool compact)
    {
        var file = compact ? OutlineTests.CapitalsFile(false) : FontTests.Liberation("LiberationSans-Regular");
        int drawn = 0, refused = 0;
        Parallel.For(0, 1500, seed =>
        {
            var random = new Random(seed);
            var bytes = (byte[])file.Clone();
            for (var i = random.Next(1, 40); i > 0; i--) bytes[random.Next(random.Next(4) == 0 ? bytes.Length : Math.Min(bytes.Length, 60_000))] = (byte)random.Next(256);
            if (!Font.TryLoad(bytes, out var font, out _)) return;
            if ((Document("LOT VIA NO") with { Font = new(font) }).ToSvg() is SvgResult.Done done)
            {
                Interlocked.Increment(ref drawn);
                foreach (var page in done.Pages) Check(page);
            }
            else Interlocked.Increment(ref refused);
        });
        Assert.True(drawn > 20, $"{drawn} {refused}");
    }

    [Fact]
    public void An_outline_in_the_picture_is_that_of_the_font()
    {
        // A triangle in the units of the font, and the letter of 500 moves the next one on by that.
        var font = Font.Load(OtfMaker.Make([new('a', 500, "10 20 rmoveto 100 200 rlineto 50 -20 rlineto endchar")]));
        var root = Page(Document("aa") with { Font = new(font) });
        Assert.Equal("M10 20l100 200l50-20z", root.Element(Svg + "defs")!.Element(Svg + "path")!.Attribute("d")!.Value.Replace("m10 20", "M10 20", StringComparison.Ordinal));
        Assert.Equal([null, "500"], root.Descendants(Svg + "use").Select(use => use.Attribute("x")?.Value));
    }

    // The preview

    private sealed class Desk : IAsyncDisposable
    {
        private readonly CancellationTokenSource _end = new();
        private readonly Task _shown;

        public Desk(Func<Document> make, PdfOptions? options = null)
        {
            Uri? address = null;
            _shown = Preview.ShowAsync(make, new() { Port = 0, OpenBrowser = false, Pdf = options ?? new(), Started = started => address = started }, _end.Token);
            Browser = new() { BaseAddress = address ?? throw new InvalidOperationException("The preview did not start."), Timeout = TimeSpan.FromSeconds(60) };
        }

        public HttpClient Browser { get; }

        public async Task<JsonElement> State(string more = "") => await Browser.GetFromJsonAsync<JsonElement>("state" + more, TestContext.Current.CancellationToken);

        public async ValueTask DisposeAsync()
        {
            await _end.CancelAsync();
            await _shown.WaitAsync(TimeSpan.FromSeconds(20)); // ends by itself, without an exception
            Browser.Dispose();
            _end.Dispose();
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_preview_shows_the_pages()
    {
        await using var desk = new Desk(() => Samples.Invoice.Make());
        var page = await desk.Browser.GetAsync("/", Token);
        var html = await page.Content.ReadAsStringAsync(Token);
        var policy = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.StartsWith("default-src 'none'; script-src 'nonce-", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", policy, StringComparison.Ordinal);
        Assert.Contains($"<script nonce=\"{policy.Split("nonce-")[1].Split('\'')[0]}\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("{once}", html, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", html, StringComparison.Ordinal);
        Assert.False(page.Headers.Contains("Access-Control-Allow-Origin"));

        var state = await desk.State();
        Assert.Equal(0, state.GetProperty("problems").GetArrayLength());
        Assert.Equal(595.28, state.GetProperty("pages")[0][0].GetDouble());
        var picture = await desk.Browser.GetAsync("pages/1.svg", Token);
        Assert.Equal("image/svg+xml", picture.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Draw(Samples.Invoice.Make()).Pages[0].Bytes, await picture.Content.ReadAsByteArrayAsync(Token));
        Assert.Contains("druk-block", await desk.Browser.GetStringAsync("pages/1.svg?blocks=1", Token), StringComparison.Ordinal);
        Assert.Equal(Samples.Invoice.Make().Print().Bytes, await desk.Browser.GetByteArrayAsync("document.pdf", Token));
        foreach (var nothing in (string[])["pages/0.svg", "pages/2.svg", "pages/-1.svg", "pages/99999999999.svg", "pages/.svg", "favicon.ico", "pages/1.svg/"])
            Assert.Equal(HttpStatusCode.NotFound, (await desk.Browser.GetAsync(nothing, Token)).StatusCode);
    }

    [Fact]
    public async Task The_preview_says_what_is_wrong()
    {
        var turn = 0;
        await using var desk = new Desk(() => turn switch { 0 => Document("a", "漢", new Column("漢")), 1 => throw new InvalidOperationException("No order <7>"), 2 => null!, 3 => Document(new List("a") { Marker = _ => throw new FormatException("marker") }), _ => Document("a") });
        async Task<JsonElement> Next()
        {
            var state = await desk.State();
            turn++;
            Changes.UpdateApplication(null);
            return state.GetProperty("problems");
        }
        var refused = await Next();
        Assert.Equal(["Body[1]", "Body[2].Blocks[0]"], refused.EnumerateArray().Select(one => one.GetProperty("where").GetString()));
        Assert.Equal("MissingCharacter", refused[0].GetProperty("kind").GetString());
        var threw = (await Next())[0];
        Assert.Equal(("System.InvalidOperationException", "No order <7>"), (threw.GetProperty("kind").GetString(), threw.GetProperty("message").GetString()));
        Assert.Contains(nameof(PreviewTests), threw.GetProperty("details").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await desk.Browser.GetAsync("/", Token)).StatusCode);
        Assert.Equal("Nothing to show", (await Next())[0].GetProperty("kind").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await desk.Browser.GetAsync("document.pdf", Token)).StatusCode);
        Assert.Equal("System.FormatException", (await Next())[0].GetProperty("kind").GetString());
        Assert.Equal(0, (await Next()).GetArrayLength());
    }

    [Fact]
    public async Task The_preview_tells_of_every_change()
    {
        var made = 0;
        await using var desk = new Desk(() => Document($"version {Interlocked.Increment(ref made)}"));
        using var events = new StreamReader(await desk.Browser.GetStreamAsync("events", Token));
        async Task<string> Event()
        {
            while (true)
                if ((await events.ReadLineAsync(Token).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Token))!.Split("data: ") is ["", var data]) return data;
        }
        var first = await Event();
        Assert.Equal(first, (await desk.State()).GetProperty("version").GetString());
        Assert.Contains("version 1", await desk.Browser.GetStringAsync("pages/1.svg", Token), StringComparison.Ordinal);
        Changes.UpdateApplication(null);
        var second = await Event();
        Assert.NotEqual(first, second);
        Assert.Equal(second, (await desk.State()).GetProperty("version").GetString());
        Assert.Contains("version 2", await desk.Browser.GetStringAsync("pages/1.svg", Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_preview_answers_only_this_computer_by_its_own_name()
    {
        await using var desk = new Desk(() => Document("secret"));
        var port = desk.Browser.BaseAddress!.Port;
        // On a busy machine the server may lose its patience before it has read anything, and a browser asks again then.
        async Task<string> Hear(string request)
        {
            for (var time = 1; ; time++) if (await Ask(request) is var answer && (answer.Length > 0 || time == 3)) return answer;
        }
        async Task<string> Ask(string request)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, Token);
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request), Token);
            using var reader = new StreamReader(client.GetStream());
            try
            {
                return await reader.ReadToEndAsync(Token);
            }
            catch (IOException) // closed before everything that was sent was read
            {
                return "";
            }
        }
        foreach (var host in (string[])[$"127.0.0.1:{port}", $"localhost:{port}", $"LOCALHOST:{port}"]) Assert.StartsWith("HTTP/1.1 200", await Hear($"GET /state HTTP/1.1\r\nHost: {host}\r\n\r\n"), StringComparison.Ordinal);
        foreach (var host in (string[])["evil.example", $"evil.example:{port}", "127.0.0.1", "localhost", $"localhost:{port + 1}", $"localhost.evil.example:{port}", $"127.0.0.1:{port}@evil.example", ""])
        {
            var answer = await Hear($"GET /pages/1.svg HTTP/1.1\r\nHost: {host}\r\n\r\n");
            Assert.StartsWith("HTTP/1.1 403", answer, StringComparison.Ordinal);
            Assert.DoesNotContain("secret", answer, StringComparison.Ordinal);
        }
        Assert.StartsWith("HTTP/1.1 403", await Hear("GET /state HTTP/1.0\r\n\r\n"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 403", await Hear($"GET /state HTTP/1.1\r\nHost: localhost:{port}\r\nHost: evil.example\r\n\r\n"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 405", await Hear($"POST /state HTTP/1.1\r\nHost: localhost:{port}\r\n\r\n"), StringComparison.Ordinal);
        var head = await Hear($"HEAD /state HTTP/1.1\r\nHost: localhost:{port}\r\n\r\n");
        Assert.True(head.StartsWith("HTTP/1.1 200", StringComparison.Ordinal) && head.EndsWith("\r\n\r\n", StringComparison.Ordinal));
        Assert.Equal("", await Ask("nonsense\r\n\r\n"));
        Assert.Equal("", await Ask($"GET / HTTP/1.1\r\nX: {new string('x', 20_000)}\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 200", await Hear($"GET / HTTP/1.1\r\nHost: localhost:{port}\r\n\r\n"), StringComparison.Ordinal); // and goes on
        await Assert.ThrowsAsync<SocketException>(() => Preview.ShowAsync(() => Document("a"), new() { Port = port, OpenBrowser = false, Started = _ => { } }, Token));
    }
}
