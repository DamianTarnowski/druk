using System.Text;
using System.Text.RegularExpressions;
using Druk.Fonts;
using Druk.Typography;

namespace Druk.Tests;

/// <summary>Characters that are pictures, such as emoji. The font is made by eng/make_colour.py.</summary>
public class ColourTests
{
    private const string Flag = "\U0001F1E6\U0001F1E7", Family = "\U0001F600\u200D\u2764\uFE0F", Brown = "\U0001F600\U0001F3FD", Key = "1\uFE0F\u20E3";

    private static readonly byte[] File = Read();
    private static readonly Font Colours = Font.Load(File);

    private static byte[] Read()
    {
        using var stream = typeof(ColourTests).Assembly.GetManifestResourceStream("colour.ttf")!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static Document With(params IReadOnlyList<Block> body) => new() { Font = Liberation.Sans, Fallback = [new(Colours)], Body = body };

    private static int Forms(PrintedFile file) => file.Numbers.Count(number => file.Object(number) is var text && text.Contains("/Subtype /Form") && !text.Contains("/Group"));

    [Fact]
    public void What_is_written_can_be_copied()
    {
        var text = $"Yes \U0001F600, no {Family} and {Flag}{Brown} or {Key} 1 © ❤.";
        Assert.Equal([text], With(text).Read().Lines(1));
    }

    [Theory]
    [InlineData(Flag, 1)]
    [InlineData(Family, 1)]
    [InlineData("\U0001F600\u200D\u2764", 1)] // the same without the sign that asks for a picture
    [InlineData(Brown, 1)]
    [InlineData(Key, 1)]
    [InlineData("\U0001F600\U0001F600\U0001F600", 1)] // one picture, three times
    [InlineData("\U0001F600\u2764", 2)]
    [InlineData("\U0001F600 \U0001F3FD", 1)] // the colour of a face that stands alone has no picture here
    [InlineData("1 ©", 0)]
    [InlineData("©\uFE0F", 0)]
    [InlineData("1\uFE0F", 0)] // a digit that stands in the font only for its key
    public void Characters_that_belong_together_are_one_picture(string text, int pictures) => Assert.Equal(pictures, Forms(With(text).Read()));

    [Fact]
    public void A_picture_is_in_the_file_once()
    {
        var one = With(Family).Print().Bytes.Length;
        var many = With(string.Join(' ', Enumerable.Repeat(Family, 500))).Print().Bytes.Length;
        Assert.True(many - one < 20 * 500, $"{one} {many}");
    }

    [Fact]
    public void Parts_can_have_the_colour_of_the_text()
    {
        var red = new TextStyle { Colour = new(200, 0, 0) };
        Assert.Equal(2, Forms(With(new Paragraph("\U0001F600", new Text(" \U0001F600", red))).Read()));
        Assert.Equal(1, Forms(With(new Paragraph("\U0001F30A", new Text(" \U0001F30A", red))).Read())); // this one has only its own
    }

    [Fact]
    public void Pale_text_has_pale_pictures()
    {
        var file = With(new Paragraph(new Text("\U0001F30A", new() { Colour = Colour.Black with { Opacity = 0.4 } }), "\U0001F30A")).Read();
        Assert.Equal(2, Forms(file));
        Assert.Contains(file.Numbers, number => file.Object(number).Contains("/ca .4"));
    }

    [Fact]
    public void Pictures_come_from_the_first_font_that_has_them()
    {
        const string Poland = "\U0001F1F5\U0001F1F1";
        var document = With($"{Poland} {Flag}") with { Fallback = [new(Colours), Noto.Emoji] };
        var file = document.Read();
        Assert.Equal([$"{Poland} {Flag}"], file.Lines(1));
        Assert.Contains("DrukColour", Assert.Single(file.Text(1), piece => piece.Text == Flag).Font);
        Assert.DoesNotContain("DrukColour", Assert.Single(file.Text(1), piece => piece.Text == Poland).Font);
    }

    [Fact]
    public void The_sign_for_a_picture_counts_once()
    {
        var many = new string('\uFE0F', 20_000);
        Assert.Equal(["\U0001F600\uFE0F a 1"], With($"\U0001F600{many} a 1{many}").Read().Lines(1));
    }

    [Theory]
    [InlineData(0x1F300, "colours that change around a point")]
    [InlineData(0x1F503, "a gradient that starts again")]
    [InlineData(0x1F573, "cut out of another")]
    public void What_is_not_known_is_refused(int character, string reason)
    {
        var no = Assert.IsType<PdfResult.Rejected>(With("Fine.", $"Not {char.ConvertFromUtf32(character)}.").ToPdf());
        Assert.Contains("DrukColour", no.Message);
        Assert.Contains(reason, no.Message);
    }

    [Theory]
    [InlineData("\U0001F600", "0.996 0.8 0.102", null)]
    [InlineData("\U0001F30A", null, "/ShadingType 2")]
    [InlineData("\U0001F310", null, "/ShadingType 3")]
    [InlineData("\U0001F308", null, "/BM /Multiply")]
    [InlineData("\U0001F32B", null, "/ca .3")]
    public void Each_paint_is_drawn(string character, string? operation, string? entry)
    {
        var file = With(character).Read();
        if (entry is not null) Assert.Contains(entry, string.Join("\n", file.Numbers.Select(file.Object)));
        if (operation is not null) Assert.Contains(file.Numbers, number => file.Object(number).Contains("/Subtype /Form") && Encoding.Latin1.GetString(file.Stream(number)) is var drawn && Regex.IsMatch(drawn, @"\d rg"));
    }

    [Theory]
    [InlineData(PdfStandard.PdfA2b)]
    [InlineData(PdfStandard.PdfA3a)]
    public void It_stands_in_files_to_keep(PdfStandard standard)
    {
        var document = With(new Heading(1, $"Good {Flag}"), $"And {Family}.") with { Title = "A", Language = "en" };
        var options = new PdfOptions { Standard = standard };
        Assert.Equal(document.Print(options).Bytes, document.Print(options).Bytes);
    }

    [Fact]
    public void It_stands_in_labels_and_tables()
    {
        var drawing = new Drawing(200, 40, new Shape.Label($"Up {Flag}", 10, 20));
        Assert.Equal(1, Forms(With(new Table(100, 100) { Rows = [new(Flag, "x")] }).Read()));
        var file = With(drawing).Read();
        Assert.Equal(2, file.Numbers.Count(number => file.Object(number).Contains("/Subtype /Form"))); // the drawing, and the flag in it
    }

    [Fact]
    public void Letters_can_stand_apart()
    {
        var wide = new TextStyle { LetterSpacing = 2, Underline = true };
        Assert.Equal([$"a{Flag}b{Family}"], With(new Paragraph(new Text($"a{Flag}b{Family}", wide)), new Paragraph(new Text(string.Concat(Enumerable.Repeat($"{Flag} {Family} ", 60)), wide)) { Align = Align.Justify }).Read().Lines(1).Take(1));
    }

    [Fact]
    public void Lines_divide_beside_pictures_and_not_in_them()
    {
        var narrow = With(string.Concat(Enumerable.Repeat(Family, 40))) with { Page = new() { Width = 120, Height = 400, Margins = 10 } };
        var lines = narrow.Read().Lines(1);
        Assert.True(lines.Count > 3);
        Assert.All(lines, line => Assert.Equal(0, line.Length % Family.Length));
    }

    [Fact]
    public void A_part_hangs_on_a_point_of_the_glyph_it_is_in()
    {
        // The points as fontTools works them out: the pair inside counts its own from nought.
        var steps = new GlyphReader(Colours).Outline(Colours.Glyph(0xE000));
        Assert.Equal([(100, 0), (900, 800), (1100, 600)], steps.Where(step => step.Kind == StepKind.Move).Select(step => ((int)step.End.X, (int)step.End.Y)));
    }

    [Fact]
    public void It_stands_on_a_page_of_SVG()
    {
        var page = Encoding.UTF8.GetString(Assert.IsType<SvgResult.Done>(With($"Up {Flag} \U0001F308").ToSvg()).Pages[0].Bytes);
        Assert.Contains($">{Flag}<", page);
        Assert.Contains("mix-blend-mode:multiply", page);
        Assert.Contains("isolation:isolate", page);
        Assert.Contains("linearGradient", page);
    }

    [Fact]
    public void Damage_is_told_and_never_takes_long()
    {
        var random = new Random(7);
        var tables = Enumerable.Range(0, File[5]).Select(i => (Start: At(12 + 16 * i + 8), Length: At(12 + 16 * i + 12), Name: Encoding.ASCII.GetString(File, 12 + 16 * i, 4))).Where(table => table.Name is "COLR" or "CPAL" or "GSUB").ToArray();
        int fine = 0, refused = 0;
        for (var i = 0; i < 8000; i++)
        {
            var file = File.ToArray();
            for (var j = random.Next(1, 4); j > 0; j--)
            {
                var (start, length, _) = tables[random.Next(tables.Length)];
                file[start + random.Next(length)] = (byte)(random.Next(3) switch { 0 => 0xFF, 1 => 0, _ => random.Next(256) });
            }
            if (!Font.TryLoad(file, out var font, out _)) continue;
            var document = With($"\U0001F600{Family}{Flag}{Key}", "\U0001F30A\U0001F310\U0001F643", "\U0001F501\U0001F32B\U0001F308❤") with { Fallback = [new(font)] };
            if (document.ToPdf() is PdfResult.Done) fine++;
            else refused++;
        }
        Assert.True(fine > 1000 && refused > 1000, $"{fine} {refused}");

        static int At(int place) => File[place] << 24 | File[place + 1] << 16 | File[place + 2] << 8 | File[place + 3];
    }
}
