using System.Globalization;
using Druk.Pdf;

namespace Druk.Typography;

/// <summary>
/// The table <c>CFF</c> of an OpenType font, which holds its outlines when they are drawn with PostScript curves (Adobe Technical Note 5176). The rest of such a
/// font is the same as in a TrueType one.
/// </summary>
internal sealed class CompactFont
{
    private const int MostDictionary = 8192; // bytes; real ones have a few dozen, and many entries may point to one place
    private const int CharacterSet = 15, Outlines = 17, Private = 18, OwnPieces = 19, DefaultWidth = 20, Box = 5; // operators of a dictionary
    private const int Matrix = 1207, OutlineKind = 1206, Collection = 1230, GlyphCount = 1234, Parts = 1236, PartOfGlyph = 1237; // those of two bytes, 12 and another

    private readonly FontTable _table;
    private readonly CompactIndex _outlines, _shared;
    private readonly CompactIndex[] _own; // pieces of outlines of each part of the font; most fonts are one part
    private readonly FontTable _partOfGlyph;
    private readonly int _characterSet;
    private readonly int _unitsPerEm;

    public CompactFont(FontTable table, int glyphs, int unitsPerEm)
    {
        (_table, _unitsPerEm) = (table, unitsPerEm);
        if (table.U8(0) != 1) throw new DamagedFontException("The font has PostScript outlines of an unknown version.");
        var names = new CompactIndex(table, table.U8(2));
        var tops = new CompactIndex(table, names.End);
        var strings = new CompactIndex(table, tops.End);
        _shared = new(table, strings.End);
        if (tops.Count == 0) throw new DamagedFontException("The font has no description of its outlines.");
        var top = ReadDictionary(tops[0]);
        if (top.TryGetValue(OutlineKind, out var kind) && kind is not [2]) throw new DamagedFontException("The font has PostScript outlines of an old kind (Type 1), which are not supported.");
        CheckMatrix(top);
        _outlines = new(table, Offset(top, Outlines));
        if (_outlines.Count < glyphs) throw new DamagedFontException("The font has fewer outlines than glyphs.");
        for (var glyph = 0; glyph < glyphs; glyph++) _ = _outlines[glyph]; // every outline has to lie inside the file
        if (!top.ContainsKey(Collection))
        {
            _own = [ReadOwn(top)];
            _characterSet = top.ContainsKey(CharacterSet) ? Offset(top, CharacterSet) : 0;
            return;
        }
        _characterSet = -1;
        var parts = new CompactIndex(table, Offset(top, Parts));
        if (parts.Count is 0 or > 256) throw new DamagedFontException("The font has an impossible number of parts.");
        _own = new CompactIndex[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            var part = ReadDictionary(parts[i]);
            CheckMatrix(part);
            _own[i] = ReadOwn(part);
        }
        _partOfGlyph = table.From(Offset(top, PartOfGlyph));
        if (_partOfGlyph.U8(0) is not (0 or 3)) throw new DamagedFontException("The font has a list of its parts of an unknown kind.");
    }

    /// <summary>Pieces that outlines of the whole font share.</summary>
    public CompactIndex Shared => _shared;

    public ReadOnlySpan<byte> Outline(ushort glyph) => _outlines[glyph];

    /// <summary>Pieces shared by the outlines of the same part of the font as this glyph.</summary>
    public CompactIndex Own(ushort glyph)
    {
        if (_characterSet >= 0) return _own[0];
        int part;
        if (_partOfGlyph.U8(0) == 0) part = _partOfGlyph.U8(1 + glyph);
        else
        {
            int low = 0, high = _partOfGlyph.U16(1) - 1;
            while (low < high) // the last range that starts at the glyph or before it
            {
                var middle = (low + high + 1) / 2;
                if (_partOfGlyph.U16(3 + 3 * middle) <= glyph) low = middle;
                else high = middle - 1;
            }
            part = _partOfGlyph.U8(5 + 3 * low);
        }
        return part < _own.Length ? _own[part] : throw new DamagedFontException("The font puts a glyph into a part it does not have.");
    }

    /// <summary>For each of the first <paramref name="count"/> names every font knows (Appendix A) the glyph called so, or 0.</summary>
    public ushort[] Named(int count)
    {
        var glyphs = new ushort[count];
        if (_characterSet == 0) // the names in their own order
            for (var name = 0; name < count; name++) glyphs[name] = (ushort)(name < _outlines.Count ? name : 0);
        if (_characterSet <= 2) return glyphs; // sets of small capitals and the like have none of the names asked for, and fonts numbered instead of named have no names
        var set = _table.From(_characterSet);
        var kind = set.U8(0);
        if (kind > 2) throw new DamagedFontException("The font has a list of names of an unknown kind.");
        for (int glyph = 1, at = 1; glyph < _outlines.Count;)
        {
            int first = set.U16(at), more = kind switch { 0 => 0, 1 => set.U8(at + 2), _ => set.U16(at + 2) };
            at += 2 + kind;
            for (var i = 0; i <= more && glyph < _outlines.Count; i++, glyph++)
                if (first + i < count) glyphs[first + i] = (ushort)glyph;
        }
        return glyphs;
    }

    /// <summary>
    /// The table with only these glyphs, numbered in this order, as a PDF wants it. Hints stay out, as they do with TrueType. Without them nothing sets the parts of
    /// a font apart, so there is one. The widths are those of the table <c>hmtx</c>: Druk lays text out with them, and an archive wants the two to agree.
    /// </summary>
    public byte[] Subset(IReadOnlyList<ushort> order, Func<ushort, int> advance, string name, (int Left, int Bottom, int Right, int Top) box, int mostBytes, Func<int, bool> isDrawing, int below, int above)
    {
        var common = order.CountBy(advance).MaxBy(width => (width.Value, width.Key)).Key; // the width that outlines need not mention
        var outlines = new ByteWriter(16 * 1024);
        var writer = new OutlineWriter(this, outlines, mostBytes);
        var ends = new int[order.Count];
        for (var i = 0; i < ends.Length; i++)
        {
            var width = advance(order[i]);
            if (isDrawing(i)) writer.Frame(width, below, above, width == common ? null : width);
            else writer.Write(order[i], width == common ? null : width);
            ends[i] = outlines.Length;
        }

        var file = new ByteWriter(outlines.Length + 4 * ends.Length + 512);
        file.U32(0x01000404);
        WriteIndex(file, name);
        int set = 0, partOfGlyph = 0, parts = 0, glyphs = 0;
        var topLength = Top().Length;
        var strings = new ByteWriter(64);
        WriteIndex(strings, "Adobe", "Identity");
        set = file.Length + 5 + topLength + strings.Length + 2;
        partOfGlyph = set + (ends.Length > 1 ? 5 : 1);
        parts = partOfGlyph + 8;
        const int Part = 11, Shared = 6; // bytes of the two dictionaries below
        glyphs = parts + 5 + Part + Shared;
        file.U16(1).Byte(1).Byte(1).Byte((byte)(topLength + 1)).Bytes(Top()).Bytes(strings.Written).U16(0);
        file.Byte(2);
        if (ends.Length > 1) file.U16(1).U16(ends.Length - 2); // glyph 1 has the number 1, and so on to the last
        file.Byte(3).U16(1).U16(0).Byte(0).U16(ends.Length); // all belong to part 0
        file.U16(1).Byte(1).Byte(1).Byte(Part + 1);
        Operator(Integer(Integer(file, Shared), glyphs - Shared), Private);
        Operator(Integer(file, common), DefaultWidth);
        var size = (outlines.Length + 1) switch { < 1 << 8 => 1, < 1 << 16 => 2, < 1 << 24 => 3, _ => 4 };
        file.U16(ends.Length).Byte((byte)size);
        Place(1);
        foreach (var end in ends) Place(end + 1);
        return file.Bytes(outlines.Written).ToArray();

        void Place(int value)
        {
            for (var shift = 8 * (size - 1); shift >= 0; shift -= 8) file.Byte((byte)(value >> shift));
        }

        ReadOnlySpan<byte> Top()
        {
            var top = new ByteWriter(128);
            Operator(top.Bytes([248, 27, 248, 28, 139]), Collection); // 391, 392 and 0: Adobe and Identity, the first two strings of the file's own, in the short form veraPDF looks for
            Operator(Integer(Integer(Integer(Integer(top, box.Left), box.Bottom), box.Right), box.Top), Box);
            if (_unitsPerEm != 1000)
            {
                var scale = (1.0 / _unitsPerEm).ToString("0.############", CultureInfo.InvariantCulture);
                Operator(Integer(Integer(Real(Integer(Integer(Real(top, scale), 0), 0), scale), 0), 0), Matrix);
            }
            Operator(Integer(top, ends.Length), GlyphCount);
            Operator(Integer(top, set), CharacterSet);
            Operator(Integer(top, glyphs), Outlines);
            Operator(Integer(top, parts), Parts);
            Operator(Integer(top, partOfGlyph), PartOfGlyph);
            return top.Written;
        }
    }

    private static void WriteIndex(ByteWriter file, params ReadOnlySpan<string> items)
    {
        file.U16(items.Length).Byte(1).Byte(1);
        var end = 1;
        foreach (var item in items) file.Byte((byte)(end += item.Length));
        foreach (var item in items) file.Text(item);
    }

    /// <summary>Always five bytes, so that a place can be filled in without moving what follows.</summary>
    private static ByteWriter Integer(ByteWriter file, int value) => file.Byte(29).U32((uint)value);

    private static ByteWriter Real(ByteWriter file, string value)
    {
        file.Byte(30);
        for (var i = 0; i <= value.Length; i += 2) file.Byte((byte)(Digit(i) << 4 | Digit(i + 1)));
        return file;

        int Digit(int at) => at >= value.Length ? 15 : value[at] == '.' ? 10 : value[at] - '0';
    }

    private static void Operator(ByteWriter file, int value)
    {
        if (value >= 1200) file.Byte(12);
        file.Byte((byte)(value % 1200));
    }

    private static Dictionary<int, double[]> ReadDictionary(ReadOnlySpan<byte> data)
    {
        if (data.Length > MostDictionary) throw Damaged();
        var entries = new Dictionary<int, double[]>();
        var operands = new List<double>();
        for (var at = 0; at < data.Length;)
        {
            var first = data[at++];
            var bytes = first switch { 12 or (>= 247 and <= 254) => 1, 28 => 2, 29 => 4, _ => 0 };
            if (at + bytes > data.Length) throw Damaged();
            var value = 0;
            for (var i = 0; i < bytes; i++) value = value << 8 | data[at++];
            if (first <= 21)
            {
                entries[first == 12 ? 1200 + value : first] = [.. operands];
                operands.Clear();
                continue;
            }
            operands.Add(first switch
            {
                28 => (short)value,
                29 => value,
                30 => ReadReal(data, ref at),
                >= 32 and <= 246 => first - 139,
                >= 247 and <= 250 => (first - 247) * 256 + value + 108,
                >= 251 and <= 254 => (251 - first) * 256 - value - 108,
                _ => throw Damaged(),
            });
        }
        return entries;
    }

    private static double ReadReal(ReadOnlySpan<byte> data, ref int at)
    {
        Span<char> text = stackalloc char[64];
        var length = 0;
        while (at < data.Length && length < text.Length - 4)
        {
            var pair = data[at++];
            foreach (var digit in (ReadOnlySpan<int>)[pair >> 4, pair & 15])
            {
                if (digit == 15) return double.TryParse(text[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : throw Damaged();
                if (digit == 13) throw Damaged();
                text[length++] = "0123456789.EE -"[digit];
                if (digit == 12) text[length++] = '-';
            }
        }
        throw Damaged();
    }

    private static int Offset(Dictionary<int, double[]> dictionary, int entry, int from = 0) =>
        dictionary.TryGetValue(entry, out var value) && value is [.., var offset] && offset is >= 0 and <= int.MaxValue / 2 ? from + (int)offset : throw Damaged();

    private CompactIndex ReadOwn(Dictionary<int, double[]> dictionary)
    {
        if (!dictionary.TryGetValue(Private, out var place) || place is not [>= 0 and <= MostDictionary and var size, _]) return place is null ? default : throw Damaged();
        var start = Offset(dictionary, Private);
        var hidden = ReadDictionary(_table.Slice(start, (int)size));
        return hidden.ContainsKey(OwnPieces) ? new(_table, Offset(hidden, OwnPieces, start)) : default;
    }

    /// <summary>The outlines have to be in the units of the rest of the font, whichever of the two places says so.</summary>
    private void CheckMatrix(Dictionary<int, double[]> dictionary)
    {
        if (!dictionary.TryGetValue(Matrix, out var matrix)) return;
        if (matrix is not [var across, 0, 0, var up, 0, 0] || across != up || Math.Abs(across * _unitsPerEm - 1) > 0.001 && across != 1)
            throw new DamagedFontException("The font slants or scales its PostScript outlines, which is not supported.");
    }

    private static DamagedFontException Damaged() => new("The font has a damaged description of its outlines.");
}

/// <summary>A list of pieces of data of different lengths, the way <c>CFF</c> keeps everything. A list that is not there is an empty one.</summary>
internal readonly struct CompactIndex
{
    private readonly FontTable _table;
    private readonly int _places, _size, _data;

    public CompactIndex(FontTable table, int at)
    {
        Count = table.U16(at);
        End = at + 2;
        if (Count == 0) return;
        _table = table;
        _places = at + 3;
        _size = table.U8(at + 2);
        if (_size is 0 or > 4) throw Damaged();
        _data = _places + (Count + 1) * _size - 1; // places are counted from 1
        End = _data + Place(Count);
    }

    public int Count { get; }

    /// <summary>Where the next thing starts.</summary>
    public int End { get; }

    public ReadOnlySpan<byte> this[int index]
    {
        get
        {
            var (from, to) = (Place(index), Place(index + 1));
            return from <= to ? _table.Slice(_data + from, to - from) : throw Damaged();
        }
    }

    private int Place(int index)
    {
        uint place = 0;
        foreach (var value in _table.Slice(_places + index * _size, _size)) place = place << 8 | value;
        return place >= 1 && place <= (uint)_table.Length ? (int)place : throw Damaged();
    }

    private static DamagedFontException Damaged() => new("The font has a damaged list among its outlines.");
}
