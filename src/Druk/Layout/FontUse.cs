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
    private readonly List<int> _characters = []; // of a ligature the place of its letters, less than zero
    private readonly List<string> _ligatures = [];
    private bool? _noLigatures;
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

    /// <summary>The number of a character in one of the other shapes of the font.</summary>
    public ushort Slot(int character, FontFeatures features)
    {
        if (features == FontFeatures.None) return Slot(character);
        var key = character | (int)features << 21; // the last character there can be has 21 bits
        if (_others.TryGetValue(key, out var known)) return known;
        var plain = font.Glyph(character);
        if (plain == 0) return 0;
        var glyph = font.Shapes.Single(plain, features);
        Ask(new(character), features, glyph != plain);
        return _others[key] = glyph == plain || glyph >= font.GlyphCount ? Slot(character) : Number(character, glyph);
    }

    /// <summary>Refuses a shape that the font does not have, if this is a character that ought to have one.</summary>
    private void Ask(Rune character, FontFeatures features, bool other)
    {
        const FontFeatures OfDigits = FontFeatures.TabularFigures | FontFeatures.LiningFigures | FontFeatures.OldStyleFigures;
        if (character.Value is >= '0' and <= '9')
        {
            foreach (var feature in Enum.GetValues<FontFeatures>())
            {
                if ((features & feature & (character.Value == '0' ? OfDigits | FontFeatures.SlashedZero : OfDigits)) == 0 || font.Shapes.Has(feature)) continue;
                if (feature != FontFeatures.TabularFigures || Enumerable.Range('0', 10).Select(digit => font.Advance(font.Glyph(digit))).Distinct().Count() > 1)
                    throw new RefusedException(DocumentRejection.MissingFont, $"The font {font.Name} has no {feature}.");
            }
        }
        else if ((features & FontFeatures.SmallCapitals) != 0 && !other && Rune.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.LowercaseLetter)
            throw new RefusedException(DocumentRejection.MissingFont, $"The font {font.Name} has no small capital for '{character}'.");
    }

    /// <summary>The number of a ligature that begins with a character: its number, and how many characters it takes. Only as many are given as may be in one.</summary>
    public (ushort Slot, int Count)? Ligature(ReadOnlySpan<char> text, FontFeatures features)
    {
        if (_noLigatures ??= !font.Shapes.Has(FontFeatures.Ligatures)) return null;
        Span<ushort> glyphs = stackalloc ushort[Math.Min(text.Length, 8)];
        for (var i = 0; i < glyphs.Length; i++)
        {
            glyphs[i] = char.IsSurrogate(text[i]) ? (ushort)0 : font.Shapes.Single(font.Glyph(text[i]), features);
            if (i == 0 && !font.Shapes.Begins(glyphs[0])) return null;
            if (glyphs[i] == 0) glyphs = glyphs[..i];
        }
        if (glyphs.Length < 2 || font.Shapes.Ligature(glyphs) is not var (glyph, count) || glyph >= font.GlyphCount) return null;
        return (Joined(text[..count].ToString(), glyph), count);
    }

    /// <summary>The number of a glyph that stands for several characters.</summary>
    private ushort Joined(string letters, ushort glyph)
    {
        var known = _ligatures.IndexOf(letters);
        var key = -1 - (known < 0 ? _ligatures.Count : known);
        if (known < 0) _ligatures.Add(letters);
        // The same letters may have another ligature among small capitals, so what counts is the glyph too.
        for (var i = 0; i < _characters.Count && known >= 0; i++) if (_characters[i] == key && _glyphs[i] == glyph) return (ushort)(i + 1);
        return Number(key, glyph);
    }

    /// <summary>A glyph in colours: the drawing, and how far its corner lies from the pen and from the line, in units of the font.</summary>
    internal sealed record Emblem(Form Form, double Left, double Top);

    private Dictionary<(ushort Slot, Colour? Text), Emblem?>? _emblems; // without a colour those that look the same in all text nobody can see through
    private ColourGlyphs? _colours;

    /// <summary>A character as a drawing, if it has been made one.</summary>
    public Emblem? InColours(ushort slot, Colour text) =>
        _emblems is not null && (_emblems.TryGetValue((slot, text), out var known) || text.Opacity == 1 && _emblems.TryGetValue((slot, null), out known)) ? known : null;

    /// <summary>Makes a drawing of a character if the font has colours for it.</summary>
    public void Colour(ushort slot, Colour text, Func<Drawing, Form> make)
    {
        _emblems ??= [];
        if (_emblems.ContainsKey((slot, text)) || text.Opacity == 1 && _emblems.ContainsKey((slot, null))) return;
        var found = (_colours ??= font.ReadColours()).Draw(Glyph(slot), text);
        _emblems[(slot, found is { UsesText: true } ? text : null)] = found is var (drawing, left, top, _) ? new(make(drawing), left, top) : null;
    }

    /// <summary>
    /// The number of a glyph that several characters at the beginning of a text make together, such as a family, or of one with the sign after it that asks for its
    /// picture. With it goes how many characters it takes.
    /// </summary>
    public (ushort Slot, int Count)? Sequence(ReadOnlySpan<char> text)
    {
        const int AsPicture = 0xFE0F;
        Span<ushort> glyphs = stackalloc ushort[Substitution.Longest], others = stackalloc ushort[Substitution.Longest];
        Span<int> ends = stackalloc int[Substitution.Longest], otherEnds = stackalloc int[Substitution.Longest]; // in the text
        Span<int> runes = stackalloc int[Substitution.Longest], otherRunes = stackalloc int[Substitution.Longest];
        int count = 0, otherCount = 0, at = 0, seen = 0;
        bool asked = false, twice = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (twice && rune.Value == AsPicture) break; // somebody could write it a thousand times
            twice = rune.Value == AsPicture;
            at += rune.Utf16SequenceLength;
            seen++;
            var glyph = font.Glyph(rune.Value);
            if (rune.Value == AsPicture)
            {
                asked |= seen == 2;
                if (otherCount > 0) (otherEnds[otherCount - 1], otherRunes[otherCount - 1]) = (at, seen); // most fonts leave it out of what they join
            }
            else
            {
                if (glyph == 0 || otherCount == others.Length) break;
                (others[otherCount], otherEnds[otherCount], otherRunes[otherCount]) = (glyph, at, seen);
                otherCount++;
            }
            if (seen == 1 && !font.Sequences.Begins(glyph) && !(text.Length > at && text[at] == AsPicture)) return null;
            if (glyph == 0 || count == glyphs.Length || count + 1 != seen) continue;
            (glyphs[count], ends[count], runes[count]) = (glyph, at, seen);
            count++;
        }
        if (otherCount == 0) return null;
        var found = count > 1 ? font.Sequences.Ligature(glyphs[..count]) : null;
        var other = otherCount > 1 ? font.Sequences.Ligature(others[..otherCount]) : null;
        var (joined, end, taken) = found is var (one, some) && (other is not var (_, more) || runes[some - 1] >= otherRunes[more - 1]) ? (one, ends[some - 1], runes[some - 1])
            : other is var (two, many) ? (two, otherEnds[many - 1], otherRunes[many - 1])
            : asked && (_colours ??= font.ReadColours()).Has(others[0]) ? (others[0], otherEnds[0], otherRunes[0]) : default; // a digit may be there only for its key
        return taken == 0 || joined >= font.GlyphCount ? null : (Joined(text[..end].ToString(), joined), taken);
    }

    /// <summary>The number of the hyphen that divides a word, or 0. For those who hear the text it is a soft one, which says that the word goes on.</summary>
    public ushort Hyphen(bool soft) => !soft ? Slot('-') : _common[0xAD] is var known and not 0 ? known : font.Glyph('-') is var glyph and not 0 ? Slot(0xAD, glyph) : (ushort)0;

    /// <summary>A number for a character drawn with the glyph of another, as for spaces the font does not have.</summary>
    public ushort Slot(int character, ushort glyph)
    {
        var slot = Number(character, glyph);
        if (character < _common.Length) _common[character] = slot;
        else _others[character] = slot;
        return slot;
    }

    private Dictionary<(string, ushort), ushort>? _chosen;

    /// <summary>A number for a glyph that somebody has chosen, with the characters it stands for.</summary>
    public ushort Slot(string means, ushort glyph)
    {
        if ((_chosen ??= []).TryGetValue((means, glyph), out var known)) return known;
        var alone = Rune.TryGetRuneAt(means, 0, out var rune) && rune.Utf16SequenceLength == means.Length;
        return _chosen[(means, glyph)] = !alone ? Joined(means, glyph) : font.Glyph(rune.Value) == glyph ? Slot(rune.Value) : Number(rune.Value, glyph);
    }

    private ushort Number(int character, ushort glyph)
    {
        if (_glyphs.Count == ushort.MaxValue - 1) throw new RefusedException(DocumentRejection.TooLarge, "The document uses over 65,000 different characters.");
        _glyphs.Add(glyph);
        _characters.Add(character);
        _widths.Add(Rounding.To(font.Advance(glyph) * 1000.0 / font.UnitsPerEm, 2));
        return (ushort)_glyphs.Count;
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

    /// <summary>The character a number stands for, or the first of a ligature.</summary>
    public Rune Character(ushort slot) => _characters[slot - 1] < 0 ? Rune.GetRuneAt(Meaning(slot - 1), 0) : new(_characters[slot - 1]);

    /// <summary>All the characters a number stands for.</summary>
    public string Characters(ushort slot) => Meaning(slot - 1);

    private string Meaning(int index) => _characters[index] is var character && character < 0 ? _ligatures[-1 - character] : new Rune(character).ToString();

    /// <summary>Width in thousandths of the size, exactly as the file will say it.</summary>
    public double Width(ushort slot) => _widths[slot];

    public void Write(PdfFile file, int number)
    {
        double Scale(double units) => units * 1000 / font.UnitsPerEm;
        HashSet<ushort>? drawn = _emblems is null ? null : [.. _emblems.Where(one => one.Value is not null).Select(one => one.Key.Slot)];
        var program = font.Subset(_glyphs, drawn is null ? null : index => drawn.Contains((ushort)(index + 1)));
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
                foreach (var unit in Meaning(i)) map.Hex(unit);
                map.Text(">\n");
            }
            map.Text("endbfchar\n");
        }
        return map.Text("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToArray();
    }
}
