using System.Numerics;

namespace Druk.Typography;

/// <summary>Scripts Druk sets. A font may kern each in its own way.</summary>
internal enum Script { Latin, Cyrillic, Greek }

/// <summary>
/// How much closer two neighbouring glyphs stand. Newer fonts say it in <c>GPOS</c>, older ones in <c>kern</c>; when both are there the newer one counts,
/// as in browsers. Only pairs are read, and of them only the advances, which is all that Latin, Greek and Cyrillic text needs.
/// </summary>
internal sealed class Kerning
{
    private const int MostSubtables = 2000; // the largest fonts have a few hundred

    private readonly FontTable _gpos;
    private readonly int[][][] _lookups = []; // for each script the lookups in the order they apply, for each lookup its subtables
    private readonly List<(FontTable Pairs, int Count, bool Instead)> _older = [];

    private readonly Variation? _at;

    public Kerning(FontTable gpos, FontTable kern, Variation? at = null)
    {
        _at = at;
        if (gpos.Length >= 10)
        {
            _gpos = gpos;
            _lookups = ReadLookups(gpos, at?.Features(gpos) ?? []);
        }
        if (_lookups.Any(script => script.Length > 0) || kern.Length < 4 || kern.U16(0) != 0) return;
        var place = 4;
        for (var i = 0; i < kern.U16(2) && place + 14 <= kern.Length; i++)
        {
            int length = kern.U16(place + 2), coverage = kern.U16(place + 4);
            if (coverage >> 8 == 0)
            {
                var pairs = kern.From(place + 14);
                // The length has only 16 bits and overflows in large fonts, so the count is held to what is really there.
                var count = Math.Min(kern.U16(place + 6), pairs.Length / 6);
                length = Math.Max(length, 14 + 6 * count);
                if ((coverage & 7) == 1) _older.Add((pairs, count, (coverage & 8) != 0)); // along the line, and not the least a pair may have
                if (_older.Count > 100) throw new DamagedFontException("The font has far too many kerning tables.");
            }
            if (length < 6) return;
            place += length;
        }
    }

    /// <summary>What two neighbours add to their advances. <paramref name="taken"/> has a bit for each lookup that has used the left one up as the end of a pair.</summary>
    public (int Left, int Right) Between(Script script, ushort left, ushort right, ref ulong taken)
    {
        int first = 0, second = 0;
        var lookups = _lookups.Length == 0 ? [] : _lookups[(int)script];
        for (var i = 0; i < lookups.Length; i++)
        {
            var bit = 1UL << i;
            if ((taken & bit) != 0)
            {
                taken &= ~bit;
                continue;
            }
            foreach (var subtable in lookups[i])
                if (InSubtable(_gpos.From(subtable), left, right) is var (one, two, both))
                {
                    (first, second) = (first + one, second + two);
                    if (both) taken |= bit;
                    break; // the first subtable that knows the pair settles it
                }
        }
        foreach (var (pairs, count, instead) in _older)
            if (InPairs(pairs, count, left, right) is { } value) first = instead ? value : first + value;
        return (first, second);
    }

    private static int? InPairs(FontTable pairs, int count, ushort left, ushort right)
    {
        var wanted = (uint)left << 16 | right;
        for (int low = 0, high = count - 1; low <= high;)
        {
            var middle = (low + high) / 2;
            var pair = pairs.U32(6 * middle);
            if (pair == wanted) return pairs.S16(6 * middle + 4);
            if (pair < wanted) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }

    /// <param name="gpos">The table.</param>
    /// <param name="others">Features that are others at this place of a variable font.</param>
    private static int[][][] ReadLookups(FontTable gpos, Dictionary<int, FontTable> others)
    {
        const uint Default = 0x44464C54, Latin = 0x6C61746E, Cyrillic = 0x6379726C, Greek = 0x6772656B; // DFLT, latn, cyrl, grek
        var known = new Dictionary<int, int[]>(); // scripts mostly share their lookups
        int steps = 0, subtables = 0;
        return [.. new[] { Latin, Cyrillic, Greek }.Select(ForScript)];

        // Any number of entries may point to one place, so a small table can ask for a great deal of work.
        void Step()
        {
            if (++steps > 100_000) throw new DamagedFontException("The font has far too many kerning features.");
        }

        int[][] ForScript(uint wanted)
        {
            var scripts = gpos.From(gpos.U16(4));
            FontTable? own = null, common = null, latin = null;
            for (var i = 0; i < scripts.U16(0); i++)
            {
                Step();
                var tag = scripts.U32(2 + 6 * i);
                if (tag != wanted && tag is not (Default or Latin)) continue;
                var place = scripts.From(scripts.U16(6 + 6 * i));
                if (tag == wanted) own ??= place;
                else if (tag == Default) common ??= place;
                else latin ??= place;
            }
            if ((own ?? common ?? latin) is not { } script || script.U16(0) == 0) return [];
            var language = script.From(script.U16(0));
            var features = gpos.From(gpos.U16(6));
            var used = new SortedSet<int>();
            for (var j = 0; j < language.U16(4); j++)
            {
                Step();
                var number = language.U16(6 + 2 * j);
                var record = 2 + 6 * number;
                if (features.U32(record) != 0x6B65726E) continue; // kern
                var feature = others.TryGetValue(number, out var other) ? other : features.From(features.U16(record + 4));
                for (var k = 0; k < feature.U16(2); k++)
                {
                    Step();
                    used.Add(feature.U16(4 + 2 * k));
                }
            }
            var found = used.Select(Lookup).Where(places => places.Length > 0).ToArray();
            return found.Length <= 64 ? found : throw new DamagedFontException("The font has far too many kerning tables.");
        }

        // The places of the pair subtables of a lookup.
        int[] Lookup(int index)
        {
            if (known.TryGetValue(index, out var places)) return places;
            var lookups = gpos.From(gpos.U16(8));
            if (index >= lookups.U16(0)) return known[index] = [];
            var start = gpos.U16(8) + lookups.U16(2 + 2 * index);
            var lookup = gpos.From(start);
            var kind = lookup.U16(0);
            if (kind is not (2 or 9)) return known[index] = [];
            var found = new List<int>();
            for (var i = 0; i < lookup.U16(4); i++)
            {
                Step();
                var place = start + lookup.U16(6 + 2 * i);
                if (kind == 9) // the subtable lies too far away for a short offset
                {
                    if (gpos.U16(place + 2) != 2) continue;
                    place += gpos.From(place).Size(4); // which lies inside the table
                }
                if (place >= gpos.Length) continue;
                if (++subtables > MostSubtables) throw new DamagedFontException("The font has far too many kerning tables.");
                found.Add(place);
            }
            return known[index] = [.. found];
        }
    }

    /// <summary>What a pair adds to the first and to the second advance, and whether the second glyph is used up by it.</summary>
    private (int Left, int Right, bool Both)? InSubtable(FontTable table, ushort left, ushort right)
    {
        var covered = Coverage(table.From(table.U16(2)), left);
        if (covered < 0) return null;
        int first = table.U16(4), second = table.U16(6);
        int firstSize = 2 * BitOperations.PopCount((uint)first), secondSize = 2 * BitOperations.PopCount((uint)second);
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
                    if (glyph == right) return Values(set, 2 + size * middle + 2);
                    if (glyph < right) low = middle + 1;
                    else high = middle - 1;
                }
                return null;
            case 2:
                int leftClass = Class(table.From(table.U16(8)), left), rightClass = Class(table.From(table.U16(10)), right);
                if (leftClass >= table.U16(12) || rightClass >= table.U16(14)) return null;
                return Values(table, (int)Math.Min(int.MaxValue / 2, 16 + ((long)leftClass * table.U16(14) + rightClass) * (firstSize + secondSize)));
            default:
                return null;
        }

        (int, int, bool) Values(FontTable from, int at) => (Advance(from, at, first), Advance(from, at + firstSize, second), second != 0);

        // The horizontal advance comes after two values that may be missing, and what it gains in a variable font after four and two more.
        int Advance(FontTable from, int at, int format)
        {
            var value = (format & 4) == 0 ? 0 : from.S16(at + 2 * BitOperations.PopCount((uint)format & 3));
            return _at is not null && (format & 0x40) != 0 && from.U16(at + 2 * BitOperations.PopCount((uint)format & 0x3F)) is > 0 and var device ? value + _at.Change(from.From(device)) : value;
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
