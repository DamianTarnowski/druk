using System.Text;
using Druk.Fonts;
using Druk.Typography;
using static Druk.Tests.OtfMaker;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Fonts with PostScript outlines (.otf).</summary>
public class OutlineTests
{
    private const string Letter = "10 20 rmoveto 100 hlineto 300 vlineto -100 hlineto endchar";

    /// <summary>The outline of the letter A as it will stand in a file.</summary>
    private static byte[] Written(string outline, int width = 700, string[]? shared = null, string[]? own = null, int names = 0, params Glyph[] others) =>
        Part(Font.Load(Make([new('A', width, outline), .. others], shared, [own ?? []], names: names)), "A").Outline(1).ToArray();

    private static CompactFont Part(Font font, string text)
    {
        var part = font.Subset([.. text.Select(letter => font.Glyph(letter))]);
        return new(new(part, 0, part.Length), text.Length + 1, font.UnitsPerEm);
    }

    private static PdfResult Print(byte[] file, string text = "A") => (Document(text) with { Font = new(Font.Load(file)) }).ToPdf();

    [Theory]
    [InlineData("10 20 rmoveto 5 hlineto endchar", "10 20 rmoveto 5 hlineto endchar")]
    [InlineData("-100 10 20 rmoveto 5 hlineto endchar", "10 20 rmoveto 5 hlineto endchar")] // a width in front of the first operator, any of them
    [InlineData("-100 10 hmoveto 5 hlineto endchar", "10 hmoveto 5 hlineto endchar")]
    [InlineData("-100 10 vmoveto 5 hlineto endchar", "10 vmoveto 5 hlineto endchar")]
    [InlineData("-100 endchar", "endchar")]
    [InlineData("-100 0 20 hstem 0 20 30 40 vstem 10 hmoveto 5 hlineto endchar", "10 hmoveto 5 hlineto endchar")] // hints
    [InlineData("0 20 hstem 10 hmoveto 5 hlineto dotsection 6 vlineto endchar", "10 hmoveto 5 hlineto 6 vlineto endchar")]
    [InlineData("-100 0 20 hstemhm 0 20 30 40 hintmask #E0 10 hmoveto 5 hlineto hintmask #0E 3 vlineto endchar", "10 hmoveto 5 hlineto 3 vlineto endchar")]
    [InlineData("1 1 1 1 1 1 1 1 hstemhm 1 1 1 1 1 1 1 1 1 1 cntrmask #0E0E hintmask #0E0E 10 hmoveto 5 hlineto endchar", "10 hmoveto 5 hlineto endchar")] // nine hints take two bytes
    [InlineData("-100 hintmask 10 hmoveto 5 hlineto endchar", "10 hmoveto 5 hlineto endchar")]
    [InlineData("10 0 rmoveto 0 7 rmoveto 5 hlineto", "10 hmoveto 7 vmoveto 5 hlineto endchar")] // no end
    [InlineData("5 hlineto endchar", "0 hmoveto 5 hlineto endchar")] // no beginning
    [InlineData("0.5 -1.25 rmoveto 200.0 -2000 32000 -107 108 1131 1132 -1131 rlineto endchar", "0.5 -1.25 rmoveto 200 -2000 32000 -107 108 1131 1132 -1131 rlineto endchar")]
    public void An_outline_keeps_what_draws(string outline, string expected) => Assert.Equal(Code(expected), Written(outline, 500)); // 500 is the width of the empty box too, so it is not mentioned

    [Theory]
    [InlineData(700, "0 -200 rmoveto 700 0 0 1000 -700 0 rlineto endchar")]
    [InlineData(300, "300 0 -200 rmoveto 300 0 0 1000 -300 0 rlineto endchar")]
    public void A_letter_that_is_drawn_otherwise_leaves_a_box(int width, string expected)
    {
        var font = Font.Load(Make([new('A', width, Letter)]));
        Assert.Equal((800, -200), (font.Ascender, font.Descender));
        var part = font.Subset([font.Glyph('A')], _ => true);
        Assert.Equal(Code(expected), new CompactFont(new(part, 0, part.Length), 2, font.UnitsPerEm).Outline(1).ToArray());
    }

    [Fact]
    public void Widths_are_those_the_text_was_set_with()
    {
        // The outline says 600 - 100 or, with no word about it, 333; the table of widths says 300.
        Assert.Equal(Code("300 endchar"), Written("-100 endchar", 300));
        Assert.Equal(Code("300 endchar"), Written("endchar", 300));
        Assert.Equal(DocumentRejection.DamagedFont, Assert.IsType<PdfResult.Rejected>(Print(Make([new('A', 40_000, "endchar"), new('B', 7, "endchar"), new('C', 7, "endchar")]), "ABC")).Reason);
    }

    [Fact]
    public void Shared_pieces_are_put_where_they_are_called_for()
    {
        // A piece may bring the width, take its numbers from outside, call another one, and end the glyph.
        string[] shared = ["5 hlineto -107 callsubr return", "9 vlineto endchar"], own = ["6 vlineto", "-100 10 hmoveto return", "hlineto -106 callgsubr"];
        Assert.Equal(Code("10 hmoveto 5 hlineto 6 vlineto 8 hlineto 9 vlineto endchar"), Written("-106 callsubr -107 callgsubr 8 -105 callsubr 1 hlineto", 500, shared, own));
        // The more pieces there are, the further from zero their numbers start.
        string[] Many(int count) => [.. Enumerable.Repeat("return", count - 1), "7 hlineto return"];
        Assert.Equal(Code("0 hmoveto 7 hlineto endchar"), Written($"{1239 - 1131} callsubr endchar", 500, own: Many(1240)));
        Assert.Equal(Code("0 hmoveto 7 hlineto endchar"), Written($"{33_899 - 32_768} callgsubr endchar", 500, shared: Many(33_900)));
    }

    [Theory]
    [InlineData("1 2 3 4 rlineto", 4, 6)]
    [InlineData("1 2 4 hlineto", 5, 2)]
    [InlineData("1 2 4 vlineto", 2, 5)]
    [InlineData("1 2 4 8 16 32 rrcurveto", 21, 42)]
    [InlineData("1 2 4 8 16 32 64 128 rcurveline", 85, 170)]
    [InlineData("1 2 4 8 16 32 64 128 rlinecurve", 85, 170)]
    [InlineData("1 2 4 8 hhcurveto", 11, 4)]
    [InlineData("1 2 4 8 16 hhcurveto", 22, 9)]
    [InlineData("1 2 4 8 vvcurveto", 2, 13)]
    [InlineData("1 2 4 8 16 vvcurveto", 5, 26)]
    [InlineData("1 2 4 8 hvcurveto", 3, 12)]
    [InlineData("1 2 4 8 16 hvcurveto", 19, 12)]
    [InlineData("1 2 4 8 16 32 64 128 hvcurveto", 163, 92)]
    [InlineData("1 2 4 8 16 32 64 128 256 hvcurveto", 163, 348)]
    [InlineData("1 2 4 8 vhcurveto", 10, 5)]
    [InlineData("1 2 4 8 16 vhcurveto", 10, 21)]
    [InlineData("1 2 4 8 16 32 64 128 vhcurveto", 58, 197)]
    [InlineData("1 2 4 8 16 32 64 128 256 vhcurveto", 314, 197)]
    [InlineData("1 2 4 8 16 32 64 hflex", 123, 0)]
    [InlineData("1 2 4 8 16 32 64 128 256 512 1024 2048 50 flex", 1365, 2730)]
    [InlineData("1 2 4 8 16 32 64 128 256 hflex1", 373, 0)]
    [InlineData("1 2 4 8 16 32 64 128 256 512 1024 flex1", 0, 1706)]
    [InlineData("100 2 4 8 16 32 64 -128 256 5 1024 flex1", 1464, 0)]
    public void A_letter_with_an_accent_is_drawn_as_one_outline(string way, int x, int y)
    {
        // 65 and 194 are A and the acute accent in the Standard Encoding. The accent starts where the pen has been left, so each operator has to leave it in the right place.
        var made = Font.Load(Make([new('Á', 500, "-100 30 40 65 194 endchar"), new('A', 500, $"1 2 rmoveto {way} endchar"), new('´', 200, "100 200 rmoveto 5 hlineto endchar")]));
        var (across, up) = (30 + 100 - 1 - x, 40 + 200 - 2 - y);
        var move = up == 0 ? FormattableString.Invariant($"{across} hmoveto") : across == 0 ? FormattableString.Invariant($"{up} vmoveto") : FormattableString.Invariant($"{across} {up} rmoveto");
        Assert.Equal(Encoding.Latin1.GetString(Code($"1 2 rmoveto {way} {move} 5 hlineto endchar")), Encoding.Latin1.GetString(Part(made, "Á").Outline(1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Names_of_glyphs_are_found_however_they_are_listed(int names)
    {
        Glyph[] others = [new('B', 500, "7 hmoveto 5 vlineto endchar"), new('C', 500, "8 hmoveto 5 hlineto endchar"), new('´', 200, "100 200 rmoveto 5 hlineto endchar")];
        Assert.Equal(Code("8 hmoveto 5 hlineto 117 240 rmoveto 5 hlineto endchar"), Written("30 40 67 194 endchar", 500, names: names, others: others));
    }

    [Theory]
    [InlineData("1 2 3 rlineto endchar")]
    [InlineData("rlineto endchar")]
    [InlineData("1 2 3 4 5 rrcurveto endchar")]
    [InlineData("1 2 3 4 5 6 hvcurveto endchar")]
    [InlineData("1 2 3 4 rmoveto endchar")]
    [InlineData("1 hmoveto 1 2 rmoveto 1 2 3 rmoveto endchar")]
    [InlineData("1 hmoveto 2 endchar")]
    [InlineData("1 hmoveto 1 2 3 hstem endchar")]
    [InlineData("1 2 3 endchar")]
    [InlineData("callsubr endchar")]
    [InlineData("5 callsubr endchar")]
    [InlineData("-107.5 callsubr endchar")]
    [InlineData("-108 callsubr endchar")]
    [InlineData("-106 callgsubr endchar")]
    [InlineData("-107 callsubr endchar")] // calls itself
    [InlineData("1 2 hstem hintmask")]
    [InlineData("1 2 hstem hintmask #0E")] // one bit is one byte, and then nothing is left; what follows is cut off below
    [InlineData("0 0 65 65 endchar")] // built from itself
    [InlineData("0 0 66 65 endchar")] // no such glyph
    [InlineData("0 0 65.5 65 endchar")]
    [InlineData("0 0 999 65 endchar")]
    [InlineData("1 2 hlineto unknown endchar")]
    [InlineData("1 2 blend endchar")]
    [InlineData("1 #1C00")]
    [InlineData("1 #0C")]
    [InlineData("1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 hlineto endchar")]
    public void A_damaged_outline_is_refused_or_drawn(string outline)
    {
        var file = Make([new('A', 700, outline)], own: [["-107 callsubr"]]);
        if (outline.EndsWith("#0E", StringComparison.Ordinal)) Assert.IsType<PdfResult.Done>(Print(file));
        else Assert.Equal(DocumentRejection.DamagedFont, Assert.IsType<PdfResult.Rejected>(Print(file)).Reason);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("div")]
    [InlineData("random")]
    public void Outlines_that_compute_are_refused_by_name(string operation) =>
        Assert.Contains("computes", Assert.IsType<PdfResult.Rejected>(Print(Make([new('A', 700, $"6 2 {operation} hmoveto endchar")]))).Message);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Each_part_of_a_font_has_pieces_of_its_own(bool ranges)
    {
        var letters = "AABBCCABC".Select((part, i) => new Glyph((char)('a' + i), 500, "9 hmoveto -107 callsubr endchar", part - 'A')).ToArray();
        var font = Font.Load(Make(letters, own: [["1 hlineto"], ["2 hlineto"], ["3 hlineto"]], numbered: true, ranges: ranges));
        var part = Part(font, "abcdefghi");
        for (var i = 0; i < 9; i++) Assert.Equal(Code($"9 hmoveto {"112233123"[i]} hlineto endchar"), part.Outline((ushort)(i + 1)));
        letters[3] = letters[3] with { Part = 3 };
        Assert.Equal(DocumentRejection.DamagedFont, Assert.IsType<PdfResult.Rejected>(Print(Make(letters, own: [["1 hlineto"], ["2 hlineto"], ["3 hlineto"]], numbered: true, ranges: ranges), "abcd")).Reason);
    }

    [Fact]
    public void Outlines_have_to_be_in_the_units_of_the_font()
    {
        Font.Load(Make([new('A', 700, Letter)], unitsPerEm: 2048));
        Font.Load(Make([new('A', 700, Letter)], unitsPerEm: 1000, top: Bytes(table => Matrix(table, "001"))));
        Assert.Contains("scales", Problem(Make([new('A', 700, Letter)], unitsPerEm: 1000, top: Bytes(table => Matrix(table, "002")))));
        Assert.Contains("Type 1", Problem(Make([new('A', 700, Letter)], top: [140, 12, 6])));
        Assert.Contains("fewer outlines", Problem(Make([new('A', 700, Letter)], tables: [("maxp", Bytes(table => table.U32(0x00005000).U16(3))), ("hmtx", new byte[12])])));
        Assert.Contains("Variable", Problem(With("CFF2")));
        Assert.Contains("'glyf'", Problem(With("CFFx")));

        static byte[] With(string tag)
        {
            var file = Make([new('A', 700, Letter)]);
            Encoding.ASCII.GetBytes(tag).CopyTo(file.AsSpan(file.AsSpan().IndexOf("CFF "u8)));
            return file;
        }
    }

    private static string Problem(byte[] file)
    {
        Assert.False(Font.TryLoad(file, out _, out var problem));
        return problem;
    }

    [Fact]
    public void Text_in_such_a_font_is_text()
    {
        var kerning = FontTests.Kerns(1, 1, 1, FontTests.Lookup(1, Bytes(table => table.U16(1).U16(18).U16(4).U16(0).U16(1).U16(12).U16(1).U16(2).U16(65_536 - 200).U16(1).U16(1).U16(1))));
        var font = Font.Load(Make([new('A', 700, Letter), new('V', 600, Letter), new('Ż', 650, Letter)], tables: ("GPOS", kerning)));
        // The accent is typed apart from its letter, and what the font does not have comes from the next one.
        var file = (Document("AVZ\u0307 ą") with { Font = new(font), Fallback = [Liberation.Sans] }).Read();
        Assert.Equal(["AVŻ ą"], file.Lines(1));
        Assert.Equal(700 + 600 + 650 - 200, file.Text(1)[0].Width * 100, 0.5);
        var objects = string.Concat(file.Numbers.Select(file.Object));
        Assert.Contains("/FontFile3", objects);
        Assert.Contains("/Subtype /CIDFontType0C", objects);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(objects, "/CIDToGIDMap")); // only for the TrueType one
    }

    [Fact]
    public void Small_fonts_that_ask_for_endless_work_are_refused()
    {
        // Each piece calls the next one a thousand times, and the last draws nothing at all. Without a limit this test would not end.
        string[] deep = [.. Enumerable.Range(0, 9).Select(i => string.Join(' ', Enumerable.Repeat(FormattableString.Invariant($"{i + 1 - 107} callsubr"), 1000))), "return"];
        Assert.Contains("too much work", Assert.IsType<PdfResult.Rejected>(Print(Make([new('A', 700, "-107 callsubr endchar")], own: [deep]))).Message);
        // Here it draws.
        deep[^1] = string.Join(' ', Enumerable.Repeat("1.5 1.5 rlineto", 5000));
        Assert.Contains("64 MB", Assert.IsType<PdfResult.Rejected>(Print(Make([new('A', 700, "-107 callsubr endchar")], own: [deep]))).Message);
    }

    /// <summary>A few letters and all that can be in outlines: hints, pieces of both kinds, a letter with an accent.</summary>
    internal static Font Capitals(bool numbered) => Font.Load(CapitalsFile(numbered));

    internal static byte[] CapitalsFile(bool numbered)
    {
        Glyph[] letters =
        [
            new('I', 260, "-340 80 100 vstem 80 hmoveto -107 callsubr endchar", 0),
            new('L', 520, "80 hmoveto 400 90 -300 610 -100 hlineto endchar", 1),
            new('T', 560, "0 100 230 100 vstemhm hintmask #C0 230 hmoveto 100 610 200 90 -500 -90 200 hlineto endchar", 1),
            new('V', 640, "270 hmoveto 100 hlineto 250 700 rlineto -105 hlineto -195 -570 -195 570 rlineto -105 hlineto endchar"),
            new('A', 640, "20 hmoveto 105 hlineto 70 200 rlineto 250 hlineto 70 -200 rlineto 105 hlineto -250 700 rlineto -100 hlineto -45 -410 rmoveto 95 280 95 -280 rlineto endchar"),
            new('O', 740, "-107 callgsubr endchar", 1),
            new('N', 700, "80 hmoveto 100 540 hlineto 320 -540 rlineto 120 700 -100 -540 hlineto -320 540 rlineto -120 hlineto endchar"),
            new('´', 300, "100 740 rmoveto 80 hlineto 90 130 rlineto -110 hlineto endchar"),
            new(' ', 280, "endchar"),
            new('Ó', 740, numbered ? "-107 callgsubr -60 660 rmoveto 80 hlineto 90 130 rlineto -110 hlineto endchar" : "210 0 79 194 endchar"),
        ];
        // A ring, and a stem that both parts have.
        string[] ring = ["370 -10 rmoveto 180 140 160 200 200 -140 160 -180 -180 -140 -160 -200 -200 140 -160 180 hvcurveto 90 vmoveto -120 -80 110 160 160 80 110 120 120 80 -110 -160 -160 -80 -110 -120 hvcurveto return"];
        return Make(letters, ring, numbered ? [["100 700 -100 hlineto"], []] : [["100 700 -100 hlineto"]], numbered, numbered ? 1024 : 1000, ranges: true, names: 2,
            top: numbered ? Bytes(table => Matrix(table, "0009765625")) : null);
    }

    [Fact]
    public void A_damaged_font_prints_or_is_refused()
    {
        byte[][] fonts = [CapitalsFile(false), CapitalsFile(true)];
        int printed = 0, loaded = 0;
        Parallel.For(0, 6000, seed =>
        {
            var random = new Random(seed);
            var whole = fonts[seed % 2];
            var data = whole.ToArray();
            var outlines = whole.AsSpan().LastIndexOf("Made"u8) - 13; // the table with the outlines is the last one
            if (seed % 20 == 0) data = data[..random.Next(data.Length)];
            else
                for (var i = random.Next(1, 8); i > 0; i--)
                    data[random.Next(8) == 0 ? random.Next(data.Length) : random.Next(outlines, data.Length)] = random.Next(3) == 0 ? (byte)random.Next(256) : (byte)(whole[random.Next(outlines, data.Length)] + random.Next(-1, 2));
            if (!Font.TryLoad(data, out var font, out _)) return;
            Interlocked.Increment(ref loaded);
            if (new Document { Font = new(font), Body = [new Paragraph("LOT VIA NÓ")] }.ToPdf(new() { Replacement = new(' ') }) is PdfResult.Done) Interlocked.Increment(ref printed);
        });
        Assert.InRange(loaded, 1000, 5900);
        Assert.InRange(printed, 500, loaded - 100);
    }
}
