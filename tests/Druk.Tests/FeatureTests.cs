using Druk.Pdf;
using static Druk.Tests.OtfMaker;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Other shapes of letters and digits, which a font keeps in GSUB.</summary>
public class FeatureTests
{
    // The number of a glyph is its place here, from 1. Each has a width of its own, so that the width tells which one was printed.
    private const string Letters = "abfi012 -", Others = "ABFI\uE000\uE001\uE002\uE003\uE004\uE005"; // small capitals, wide digits, a slashed zero, and the ligatures ff, ffi and fi

    private static int Width(char letter) => 300 + 10 * (Letters + Others).IndexOf(letter);

    private static int Place(char letter) => (Letters + Others).IndexOf(letter) + 1;

    private static byte[] Table(Action<ByteWriter> write)
    {
        var table = new ByteWriter();
        write(table);
        return table.ToArray();
    }

    /// <summary>A table with places of parts that follow it.</summary>
    private static byte[] Parts(byte[] head, params byte[][] parts) => Table(table =>
    {
        table.Bytes(head).U16(parts.Length);
        var at = head.Length + 2 + 2 * parts.Length;
        foreach (var part in parts)
        {
            table.U16(at);
            at += part.Length;
        }
        foreach (var part in parts) table.Bytes(part);
    });

    private static byte[] Coverage(string letters, bool ranges = false) => Table(table =>
    {
        table.U16(ranges ? 2 : 1).U16(letters.Length);
        foreach (var (index, letter) in letters.OrderBy(Place).Index())
            if (ranges) table.U16(Place(letter)).U16(Place(letter)).U16(index);
            else table.U16(Place(letter));
    });

    private static byte[] Lookup(int kind, byte[] table) => Parts(Table(head => head.U16(kind).U16(0)), table);

    /// <summary>One glyph for another, written the way of the format.</summary>
    private static byte[] Single(string from, string to, int format) => Table(table =>
    {
        var length = format == 1 ? 6 : 6 + 2 * from.Length;
        table.U16(format).U16(length);
        if (format == 1) table.U16(Place(to[0]) - Place(from[0]));
        else
        {
            table.U16(from.Length);
            foreach (var letter in to) table.U16(Place(letter));
        }
        table.Bytes(Coverage(from, ranges: format == 1));
    });

    private static byte[] Shapes(bool far = false)
    {
        var small = Single("abfi", "ABFI", 2);
        var digits = Single("012", "\uE000\uE001\uE002"[..3], 1);
        var zero = Table(table => table.U16(1).U16(14).U16(1).U16(8).U16(2).U16(Place('\uE003')).U16(Place('0')).Bytes(Coverage("0"))); // the first of two
        var joined = Joined(("ffi", '\uE004'), ("fi", '\uE005'));
        return Shapes([Lookup(1, small), Lookup(1, digits), Lookup(3, zero), far ? Lookup(7, [0, 1, 0, 4, 0, 0, 0, 8, .. joined]) : Lookup(4, joined)], ("liga", 3), ("smcp", 0), ("tnum", 1), ("zero", 2));
    }

    /// <summary>Ligatures that begin with the same letter.</summary>
    private static byte[] Joined(params (string Letters, char Glyph)[] ligatures)
    {
        var set = Parts([], [.. ligatures.Select(one => Table(table =>
        {
            table.U16(Place(one.Glyph)).U16(one.Letters.Length);
            foreach (var letter in one.Letters[1..]) table.U16(Place(letter));
        }))]);
        return Table(table => table.U16(1).U16(8 + set.Length).U16(1).U16(8).Bytes(set).Bytes(Coverage(ligatures[0].Letters[..1])));
    }

    private static byte[] Shapes(byte[][] lookups, params (string, int)[] features)
    {
        var list = Table(table =>
        {
            table.U16(features.Length);
            foreach (var (index, (tag, _)) in features.Index()) table.Text(tag).U16(2 + 6 * features.Length + 6 * index);
            foreach (var (_, lookup) in features) table.U16(0).U16(1).U16(lookup);
        });
        var scripts = Table(table =>
        {
            table.U16(1).Text("latn").U16(8).U16(4).U16(0).U16(0).U16(0xFFFF).U16(features.Length);
            for (var i = 0; i < features.Length; i++) table.U16(i);
        });
        var all = Parts([], lookups);
        return Table(table => table.U16(1).U16(0).U16(10).U16(10 + scripts.Length).U16(10 + scripts.Length + list.Length).Bytes(scripts).Bytes(list).Bytes(all));
    }

    private static byte[] Make(byte[] shapes) => OtfMaker.Make([.. (Letters + Others).Select(letter => new Glyph(letter, Width(letter), "0 hmoveto 200 300 -200 hlineto endchar"))], tables: ("GSUB", shapes));

    private static Document Text(Font font, string text, FontFeatures features, TextStyle? style = null) =>
        Document(new Paragraph(text) { Style = (style ?? new()) with { Features = features, Font = new(font) } }) with { Page = new() { Width = 2000, Height = 100, Margins = 10 } };

    /// <summary>What is printed, as the letters whose widths come out.</summary>
    private static double Wide(string glyphs) => glyphs.Sum(Width) * 10 / 1000.0;

    [Theory]
    [InlineData("ab f", FontFeatures.None, "ab f")]
    [InlineData("ab f", FontFeatures.SmallCapitals, "AB F")]
    [InlineData("2010", FontFeatures.TabularFigures, "\uE002\uE000\uE001\uE000")]
    [InlineData("a0", FontFeatures.SlashedZero, "a\uE003")]
    [InlineData("ffia fia ffa if", FontFeatures.Ligatures, "\uE004a \uE005a ffa if")]
    [InlineData("fif-i", FontFeatures.Ligatures | FontFeatures.TabularFigures, "\uE005f-i")]
    [InlineData("fi1", FontFeatures.Ligatures | FontFeatures.SmallCapitals | FontFeatures.TabularFigures, "FI\uE001")]
    public void Other_shapes_are_printed(string text, FontFeatures features, string glyphs)
    {
        foreach (var far in new[] { false, true })
        {
            var file = Text(Font.Load(Make(Shapes(far))), text, features).Read();
            var piece = Assert.Single(file.Text(1));
            Assert.Equal(text, piece.Text); // copied, it is what was written
            Assert.Equal(Wide(glyphs), piece.Width, 0.01);
        }
    }

    /// <summary>As in Lato, where fi comes before tf: every lookup goes over all the letters before the next one does, so tfi is t and fi.</summary>
    [Theory]
    [InlineData("afi af", "a\uE005 \uE004")]
    [InlineData("affi", "\uE004\uE005")]
    [InlineData("fiaf", "\uE005\uE004")]
    public void The_lookup_that_comes_first_takes_its_letters_first(string text, string glyphs)
    {
        var font = Font.Load(Make(Shapes([Lookup(4, Joined(("fi", '\uE005'))), Lookup(4, Joined(("af", '\uE004')))], ("liga", 0), ("liga", 1))));
        Assert.Equal(Wide(glyphs), Assert.Single(Text(font, text, FontFeatures.Ligatures).Read().Text(1)).Width, 0.01);
    }

    /// <summary>Of several that fit, the font has put first the one it wants.</summary>
    [Fact]
    public void The_ligature_that_comes_first_is_taken_and_not_the_longest()
    {
        double Across(string text, params (string, char)[] ligatures) => Assert.Single(Text(Font.Load(Make(Shapes([Lookup(4, Joined(ligatures))], ("liga", 0)))), text, FontFeatures.Ligatures).Read().Text(1)).Width;
        Assert.Equal(Wide("\uE003i"), Across("ffi", ("ff", '\uE003'), ("ffi", '\uE004')), 0.01);
        Assert.Equal(Wide("\uE004"), Across("ffi", ("ffi", '\uE004'), ("ff", '\uE003')), 0.01);
        Assert.Equal(Wide("\uE003i"), Across("ffi", ("ffib", '\uE004'), ("ff", '\uE003'), ("ff", '\uE005')), 0.01);
    }

    [Fact]
    public void Many_ligatures_take_no_time()
    {
        // One of eight letters, named half a million times.
        var one = Table(table => table.U16(Place('\uE004')).U16(8).Bytes(Table(rest => { foreach (var letter in "aaaaaab") rest.U16(Place(letter)); })));
        var set = Table(table =>
        {
            table.U16(30_000);
            for (var i = 0; i < 30_000; i++) table.U16(60_002);
            table.Bytes(one);
        });
        var subtable = Table(table => table.U16(1).U16(8).U16(1).U16(14).Bytes(Coverage("a")).Bytes(set));
        var shapes = Shapes([Table(table =>
        {
            table.U16(4).U16(0).U16(9);
            for (var i = 0; i < 9; i++) table.U16(6 + 2 * 9);
            table.Bytes(subtable);
        })], ("liga", 0));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var text = Document(new Paragraph(string.Concat(Enumerable.Repeat("aaaaaaaaab ", 1000))) { Style = new() { Features = FontFeatures.Ligatures, Font = new(Font.Load(Make(shapes))) } });
        Assert.IsType<PdfResult.Done>(text.ToPdf());
        Assert.True(clock.Elapsed < Patience(8), clock.Elapsed.ToString());

        // And lists of them that are all the same one.
        var lists = Enumerable.Range(0, 501).Select(i => ("liga", i)).ToArray();
        var font = Font.Load(Make(Shapes([.. lists.Select(_ => Lookup(4, Joined(("fi", '\uE005'))))], lists)));
        Assert.Contains("over 500 lists", Assert.IsType<PdfResult.Rejected>(Text(font, "fi", FontFeatures.Ligatures).ToPdf()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void No_ligature_where_a_word_may_be_divided_or_letters_stand_apart()
    {
        var font = Font.Load(Make(Shapes()));
        double Across(string text, TextStyle? style = null) => Text(font, text, FontFeatures.Ligatures, style).Read().Text(1).Sum(piece => piece.Width);
        Assert.Equal(Wide("\uE005"), Across("fi"), 0.01);
        Assert.Equal(Wide("fi"), Across("f\u00ADi"), 0.01);
        Assert.Equal(Wide("fi"), Across("f\u200Ci"), 0.01); // a character that is there to keep them apart
        Assert.Equal(Wide("a\uE005a"), Across("afia", new() { Hyphenation = Hyphenation.Load("a1f") }), 0.01);
        Assert.Equal(Wide("afia"), Across("afia", new() { Hyphenation = Hyphenation.Load("f1i") }), 0.01);
        Assert.Equal(Wide("fi") + 1, Across("fi", new() { LetterSpacing = 1 }), 1.01);
        Assert.Equal(Wide("fi"), Text(font, "f", FontFeatures.Ligatures).Read().Text(1)[0].Width + Text(font, "i", FontFeatures.Ligatures).Read().Text(1)[0].Width, 0.01);
    }

    [Fact]
    public void Shapes_a_font_does_not_have_are_refused()
    {
        var font = Font.Load(Make(Shapes()));
        string? Refused(string text, FontFeatures features, Font? other = null) => Text(other ?? font, text, features).ToPdf() is PdfResult.Rejected { Reason: DocumentRejection.MissingFont } refused ? refused.Message : null;
        Assert.Contains("OldStyleFigures", Refused("1", FontFeatures.OldStyleFigures));
        Assert.Null(Refused("a", FontFeatures.OldStyleFigures)); // there is no digit
        Assert.Contains("small capital for 'a'", Refused("a", FontFeatures.SmallCapitals, Fonts.Liberation.Sans.Regular));
        Assert.Null(Refused("A1.", FontFeatures.SmallCapitals, Fonts.Liberation.Sans.Regular));
        Assert.Null(Refused("0123456789", FontFeatures.TabularFigures, Fonts.Liberation.Sans.Regular)); // they are all as wide anyway
        Assert.Null(Refused("1", (FontFeatures)1024));
        // Everything comes from around like the rest of the look, and none is also something to say.
        var quiet = (Document(new Paragraph("0", new Text("0", new() { Features = FontFeatures.None }))) with { Style = new() { Features = FontFeatures.SlashedZero, Font = new(font) } }).Read();
        Assert.Equal([Wide("\uE003"), Wide("0")], quiet.Text(1).Select(piece => piece.Width), (one, other) => Math.Abs(one - other) < 0.01);
    }

    [Fact]
    public void Damaged_shapes_print_or_are_refused()
    {
        var shapes = Shapes();
        var refused = 0;
        Parallel.For(0, 4000, seed =>
        {
            var random = new Random(seed);
            var damaged = shapes.ToArray();
            for (var i = random.Next(1, 4); i > 0; i--) damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            if (random.Next(5) == 0) damaged = damaged[..random.Next(damaged.Length)];
            if (!Font.TryLoad(Make(damaged), out var font, out _)) return;
            var result = Text(font, "ffi fi ab 012", (FontFeatures)63).ToPdf();
            if (result is PdfResult.Rejected { Reason: DocumentRejection.DamagedFont }) Interlocked.Increment(ref refused);
            else if (result is PdfResult.Rejected other) Assert.Equal(DocumentRejection.MissingFont, other.Reason);
        });
        Assert.True(refused > 300, $"{refused}");
    }
}
