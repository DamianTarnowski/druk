using System.IO.Compression;
using System.Text;
using Druk.Pdf;

namespace Druk.Tests;

/// <summary>The judge is zlib inside .NET: it has to unpack everything back to what it was.</summary>
public class DeflateTests
{
    private static byte[] Unpack(byte[] packed)
    {
        using var result = new MemoryStream();
        using (var stream = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress)) stream.CopyTo(result);
        return result.ToArray();
    }

    private static void Check(byte[] data, string what)
    {
        var packed = Deflate.Zlib(data);
        Assert.True(Unpack(packed).AsSpan().SequenceEqual(data), what);
        Assert.True(packed.Length <= data.Length + 11 + 5 * (data.Length / 24_576 + 1), $"{what}: {data.Length} bytes grew to {packed.Length}");
    }

    [Fact]
    public void Every_short_length_comes_back()
    {
        var random = new Random(1);
        for (var length = 0; length <= 600; length++)
        {
            var data = new byte[length];
            Check(data, $"zeros {length}");
            random.NextBytes(data);
            Check(data, $"noise {length}");
            for (var i = 0; i < length; i++) data[i] = (byte)(i % 3);
            Check(data, $"period of three {length}");
        }
    }

    [Theory]
    [InlineData(32_766)]
    [InlineData(32_767)]
    [InlineData(32_768)]
    [InlineData(32_769)]
    [InlineData(33_000)]
    public void Repeats_at_the_edge_of_the_window_come_back(int distance)
    {
        var data = new byte[distance * 2 + 500];
        new Random(distance).NextBytes(data.AsSpan(0, distance));
        for (var i = distance; i < data.Length; i++) data[i] = data[i - distance];
        Check(data, $"distance {distance}");
    }

    [Fact]
    public void Random_mixtures_of_noise_and_repeats_come_back()
    {
        var random = new Random(7);
        Parallel.ForEach(Enumerable.Range(0, 120).Select(_ => (Seed: random.Next(), Length: random.Next(1, 200_000), Letters: random.Next(1, 257))).ToArray(), one =>
        {
            var own = new Random(one.Seed);
            var data = new byte[one.Length];
            for (var at = 0; at < data.Length;)
            {
                var run = Math.Min(own.Next(1, 700), data.Length - at);
                if (at > 0 && own.Next(3) > 0)
                {
                    var back = own.Next(1, Math.Min(at, 40_000) + 1);
                    for (var i = 0; i < run; i++) data[at + i] = data[at + i - back];
                }
                else for (var i = 0; i < run; i++) data[at + i] = (byte)own.Next(one.Letters);
                at += run;
            }
            Check(data, $"seed {one.Seed}");
        });
    }

    [Fact]
    public void Unequal_letters_that_would_need_codes_over_the_limit_come_back()
    {
        // Uses that grow like Fibonacci numbers give the deepest Huffman tree there is.
        var data = new List<byte>();
        for (int i = 0, a = 1, b = 1; i < 22; i++, (a, b) = (b, a + b)) data.AddRange(Enumerable.Repeat((byte)(i * 11), a));
        var array = data.ToArray();
        new Random(3).Shuffle(array);
        Check(array, "Fibonacci");
    }

    [Fact]
    public void Text_packs_about_as_well_as_with_zlib()
    {
        var text = new StringBuilder();
        var random = new Random(5);
        for (var i = 0; i < 20_000; i++) text.Append(random.Next(100_000)).Append(' ').Append(random.Next(800)).Append(" 0 0 1 re f\n");
        var data = Encoding.ASCII.GetBytes(text.ToString());
        using var judge = new MemoryStream();
        using (var stream = new ZLibStream(judge, CompressionLevel.Optimal)) stream.Write(data);
        Assert.InRange(Deflate.Zlib(data).Length, 1, (int)(judge.ToArray().Length * 1.03));
    }

    [Fact]
    public void Checksum_is_the_one_from_the_standard() => Assert.Equal(0x11E60398u, Deflate.Adler("Wikipedia"u8));
}
