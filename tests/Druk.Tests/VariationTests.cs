using System.Globalization;
using Druk.Fonts;
using Druk.Typography;

namespace Druk.Tests;

/// <summary>Fonts made of a variable font. What they have to be was worked out by fontTools and HarfBuzz; see eng/make_variable.py.</summary>
public class VariationTests
{
    private static readonly byte[] File = Resource("variable.ttf");

    private static byte[] Resource(string name)
    {
        using var stream = typeof(VariationTests).Assembly.GetManifestResourceStream(name)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static Font At(double weight, double width) => Font.Load(File).At(("wdth", width), ("wght", weight));

    [Fact]
    public void Letters_and_measures_are_those_of_fontTools()
    {
        var lines = System.Text.Encoding.ASCII.GetString(Resource("variable.txt")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(90, lines.Length);
        for (var line = 0; line < lines.Length; line += 9)
        {
            var said = lines[line].Split(' ').Select(one => double.Parse(one, CultureInfo.InvariantCulture)).ToArray();
            var font = At(said[0], said[1]);
            Assert.Equal((said[2], said[3], said[4], said[5]), (font.CapHeight, font.UnderlinePosition, font.UnderlineThickness, font.Glyph('$')));
            Assert.Equal((said[6], said[7], said[8], said[9]), (Kern('A', 'o'), Kern('o', 'A'), Kern('A', ' '), Kern('o', ' ')));
            var reader = new GlyphReader(font);
            for (ushort glyph = 0; glyph < 8; glyph++)
            {
                var parts = lines[line + 1 + glyph].Split(' ');
                Assert.Equal((parts[0], parts[1]), (font.Advance(glyph).ToString(CultureInfo.InvariantCulture), font.Bearing(glyph).ToString(CultureInfo.InvariantCulture)));
                Assert.Equal(string.Join(' ', parts[2..]), string.Join(' ', reader.Places(glyph).Select(place => FormattableString.Invariant($"{place.X},{place.Y}"))));
            }

            double Kern(char left, char right)
            {
                ulong taken = 0;
                var (one, two) = font.Kern(Script.Latin, font.Glyph(left), font.Glyph(right), ref taken);
                return one + two;
            }
        }
    }

    [Fact]
    public void Axes_and_names_are_those_of_the_font()
    {
        var font = Font.Load(File);
        Assert.Equal([new FontAxis("wght", "Weight", 100, 400, 900), new FontAxis("wdth", "Width", 75, 100, 125)], font.Axes);
        Assert.Equal(("DrukTest-Regular", "Druk Test", false), (font.Name, font.Family, font.IsBold));
        Assert.Equal(("DrukTest-Regular", "Druk Test", false), Names(font.At()));
        Assert.Equal(("DrukTest-SemiHeavy", "Druk Test Semi Heavy", false), Names(font.At(("wght", 650))));
        Assert.Equal(("DrukTest_712-5wght_80wdth", "Druk Test", true), Names(font.At(("wght", 712.5), ("wdth", 80))));
        Assert.Empty(font.At(("wght", 650)).Axes);
        Assert.Empty(Liberation.Sans.Regular.Axes);
        var family = FontFamily.Of(font, font);
        Assert.Equal((false, true, false, true), (family.Regular.IsBold, family.Bold!.IsBold, family.Italic!.IsBold, family.BoldItalic!.IsBold));

        static (string, string?, bool) Names(Font font) => (font.Name, font.Family, font.IsBold);
    }

    [Fact]
    public void What_the_font_does_not_have_is_told()
    {
        var font = Font.Load(File);
        Assert.Contains("goes from 100 to 900", Assert.Throws<ArgumentOutOfRangeException>(() => font.At(("wght", 901))).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => font.At(("wght", double.NaN)));
        Assert.Contains("It has: wght, wdth", Assert.Throws<ArgumentException>(() => font.At(("slnt", 1))).Message);
        Assert.Contains("not a variable font", Assert.Throws<ArgumentException>(() => Liberation.Sans.Regular.At(("wght", 700))).Message);
        Assert.Contains("not a variable font", Assert.Throws<ArgumentException>(() => font.At(("wght", 650)).At(("wght", 700))).Message);
    }

    [Fact]
    public void It_prints_as_any_other_font()
    {
        var document = new Document { Font = FontFamily.Of(Font.Load(File)), Title = "A", Body = [new Paragraph("Ao ó", new Text(" Ao$", TextStyle.Strong))] };
        var bytes = document.Print().Bytes;
        Assert.Equal(["Ao ó Ao$"], new PrintedFile(bytes).Lines(1));
        Assert.Equal(bytes, (document with { Font = FontFamily.Of(Font.Load(File)) }).Print().Bytes);
    }

    [Fact]
    public void Damage_is_told_and_never_takes_long()
    {
        var random = new Random(1);
        int fine = 0, refused = 0;
        for (var i = 0; i < 6000; i++)
        {
            var file = File.ToArray();
            for (var j = random.Next(1, 5); j > 0; j--) file[random.Next(12, file.Length)] = (byte)(random.Next(3) switch { 0 => 0xFF, 1 => 0, _ => random.Next(256) });
            if (random.Next(8) == 0) file = file[..random.Next(file.Length)];
            if (!Font.TryLoad(file, out var font, out _)) continue;
            try
            {
                var one = font.At([.. font.Axes.Take(2).Select(axis => (axis.Tag, axis.Least + random.NextDouble() * (axis.Most - axis.Least))).DistinctBy(place => place.Tag)]);
                _ = new Document { Font = new(one), Body = ["Ao ó $"] }.ToPdf();
                fine++;
            }
            catch (InvalidDataException)
            {
                refused++;
            }
        }
        Assert.True(fine > 1000 && refused > 100, $"{fine} {refused}");
    }
}
