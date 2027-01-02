using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Druk.Codes;
using Druk.Fonts;
using Druk.Pdf;
using Druk.Samples;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>
/// Writes what outside programs judge in eng/judge.py. Runs only with DRUK_JUDGE set to a folder. DRUK_FONTS, DRUK_PICTURES and DRUK_DRAWINGS may name folders
/// with more fonts (.ttf, .otf), pictures (.png, .jpg) and drawings (.svg, in folders of any depth).
/// </summary>
public class JudgeFiles
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("DRUK_JUDGE") ?? "";

    private static string In(string name)
    {
        Assert.SkipWhen(Folder.Length == 0, "DRUK_JUDGE is not set.");
        var folder = Path.Combine(Folder, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Says that all is written and how many PDF files that is, so that the judges notice when some are missing.</summary>
    private static void Done(string folder, string kind = "*.pdf") => File.WriteAllText(folder + ".done", Directory.EnumerateFiles(folder, kind).Count().ToString(CultureInfo.InvariantCulture));

    private static IEnumerable<string> Given(string variable, params string[] kinds) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } folder ? Directory.EnumerateFiles(folder).Where(path => kinds.Contains(Path.GetExtension(path))).Order(StringComparer.Ordinal) : [];

    [Fact]
    public void Samples()
    {
        var folder = In("samples");
        foreach (var (name, document) in FileTests.Samples())
            foreach (var standard in FileTests.Standards(document)) File.WriteAllBytes(Path.Combine(folder, $"{name}-{standard}.pdf"), document.Print(new() { Standard = standard }).Bytes);
        File.WriteAllBytes(Path.Combine(folder, "srgb.icc"), SrgbProfile.Bytes);
        Done(folder);
    }

    /// <summary>Files with others inside, and beside each a folder with what has to come out.</summary>
    [Fact]
    public void Attached()
    {
        var folder = In("attached");
        var random = new Random(5);
        var many = Enumerable.Range(0, 40).Select(i =>
        {
            var content = new byte[i == 0 ? 0 : random.Next(1, 90_000)];
            if (i % 2 == 0) random.NextBytes(content);
            var name = i == 1 ? new string('ą', 125) : $"{(char)('a' + i * 7 % 26)}{(i % 3 == 0 ? "żółć " : "")}{(i % 5 == 0 ? "(1)" : "")}{i}"; // one as long as a name may be
            return new Attachment(name + ".bin", i % 7 == 0 ? "application/vnd.a-b.c_d+xml" : "application/octet-stream", content) { Role = (AttachmentRole)(i % 5), Description = i % 4 == 0 ? $"№ {i}" : null };
        });
        foreach (var (name, document) in new[] { ("electronic", Druk.Samples.ElectronicInvoice.Make()), ("many", Document("Forty files") with { Attachments = [.. many] }) })
        {
            File.WriteAllBytes(Path.Combine(folder, $"{name}-PdfA3b.pdf"), document.Print(new() { Standard = PdfStandard.PdfA3b }).Bytes);
            foreach (var attachment in document.Attachments) File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, $"{name}-PdfA3b")).FullName, attachment.FileName), attachment.Content);
        }
        Done(folder);
    }

    /// <summary>Documents in which an AI had a part, as every kind of PDF and as Word files, and beside each what has to be read out of it.</summary>
    [Fact]
    public void Origin()
    {
        var folder = In("origin");
        foreach (var (name, origin, system) in new[] { ("written", DocumentOrigin.WrittenByAI, "Model Ż <1> & more"), ("helped", DocumentOrigin.WrittenWithAI, null), ("system", DocumentOrigin.Unspecified, "Model 2") })
        {
            var document = Letter.Make() with { Title = "A letter", Language = "pl", Origin = origin, AISystem = system };
            foreach (var standard in FileTests.Standards(document))
            {
                File.WriteAllBytes(Path.Combine(folder, $"{name}-{standard}.pdf"), document.Print(new() { Standard = standard }).Bytes);
                File.WriteAllText(Path.Combine(folder, $"{name}-{standard}.txt"), $"{Metadata.SourceType(origin)}\n{system}");
            }
            File.WriteAllBytes(Path.Combine(folder, $"{name}.docx"), DocxTests.Word(document).Bytes);
            File.WriteAllText(Path.Combine(folder, $"{name}.txt"), $"{Metadata.SourceType(origin)}\n{system}");
        }
        Done(folder);
    }

    /// <summary>The schema for the answers of models, the answers of the samples and 1000 random ones, all of which print. Fourteen of the files are kept.</summary>
    [Fact]
    public void Answers()
    {
        var folder = In("answers");
        File.WriteAllText(Path.Combine(folder, "schema.json"), DocumentJson.Schema);
        var given = new[] { ("report", Druk.Samples.Answers.Report), ("offer", Druk.Samples.Answers.Offer), ("note", Druk.Samples.Answers.Note), ("comparison", Druk.Samples.Answers.Comparison) }.Concat(Enumerable.Range(0, 1000).Select(seed => ($"random-{seed:0000}", AnswerTests.Any(new(seed + 1000)).ToJsonString())));
        foreach (var (name, answer) in given)
        {
            File.WriteAllText(Path.Combine(folder, name + ".json"), answer);
            var document = Druk.Samples.Answers.Make(answer);
            if (name.StartsWith("random", StringComparison.Ordinal) && !name.EndsWith("00", StringComparison.Ordinal)) document.Print(new() { Accessible = true });
            else File.WriteAllBytes(Path.Combine(folder, $"{name}-PdfA2a.pdf"), document.Print(new() { Standard = PdfStandard.PdfA2a }).Bytes);
        }
        Done(folder);
    }

    /// <summary>Documents with their own text attached as Markdown: the samples, and 200 random ones in which nothing is drawn, so that every word is on the page and in the text.</summary>
    [Fact]
    public void Texts()
    {
        var folder = In("texts");
        foreach (var (name, document) in FileTests.Samples())
            if (FileTests.Standards(document).Contains(PdfStandard.PdfA2a)) File.WriteAllBytes(Path.Combine(folder, $"sample-{name}-PdfA3a.pdf"), document.WithMarkdown().Print(new() { Standard = PdfStandard.PdfA3a }).Bytes);
        for (var seed = 0; seed < 200; seed++)
        {
            var answer = AnswerTests.Any(new(seed + 5000)).AsObject();
            var blocks = answer["blocks"]!.AsArray();
            foreach (var block in blocks.Where(block => (string?)block!["type"] is "chart" or "qr").ToArray()) blocks.Remove(block);
            if (blocks.Count == 0) blocks.Add(new System.Text.Json.Nodes.JsonObject { ["type"] = "paragraph", ["text"] = "Nothing" });
            var document = Druk.Samples.Answers.Make(answer.ToJsonString());
            File.WriteAllBytes(Path.Combine(folder, $"random-{seed:000}-PdfA3a.pdf"), document.WithMarkdown().Print(new() { Standard = PdfStandard.PdfA3a }).Bytes);
        }
        Done(folder);
    }

    /// <summary>
    /// Invoices of Druk.Invoices: pages with data and what their QR codes say, data alone in the folders of their profiles, and in the folder "wrong" data that nobody may take for an invoice.
    /// </summary>
    [Fact]
    public void Invoices()
    {
        var folder = In("invoices");
        foreach (var (name, invoice, profile, labels) in new[]
        {
            ("english", InvoiceTests.Plain, FacturXProfile.EN16931, InvoiceLabels.English), ("german", InvoiceTests.German, FacturXProfile.XRechnung, InvoiceLabels.German),
            ("polish", InvoiceTests.Plain with { Kind = InvoiceKind.CreditNote }, FacturXProfile.Basic, InvoiceLabels.Polish), ("french-long", InvoiceTests.Long(90), FacturXProfile.EN16931, InvoiceLabels.French),
            ("polish-transfer", InvoiceTests.Polish, FacturXProfile.EN16931, InvoiceLabels.Polish), ("full", InvoiceTests.Full, FacturXProfile.XRechnung, InvoiceLabels.German), ("full-english", InvoiceTests.Full with { Currency = "EUR" }, FacturXProfile.EN16931, InvoiceLabels.English),
        })
        {
            var done = InvoiceTests.Fine(invoice, profile);
            File.WriteAllBytes(Path.Combine(folder, $"{name}-PdfA3a.pdf"), done.ToDocument(Liberation.Sans, new() { Labels = labels, ShowPaymentCode = true }).Print(new() { Standard = PdfStandard.PdfA3a }).Bytes);
            File.WriteAllText(Path.Combine(folder, $"{name}-PdfA3a.txt"), done.PaymentCode ?? ""); // what a telephone has to read there
        }

        var random = new Random(147);
        foreach (var profile in new[] { FacturXProfile.EN16931, FacturXProfile.XRechnung, FacturXProfile.Basic })
        {
            var data = Directory.CreateDirectory(Path.Combine(folder, profile.ToString())).FullName;
            for (var i = 0; i < 60; i++) File.WriteAllBytes(Path.Combine(data, $"{i}.xml"), InvoiceTests.Fine(InvoiceTests.Random(random, profile), profile).Xml);
        }

        // Those with something odd in them that Druk let through: nobody else may find a mistake there either.
        var odd = Directory.CreateDirectory(Path.Combine(folder, "odd")).FullName;
        for (int i = 0, made = 0; made < 100 && i < 10_000; i++)
        {
            var profile = new[] { FacturXProfile.EN16931, FacturXProfile.XRechnung, FacturXProfile.Basic }[i % 3];
            if (InvoiceTests.Broken(random, InvoiceTests.Random(random, profile)).Check(profile) is InvoiceResult.Done done) File.WriteAllBytes(Path.Combine(odd, $"{made++}.xml"), done.Xml);
        }

        var right = Encoding.UTF8.GetString(InvoiceTests.Fine(InvoiceTests.German, FacturXProfile.XRechnung).Xml);
        var wrong = Directory.CreateDirectory(Path.Combine(folder, "wrong")).FullName;
        foreach (var (name, from, to) in new[]
        {
            ("BR-CO-15", ">23.80</ram:GrandTotalAmount>", ">23.81</ram:GrandTotalAmount>"), ("BR-S-08", ">20.00</ram:BasisAmount>", ">21.00</ram:BasisAmount>"),
            ("BR-DE-15", "<ram:BuyerReference>04011000-12345-34</ram:BuyerReference>", ""), ("BR-DE-6", "<ram:CompleteNumber>+49 30 5550147</ram:CompleteNumber>", ""),
        })
        {
            Assert.Contains(from, right);
            File.WriteAllText(Path.Combine(wrong, $"{name}.xml"), right.Replace(from, to)); // the name says which rule has to find it
        }
        Done(folder);
    }

    /// <summary>
    /// Files of KSeF as pages: those of the tests, and all in the folder DRUK_KSEF, which eng/make_ksef.py fills with random ones. Beside each stand the file it came from and what
    /// Druk says it did not show. Every fifth is in both languages, and every third has the second QR code of an invoice issued offline.
    /// </summary>
    [Fact]
    public void Ksef()
    {
        var folder = In("ksef");
        var given = Environment.GetEnvironmentVariable("DRUK_KSEF") is { Length: > 0 } more ? Directory.EnumerateFiles(more, "*.xml", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray() : [];
        var files = KsefTests.Names.Select(name => ($"own-{name}", KsefTests.File(name))).Concat(given.Select((path, i) => ($"{i:000}-{Path.GetFileNameWithoutExtension(path)}", File.ReadAllBytes(path))));
        Parallel.ForEach(files.Select((file, i) => (Name: file.Item1, Xml: file.Item2, Number: i)), one =>
        {
            var done = Assert.IsType<KsefResult.Done>(KsefFile.Read(one.Xml));
            var look = new KsefLook
            {
                Language = one.Number % 5 == 4 ? KsefLanguage.PolishAndEnglish : KsefLanguage.Polish, Environment = (KsefSystem)(one.Number % 3), AttachXml = true,
                KsefNumber = one.Number % 3 == 1 ? null : "5265877635-20260215-0100001AF629-AF",
                CertificateLink = one.Number % 3 == 1 ? "https://qr-demo.ksef.mf.gov.pl/certificate/Nip/5265877635/5265877635/01F20A5D352AE590/" + string.Concat(Enumerable.Repeat("UoQqP8bn3e4gVyxW_", 5 + one.Number % 2 * 17)) : null,
            };
            File.WriteAllBytes(Path.Combine(folder, one.Name + "-PdfA3a.pdf"), done.ToDocument(Liberation.Sans, look).Print(new() { Standard = PdfStandard.PdfA3a }).Bytes);
            File.WriteAllBytes(Path.Combine(folder, one.Name + "-PdfA3a.xml"), one.Xml);
            File.WriteAllText(Path.Combine(folder, one.Name + "-PdfA3a.json"), JsonSerializer.Serialize(new
            {
                Unshown = done.Unshown.Select(part => part.Where), Host = new[] { "qr", "qr-demo", "qr-test" }[(int)look.Environment], look.CertificateLink, Below = look.KsefNumber ?? "OFFLINE", Both = look.Language == KsefLanguage.PolishAndEnglish,
            }));
        });
        Done(folder);
    }

    /// <summary>
    /// Official files as pages: the one of the samples, and all that eng/make_xsd.py made from the schemas in the folder DRUK_XSD. Beside each stand the file it came from and
    /// what Druk says about it. Every seventh is in English.
    /// </summary>
    [Fact]
    public void Xsd()
    {
        var folder = In("xsd");
        var kinds = XsdTests.Official().Select(kind => (Name: Path.GetFileName(kind.Kind), Schemas: XsdTests.SchemasOf(kind.Kind), kind.Files)).ToArray();
        var files = kinds.SelectMany(kind => kind.Files.Select(file => (Kind: kind.Name, kind.Schemas, Name: Path.GetFileNameWithoutExtension(file), Xml: File.ReadAllBytes(file)))).Prepend(("", XsdTests.Form, "own", Encoding.UTF8.GetBytes(XsdTests.Xml)));
        Parallel.ForEach(files.Select((file, i) => (File: file, Number: i)), one =>
        {
            var (kind, schemas, name, xml) = one.File;
            var done = Assert.IsType<XsdResult.Done>(schemas.Open(xml));
            var look = new XsdLook { Language = one.Number % 7 == 6 ? XsdLanguage.English : XsdLanguage.Polish, AttachXml = true, AttachFiles = true };
            File.WriteAllBytes(Path.Combine(folder, name + "-PdfA3a.pdf"), done.ToDocument(Liberation.Sans, look).Print(new() { Standard = PdfStandard.PdfA3a }).Bytes);
            File.WriteAllBytes(Path.Combine(folder, name + "-PdfA3a.xml"), xml);
            File.WriteAllText(Path.Combine(folder, name + "-PdfA3a.json"), JsonSerializer.Serialize(new
            {
                Kind = kind, English = look.Language == XsdLanguage.English, Unshown = done.Unshown.Select(part => part.ToString()), Unknown = done.Unknown.Select(part => part.ToString()), Files = done.Files.Select(file => new { file.Name, file.Where, file.Length }),
            }));
        });
        Done(folder);
    }

    /// <summary>Files with a password, and beside each the password and the same file without one.</summary>
    [Fact]
    public void Locked()
    {
        var folder = In("locked");
        var samples = FileTests.Samples().ToArray();
        string[] passwords = ["a", "zażółć GĘŚLĄ jaźń", new('x', 127), "Привет, мир", "パスワード漢字", "  (\\ \"'/%<>)  ", "Ünïcödé€", "80010112345", "ελλάδα", new('ł', 63)];
        for (var i = 0; i < Math.Max(samples.Length, passwords.Length); i++)
        {
            var (document, password) = (samples[i % samples.Length].Document, passwords[i % passwords.Length]);
            foreach (var accessible in document.Title is not null && document.Language is not null ? new[] { false, true } : [false])
            {
                var options = new PdfOptions { Accessible = accessible };
                if (document.ToPdf(options) is not PdfResult.Done open) continue;
                var name = Path.Combine(folder, $"{i}-{accessible}");
                File.WriteAllBytes(name + ".open", open.Bytes);
                File.WriteAllBytes(name + ".pdf", document.Print(options with { Password = password }).Bytes);
                File.WriteAllText(name + ".txt", password);
            }
        }
        Done(folder);
    }

    /// <summary>Documents of anything in anything for those who hear them, and beside each the words in the order to read them.</summary>
    [Fact]
    public void Tagged()
    {
        var folder = In("tagged");
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        for (int seed = 0, written = 0; written < 160; seed++)
        {
            var (document, words) = RefusalTests.Any(seed, picture);
            var standard = seed % 3 == 0 ? PdfStandard.PdfA3a : PdfStandard.PdfA2a;
            if ((document with { Title = $"Seed {seed}", Language = "pl" }).ToPdf(new() { MaxPages = 60, Standard = standard }) is not PdfResult.Done done) continue;
            File.WriteAllBytes(Path.Combine(folder, $"{seed}-{standard}.pdf"), done.Bytes);
            File.WriteAllText(Path.Combine(folder, $"{seed}-{standard}.txt"), string.Join(' ', words));
            written++;
        }
        Done(folder);
    }

    /// <summary>Words made of the letters of the patterns, divided. They are no words of any language, but meet far more patterns than real ones.</summary>
    [Fact]
    public void Hyphens()
    {
        var folder = In("hyphens");
        var random = new Random(5);
        foreach (var name in typeof(Hyphenations).Assembly.GetManifestResourceNames())
        {
            using var reader = new StreamReader(typeof(Hyphenations).Assembly.GetManifestResourceStream(name)!);
            var text = reader.ReadToEnd();
            var pieces = text[..text.IndexOf("\n=\n", StringComparison.Ordinal)].Split('\n').Select(pattern => string.Concat(pattern.Where(ch => char.IsLetter(ch) || ch == '\''))).Where(letters => letters.Length > 0).ToArray();
            var rules = Hyphenations.For(name)!;
            var words = Enumerable.Range(0, 4000).Select(_ => string.Concat(Enumerable.Range(0, random.Next(1, 7)).Select(_ => pieces[random.Next(pieces.Length)])));
            File.WriteAllLines(Path.Combine(folder, name + ".txt"), words.Select(word => $"{word} {rules.Divide(word).Replace('\u00AD', '-')}"));
        }
        Done(folder);
    }

    /// <summary>Every character up to U+2FFF that stands on its own and is written from the left.</summary>
    private static string Characters() => string.Concat(Enumerable.Range(0x21, 0x2FFF).Where(code => code is not (0xAD or 0x34F or 0x61C or 0x115F or 0x1160 or 0x17B4 or 0x17B5) && char.GetUnicodeCategory((char)code) is not (UnicodeCategory.Control or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Format
            or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark) && !Typography.Scripts.NeedMore(code) && code is < 0x590 or > 0x8FF).Select(code => (char)code));

    /// <summary>
    /// Word files beside the PDF files of the same documents. Those named text- have no headers, because the two are divided into pages differently, and beside
    /// them is what tables print again on each page. Those named random- take one page, so all of it has to be the same, headers and page numbers too.
    /// </summary>
    [Fact]
    public void Docx()
    {
        var folder = In("docx");
        foreach (var (name, document) in FileTests.Samples())
        {
            Write(name, document);
            Write("text-" + name, document with { Page = document.Page with { Header = null, FirstHeader = null, Footer = null, FirstFooter = null, Background = null, FirstBackground = null, Watermark = null }, Body = [.. document.Body.Select(AsInWord)] });
            var headers = document.Body.OfType<Table>().Where(table => table.Header.Count > 0).Select(table => string.Concat(table.Header.SelectMany(row => row.Cells).Select(cell => Plain(cell.Content))));
            File.WriteAllText(Path.Combine(folder, $"text-{name}.repeats"), string.Join('\n', headers));
            // Notes stand below different lines when pages end elsewhere.
            var notes = document.Body.SelectMany(block => block is Table table ? table.Rows.SelectMany(row => row.Cells).Select(cell => cell.Content) : [block]).OfType<Paragraph>().SelectMany(paragraph => paragraph.Content).OfType<Footnote>().Distinct(ReferenceEqualityComparer.Instance).Cast<Footnote>().ToList();
            var counted = notes.Where(note => note.Mark is null).ToList();
            File.WriteAllText(Path.Combine(folder, $"text-{name}.notes"), string.Join('\n', notes.Select(note => $"{note.Mark ?? $"{counted.IndexOf(note) + 1}"} {string.Concat(note.Content.Select(inline => inline is Text text ? text.Value : ""))}")));
            File.WriteAllText(Path.Combine(folder, $"{name}.json"), JsonSerializer.Serialize(new
            {
                title = document.Title,
                author = document.Author ?? "",
                headings = InTheText(document.Body).OfType<Heading>().Where(heading => heading.Bookmark).Select(heading => new { level = heading.Level, text = Plain(heading) }),
                tables = document.Body.OfType<Table>().Select(table => new { rows = table.Header.Count + table.Rows.Count + (table.Footer?.Invoke(new(0, table.Rows.Count, true)).Count ?? 0), columns = table.Columns.Count }),
                sections = document.Body.OfType<PageBreak>().Where(one => one.Page is not null).Select(one => one.Page!).Prepend(document.Page).Select(page => new { width = page.Width, height = page.Height }),
            }));
        }
        // Numbers of headings and notes are not in the text of a Word file: whoever opens it has to come to the same ones.
        foreach (var (name, formats) in new (string, HeadingNumber[])[] { ("digits", ["{1}.", "{1}.{2}", "{1}.{2}.{3}"]), ("mixed", ["§ {1:I}", "{2:A})", "({1:I}-{2:A}-{3:a})"]), ("legal", ["{1:I}.", "{1}.{2}", "[{3}]"]), ("text", ["{1}%", "{1}%{2}"]) })
        {
            var twice = new Footnote("A note that stands in two places.");
            Block[] chapter(string id) =>
            [
                new Heading(1, "Subject ", id) { Id = id }, new Paragraph("Plain words", new Footnote($"The first note of {id}, with ", new Text("bold", TextStyle.Strong), " words."), " and more of them, see ", new NumberOf(id + "b"), " and ", new NumberOf(id), "."),
                new Heading(2, "Goods"), new Heading(3, "Of iron"), new Heading(3, "Of wood"), new Heading(2, "Services", twice) { Id = id + "b" }, new Heading(3, "Of all kinds"),
                new MultiColumn(2, "One two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen.", new Paragraph("And the end", new Footnote("Starred.") { Mark = "*" }, "."), new Heading(3, "In a column")) { Gap = 6 },
                new Heading(1, "Without a number") { Numbered = false },
                new Table(Width.Share(), Width.Share()) { Rows = [new(new Cell("Group") { Columns = 2 }) { GroupLevel = 1 }, new(new Paragraph("a", new Footnote("In a cell.")), "b"), new(new Heading(2, "Inside"), new Paragraph("c", twice))] },
            ];
            Write("text-chapters-" + name, Document([.. chapter("one"), .. chapter("two")]) with { HeadingNumbers = formats, Page = new() { Width = 500, Height = 1300, Margins = 30 } });
            Write("chapters-" + name, Document([.. chapter("one"), new PageBreak(), .. chapter("two"), new Spacer(300), "end"]) with { HeadingNumbers = formats, Page = new() { Width = 500, Height = 700, Margins = 30, Header = new Paragraph(new RunningTitle(), new Leader(' '), new RunningTitle(2)), Footer = new Paragraph(new PageNumber()) } });
        }
        // The first part of a book, numbered on its own, and pages that differ on the left and on the right.
        var book = new PageSetup { Width = 400, Height = 500, Margins = new(60, 30, 30, 30), Mirrored = true, Header = new Paragraph(new Leader(' '), new RunningTitle { Last = true }), EvenHeader = new Paragraph(new RunningTitle()), Footer = new Paragraph(new Leader(' '), new PageNumber()), EvenFooter = new Paragraph(new PageNumber()) };
        Write("book", Document(new Heading(1, "Contents") { Bookmark = false }, new Contents { LevelGaps = [6] }, new PageBreak(), new Heading(1, "Preface"), "Few words.", new PageBreak(book with { FirstNumber = 1 }),
            new Heading(1, "Water"), new Paragraph("H", new Text("2", TextStyle.Subscript), "O in m", new Text("3", TextStyle.Superscript), ", see page ", new PageOf("end"), "."), new Heading(2, "Rain"), new Heading(1, "Air"), new PageBreak(), "More.",
            new PageBreak(book with { Numbers = NumberStyle.UpperLetter, FirstNumber = 1 }), new Heading(1, "Tables") { Id = "end" }) with { Page = book with { Numbers = NumberStyle.LowerRoman }, HeadingSpaces = [new(20, 6), new(10)] });
        // Letters in one file. Each has one page and one note at most, because LibreOffice neither counts the pages of a section nor starts its notes anew.
        Write("letters", Document([.. Enumerable.Range(1, 5).SelectMany(i => (Block[])[.. i == 1 ? [] : (Block[])[new PageBreak { StartsAnew = true }], new Heading(1, "Letter ", $"{i}"), "Few words.", new Heading(2, "End")])])
            with { HeadingNumbers = ["{1}.", "{1}.{2}"], Page = new() { Width = 400, Height = 300, Margins = 40, FirstHeader = "The first page", Header = "Never", Footer = new Paragraph("Page ", new PageNumber()) } });
        // Every picture there is, with the name of its file as its description.
        var pictures = Given("DRUK_PICTURES", ".png", ".jpg").Select(path => (Name: Path.GetFileName(path), Picture: Picture.TryLoad(File.ReadAllBytes(path), out var loaded, out _) ? loaded : null)).Where(one => one.Picture is not null).ToArray();
        if (pictures.Length > 0) Write("pictures-in-lines", Document(new Paragraph([.. pictures.SelectMany(one => (Inline[])[new InlineImage(one.Picture!, 2) { Height = 14, Description = one.Name }, " and "])])));
        if (pictures.Length > 0) Write("pictures", Document([.. pictures.Select(one => (Block)new Image(one.Picture!) { Description = one.Name })]));
        var picture = Picture.FromPixels(2, 2, new byte[16]);
        for (int seed = 0, written = 0; written < 150; seed++)
        {
            var (document, _) = RefusalTests.Any(seed, picture);
            document = document with { Page = document.Page with { Width = 500, Height = 1200 } }; // and some room to spare, because lines and tables are not quite as high in Word
            if (document.ToPdf() is not PdfResult.Done { Pages: 1 }) continue;
            // LibreOffice shows no number of a page that is greater than how many pages there are.
            Write($"random-{seed}", document with { Page = document.Page with { Height = 1500, FirstNumber = document.Page.FirstNumber is null ? null : 1 } });
            File.WriteAllText(Path.Combine(folder, $"random-{seed}.repeats"), "H"); // the header of a table comes back in the next column as well, and columns end elsewhere
            written++;
        }
        Done(folder);

        void Write(string name, Document document)
        {
            File.WriteAllBytes(Path.Combine(folder, name + ".docx"), DocxTests.Word(document).Bytes);
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), (document with { Attachments = [] }).Print().Bytes);
        }

        // The same text for both: nothing that is on every page, and no line that only the PDF leaves out.
        static Block AsInWord(Block block) => block switch
        {
            PageBreak { Page: { } page } => new PageBreak(page with { Header = null, Footer = null, Watermark = null, Background = null, FirstBackground = null }),
            Table table => table with
            {
                Rows = [.. table.Rows.Select(row => new TableRow([.. row.Cells.Select(cell => cell.Content is Paragraph { MaxLines: not null } text ? cell with { Content = text with { MaxLines = null } } : cell)])
                    { KeepWithNext = row.KeepWithNext, KeepWithPrevious = row.KeepWithPrevious, Style = row.Style, LineAbove = row.LineAbove, Background = row.Background })],
                Footer = table.Footer is { } footer ? part => part.IsLast ? footer(part with { First = 0 }) : [] : null,
            },
            // The words of a drawing are outlines there, and are compared as pictures.
            Canvas or Drawing or Barcode => new Spacer(1),
            Column column => new Column([.. column.Blocks.Select(AsInWord)]) { Gap = column.Gap },
            Frame frame => frame with { Content = AsInWord(frame.Content) },
            Row row => new Row([.. row.Items.Select(item => item with { Content = AsInWord(item.Content) })]) { Gap = row.Gap, Align = row.Align },
            _ => block,
        };

        static string Plain(Block? block) => string.Concat((block switch { Paragraph one => one.Content, Heading one => one.Content, _ => [] }).Select(inline => inline is Text text ? text.Value : ""));
    }

    [Fact]
    public void Text()
    {
        var folder = In("text");
        var characters = Characters();
        foreach (var (family, name) in new[] { (Liberation.Sans, "sans"), (Liberation.Serif, "serif"), (Liberation.Mono, "mono") })
        {
            var known = characters.Where(ch => family.Regular.Has(new(ch))).Chunk(24).Select(part => new string(part)).ToArray();
            var document = Document([.. known.Select(line => (Block)line)]) with { Font = family };
            File.WriteAllBytes(Path.Combine(folder, $"{name}.pdf"), document.Print(new() { Standard = PdfStandard.PdfA2u }).Bytes);
            File.WriteAllText(Path.Combine(folder, $"{name}.txt"), string.Join('\n', known));
        }
        // Prose of many kinds, in which every space counts.
        var random = new Random(7);
        string[] words = ["Zażółć", "gęślą", "jaźń,", "a", "potem", "w", "AVAWA", "To", "„Łódź”", "1\u00A0234,50", "zł", "Kowalska-Nowak", "Съешь", "ещё", "Ελλάδα", "e-mail", "(por.", "art.", "15)", "nie\u00ADza\u00ADpo\u00ADmi\u00ADnaj\u00ADka"];
        var paragraphs = Enumerable.Range(0, 60).Select(i => Enumerable.Range(0, random.Next(1, 90)).Select(_ => words[random.Next(words.Length)]).ToArray()).ToArray();
        var prose = Document([.. paragraphs.Select((said, i) => (Block)new Paragraph([.. said.Select((word, at) => (Inline)new Text((at > 0 ? " " : "") + word, new() { Bold = random.Next(9) == 0, Colour = random.Next(9) == 0 ? Colour.Grey(90) : null }))])
            { Align = (Align)(i % 4), Style = new() { Font = i % 3 == 0 ? Liberation.Serif : null, Size = 8 + i % 5 } })]) with { Language = "pl" };
        File.WriteAllBytes(Path.Combine(folder, "prose.pdf"), prose.Print(new() { Standard = PdfStandard.PdfA2u }).Bytes);
        File.WriteAllText(Path.Combine(folder, "prose.txt"), string.Join('\n', paragraphs.Select(said => string.Join(' ', said))));
        Done(folder);
    }

    [Fact]
    public void Kerning()
    {
        var folder = In("kerning");
        var scripts = new[]
        {
            (Typography.Script.Latin, "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyzĄĆĘŁŃÓŚŹŻąćęłńóśźżÄÖÜßéèñ0123456789.,:;-–—()„”’\"'/?! "),
            (Typography.Script.Cyrillic, "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдежзийклмнопрстуфхцчшщъыьэюя"),
            (Typography.Script.Greek, "ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠΡΣΤΥΦΧΨΩαβγδεζηθικλμνξοπρστυφχψωάέήίόύώ"),
        };
        // Two made by hand have what others seldom do, such as a letter that says which two it is made of.
        string[] made = [Path.Combine(folder, "made-names.otf"), Path.Combine(folder, "made-numbers.otf")];
        for (var i = 0; i < 2; i++) File.WriteAllBytes(made[i], OutlineTests.CapitalsFile(numbered: i == 1));
        foreach (var path in Given("DRUK_FONTS", ".ttf", ".otf").Concat(made))
        {
            var whole = Font.Load(File.ReadAllBytes(path));
            Write(Path.GetFileName(path), whole);
            if (whole.Axes.Count == 0) continue;
            // Of a variable font also the thinnest, the heaviest and two in between.
            var random = new Random(1);
            for (var i = 0; i < 4; i++)
            {
                var places = whole.Axes.Select(axis => (axis.Tag, i switch { 0 => axis.Least, 1 => axis.Most, _ => Math.Round(axis.Least + random.NextDouble() * (axis.Most - axis.Least), 1) })).ToArray();
                Write(FormattableString.Invariant($"{Path.GetFileName(path)}@{string.Join(',', places.Select(place => FormattableString.Invariant($"{place.Tag}={place.Item2}")))}"), whole.At(places));
            }
        }
        Done(folder);

        void Write(string name, Font font)
        {
            var lines = new StringBuilder();
            foreach (var (script, letters) in scripts)
                foreach (var left in letters)
                    foreach (var right in letters)
                        if (font.Glyph(left) != 0 && font.Glyph(right) != 0) lines.Append(CultureInfo.InvariantCulture, $"{script} {(int)left} {(int)right} {Kern(font, script, left, right)}\n");
            foreach (var feature in Enum.GetValues<FontFeatures>())
            {
                if (feature == FontFeatures.None || !font.Shapes.Has(feature)) continue;
                const string Joined = "fijltThbkscgq";
                IEnumerable<string> texts = feature == FontFeatures.Ligatures ? Joined.SelectMany(one => Joined.SelectMany(two => Joined.Select(three => $"{one}{two}{three}").Append($"{one}{two}"))) : scripts.SelectMany(script => script.Item2).Select(letter => letter.ToString());
                foreach (var text in texts)
                    if (text.All(letter => font.Glyph(letter) != 0) && Shapes(text, feature) is { } glyphs) lines.Append(CultureInfo.InvariantCulture, $"{feature} {string.Join(',', text.Select(letter => (int)letter))} {string.Join(',', glyphs)}\n");
            }
            File.WriteAllText(Path.Combine(folder, name + ".txt"), lines.ToString());

            List<ushort>? Shapes(string text, FontFeatures features)
            {
                try
                {
                    var use = new Layout.FontUse(font, 1);
                    var found = new List<ushort>();
                    for (var i = 0; i < text.Length;)
                    {
                        var (slot, count) = features == FontFeatures.Ligatures && use.Ligature(text.AsSpan(i), features) is { } joined ? joined : (use.Slot(text[i], features), 1);
                        found.Add(use.Glyph(slot));
                        i += count;
                    }
                    return found;
                }
                catch (Layout.RefusedException)
                {
                    return null;
                }
            }

            // The same letters printed, for looking into the part of the font that is in the file.
            var known = string.Concat(scripts[0].Item2.Where(letter => font.Glyph(letter) != 0));
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), (Document(known) with { Font = new(font) }).Print().Bytes);
            if (!font.IsCompact) return;
            // PostScript outlines are written anew, one by one, so more of them are looked at, and by those who know the rules of archives.
            var many = Document([.. (Characters() + string.Concat(Enumerable.Range(0x4E00, 2000).Select(code => (char)code))).Where(letter => font.Has(new(letter))).Chunk(40).Select(part => (Block)new string(part))]) with { Font = new(font) };
            foreach (var standard in new[] { PdfStandard.PdfA2b, PdfStandard.PdfA2u }) File.WriteAllBytes(Path.Combine(folder, $"{name}-{standard}.pdf"), many.Print(new() { Standard = standard }).Bytes);
        }

        static int Kern(Font font, Typography.Script script, char left, char right)
        {
            ulong taken = 0;
            var (first, second) = font.Kern(script, font.Glyph(left), font.Glyph(right), ref taken);
            return first + second;
        }
    }

    [Fact]
    public void Codes()
    {
        var folder = In("codes");
        var random = new Random(1);
        for (var version = 1; version <= 40; version++)
            foreach (var correction in Enum.GetValues<QrCorrection>())
            {
                // The longest text of each kind that still gives this version, or close to it.
                var text = ((version + (int)correction) % 3) switch
                {
                    0 => Longest(length => string.Concat(Enumerable.Range(0, length).Select(i => (char)('0' + i * 7 % 10)))),
                    1 => Longest(length => string.Concat(Enumerable.Range(0, length).Select(i => "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 $%*+-./:"[i * 11 % 45]))),
                    _ => Longest(length => string.Concat(Enumerable.Range(0, length).Select(i => "zażółć gęślą jaźń, https://"[i * 5 % 27]))),
                };
                var code = QrMatrix.Make(text, correction)!;
                Assert.Equal(version, code.Version);
                var rows = string.Join('\n', Enumerable.Range(0, code.Size).Select(y => string.Concat(Enumerable.Range(0, code.Size).Select(x => code[x, y] ? '1' : '0'))));
                File.WriteAllText(Path.Combine(folder, $"{version}-{correction}.txt"), JsonSerializer.Serialize(text) + "\n" + rows);
                // And as it stands on a page, four points to a module.
                var side = 4 * (code.Size + 8);
                var printed = Document(new QrCode(text) { Size = side, Correction = correction }) with { Page = new() { Width = side, Height = side, Margins = 0 } };
                File.WriteAllBytes(Path.Combine(folder, $"{version}-{correction}.pdf"), printed.Print().Bytes);

                string Longest(Func<int, string> make)
                {
                    int low = 1, high = 8000;
                    while (low < high)
                    {
                        var middle = (low + high + 1) / 2;
                        if (QrMatrix.Make(make(middle), correction) is { } found && found.Version <= version) low = middle;
                        else high = middle - 1;
                    }
                    return make(low - (random.Next(2) == 0 ? 1 : 0));
                }
            }
        Done(folder);
    }

    [Fact]
    public void Pictures()
    {
        var folder = In("pictures");
        var said = new StringBuilder();
        foreach (var path in Given("DRUK_PICTURES", ".png", ".jpg"))
        {
            var name = Path.GetFileName(path);
            if (!Picture.TryLoad(File.ReadAllBytes(path), out var picture, out var problem))
            {
                said.Append(name).Append('\t').Append(problem).Append('\n');
                continue;
            }
            said.Append(name).Append("\tfine\n");
            var page = new PageSetup { Width = picture.Width + 20, Height = picture.Height + 20, Margins = 10 };
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), (Document(new Image(picture) { Width = picture.Width }) with { Page = page }).Print(new() { Standard = PdfStandard.PdfA2b }).Bytes);
        }
        File.WriteAllText(Path.Combine(folder, "said.txt"), said.ToString());
        Done(folder);
    }

    /// <summary>SVG files, fifty to a PDF and each on a page of its own size, with a list of which is where and of what was refused.</summary>
    [Fact]
    public void Drawings()
    {
        var folder = In("drawings");
        var said = new StringBuilder();
        var pages = new List<(string Name, Drawing Drawing)>();
        var root = Environment.GetEnvironmentVariable("DRUK_DRAWINGS") ?? "";
        foreach (var path in root.Length == 0 ? (IEnumerable<string>)[] : Directory.EnumerateFiles(root, "*.svg", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            var fine = Drawing.TryLoadSvg(File.ReadAllBytes(path), out var drawing, out var problem);
            if (fine && (Document(drawing!) with { Page = Fit(drawing!) }).ToPdf() is PdfResult.Rejected { Message: var message }) (fine, problem) = (false, "PDF: " + message);
            said.Append(name).Append('\t').Append(fine ? "fine" : problem!.ReplaceLineEndings(" ")).Append('\n');
            if (fine) pages.Add((name, drawing!));
        }
        foreach (var (number, part) in pages.Chunk(50).Index())
        {
            var standard = number % 2 == 0 ? PdfStandard.PdfA2b : PdfStandard.PdfA2u;
            Block[] body = [.. part.SelectMany((page, i) => i == 0 ? (Block[])[page.Drawing] : [new PageBreak(Fit(page.Drawing)), page.Drawing])];
            var file = Path.Combine(folder, $"{number:000}-{standard}");
            File.WriteAllBytes(file + ".pdf", (Document(body) with { Page = Fit(part[0].Drawing) }).Print(new() { Standard = standard }).Bytes);
            File.WriteAllText(file + ".txt", string.Join('\n', part.Select(page => page.Name)));
            // The same ones in a Word file, on paper as large as Word has it, where some are smaller.
            var large = new PageSetup { Width = 1500, Height = 1500, Margins = 10 };
            File.WriteAllBytes(file + ".docx", DocxTests.Word(Document([.. part.Select(page => (Block)(page.Drawing with { Description = page.Name }))]) with { Page = large }).Bytes);
        }
        // And what has letters in it, whose outlines are read from the fonts. These have nothing but themselves to be compared with.
        foreach (var (name, document) in FileTests.Samples().Where(sample => sample.Name is "graphics" or "charts" or "formulas")) File.WriteAllBytes(Path.Combine(folder, name + ".docx"), DocxTests.Word(document).Bytes);
        File.WriteAllText(Path.Combine(folder, "said.txt"), said.ToString());
        Done(folder);

        static PageSetup Fit(Drawing drawing) => new() { Width = Math.Max(3, drawing.CanvasWidth), Height = Math.Max(3, drawing.CanvasHeight), Margins = 0 };
    }

    /// <summary>Signed files, and beside each what the signatures have to say. The time stamps come from OpenSSL.</summary>
    [Fact]
    public async Task Signed()
    {
        var folder = In("signed");
        byte[] last = [];
        File.WriteAllText(Path.Combine(folder, "root.pem"), TestKeys.Root.ExportCertificatePem());
        File.WriteAllBytes(Path.Combine(folder, "root.crl"), TestKeys.Revoked(TestKeys.Root));
        File.WriteAllBytes(Path.Combine(folder, "issuer.crl"), TestKeys.Revoked(TestKeys.Issuer));
        var options = new SignatureOptions { Name = "Żaneta Example", Reason = "Zgadzam się", Location = "York (UK)", Contact = "anna@example.com", Time = new(2026, 5, 6, 7, 8, 9, TimeSpan.FromHours(2)) };
        var (rsa, curve, other) = (TestKeys.Signer(TestKeys.Rsa), TestKeys.Signer(TestKeys.P256), TestKeys.Signer(TestKeys.OtherRsa));
        foreach (var (i, (name, document)) in FileTests.Samples().Index())
            foreach (var standard in FileTests.Standards(document)) await Write($"{name}-{standard}", document.Print(new() { Standard = standard }).Bytes, null, (rsa, i % 2 == 0 ? options : options with { Area = new(1, 30, 30, 120, 40) }));

        var letter = Document(new Heading(1, "Letter"), new Paragraph("We accept the offer."), new Frame("Signed by Anna") { Id = "a", Padding = 8 }, new Frame("Signed by Cara") { Id = "b", Padding = 8 }) with { Title = "Letter", Language = "en" };
        foreach (var standard in new[] { PdfStandard.Pdf17, PdfStandard.PdfA2a, PdfStandard.PdfA3b })
        {
            var pdf = letter.Print(new() { Standard = standard });
            foreach (var (certificate, algorithm) in SigningTests.Algorithms()) await Write($"{algorithm}-{standard}", pdf.Bytes, null, (TestKeys.Signer(certificate, algorithm), options));
            var (first, second) = (options with { Area = pdf.Areas["a"][0] }, options with { Area = pdf.Areas["b"][0], Reason = null });
            await Write($"nothing-said-{standard}", pdf.Bytes, null, (rsa, new()));
            await Write($"two-{standard}", pdf.Bytes, null, (rsa, first), (curve, second));
            await Write($"many-{standard}", pdf.Bytes, null, (TestKeys.Remote(TestKeys.P256), options), (rsa, first), (other, options), (rsa, options), (curve, second));
            await Write($"finished-{standard}", pdf.Bytes, null, (rsa, first with { Certify = Certification.NoChanges }));
            await Write($"author-{standard}", pdf.Bytes, null, (rsa, first with { Certify = Certification.Signatures, PlacesForOthers = [second.Area!.Value] }), (curve, second));
            await Write($"notes-{standard}", pdf.Bytes, null, (rsa, first with { Certify = Certification.SignaturesAndNotes, PlacesForOthers = [second.Area!.Value, new(1, 200, 400, 50, 20)] }), (curve, second), (other, options));
            await Write($"waiting-{standard}", pdf.Bytes, null, (rsa, first with { PlacesForOthers = [second.Area!.Value] }), (curve, second));
            await Write($"stamped-{standard}", pdf.Bytes, null, (rsa, first with { TimeStamp = Stamp }), (curve, second with { TimeStamp = Stamp }));
            await Write($"kept-{standard}", pdf.Bytes, null, (rsa, first with { TimeStamp = Stamp }));
            Add($"kept-{standard}", null, "LT", 0, await Keep(null, null));
            await Write($"lasting-{standard}", pdf.Bytes, null, (rsa, first with { TimeStamp = Stamp, Certify = Certification.NoChanges }));
            Add($"lasting-{standard}", null, "LTA", 1, await Keep(null, Stamp));
            await Write($"lasting-twice-{standard}", pdf.Bytes, null, (rsa, first with { TimeStamp = Stamp, PlacesForOthers = [second.Area!.Value] }), (curve, second with { TimeStamp = Stamp }));
            Add($"lasting-twice-{standard}", null, "LTA", 1, await Keep(null, Stamp));
            Add($"lasting-twice-{standard}", null, "LTA", 2, await Keep(null, Stamp));
        }
        Done(folder);
        foreach (var (name, accessible) in new[] { ("open", false), ("accessible", true) })
        {
            var pdf = letter.Print(new() { Password = "zażółć", Accessible = accessible }).Bytes;
            await Write($"locked/{name}-one", pdf, "zażółć", (rsa, options with { Password = "zażółć" }));
            await Write($"locked/{name}-two", pdf, "zażółć", (rsa, options with { Password = "zażółć", Certify = Certification.Signatures, PlacesForOthers = [new(1, 30, 30, 120, 40)] }), (curve, options with { Password = "zażółć", Area = new(1, 30, 30, 120, 40), TimeStamp = Stamp }));
            await Write($"locked/{name}-lasting", pdf, "zażółć", (rsa, options with { Password = "zażółć", TimeStamp = Stamp }));
            Add($"locked/{name}-lasting", "zażółć", "LTA", 1, await Keep("zażółć", Stamp));
        }
        Done(Path.Combine(folder, "locked"));

        // The file written last, with its proofs.
        async Task<byte[]> Keep(string? password, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<byte[]>>? stamp) =>
            last = Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(last, TestKeys.Fetch, new() { Password = password, TimeStamp = stamp })).Bytes;

        void Add(string name, string? password, string level, int stamps, byte[] file)
        {
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), file);
            var about = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name + ".json")))!;
            (about["level"], about["stamps"]) = (level, stamps);
            // The time stamp has a field as well, and so a tag.
            if (stamps > 0 && (name.EndsWith("2a", StringComparison.Ordinal) || name.Contains("accessible"))) foreach (var one in about["signatures"]!.AsArray()) one!["retagged"] = true;
            File.WriteAllText(Path.Combine(folder, name + ".json"), about.ToJsonString());
        }

        async Task Write(string name, byte[] pdf, string? password, params (Signer Signer, SignatureOptions Options)[] signatures)
        {
            var file = pdf;
            foreach (var (signer, said) in signatures) file = Assert.IsType<SigningResult.Done>(await PdfSigner.SignAsync(file, signer, said)).Bytes;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, name))!);
            last = file;
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), file);
            File.WriteAllText(Path.Combine(folder, name + ".json"), JsonSerializer.Serialize(new
            {
                password,
                signatures = signatures.Select((one, number) => new
                {
                    signer = one.Signer.Certificate.Subject, algorithm = one.Signer.Algorithm.ToString(), one.Options.Name, one.Options.Reason, one.Options.Location, one.Options.Contact, time = one.Options.Time?.ToUnixTimeSeconds(),
                    certify = (int?)one.Options.Certify, stamped = one.Options.TimeStamp is not null,
                    // Whether a later signature gave an accessible file a new field, and so a new tag.
                    retagged = name.EndsWith("2a", StringComparison.Ordinal) && number < signatures.Length - 1 && signatures[0].Options.PlacesForOthers.Count == 0,
                    // Whether it stands in a place that was kept in an accessible file, which DSS finds by way of the tags and does not know there.
                    filled = (name.EndsWith("2a", StringComparison.Ordinal) || name.Contains("accessible")) && number > 0 && signatures[0].Options.PlacesForOthers.Count > 0,
                }),
            }));
        }

        async ValueTask<byte[]> Stamp(ReadOnlyMemory<byte> request, CancellationToken ct)
        {
            var place = Directory.CreateDirectory(Path.Combine(folder, "tsa")).FullName;
            string In(string name) => Path.Combine(place, name);
            File.WriteAllBytes(In("request.tsq"), request.ToArray());
            File.WriteAllText(In("clock.pem"), TestKeys.Clock.ExportCertificatePem());
            File.WriteAllText(In("clock.key"), TestKeys.Clock.GetRSAPrivateKey()!.ExportPkcs8PrivateKeyPem());
            File.WriteAllText(In("issuer.pem"), TestKeys.Issuer.ExportCertificatePem());
            File.WriteAllText(In("serial"), "01");
            File.WriteAllText(In("tsa.cnf"), $"[tsa]\ndefault_tsa = one\n[one]\nserial = {In("serial")}\ndefault_policy = 1.2.3.4\ndigests = sha256, sha384, sha512\nsigner_digest = sha256\ness_cert_id_alg = sha256\n");
            using var openssl = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("openssl", ["ts", "-reply", "-config", In("tsa.cnf"), "-queryfile", In("request.tsq"), "-signer", In("clock.pem"), "-inkey", In("clock.key"), "-chain", In("issuer.pem"), "-out", In("answer.tsr")]) { RedirectStandardError = true })!;
            var said = await openssl.StandardError.ReadToEndAsync(ct); // it always complains about settings that need not be there
            await openssl.WaitForExitAsync(ct);
            Assert.True(openssl.ExitCode == 0, said);
            return File.ReadAllBytes(In("answer.tsr"));
        }
    }

    /// <summary>Every emoji of Unicode in the package with emoji, one on a page, and beside each file the characters of its pages.</summary>
    [Fact]
    public void Emoji()
    {
        var folder = In("emoji");
        var list = Environment.GetEnvironmentVariable("DRUK_EMOJI") is { Length: > 0 } path ? File.ReadLines(path) : [];
        var signs = list.Where(line => line.Length > 0 && line[0] != '#').Select(line => line[..line.IndexOf(';')].Trim()).ToArray();
        // Some are in the typeface of the text as well, and that comes first unless a picture is asked for.
        var wanted = signs.Select(line => (Line: line, Text: string.Concat(line.Split(' ').Select(code => char.ConvertFromUtf32(int.Parse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture))))))
            .Where(sign => sign.Line.Contains(' ') || !Liberation.Sans.Regular.Has(Rune.GetRuneAt(sign.Text, 0)));
        foreach (var (number, part) in wanted.Chunk(200).Index())
        {
            var standard = number % 2 == 0 ? PdfStandard.PdfA2a : PdfStandard.PdfA2u;
            var body = part.SelectMany((sign, i) => i == 0 ? (Block[])[new Paragraph(new Text(sign.Text, new() { Size = 64 }))] : [new PageBreak(), new Paragraph(new Text(sign.Text, new() { Size = 64 }))]).ToArray();
            var document = Document(body) with { Fallback = [Noto.Emoji], Page = new() { Width = 120, Height = 110, Margins = 10 }, Title = "Emoji", Language = "en" };
            File.WriteAllBytes(Path.Combine(folder, $"{number:00}-{standard}.pdf"), document.Print(new() { Standard = standard }).Bytes);
            File.WriteAllLines(Path.Combine(folder, $"{number:00}-{standard}.txt"), part.Select(sign => sign.Line));
        }
        Done(folder);
    }

    /// <summary>Formulas, one on a page, beside each file what stands where on its pages, and all that Druk has read from the table MATH of the font.</summary>
    [Fact]
    public void Formulas()
    {
        var folder = In("math");
        string[] simple = ["a+b", "a=b", "x^2", "x_i", "x_i^2", "V_0^2", "f^2", "A^2", @"\sin x", @"\frac{a}{b}", @"\frac{x+1}{y_1}", @"\frac12", @"\sqrt{x}", @"\sqrt{\frac{a}{b}}", @"\sqrt[3]{x}", @"\sum_{i=1}^{n} i", @"\int_0^1 x", @"\int_a^b f(x)\,dx", @"\lim_{x\to 0} x",
            @"\left(\frac{a}{b}\right)", @"\left[\frac{\frac{a}{b}}{c}\right]", @"\hat{x}", @"\bar{A}", @"\vec{F}", @"\hat{i}", @"\overline{ab}", @"\binom{n}{k}", @"\begin{matrix}a&b\\c&d\end{matrix}", @"e^{x^2}", @"x^{\frac{a}{b}}", @"a_{b_c}", @"(x+y)^n"];
        foreach (var (number, part) in simple.Select(source => (Source: source, InText: false)).Concat(simple.Select(source => (Source: source, InText: true))).Concat(Druk.Samples.Formulas.All.Select(one => (one.Source, InText: false))).Chunk(60).Index())
        {
            var formulas = part.Select(one => Formula.Read(one.Source, new() { Size = 100, InText = one.InText })).ToArray();
            var standard = number % 2 == 0 ? PdfStandard.PdfA2a : PdfStandard.PdfA2u;
            var document = Document([.. formulas.SelectMany((one, i) => i == 0 ? (Block[])[one.Drawing] : [new PageBreak(), one.Drawing])]) with { Page = new() { Width = 5000, Height = 2500, Margins = 10 }, Title = "Formulas", Language = "en" };
            File.WriteAllBytes(Path.Combine(folder, $"{number}-{standard}.pdf"), document.Print(new() { Standard = standard }).Bytes);
            File.WriteAllText(Path.Combine(folder, $"{number}-{standard}.json"), JsonSerializer.Serialize(part.Zip(formulas, (one, formula) => new { one.Source, one.InText, formula.Width, formula.Height, formula.Depth, Signs = Signs(formula) })));
        }
        var table = new Druk.Formulas.MathTable(Formula.DefaultFont);
        var glyphs = Enumerable.Range(0, Formula.DefaultFont.GlyphCount).Select(i => (ushort)i);
        File.WriteAllText(Path.Combine(folder, "table.json"), JsonSerializer.Serialize(new
        {
            Constants = Enum.GetValues<Druk.Formulas.Constant>().Select(one => table[one]), table.LeastOverlap, table.LeastOperator, table.ScriptScale, table.SmallestScale, table.DegreeRise,
            Glyphs = glyphs.Select(glyph => new
            {
                Slant = table.Slant(glyph), Hook = table.Hook(glyph), Up = table.Sizes(glyph, false).Select(one => new[] { one.Glyph, one.Length }), Across = table.Sizes(glyph, true).Select(one => new[] { one.Glyph, one.Length }),
                PartsUp = Parts(glyph, false), PartsAcross = Parts(glyph, true), Kerns = Enumerable.Range(0, 4).Select(corner => Enumerable.Range(-6, 20).Select(height => table.Kern(glyph, (Druk.Formulas.Corner)corner, height * 70))),
            }),
        }));
        Done(folder);

        IEnumerable<int[]> Parts(ushort glyph, bool across) => table.Parts(glyph, across).Select(part => new[] { part.Glyph, part.Start, part.End, part.Length, part.Repeats ? 1 : 0 });

        // Places are counted from where the line of the letters starts, up.
        static List<object[]> Signs(Formula formula)
        {
            var all = new List<object[]>();
            foreach (var shape in formula.Drawing.Shapes)
            {
                if (shape is Shape.Rectangle rule) all.Add(["", 0, rule.X, formula.Height - formula.Depth - rule.Y, rule.Width, rule.Height]);
                if (shape is Shape.Path path) all.Add(["pieces", 0, path.Steps.Where(step => step.Kind != StepKind.Close).Min(step => step.End.X), 0, 0, 0]);
                if (shape is not Shape.Signs signs) continue;
                var x = signs.X;
                foreach (var (glyph, means, advance) in signs.Glyphs)
                {
                    all.Add([means, glyph, x, formula.Height - formula.Depth - signs.Y, signs.Size, 0]);
                    x += advance;
                }
            }
            return all;
        }
    }

    /// <summary>PDF files and beside each its pages as SVG, which have to look the same.</summary>
    [Fact]
    public void Svg()
    {
        var folder = In("svg");
        foreach (var (name, document, pages, blocks) in Everything())
        {
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), document.Print(new() { ShowBlocks = blocks }).Bytes);
            var drawn = Assert.IsType<SvgResult.Done>(document.ToSvg(new() { ShowBlocks = blocks, Pages = pages }));
            foreach (var page in drawn.Pages) File.WriteAllBytes(Path.Combine(folder, $"{name}.{page.Number}.svg"), page.Bytes);
        }
        Done(folder);
    }

    /// <summary>The same PDF files and beside each its pages as PNG, large enough for every letter to be looked at, and the first one also as large as programs show it.</summary>
    [Fact]
    public void Images()
    {
        var folder = In("images");
        Parallel.ForEach(Everything(), new() { MaxDegreeOfParallelism = 3 }, one =>
        {
            var (name, document, pages, blocks) = one;
            if (blocks) return; // lines around blocks are only for the preview
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), document.Print().Bytes);
            var paper = document.Page ?? new();
            // A picture is compared pixel by pixel, because every program enlarges it in its own way.
            var size = Math.Max(paper.Width, paper.Height);
            var zoom = name.StartsWith("picture-", StringComparison.Ordinal) ? 1 : name.StartsWith("drawing-", StringComparison.Ordinal) ? Math.Clamp(1000 / size, 1, 8) : Math.Max(4, Math.Min(8, 400 / size));
            foreach (var page in Drawn(document, new() { Pages = pages, Dpi = 72 * zoom })) File.WriteAllBytes(Path.Combine(folder, $"{name}.{page.Number}.png"), page.Png);
            if (zoom >= 4 && !name.StartsWith("drawing-", StringComparison.Ordinal)) File.WriteAllBytes(Path.Combine(folder, name + ".small.png"), Drawn(document, new() { Pages = ..1, Width = 1000 })[0].Png);
        });
        Done(folder);

        static IReadOnlyList<PageImage> Drawn(Document document, ImageOptions options)
        {
            var result = document.ToImages(options);
            return Assert.IsType<ImageResult.Done>(result).Pages;
        }
    }

    /// <summary>Samples, documents of anything in anything, the letters of every font, every picture and every drawing.</summary>
    private static IEnumerable<(string Name, Document Document, Range Pages, bool Blocks)> Everything()
    {
        var picture = Picture.Load(PngMaker.Soft(64)); // one of dots at random is made larger by every program in another way
        foreach (var (name, document) in FileTests.Samples()) yield return (name, (name == "specimen" ? Druk.Samples.Specimen.Make(picture) : document) with { Attachments = [] }, .., false);
        yield return ("blocks", Druk.Samples.Invoice.Make(), .., true);
        for (int seed = 0, written = 0; written < 400; seed++)
        {
            var (document, _) = RefusalTests.Any(seed, picture);
            if (document.ToPdf(new() { MaxPages = 60 }) is not PdfResult.Done) continue;
            yield return ($"random-{seed}", document with { Attachments = [] }, ..12, false);
            written++;
        }
        var characters = Characters() + string.Concat(Enumerable.Range(0x4E00, 400).Select(code => (char)code));
        foreach (var path in Given("DRUK_FONTS", ".ttf", ".otf"))
        {
            var font = Font.Load(File.ReadAllBytes(path));
            var lines = characters.Where(letter => font.Has(new(letter))).Chunk(24).Take(90).Select(part => (Block)new Paragraph(new string(part)) { Style = new() { Size = 14 } });
            yield return (Path.GetFileName(path), Document([.. lines]) with { Font = new(font) }, .., false);
        }
        foreach (var path in Given("DRUK_PICTURES", ".png", ".jpg"))
            if (Picture.TryLoad(File.ReadAllBytes(path), out var one, out _) && one is { Width: < 2000, Height: < 2000 })
                yield return ("picture-" + Path.GetFileName(path), Document(new Image(one) { Width = one.Width }) with { Page = new() { Width = one.Width + 20, Height = one.Height + 20, Margins = 10 } }, .., false);
        var root = Environment.GetEnvironmentVariable("DRUK_DRAWINGS") ?? "";
        string[] drawings = root.Length == 0 ? [] : [.. Directory.EnumerateFiles(root, "*.svg", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        var seen = new HashSet<string>(); // many files draw the same
        foreach (var (number, path) in drawings.Index())
            if (Drawing.TryLoadSvg(File.ReadAllBytes(path), out var drawing, out _) && Document(drawing!) with { Page = new() { Width = Math.Max(3, drawing.CanvasWidth), Height = Math.Max(3, drawing.CanvasHeight), Margins = 0 } } is var document && document.ToSvg() is SvgResult.Done { Pages: [var only] } && seen.Add(only.ToString()))
                yield return ($"drawing-{number:0000}-{Path.GetFileNameWithoutExtension(path)}", document, .., false);
    }

    /// <summary>Barcodes, each on a page, and what they have to say when read.</summary>
    [Fact]
    public void Barcodes()
    {
        var folder = In("barcodes");
        var random = new Random(3);
        string Digits(int count) => string.Concat(Enumerable.Range(0, count).Select(_ => (char)('0' + random.Next(10))));
        string Mixed(int count) // runs of digits, of capitals with control characters, and of anything
        {
            var text = new StringBuilder();
            while (text.Length < count)
                for (int kind = random.Next(4), run = random.Next(1, 9); run > 0; run--) text.Append(kind switch { 0 => (char)random.Next('0', '9' + 1), 1 => (char)random.Next(0, 96), 2 => (char)random.Next(32, 127), _ => (char)random.Next(96, 128) });
            return text.ToString(0, count);
        }

        string Element() => random.Next(8) switch
        {
            0 => "(01)" + Checked(Digits(13)), 1 => "(00)" + Checked(Digits(17)), 2 => "(17)" + Digits(6), 3 => "(3103)" + Digits(6), 4 => "(20)" + Digits(2),
            5 => "(10)" + Lot(), 6 => "(21)" + Lot(), _ => "(400)" + Lot(),
        };
        string Lot() => string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => "ABCXYZabcxyz0123456789012345678901234-/._"[random.Next(41)]));
        var codes = new List<(BarcodeKind Kind, string Text)>();
        for (var value = 0; value < 103; value += 6) codes.Add((BarcodeKind.Code128, string.Concat(Enumerable.Range(value, 6).Select(part => (part % 100).ToString("00", CultureInfo.InvariantCulture))))); // every pair of digits
        for (var ch = 0; ch < 128; ch += 8) codes.Add((BarcodeKind.Code128, string.Concat(Enumerable.Range(ch, 8).Select(one => (char)one)))); // and every character
        for (var i = 0; i < 300; i++) codes.Add((BarcodeKind.Code128, Mixed(random.Next(1, 30))));
        for (var i = 0; i < 150; i++) codes.Add((BarcodeKind.Ean13, i % 10 + Digits(11)));
        for (var i = 0; i < 60; i++) codes.Add((BarcodeKind.Ean8, Digits(7)));
        while (codes.Count(code => code.Kind == BarcodeKind.Gs1128) < 150)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 4)).Select(_ => Element()));
            if (text.Length - 2 * text.Count(ch => ch == '(') + 3 <= 48) codes.Add((BarcodeKind.Gs1128, text));
        }
        foreach (var kind in codes.GroupBy(code => code.Kind))
        {
            Block[] blocks = [.. kind.SelectMany((code, i) => (Block[])[.. i == 0 ? (Block[])[] : [new PageBreak()], new Barcode(code.Text, kind.Key) { ModuleWidth = 2, Height = 60, Align = Align.Centre }])];
            File.WriteAllBytes(Path.Combine(folder, $"{kind.Key}-PdfA2u.pdf"), (Document(blocks) with { Page = new() { Width = 1000, Height = 120, Margins = 10 } }).Print(new() { Standard = PdfStandard.PdfA2u }).Bytes);
            File.WriteAllBytes(Path.Combine(folder, $"{kind.Key}.docx"), DocxTests.Word(Document([.. kind.Select(code => new Barcode(code.Text, kind.Key))]) with { Page = new() { Width = 1000, Height = 1000, Margins = 10 } }).Bytes);
            // And the bars alone, as the numbers of modules, for a reader that does not need a page.
            File.WriteAllLines(Path.Combine(folder, $"{kind.Key}-PdfA2u.txt"), kind.Select(code => JsonSerializer.Serialize(new[] { code.Text, string.Concat(BarPattern.Make(new(code.Text, code.Kind)).Widths.Select(width => (char)('0' + width))) })));
        }
        Done(folder);

        static string Checked(string digits)
        {
            var sum = digits.Reverse().Select((digit, i) => (digit - '0') * (i % 2 == 0 ? 3 : 1)).Sum();
            return digits + (10 - sum % 10) % 10;
        }
    }

    /// <summary>Two versions in one, as PDF and as a Word file, and beside it each version alone. An office program that accepts or rejects everything has to come to one of them.</summary>
    [Fact]
    public void Changes()
    {
        var folder = In("changes");
        var pairs = Enumerable.Range(0, 120).Select(seed => (Name: $"any-{seed}", ChangeTests.Pair(seed).Before, ChangeTests.Pair(seed).After))
            .Append(("agreement", Druk.Samples.Agreement.First(), Druk.Samples.Agreement.Second()));
        foreach (var (name, before, after) in pairs)
        {
            var made = after.ChangesSince(before, "Somebody", new(2026, 12, 31, 18, 0, 0, TimeSpan.Zero)).Document;
            if (made.Body is [Paragraph first, ..]) made = made with { Body = [first with { Style = (first.Style ?? new()) with { Comment = new("A remark\nin two lines") } }, .. made.Body.Skip(1)] };
            foreach (var standard in new[] { PdfStandard.PdfA2a, PdfStandard.PdfA2b }) File.WriteAllBytes(Path.Combine(folder, $"{name}-{standard}.pdf"), made.Print(new() { Standard = standard }).Bytes);
            foreach (var (kind, document) in new[] { ("both", made), ("old", before), ("new", after) }) File.WriteAllBytes(Path.Combine(folder, $"{name}.{kind}.docx"), DocxTests.Word(document).Bytes);
        }
        Done(folder);
    }

    /// <summary>The same pairs, but as two Word files that are opened and compared, so that the older one gets what the newer one says as changes.</summary>
    [Fact]
    public void Revised()
    {
        var folder = In("revised");
        var (given, told) = (0, new List<string>());
        // Most of these pairs differ in something that cannot be a change, so it takes more of them than there shall be files.
        foreach (var seed in Enumerable.Range(0, 400))
        {
            if (given == 80) break;
            var (before, after) = (DocxTests.Word(ChangeTests.Pair(seed).Before).Bytes, DocxTests.Word(ChangeTests.Pair(seed).After).Bytes);
            var file = ((WordOpenResult.Opened)WordFile.Open(before)).File;
            var (edits, notices) = file.ChangesTo(((WordOpenResult.Opened)WordFile.Open(after)).File);
            if (edits.Count == 0 || notices.Count > 0)
            {
                told.Add($"{seed}: {string.Join(" | ", notices)}");
                continue;
            }
            var made = Assert.IsType<WordReviseResult.Done>(file.Revise(edits, new() { Author = "Somebody", Time = new(2027, 1, 1, 9, 0, 0, TimeSpan.Zero) })).Bytes;
            DocxTests.Validate(made, $"any-{seed}");
            foreach (var (kind, bytes) in new[] { ("both", made), ("old", before), ("new", after) }) File.WriteAllBytes(Path.Combine(folder, $"any-{seed}.{kind}.docx"), bytes);
            given++;
        }
        File.WriteAllLines(Path.Combine(folder, "told.txt"), told); // to be read by somebody: each has to be true
        Assert.Equal(80, given);
        Done(folder, "*.docx");
    }

    /// <summary>Random Markdown and what it is in HTML, for the reader that GitHub uses.</summary>
    [Fact]
    public void Marked()
    {
        var folder = In("markdown");
        string[] parts = ["\n", "\n", "\n\n", "    ", "  ", "\t", " ", "> ", "- ", "+ ", "1. ", "2) ", "# ", "## ", "* ", "*", "**", "***", "_", "__", "`", "``", "```", "~~~", "~~", "[", "]", "(", ")", "![", "](/u)", "](<a b>)", "](/u 'title')", "[a]", "[a]: /url\n", "|", "|-|-|\n", "a|b\n", ":-:", "---\n", "===\n",
            "<br>", "<!--", "-->", "<div>", "</div>", "<b x='y'>", "\\", "&amp;", "&#65;", "word", "word", "łódź", "a", "http://example.com/a", "www.example.com", "<https://example.com>", "#", "x", ".", ",", "!", "\"", "\u00A0", "- [ ] ", "- [x] "];
        Parallel.For(0, 4, part =>
        {
            var texts = Enumerable.Range(5000 * part, 5000).Select(seed =>
            {
                var random = new Random(seed);
                return string.Concat(Enumerable.Range(0, random.Next(2, 30)).Select(_ => parts[random.Next(parts.Length)]));
            });
            File.WriteAllText(Path.Combine(folder, $"{part}.json"), System.Text.Json.JsonSerializer.Serialize(texts.Select(text => new[] { text, MarkdownTests.Html(text, true) })));
        });
    }

    /// <summary>The blocks that stand in the text itself in Word, and not in a cell or a frame.</summary>
    private static IEnumerable<Block> InTheText(IEnumerable<Block> blocks) => blocks.SelectMany(block => block switch
    {
        Column column => InTheText(column.Blocks),
        MultiColumn columns => InTheText(columns.Blocks),
        _ => [block],
    });
}
