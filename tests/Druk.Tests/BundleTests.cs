using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Druk.Fonts;
using Druk.Pages;
using Druk.Samples;
using static Druk.Tests.PagesTests;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Several files as one, with contents, stamps and bookmarks, and divided when it may be only so large.</summary>
public class BundleTests
{
    private static Bundle Of(params IReadOnlyList<Enclosure> enclosures) => new() { Font = Liberation.Sans, Enclosures = enclosures };

    private static BundleResult.Done Make(Bundle bundle) => bundle.ToPdf() as BundleResult.Done ?? throw new Xunit.Sdk.XunitException($"Refused: {bundle.ToPdf()}");

    private static BundleResult.Rejected Refuse(Bundle bundle) => Assert.IsType<BundleResult.Rejected>(bundle.ToPdf());

    /// <summary>A file of this many pages that say which they are, each with a bookmark.</summary>
    private static byte[] Numbered(string name, int pages) => Document([.. Enumerable.Range(1, pages).SelectMany(i => (Block[])[.. i == 1 ? Array.Empty<Block>() : [new PageBreak()], new Heading(1, $"{name}{i}")])]).Print().Bytes;

    /// <summary>Pages of 200 x 200 points, each with noise of this many bytes that is its own.</summary>
    private static byte[] Heavy(int pages, int bytes)
    {
        var file = new StringBuilder($"%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Type /Pages /MediaBox [0 0 200 200] /Count {pages} /Kids [{string.Concat(Enumerable.Range(0, pages).Select(i => $"{10 + 2 * i} 0 R "))}]>> endobj\n");
        var random = new Random(5);
        for (var i = 0; i < pages; i++)
        {
            var noise = new byte[bytes - 1];
            random.NextBytes(noise);
            for (var j = 0; j < noise.Length; j++) if (noise[j] is (byte)'\r' or (byte)'\n' or (byte)'|') noise[j] = 1;
            file.Append(CultureInfo.InvariantCulture, $"{10 + 2 * i} 0 obj <</Type /Page /Parent 2 0 R /Contents {11 + 2 * i} 0 R>> endobj\n{11 + 2 * i} 0 obj <</Length {bytes}>> stream\n%{Encoding.Latin1.GetString(noise)}\nendstream endobj\n");
        }
        return Encoding.Latin1.GetBytes(file.Append("trailer <</Root 1 0 R>>").ToString());
    }

    private static Value At(PdfPages pages, Value value) => pages[0].Source.Resolve(value, PagesFiltersTests.Work());

    /// <summary>The pages that the links on a page lead to, from 0.</summary>
    private static int[] Leads(PdfPages pages, int page) => [.. (At(pages, pages[page].Leaf.Own["Annots"]).AsArray ?? []).Select(note => At(pages, note).AsDictionary!["Dest"].AsArray is { } way ? pages[0].Source.PageOf[way[0].Target] : -1)];

    /// <summary>The bookmarks with the pages they lead to, from 0.</summary>
    private static string Marks(PdfPages pages)
    {
        return string.Join(' ', Below(pages[0].Source.Root["Outlines"]));

        IEnumerable<string> Below(Value parent)
        {
            for (var next = At(pages, parent).AsDictionary?["First"] ?? default; At(pages, next).AsDictionary is { } mark; next = mark["Next"])
            {
                var kids = string.Join(' ', Below(next));
                yield return $"{Encoding.Latin1.GetString(mark["Title"].AsText!)}@{pages[0].Source.PageOf[mark["Dest"].AsArray![0].Target]}{(kids.Length > 0 ? $"({kids})" : "")}";
            }
        }
    }

    private static string Labels(byte[] file) => Regex.Match(new PrintedFile(file).Root, @"/PageLabels <</Nums \[(.*?)\]>>").Groups[1].Value;

    [Fact]
    public void The_simplest_bundle_needs_files_and_a_font()
    {
        var made = Make(Of(new("One", Numbered("a", 2)), new("Two", Open(Numbered("b", 5)).Pages[1..4]), new("Three", Numbered("c", 1)) { Bookmark = "Last" }));
        var part = Assert.Single(made.Parts);
        Assert.Equal((7, 2, 7, false), (part.Pages, part.FirstPage, part.LastPage, part.TooLarge));
        Assert.Equal([(1, "One", 2, 3), (2, "Two", 4, 6), (3, "Three", 7, 7)], made.Entries.Select(entry => (entry.Number, entry.Name, entry.FirstPage, entry.LastPage)));
        Assert.Equal([PagesLoss.Bookmarks], Assert.Single(made.Lost).Value); // of the pages that were not taken from the second
        var pages = Open(part.Bytes).Pages;
        Assert.Equal(7, pages.Count);
        Assert.Equal([1, 1, 3, 3, 6, 6], Leads(pages, 0)); // the name and the numbers of each
        Assert.Equal("Contents@0 1. One@1(a1@1 a2@2) 2. Two@3(b2@3 b3@4 b4@5) Last@6(c1@6)", Marks(pages));
        Assert.Equal("0 <</S /D>> 1 <</S /D /St 2>>", Labels(part.Bytes));
    }

    [Fact]
    public void Numbers_are_true_when_the_contents_take_several_pages()
    {
        // With the numbers of three digits some names need a second line, and with it the contents another page.
        for (var count = 90; count < 100; count++)
        {
            var file = Numbered("a", 1);
            var made = Make(Of([.. Enumerable.Range(1, count).Select(i => new Enclosure($"Letter {i} of the parish council about the signs at the crossroads, the bridge and the old mill, with its envelope", file))]));
            var pages = Open(made.Parts[0].Bytes).Pages;
            var contents = pages.Count - count;
            Assert.True(contents > 2);
            Assert.Equal($"0 <</S /D>> {contents} <</S /D /St {contents + 1}>>", Labels(made.Parts[0].Bytes));
            Assert.Equal(Enumerable.Range(contents + 1, count), made.Entries.Select(entry => entry.FirstPage));
            Assert.Equal(Enumerable.Range(contents, count), Enumerable.Range(0, contents).SelectMany(i => Leads(pages, i)).Distinct());
        }
    }

    [Fact]
    public void Every_page_is_called_with_its_numbers()
    {
        var calls = new List<BundlePage>();
        var bundle = Of(new("One", Numbered("a", 2)), new("Two", Open(Numbered("b", 1)).Pages.Turned(90))) with
        {
            Stamp = page =>
            {
                calls.Add(page);
                return page.Enclosure == 1 ? null : new Paragraph("x");
            },
        };
        var pages = Open(Make(bundle).Parts[0].Bytes).Pages;
        Assert.Equal([(1, "One", 1, 2, 2, 4), (1, "One", 2, 2, 3, 4), (2, "Two", 1, 1, 4, 4)], calls.TakeLast(3).Select(page => (page.Enclosure, page.Name, page.Number, page.Count, page.NumberInBundle, page.CountInBundle)));
        Assert.True(calls[^1].Size.Width > calls[^1].Size.Height);
        Assert.Equal([false, false, true], Enumerable.Range(1, 3).Select(i => Dictionary(pages[i], "Resources").Has("XObject")));
    }

    [Theory]
    [InlineData(595, 842, 1)]
    [InlineData(2480, 3508, 2480 / 650.0)] // a scan with a point for every pixel
    [InlineData(100, 400, 0.5)]
    [InlineData(100, 7000, 0.5)]
    public void Stamps_fit_the_size_of_the_page_and_the_way_it_is_turned(double width, double height, double scale)
    {
        foreach (var turn in new[] { 0, 90, 180, 270 })
        {
            var made = Open(Make(Of(new Enclosure("a", JudgePages.Blank(new(width, height)).Turned(turn)))).Parts[0].Bytes).Pages[1];
            var numbers = Regex.Match(Drawing(made), @"q (\S+) (\S+) (\S+) (\S+) (\S+) (\S+) cm /Druk0 Do Q\n$").Groups.Values.Skip(1).Select(group => double.Parse(group.Value, CultureInfo.InvariantCulture)).ToArray();
            var stamp = made.Source.Get(Dictionary(made, "Resources", "XObject")["Druk0"].Target, PagesFiltersTests.Work()).Value.AsDictionary!;
            var seen = new Matrix(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4], numbers[5]).Then(Matrix.Seen(made.Leaf.Crop, turn, 1));
            Assert.Equal((scale, 0, 0, scale), (Math.Round(seen.A, 5) is var a && Math.Abs(a - scale) < 1e-4 ? scale : a, Math.Round(seen.B, 5), Math.Round(seen.C, 5), Math.Abs(seen.D - scale) < 1e-4 ? scale : seen.D));
            var area = seen.Around(made.Source.Rectangle(stamp["BBox"], PagesFiltersTests.Work())!.Value);
            Assert.True(Math.Abs(area.Left) + Math.Abs(area.Bottom) + Math.Abs(area.Right - made.Size.Width) + Math.Abs(area.Top - made.Size.Height) < 0.1, $"{area} on {made.Size}");
        }
    }

    [Fact]
    public void Links_of_a_file_that_look_like_ours_stay_as_they_are()
    {
        var file = Document(new Paragraph(new Link("https://enclosure.invalid/2", "a trap"))).Print().Bytes;
        var pages = Open(Make(Of(new("a", file), new("b", file))).Parts[0].Bytes).Pages;
        Assert.Equal([-1], Leads(pages, 1));
    }

    [Fact]
    public void Parts_are_no_larger_than_they_may_be_and_nothing_is_missing()
    {
        // Enclosures of 1 to 9 pages, and one of 40 that needs several parts for itself.
        int[] counts = [3, 1, 9, 2, 40, 5, 1, 1, 7, 4];
        var bundle = Of([.. counts.Select((count, i) => new Enclosure($"File {i + 1}", Heavy(count, 10_000)))]) with { Title = "All of it" };
        foreach (var limit in new[] { 60_000, 110_000, 200_000, 10_000_000 })
        {
            var made = Make(bundle with { MaxBytes = limit });
            Assert.All(made.Parts, part => Assert.True(part.Bytes.Length <= limit && !part.TooLarge, $"{part.Bytes.Length} of {limit}"));
            Assert.Equal(limit == 10_000_000, made.Parts.Count == 1);
            Assert.True(made.Parts.Count <= counts.Sum() * 10_300 / (limit - 45_000) + 6, $"{made.Parts.Count} parts for {limit}");
            Assert.Equal((2, 74), (made.Parts[0].FirstPage, made.Parts[^1].LastPage));
            foreach (var (one, next) in made.Parts.Zip(made.Parts.Skip(1))) Assert.Equal(one.LastPage + 1, next.FirstPage);
            foreach (var (i, part) in made.Parts.Index())
            {
                var pages = Open(part.Bytes).Pages;
                Assert.Equal((part.Pages, part.LastPage - part.FirstPage + 2), (pages.Count, pages.Count));
                Assert.Equal($"0 <</S /D>> 1 <</S /D /St {part.FirstPage}>>", Labels(part.Bytes));
                // The list is whole in every part; its links lead to what is there.
                var here = made.Entries.Where(entry => entry.FirstPart <= i + 1 && entry.LastPart >= i + 1).ToArray();
                Assert.Equal(here.SelectMany(entry => Enumerable.Repeat(Math.Max(entry.FirstPage - part.FirstPage, 0) + 1, 2)), Leads(pages, 0));
                Assert.Equal(here.Select(entry => $"{entry.Number}. File {entry.Number}"), Regex.Matches(Marks(pages), @"\d+\. File \d+").Select(match => match.Value));
                // A part begins with an enclosure, or with the rest of one that no part has room for.
                var first = made.Entries.Last(entry => entry.FirstPage <= part.FirstPage);
                Assert.True(first.FirstPage == part.FirstPage || (first.LastPage - first.FirstPage + 1) * 10_000 > limit - 45_000, $"Part {i + 1} of {limit} begins with {part.FirstPage}.");
            }
            // The noise tells every page from all others.
            var all = made.Parts.SelectMany(part => Open(part.Bytes).Pages.Skip(1)).Select(page => Drawing(page).Split('|')[1]).ToArray();
            Assert.Equal(bundle.Enclosures.SelectMany(enclosure => enclosure.File.Length > 0 ? Open(enclosure.File.ToArray()).Pages : []).Select(page => Drawing(page)), all);
        }
    }

    [Fact]
    public void A_page_that_is_too_large_alone_is_told_of()
    {
        var bundle = Of(new("small", Heavy(2, 1000)), new("scans", PdfPages.Join(Open(Heavy(1, 5000)).Pages, Open(Heavy(1, 200_000)).Pages, Open(Heavy(1, 5000)).Pages)), new("end", Heavy(1, 1000))) with { MaxBytes = 60_000 };
        var made = Make(bundle);
        Assert.Equal([(2, 3, false), (4, 4, false), (5, 5, true), (6, 7, false)], made.Parts.Select(part => (part.FirstPage, part.LastPage, part.TooLarge)));
        Assert.Equal([(1, 1), (2, 4), (4, 4)], made.Entries.Select(entry => (entry.FirstPart, entry.LastPart)));
        Assert.Equal([made.Parts[2]], made.Parts.Where(part => part.Bytes.Length > 60_000));
        Assert.Equal(BundleRejection.LimitTooSmall, Refuse(bundle with { MaxBytes = 2000 }).Reason);
        Assert.Equal(BundleRejection.LimitTooSmall, Refuse(bundle with { MaxBytes = 0 }).Reason);
        Assert.Equal(BundleRejection.LimitTooSmall, Refuse(bundle with { MaxBytes = long.MinValue }).Reason);
        Assert.Single(Make(bundle with { MaxBytes = long.MaxValue }).Parts);
    }

    [Fact]
    public void Resources_that_all_pages_share_do_not_make_them_heavy()
    {
        // Every page names all pictures of the file and draws one of them.
        var pictures = Enumerable.Range(0, 20).Select(i =>
        {
            var noise = new byte[40_000];
            new Random(i).NextBytes(noise);
            return Picture.FromPixels(100, 100, noise);
        }).ToArray();
        var file = Document([.. pictures.SelectMany(picture => (Block[])[new Image(picture) { Width = 100 }, new PageBreak()]), "end"]).Print().Bytes;
        var made = Make(Of(new Enclosure("scans", file)) with { MaxBytes = file.Length / 4 });
        Assert.InRange(made.Parts.Count, 5, 6);
        Assert.DoesNotContain(made.Parts, part => part.TooLarge);
    }

    [Fact]
    public void Files_that_do_not_open_are_all_named()
    {
        var bundle = Of(new("good", Numbered("a", 1)), new("text", "hello"u8.ToArray()), new("locked", PictureTests.File("locked-aes-256-r6.pdf")), new("empty", PdfPages.Of()), new("nothing", default(ReadOnlyMemory<byte>)));
        var refused = Refuse(bundle);
        Assert.Equal(BundleRejection.Unopened, refused.Reason);
        Assert.Equal([(2, PagesRejection.NotPdf), (3, PagesRejection.NeedsPassword), (4, PagesRejection.NoPages), (5, PagesRejection.NotPdf)], refused.Unopened.Select(one => (one.Number, one.Reason)));
        Assert.Contains("Enclosure 3, 'locked', does not open", refused.Message);
        // The caller decides: without them, or with the password.
        var without = Make(bundle with { Enclosures = [.. bundle.Enclosures.Except(refused.Unopened.Select(one => one.Enclosure))] });
        Assert.Equal("good", Assert.Single(without.Entries).Name);
        var opened = Make(Of(new Enclosure("locked", PictureTests.File("locked-aes-256-r6.pdf")) { Password = "reader" }));
        Assert.True(opened.Entries[0].Restricted);
        Assert.DoesNotContain("secret", new Enclosure("a", default(ReadOnlyMemory<byte>)) { Password = "secret" }.ToString());
        Assert.Equal(BundleRejection.NoEnclosures, Refuse(Of()).Reason);
        Assert.Equal(BundleRejection.Unopened, Refuse(Of(default(Enclosure)!)).Reason);
    }

    [Fact]
    public void What_was_lost_is_said_of_each_file()
    {
        var made = Make(Of(new("plain", Numbered("a", 1)), new("archive", Letter.Make().Print(new() { Standard = PdfStandard.PdfA2a }).Bytes)));
        Assert.Equal([PagesLoss.Structure, PagesLoss.Standard], made.Lost[2]);
        Assert.Single(made.Lost);
    }

    [Fact]
    public void Words_that_cannot_be_printed_are_refused_with_the_reason()
    {
        var bundle = Of(new Enclosure("名前", Numbered("a", 1)));
        var refused = Refuse(bundle);
        Assert.Equal((BundleRejection.Contents, DocumentRejection.MissingCharacter), (refused.Reason, refused.Document?.Reason));
        Make(bundle with { Replacement = new('?') });
        refused = Refuse(bundle with { Contents = _ => null, Words = new() { Stamp = page => page.Name } });
        Assert.Equal((BundleRejection.Stamp, DocumentRejection.MissingCharacter), (refused.Reason, refused.Document?.Reason));
        Assert.Equal(BundleRejection.Stamp, Refuse(Of(new Enclosure("a", Numbered("a", 1))) with { Stamp = _ => new Spacer(5000) }).Reason);
        var silent = Of(new Enclosure("", Numbered("a", 1))) with { Words = new() { Stamp = null!, Contents = null!, Number = null!, Name = null!, Pages = null!, Part = null!, PartOf = null! } };
        Assert.Throws<NullReferenceException>(() => silent.ToPdf()); // as with any other function that is not there
        Make(silent with { Words = silent.Words with { Stamp = _ => null! } });
    }

    [Fact]
    public void Contents_may_be_anything()
    {
        var bundle = Of(new("a", Numbered("a", 2)), new("b", Numbered("b", 1)));
        var none = Make(bundle with { Contents = _ => null });
        Assert.Equal((3, 1), (none.Parts[0].Pages, none.Parts[0].FirstPage));
        Assert.Equal("1. a@0(a1@0 a2@1) 2. b@2(b1@2)", Marks(Open(none.Parts[0].Bytes).Pages));
        Assert.Equal("0 <</S /D /St 1>>", Labels(none.Parts[0].Bytes));
        var letter = Make(bundle with { Contents = contents => contents.ToDocument() with { Body = ["Dear Sir or Madam,", new PageBreak(), .. contents.ToDocument().Body] } });
        Assert.Equal((5, 3), (letter.Parts[0].Pages, letter.Entries[0].FirstPage));
        Assert.Equal([2, 2, 4, 4], Leads(Open(letter.Parts[0].Bytes).Pages, 1));
        // Longer whenever the numbers are small: two answers that would take turns for ever.
        var odd = Make(bundle with { Contents = contents => Document([.. Enumerable.Repeat<Block>(new PageBreak(), contents.Entries[0].FirstPage < 4 ? 3 : 1), "x"]) });
        Assert.Equal((4 + 3, 5), (odd.Parts[0].Pages, odd.Entries[0].FirstPage));
        // Longer with every number.
        Assert.Equal(BundleRejection.Contents, Refuse(bundle with { Contents = contents => Document([.. Enumerable.Repeat<Block>(new PageBreak(), contents.Entries[0].FirstPage), "x"]) }).Reason);
    }

    [Fact]
    public void Parts_that_would_repeat_too_much_are_refused()
    {
        // 3000 pages that all draw one picture of a megabyte, and room for a tenth of it.
        var noise = new byte[1_000_000];
        new Random(3).NextBytes(noise);
        var picture = new Image(Picture.FromPixels(500, 500, noise)) { Width = 100 };
        var file = Document([.. Enumerable.Range(0, 3000).SelectMany(_ => (Block[])[picture, new PageBreak()]), "end"]).Print().Bytes;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(BundleRejection.TooMuchWork, Refuse(Of(new Enclosure("a", file)) with { MaxBytes = 100_000 }).Reason);
        Assert.True(clock.Elapsed < Patience(20), $"{clock.Elapsed}");
        Assert.Throws<OperationCanceledException>(() => Of(new Enclosure("a", file)).ToPdf(new(true)));
    }

    /// <summary>A page of so many bytes with bookmarks of so many, which are written only at the end.</summary>
    private static byte[] Marked(int bytes, int marks)
    {
        var file = new StringBuilder($"%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>> endobj\n2 0 obj <</Type /Pages /MediaBox [0 0 200 200] /Count 1 /Kids [3 0 R]>> endobj\n3 0 obj <</Type /Page /Parent 2 0 R /Contents 4 0 R>> endobj\n");
        file.Append(CultureInfo.InvariantCulture, $"4 0 obj <</Length {bytes}>> stream\n%{new string('x', bytes - 1)}\nendstream endobj\n5 0 obj <</First 10 0 R /Last {9 + marks} 0 R /Count {marks}>> endobj\n");
        var random = new Random(9);
        for (var i = 0; i < marks; i++) file.Append(CultureInfo.InvariantCulture, $"{10 + i} 0 obj <</Parent 5 0 R /Title ({string.Concat(Enumerable.Range(0, 1200).Select(_ => (char)random.Next('A', 'z')).Where(char.IsLetter))}{i}) /Dest [3 0 R /Fit]{(i > 0 ? $" /Prev {9 + i} 0 R" : "")}{(i + 1 < marks ? $" /Next {11 + i} 0 R" : "")}>> endobj\n");
        return Encoding.Latin1.GetBytes(file.Append("trailer <</Root 1 0 R>>").ToString());
    }

    [Fact]
    public void What_stands_only_at_the_end_of_a_part_counts_too()
    {
        var bundle = Of(new("marks", Marked(10_000, 100)), new("noise", Heavy(1, 30_000)), new("more marks", Marked(1000, 60)), new("noise", Heavy(4, 20_000)));
        var whole = Make(bundle).Parts[0].Bytes.Length;
        Assert.True(whole > 260_000, $"{whole}"); // most of it bookmarks
        for (var limit = 130_000; limit < 260_000; limit += 7000)
        {
            var made = Make(bundle with { MaxBytes = limit });
            Assert.All(made.Parts, part => Assert.True(part.Bytes.Length <= limit && !part.TooLarge, $"{part.Bytes.Length} of {limit}"));
            Assert.InRange(made.Parts.Count, 2, 5);
        }
    }

    [Fact]
    public void A_limit_is_refused_only_when_the_contents_do_not_fit()
    {
        var bundle = Of(new Enclosure("a", Heavy(1, 1000)));
        var whole = Make(bundle).Parts[0].Bytes.Length;
        Assert.False(Assert.Single(Make(bundle with { MaxBytes = whole }).Parts).TooLarge);
        Assert.Equal(BundleRejection.LimitTooSmall, Refuse(bundle with { MaxBytes = whole / 5 }).Reason);
        foreach (var none in new[] { 0, -1000 }) Assert.Equal(BundleRejection.LimitTooSmall, Refuse(bundle with { MaxBytes = none, Contents = _ => null }).Reason);
        // With several parts the contents say more, here too much.
        var two = Of(new("a", Heavy(1, 60_000)), new("b", Heavy(1, 60_000))) with { MaxBytes = 100_000 };
        Assert.Equal(2, Make(two).Parts.Count);
        var noise = new byte[160_000];
        new Random(4).NextBytes(noise);
        var picture = new Image(Picture.FromPixels(200, 200, noise)) { Width = 50 };
        Assert.Equal(BundleRejection.LimitTooSmall, Refuse(two with { Contents = about => about.Parts > 1 ? Document(picture) : about.ToDocument() }).Reason);
    }

    [Fact]
    public void Numbers_start_with_one_when_the_contents_go_in_the_end()
    {
        var made = Make(Of(new("a", Heavy(2, 40_000)), new("b", Heavy(2, 40_000))) with { MaxBytes = 100_000, Contents = about => about.Parts > 1 ? null : about.ToDocument() });
        Assert.Equal([(1, 2), (3, 4)], made.Parts.Select(part => (part.FirstPage, part.LastPage)));
        Assert.Equal(["0 <</S /D /St 1>>", "0 <</S /D /St 3>>"], made.Parts.Select(part => Labels(part.Bytes)));
    }

    /// <summary>One file opened once and enclosed in two pieces: only one of them had something to lose.</summary>
    [Fact]
    public void What_is_lost_in_one_part_is_not_said_of_another()
    {
        Image Noise(int seed)
        {
            var noise = new byte[60_000];
            new Random(seed).NextBytes(noise);
            return new(Picture.FromPixels(100, 150, noise)) { Width = 100 };
        }
        var pages = Open(Document(Noise(1), new PageBreak(), Noise(2), new Paragraph(new Link("#end", "further")), new PageBreak(), new Heading(1, "End") { Id = "end" }).Print().Bytes).Pages;
        var made = Make(Of(new("cover", pages[..1]), new("rest", pages[1..2])) with { MaxBytes = 100_000 });
        Assert.Equal(2, made.Parts.Count);
        Assert.Contains(PagesLoss.Links, made.Lost[2]);
        Assert.False(made.Lost.TryGetValue(1, out var first) && first.Contains(PagesLoss.Links));
    }

    [Theory]
    [InlineData("0 0 0 0")]
    [InlineData("0 0 200 0")]
    [InlineData("0 0 1e300 1e300")]
    [InlineData("-1e308 0 1e308 1")]
    public void A_page_without_a_size_is_no_exception(string box)
    {
        var file = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Heavy(2, 1000)).Replace("0 0 200 200", box));
        if (Of(new Enclosure("a", file)).ToPdf() is BundleResult.Done done) Assert.Equal(3, Open(done.Parts[0].Bytes).Pages.Count);
    }

    [Fact]
    public void Broken_files_never_cause_an_exception()
    {
        byte[][] files = [Letter.Make().Print().Bytes, Handbook.Make().Print().Bytes, PictureTests.File("locked-aes-128.pdf"), Heavy(3, 3000)];
        var random = new Random(23);
        var (made, refused) = (0, 0);
        for (var i = 0; i < 600; i++)
        {
            var bundle = Of([.. files.Select((file, j) => new Enclosure($"{j}", Broken(file)) { Password = "reader" })]) with { MaxBytes = i % 3 == 0 ? null : 60_000 + random.Next(100_000), StampAtFoot = i % 2 == 0 };
            var result = bundle.ToPdf();
            if (result is BundleResult.Rejected { Reason: BundleRejection.Unopened } some) result = (bundle with { Enclosures = [.. bundle.Enclosures.Except(some.Unopened.Select(one => one.Enclosure))] }).ToPdf();
            if (result is BundleResult.Done done)
            {
                made++;
                Assert.All(done.Parts, part => Assert.Equal(part.Pages, Open(part.Bytes).Pages.Count));
                Assert.All(done.Parts, part => Assert.True(part.TooLarge || bundle.MaxBytes is null || part.Bytes.Length <= bundle.MaxBytes));
            }
            else refused++;
        }
        Assert.True(made > 400, $"{made} made, {refused} refused");

        byte[] Broken(byte[] file)
        {
            var broken = file.ToArray();
            for (var j = random.Next(6); j > 0; j--)
            {
                var at = random.Next(broken.Length);
                if (random.Next(3) == 0) broken[at] = (byte)random.Next(256);
                else if (broken.AsSpan(at).IndexOfAnyInRange((byte)'0', (byte)'9') is >= 0 and var digit) broken[at + digit] = (byte)('0' + random.Next(10));
            }
            return random.Next(20) == 0 ? broken[..random.Next(broken.Length)] : broken;
        }
    }
}
