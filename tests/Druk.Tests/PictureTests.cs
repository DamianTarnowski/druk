using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Druk.Images;
using static Druk.Tests.Printing;

namespace Druk.Tests;

public class PictureTests
{
    internal static byte[] File(string name)
    {
        using var stream = typeof(PictureTests).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    /// <summary>What a PDF reader sees in the picture, as RGBA.</summary>
    private static byte[] Show(Picture picture)
    {
        var data = picture.Data;
        int width = picture.Width, height = picture.Height;
        var colours = Plane(data.Dictionary, data.Bytes, out var depth, out var channels);
        var opacity = data.Mask is null ? null : Plane(data.MaskDictionary!, data.Mask, out _, out _);
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                var value = colours[i * channels + (channels == 3 ? c : 0)];
                rgba[4 * i + c] = data.Palette is { } palette ? palette[3 * value + c] : (byte)(depth == 16 ? value >> 8 : value * 255 / ((1 << depth) - 1));
            }
            rgba[4 * i + 3] = opacity is null ? (byte)255 : (byte)opacity[i];
        }
        return rgba;

        int[] Plane(string dictionary, byte[] bytes, out int depth, out int channels)
        {
            int Value(string key, int other) => Regex.Match(dictionary, $@"/{key} (\d+)") is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : other;
            (depth, channels) = (Value("BitsPerComponent", 8), Value("Colors", 1));
            Assert.Equal((width, height, width), (Value("Width", 0), Value("Height", 0), Value("Columns", 0)));
            Assert.Contains("/Predictor 15", dictionary);
            using var stream = new ZLibStream(new MemoryStream(bytes), CompressionMode.Decompress);
            var size = (width * channels * depth + 7) / 8;
            var step = Math.Max(1, channels * depth / 8);
            byte[] above = new byte[size], line = new byte[size];
            var samples = new int[width * height * channels];
            for (var y = 0; y < height; y++)
            {
                var filter = stream.ReadByte();
                stream.ReadExactly(line);
                for (var i = 0; i < size; i++)
                {
                    int left = i >= step ? line[i - step] : 0, up = above[i], corner = i >= step ? above[i - step] : 0;
                    int guess = left + up - corner, a = Math.Abs(guess - left), b = Math.Abs(guess - up), c = Math.Abs(guess - corner);
                    line[i] += (byte)(filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, 4 => a <= b && a <= c ? left : b <= c ? up : corner, _ => throw new InvalidDataException() });
                }
                for (var i = 0; i < width * channels; i++)
                    samples[y * width * channels + i] = depth == 16 ? line[2 * i] << 8 | line[2 * i + 1] : line[i * depth / 8] >> (8 - depth - i * depth % 8) & ((1 << depth) - 1);
                (above, line) = (line, above);
            }
            Assert.Equal(-1, stream.ReadByte());
            return samples;
        }
    }

    private static int Seed((int Kind, int Depth, bool Interlaced) kind) => kind.Kind * 100 + kind.Depth * 2 + (kind.Interlaced ? 1 : 0);

    [Fact]
    public void Every_kind_of_PNG_shows_what_it_should()
    {
        Parallel.ForEach(PngMaker.Kinds(), kind =>
        {
            var random = new Random(Seed(kind));
            for (var round = 0; round < 12; round++)
            {
                var (width, height, clear) = (random.Next(1, 40), random.Next(1, 40), round % 2 == 1);
                var (file, expected) = PngMaker.Make(kind.Kind, kind.Depth, kind.Interlaced, width, height, clear, random);
                var picture = Picture.Load(file);
                Assert.Equal((width, height), (picture.Width, picture.Height));
                Assert.True(expected.AsSpan().SequenceEqual(Show(picture)), $"{kind}, {width}x{height}, clear {clear}");
            }
        });
    }

    [Fact]
    public void PNG_data_that_asks_for_a_dictionary_is_refused()
    {
        var (file, _) = PngMaker.Make(6, 8, false, 10, 10, false, new(1));
        var data = file.AsSpan().IndexOf("IDAT"u8) + 4;
        (file[data], file[data + 1]) = (0x78, 0xBB);
        Assert.False(Picture.TryLoad(PngMaker.Repair(file), out _, out _));
    }

    [Fact]
    public void Plain_PNG_data_goes_into_the_file_as_it_is()
    {
        var (file, _) = PngMaker.Make(2, 8, false, 30, 20, false, new(1));
        Assert.True(file.Length - Picture.Load(file).Data.Bytes.Length < 80);
    }

    [Fact]
    public void Pixels_show_as_given()
    {
        var pixels = new byte[31 * 17 * 4];
        new Random(4).NextBytes(pixels);
        Assert.Equal(pixels, Show(Picture.FromPixels(31, 17, pixels)));
    }

    [Fact]
    public void A_damaged_PNG_is_a_picture_or_a_refusal()
    {
        Parallel.ForEach(PngMaker.Kinds(), kind =>
        {
            var random = new Random(1000 + Seed(kind));
            for (var round = 0; round < 60; round++)
            {
                var (file, _) = PngMaker.Make(kind.Kind, kind.Depth, kind.Interlaced, random.Next(1, 30), random.Next(1, 30), round % 2 == 1, random);
                if (Picture.TryLoad(PngMaker.Damage(file, random), out var picture, out _)) Document(new Image(picture)).ToPdf();
            }
        });
    }

    [Theory]
    [InlineData("plain.jpg", 40, 30)]
    [InlineData("fine.jpg", 40, 30)]
    [InlineData("progressive.jpg", 40, 30)]
    [InlineData("grey.jpg", 40, 30)]
    [InlineData("restart.jpg", 40, 30)]
    [InlineData("profile.jpg", 40, 30)]
    [InlineData("turned1.jpg", 40, 30)]
    [InlineData("turned5.jpg", 40, 30)]
    [InlineData("turned6.jpg", 40, 30)]
    [InlineData("turned8.jpg", 40, 30)]
    public void JPEG_files_keep_their_data_and_lose_their_notes(string name, int width, int height)
    {
        var file = File(name);
        var picture = Picture.Load(file);
        Assert.Equal((width, height), (picture.Width, picture.Height));
        Assert.True(picture.Data.Bytes.Length <= file.Length);
        Assert.True(picture.Data.Bytes.AsSpan().IndexOf("secret"u8) < 0);
        Assert.Equal(name == "profile.jpg", picture.Data.Profile is not null);
        // From the start of the picture itself to the end nothing has changed.
        var scan = file.AsSpan().LastIndexOf([(byte)0xFF, (byte)0xDA]);
        Assert.True(picture.Data.Bytes.AsSpan().EndsWith(file.AsSpan(scan)));
    }

    [Fact]
    public void CMYK_is_refused_with_a_reason()
    {
        Assert.False(Picture.TryLoad(File("refused-cmyk.jpg"), out _, out var problem));
        Assert.Contains("CMYK", problem);
    }

    [Fact]
    public void A_damaged_JPEG_is_a_picture_or_a_refusal()
    {
        foreach (var name in new[] { "plain.jpg", "progressive.jpg", "profile.jpg", "turned6.jpg", "refused-cmyk.jpg" })
        {
            var file = File(name);
            var random = new Random(name.Length);
            for (var length = 0; length < file.Length; length++) Assert.False(Picture.TryLoad(file.AsSpan(0, length), out _, out _), $"{name} cut to {length} bytes");
            for (var round = 0; round < 3000; round++)
            {
                var damaged = file.ToArray();
                for (var i = random.Next(1, 5); i > 0; i--) damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
                if (Picture.TryLoad(damaged, out var picture, out _) && round % 20 == 0) Document(new Image(picture)).ToPdf();
            }
        }
    }

    [Fact]
    public void Other_files_are_refused()
    {
        foreach (var file in new byte[][] { [], [0xFF], [0xFF, 0xD8, 0xFF], "GIF89a"u8.ToArray(), "RIFF    WEBP"u8.ToArray(), new byte[100] }) Assert.False(Picture.TryLoad(file, out _, out _));
        Assert.Throws<InvalidDataException>(() => Picture.Load([1, 2, 3]));
    }

    [Fact]
    public void A_small_file_that_claims_a_huge_picture_takes_no_memory()
    {
        var (file, _) = PngMaker.Make(6, 8, false, 10, 10, false, new(1));
        file[16 + 2] = 0x20; // 8202 by 8202
        file[20 + 2] = 0x20;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(29), System.IO.Hashing.Crc32.HashToUInt32(file.AsSpan(12, 17)));
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.False(Picture.TryLoad(file, out _, out _));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);
    }

    [Fact]
    public void A_picture_used_many_times_is_in_the_file_once()
    {
        var pixels = new byte[60 * 60 * 4];
        new Random(4).NextBytes(pixels);
        var picture = Picture.FromPixels(60, 60, pixels);
        var once = Document(new Image(picture)).Print().Bytes.Length;
        Assert.InRange(Document([.. Enumerable.Repeat((Block)new Image(picture), 20)]).Print().Bytes.Length, once, once + 1500);
    }

    [Fact]
    public void An_ICC_profile_of_the_wrong_kind_is_left_out()
    {
        var profile = Druk.Pdf.SrgbProfile.Bytes.ToArray();
        Assert.NotNull(IccHeader.Accept(profile, 3));
        Assert.Null(IccHeader.Accept(profile, 1));
        Assert.Null(IccHeader.Accept(profile[..^1], 3));
        foreach (var at in new[] { 128, 137, 141 }) // the number of parts, and where the first one lies and how long it is
        {
            var damaged = profile.ToArray();
            damaged[at] = 0x7F;
            Assert.Null(IccHeader.Accept(damaged, 3));
        }
    }

    /// <summary>A file has one profile. Each of these opens to four megabytes.</summary>
    [Fact]
    public void Of_many_profiles_the_first_counts()
    {
        static byte[] Make(params IEnumerable<byte[]> profiles)
        {
            using var file = new MemoryStream();
            file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
            PngMaker.Chunk(file, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
            foreach (var profile in profiles) PngMaker.Chunk(file, "iCCP", [(byte)'a', 0, 0, .. profile]);
            PngMaker.Chunk(file, "IDAT", Druk.Pdf.Deflate.Zlib([0, 1, 2, 3]));
            PngMaker.Chunk(file, "IEND", []);
            return file.ToArray();
        }
        var (good, wrong) = (Druk.Pdf.Deflate.Zlib(Druk.Pdf.SrgbProfile.Bytes), Druk.Pdf.Deflate.Zlib(new byte[4_000_000]));
        Assert.NotNull(Picture.Load(Make(good, wrong)).Data.Profile);
        Assert.Null(Picture.Load(Make(wrong, good)).Data.Profile);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(Picture.Load(Make(Enumerable.Repeat(wrong, 2500))).Data.Profile);
        Assert.True(clock.Elapsed < Patience(3), clock.Elapsed.ToString());
    }

    private static byte[] Part(string kind, params byte[] body)
    {
        var part = new byte[12 + body.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(part, body.Length);
        System.Text.Encoding.ASCII.GetBytes(kind, part.AsSpan(4));
        body.CopyTo(part, 8);
        return part;
    }

    /// <summary>The file with something put in just before the first or the last part of this kind, and all checksums right.</summary>
    private static byte[] Insert(byte[] file, string before, byte[] part, bool last = false)
    {
        var kind = System.Text.Encoding.ASCII.GetBytes(before);
        var at = (last ? file.AsSpan().LastIndexOf(kind) : file.AsSpan().IndexOf(kind)) - 4;
        return PngMaker.Repair([.. file[..at], .. part, .. file[at..]]);
    }

    [Fact]
    public void PNG_parts_out_of_place_are_refused()
    {
        var (file, _) = PngMaker.Make(2, 8, false, 30, 20, false, new(3));
        var (coloured, _) = PngMaker.Make(3, 8, false, 30, 20, false, new(3));
        Assert.True(Picture.TryLoad(Insert(file, "IDAT", Part("abCd", 1, 2)), out _, out _)); // a small first letter: may be left alone
        Assert.False(Picture.TryLoad(Insert(file, "IDAT", Part("ABCD", 1, 2)), out _, out var problem));
        Assert.Contains("does not know", problem);
        foreach (var wrong in new[]
        {
            Insert(coloured, "IDAT", Part("PLTE", 1, 2, 3)), // a second palette
            Insert(file, "IEND", Part("PLTE", 1, 2, 3)), // after the pixels
            Insert(file, "IDAT", Part("abCd"), last: true), // between the pixels
        }) Assert.False(Picture.TryLoad(wrong, out _, out _));
    }

    [Fact]
    public void Colours_that_a_palette_leaves_out_are_black()
    {
        var (file, _) = PngMaker.Make(3, 8, false, 30, 20, false, new(3));
        var start = file.AsSpan().IndexOf("PLTE"u8) - 4;
        var picture = Picture.Load(PngMaker.Repair([.. file[..start], .. Part("PLTE", 9, 9, 9), .. file[(start + 12 + 768)..]]));
        Assert.Equal(768, picture.Data.Palette!.Length);
        Assert.Equal([9, 9, 9, 0, 0, 0], picture.Data.Palette[..6]);
    }

    [Fact]
    public void PNG_data_with_a_wrong_checksum_of_its_own_is_refused()
    {
        foreach (var (kind, interlaced) in new[] { (2, false), (6, false), (2, true) })
        {
            var (file, _) = PngMaker.Make(kind, 8, interlaced, 30, 20, false, new(3));
            file[file.Length - 12 - 5] ^= 1; // the last byte before the checksum of the part and the end
            Assert.False(Picture.TryLoad(PngMaker.Repair(file), out _, out _), $"{kind} {interlaced}");
        }
    }

    [Fact]
    public void A_JPEG_without_what_it_takes_to_show_it_is_refused()
    {
        var file = File("plain.jpg");
        int Find(byte marker)
        {
            for (var at = 2; ; at += 2 + (file[at + 2] << 8 | file[at + 3])) if (file[at + 1] == marker) return at;
        }

        byte[] Without(byte marker)
        {
            var result = file.ToList();
            for (var at = 2; result[at + 1] != 0xDA;)
            {
                var size = 2 + (result[at + 2] << 8 | result[at + 3]);
                if (result[at + 1] == marker) result.RemoveRange(at, size);
                else at += size;
            }
            return [.. result];
        }

        var scan = Find(0xDA);
        byte[] Changed(int at, byte value) => [.. file[..(scan + at)], value, .. file[(scan + at + 1)..]];
        Assert.True(Picture.TryLoad(file, out _, out _));
        Assert.False(Picture.TryLoad(Without(0xC4), out _, out _));
        Assert.False(Picture.TryLoad(Without(0xDB), out _, out _));
        Assert.False(Picture.TryLoad(Changed(4, 0), out _, out _)); // no colours in the scan
        Assert.False(Picture.TryLoad(Changed(4, 4), out _, out _)); // more than there are
        Assert.False(Picture.TryLoad(Changed(5, 99), out _, out _)); // one that the picture does not have
        Assert.False(Picture.TryLoad([.. file[..(scan + 2 + (file[scan + 2] << 8 | file[scan + 3]))], 0xFF, 0xD9], out _, out _)); // nothing after the header of the scan
    }
}
