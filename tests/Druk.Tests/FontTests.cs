using System.Buffers.Binary;
using System.Text;
using Druk.Fonts;

namespace Druk.Tests;

public class FontTests
{
    private const string Sample = "AVAW Ty. Zażółć gęślą jaźń ½ „a”";

    private static byte[] Liberation(string name)
    {
        using var stream = typeof(Fonts.Liberation).Assembly.GetManifestResourceStream(name)!;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    [Fact]
    public void The_twelve_fonts_say_who_they_are()
    {
        foreach (var (family, name) in new[] { (Fonts.Liberation.Sans, "LiberationSans"), (Fonts.Liberation.Serif, "LiberationSerif"), (Fonts.Liberation.Mono, "LiberationMono") })
            foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                var font = family.Pick(bold, italic)!;
                Assert.StartsWith(name, font.Name);
                Assert.Equal((bold, italic), (font.IsBold, font.IsItalic));
                Assert.All("ĄĆĘŁŃÓŚŹŻąćęłńóśźż€§".EnumerateRunes(), rune => Assert.True(font.Has(rune)));
            }
    }

    [Fact]
    public void A_part_of_a_font_is_a_font()
    {
        var font = Fonts.Liberation.Serif.Regular;
        var glyphs = Sample.EnumerateRunes().Select(rune => font.Glyph(rune.Value)).ToArray();
        var part = font.Subset(glyphs);
        Assert.InRange(part.Length, 1000, 20_000);
        // It has no table of characters, because a PDF does not need one, so it is not one Druk would take; the tables it has are enough to look inside.
        Assert.False(Font.TryLoad(part, out _, out var problem));
        Assert.Contains("cmap", problem);
        uint sum = 0;
        for (var i = 0; i < part.Length; i += 4) sum += BinaryPrimitives.ReadUInt32BigEndian(part.AsSpan(i));
        Assert.Equal(0xB1B0AFBA, sum);
    }

    [Theory]
    [InlineData("OTTO", "PostScript")]
    [InlineData("ttcf", "collections")]
    [InlineData("wOFF", "Web fonts")]
    [InlineData("wOF2", "Web fonts")]
    [InlineData("%PDF", "Not a TrueType")]
    public void Other_kinds_of_font_are_refused_by_name(string start, string expected)
    {
        Assert.False(Font.TryLoad([.. Encoding.ASCII.GetBytes(start), .. new byte[100]], out _, out var problem));
        Assert.Contains(expected, problem);
        Assert.Throws<InvalidDataException>(() => Font.Load(Encoding.ASCII.GetBytes(start)));
    }

    [Fact]
    public void A_font_that_forbids_embedding_is_refused()
    {
        var data = Liberation("LiberationSans-Regular");
        for (var i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4)); i++)
            if (data.AsSpan(12 + 16 * i, 4).SequenceEqual("OS/2"u8)) data[BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(12 + 16 * i + 8)) + 9] = 2;
        Assert.False(Font.TryLoad(data, out _, out var problem));
        Assert.Contains("licence", problem);
    }

    [Fact]
    public void A_damaged_font_prints_or_is_refused()
    {
        var whole = Liberation("LiberationSans-Regular");
        var tables = Enumerable.Range(0, BinaryPrimitives.ReadUInt16BigEndian(whole.AsSpan(4))).Select(i => (Start: BinaryPrimitives.ReadInt32BigEndian(whole.AsSpan(12 + 16 * i + 8)), Length: BinaryPrimitives.ReadInt32BigEndian(whole.AsSpan(12 + 16 * i + 12)))).ToArray();
        var printed = 0;
        Parallel.For(0, 1500, seed =>
        {
            var random = new Random(seed);
            var data = whole.ToArray();
            if (seed % 10 == 0) data = data[..random.Next(data.Length)];
            else
                for (var i = random.Next(1, 30); i > 0; i--)
                {
                    // Most of a font is outlines, so aim at a table first and near its start, where the numbers that matter are.
                    var (start, length) = random.Next(6) == 0 ? (0, 12 + 16 * tables.Length) : tables[random.Next(tables.Length)];
                    data[start + random.Next(random.Next(2) == 0 ? Math.Min(length, 64) : length)] = (byte)random.Next(256);
                }
            if (!Font.TryLoad(data, out var font, out _)) return;
            if (new Document { Font = new(font), Body = [new Paragraph(Sample), new Table(Width.Auto) { HeaderStyle = new(), Header = [new(Sample)] }] }.ToPdf(new() { Replacement = ' ' }) is PdfResult.Done) Interlocked.Increment(ref printed);
        });
        Assert.InRange(printed, 50, 1490);
    }

    [Fact]
    public void A_font_can_serve_many_documents_at_once()
    {
        var expected = Printing.Document(Sample).Print().Bytes;
        Parallel.For(0, 200, _ => Assert.Equal(expected, Printing.Document(Sample).Print().Bytes));
    }
}
