using System.Globalization;
using System.Text;
using Druk.Pdf;

namespace Druk.Tests;

/// <summary>Small fonts with PostScript outlines made by hand, so that a test can hold anything a font may say.</summary>
internal static class OtfMaker
{
    /// <param name="Character">What it is for.</param>
    /// <param name="Width">Its width in the table <c>hmtx</c>; what the outline says about its width may differ.</param>
    /// <param name="Outline">The outline, as <see cref="Code"/> reads it.</param>
    /// <param name="Part">In a font whose glyphs have numbers instead of names, the part it belongs to.</param>
    public sealed record Glyph(char Character, int Width, string Outline, int Part = 0);

    private static readonly Dictionary<string, int> Operators = new()
    {
        ["hstem"] = 1, ["vstem"] = 3, ["vmoveto"] = 4, ["rlineto"] = 5, ["hlineto"] = 6, ["vlineto"] = 7, ["rrcurveto"] = 8, ["callsubr"] = 10, ["return"] = 11, ["endchar"] = 14,
        ["hstemhm"] = 18, ["hintmask"] = 19, ["cntrmask"] = 20, ["rmoveto"] = 21, ["hmoveto"] = 22, ["vstemhm"] = 23, ["rcurveline"] = 24, ["rlinecurve"] = 25, ["vvcurveto"] = 26,
        ["hhcurveto"] = 27, ["callgsubr"] = 29, ["vhcurveto"] = 30, ["hvcurveto"] = 31, ["dotsection"] = 1200, ["add"] = 1210, ["div"] = 1212, ["random"] = 1223, ["hflex"] = 1234, ["flex"] = 1235,
        ["hflex1"] = 1236, ["flex1"] = 1237, ["unknown"] = 1299, ["blend"] = 16,
    };

    /// <summary>An outline from words: numbers, names of operators, and bytes in hexadecimal after a #. The numbers of shared pieces are written as they are, without the bias.</summary>
    public static byte[] Code(string words)
    {
        var code = new ByteWriter();
        foreach (var word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (word[0] == '#') code.Bytes(Convert.FromHexString(word[1..]));
            else if (Operators.TryGetValue(word, out var value)) _ = value < 1200 ? code.Byte((byte)value) : code.Byte(12).Byte((byte)(value - 1200));
            else if (word.Contains('.')) code.Byte(255).U32((uint)(int)(double.Parse(word, CultureInfo.InvariantCulture) * 65_536));
            else Number(code, int.Parse(word, CultureInfo.InvariantCulture));
        return code.ToArray();
    }

    /// <param name="glyphs">What the font has besides the empty box. Its glyph is a square in every font made here.</param>
    /// <param name="shared">Pieces of outlines for the whole font.</param>
    /// <param name="own">Pieces of outlines for each part of the font.</param>
    /// <param name="numbered">Whether glyphs have numbers instead of names, as in fonts for Chinese, Japanese and Korean.</param>
    /// <param name="unitsPerEm">Units in the size of the font.</param>
    /// <param name="ranges">Whether parts are given for ranges of glyphs and not for each.</param>
    /// <param name="names">How the names are listed: 0 one by one, 1 and 2 in ranges.</param>
    /// <param name="top">More of the description of the outlines, before the rest.</param>
    /// <param name="tables">More tables of the font, or others in the place of those made here.</param>
    public static byte[] Make(IReadOnlyList<Glyph> glyphs, string[]? shared = null, string[][]? own = null, bool numbered = false, int unitsPerEm = 1000, bool ranges = false, int names = 0,
        byte[]? top = null, params (string Tag, byte[] Data)[] tables)
    {
        glyphs = [new('\0', 500, "50 hmoveto 400 700 -400 hlineto endchar"), .. glyphs];
        var count = glyphs.Count;
        var hmtx = Bytes(table =>
        {
            foreach (var glyph in glyphs) table.U16(glyph.Width).U16(0);
        });
        var map = Bytes(table =>
        {
            var known = glyphs.Index().Skip(1).OrderBy(glyph => glyph.Item.Character).ToArray();
            table.U16(0).U16(1).U16(3).U16(10).U32(12).U16(12).U16(0).U32((uint)(16 + 12 * known.Length)).U32(0).U32((uint)known.Length);
            foreach (var (index, glyph) in known) table.U32(glyph.Character).U32(glyph.Character).U32((uint)index);
        });
        var all = new Dictionary<string, byte[]>
        {
            ["head"] = Bytes(table => table.U32(0x00010000).U32(0).U32(0).U32(0x5F0F3CF5).U16(0).U16(unitsPerEm).U32(0).U32(3_800_000_000).U32(0).U32(3_800_000_000).U16(0).U16(-unitsPerEm / 5).U16(unitsPerEm).U16(unitsPerEm).U32(0).U16(0).U32(0)),
            ["hhea"] = Bytes(table => table.U32(0x00010000).U16(unitsPerEm * 4 / 5).U16(-unitsPerEm / 5).U16(0).Bytes(new byte[24]).U16(count)),
            ["maxp"] = Bytes(table => table.U32(0x00005000).U16(count)),
            ["hmtx"] = hmtx,
            ["cmap"] = map,
            ["CFF "] = Outlines(glyphs, shared ?? [], own ?? [[]], numbered, unitsPerEm, ranges, names, top ?? []),
        };
        foreach (var (tag, data) in tables) all[tag] = data;
        return Bytes(file =>
        {
            file.Text("OTTO").U16(all.Count).U16(0).U16(0).U16(0);
            var at = 12 + 16 * all.Count;
            foreach (var (tag, data) in all)
            {
                file.Text(tag).U32(0).U32((uint)at).U32((uint)data.Length);
                at += (data.Length + 3) & ~3;
            }
            foreach (var data in all.Values) file.Bytes(data).Bytes(new byte[-data.Length & 3]);
        });
    }

    private static byte[] Outlines(IReadOnlyList<Glyph> glyphs, string[] shared, string[][] own, bool numbered, int unitsPerEm, bool ranges, int names, byte[] more)
    {
        // Letters of ASCII and the acute accent have names every font knows; the rest are given theirs.
        int Name(Glyph glyph, int index) => numbered ? index : glyph.Character is > ' ' and <= '~' ? glyph.Character - 31 : glyph.Character == '´' ? 125 : 391 + index;
        var strings = List([.. numbered ? ["Adobe", "Identity"] : glyphs.Index().Select(glyph => "g" + glyph.Index)], Encoding.ASCII.GetBytes);
        var set = Bytes(table =>
        {
            table.Byte((byte)names);
            for (var i = 1; i < glyphs.Count;)
            {
                var from = i++;
                while (names > 0 && i < glyphs.Count && Name(glyphs[i], i) == Name(glyphs[i - 1], i - 1) + 1) i++;
                table.U16(Name(glyphs[from], from));
                if (names == 1) table.Byte((byte)(i - from - 1));
                if (names == 2) table.U16(i - from - 1);
            }
        });
        var parts = Bytes(table =>
        {
            table.Byte((byte)(ranges ? 3 : 0));
            if (!ranges)
            {
                foreach (var glyph in glyphs) table.Byte((byte)glyph.Part);
                return;
            }
            var starts = glyphs.Index().Where(glyph => glyph.Index == 0 || glyphs[glyph.Index - 1].Part != glyph.Item.Part).ToArray();
            table.U16(starts.Length);
            foreach (var (index, glyph) in starts) table.U16(index).Byte((byte)glyph.Part);
            table.U16(glyphs.Count);
        });
        var outlines = List(glyphs, glyph => Code(glyph.Outline));
        // Every hidden dictionary: the width taken for granted, the one others count from, and where the pieces are, right behind it.
        var hidden = own.Select(pieces => Bytes(table => Place(Place(Place(table, 333).Byte(20), 600).Byte(21), 18).Byte(19).Bytes(List(pieces, Code)))).ToArray();
        byte[] head = [1, 0, 4, 4, .. List(["Made"], Encoding.ASCII.GetBytes)], common = List(shared, Code);
        byte[] Build(int start) // the places are all as long, whatever they say
        {
            int charset = start, select = charset + set.Length, glyphData = select + parts.Length, first = glyphData + outlines.Length, dictionaries = first + hidden.Sum(one => one.Length);
            byte[] Hidden(int index) => Bytes(table => Place(Place(table, 18), first + hidden.Take(index).Sum(one => one.Length)).Byte(18));
            var top = Bytes(table =>
            {
                if (numbered) Place(Place(Place(table, 391), 392), 0).Byte(12).Byte(30);
                table.Bytes(more);
                if (unitsPerEm == 2048) Matrix(table, "00048828125"); // 1/2048
                Place(table, charset).Byte(15);
                Place(table, glyphData).Byte(17);
                if (!numbered) table.Bytes(Hidden(0));
                else Place(Place(table, dictionaries).Byte(12).Byte(36), select).Byte(12).Byte(37);
            });
            return [.. head, .. List([top], one => one), .. strings, .. common, .. set, .. parts, .. outlines, .. hidden.SelectMany(one => one), .. List([.. Enumerable.Range(0, own.Length)], Hidden)];
        }
        var body = set.Length + parts.Length + outlines.Length + hidden.Sum(one => one.Length) + List([.. Enumerable.Range(0, own.Length)], _ => new byte[11]).Length;
        return Build(Build(0).Length - body);
    }

    /// <summary>A matrix that scales by a number given with its places after the point.</summary>
    public static ByteWriter Matrix(ByteWriter table, string places)
    {
        for (var i = 0; i < 6; i++)
            if (i is 0 or 3) table.Byte(30).Bytes(Convert.FromHexString("0A" + places + (places.Length % 2 == 0 ? "FF" : "F")));
            else table.Byte(139);
        return table.Byte(12).Byte(7);
    }

    public static byte[] Bytes(Action<ByteWriter> write)
    {
        var bytes = new ByteWriter();
        write(bytes);
        return bytes.ToArray();
    }

    private static ByteWriter Place(ByteWriter table, int value) => table.Byte(29).U32((uint)value);

    private static byte[] List<T>(IReadOnlyList<T> items, Func<T, byte[]> write) => Bytes(table =>
    {
        table.U16(items.Count);
        if (items.Count == 0) return;
        var data = items.Select(write).ToArray();
        var at = 1;
        table.Byte(4).U32(1);
        foreach (var one in data) table.U32((uint)(at += one.Length));
        foreach (var one in data) table.Bytes(one);
    });

    private static void Number(ByteWriter code, int value)
    {
        var size = Math.Abs(value) - 108;
        if (size < 0) code.Byte((byte)(value + 139));
        else if (size < 1024) code.Byte((byte)((value > 0 ? 247 : 251) + (size >> 8))).Byte((byte)size);
        else code.Byte(28).U16(value);
    }
}
