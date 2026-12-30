using System.Text;
using Druk.Pdf;
using Druk.Typography;

namespace Druk.Layout;

/// <summary>
/// One font in one document. Each character that is used gets its own number, even when two of them look the same, such as a space and a no-break space, so
/// text copied from the file is exactly the text that went in.
/// </summary>
internal sealed class FontUse(Font font, int index)
{
    private readonly ushort[] _common = new ushort[0x250]; // Latin letters with accents, looked up without a dictionary
    private readonly Dictionary<int, ushort> _others = [];
    private readonly List<ushort> _glyphs = [];
    private readonly List<int> _characters = [];
    private readonly List<double> _widths = [0];
    private readonly (ulong Pair, int Left, int Right)[] _pairs = new (ulong, int, int)[256]; // a new pair takes the place of another

    public Font Font => font;

    public int Index => index;

    public bool IsUsed => _glyphs.Count > 0;

    /// <summary>The number of a character in this document, from 1, or 0 when the font does not have it.</summary>
    public ushort Slot(int character)
    {
        if (character < _common.Length ? _common[character] is var known and not 0 : _others.TryGetValue(character, out known)) return known;
        var glyph = font.Glyph(character);
        return glyph == 0 ? (ushort)0 : Slot(character, glyph);
    }

    /// <summary>The number of the hyphen that divides a word, or 0. For those who hear the text it is a soft one, which says that the word goes on.</summary>
    public ushort Hyphen(bool soft) => !soft ? Slot('-') : _common[0xAD] is var known and not 0 ? known : font.Glyph('-') is var glyph and not 0 ? Slot(0xAD, glyph) : (ushort)0;

    /// <summary>A number for a character drawn with the glyph of another, as for spaces the font does not have.</summary>
    public ushort Slot(int character, ushort glyph)
    {
        if (_glyphs.Count == ushort.MaxValue - 1) throw new RefusedException(PdfRejection.TooLarge, "The document uses over 65,000 different characters.");
        _glyphs.Add(glyph);
        _characters.Add(character);
        _widths.Add(Math.Round(font.Advance(glyph) * 1000.0 / font.UnitsPerEm, 2));
        var slot = (ushort)_glyphs.Count;
        if (character < _common.Length) _common[character] = slot;
        else _others[character] = slot;
        return slot;
    }

    public ushort Glyph(ushort slot) => _glyphs[slot - 1];

    /// <summary>What <see cref="Font.Kern"/> says. The same pairs of letters come all the time, and it takes a while to find one in a font.</summary>
    public (int Left, int Right) Kern(Script script, ushort left, ushort right, ref ulong taken)
    {
        if (taken != 0) return font.Kern(script, left, right, ref taken);
        var pair = (ulong)script + 1 << 32 | (uint)left << 16 | right;
        ref var known = ref _pairs[(int)((uint)((left * 31 + right) * 0x9E3779B1u) >> 24)];
        if (known.Pair == pair) return (known.Left, known.Right);
        var found = font.Kern(script, left, right, ref taken);
        if (taken == 0) known = (pair, found.Left, found.Right);
        return found;
    }

    /// <summary>The character a number stands for.</summary>
    public Rune Character(ushort slot) => new(_characters[slot - 1]);

    /// <summary>Width in thousandths of the size, exactly as the file will say it.</summary>
    public double Width(ushort slot) => _widths[slot];

    public void Write(PdfFile file, int number)
    {
        double Scale(double units) => units * 1000 / font.UnitsPerEm;
        var program = font.Subset(_glyphs);
        // Six letters in front of the name mark a part of a font. They come from what the part holds.
        var hash = System.Security.Cryptography.SHA256.HashData(program);
        var name = string.Concat(hash.Take(6).Select(value => (char)('A' + value % 26))) + "+" + font.Name;
        var outlines = file.AddStream(font.IsCompact ? "/Subtype /CIDFontType0C" : $"/Length1 {program.Length}", program);
        var flags = 4 | (font.IsFixedPitch ? 1 : 0) | (font.IsItalic ? 64 : 0);
        var box = font.Box;
        var descriptor = file.Add($"<</Type /FontDescriptor /FontName /{name} /Flags {flags} /FontBBox [{N(Scale(box.Left))} {N(Scale(box.Bottom))} {N(Scale(box.Right))} {N(Scale(box.Top))}]" +
            $" /ItalicAngle {N(font.ItalicAngle)} /Ascent {N(Scale(font.Ascender))} /Descent {N(Scale(font.Descender))} /CapHeight {N(Scale(font.CapHeight))}" +
            $" /StemV {(font.IsBold ? 140 : 80)} /FontFile{(font.IsCompact ? 3 : 2)} {outlines} 0 R>>");
        var widths = string.Join(' ', _widths.Skip(1).Select(N));
        var descendant = file.Add($"<</Type /Font /Subtype /CIDFontType{(font.IsCompact ? 0 : 2)} /BaseFont /{name} /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>>" +
            $" /FontDescriptor {descriptor} 0 R /DW 0 /W [1 [{widths}]]{(font.IsCompact ? "" : " /CIDToGIDMap /Identity")}>>");
        var characters = file.AddStream("", Characters());
        file.Set(number, $"<</Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{descendant} 0 R] /ToUnicode {characters} 0 R>>");

        static string N(double value) => PdfFile.Number(value);
    }

    /// <summary>What each number means, for searching and copying.</summary>
    private byte[] Characters()
    {
        var map = new ByteWriter(4096);
        map.Text("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo <</Registry (Adobe) /Ordering (UCS) /Supplement 0>> def\n")
            .Text("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        for (var from = 0; from < _characters.Count; from += 100)
        {
            var count = Math.Min(100, _characters.Count - from);
            map.Int(count).Text(" beginbfchar\n");
            for (var i = from; i < from + count; i++)
            {
                map.Byte((byte)'<').Hex((ushort)(i + 1)).Text("> <");
                foreach (var unit in new Rune(_characters[i]).ToString()) map.Hex(unit);
                map.Text(">\n");
            }
            map.Text("endbfchar\n");
        }
        return map.Text("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToArray();
    }
}
