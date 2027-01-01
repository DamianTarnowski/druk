using System.Diagnostics;
using System.Text;
using Druk.Fonts;
using Druk.Images;
using Druk.Layout;
using Druk.Pixels;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Pages as PNG. Whether they look as the PDF does is for eng/judge.py, which compares them with what other programs draw.</summary>
public class ImageTests
{
    private static ImageResult.Done Draw(Document document, ImageOptions? options = null) => Assert.IsType<ImageResult.Done>(document.ToImages(options));

    /// <summary>One pixel for every point, and the pixels themselves.</summary>
    private static PageImage Plain(Document document, Colour? paper = null) => Draw(document, new() { Dpi = 72, KeepPixels = true, Paper = paper }).Pages[0];

    private static (int Red, int Green, int Blue, int Opacity) At(PageImage page, int x, int y) => page.Pixels.Span.Slice(4 * (y * page.Width + x), 4) is [var red, var green, var blue, var opacity] ? (red, green, blue, opacity) : default;

    private static Document Sheet(double width, double height, params IReadOnlyList<Block> body) => Document(body) with { Page = new() { Width = width, Height = height, Margins = 0 } };

    /// <summary>What a PNG file says, read by the part of Druk that reads those of others.</summary>
    private static byte[] Open(byte[] png)
    {
        var picture = Picture.Load(png);
        var rows = new PackedRows(picture.Data, picture.Width, picture.Height, new(10_000, default));
        var row = new uint[picture.Width];
        var pixels = new List<byte>();
        for (var y = 0; y < picture.Height; y++)
        {
            rows.Next(row);
            foreach (var pixel in row) pixels.AddRange((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16), (byte)(pixel >> 24));
        }
        return [.. pixels];
    }

    // Pages

    [Fact]
    public void Samples_are_drawn_as_the_PDF_has_them()
    {
        foreach (var (name, document) in FileTests.Samples())
        {
            var done = Draw(document, new() { Width = 200 });
            Assert.Equal((document with { Attachments = [] }).Print().Pages, done.TotalPages);
            Assert.Equal(Enumerable.Range(1, done.TotalPages!.Value), done.Pages.Select(page => page.Number));
            Assert.All(done.Pages, page => Assert.Equal(200, page.Width));
            var last = Draw(document, new() { Width = 200, Pages = ^1.. }).Pages;
            Assert.True(last.Count == 1 && last[0].Number == done.TotalPages && last[0].Png.AsSpan().SequenceEqual(done.Pages[^1].Png), name);
            var first = Assert.IsType<ImageResult.Done>(document.ToThumbnail(200));
            Assert.True(first.Pages.Count == 1 && first.Pages[0].Png.AsSpan().SequenceEqual(done.Pages[0].Png), name);
        }
    }

    [Fact]
    public void Documents_of_anything_are_drawn_or_refused_as_the_PDF_is()
    {
        var picture = Picture.Load(PngMaker.Make(6, 8, false, 9, 9, false, new(8)).File);
        Parallel.For(0, 400, seed =>
        {
            var (document, _) = RefusalTests.Any(seed, picture);
            var options = new ImageOptions { MaxPages = 300, Width = 1 + seed, Pages = ..5, Paper = seed % 3 == 0 ? null : Colour.White, KeepPixels = seed % 2 == 0 };
            var made = document.ToImages(options);
            switch (document.ToPdf(new() { MaxPages = 300 }), made)
            {
                case (PdfResult.Done pdf, ImageResult.Done images):
                    Assert.Equal(pdf.Pages, images.TotalPages);
                    foreach (var page in images.Pages)
                    {
                        var pixels = Open(page.Png);
                        if (options.KeepPixels) Assert.True(page.Pixels.Span.SequenceEqual(pixels), $"seed {seed}: the file is not what was drawn");
                    }
                    Assert.Equal(Draw(document, options with { Width = 90, Pages = ..1 }).Pages[0].Png, Assert.IsType<ImageResult.Done>(document.ToThumbnail(90, options)).Pages[0].Png);
                    break;
                case (PdfResult.Rejected pdf, ImageResult.Rejected images):
                    Assert.Equal((pdf.Reason, pdf.Message, pdf.Where, pdf.Others.Count), (images.Reason, images.Message, images.Where, images.Others.Count));
                    break;
                default:
                    Assert.Fail($"seed {seed}: one is refused and the other is not: {made}");
                    break;
            }
        });
    }

    [Fact]
    public void Nothing_left_out_by_a_program_makes_an_exception()
    {
        var gradient = new Paint.Radial(5, 5, 9, new Paint.Stop(0, Colour.Black), new Paint.Stop(1, Colour.White with { Opacity = 0.2 }));
        var document = Document(new Heading(1, "a") { Id = "x" }, new Paragraph(new Link("#x", "c")), new Drawing(50, 50, new Shape.Label("w", 5, 20), new Shape.Group(new Shape.Rectangle(1, 1, 9, 9) { Fill = gradient }) { Opacity = 0.5, Clip = new Shape.Polyline((1, 1), (20, 20), (1, 20)) }),
            new Image(Picture.Load(PngMaker.Make(6, 8, false, 4, 4, false, new(1)).File))) with { Title = "t", Language = "pl", Page = new() { Header = "h", Watermark = new("u") } };
        Draw(document);
        foreach (var broken in RefusalTests.Without(document).Cast<Document>()) Assert.Equal(broken.ToPdf() is PdfResult.Done, broken.ToImages(new() { Width = 100 }) is ImageResult.Done);
    }

    [Fact]
    public void A_thumbnail_of_a_long_document_lays_out_only_its_beginning()
    {
        static Block[] Blocks(int count) => [.. Enumerable.Range(1, count).Select(Block (i) => i % 7 == 0 ? new Heading(2, "Part " + i) : new Paragraph($"{i} " + string.Join(' ', Enumerable.Repeat("Words that fill a line.", 1 + i % 13))))];
        var document = Document(Blocks(3000)) with { Page = new() { Header = "Above", Footer = new Paragraph(new PageNumber()) } };
        var short_ = Assert.IsType<ImageResult.Done>(document.ToThumbnail());
        Assert.Null(short_.TotalPages);
        Assert.Equal(Draw(document, new() { Width = 300, Pages = ..1 }).Pages[0].Png, short_.Pages[0].Png);

        // What says something about the whole needs the whole.
        var counted = document with { Page = new() { Footer = new Paragraph(new PageCount()) } };
        var done = Assert.IsType<ImageResult.Done>(counted.ToThumbnail());
        Assert.Equal(counted.Print().Pages, done.TotalPages);
        Assert.Equal(Draw(counted, new() { Width = 300, Pages = ..1 }).Pages[0].Png, done.Pages[0].Png);
        var linked = document with { Body = [new Paragraph(new Link("#end", "To the end, on page "), new PageOf("end")), .. Blocks(500), new Paragraph("The end") { Id = "end" }] };
        Assert.Equal(Draw(linked, new() { Width = 300, Pages = ..1 }).Pages[0].Png, Assert.IsType<ImageResult.Done>(linked.ToThumbnail()).Pages[0].Png);

        // A mistake on the way is refused in the words of the whole document; one that is never reached is not seen.
        var wrong = document with { Body = [new Paragraph("a") { Style = new() { Size = -1 } }, .. Blocks(500)] };
        Assert.Equal(wrong.Refuse(), Assert.IsType<ImageResult.Rejected>(wrong.ToThumbnail()).Reason);
    }

    // Pixels

    [Fact]
    public void Shapes_lie_where_they_should()
    {
        var red = new Colour(255, 0, 0);
        var page = Plain(Sheet(40, 30, new Drawing(40, 30, new Shape.Rectangle(5, 6, 10, 8) { Fill = red }, new Shape.Rectangle(20, 6, 10, 8) { Fill = red with { Opacity = 0.5 } }, new Shape.Rectangle(5, 20.5, 10, 4) { Fill = Colour.Black })), Colour.White);
        Assert.Equal((40, 30), (page.Width, page.Height));
        Assert.Equal((255, 0, 0, 255), At(page, 5, 6));
        Assert.Equal((255, 0, 0, 255), At(page, 14, 13));
        foreach (var (x, y) in new[] { (4, 6), (15, 6), (5, 5), (5, 14) }) Assert.Equal((255, 255, 255, 255), At(page, x, y));
        Assert.Equal((255, 127, 127, 255), At(page, 25, 10));
        var bare = Plain(Sheet(40, 30, new Drawing(40, 30, new Shape.Rectangle(20, 6, 10, 8) { Fill = red with { Opacity = 0.5 } })));
        Assert.Equal((255, 0, 0, 128), At(bare, 25, 10));
        Assert.Equal(0, At(bare, 1, 1).Opacity);
    }

    [Fact]
    public void A_box_with_a_gradient_covers_the_same_pixels_as_a_plain_one()
    {
        // Edges between two pixels: both boxes go to the same whole ones, so no line shows between a gradient and what stands beside it.
        var red = new Colour(255, 0, 0);
        var page = Plain(Sheet(40, 30, new Drawing(40, 30,
            new Shape.Rectangle(5.3, 6.4, 10.3, 8.3) { Fill = red },
            new Shape.Rectangle(20.3, 6.4, 10.3, 8.3) { Fill = new Paint.Linear(20, 0, 31, 0, new Paint.Stop(0, red), new Paint.Stop(1, red)) })));
        for (var y = 0; y < 30; y++)
            for (var x = 0; x < 15; x++)
                Assert.True(At(page, x + 2, y) == At(page, x + 17, y), $"{x + 2}, {y}: {At(page, x + 2, y)} and {At(page, x + 17, y)}");
        Assert.Contains(Enumerable.Range(0, 40), x => At(page, x, 10) == (255, 0, 0, 255));
    }

    [Fact]
    public void Clips_inside_clips_take_no_more_memory_than_allowed()
    {
        // A mask for each of them is kept until its group ends.
        Shape inside = new Shape.Rectangle(0, 0, 600, 600) { Fill = Colour.Black };
        for (var i = 0; i < 60; i++) inside = new Shape.Group(inside) { Clip = new Shape.Ellipse(300, 300, 290, 290 - i) };
        var document = Document(new Drawing(600, 600, inside)) with { Page = new() { Width = 600, Height = 600, Margins = 0 } };
        Assert.Equal((0, 0, 0, 255), At(Plain(document), 300, 300));
        Assert.Equal(0, At(Plain(document), 2, 2).Opacity);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = document.ToImages(new() { Width = 6000, MaxPixelsPerPage = 40_000_000, MaxPixels = 40_000_000 });
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(result is ImageResult.Done or ImageResult.Rejected { Reason: DocumentRejection.TooMuchWork or DocumentRejection.TooLarge }, result.ToString());
        Assert.True(allocated < 1_500_000_000, $"{allocated:N0} bytes");
    }

    [Fact]
    public void Gradients_have_their_first_colour_before_they_start()
    {
        var paint = new Paint.Linear(10, 0, 30, 0, new Paint.Stop(0, Colour.Black), new Paint.Stop(0, new(255, 0, 0)), new Paint.Stop(1, Colour.White));
        var page = Plain(Sheet(40, 10, new Drawing(40, 10, new Shape.Rectangle(0, 0, 40, 10) { Fill = paint })));
        Assert.Equal((0, 0, 0, 255), At(page, 5, 5));
        Assert.True(At(page, 10, 5) is (255, < 10, < 10, 255), At(page, 10, 5).ToString());
        Assert.Equal((255, 255, 255, 255), At(page, 35, 5));
    }

    [Fact]
    public void Pictures_of_every_kind_keep_their_pixels()
    {
        foreach (var (kind, depth, interlaced) in PngMaker.Kinds())
            foreach (var clear in new[] { false, true })
            {
                var (file, wanted) = PngMaker.Make(kind, depth, interlaced, 13, 9, clear, new(kind * 100 + depth));
                var page = Plain(Sheet(13, 9, new Image(Picture.Load(file)) { Width = 13 }));
                Assert.Equal((13, 9), (page.Width, page.Height));
                var drawn = page.Pixels.Span;
                for (var i = 0; i < drawn.Length; i += 4)
                {
                    Assert.Equal(wanted[i + 3], drawn[i + 3]);
                    // A colour that is nearly clear has lost some of what it was.
                    if (wanted[i + 3] > 0) for (var j = 0; j < 3; j++) Assert.True(Math.Abs(wanted[i + j] - drawn[i + j]) <= 255 / wanted[i + 3], $"kind {kind}, depth {depth}: {drawn[i + j]} is not {wanted[i + j]} with opacity {wanted[i + 3]}");
                }
            }
    }

    [Fact]
    public void Very_many_pixels_that_become_one_are_a_colour_between_theirs()
    {
        // The second of four parts is red, the rest is black: a row and a column that long are first put together two thousand by two thousand.
        const int Length = 1_000_000;
        var pixels = new byte[4 * Length];
        for (var i = 0; i < Length; i++) (pixels[4 * i], pixels[4 * i + 3]) = ((byte)(i is >= Length / 4 and < Length / 2 ? 255 : 0), 255);
        foreach (var (wide, high) in new[] { (Length, 1), (1, Length) })
        {
            var picture = Picture.FromPixels(wide, high, pixels);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var (effort, area) = (new Effort(1_000_000, default), new Vector.Area(0, 0, 4, 4));
            var shade = new StraightPicture(Bitmap.Read(picture, 4, 4, effort), area, area, false, false, false, effort);
            var made = new uint[16];
            for (var y = 0; y < 4; y++) shade.Row(0, y, made.AsSpan(4 * y, 4));
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 100_000_000);
            for (var i = 0; i < 16; i++) Assert.Equal((wide > 1 ? i % 4 : i / 4) == 1 ? 0xFF0000FF : 0xFF000000, made[i]);
        }
        // One row of three million is not read at all.
        var wider = Picture.FromPixels(3_000_000, 1, new byte[12_000_000]);
        Assert.Equal(DocumentRejection.TooLarge, Assert.Throws<RefusedException>(() => Bitmap.Read(wider, 4, 4, new(1_000_000, default))).Reason);
    }

    [Fact]
    public void A_profile_of_colours_may_say_anything()
    {
        var random = new Random(5);
        for (var round = 0; round < 3000; round++)
        {
            // Three curves and a matrix, as they should be but for a few bytes.
            var file = new byte[132 + 12 * 6 + 6 * 500];
            "RGB XYZ "u8.CopyTo(file.AsSpan(16));
            file[131] = 6;
            for (var i = 0; i < 6; i++)
            {
                var (entry, at) = (132 + 12 * i, 132 + 72 + 500 * i);
                Encoding.ASCII.GetBytes($"{"rgb"[i % 3]}{(i < 3 ? "XYZ" : "TRC")}").CopyTo(file, entry);
                (file[entry + 6], file[entry + 7], file[entry + 10], file[entry + 11]) = ((byte)(at >> 8), (byte)at, 1, 244);
                if (i < 3) random.NextBytes(file.AsSpan(at + 8, 12));
                else
                {
                    (random.Next(3) > 0 ? "para"u8 : "curv"u8).CopyTo(file.AsSpan(at));
                    if (file[at] == 'p') file[at + 9] = (byte)random.Next(8);
                    else file[at + 11] = (byte)random.Next(4);
                    random.NextBytes(file.AsSpan(at + 12, 40));
                }
            }
            for (var i = random.Next(4); i > 0; i--) file[random.Next(file.Length)] = (byte)random.Next(256);
            ColourProfile.Read(file, 3)?.Change([0xFF102030, 0x80FFFFFF, 0]);
        }
    }

    [Fact]
    public void Photos_are_turned_and_made_smaller()
    {
        // The eight ways in which a camera may lie all show the same.
        var upright = Page("turned1.jpg", 60);
        for (var turn = 2; turn <= 8; turn++) Assert.True(Apart(upright, Page($"turned{turn}.jpg", 60)) < 4, $"turned{turn}.jpg");
        foreach (var name in new[] { "plain.jpg", "grey.jpg", "progressive.jpg", "restart.jpg", "fine.jpg", "profile.jpg" })
        {
            // Read at a part of its size, a photo looks as it does when all of it is read and its pixels are put together.
            var whole = Page(name, Picture.Load(PictureTests.File(name)).Width);
            for (var by = 2; by <= 8; by *= 2)
            {
                var small = Page(name, whole.Width / by);
                var together = new byte[small.Pixels.Length];
                for (var y = 0; y < small.Height; y++)
                    for (var at = y * small.Width * 4; at < (y + 1) * small.Width * 4; at++)
                    {
                        int sum = 0, count = 0, x = at / 4 % small.Width;
                        for (var down = y * by; down < Math.Min(whole.Height, (y + 1) * by); down++)
                            for (var across = x * by; across < Math.Min(whole.Width, (x + 1) * by); across++, count++) sum += whole.Pixels.Span[4 * (down * whole.Width + across) + at % 4];
                        together[at] = (byte)(sum / Math.Max(1, count));
                    }
                Assert.True(Apart(small, together) < 8, $"{name} made {by} times smaller: {Apart(small, together)}");
            }
        }

        static PageImage Page(string name, int width)
        {
            var picture = Picture.Load(PictureTests.File(name));
            return Plain(Sheet(width, Math.Ceiling((double)width * picture.Height / picture.Width), new Image(picture) { Width = width }), Colour.White);
        }

        static double Apart(PageImage one, object other)
        {
            var pixels = other is PageImage { Pixels: var kept } ? kept.ToArray() : (byte[])other;
            Assert.Equal(one.Pixels.Length, pixels.Length);
            return one.Pixels.ToArray().Zip(pixels, (a, b) => Math.Abs(a - b)).Average();
        }
    }

    [Fact]
    public void Damaged_pictures_and_fonts_are_drawn_or_refused()
    {
        string[] photos = ["plain.jpg", "grey.jpg", "progressive.jpg", "restart.jpg", "profile.jpg"];
        var drawn = 0;
        Parallel.For(0, 1500, seed =>
        {
            var random = new Random(seed);
            var file = PictureTests.File(photos[seed % photos.Length]).ToArray();
            for (var i = random.Next(1, 8); i > 0; i--) file[random.Next(2, file.Length)] = (byte)random.Next(256);
            if (random.Next(5) == 0) file = file[..random.Next(file.Length)];
            if (!Picture.TryLoad(file, out var picture, out _) || (long)picture.Width * picture.Height > 4_000_000) return;
            Interlocked.Increment(ref drawn);
            _ = Document(new Image(picture) { Width = random.Next(1, 300) }).ToImages(new() { Width = random.Next(1, 700) });
        });
        Assert.True(drawn > 400, $"only {drawn} could be loaded");
        var font = PictureTests.File("colour.ttf");
        Parallel.For(0, 300, seed =>
        {
            var random = new Random(seed);
            var file = font.ToArray();
            for (var i = random.Next(1, 8); i > 0; i--) file[random.Next(file.Length)] = (byte)random.Next(256);
            if (Font.TryLoad(file, out var broken, out _)) _ = (Document(new Paragraph("Ab😀 zażółć 123")) with { Font = new(broken) }).ToImages(new() { Width = 300, Replacement = new('?') });
        });
    }

    // Bounds

    [Fact]
    public void Too_many_pixels_are_refused_before_any_work()
    {
        var document = Document([.. Enumerable.Range(0, 60).SelectMany(IEnumerable<Block> (i) => [new Paragraph("a"), new PageBreak()])]);
        Assert.Equal(DocumentRejection.TooLarge, Refused(new() { Width = 8000 }));
        Assert.Equal(DocumentRejection.TooLarge, Refused(new() { Width = 1000, MaxPixelsPerPage = 1_000_000 }));
        Assert.Equal(DocumentRejection.TooLarge, Refused(new() { Width = 1000, MaxPixels = 50_000_000 }));
        Assert.Equal(DocumentRejection.TooManyPages, Refused(new() { MaxPages = 20 }));
        foreach (var width in new[] { 0, -1, int.MaxValue, int.MinValue }) Assert.Equal(DocumentRejection.WrongNumber, Refused(new() { Width = width }));
        foreach (var dpi in new[] { 0, -1, double.NaN, double.PositiveInfinity }) Assert.Equal(DocumentRejection.WrongNumber, Refused(new() { Dpi = dpi }));
        Assert.Equal(DocumentRejection.WrongNumber, Refused(new() { Paper = Colour.White with { Opacity = 2 } }));
        Assert.Empty(Draw(document, new() { Pages = 100.. }).Pages);
        Assert.Equal((1, 1), Draw(document, new() { Width = 1, Pages = ..1 }).Pages[0] is var tiny ? (tiny.Width, tiny.Height) : default);
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => document.ToImages(ct: stopped.Token));

        DocumentRejection Refused(ImageOptions options) => Assert.IsType<ImageResult.Rejected>(document.ToImages(options)).Reason;
    }

    [Fact]
    public void Too_much_paint_is_refused_soon()
    {
        // Small in the document and far too much on the page: large see-through shapes, groups inside groups, and one large photo shown over and over.
        var large = new Shape.Ellipse(300, 300, 290, 290) { Fill = new Paint.Radial(300, 300, 290, new Paint.Stop(0, Colour.Black), new Paint.Stop(1, Colour.White with { Opacity = 0.1 })) };
        var shapes = new Drawing(600, 600, [.. Enumerable.Repeat<Shape>(large, 20_000)]);
        Shape group = large;
        for (var i = 0; i < 60; i++) group = new Shape.Group(group, group) { Opacity = 0.9 };
        var watch = Stopwatch.StartNew();
        foreach (var block in new Block[] { shapes, new Drawing(600, 600, group) })
        {
            // Few pages, so that the time is that of the paint and not of the layout, which may take as long as the most pages do.
            var result = Document(block).ToImages(new() { Width = 2000, MaxPages = 100 });
            Assert.True(result is ImageResult.Rejected { Reason: DocumentRejection.TooMuchWork or DocumentRejection.TooLarge }, result.ToString());
        }
        // A photo that says it is as large as Druk takes any, in a file of a few hundred bytes.
        var before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var name in new[] { "plain.jpg", "progressive.jpg", "grey.jpg" })
        {
            var file = PictureTests.File(name).ToArray();
            for (var at = 2; ; at += 2 + (file[at + 2] << 8 | file[at + 3]))
                if (file[at + 1] is 0xC0 or 0xC1 or 0xC2)
                {
                    (file[at + 5], file[at + 6], file[at + 7], file[at + 8]) = (0x27, 0, 0x27, 0); // 9984 by 9984
                    break;
                }
            _ = Document(new Image(Picture.Load(file)) { Width = 200 }).ToImages(new() { Width = 200 });
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 200_000_000, $"{allocated:N0} bytes");
        Assert.True(watch.Elapsed < Patience(20), $"took {watch.Elapsed}");
    }

    [Fact]
    public void A_photo_that_starts_anew_all_the_time_is_soon_done()
    {
        // Thousands of scans with nothing in them, each of which promises to begin again after 65,535 squares.
        var file = PictureTests.File("plain.jpg").ToArray();
        var at = 2;
        while (file[at + 1] != 0xDA)
        {
            if (file[at + 1] is 0xC0 or 0xC1) (file[at + 5], file[at + 6], file[at + 7], file[at + 8], file[at + 11]) = (0x1F, 0, 0x1F, 0, 0x44); // 7936 by 7936, with sixteen squares of light for one of colour
            at += 2 + (file[at + 2] << 8 | file[at + 3]);
        }
        var scan = file.AsSpan(at, 2 + (file[at + 2] << 8 | file[at + 3])).ToArray();
        byte[] many = [.. file.AsSpan(0, at), 0xFF, 0xDD, 0, 4, 0xFF, 0xFF, .. Enumerable.Repeat((byte[])[.. scan, 0], 5000).SelectMany(one => one), 0xFF, 0xD9];
        var watch = Stopwatch.StartNew();
        Document(new Image(Picture.Load(many)) { Width = 200 }).ToImages(new() { Width = 200 });
        Assert.True(watch.Elapsed < Patience(20), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Letters_without_a_font_are_replaced()
    {
        var document = Document("a𒀀b");
        Assert.Equal(DocumentRejection.MissingCharacter, Assert.IsType<ImageResult.Rejected>(document.ToImages()).Reason);
        Assert.Equal([new System.Text.Rune(0x12000)], Draw(document, new() { Replacement = new('?') }).Replaced);
    }

    [Fact]
    public void Files_are_small()
    {
        // Black letters on white need four bits for a pixel, and a page of them nowhere near as much as that.
        var page = Draw(Document([.. Enumerable.Range(0, 40).Select(i => new Paragraph("Words of a page like any other, " + i))]), new() { Width = 1200 }).Pages[0];
        Assert.Equal((4, 0), (page.Png[24], page.Png[25]));
        Assert.True(page.Png.Length < 60_000, $"{page.Png.Length} bytes");
        Assert.Equal((1, 0), Draw(Document(new Spacer(1))).Pages[0].Png is var empty ? (empty[24], empty[25]) : default);
    }
}
