using System.IO.Compression;
using System.Text;
using Druk.Pages;
using Druk.Pdf;

namespace Druk.Tests;

/// <summary>The lowest layer of Druk.Pages: packed data, objects and what drawing leaves open.</summary>
public class PagesFiltersTests
{
    internal static Work Work(long steps = 200_000_000) => new(steps, CancellationToken.None);

    [Fact]
    public void Data_packed_by_others_and_by_Druk_open_to_what_they_were()
    {
        var random = new Random(3);
        for (var i = 0; i < 300; i++)
        {
            var data = new byte[random.Next(0, i < 290 ? 3000 : 400_000)];
            var range = random.Next(1, 256);
            for (var j = 0; j < data.Length; j++) data[j] = j > 40 && random.Next(3) == 0 ? data[j - random.Next(1, 40)] : (byte)random.Next(range);
            foreach (var level in Enum.GetValues<CompressionLevel>())
            {
                using var packed = new MemoryStream();
                using (var stream = new ZLibStream(packed, level, leaveOpen: true)) stream.Write(data);
                Assert.Equal(data, Inflate.Zlib(packed.ToArray(), Work()));
            }
            Assert.Equal(data, Inflate.Zlib(Deflate.Zlib(data), Work()));
        }
    }

    [Fact]
    public void Of_damaged_data_there_is_what_comes_before_the_damage()
    {
        var data = Encoding.ASCII.GetBytes(string.Join(' ', Enumerable.Range(0, 20_000)));
        var packed = Deflate.Zlib(data);
        for (var cut = 0; cut < packed.Length; cut += 97)
        {
            var part = Inflate.Zlib(packed.AsSpan(0, cut), Work());
            Assert.Equal(data[..part.Length], part);
            Assert.True(part.Length >= cut - 1000);
        }
        var random = new Random(8);
        for (var i = 0; i < 3000; i++)
        {
            var broken = packed.ToArray();
            for (var j = random.Next(1, 5); j > 0; j--) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            Inflate.Zlib(broken, Work());
            random.NextBytes(broken.AsSpan(0, 200));
            Inflate.Zlib(broken.AsSpan(0, 200), Work());
        }
    }

    [Fact]
    public void Data_that_open_up_without_end_are_given_up()
    {
        var bomb = Deflate.Zlib(new byte[50_000_000]);
        Assert.Equal(PagesRejection.TooMuchWork, Assert.Throws<StoppedException>(() => Inflate.Zlib(bomb, Work(5_000_000))).Reason);
        var noughts = new byte[10_000_000];
        noughts.AsSpan().Fill((byte)'z'); // four bytes each
        Assert.Equal(PagesRejection.TooMuchWork, Assert.Throws<StoppedException>(() => Filters.Open("A85", noughts, null, Work(30_000_000))).Reason);
    }

    [Fact]
    public void Old_filters_work()
    {
        Assert.Equal("Man is d"u8.ToArray(), Open("ASCII85Decode", "9jqo^BlbD-~>"u8));
        Assert.Equal("Man is"u8.ToArray(), Open("A85", "9jq o^\nBla~>"u8));
        Assert.Equal(new byte[5], Open("A85", "z!!~>"u8));
        Assert.Equal([0x12, 0xAB, 0xC0], Open("ASCIIHexDecode", "12 aB\nc>"u8));
        Assert.Equal("aaaabc"u8.ToArray(), Open("RunLengthDecode", [253, (byte)'a', 1, (byte)'b', (byte)'c', 128, 7]));
        // The example of ISO 32000-1, 7.4.4.2.
        Assert.Equal([45, 45, 45, 45, 45, 65, 45, 45, 45, 66], Open("LZWDecode", [0x80, 0x0B, 0x60, 0x50, 0x22, 0x0C, 0x0C, 0x85, 0x01]));
        Assert.Null(Filters.Open("DCTDecode", [1], null, Work()));

        static byte[]? Open(string filter, ReadOnlySpan<byte> data) => Filters.Open(filter, data.ToArray(), null, Work());
    }

    [Fact]
    public void Lzw_opens_what_the_format_allows()
    {
        var random = new Random(4);
        foreach (var early in new[] { true, false })
            for (var i = 0; i < 60; i++)
            {
                var data = new byte[random.Next(1, 60_000)];
                for (var j = 0; j < data.Length; j++) data[j] = j > 4 && random.Next(4) != 0 ? data[j - 4] : (byte)random.Next(i + 1);
                var about = new Entries();
                about.Set("EarlyChange", Value.Of(early ? 1L : 0L));
                Assert.Equal(data, Filters.Open("LZWDecode", Lzw(data, early), about, Work()));
            }
    }

    /// <summary>Packs as a TIFF or PDF writer of old does.</summary>
    private static byte[] Lzw(byte[] data, bool early)
    {
        var output = new List<byte>();
        int bits = 0, count = 0, width = 9;
        var known = new Dictionary<(int, byte), int>();
        Put(256);
        int before = data[0], next = 258;
        foreach (var value in data.AsSpan(1))
        {
            if (known.TryGetValue((before, value), out var longer))
            {
                before = longer;
                continue;
            }
            Put(before);
            known[(before, value)] = next++;
            if (next == 4095)
            {
                Put(256);
                known.Clear();
                (next, width) = (258, 9);
            }
            else width = (next + (early ? 0 : -1)) switch { >= 2048 => 12, >= 1024 => 11, >= 512 => 10, _ => 9 };
            before = value;
        }
        Put(before);
        width = (next + 1 + (early ? 0 : -1)) switch { >= 2048 => 12, >= 1024 => 11, >= 512 => 10, _ => 9 };
        Put(257);
        if (count > 0) output.Add((byte)(bits << 8 - count));
        return [.. output];

        void Put(int code)
        {
            bits = bits << width | code;
            for (count += width; count >= 8; count -= 8) output.Add((byte)(bits >> count - 8));
            bits &= (1 << count) - 1;
        }
    }

    [Fact]
    public void Numbers_names_and_strings_are_read_as_they_are_meant()
    {
        Assert.Equal(-0.5, Read("-.5").AsNumber);
        Assert.Equal(4, Read("4.").AsNumber);
        Assert.Equal(17, Read("+17").AsInteger);
        Assert.Equal("a b", Read("/a#20b").AsName);
        Assert.Equal("a#zz", Read("/a#zz").AsName);
        Assert.Equal("(a)\n\\A\u0001"u8.ToArray(), Read("((a)\\n\\\\\\101\\1)").AsText);
        Assert.Equal("ab"u8.ToArray(), Read("(a\\\r\nb)").AsText);
        Assert.Equal([0xAB, 0xC0], Read("<A bC>").AsText);
        var array = Read("[1 2 R 3 0 R 4 5 6 0 R/a true null]").AsArray!;
        Assert.Equal([1, 3, -1, -1, 6, -1, -1, -1], array.Select(value => value.Target));
        var dictionary = Read("<</A 1/B 2 0 R/A<</C[]>>/D/E>>").AsDictionary!;
        Assert.Equal((3, 2), (dictionary.Count, dictionary["B"].Target));
        Assert.NotNull(dictionary["A"].AsDictionary);
        Assert.Equal(3, Read("<</A [1 2 3 endobj").AsDictionary!["A"].AsArray!.Count);
        Assert.Equal(40, Read("<<" + string.Concat(Enumerable.Range(0, 40).Select(i => $"/K{i} {i}")) + ">>").AsDictionary!.Count);
        Read(new string('[', 1_000_000));

        static Value Read(string text) => new Reader(Encoding.Latin1.GetBytes(text), 0, Work()).Next();
    }

    [Theory]
    [InlineData("q 1 0 0 1 5 5 cm Q", "", null)]
    [InlineData("q q Q (Q\\)Q) Tj <51> Tj /Q gs [(Q)] TJ % Q", "Q ", null)]
    [InlineData("Q q Q Q 5 w", "", "  q Q   5 w")]
    [InlineData("BT /P <</MCID 0>> BDC (a) Tj", "ET EMC ", null)]
    [InlineData("q (never closed", "Q ", "q ")]
    [InlineData("q BI /W 2 /H 1 /BPC 8 /CS /G ID  Q EI Q", "", null)]
    [InlineData("q BI /W 2 /H 1 /IM true ID x\nEI \0Q", "", null)]
    [InlineData("q BI /W 9 /H 9 /F /DCT ID x\nEI \0Q", "", null)]
    [InlineData("q BI /W 9 /H 9 /F /DCT ID \u0001Q EI\u0002 Q\nEI Q", "", null)]
    [InlineData("q [1 2", "Q ", "q ")]
    public void What_drawing_leaves_open_is_known(string drawing, string closing, string? mended)
    {
        var flow = Flow.Read(Encoding.Latin1.GetBytes(drawing), Work());
        Assert.Equal((closing, mended is not null, mended ?? drawing), (flow.Closing, flow.Mended, Encoding.Latin1.GetString(flow.Data)));
    }
}
