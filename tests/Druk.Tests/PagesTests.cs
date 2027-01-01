using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Druk.Pages;
using Druk.Samples;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Whole pages of PDF files: opening, joining, taking apart, turning, and one drawn on another.</summary>
public class PagesTests
{
    internal static OpenResult.Opened Open(byte[] file, string? password = null) => PdfPages.Open(file, new() { Password = password }) as OpenResult.Opened ?? throw new Xunit.Sdk.XunitException($"Refused: {PdfPages.Open(file, new() { Password = password })}");

    private static OpenResult.Opened Open(string file) => Open(Encoding.Latin1.GetBytes(file));

    internal static PagesResult.Done Write(PdfPages pages) => pages.ToPdf() as PagesResult.Done ?? throw new Xunit.Sdk.XunitException($"Refused: {pages.ToPdf()}");

    private static PagesRejection Refuse(byte[] file, string? password = null) => Assert.IsType<OpenResult.Rejected>(PdfPages.Open(file, new() { Password = password })).Reason;

    /// <summary>A file with this drawing and these pages, without a table, which nobody misses.</summary>
    private static string Plain(string pages, string rest = "", string drawing = "0 0 10 10 re f") =>
        $"%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R {rest}>> endobj\n2 0 obj <</Type /Pages {pages}>> endobj\n9 0 obj <</Length {drawing.Length}>> stream\n{drawing}\nendstream endobj\ntrailer <</Root 1 0 R>>\n";

    internal static string Drawing(PdfPages pages, int page = 0)
    {
        var (source, leaf) = (pages[page].Source, pages[page].Leaf);
        var contents = source.Resolve(leaf.Own["Contents"], PagesFiltersTests.Work());
        return string.Join('|', (contents.AsArray ?? [leaf.Own["Contents"]]).Select(stream => Encoding.Latin1.GetString(source.Data(source.Get(stream.Target, PagesFiltersTests.Work()), PagesFiltersTests.Work())!)));
    }

    internal static Entries Dictionary(PdfPage page, params string[] way)
    {
        var at = page.Leaf.Own;
        foreach (var key in way) at = page.Source.Resolve(at[key], PagesFiltersTests.Work()).AsDictionary!;
        return at;
    }

    [Fact]
    public void Pages_of_Druk_come_back_as_they_were()
    {
        foreach (var standard in new[] { PdfStandard.Pdf17, PdfStandard.PdfA2a })
        {
            var opened = Open(Report.Make(3, 80).Print(new() { Standard = standard }).Bytes);
            Assert.Equal((false, false, false), (opened.Repaired, opened.Encrypted, opened.Restricted));
            var again = Write(opened.Pages);
            Assert.Equal(standard == PdfStandard.Pdf17 ? [] : [PagesLoss.Structure, PagesLoss.Standard], again.Lost);
            var pages = Open(again.Bytes).Pages;
            Assert.Equal((opened.Pages.Count, opened.Pages.Count), (pages.Count, again.Pages));
            for (var i = 0; i < pages.Count; i++)
            {
                Assert.Equal(opened.Pages[i].Size, pages[i].Size);
                Assert.Equal(Drawing(opened.Pages, i), Drawing(pages, i));
            }
            Assert.Equal(again.Bytes, Write(pages).Bytes); // nothing is left to lose
        }
    }

    [Fact]
    public void Lists_of_pages_are_put_together_as_any_others()
    {
        var (invoice, letter) = (Open(Druk.Samples.Invoice.Make().Print().Bytes).Pages, Open(Letter.Make().Print().Bytes).Pages);
        PdfPages all = [.. invoice, .. letter[1..], letter[0].Turned(90)];
        Assert.Equal(invoice.Count + letter.Count, all.Count);
        Assert.Equal(new PageSize(letter[0].Size.Height, letter[0].Size.Width), all[^1].Size);
        Assert.Equal(all.Count, Open(Write(all).Bytes).Pages.Count);
        Assert.Equal(Write([.. invoice, .. letter, letter[0]]).Bytes, Write(PdfPages.Join(invoice, letter, letter[0])).Bytes);
        Assert.Equal(PagesRejection.NoPages, Assert.IsType<PagesResult.Rejected>(new PdfPages[] { [] }[0].ToPdf()).Reason);
        Assert.Throws<ArgumentOutOfRangeException>(() => letter[0].Turned(45));
        Assert.Throws<ArgumentNullException>(() => PdfPages.Of(letter[0], null!));
    }

    [Fact]
    public void Only_what_a_page_needs_comes_along()
    {
        var file = Specimen.Make([Picture.FromPixels(200, 200, Noise())]).Print().Bytes;
        static byte[] Noise()
        {
            var noise = new byte[160_000];
            new Random(1).NextBytes(noise);
            return noise;
        }
        var pages = Open(file).Pages;
        var sizes = pages.Select(page => Write(page).Bytes.Length).ToArray();
        Assert.True(sizes.Min() < file.Length / 3, $"{sizes.Min()} of {file.Length}");
        var twice = Write([.. pages, .. pages]).Bytes.Length;
        Assert.True(twice < Write(pages).Bytes.Length * 1.1 + 2000 * pages.Count, "The same objects were copied twice.");
    }

    [Fact]
    public void A_page_whose_drawing_is_damaged_keeps_all_it_might_need()
    {
        // The drawing says that it is packed, and is not. Other programs read it all the same, and it calls for more than Druk can know.
        var file = Open(Plain("/Kids [3 0 R 4 0 R] /Count 2 /Resources 5 0 R") + "3 0 obj <</Type /Page /Contents 6 0 R>> endobj 4 0 obj <</Type /Page /Contents 9 0 R>> endobj 5 0 obj <</Font <</F 7 0 R>>>> endobj " +
            "7 0 obj <</Type /Font>> endobj 6 0 obj <</Length 24 /Filter /FlateDecode>> stream\nBT /#46 9 Tf (a) Tj ET   \nendstream endobj ").Pages;
        Assert.True(Dictionary(Open(Write(file[0]).Bytes).Pages[0], "Resources", "Font").Has("F"));
        Assert.False(Dictionary(Open(Write(file[1]).Bytes).Pages[0], "Resources", "Font").Has("F"));
    }

    [Fact]
    public void Links_and_bookmarks_follow_their_pages()
    {
        var file = Document(new Heading(1, "One"), new Paragraph(new Link("#three", "to three"), " ", new Link("https://example.com/a", "out")), new PageBreak(), new Heading(1, "Two"), new Heading(2, "Below"),
            new PageBreak(), new Heading(1, "Three") { Id = "three" }, new Paragraph(new Link("#three", "here"))).Print().Bytes;
        var pages = Open(file).Pages;
        Assert.Equal("One Two(Below) Three 1>3 1>https://example.com/a 3>3", Ways(pages));
        Assert.Equal("One Three 1>1 2>1 2>https://example.com/a", Ways([pages[2], pages[0]], PagesLoss.Bookmarks));
        Assert.Equal("One Two(Below) 1>https://example.com/a", Ways(pages[..2], PagesLoss.Links, PagesLoss.Bookmarks));
        // In two copies of a file each link stays in its own.
        Assert.Equal("One Two(Below) Three 1>3 1>https://example.com/a 3>3 4>6 4>https://example.com/a 6>6", Ways([.. pages, .. pages]));

        static string Ways(PdfPages some, params PagesLoss[] lost)
        {
            var done = Write(some);
            Assert.Equal(lost, done.Lost);
            var made = Open(done.Bytes).Pages;
            var source = made[0].Source;
            var said = new List<string>(Titles(source.Root["Outlines"]));
            for (var i = 0; i < made.Count; i++)
                foreach (var note in source.Resolve(made[i].Leaf.Own["Annots"], PagesFiltersTests.Work()).AsArray ?? [])
                {
                    var about = source.Resolve(note, PagesFiltersTests.Work()).AsDictionary!;
                    said.Add($"{i + 1}>{(about["Dest"].AsArray is { } way ? source.PageOf[way[0].Target] + 1 : Encoding.Latin1.GetString(about["A"].AsDictionary!["URI"].AsText!))}");
                }
            return string.Join(' ', said);

            IEnumerable<string> Titles(Value parent)
            {
                if (source.Resolve(parent, PagesFiltersTests.Work()).AsDictionary is not { } about) yield break;
                for (var next = about["First"]; source.Resolve(next, PagesFiltersTests.Work()).AsDictionary is { } item; next = item["Next"])
                {
                    var kids = string.Join(' ', Titles(next));
                    yield return Encoding.Latin1.GetString(item["Title"].AsText!) + (kids.Length > 0 ? $"({kids})" : "");
                }
            }
        }
    }

    [Fact]
    public void Links_to_places_with_names_work_and_scripts_go()
    {
        var file = Open(Plain("/Kids [3 0 R 4 0 R] /Count 2", "/Dests <</old [4 0 R /Fit]>> /Names <</Dests 5 0 R /EmbeddedFiles <<>>>> /OpenAction <</S /JavaScript /JS (x)>>") +
            "3 0 obj <</Type /Page /Annots [<</Subtype /Link /Dest /old>> <</Subtype /Link /A <</S /GoTo /D (new)>>>> <</Subtype /Link /A <</S /Launch /F (x.exe)>>>> <</Subtype /Link /A <</S /URI /URI (u) /Next <</S /JavaScript>>>>>>]>> endobj " +
            "4 0 obj <</Type /Page /AA <</O <<>>>>>> endobj 5 0 obj <</Kids [6 0 R 5 0 R]>> endobj 6 0 obj <</Names [(new) <</D [4 0 R /XYZ 1 2 null]>>]>> endobj ");
        var done = Write(file.Pages);
        Assert.Equal([PagesLoss.Attachments, PagesLoss.Actions], done.Lost);
        var text = string.Concat(Everything(done.Bytes));
        Assert.Equal(["/Fit", "/XYZ 1 2 null"], Regex.Matches(text, @"/Dest \[\d+ 0 R ([^\]]*)\]").Select(match => match.Groups[1].Value));
        Assert.Contains("/URI (u)", text);
        Assert.DoesNotContain("JavaScript", text);
        Assert.DoesNotContain("x.exe", text);
    }

    /// <summary>All objects of a file that Druk wrote, as text.</summary>
    private static IEnumerable<string> Everything(byte[] file) => new PrintedFile(file) is var printed ? printed.Numbers.Select(printed.Object) : [];

    [Fact]
    public void Trees_of_the_other_file_stay_there()
    {
        // Everything here leads to the second page, which nobody asked for.
        var file = Plain("/Kids [3 0 R 4 0 R] /Count 2", "/StructTreeRoot 7 0 R") + "3 0 obj <</Type /Page /Parent 2 0 R /StructParents 0 /Contents 9 0 R /Resources <</Properties <</A 7 0 R /B 4 0 R /C 2 0 R /D 1 0 R>>>> " +
            "/Annots [5 0 R 6 0 R]>> endobj 4 0 obj <</Type /Page /Contents 8 0 R /Secret true>> endobj 5 0 obj <</Subtype /Highlight /P 4 0 R /Popup 6 0 R /IRT 5 0 R /StructParent 1 /Parent 4 0 R>> endobj " +
            "6 0 obj <</Subtype /Popup /Parent 5 0 R>> endobj 7 0 obj <</Type /StructTreeRoot /K 4 0 R>> endobj 8 0 obj <</Length 6>> stream\nsecret\nendstream endobj ";
        var text = string.Concat(Everything(Write(Open(file).Pages[0]).Bytes));
        Assert.DoesNotContain("Secret", text);
        Assert.DoesNotContain("StructTreeRoot", text);
        Assert.DoesNotContain("StructParent", text);
        Assert.Matches(@"/Subtype /Highlight/Popup (\d+) 0 R/IRT \d+ 0 R", text);
        Assert.Matches(@"/Subtype /Popup/Parent \d+ 0 R", text);
        Assert.Single(Regex.Matches(text, @"/Type /Page\b"));
    }

    [Fact]
    public void Sizes_and_turns_come_from_the_nodes_above()
    {
        var file = Open(Plain("/Kids [3 0 R 4 0 R 5 0 R 6 0 R] /Count 4 /MediaBox [0 0 100 200] /Rotate 90 /Resources <</A /B>>") +
            "3 0 obj <</Type /Page /Parent 2 0 R>> endobj 4 0 obj <</Type /Page /MediaBox [60 50 10 20] /CropBox [0 30 30 90] /Rotate -180 /UserUnit 2>> endobj " +
            "5 0 obj <</Type /Page /CropBox [500 500 600 600] /Rotate 0>> endobj 6 0 obj <</Type /Page /MediaBox [0 0 0 0] /Rotate (x)>> endobj ");
        Assert.True(file.Repaired);
        PageSize[] sizes = [new(200, 100), new(40, 40), new(100, 200), new(612, 792)];
        Assert.Equal(sizes, file.Pages.Select(page => page.Size));
        var made = Open(Write(file.Pages).Bytes).Pages;
        Assert.Equal(sizes, made.Select(page => page.Size));
        Assert.Equal([90, 180, 0, 0], made.Select(page => page.Turn));
        Assert.True(Dictionary(made[0], "Resources")["A"].Is("B"));
        Assert.Equal([0, 90], Open(Write(file.Pages[..2].Turned(-90).Turned(360)).Bytes).Pages.Select(page => page.Turn).Order());
    }

    [Fact]
    public void Upper_left_corners_come_together_however_pages_are_turned()
    {
        foreach (var below in new[] { 0, 90, 180, 270 })
            foreach (var above in new[] { 0, 90, 180, 270 })
                foreach (var later in new[] { 0, 90 })
                {
                    var paper = Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /MediaBox [-50 -50 900 900] /CropBox [10 20 310 420] /Rotate {below} /UserUnit 2 /Contents 9 0 R>> endobj ").Pages[0];
                    var stamp = Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /MediaBox [5 7 65 47] /Rotate {above} /Contents 9 0 R>> endobj ").Pages[0];
                    var both = paper.With(over: stamp).Turned(later);
                    var made = Open(Write(both).Bytes).Pages[0];
                    Assert.Equal((below + later) % 360, made.Turn);
                    var match = Regex.Match(Drawing(made), @"q (\S+) (\S+) (\S+) (\S+) (\S+) (\S+) cm /Druk0 Do Q\n$");
                    var numbers = match.Groups.Values.Skip(1).Select(group => double.Parse(group.Value, CultureInfo.InvariantCulture)).ToArray();
                    var way = new Matrix(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4], numbers[5]);
                    // Where the stamp lands on the paper as one sees it before it is turned once more.
                    var seen = way.Then(Matrix.Seen(paper.Leaf.Crop, below, 2)).Around(stamp.Leaf.Crop);
                    var (width, height) = above % 180 == 0 ? (60, 40) : (40, 60);
                    Assert.Equal((0, paper.Size.Height - height, width, paper.Size.Height), (Math.Round(seen.Left, 3), Math.Round(seen.Bottom, 3), Math.Round(seen.Right, 3), Math.Round(seen.Top, 3)));
                }
    }

    [Fact]
    public void Drawing_that_does_not_clean_up_harms_nothing_drawn_after_it()
    {
        var stamp = Open(Document("Copy").Print().Bytes).Pages[0];
        Assert.Equal("q\n|q 5 0 0 5 0 0 cm|\nQ Q\nq 1 0 0 1 0 -49.89 cm /Druk0 Do Q\n", With("q 5 0 0 5 0 0 cm"));
        Assert.Equal("q\n|  5 0 0 5 0 0 cm  |\nQ\nq 1 0 0 1 0 -49.89 cm /Druk0 Do Q\n", With("Q 5 0 0 5 0 0 cm Q"));

        string With(string drawing)
        {
            var page = Open(Plain("/Kids [3 0 R]", drawing: drawing) + "3 0 obj <</Type /Page /Contents 9 0 R /Resources <</XObject <</X 9 0 R>> /Font 8 0 R>>>> endobj 8 0 obj <</F 9 0 R>> endobj ").Pages[0];
            var made = Open(Write(page.With(over: stamp)).Bytes).Pages;
            Assert.Equal(["X", "Druk0"], Enumerable.Range(0, 2).Select(i => Dictionary(made[0], "Resources", "XObject")[i].Key));
            Assert.True(Dictionary(made[0], "Resources", "Font").Has("F"));
            return Drawing(made);
        }
    }

    [Fact]
    public void One_stamp_serves_all_pages_and_a_letterhead_its_sheets()
    {
        var letter = Open(Report.Make(1, 80).Print().Bytes).Pages;
        var paper = Open((Document("First sheet", new PageBreak(), "Next sheet") with { Page = PageSetup.A4 }).Print().Bytes).Pages;
        Assert.True(letter.Count > 3);
        var made = Open(Write(letter.With(over: paper[0], under: paper)).Bytes).Pages;
        var forms = made.Select(page => (Under: Dictionary(page, "Resources", "XObject")["Druk0"].Target, Over: Dictionary(page, "Resources", "XObject")["Druk1"].Target)).ToArray();
        Assert.Equal(2, forms.Select(form => form.Under).Distinct().Count());
        Assert.Single(forms.Skip(1).Select(form => form.Under).Distinct());
        Assert.All(forms, form => Assert.Equal(forms[0].Under, form.Over));
        Assert.StartsWith("q 1 0 0 1 0 0 cm /Druk0 Do Q\nq\n|", Drawing(made));
        Assert.Equal(Write(letter).Bytes, Write(letter.With(over: [], under: null)).Bytes);
        // A page with a stamp can be a stamp itself.
        var deep = letter[0];
        for (var i = 0; i < 100; i++) deep = paper[0].With(over: deep);
        Assert.Single(Open(Write(deep).Bytes).Pages);
        Assert.Throws<ArgumentException>(() => paper[0].With(over: paper[0].With(under: deep)));
    }

    [Fact]
    public void Links_of_a_page_drawn_on_another_work_where_they_are_seen()
    {
        var stamp = Open((Document(new Paragraph(new Link("https://example.com/x", "here"))) with { Page = new() { Width = 100, Height = 50, Margins = 10 } }).Print().Bytes).Pages[0];
        var made = Open(Write(Open(Document("a").Print().Bytes).Pages[0].With(over: stamp)).Bytes).Pages[0];
        var link = made.Source.Resolve(made.Source.Resolve(made.Leaf.Own["Annots"], PagesFiltersTests.Work()).AsArray![0], PagesFiltersTests.Work()).AsDictionary!;
        var area = made.Source.Rectangle(link["Rect"], PagesFiltersTests.Work())!.Value;
        Assert.Equal((10.0, true), (area.Left, area.Top <= made.Size.Height - 9.9 && area.Top > made.Size.Height - 15));
    }

    [Fact]
    public void Fields_become_part_of_the_page()
    {
        var file = Open(Plain("/Kids [3 0 R]", "/AcroForm <</Fields [4 0 R 5 0 R 6 0 R 7 0 R] /DR <</Font <<>>>> /SigFlags 3>>") +
            "3 0 obj <</Type /Page /Annots [4 0 R 5 0 R 6 0 R 7 0 R]>> endobj 4 0 obj <</Subtype /Widget /FT /Tx /V (seen) /Rect [10 10 110 30] /AP <</N 8 0 R>>>> endobj " +
            "5 0 obj <</Subtype /Widget /FT /Btn /AS /On /Rect [0 0 10 10] /AP <</N <</On 8 0 R /Off 9 0 R>>>>>> endobj 6 0 obj <</Subtype /Widget /Parent <</FT /Tx /V (unseen)>> /Rect [0 0 1 1]>> endobj " +
            "7 0 obj <</Subtype /Widget /F 2 /FT /Sig /V <<>> /Rect [10 10 110 30] /AP <</N 8 0 R>>>> endobj 8 0 obj <</BBox [0 0 50 20] /Matrix [0 1 -1 0 0 0] /Length 3>> stream\n1 g\nendstream endobj ");
        var done = Write(file.Pages);
        Assert.Equal([PagesLoss.Signatures, PagesLoss.Fields, PagesLoss.UnseenFields], done.Lost);
        var made = Open(done.Bytes).Pages;
        // The look lies on its side, 20 wide and 50 high, and is stretched to its place.
        Assert.Equal("q\n|\nQ\nq 5 0 0 0.4 110 10 cm /Druk0 Do Q\nq 0.5 0 0 0.2 10 0 cm /Druk1 Do Q\n", Drawing(made));
        Assert.False(made[0].Leaf.Own.Has("Annots"));
        Assert.True(Dictionary(made[0], "Resources", "XObject", "Druk0").Has("Resources"));
    }

    [Theory]
    [InlineData("(written)", "BT (written) Tj ET", false)]
    [InlineData("(written)", "0 0 9 9 re f", true)]
    [InlineData("()", "0 0 9 9 re f", false)]
    public void A_field_whose_look_does_not_show_its_text_is_told_of(string value, string look, bool lost)
    {
        var file = Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /Annots [<</Subtype /Widget /FT /Tx /V {value} /Rect [0 0 9 9] /AP <</N 8 0 R>>>>]>> endobj 8 0 obj <</BBox [0 0 9 9] /Length {look.Length}>> stream\n{look}\nendstream endobj ");
        Assert.Equal(lost ? [PagesLoss.Fields, PagesLoss.UnseenFields] : [PagesLoss.Fields], Write(file.Pages).Lost);
    }

    [Fact]
    public void Layers_that_were_hidden_stay_hidden()
    {
        var file = Plain("/Kids [3 0 R]", "/OCProperties <</OCGs [4 0 R 5 0 R 6 0 R] /D <</BaseState /OFF /ON [5 0 R] /AS [<</Event /Print /Category [/Print] /OCGs [4 0 R 6 0 R]>>]>>>>") +
            "3 0 obj <</Type /Page /Resources <</Properties <</A 4 0 R /B 5 0 R>>>>>> endobj 4 0 obj <</Type /OCG /Name (a)>> endobj 5 0 obj <</Type /OCG /Name (b)>> endobj 6 0 obj <</Type /OCG /Name (c)>> endobj ";
        var pages = Open(Write(Open(file).Pages).Bytes).Pages;
        var properties = Dictionary(pages[0], "Resources", "Properties");
        var about = pages[0].Source.Root["OCProperties"].AsDictionary!;
        Assert.Equal([properties["A"].Target, properties["B"].Target], about["OCGs"].AsArray!.Select(layer => layer.Target));
        Assert.Equal([properties["A"].Target], about["D"].AsDictionary!["OFF"].AsArray!.Select(layer => layer.Target));
        Assert.Equal([properties["A"].Target], about["D"].AsDictionary!["AS"].AsArray![0].AsDictionary!["OCGs"].AsArray!.Select(layer => layer.Target));
    }

    [Theory]
    [InlineData("locked-rc4-40")]
    [InlineData("locked-rc4-128")]
    [InlineData("locked-rc4-128-v4")]
    [InlineData("locked-aes-128")]
    [InlineData("locked-aes-128-plain", "")]
    [InlineData("locked-aes-256-r5")]
    [InlineData("locked-aes-256-r6")]
    [InlineData("locked-aes-256-r6-long")]
    [InlineData("locked-aes-256-word", "zażółć")]
    public void Locked_files_open_with_either_password(string name, string password = "reader")
    {
        var file = PictureTests.File(name + ".pdf"); // locked by qpdf
        var expected = Write(Open(PictureTests.File("open.pdf")).Pages).Bytes;
        var opened = Open(file, password);
        Assert.Equal((true, true, false), (opened.Encrypted, opened.Restricted, opened.Repaired));
        Assert.Equal(expected, Write(opened.Pages).Bytes);
        Assert.Contains("Locked, but not from you", Drawing(opened.Pages));
        opened = Open(file, "writer");
        Assert.Equal((true, false), (opened.Encrypted, opened.Restricted));
        Assert.Equal(expected, Write(opened.Pages).Bytes);
        if (password.Length > 0) Assert.Equal(PagesRejection.NeedsPassword, Refuse(file));
        Assert.Equal(PagesRejection.NeedsPassword, Refuse(file, "guess"));
        // Without its table as well.
        var cut = file.AsSpan(0, file.AsSpan().LastIndexOf("startxref"u8)).ToArray();
        Assert.Equal(expected, Write(Open(cut, password).Pages).Bytes);
        if (!name.Contains("256")) return;
        // A password written with an accent apart is the same one.
        if (name.EndsWith("word", StringComparison.Ordinal)) Assert.Equal(expected, Write(Open(file, password.Normalize(NormalizationForm.FormD)).Pages).Bytes);
    }

    [Fact]
    public void Damaged_files_open_as_far_as_pages_can_be_found()
    {
        var good = Letter.Make().Print().Bytes;
        var expected = Write(Open(good).Pages).Bytes;
        var table = good.AsSpan().LastIndexOf("startxref"u8);
        byte[][] damaged =
        [
            [.. good, .. new byte[5000]],                                                                    // rubbish after the end
            [.. "HTTP/1.1 200 OK\r\n\r\n"u8, .. good],                                                      // and before the start
            [.. good.AsSpan(0, table)],                                                                       // no way to the table
            [.. good.AsSpan(0, table), .. "startxref\n12\n%%EOF"u8],                                         // a wrong one
            [.. good.AsSpan(0, table), .. "startxref\n99999999999999\n%%EOF"u8],
            [.. good.AsSpan(0, 15), .. "% one line more\n"u8, .. good.AsSpan(15)],                           // everything lies elsewhere
        ];
        for (var i = 0; i < damaged.Length; i++)
        {
            var opened = Open(damaged[i]);
            Assert.Equal((i, i > 1), (i, opened.Repaired));
            Assert.Equal(expected, Write(opened.Pages).Bytes);
        }
        Assert.Equal(PagesRejection.NotPdf, Refuse([]));
        Assert.Equal(PagesRejection.NotPdf, Refuse(PictureTests.File("plain.jpg")));
        Assert.Equal(PagesRejection.Damaged, Refuse(good[..200]));
    }

    [Fact]
    public void Old_tables_are_followed_with_what_was_changed_later()
    {
        // A table, a change after it, and a stream beside that one which only new programs read.
        var file = new StringBuilder("%PDF-1.5\n");
        var places = new Dictionary<string, int>();
        void Object(string name, string text)
        {
            places[name] = file.Length;
            file.Append(text).Append('\n');
        }
        string Row(string name, char kind = 'n') => $"{(kind == 'n' ? places[name] : 0):0000000000} 00000 {kind} \n";
        Object("1", "1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj");
        Object("2", "2 0 obj <</Type /Pages /Kids [3 0 R] /Count 1>> endobj");
        Object("3", "3 0 obj <</Type /Page /MediaBox [0 0 1 1]>> endobj");
        Object("first", "xref\n0 4\n" + Row("", 'f') + Row("1") + Row("2") + Row("3") + "trailer <</Root 1 0 R /Size 4>>");
        Object("3b", "3 0 obj <</Type /Page /MediaBox 4 0 R /Contents 5 0 R>> endobj");
        Object("4", "4 0 obj [0 0 70 80] endobj");
        var at = places["4"];
        Object("beside", $"6 0 obj <</Type /XRef /W [1 2 1] /Index [4 1] /Size 7 /Length 9 /Filter /ASCIIHexDecode>> stream\n01{at:X4}00>\nendstream endobj");
        Object("second", $"xref\n3 1\n{Row("3b")}4 2\n{Row("", 'f')}{Row("", 'f')}trailer <</Root 1 0 R /Size 7 /Prev {places["first"]} /XRefStm {places["beside"]}>>");
        file.Append($"startxref\n{places["second"]}\n%%EOF");
        var opened = Open(file.ToString());
        Assert.Equal((false, new PageSize(70, 80)), (opened.Repaired, Assert.Single(opened.Pages).Size));
    }

    [Fact]
    public void Tables_that_count_from_the_wrong_number_are_understood()
    {
        var file = "%PDF-1.3\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Kids [3 0 R]>> endobj\n3 0 obj <</Type /Page /MediaBox [0 0 7 8]>> endobj\n";
        var table = "xref\n1 4\n0000000000 65535 f \n" + string.Concat(Enumerable.Range(1, 3).Select(i => $"{file.IndexOf($"{i} 0 obj", StringComparison.Ordinal):0000000000} 00000 n \n"));
        var opened = Open($"{file}{table}trailer <</Root 1 0 R /Size 4>>\nstartxref\n{file.Length}\n%%EOF");
        Assert.Equal((false, new PageSize(7, 8)), (opened.Repaired, Assert.Single(opened.Pages).Size));
    }

    [Fact]
    public void Notes_on_a_page_drawn_on_another_are_drawn_too()
    {
        // The first note stays upright on the turned page, hanging on its upper left corner; for the second nobody says how it looks.
        var stamp = Open(Plain("/Kids [3 0 R]") + "3 0 obj <</Type /Page /MediaBox [0 0 100 100] /Rotate 90 /Annots [<</Subtype /Square /F 16 /Rect [10 20 40 80] /AP <</N 8 0 R>>>> <</Subtype /Underline /Rect [0 0 9 9]>> " +
            "<</Subtype /FileAttachment /Rect [0 0 9 9] /AP <</N 8 0 R>>>>]>> endobj 8 0 obj <</BBox [0 0 30 60] /Length 3>> stream\n1 g\nendstream endobj ").Pages;
        var made = Write(Open(Document("a").Print().Bytes).Pages.With(over: stamp));
        Assert.Equal([PagesLoss.UnseenNotes, PagesLoss.Attachments], made.Lost);
        var page = Open(made.Bytes).Pages[0];
        var form = page.Source.Get(Dictionary(page, "Resources", "XObject")["Druk0"].Target, PagesFiltersTests.Work());
        Assert.Contains("q 0 1 -1 0 70 80 cm /Druk0 Do Q", Encoding.Latin1.GetString(page.Source.Data(form, PagesFiltersTests.Work())!));
        Assert.Empty(Write(stamp).Lost); // on its own page everything stays
    }

    [Theory]
    [InlineData("/Kids [2 0 R 3 0 R 2 0 R]", "3 0 obj <</Type /Page>> endobj ", 1)]
    [InlineData("/Kids [4 0 R]", "4 0 obj <</Kids [5 0 R]>> endobj 5 0 obj <</Kids [4 0 R 2 0 R 3 0 R 3 0 R]>> endobj 3 0 obj <<>> endobj ", 2)]
    [InlineData("/Kids 4 0 R", "4 0 obj 4 0 R endobj 3 0 obj <</Type /Page /Contents 3 0 R /Resources 3 0 R>> endobj ", 1)]
    public void Pages_that_go_round_in_circles_are_met_once(string pages, string rest, int count)
    {
        var opened = Open(Plain(pages) + rest);
        Assert.Equal(count, opened.Pages.Count);
        Assert.Equal(count, Open(Write(opened.Pages).Bytes).Pages.Count);
    }

    [Fact]
    public void Files_made_to_ask_for_endless_work_are_given_up()
    {
        // Each node has the next one twice.
        var doubled = Plain("/Kids [10 0 R 10 0 R]") + string.Concat(Enumerable.Range(10, 60).Select(i => $"{i} 0 obj <</Kids [{i + 1} 0 R {i + 1} 0 R]>> endobj ")) + "70 0 obj <</Type /Page>> endobj ";
        Assert.Equal(PagesRejection.TooMuchWork, Refuse(Encoding.Latin1.GetBytes(doubled)));
        // A page whose drawing opens up to 100 MB a hundred times.
        var bomb = Encoding.Latin1.GetString(Druk.Pdf.Deflate.Zlib(new byte[100_000_000]));
        var page = Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /Contents [{string.Concat(Enumerable.Repeat("4 0 R ", 100))}]>> endobj 4 0 obj <</Length {bomb.Length} /Filter /FlateDecode>> stream\n{bomb}\nendstream endobj ").Pages;
        Write(page); // nobody has to look into it
        Assert.Equal(PagesRejection.TooMuchWork, Assert.IsType<PagesResult.Rejected>(page.With(over: page).ToPdf()).Reason);
    }

    private static string Packed(int number, string about, string data)
    {
        var packed = Encoding.Latin1.GetString(Druk.Pdf.Deflate.Zlib(Encoding.Latin1.GetBytes(data)));
        return $"{number} 0 obj <<{about} /Length {packed.Length} /Filter /FlateDecode>> stream\n{packed}\nendstream endobj ";
    }

    private static PagesRejection Unwritten(PdfPages pages) => Assert.IsType<PagesResult.Rejected>(pages.ToPdf()).Reason;

    /// <summary>A file with an object that is read a thousand times, each time with five million spaces or a long comment before it, and others that hide from the count.</summary>
    [Fact]
    public void Spaces_and_comments_are_work_as_well()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var room in new[] { new string(' ', 5_000_000), "%" + new string('a', 5_000_000) + "\n", $"<</A 1{new string(' ', 5_000_000)}>>", $"<</A 1 {new string('1', 5_000_000)}>>" })
        {
            var file = Plain($"/Kids [{string.Concat(Enumerable.Repeat("5 0 R ", 1000))}]") + Packed(4, "/Type /ObjStm /N 1 /First 4", $"5 0 {room}<</Type /Page>>");
            Assert.Equal(PagesRejection.TooMuchWork, Refuse(Encoding.Latin1.GetBytes(file)));
        }
        foreach (var one in new[] { "1 0 obj%endobj ", "1 0 obj <<>> stream\nendobj " }) Assert.Equal(PagesRejection.TooMuchWork, Refuse(Encoding.Latin1.GetBytes("%PDF-1.7\n" + string.Concat(Enumerable.Repeat(one, 60_000)))));
        var spaces = Plain($"/Kids [{string.Concat(Enumerable.Repeat("3 0 R ", 1000))}]") + $"3 0 obj <</Type /Page>> stream{new string(' ', 1_000_000)}\nendstream endobj ";
        Assert.Equal(PagesRejection.TooMuchWork, Refuse(Encoding.Latin1.GetBytes(spaces)));
        Assert.True(clock.Elapsed < Patience(20), clock.Elapsed.ToString());
        // As many as people write are no trouble.
        Assert.Equal(500, Open(Plain($"/Kids [{string.Concat(Enumerable.Repeat("3 0 R ", 500))}]") + $"3 0 obj %{new string('a', 2000)}\n{new string(' ', 2000)}<</Type /Page>> endobj ").Pages.Count);
    }

    /// <summary>Streams of objects, each of which says that its length stands in the next one.</summary>
    [Fact]
    public void Streams_that_need_one_another_do_not_use_up_the_stack()
    {
        const int Count = 20_000;
        var file = new StringBuilder("%PDF-1.7\n");
        var rows = new StringBuilder("0200002710"); // object 1 lies in stream 10000
        for (var i = 0; i < Count; i++)
        {
            rows.Append($"01{file.Length:X8}");
            var (number, held) = i == 0 ? ("1 0 ", "<</Type/Catalog/Pages<</Kids[<</Type/Page>>]>>>>") : ($"{100_000 + i - 1} 0 ", (i == 1 ? 52 : 14).ToString().PadLeft(3));
            file.Append($"{10_000 + i} 0 obj<</Type/ObjStm/N 1/First {number.Length}/Length {100_000 + i} 0 R>>stream\n{number}{held}\nendstream endobj\n");
        }
        for (var i = 1; i < Count; i++) rows.Append($"02{10_000 + i:X8}");
        var table = file.Length;
        file.Append($"9 0 obj<</Type/XRef/Size 900000/W[1 4 0]/Index[1 1 10000 {Count} 100000 {Count - 1}]/Root 1 0 R/Length {rows.Length}/Filter/ASCIIHexDecode>>stream\n{rows}\nendstream endobj startxref {table} %%EOF");
        Assert.Single(Open(file.ToString()).Pages);
    }

    [Fact]
    public void An_object_is_found_quickly_where_the_table_has_the_wrong_place()
    {
        const int Others = 1_000_000;
        var file = new StringBuilder("%PDF-1.7\n");
        var places = new int[6];
        void Add(int number, string text)
        {
            places[number] = file.Length;
            file.Append(text);
        }
        Add(1, "1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj ");
        Add(2, $"2 0 obj <</Type /Pages /Kids [{string.Concat(Enumerable.Repeat("5 0 R ", 20_000))}]>> endobj ");
        var others = string.Concat(Enumerable.Repeat("6 0 ", Others));
        Add(4, Packed(4, $"/Type /ObjStm /N {Others + 2} /First {others.Length + 9}", $"5 0 {others}5 16 <</Type /Pages>><</Type /Page>>"));
        places[3] = file.Length;
        string[] rows = ["0000000000", $"01{places[1]:X8}", $"01{places[2]:X8}", $"01{places[3]:X8}", $"01{places[4]:X8}", "0200000004"];
        file.Append($"3 0 obj <</Type /XRef /Size 6 /W [1 4 1] /Root 1 0 R /Length 72 /Filter /ASCIIHexDecode>> stream\n{string.Concat(rows.Select(row => row + "07"))}\nendstream endobj startxref {places[3]} %%EOF");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var opened = Open(file.ToString());
        Assert.Equal((20_000, false), (opened.Pages.Count, opened.Repaired)); // of two with one number the last counts, and only that is a page
        Assert.True(clock.Elapsed < Patience(5), clock.Elapsed.ToString());
    }

    [Fact]
    public void What_a_file_repeats_does_not_make_it_larger_without_end()
    {
        // Streams that lie in one another: each is as long as all that are in it.
        var inside = new string('x', 300_000);
        for (var i = 399; i >= 0; i--) inside = $"{100 + i} 0 obj <</Length {inside.Length}>> stream\n{inside}";
        inside += "\nendstream endobj ";
        // Without a table the outermost would hide the others, so the file has one.
        var file = $"%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj 2 0 obj <</Kids [3 0 R]>> endobj 3 0 obj <</Type /Page /Resources <</XObject <<{string.Concat(Enumerable.Range(100, 400).Select(i => $"/X{i} {i} 0 R "))}>>>>>> endobj {inside}";
        var table = string.Concat(new[] { 1, 2, 3 }.Concat(Enumerable.Range(100, 400)).Select(i => $"{i} 1\n{file.IndexOf($"{i} 0 obj", StringComparison.Ordinal):D10} 00000 n \n"));
        Assert.Equal(PagesRejection.TooMuchWork, Unwritten(Open($"{file}xref\n{table}trailer <</Root 1 0 R>> startxref {file.Length} %%EOF").Pages));

        // A page that the file names two thousand times counts once, and a page that a program takes two thousand times counts as often.
        var notes = $"4 0 obj [{string.Concat(Enumerable.Repeat("5 0 R ", 100))}] endobj 5 0 obj <</Subtype /Square /Contents ({new string('x', 200)})>> endobj 3 0 obj <</Type /Page /Annots 4 0 R>> endobj ";
        var (often, once) = (Open(Plain($"/Kids [{string.Concat(Enumerable.Repeat("3 0 R ", 2000))}]") + notes).Pages, Open(Plain("/Kids [3 0 R]") + notes).Pages);
        Assert.Equal((1, 2, 2000), (Work.Pages(often), Work.Pages([.. often, .. often]), Work.Pages(Enumerable.Repeat(once[0], 2000))));
        Assert.Equal(PagesRejection.TooMuchWork, Unwritten(often));
        Assert.Equal(2000, Write([.. Enumerable.Repeat(once[0], 2000)]).Pages);

        // A page with itself on it, and that on itself again.
        var one = once[0];
        for (var i = 0; i < 30; i++) one = one.With(over: one);
        Assert.Equal(PagesRejection.TooMuchWork, Unwritten(one));

        // Two hundred thousand rules for ten thousand layers.
        var layers = Plain("/Kids [3 0 R]", "/OCProperties <</D <</AS 4 0 R>>>>") + $"4 0 obj [{string.Concat(Enumerable.Repeat("5 0 R ", 200_000))}] endobj 5 0 obj <</Event /View /Category []>> endobj " +
            $"3 0 obj <</Type /Page /Resources <</Properties <<{string.Concat(Enumerable.Range(100, 10_000).Select(i => $"/P{i} {i} 0 R "))}>>>>>> endobj {string.Concat(Enumerable.Range(100, 10_000).Select(i => $"{i} 0 obj <</Type /OCG>> endobj "))}";
        Assert.Equal(PagesRejection.TooMuchWork, Unwritten(Open(layers).Pages));
    }

    /// <summary>The key of an old way of locking is too short for AES, which a file can name all the same.</summary>
    [Theory]
    [InlineData("AESV2")]
    [InlineData("AESV3")]
    public void A_file_locked_in_two_ways_at_once_is_damaged(string method)
    {
        var (owner, allowed) = (new byte[32], BitConverter.GetBytes(-4));
        byte[] padding = [0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08, 0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A];
        var key = MD5.HashData((byte[])[.. padding, .. owner, .. allowed])[..5];
        var state = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = j + state[i] + key[i % 5] & 255;
            (state[i], state[j]) = (state[j], state[i]);
        }
        for (int n = 0, i = 0, j = 0; n < 32; n++)
        {
            i = i + 1 & 255;
            j = j + state[i] & 255;
            (state[i], state[j]) = (state[j], state[i]);
            padding[n] ^= state[state[i] + state[j] & 255];
        }
        var file = Plain($"/Kids [3 0 R] /X <{new string('0', 128)}>").Replace("trailer <<", $"trailer <</Encrypt <</Filter /Standard /V 5 /R 2 /P -4 /O <{Convert.ToHexString(owner)}> /U <{Convert.ToHexString(padding)}> /CF <</S <</CFM /{method}>>>> /StmF /S /StrF /S>> ", StringComparison.Ordinal) + "3 0 obj <</Type /Page>> endobj ";
        Assert.Equal(PagesRejection.Damaged, Refuse(Encoding.Latin1.GetBytes(file)));
    }

    /// <summary>Of a film or a model the picture stays, and nothing that could start something, wherever it hides.</summary>
    [Fact]
    public void Of_things_that_move_only_the_picture_stays()
    {
        const string Rest = "5 0 obj <</Type /3D /OnInstantiate 6 0 R /Length 1>> stream\nx\nendstream endobj 6 0 obj <</Length 6>> stream\nsecret\nendstream endobj 8 0 obj <</BBox [0 0 9 9] /Length 3>> stream\n1 g\nendstream endobj ";
        foreach (var kind in new[] { "3D", "RichMedia", "Screen", "Movie", "Sound", "SomethingNew" })
            foreach (var look in new[] { "", "/AP <</N 8 0 R>>" })
            {
                var pages = Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /Contents 9 0 R /Annots [4 0 R <</Subtype /Underline /Rect [0 0 9 9] /ExData <</3DA 4 0 R /3DD 5 0 R>>>>]>> endobj 4 0 obj <</Type /Annot /Subtype /{kind} /Rect [0 0 9 9] /3DD 5 0 R /RichMediaContent 5 0 R {look}>> endobj {Rest}").Pages;
                var done = Write(pages);
                Assert.Equal([PagesLoss.Actions], done.Lost);
                var text = string.Concat(Everything(done.Bytes));
                Assert.DoesNotContain("OnInstantiate", text, StringComparison.Ordinal);
                Assert.DoesNotContain($"/Subtype /{kind}", text, StringComparison.Ordinal);
                Assert.DoesNotContain("secret", Encoding.Latin1.GetString(done.Bytes), StringComparison.Ordinal);
                Assert.Contains("/Subtype /Underline", text, StringComparison.Ordinal);
                Assert.Equal(look.Length > 0, Drawing(Open(done.Bytes).Pages).Contains("/Druk0 Do", StringComparison.Ordinal));
                Assert.Contains(PagesLoss.Actions, Write(Open(Document("a").Print().Bytes).Pages.With(over: pages)).Lost);
            }
    }

    [Fact]
    public void What_else_stays_behind_is_told_of()
    {
        const string Script = "<</S /JavaScript /JS (secret)>>";
        static PagesResult.Done Made(string page, string root = "", string rest = "") => Write(Open(Plain("/Kids [3 0 R]", root) + $"3 0 obj <</Type /Page {page}>> endobj {rest}").Pages);
        Assert.Empty(Made("").Lost);
        Assert.Equal([PagesLoss.Actions], Made($"/AA <</O {Script}>>").Lost);
        Assert.Equal([PagesLoss.Actions], Made($"/Annots [<</Subtype /Link /A <</S /URI /URI (u) /Next {Script}>>>>]").Lost);
        Assert.Equal([PagesLoss.Actions], Made($"/Annots [<</Subtype /Link /Dest [3 0 R /Fit] /AA <</E {Script}>>>>]").Lost);
        Assert.Equal([PagesLoss.Attachments], Made("", "/AF [<<>>]").Lost);
        Assert.Equal([PagesLoss.Attachments], Made("/AF [<<>>]").Lost);
        Assert.Equal([PagesLoss.PageNumbers], Made("", "/PageLabels <</Nums [0 <</S /r>>]>>").Lost);
        Assert.Equal([PagesLoss.PageNumbers], Made("", "/PageLabels <</Nums [0 <</S /D /St 5>>]>>").Lost);
        Assert.Empty(Made("", "/PageLabels <</Nums [0 <</S /D>>]>>").Lost); // they are counted so without it

        // Bookmarks that lead out of the file stay, as links do.
        var marks = Made("", "/Outlines 5 0 R", $"5 0 obj <</First 6 0 R>> endobj 6 0 obj <</Title (a) /A <</S /URI /URI (https://example.com/)>> /Next 7 0 R>> endobj 7 0 obj <</Title (b) /A <</S /GoToR /F (b.pdf) /D [0 /Fit]>> /Next 8 0 R>> endobj 8 0 obj <</Title (c) /A {Script}>> endobj ");
        Assert.Equal([PagesLoss.Actions], marks.Lost);
        var text = string.Concat(Everything(marks.Bytes));
        Assert.Matches(@"/A <</S /URI /URI \(https://example\.com/\)>> /Next \d+ 0 R /Title \(a\)", text);
        Assert.Matches(@"/A <</S /GoToR/F \(b\.pdf\)/D \[0 /Fit \]>> /Prev \d+ 0 R /Title \(b\)", text);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);

        // What was to happen after one that leads to a page, and links of pages that lie on others.
        Assert.Equal([PagesLoss.Actions], Made("", "/Outlines 5 0 R", $"5 0 obj <</First 6 0 R>> endobj 6 0 obj <</Title (a) /A <</S /GoTo /D [3 0 R /Fit] /Next {Script}>>>> endobj ").Lost);
        var link = Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /Annots [<</Subtype /Link /Rect [0 0 9 9] /A <</S /URI /URI (https://example.com)>> /AA <</E {Script}>>>>]>> endobj ").Pages;
        Assert.Equal([PagesLoss.Actions], Write(Open(Document("a").Print().Bytes).Pages.With(over: link)).Lost);
        link = Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /Annots [<</Subtype /Link /Rect [0 0 9 9] /AA <</E {Script}>>>>]>> endobj ").Pages;
        Assert.Equal([PagesLoss.Actions], Write(Open(Document("a").Print().Bytes).Pages.With(over: link)).Lost); // also when it leads nowhere

        // So deep that nobody can have meant it.
        static string Deep(int levels) => "5 0 obj <</First 100 0 R>> endobj " + string.Concat(Enumerable.Range(100, levels).Select(i => $"{i} 0 obj <</Title (a) /Dest [3 0 R /Fit] {(i + 1 < 100 + levels ? $"/First {i + 1} 0 R" : "")}>> endobj "));
        Assert.Empty(Made("", "/Outlines 5 0 R", Deep(61)).Lost);
        Assert.Equal([PagesLoss.Bookmarks], Made("", "/Outlines 5 0 R", Deep(62)).Lost);
    }

    [Fact]
    public void Addresses_seen_from_another_one_become_whole()
    {
        const string Root = "/Outlines 5 0 R /URI <</Base (https://example.org/reports/index.html)>>";
        static string Made(string root, string address) => string.Concat(Everything(Write(Open(Plain("/Kids [3 0 R]", root) + $"3 0 obj <</Type /Page /Annots [<</Subtype /Link /A <</S /URI /URI ({address})>>>>]>> endobj 5 0 obj <</First 6 0 R>> endobj 6 0 obj <</Title (a) /A <</S /URI /URI (january.pdf)>>>> endobj ").Pages).Bytes));
        var text = Made(Root, "../2026/january.pdf?a=1#b");
        Assert.Contains("(https://example.org/2026/january.pdf?a=1#b)", text, StringComparison.Ordinal);
        Assert.Contains("(https://example.org/reports/january.pdf)", text, StringComparison.Ordinal);
        Assert.Contains("(mailto:me@example.com)", Made(Root, "mailto:me@example.com"), StringComparison.Ordinal);
        Assert.Contains("(other.pdf)", Made("", "other.pdf"), StringComparison.Ordinal);
    }

    /// <summary>A link may tell the other side where on it somebody clicked (ISO 32000-1, table 206).</summary>
    [Fact]
    public void A_map_is_still_one()
    {
        var map = Open(Plain("/Kids [3 0 R]", "/URI <</Base (https://example.org/maps/)>>") + "3 0 obj <</Type /Page /Annots [<</Subtype /Link /Rect [0 0 9 9] /A <</S /URI /URI (floor) /IsMap true>>>>]>> endobj ").Pages;
        const string Link = "/URI (https://example.org/maps/floor)";
        var alone = Write(map);
        Assert.Empty(alone.Lost);
        Assert.Contains(Link + " /IsMap true>>", string.Concat(Everything(alone.Bytes)), StringComparison.Ordinal);
        var page = Open(Document("a").Print().Bytes).Pages;
        var same = Write(page.With(over: map));
        Assert.Empty(same.Lost);
        Assert.Contains(Link + " /IsMap true>>", string.Concat(Everything(same.Bytes)), StringComparison.Ordinal);
        // What nobody sees in the one file is not seen in the other either.
        foreach (var (flags, its) in new[] { ("", 4), ("/F 2", 2), ("/F 32", 32), ("/F 99999", 1023), ("/F (x)", 4) })
            Assert.Contains($"/Subtype /Link /F {its} ", string.Concat(Everything(Write(page.With(over: Open(Plain("/Kids [3 0 R]") + $"3 0 obj <</Type /Page /Annots [<</Subtype /Link {flags} /Rect [0 0 9 9] /A <</S /URI /URI (u)>>>>]>> endobj ").Pages)).Bytes)), StringComparison.Ordinal);
        // Turned or in another size, every place on it would be told wrongly.
        var turned = Write([page[0].With(over: map[0].Turned(90))]);
        Assert.Equal([PagesLoss.Actions], turned.Lost);
        Assert.Contains(Link + ">>", string.Concat(Everything(turned.Bytes)), StringComparison.Ordinal);
    }

    /// <summary>The examples of RFC 3986, 5.4.</summary>
    [Theory]
    [InlineData("g:h", "g:h")]
    [InlineData("g", "http://a/b/c/g")]
    [InlineData("./g", "http://a/b/c/g")]
    [InlineData("g/", "http://a/b/c/g/")]
    [InlineData("/g", "http://a/g")]
    [InlineData("//g", "http://g")]
    [InlineData("?y", "http://a/b/c/d;p?y")]
    [InlineData("g?y", "http://a/b/c/g?y")]
    [InlineData("#s", "http://a/b/c/d;p?q#s")]
    [InlineData("g?y#s", "http://a/b/c/g?y#s")]
    [InlineData(";x", "http://a/b/c/;x")]
    [InlineData("", "http://a/b/c/d;p?q")]
    [InlineData(".", "http://a/b/c/")]
    [InlineData("./", "http://a/b/c/")]
    [InlineData("..", "http://a/b/")]
    [InlineData("../g", "http://a/b/g")]
    [InlineData("../..", "http://a/")]
    [InlineData("../../g", "http://a/g")]
    [InlineData("../../../g", "http://a/g")]
    [InlineData("/./g", "http://a/g")]
    [InlineData("/../g", "http://a/g")]
    [InlineData("g.", "http://a/b/c/g.")]
    [InlineData("..g", "http://a/b/c/..g")]
    [InlineData("./../g", "http://a/b/g")]
    [InlineData("./g/.", "http://a/b/c/g/")]
    [InlineData("g/./h", "http://a/b/c/g/h")]
    [InlineData("g;x=1/../y", "http://a/b/c/y")]
    [InlineData("g?y/../x", "http://a/b/c/g?y/../x")]
    public void An_address_is_made_whole_as_the_standard_says(string address, string whole)
    {
        Assert.Equal(whole, WebAddress.Whole("http://a/b/c/d;p?q", address));
    }

    [Theory]
    [InlineData("custom:a/b", "../c", "custom:/c")]
    [InlineData("custom:a/b", "c", "custom:a/c")]
    [InlineData("custom:a/b", "..", "custom:/")]
    [InlineData("custom:a", "../c", "custom:c")]
    [InlineData("http://a/b", "https://a/b/../c", "https://a/b/../c")] // whole already, and every program goes to the same place
    public void An_address_may_have_no_server(string at, string address, string whole) => Assert.Equal(whole, WebAddress.Whole(at, address));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_thousand_pages_may_share_one_long_list(bool isApart)
    {
        const int Count = 1000;
        var list = $"<<{string.Concat(Enumerable.Range(0, Count).Select(i => $"\n% The drawing for sheet number {i:D4} in the printed collection of diagrams.\n/Sheet{i:D4} 4 0 R"))}>>";
        var file = Open($"%PDF-1.7\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj 2 0 obj <</Type /Pages /Count {Count} /Kids [{string.Join(' ', Enumerable.Range(10, Count).Select(i => $"{i} 0 R"))}]>> endobj "
            + $"3 0 obj <</XObject {(isApart ? "5 0 R" : list)}>> endobj 5 0 obj {list} endobj 4 0 obj <</Type /XObject /Subtype /Form /BBox [0 0 9 9] /Length 3>> stream\n1 g\nendstream endobj "
            + string.Concat(Enumerable.Range(0, Count).Select(i => $"{10 + i} 0 obj <</Type /Page /Parent 2 0 R /Resources 3 0 R /Contents {10 + Count + i} 0 R>> endobj {10 + Count + i} 0 obj <</Length 12>> stream\n/Sheet{i:D4} Do\nendstream endobj "))).Pages;
        Assert.Equal(Count, Write(file).Pages);
        Assert.Equal(Count / 2, Write(file[..(Count / 2)]).Pages);
        Assert.Equal(Count - 1, Write(file[..^1]).Pages);
        Assert.Equal(Count, Write(file.With(over: file[..1])).Pages);
    }

    /// <summary>A filter that says the data are in plain words has no place in a file without a password.</summary>
    [Fact]
    public void A_page_in_plain_words_is_drawn_on_another()
    {
        var stamp = Open(Plain("/Kids [3 0 R]") + "3 0 obj <</Type /Page /Contents 8 0 R>> endobj 8 0 obj <</Length 14 /Filter [/Crypt /ASCIIHexDecode] /DecodeParms [<</Name /Identity>> null]>> stream\n302030203120726\n7>\nendstream endobj ").Pages;
        var page = Open(Write(Open(Document("a").Print().Bytes).Pages.With(over: stamp)).Bytes).Pages[0];
        var form = page.Source.Get(Dictionary(page, "Resources", "XObject")["Druk0"].Target, PagesFiltersTests.Work());
        Assert.False(form.Stream!.Has("DecodeParms") || form.Stream["Filter"].AsArray is not null);
        Assert.StartsWith("0 0 1 r", Encoding.Latin1.GetString(page.Source.Data(form, PagesFiltersTests.Work())!), StringComparison.Ordinal);
    }

    [Fact]
    public void Work_can_be_called_off()
    {
        var file = Druk.Samples.Invoice.Make().Print().Bytes;
        var stopped = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => PdfPages.Open(file, ct: stopped));
        Assert.Throws<OperationCanceledException>(() => Open(file).Pages.ToPdf(ct: stopped));
    }

    [Fact]
    public void Broken_files_never_cause_an_exception()
    {
        var hand = Plain("/Kids [3 0 R 4 0 R] /Count 2 /MediaBox [0 0 100 100]", "/Names <</Dests <</Names [(a) [3 0 R /Fit]]>>>> /Outlines <</First 5 0 R>> /AcroForm <</DR <<>>>> /OCProperties <</D <</OFF [6 0 R]>>>>", "q Q Q BT (x) Tj") +
            "3 0 obj <</Type /Page /Contents [9 0 R 9 0 R] /Annots [<</Subtype /Link /Dest (a)>> 7 0 R] /Resources <</Properties <</A 6 0 R>>>>>> endobj 4 0 obj <</Type /Page /Rotate 90 /Contents 9 0 R>> endobj " +
            "5 0 obj <</Title (t) /Dest (a) /Next 5 0 R /First 5 0 R>> endobj 6 0 obj <</Type /OCG>> endobj 7 0 obj <</Subtype /Widget /Rect [0 0 9 9] /AP <</N 8 0 R>>>> endobj 8 0 obj <</BBox [0 0 5 5] /Length 1>> stream\nq\nendstream endobj ";
        byte[][] files = [Letter.Make().Print().Bytes, Handbook.Make().Print(new() { Standard = PdfStandard.PdfA2a }).Bytes, Encoding.Latin1.GetBytes(hand), .. new[] { "locked-rc4-40", "locked-aes-128", "locked-aes-256-r6" }.Select(name => PictureTests.File(name + ".pdf"))];
        var stamp = Open(Document("Copy").Print().Bytes).Pages;
        var random = new Random(11);
        var (open, refused) = (0, 0);
        for (var i = 0; i < 6000; i++)
        {
            var broken = files[i % files.Length].ToArray();
            for (var j = random.Next(1, 12); j > 0; j--)
            {
                var at = random.Next(broken.Length);
                switch (random.Next(17) / 4)
                {
                    case 4: broken = broken[..Math.Max(at, 20)]; break; // seldom, for little is left
                    case 0: broken.AsSpan(at, Math.Min(random.Next(40), broken.Length - at)).Fill((byte)"0 <[(/"[random.Next(6)]); break;
                    case 1: broken.AsSpan(random.Next(broken.Length / 2), 30).CopyTo(broken.AsSpan(Math.Min(at, broken.Length - 30))); break;
                    case 2:
                        // Numbers are what leads elsewhere.
                        var digit = broken.AsSpan(at).IndexOfAnyInRange((byte)'0', (byte)'9');
                        if (digit >= 0) broken[at + digit] = (byte)('0' + random.Next(10));
                        break;
                    default: broken[at] = (byte)random.Next(256); break;
                }
                if (broken.Length < 100) break;
            }
            if (PdfPages.Open(broken, new() { Password = "reader" }) is not OpenResult.Opened { Pages: var pages })
            {
                refused++;
                continue;
            }
            open++;
            foreach (var some in new[] { pages, pages.With(over: stamp), stamp.With(under: pages) }) if (some.ToPdf() is PagesResult.Done done) Assert.Equal(some.Count, Open(done.Bytes).Pages.Count);
        }
        Assert.True(open > 2000 && refused > 100, $"{open} open, {refused} refused");
    }

    [Fact]
    public void The_same_pages_are_the_same_file_for_everybody_at_once()
    {
        var files = new byte[16][];
        Parallel.For(0, files.Length, i => files[i] = Stamped());
        Assert.All(files, file => Assert.Equal(files[0], file));
    }

    /// <summary>Two samples on each other, for the sums of files.</summary>
    internal static byte[] Stamped()
    {
        var (invoice, letter) = (Open(Druk.Samples.Invoice.Make().Print().Bytes).Pages, Open(Letter.Make().Print().Bytes).Pages);
        return Write([.. invoice.With(over: letter), .. letter[1..].Turned(180).With(under: invoice)]).Bytes;
    }
}
