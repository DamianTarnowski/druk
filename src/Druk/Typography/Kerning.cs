using System.Numerics;

namespace Druk.Typography;

/// <summary>
/// How much closer two neighbouring glyphs stand. Newer fonts say it in <c>GPOS</c>, older ones in <c>kern</c>; when both are there the newer one counts,
/// as in browsers. Only pairs are read, which is all that Latin, Greek and Cyrillic text needs.
/// </summary>
internal sealed class Kerning
{
    private const int MostSubtables = 2000; // the largest fonts have a few hundred

    private readonly FontTable _gpos, _pairs;
    private readonly int[][] _lookups = [];
    private readonly int _pairCount;

    public Kerning(FontTable gpos, FontTable kern)
    {
        if (gpos.Length >= 10)
        {
            _gpos = gpos;
            _lookups = ReadLookups(gpos);
        }
        if (_lookups.Length > 0 || kern.Length < 4 || kern.U16(0) != 0) return;
        var at = 4;
        for (var i = 0; i < kern.U16(2) && at + 14 <= kern.Length; i++)
        {
            var length = kern.U16(at + 2);
            if (kern.U16(at + 4) is var coverage && coverage >> 8 == 0 && (coverage & 7) == 1)
            {
                _pairs = kern.From(at + 14);
                // The length has only 16 bits and overflows in large fonts, so the count is held to what is really there.
                _pairCount = Math.Min(kern.U16(at + 6), _pairs.Length / 6);
                return;
            }
            if (length < 6) return;
            at += length;
        }
    }

    public int Between(ushort left, ushort right)
    {
        var total = 0;
        foreach (var lookup in _lookups)
            foreach (var subtable in lookup)
                if (InSubtable(_gpos.From(subtable), left, right) is { } value)
                {
                    total += value;
                    break; // the first subtable that knows the pair settles it
                }
        if (_pairCount == 0) return total;
        var wanted = (uint)left << 16 | right;
        for (int low = 0, high = _pairCount - 1; low <= high;)
        {
            var middle = (low + high) / 2;
            var pair = _pairs.U32(6 * middle);
            if (pair == wanted) return _pairs.S16(6 * middle + 4);
            if (pair < wanted) low = middle + 1;
            else high = middle - 1;
        }
        return total;
    }

    /// <summary>Places of all pair subtables behind the 'kern' feature of the scripts Druk sets, one array for each lookup, in the order they apply.</summary>
    private static int[][] ReadLookups(FontTable gpos)
    {
        var scripts = gpos.From(gpos.U16(4));
        var features = gpos.From(gpos.U16(6));
        var lookups = gpos.From(gpos.U16(8));
        var used = new SortedSet<int>();
        var steps = 0;
        for (var i = 0; i < scripts.U16(0); i++)
        {
            if (scripts.U32(2 + 6 * i) is not (0x44464C54 or 0x6C61746E or 0x6379726C or 0x6772656B)) continue; // DFLT, latn, cyrl, grek
            var script = scripts.From(scripts.U16(6 + 6 * i));
            if (script.U16(0) == 0) continue;
            var language = script.From(script.U16(0));
            for (var j = 0; j < language.U16(4); j++)
            {
                Step();
                var record = 2 + 6 * language.U16(6 + 2 * j);
                if (features.U32(record) != 0x6B65726E) continue; // kern
                var feature = features.From(features.U16(record + 4));
                for (var k = 0; k < feature.U16(2); k++)
                {
                    Step();
                    used.Add(feature.U16(4 + 2 * k));
                }
            }
        }
        var found = new List<int[]>();
        var subtables = 0;
        foreach (var index in used)
        {
            if (index >= lookups.U16(0)) continue;
            var start = gpos.U16(8) + lookups.U16(2 + 2 * index);
            var lookup = gpos.From(start);
            var kind = lookup.U16(0);
            if (kind is not (2 or 9)) continue;
            var places = new List<int>();
            for (var i = 0; i < lookup.U16(4); i++)
            {
                var place = start + lookup.U16(6 + 2 * i);
                if (kind == 9) // the subtable lies too far away for a short offset
                {
                    if (gpos.U16(place + 2) != 2) continue;
                    place = checked(place + gpos.From(place).Size(4));
                }
                if (place >= gpos.Length) continue;
                if (++subtables > MostSubtables) throw new DamagedFontException("The font has far too many kerning tables.");
                places.Add(place);
            }
            if (places.Count > 0) found.Add([.. places]);
        }
        return [.. found];

        // Any number of entries may point to one place, so a small table can ask for a great deal of work.
        void Step()
        {
            if (++steps > 100_000) throw new DamagedFontException("The font has far too many kerning features.");
        }
    }

    private static int? InSubtable(FontTable table, ushort left, ushort right)
    {
        var covered = Coverage(table.From(table.U16(2)), left);
        if (covered < 0) return null;
        int first = table.U16(4), second = table.U16(6);
        int firstSize = 2 * BitOperations.PopCount((uint)first), secondSize = 2 * BitOperations.PopCount((uint)second);
        var advance = (first & 4) != 0 ? 2 * BitOperations.PopCount((uint)first & 3) : -1; // the horizontal advance, after two values that may be missing
        switch (table.U16(0))
        {
            case 1:
                if (covered >= table.U16(8)) return null;
                var set = table.From(table.U16(10 + 2 * covered));
                var size = 2 + firstSize + secondSize;
                for (int low = 0, high = set.U16(0) - 1; low <= high;)
                {
                    var middle = (low + high) / 2;
                    var glyph = set.U16(2 + size * middle);
                    if (glyph == right) return advance < 0 ? 0 : set.S16(2 + size * middle + 2 + advance);
                    if (glyph < right) low = middle + 1;
                    else high = middle - 1;
                }
                return null;
            case 2:
                int leftClass = Class(table.From(table.U16(8)), left), rightClass = Class(table.From(table.U16(10)), right);
                if (leftClass >= table.U16(12) || rightClass >= table.U16(14)) return null;
                return advance < 0 ? 0 : table.S16((int)Math.Min(int.MaxValue, 16 + ((long)leftClass * table.U16(14) + rightClass) * (firstSize + secondSize) + advance));
            default:
                return null;
        }
    }

    private static int Coverage(FontTable table, ushort glyph)
    {
        var ranges = table.U16(0) == 2;
        for (int low = 0, high = table.U16(2) - 1; low <= high;)
        {
            var middle = (low + high) / 2;
            var at = 4 + (ranges ? 6 : 2) * middle;
            if (glyph < table.U16(at)) high = middle - 1;
            else if (glyph > table.U16(ranges ? at + 2 : at)) low = middle + 1;
            else return ranges ? table.U16(at + 4) + glyph - table.U16(at) : middle;
        }
        return -1;
    }

    private static int Class(FontTable table, ushort glyph)
    {
        if (table.U16(0) == 1)
        {
            var at = glyph - table.U16(2);
            return at >= 0 && at < table.U16(4) ? table.U16(6 + 2 * at) : 0;
        }
        for (int low = 0, high = table.U16(2) - 1; low <= high;)
        {
            var middle = (low + high) / 2;
            var at = 4 + 6 * middle;
            if (glyph < table.U16(at)) high = middle - 1;
            else if (glyph > table.U16(at + 2)) low = middle + 1;
            else return table.U16(at + 4);
        }
        return 0;
    }
}
