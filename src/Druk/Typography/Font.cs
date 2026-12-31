using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Druk.Pdf;
using Druk.Typography;

namespace Druk;

/// <summary>
/// One font read from a TrueType or OpenType file. It can be shared by any number of documents and threads. Only the characters a document uses are put into the PDF.
/// </summary>
public sealed class Font
{
    private const int MostBytes = 64 * 1024 * 1024;

    private readonly FontTable _glyf, _loca, _hmtx, _cmap;
    private readonly Dictionary<string, FontTable> _tables;
    private readonly CompactFont? _compact; // outlines of an .otf; those of a .ttf are in the two tables above
    private readonly Kerning _kerning;
    private Substitution? _shapes; // two threads may both make it, and it comes out the same
    private readonly bool _longOffsets, _wideMap;
    private readonly int _metrics;

    private Font(byte[] data)
    {
        _tables = Directory(data);
        var head = Table("head");
        if (head.Length < 54) throw new DamagedFontException("The font has a 'head' table that is cut short.");
        UnitsPerEm = head.U16(18);
        if (UnitsPerEm is < 16 or > 16_384) throw new DamagedFontException("The font has an impossible size of the em square.");
        Box = (head.S16(36), head.S16(38), head.S16(40), head.S16(42));
        _longOffsets = head.S16(50) != 0;
        GlyphCount = Table("maxp").U16(4);
        if (GlyphCount == 0) throw new DamagedFontException("The font has no glyphs.");
        var hhea = Table("hhea");
        (Ascender, Descender, LineGap) = (hhea.S16(4), hhea.S16(6), hhea.S16(8));
        _metrics = hhea.U16(34);
        _hmtx = Table("hmtx");
        if (_metrics == 0 || _metrics > GlyphCount || _hmtx.Length < 4 * _metrics + 2 * (GlyphCount - _metrics)) throw new DamagedFontException("The font has too few glyph widths.");
        if (!_tables.ContainsKey("glyf") && _tables.ContainsKey("CFF2")) throw new DamagedFontException("Variable fonts with PostScript outlines are not supported, only those with one weight (.otf).");
        if (!_tables.ContainsKey("glyf") && _tables.ContainsKey("CFF ")) _compact = new(Table("CFF "), GlyphCount, UnitsPerEm);
        else (_glyf, _loca) = (Table("glyf"), Table("loca"));
        if (_compact is null && _loca.Length < (GlyphCount + 1) * (_longOffsets ? 4 : 2)) throw new DamagedFontException("The font has too few glyph positions.");

        CapHeight = Ascender * 7 / 10;
        if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 78)
        {
            var rights = os2.U16(8);
            if ((rights & 0xF) == 2) throw new DamagedFontException("The licence set in the font does not allow embedding.");
            if (os2.U16(0) >= 2 && (rights & 0x300) != 0) throw new DamagedFontException("The licence set in the font does not allow embedding a part of it, and Druk embeds only what a document uses.");
            var selection = os2.U16(62);
            IsItalic = (selection & 1) != 0;
            IsBold = (selection & 32) != 0;
            if ((selection & 128) != 0 || Ascender == 0 && Descender == 0) (Ascender, Descender, LineGap) = (os2.S16(68), os2.S16(70), os2.S16(72));
            if (os2.U16(0) >= 2 && os2.Length >= 90 && os2.S16(88) > 0) CapHeight = os2.S16(88);
        }
        if (Ascender - Descender <= 0) throw new DamagedFontException("The font has no height.");
        (UnderlinePosition, UnderlineThickness) = (-UnitsPerEm / 10, UnitsPerEm / 20);
        if (_tables.TryGetValue("post", out var post) && post.Length >= 16)
        {
            ItalicAngle = post.S16(4) + post.U16(6) / 65_536.0;
            IsFixedPitch = post.U32(12) != 0;
            if (post.S16(10) > 0) (UnderlinePosition, UnderlineThickness) = (post.S16(8), post.S16(10));
        }
        Name = ReadName() ?? "Font";
        (_cmap, _wideMap) = ReadMap();
        _kerning = new(_tables.GetValueOrDefault("GPOS"), _tables.GetValueOrDefault("kern"));
        if (_compact is null)
            for (var glyph = 0; glyph < GlyphCount; glyph++) GlyphData((ushort)glyph); // every outline has to lie inside the file
    }

    /// <summary>PostScript name, such as <c>LiberationSans-Bold</c>.</summary>
    public string Name { get; }

    /// <summary>Whether the font calls itself bold.</summary>
    public bool IsBold { get; }

    /// <summary>Whether the font calls itself italic.</summary>
    public bool IsItalic { get; }

    /// <summary>Whether the outlines are PostScript ones, which a PDF holds in another way.</summary>
    internal bool IsCompact => _compact is not null;

    /// <summary>The PostScript outlines of an .otf.</summary>
    internal CompactFont? Compact => _compact;

    internal bool IsFixedPitch { get; }
    internal int UnitsPerEm { get; }
    internal int GlyphCount { get; }
    internal int Ascender { get; }
    internal int Descender { get; }
    internal int LineGap { get; }
    internal int CapHeight { get; }
    internal int UnderlinePosition { get; }
    internal int UnderlineThickness { get; }
    internal double ItalicAngle { get; }
    internal (int Left, int Bottom, int Right, int Top) Box { get; }

    /// <summary>Reads a font: TrueType (.ttf) or OpenType with PostScript outlines (.otf). Variable fonts of the second kind and collections (.ttc) are refused.</summary>
    /// <exception cref="InvalidDataException">The file is damaged, of another kind, or does not allow embedding.</exception>
    public static Font Load(ReadOnlySpan<byte> data) => TryLoad(data, out var font, out var problem) ? font : throw new InvalidDataException(problem);

    /// <summary>Reads a font (.ttf, .otf) that may be anything, for example one uploaded by a user.</summary>
    /// <param name="data">The file.</param>
    /// <param name="font">The font, if it can be used.</param>
    /// <param name="problem">What is wrong with it, if it cannot.</param>
    public static bool TryLoad(ReadOnlySpan<byte> data, [NotNullWhen(true)] out Font? font, [NotNullWhen(false)] out string? problem)
    {
        try
        {
            if (data.Length > MostBytes) throw new DamagedFontException("The font is over 64 MB.");
            (font, problem) = (new Font(data.ToArray()), null);
            return true;
        }
        catch (DamagedFontException damage)
        {
            (font, problem) = (null, damage.Message);
            return false;
        }
    }

    /// <summary>Whether the font has a glyph for this character.</summary>
    public bool Has(Rune character) => Glyph(character.Value) != 0;

    /// <summary>The glyph for a character, 0 when there is none.</summary>
    internal ushort Glyph(int character)
    {
        var glyph = _wideMap ? InWideMap(character) : InNarrowMap(character);
        return glyph < GlyphCount ? (ushort)glyph : (ushort)0;
    }

    /// <summary>Other shapes of its letters. They are read when a document first asks for one, so their mistakes are found only then.</summary>
    internal Substitution Shapes => _shapes ??= new(_tables.GetValueOrDefault("GSUB"));

    internal int Advance(ushort glyph) => _hmtx.U16(4 * Math.Min(glyph, _metrics - 1));

    /// <summary>How far from the pen the outline of a glyph starts.</summary>
    internal int Bearing(ushort glyph) => _hmtx.S16(glyph < _metrics ? 4 * glyph + 2 : 4 * _metrics + 2 * (glyph - _metrics));

    /// <summary>What the font adds to the advance of two neighbours in one script.</summary>
    /// <param name="script">The script they are in.</param>
    /// <param name="left">The first.</param>
    /// <param name="right">The second.</param>
    /// <param name="taken">Kept from pair to pair along the text, and 0 where it starts anew.</param>
    internal (int Left, int Right) Kern(Script script, ushort left, ushort right, ref ulong taken) => _kerning.Between(script, left, right, ref taken);

    private FontTable Table(string tag) =>
        _tables.TryGetValue(tag, out var table) && table.Exists ? table : throw new DamagedFontException($"The font has no '{tag.TrimEnd()}' table.");

    private static Dictionary<string, FontTable> Directory(byte[] data)
    {
        var file = new FontTable(data, 0, data.Length);
        if (data.Length < 12) throw new DamagedFontException("Not a font file.");
        _ = file.U32(0) switch
        {
            0x00010000 or 0x74727565 or 0x4F54544F => true,
            0x74746366 => throw new DamagedFontException("Font collections (.ttc) are not supported, only single fonts (.ttf, .otf)."),
            0x774F4646 or 0x774F4632 => throw new DamagedFontException("Web fonts (.woff, .woff2) are not supported, only the files they are made from (.ttf, .otf)."),
            _ => throw new DamagedFontException("Not a TrueType or OpenType font."),
        };
        var tables = new Dictionary<string, FontTable>(StringComparer.Ordinal);
        for (var i = 0; i < file.U16(4); i++)
        {
            var record = 12 + 16 * i;
            var tag = Encoding.ASCII.GetString(file.Slice(record, 4));
            var (start, length) = (file.Size(record + 8), file.Size(record + 12));
            if (start > data.Length - length) throw new DamagedFontException("The font file is cut short.");
            tables.TryAdd(tag, new(data, start, length));
        }
        return tables;
    }

    /// <summary>
    /// The family as programs list it, such as <c>Liberation Sans</c>: the name in English on Windows, or the first one there is. A bold font of the four usual
    /// ones has the name of its family here, a heavier or a lighter one has a name of its own. Read again each time.
    /// </summary>
    internal string? Family
    {
        get
        {
            const int Longest = 64;
            if (!_tables.TryGetValue("name", out var names) || names.Length < 6) return null;
            string? any = null;
            try
            {
                var strings = names.From(names.U16(4));
                for (var i = 0; i < names.U16(2); i++)
                {
                    var record = 6 + 12 * i;
                    if (names.U16(record + 6) != 1 || names.U16(record + 8) > 4 * Longest) continue;
                    var bytes = strings.Slice(names.U16(record + 10), names.U16(record + 8));
                    var text = (names.U16(record) == 1 ? Encoding.Latin1.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes)).Trim();
                    if (text.Length is 0 or > Longest || text.Any(ch => char.IsControl(ch) || char.IsSurrogate(ch) || ch is ',' or ';' or '"' or '\uFFFE' or '\uFFFF')) continue;
                    if (names.U16(record) == 3 && names.U16(record + 4) == 0x409) return text;
                    any ??= text;
                }
            }
            catch (DamagedFontException) { } // names are not needed for printing, so nobody has checked them
            return any;
        }
    }

    /// <summary>Ten numbers that say what kind of letters these are, by which another program can choose similar ones. Empty when the font does not say.</summary>
    internal ReadOnlySpan<byte> Panose => _tables.TryGetValue("OS/2", out var os2) && os2.Length >= 78 ? os2.Slice(32, 10) : default;

    private string? ReadName()
    {
        if (!_tables.TryGetValue("name", out var names) || names.Length < 6) return null;
        var strings = names.From(names.U16(4));
        for (var i = 0; i < names.U16(2); i++)
        {
            var record = 6 + 12 * i;
            if (names.U16(record + 6) != 6 || names.U16(record + 8) > 200) continue;
            var bytes = strings.Slice(names.U16(record + 10), names.U16(record + 8));
            var text = names.U16(record) == 1 ? Encoding.Latin1.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes);
            // Only what a PDF name can hold without escapes; the name is for people, nothing is looked up by it.
            var clean = string.Concat(text.Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'));
            if (clean.Length is > 0 and <= 63) return clean;
        }
        return null;
    }

    private (FontTable Map, bool Wide) ReadMap()
    {
        var cmap = Table("cmap");
        FontTable? wide = null, narrow = null;
        for (var i = 0; i < cmap.U16(2); i++)
        {
            var record = 4 + 8 * i;
            var (platform, encoding) = (cmap.U16(record), cmap.U16(record + 2));
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10)) continue;
            var map = cmap.From(cmap.Size(record + 4));
            var format = map.U16(0);
            if (format == 12 && wide is null)
            {
                if (map.U32(12) > (uint)(map.Length - 16) / 12) throw new DamagedFontException("The character table of the font is cut short.");
                wide = map;
            }
            else if (format == 4 && narrow is null)
            {
                if (map.Length < 16 + 4 * map.U16(6)) throw new DamagedFontException("The character table of the font is cut short.");
                narrow = map;
            }
        }
        return wide is { } w ? (w, true) : narrow is { } n ? (n, false) : throw new DamagedFontException("The font has no table of Unicode characters.");
    }

    private uint InWideMap(int character)
    {
        int low = 0, high = (int)_cmap.U32(12) - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var group = 16 + 12 * middle;
            if (character < _cmap.U32(group)) high = middle - 1;
            else if (character > _cmap.U32(group + 4)) low = middle + 1;
            else return _cmap.U32(group + 8) + ((uint)character - _cmap.U32(group));
        }
        return 0;
    }

    private uint InNarrowMap(int character)
    {
        if (character > 0xFFFE) return 0;
        var size = _cmap.U16(6) & ~1; // two bytes for each segment
        int low = 0, high = size / 2 - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_cmap.U16(14 + 2 * middle) < character) low = middle + 1;
            else high = middle;
        }
        if (low >= size / 2) return 0;
        var start = _cmap.U16(16 + size + 2 * low);
        if (character < start || character > _cmap.U16(14 + 2 * low)) return 0;
        var delta = _cmap.U16(16 + 2 * size + 2 * low);
        var at = 16 + 3 * size + 2 * low;
        var range = _cmap.U16(at);
        if (range == 0) return (ushort)(character + delta);
        var place = at + range + 2 * (character - start);
        if (place + 2 > _cmap.Length) return 0;
        var glyph = _cmap.U16(place);
        return glyph == 0 ? 0u : (ushort)(glyph + delta);
    }

    /// <summary>The outline of a glyph of a .ttf as it is in the file.</summary>
    internal ReadOnlySpan<byte> GlyphData(ushort glyph)
    {
        long start = _longOffsets ? _loca.U32(4 * glyph) : 2L * _loca.U16(2 * glyph);
        long end = _longOffsets ? _loca.U32(4 * glyph + 4) : 2L * _loca.U16(2 * glyph + 2);
        if (end < start || end > _glyf.Length) throw new DamagedFontException("The font has an outline outside its file.");
        return _glyf.Slice((int)start, (int)(end - start));
    }

    /// <summary>
    /// A font with only these glyphs, numbered in this order after the empty box that every font starts with. Hinting stays out: it is more than half of
    /// many fonts and matters only on screens with large pixels. Tables a PDF reader does not look at stay out as well; of an .otf only the outlines are left.
    /// </summary>
    internal byte[] Subset(IReadOnlyList<ushort> glyphs)
    {
        var order = new List<ushort>(glyphs.Count + 16) { 0 };
        order.AddRange(glyphs);
        if (_compact is not null) return _compact.Subset(order, Advance, Name, Box, MostBytes);
        var parts = new Dictionary<ushort, ushort>(); // where a part of a composed glyph, such as an accent, will be
        for (var i = order.Count - 1; i >= 0; i--) parts[order[i]] = (ushort)i;

        var glyf = new ByteWriter(16 * 1024);
        var offsets = new List<int> { 0 };
        for (var i = 0; i < order.Count; i++) // grows while it runs, as composed glyphs bring in their parts
        {
            WriteOutline(glyf, GlyphData(order[i]), order, parts);
            while (glyf.Length % 4 != 0) glyf.Byte(0);
            if (glyf.Length > MostBytes) throw new DamagedFontException("The outlines of the font take over 64 MB."); // many characters may share one glyph
            offsets.Add(glyf.Length);
        }

        var count = order.Count;
        var longOffsets = glyf.Length > 131_070;
        var loca = new ByteWriter(count * 4 + 4);
        foreach (var offset in offsets) _ = longOffsets ? loca.U32((uint)offset) : loca.U16(offset / 2);
        var hmtx = new ByteWriter(count * 4);
        foreach (var glyph in order)
            hmtx.U16(Advance(glyph)).U16(_hmtx.U16(glyph < _metrics ? 4 * glyph + 2 : 4 * _metrics + 2 * (glyph - _metrics)));
        var head = Table("head").Slice(0, 54).ToArray();
        head.AsSpan(8, 4).Clear();
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), (short)(longOffsets ? 1 : 0));
        var hhea = Table("hhea").Slice(0, 36).ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)count);
        var maxp = Table("maxp").Bytes.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), (ushort)count);
        if (maxp.Length >= 32) maxp.AsSpan(16, 12).Clear(); // room for the hinting that is no longer there

        return Assemble([("glyf", glyf.ToArray()), ("head", head), ("hhea", hhea), ("hmtx", hmtx.ToArray()), ("loca", loca.ToArray()), ("maxp", maxp)]);
    }

    private void WriteOutline(ByteWriter output, ReadOnlySpan<byte> data, List<ushort> order, Dictionary<ushort, ushort> parts)
    {
        if (data.Length < 10) return; // a space
        var contours = BinaryPrimitives.ReadInt16BigEndian(data);
        if (contours == 0) return; // a space as well, with nothing but its frame
        if (contours > 0)
        {
            var hints = 10 + 2 * contours;
            if (hints + 2 > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var length = BinaryPrimitives.ReadUInt16BigEndian(data[hints..]);
            if (hints + 2 + length > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var points = data[(hints + 2 + length)..];
            var count = BinaryPrimitives.ReadUInt16BigEndian(data[(hints - 2)..]) + 1;
            output.Bytes(data[..hints]).U16(0).Bytes(points[..PointBytes(points, count)]);
            return;
        }
        output.Bytes(data[..10]);
        const int WideNumbers = 0x0001, OneScale = 0x0008, More = 0x0020, TwoScales = 0x0040, Matrix = 0x0080, Hints = 0x0100;
        for (var at = 10; ;)
        {
            if (at + 4 > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var flags = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
            var part = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 2)..]);
            if (part >= GlyphCount) throw new DamagedFontException("The font builds a glyph from one it does not have.");
            if (!parts.TryGetValue(part, out var place))
            {
                if (order.Count == ushort.MaxValue) throw new DamagedFontException("The document uses more glyphs of the font than one font in a PDF can have.");
                parts[part] = place = (ushort)order.Count;
                order.Add(part);
            }
            var size = 4 + ((flags & WideNumbers) != 0 ? 4 : 2) + ((flags & OneScale) != 0 ? 2 : (flags & TwoScales) != 0 ? 4 : (flags & Matrix) != 0 ? 8 : 0);
            if (at + size > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            output.U16(flags & ~Hints).U16(place).Bytes(data[(at + 4)..(at + size)]);
            at += size;
            if ((flags & More) == 0) return;
        }
    }

    /// <summary>How much of the data the points of an outline take; what follows is only padding.</summary>
    private static int PointBytes(ReadOnlySpan<byte> data, int count)
    {
        const int ShortX = 0x02, ShortY = 0x04, Repeat = 0x08, SameX = 0x10, SameY = 0x20;
        int at = 0, coordinates = 0;
        while (count > 0)
        {
            if (at >= data.Length || (data[at] & Repeat) != 0 && at + 1 >= data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var flags = data[at++];
            var times = (flags & Repeat) != 0 ? data[at++] + 1 : 1;
            count -= times;
            coordinates += times * (((flags & ShortX) != 0 ? 1 : (flags & SameX) != 0 ? 0 : 2) + ((flags & ShortY) != 0 ? 1 : (flags & SameY) != 0 ? 0 : 2));
        }
        return count == 0 && at + coordinates <= data.Length ? at + coordinates : throw new DamagedFontException("The font has a damaged outline.");
    }

    private static byte[] Assemble((string Tag, byte[] Data)[] tables)
    {
        var count = tables.Length;
        var power = System.Numerics.BitOperations.Log2((uint)count);
        var file = new ByteWriter(tables.Sum(table => table.Data.Length) + 256);
        file.U32(0x00010000).U16(count).U16(16 << power).U16(power).U16(16 * count - (16 << power));
        var offset = 12 + 16 * count;
        var head = 0;
        foreach (var (tag, data) in tables)
        {
            if (tag == "head") head = offset;
            file.Text(tag).U32(Checksum(data)).U32((uint)offset).U32((uint)data.Length);
            offset += (data.Length + 3) & ~3;
        }
        foreach (var (_, data) in tables)
        {
            file.Bytes(data);
            while (file.Length % 4 != 0) file.Byte(0);
        }
        var bytes = file.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(head + 8), 0xB1B0AFBA - Checksum(bytes));
        return bytes;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (; data.Length >= 4; data = data[4..]) sum += BinaryPrimitives.ReadUInt32BigEndian(data);
        for (var i = 0; i < data.Length; i++) sum += (uint)data[i] << (24 - 8 * i);
        return sum;
    }
}
