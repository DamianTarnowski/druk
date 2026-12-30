using System.Globalization;
using System.Text;
using System.Text.Json;
using Druk.Codes;
using Druk.Fonts;
using Druk.Pdf;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>
/// Writes what outside programs judge in eng/judge.py. Runs only with DRUK_JUDGE set to a folder. DRUK_FONTS and DRUK_PICTURES may name folders with more
/// fonts (.ttf) and pictures (.png, .jpg).
/// </summary>
public class JudgeFiles
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("DRUK_JUDGE") ?? "";

    private static string In(string name)
    {
        Assert.SkipWhen(Folder.Length == 0, "DRUK_JUDGE is not set.");
        var folder = Path.Combine(Folder, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static IEnumerable<string> Given(string variable, params string[] kinds) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } folder ? Directory.EnumerateFiles(folder).Where(path => kinds.Contains(Path.GetExtension(path))).Order(StringComparer.Ordinal) : [];

    [Fact]
    public void Samples()
    {
        var folder = In("samples");
        foreach (var (name, document) in FileTests.Samples())
            foreach (var standard in Enum.GetValues<PdfStandard>()) File.WriteAllBytes(Path.Combine(folder, $"{name}-{standard}.pdf"), document.Print(new() { Standard = standard }).Bytes);
        File.WriteAllBytes(Path.Combine(folder, "srgb.icc"), SrgbProfile.Bytes);
    }

    [Fact]
    public void Text()
    {
        var folder = In("text");
        var characters = string.Concat(Enumerable.Range(0x21, 0x2FFF).Where(code => code is not (0xAD or 0x34F or 0x61C or 0x115F or 0x1160 or 0x17B4 or 0x17B5) && char.GetUnicodeCategory((char)code) is not (UnicodeCategory.Control or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Format
            or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark) && code is < 0x590 or > 0x8FF).Select(code => (char)code));
        foreach (var (family, name) in new[] { (Liberation.Sans, "sans"), (Liberation.Serif, "serif"), (Liberation.Mono, "mono") })
        {
            var known = characters.Where(ch => family.Regular.Has(new(ch))).Chunk(24).Select(part => new string(part)).ToArray();
            var document = Document([.. known.Select(line => (Block)line)]) with { Font = family };
            File.WriteAllBytes(Path.Combine(folder, $"{name}.pdf"), document.Print(new() { Standard = PdfStandard.PdfA2u }).Bytes);
            File.WriteAllText(Path.Combine(folder, $"{name}.txt"), string.Join('\n', known));
        }
    }

    [Fact]
    public void Kerning()
    {
        var folder = In("kerning");
        const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyzĄĆĘŁŃÓŚŹŻąćęłńóśźżÄÖÜßéèñ0123456789.,:;-–—()„”’\"'/?! ";
        foreach (var path in Given("DRUK_FONTS", ".ttf"))
        {
            var font = Font.Load(File.ReadAllBytes(path));
            var lines = new StringBuilder();
            foreach (var left in Letters)
                foreach (var right in Letters)
                    if (font.Glyph(left) != 0 && font.Glyph(right) != 0) lines.Append(CultureInfo.InvariantCulture, $"{(int)left} {(int)right} {font.Kern(font.Glyph(left), font.Glyph(right))}\n");
            File.WriteAllText(Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".txt"), lines.ToString());
            // The same letters printed, for looking into the part of the font that is in the file.
            var known = string.Concat(Letters.Where(letter => font.Glyph(letter) != 0));
            File.WriteAllBytes(Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".pdf"), (Document(known) with { Font = new(font) }).Print().Bytes);
        }
    }

    [Fact]
    public void Codes()
    {
        var folder = In("codes");
        var random = new Random(1);
        for (var version = 1; version <= 40; version++)
            foreach (var correction in Enum.GetValues<QrCorrection>())
            {
                // The longest text of each kind that still gives this version, or close to it.
                var text = ((version + (int)correction) % 3) switch
                {
                    0 => Longest(length => string.Concat(Enumerable.Range(0, length).Select(i => (char)('0' + i * 7 % 10)))),
                    1 => Longest(length => string.Concat(Enumerable.Range(0, length).Select(i => "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 $%*+-./:"[i * 11 % 45]))),
                    _ => Longest(length => string.Concat(Enumerable.Range(0, length).Select(i => "zażółć gęślą jaźń, https://"[i * 5 % 27]))),
                };
                var code = QrMatrix.Make(text, correction)!;
                Assert.Equal(version, code.Version);
                var rows = string.Join('\n', Enumerable.Range(0, code.Size).Select(y => string.Concat(Enumerable.Range(0, code.Size).Select(x => code[x, y] ? '1' : '0'))));
                File.WriteAllText(Path.Combine(folder, $"{version}-{correction}.txt"), JsonSerializer.Serialize(text) + "\n" + rows);

                string Longest(Func<int, string> make)
                {
                    int low = 1, high = 8000;
                    while (low < high)
                    {
                        var middle = (low + high + 1) / 2;
                        if (QrMatrix.Make(make(middle), correction) is { } found && found.Version <= version) low = middle;
                        else high = middle - 1;
                    }
                    return make(low - (random.Next(2) == 0 ? 1 : 0));
                }
            }
    }

    [Fact]
    public void Pictures()
    {
        var folder = In("pictures");
        var said = new StringBuilder();
        foreach (var path in Given("DRUK_PICTURES", ".png", ".jpg"))
        {
            var name = Path.GetFileName(path);
            if (!Picture.TryLoad(File.ReadAllBytes(path), out var picture, out var problem))
            {
                said.Append(name).Append('\t').Append(problem).Append('\n');
                continue;
            }
            said.Append(name).Append("\tfine\n");
            var page = new PageSetup { Width = picture.Width + 20, Height = picture.Height + 20, Margins = 10 };
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), (Document(new Image(picture) { Width = picture.Width }) with { Page = page }).Print(new() { Standard = PdfStandard.PdfA2b }).Bytes);
        }
        File.WriteAllText(Path.Combine(folder, "said.txt"), said.ToString());
    }
}
