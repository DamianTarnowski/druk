using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Druk.Fonts;
using Druk.Pdf;
using static Druk.Tests.Printing;

namespace Druk.Tests;

public class FontTests
{
    private const string Sample = "AVAW Ty. Zażółć gęślą jaźń ½ „a”";

    internal static byte[] Liberation(string name)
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
    [InlineData("OTTO", "'head'")]
    [InlineData("ttcf", "cut short")]
    [InlineData("wOFF", "Web fonts")]
    [InlineData("wOF2", "Web fonts")]
    [InlineData("%PDF", "Not a TrueType or OpenType")]
    public void Other_kinds_of_font_are_refused_by_name(string start, string expected)
    {
        Assert.False(Font.TryLoad([.. Encoding.ASCII.GetBytes(start), .. new byte[100]], out _, out var problem));
        Assert.Contains(expected, problem);
        Assert.Throws<InvalidDataException>(() => Font.Load(Encoding.ASCII.GetBytes(start)));
    }

    /// <summary>Several fonts in one file. Tables that are the same are there once.</summary>
    internal static byte[] Collected(params byte[][] fonts)
    {
        var (head, body) = (new ByteWriter(), new ByteWriter());
        var room = 12 + 4 * fonts.Length + fonts.Sum(font => 12 + 16 * BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4)));
        head.Bytes("ttcf"u8);
        head.U32(0x00010000);
        head.U32((uint)fonts.Length);
        var place = 12 + 4 * fonts.Length;
        foreach (var font in fonts)
        {
            head.U32((uint)place);
            place += 12 + 16 * BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        }
        var known = new Dictionary<string, int>();
        foreach (var font in fonts)
        {
            head.Bytes(font.AsSpan(0, 12));
            for (var i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4)); i++)
            {
                var record = font.AsSpan(12 + 16 * i, 16);
                var table = font.AsSpan(BinaryPrimitives.ReadInt32BigEndian(record[8..]), BinaryPrimitives.ReadInt32BigEndian(record[12..]));
                var sum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(table));
                if (known.TryAdd(sum, room + body.Length)) body.Bytes(table);
                head.Bytes(record[..8]);
                head.U32((uint)known[sum]);
                head.U32((uint)table.Length);
            }
        }
        return [.. head.ToArray(), .. body.ToArray()];
    }

    [Fact]
    public void One_font_of_a_collection_is_the_same_as_in_a_file_of_its_own()
    {
        string[] names = ["LiberationSans", "LiberationSans-Bold", "LiberationMono-Italic"];
        byte[][] files = [Liberation("LiberationSans-Regular"), Liberation("LiberationSans-Bold"), Liberation("LiberationMono-Italic")];
        var collection = Collected(files);
        Assert.Equal(names, Font.NamesIn(collection));
        foreach (var (name, file) in names.Zip(files))
        {
            Assert.Equal([name], Font.NamesIn(file));
            var (alone, among) = (Font.Load(file), Font.Load(collection, name));
            Assert.Equal((alone.Name, alone.IsBold, alone.IsItalic), (among.Name, among.IsBold, among.IsItalic));
            Assert.Equal((Document("Zażółć gęślą jaźń") with { Font = new(alone) }).Print().Bytes, (Document("Zażółć gęślą jaźń") with { Font = new(among) }).Print().Bytes);
            Assert.Equal(Font.Load(file, name).Name, name);
        }
        Assert.False(Font.TryLoad(collection, out _, out var problem));
        Assert.Equal("There are 3 fonts in the file. Choose one of them by its name: LiberationSans, LiberationSans-Bold, LiberationMono-Italic.", problem);
        Assert.False(Font.TryLoad(collection, "Arial", out _, out problem));
        Assert.StartsWith("There is no font 'Arial' in the file. There is: LiberationSans,", problem);
        Assert.False(Font.TryLoad(files[0], "Arial", out _, out problem));
        Assert.Throws<InvalidDataException>(() => Font.Load(collection));
        // One alone needs no name, and two of the same name are told apart.
        Assert.Equal("LiberationSans", Font.Load(Collected(files[0])).Name);
        Assert.Equal(["LiberationSans", "LiberationSans#2"], Font.NamesIn(Collected(files[0], files[0])));
        Assert.Equal("LiberationSans", Font.Load(Collected(files[0], files[0]), "LiberationSans#2").Name);
        // A damaged table of names does not hide the other fonts.
        var damaged = Collected(files);
        var second = BinaryPrimitives.ReadInt32BigEndian(damaged.AsSpan(16));
        for (var i = second + 12; ; i += 16)
        {
            if (!damaged.AsSpan(i).StartsWith("name"u8)) continue;
            BinaryPrimitives.WriteInt32BigEndian(damaged.AsSpan(i + 12), 10);
            break;
        }
        Assert.Equal(["LiberationSans", "Font", "LiberationMono-Italic"], Font.NamesIn(damaged));
        Assert.Empty(Font.NamesIn("nothing like a font"u8));
        Assert.Empty(Font.NamesIn([]));
    }

    [Fact]
    public void Damaged_collections_are_refused()
    {
        var whole = Collected(Liberation("LiberationSans-Regular"), Liberation("LiberationSans-Bold"));
        var random = new Random(5);
        for (var i = 0; i < 300; i++)
        {
            var file = whole.ToArray();
            for (var k = random.Next(1, 4); k > 0; k--) file[random.Next(i % 2 == 0 ? 20 : 700)] = (byte)random.Next(256);
            if (i % 5 == 0) file = file[..random.Next(file.Length)];
            foreach (var name in Font.NamesIn(file).Append("LiberationSans").Take(5))
                if (!Font.TryLoad(file, name, out _, out var problem)) Assert.NotEmpty(problem);
            Font.TryLoad(file, out _, out _);
        }
        // Many fonts whose names all lie in the same long table.
        var many = new byte[2_000_000];
        "ttcf"u8.CopyTo(many);
        BinaryPrimitives.WriteInt32BigEndian(many.AsSpan(8), 256);
        for (var i = 0; i < 256; i++) BinaryPrimitives.WriteInt32BigEndian(many.AsSpan(12 + 4 * i), 2000);
        BinaryPrimitives.WriteUInt16BigEndian(many.AsSpan(2004), 65_535);
        for (var i = 0; i < 65_535; i++) many.AsSpan(2012 + 16 * i, 16).Fill(1);
        var last = many.AsSpan(2012 + 16 * 65_534, 16);
        "name"u8.CopyTo(last);
        BinaryPrimitives.WriteInt32BigEndian(last[8..], 1_100_000);
        BinaryPrimitives.WriteInt32BigEndian(last[12..], 900_000);
        BinaryPrimitives.WriteUInt16BigEndian(many.AsSpan(1_100_002), 65_535);
        BinaryPrimitives.WriteUInt16BigEndian(many.AsSpan(1_100_004), 0);
        for (var i = 0; i < 10_000; i++) (many[1_100_006 + 12 * i + 7], many[1_100_006 + 12 * i + 9]) = (6, 200);
        var clock = Stopwatch.StartNew();
        Assert.Equal(256, Font.NamesIn(many).Count);
        Assert.True(clock.Elapsed < Patience(20), clock.Elapsed.ToString());
        BinaryPrimitives.WriteInt32BigEndian(many.AsSpan(8), 257);
        Assert.Empty(Font.NamesIn(many));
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

    [Theory]
    [InlineData(1)] // no part of the font alone
    [InlineData(2)] // only pictures of the letters
    public void A_font_that_forbids_what_Druk_does_with_it_is_refused(byte rights)
    {
        var data = Liberation("LiberationSans-Regular");
        for (var i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4)); i++)
            if (data.AsSpan(12 + 16 * i, 4).SequenceEqual("OS/2"u8)) data[BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(12 + 16 * i + 8)) + 8] = rights;
        Assert.False(Font.TryLoad(data, out _, out var problem));
        Assert.Contains("a part of it", problem);
    }

    [Fact]
    public void A_font_keeps_its_own_copy_of_the_file()
    {
        var data = Liberation("LiberationSans-Regular");
        var font = Font.Load(data);
        Array.Clear(data);
        Assert.Equal(Printing.Document(Sample).Print().Bytes, (Printing.Document(Sample) with { Font = new(font) }).Print().Bytes);
    }

    [Theory]
    [InlineData("latn", 4, 0, true)] // the first advance
    [InlineData("latn", 0, 4, true)] // the second
    [InlineData("DFLT", 4, 0, true)]
    [InlineData("cyrl", 4, 0, false)] // for another script
    public void Kerning_belongs_to_a_script_and_to_either_glyph(string script, int first, int second, bool counts)
    {
        var plain = Liberation("LiberationSans-Regular");
        var font = Font.Load(plain);
        ushort a = font.Glyph('A'), v = font.Glyph('V'), cyrillic = font.Glyph('А');
        // One pair in a list of pairs: A and V 200 units closer. The Cyrillic А has a glyph of its own.
        byte[] Pair(ushort left) => Table(table => table.U16(1).U16(18).U16(first).U16(second).U16(1).U16(12).U16(1).U16(v).U16(65_536 - 200).U16(1).U16(1).U16(left));
        double Width(ushort left, string text) => (Printing.Document(text) with { Font = new(Font.Load(With(plain, "GPOS", Kerns(1, 1, 1, Lookup(1, Pair(left)), script)))) }).Read().Text(1) is [var piece] ? piece.Width : 0;
        var full = (font.Advance(a) + font.Advance(v)) * 10.0 / font.UnitsPerEm;
        Assert.Equal(counts ? full - 200 * 10.0 / font.UnitsPerEm : full, Width(a, "AVi") - font.Advance(font.Glyph('i')) * 10.0 / font.UnitsPerEm, 0.03);
        if (script == "cyrl" && cyrillic != a) Assert.NotEqual(0, Width(cyrillic, "АV"));
    }

    [Fact]
    public void An_outline_with_no_contours_is_a_space() =>
        (Printing.Document("A") with { Font = new(OneOutline(Liberation("LiberationSans-Regular"), new byte[10], "A")) }).Print();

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
            if (new Document { Font = new(font), Body = [new Paragraph(Sample), new Table(Width.Auto) { HeaderStyle = new(), Header = [new(Sample)] }] }.ToPdf(new() { Replacement = new(' ') }) is PdfResult.Done) Interlocked.Increment(ref printed);
        });
        Assert.InRange(printed, 50, 1490);
    }

    /// <summary>The font with one table changed for another, or only made shorter.</summary>
    private static byte[] With(byte[] font, string tag, byte[]? table = null, int? length = null)
    {
        var data = table is null ? [.. font] : (byte[])[.. font, .. table];
        for (var i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4)); i++)
        {
            var record = data.AsSpan(12 + 16 * i, 16);
            if (!record[..4].SequenceEqual(Encoding.ASCII.GetBytes(tag.PadRight(4)))) continue;
            if (table is not null) BinaryPrimitives.WriteInt32BigEndian(record[8..], font.Length);
            BinaryPrimitives.WriteInt32BigEndian(record[12..], length ?? table!.Length);
            return data;
        }
        throw new ArgumentException(tag);
    }

    private static byte[] Table(Action<ByteWriter> write)
    {
        var table = new ByteWriter(1024);
        write(table);
        return table.ToArray();
    }

    /// <summary>A GPOS table with these scripts, features of a script, lookups of a feature, and one lookup.</summary>
    internal static byte[] Kerns(int scripts, int features, int lookups, byte[] lookup, string script = "latn") => Table(table =>
    {
        int feature = 10 + 2 + 6 * scripts + 4 + 6 + 2 * features, list = feature + 8 + 4 + 2 * lookups;
        table.U32(0x00010000).U16(10).U16(feature).U16(list).U16(scripts);
        for (var i = 0; i < scripts; i++) table.Text(script).U16(2 + 6 * scripts);
        table.U16(4).U16(0).U16(0).U16(0xFFFF).U16(features);
        for (var i = 0; i < features; i++) table.U16(0);
        table.U16(1).Text("kern").U16(8).U16(0).U16(lookups);
        for (var i = 0; i < lookups; i++) table.U16(i);
        table.U16(lookups);
        for (var i = 0; i < lookups; i++) table.U16(2 + 2 * lookups);
        table.Bytes(lookup);
    });

    internal static byte[] Lookup(int subtables, byte[] subtable) => Table(table =>
    {
        table.U16(2).U16(0).U16(subtables);
        for (var i = 0; i < subtables; i++) table.U16(6 + 2 * subtables);
        table.Bytes(subtable);
    });

    /// <summary>One letter of eight megabytes, nearly all of them for nothing, and others that are each made of it 255 times.</summary>
    [Fact]
    public void Letters_are_put_together_without_copying_their_parts()
    {
        var font = Liberation("LiberationSans-Regular");
        var count = Font.Load(font).GlyphCount;
        var (outlines, places) = (new Druk.Pdf.ByteWriter(9_000_000), new Druk.Pdf.ByteWriter());
        outlines.U16(1).U16(0).U16(0).U16(9).U16(9).U16(2).U16(0).Bytes([0x37, 0x37, 0x37, 1, 2, 3, 1, 2, 3]);
        outlines.Take(8_000_000 - outlines.Length).Clear();
        places.U32(0);
        for (var glyph = 1; glyph <= count; glyph++)
        {
            places.U32((uint)outlines.Length);
            if (glyph == count) break;
            outlines.U16(-1).U16(0).U16(0).U16(9).U16(9);
            for (var i = 0; i < 255; i++) outlines.U16(i < 254 ? 0x22 : 2).U16(0).U16(0);
        }
        font = With(With(font, "glyf", outlines.ToArray()), "loca", places.ToArray());
        for (var i = 0; i < font[5]; i++)
            if (font.AsSpan(12 + 16 * i, 4).SequenceEqual("head"u8)) font[BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(12 + 16 * i + 8)) + 51] = 1; // places of four bytes
        var reader = new Typography.GlyphReader(Font.Load(font));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (ushort glyph = 1; glyph <= 60; glyph++) Assert.Equal(255, reader.Outline(glyph).Count(step => step.Kind == StepKind.Move));
        Assert.True(clock.Elapsed < Printing.Patience(3), clock.Elapsed.ToString());
    }

    [Fact]
    public void Small_fonts_that_ask_for_endless_work_are_refused_quickly()
    {
        var font = Liberation("LiberationSans-Regular");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var hostile in new[] { Kerns(4000, 4000, 4000, Lookup(1, new byte[20])), Kerns(1, 1, 5000, Lookup(5000, new byte[20])) })
        {
            Assert.InRange(hostile.Length, 10_000, 65_000);
            Assert.False(Font.TryLoad(With(font, "GPOS", hostile), out _, out var problem));
            Assert.Contains("far too many", problem);
        }
        // Every one of these names is the same 65,000 letters, too long to be a name.
        var names = Table(table =>
        {
            table.U16(0).U16(65_535).U16(6 + 12);
            for (var i = 0; i < 65_535; i++) table.U16(1).U16(0).U16(0).U16(6).U16(65_535).U16(0);
        });
        Assert.True(Font.TryLoad(With(font, "name", names), out var unnamed, out _));
        Assert.Equal("Font", unnamed.Name);
        Assert.True(clock.Elapsed < Printing.Patience(5), clock.Elapsed.ToString());
    }

    [Fact]
    public void Kerning_beyond_the_end_of_its_table_is_damage()
    {
        var plain = Liberation("LiberationSans-Regular");
        var letter = Font.Load(plain).Glyph('A');
        // Class 8192 of 16384 with 32 bytes for each pair: 2 to the 32nd, which in 32 bits is 0 again.
        var pairs = Table(table => table.U16(2).U16(16).U16(0xFF).U16(0xFF).U16(22).U16(30).U16(16_384).U16(16_384)
            .U16(1).U16(1).U16(letter).U16(1).U16(letter).U16(1).U16(8192).U16(1).U16(0).U16(0).U16(0));
        var font = Font.Load(With(plain, "GPOS", Kerns(1, 1, 1, Lookup(1, pairs))));
        Assert.Equal(DocumentRejection.DamagedFont, (Printing.Document("AV") with { Font = new(font) }).Refuse());
    }

    [Fact]
    public void An_outline_may_end_with_the_last_byte_and_a_header_may_not_be_cut()
    {
        var plain = Liberation("LiberationSans-Regular");
        Assert.False(Font.TryLoad(With(plain, "head", length: 52), out _, out var problem));
        Assert.Contains("head", problem);

        // One point at 0, 0, described by a single byte.
        var font = OneOutline(plain, [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x30], "A");
        (Printing.Document("A") with { Font = new(font) }).Print();
    }

    [Fact]
    public void One_large_outline_under_very_many_characters_does_not_take_all_memory()
    {
        var points = new byte[14 + 20_001 * 5];
        (points[1], points[10], points[11]) = (1, 20_000 >> 8, 20_000 & 255);
        var characters = string.Concat(Enumerable.Range(0x4E00, 800).Select(value => (char)value));
        var font = OneOutline(Liberation("LiberationSans-Regular"), points, characters);
        Assert.Equal(DocumentRejection.DamagedFont, (Printing.Document(characters) with { Font = new(font) }).Refuse());
    }

    /// <summary>A font in which all these characters look the same.</summary>
    internal static Font OneOutline(byte[] font, byte[] outline, string characters)
    {
        const int Glyph = 5;
        var count = Font.Load(font).GlyphCount;
        var places = Table(table =>
        {
            for (var i = 0; i <= count; i++) table.U32(i <= Glyph ? 0 : (uint)outline.Length);
        });
        var map = Table(table =>
        {
            table.U16(0).U16(1).U16(0).U16(4).U32(12).U16(12).U16(0).U32((uint)(16 + 12 * characters.Length)).U32(0).U32((uint)characters.Length);
            foreach (var ch in characters) table.U32(ch).U32(ch).U32(Glyph);
        });
        var changed = With(With(With(font, "glyf", outline), "loca", places), "cmap", map);
        for (var i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(changed.AsSpan(4)); i++)
            if (changed.AsSpan(12 + 16 * i, 4).SequenceEqual("head"u8)) changed[BinaryPrimitives.ReadInt32BigEndian(changed.AsSpan(12 + 16 * i + 8)) + 51] = 1; // four bytes for every place
        return Font.Load(changed);
    }

    [Fact]
    public void A_font_can_serve_many_documents_at_once()
    {
        var expected = Printing.Document(Sample).Print().Bytes;
        Parallel.For(0, 200, _ => Assert.Equal(expected, Printing.Document(Sample).Print().Bytes));
    }
}
