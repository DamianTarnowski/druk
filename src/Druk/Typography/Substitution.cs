namespace Druk.Typography;

/// <summary>
/// Other shapes of letters and digits, which a font keeps in <c>GSUB</c>. Read are single glyphs that stand for others and ligatures; what depends on the letters
/// around, as in Arabic, is not. All three scripts are read together: a glyph of one is not in another.
/// </summary>
internal sealed class Substitution
{
    /// <summary>The features of OpenType, in the order of <see cref="FontFeatures"/>.</summary>
    private static readonly uint[] Tags = [.. new[] { "liga", "tnum", "lnum", "onum", "smcp", "zero" }.Select(tag => (uint)(tag[0] << 24 | tag[1] << 16 | tag[2] << 8 | tag[3]))];

    private readonly SortedSet<int>[] _lookups = [.. Tags.Select(_ => new SortedSet<int>())]; // of every feature
    private readonly Dictionary<int, Dictionary<ushort, ushort>> _singles = []; // of every lookup
    private readonly List<Dictionary<ushort, List<(ushort[] After, ushort Glyph)>>> _ligatures = []; // of every lookup in their order, by the first letter
    private readonly int _longest = 8; // the most letters in a ligature
    private int _steps;

    /// <param name="gsub">The table.</param>
    /// <param name="at">Which of the fonts of a variable font it is.</param>
    public Substitution(FontTable gsub, Variation? at = null) : this(gsub, at, Tags) { }

    private Substitution(FontTable gsub, Variation? at, uint[] tags, int longest = 8)
    {
        if (gsub.Length < 10) return;
        _longest = longest;
        var others = at?.Features(gsub) ?? [];
        var scripts = gsub.From(gsub.U16(4));
        for (var i = 0; i < scripts.U16(0); i++)
        {
            Step();
            if (scripts.U32(2 + 6 * i) is not (0x44464C54 or 0x6C61746E or 0x6379726C or 0x6772656B)) continue; // DFLT, latn, cyrl, grek
            var script = scripts.From(scripts.U16(6 + 6 * i));
            if (script.U16(0) == 0) continue;
            var language = script.From(script.U16(0));
            var features = gsub.From(gsub.U16(6));
            for (var j = 0; j < language.U16(4); j++)
            {
                Step();
                var number = language.U16(6 + 2 * j);
                var record = 2 + 6 * number;
                var which = Array.IndexOf(tags, features.U32(record));
                if (which < 0) continue;
                var feature = others.TryGetValue(number, out var other) ? other : features.From(features.U16(record + 4));
                for (var k = 0; k < feature.U16(2); k++)
                {
                    Step();
                    _lookups[which].Add(feature.U16(4 + 2 * k));
                }
            }
        }
        foreach (var index in _lookups.SelectMany(lookups => lookups).Distinct().Order()) Read(gsub, index);
    }

    /// <summary>
    /// Glyphs that others stand for without being asked, because a variable font draws some letters otherwise when they are heavy or narrow, such as a dollar sign
    /// whose line would fill it. Null when there are none.
    /// </summary>
    public static Dictionary<ushort, ushort>? Always(FontTable gsub, Variation at)
    {
        if (gsub.Length < 10 || at.Features(gsub).Count == 0) return null;
        var all = new Substitution(gsub, at, [0, 0x7276726E, 0x72636C74]); // rvrn and rclt, after the place of the ligatures
        var always = new Dictionary<ushort, ushort>();
        foreach (var lookup in all._lookups.SelectMany(lookups => lookups).Distinct().Order())
        {
            if (!all._singles.TryGetValue(lookup, out var found)) continue;
            foreach (var (from, to) in always)
            {
                all.Step();
                if (found.TryGetValue(to, out var next)) always[from] = next;
            }
            foreach (var (from, to) in found) always.TryAdd(from, to);
        }
        return always.Count > 0 ? always : null;
    }

    /// <summary>Glyphs that several characters make together whether asked or not, such as a family or a flag among emoji.</summary>
    public static Substitution Sequences(FontTable gsub) => new(gsub, null, [0x63636D70], Longest); // ccmp

    /// <summary>The most characters in one of <see cref="Sequences"/>. Two people kissing, each with a colour of skin, are ten.</summary>
    public const int Longest = 16;

    /// <summary>Whether the font has any shapes for one feature.</summary>
    public bool Has(FontFeatures feature)
    {
        for (var i = 0; i < Tags.Length; i++)
            if ((int)feature == 1 << i) return i == 0 ? _ligatures.Count > 0 : _lookups[i].Any(lookup => _singles.TryGetValue(lookup, out var found) && found.Count > 0);
        return false;
    }

    /// <summary>The glyph that stands for another.</summary>
    public ushort Single(ushort glyph, FontFeatures features)
    {
        var used = new SortedSet<int>(); // the order is that of the lookups, whatever feature asks for them
        for (var i = 1; i < Tags.Length; i++) if (((int)features & 1 << i) != 0) used.UnionWith(_lookups[i]);
        foreach (var lookup in used) if (_singles.TryGetValue(lookup, out var found) && found.TryGetValue(glyph, out var other)) glyph = other;
        return glyph;
    }

    /// <summary>
    /// The ligature that begins the glyphs, and how many of them it takes. Every lookup goes over all of them before the next one does. So what one joins, a later one may
    /// join with more, as in fonts that make ffi of ff and i, and what one has taken is gone for the next: the f of tfi, when fi comes before tf.
    /// </summary>
    /// <param name="glyphs">The glyphs, which it uses up.</param>
    public (ushort Glyph, int Count)? Ligature(Span<ushort> glyphs)
    {
        Span<int> counts = stackalloc int[Math.Min(glyphs.Length, Longest)];
        glyphs = glyphs[..counts.Length];
        counts.Fill(1);
        foreach (var lookup in _ligatures)
        {
            var end = 0;
            for (var i = 0; i < glyphs.Length; end++)
            {
                var (glyph, count, next) = (glyphs[i], counts[i], i + 1);
                if (lookup.TryGetValue(glyph, out var known))
                {
                    foreach (var (after, joined) in known)
                    {
                        if (!glyphs[next..].StartsWith(after)) continue;
                        glyph = joined;
                        for (var left = after.Length; left > 0; left--) count += counts[next++];
                        break;
                    }
                }
                (glyphs[end], counts[end], i) = (glyph, count, next);
            }
            glyphs = glyphs[..end];
        }
        return counts[0] > 1 ? (glyphs[0], counts[0]) : null;
    }

    /// <summary>Whether some ligature begins with this glyph.</summary>
    public bool Begins(ushort glyph) => _ligatures.Exists(lookup => lookup.ContainsKey(glyph));

    // Any number of entries may point to one place, so a small table can ask for a great deal of work.
    private void Step()
    {
        if (++_steps > 500_000) throw new DamagedFontException("The font has far too many shapes of letters.");
    }

    private void Read(FontTable gsub, int index)
    {
        var lookups = gsub.From(gsub.U16(8));
        if (index >= lookups.U16(0)) return;
        var lookup = lookups.From(lookups.U16(2 + 2 * index));
        var kind = lookup.U16(0);
        var joined = new Dictionary<ushort, List<(ushort[] After, ushort Glyph)>>();
        for (var i = 0; i < lookup.U16(4); i++)
        {
            Step();
            var table = lookup.From(lookup.U16(6 + 2 * i));
            var own = kind;
            if (kind == 7) // the subtable lies too far away for a short offset
            {
                own = table.U16(2);
                table = table.From(table.Size(4));
            }
            if (own == 4 && _lookups[0].Contains(index)) Ligatures(table, joined);
            else if (own is 1 or 2 or 3) Singles(table, own, index);
        }
        if (joined.Count > 0) _ligatures.Add(joined);
    }

    private void Singles(FontTable table, int kind, int index)
    {
        if (!_singles.TryGetValue(index, out var found)) _singles[index] = found = [];
        var format = table.U16(0);
        foreach (var (place, glyph) in Covered(table.From(table.U16(2))))
        {
            // Of several to choose from it is the first. Where several stand for one, they count only when there is but one of them.
            var other = kind != 1 ? place < table.U16(4) && table.From(table.U16(6 + 2 * place)) is var choices && choices.U16(0) is var count && (kind == 3 ? count > 0 : count == 1) ? choices.U16(2) : glyph
                : format == 1 ? (ushort)(glyph + table.U16(4))
                : place < table.U16(4) ? table.U16(6 + 2 * place) : glyph;
            if (other != glyph) found.TryAdd(glyph, other);
        }
    }

    private void Ligatures(FontTable table, Dictionary<ushort, List<(ushort[] After, ushort Glyph)>> joined)
    {
        foreach (var (place, glyph) in Covered(table.From(table.U16(2))))
        {
            if (place >= table.U16(4)) break;
            var set = table.From(table.U16(6 + 2 * place));
            for (var i = 0; i < set.U16(0); i++)
            {
                Step();
                var ligature = set.From(set.U16(2 + 2 * i));
                if (ligature.U16(2) is not (> 1 and var count) || count > _longest) continue;
                var rest = new ushort[count - 1];
                for (var j = 0; j < rest.Length; j++) rest[j] = ligature.U16(4 + 2 * j);
                if (!joined.TryGetValue(glyph, out var known)) joined[glyph] = known = [];
                known.Add((rest, ligature.U16(0)));
            }
        }
    }

    /// <summary>The glyphs a table speaks of, each with its place there.</summary>
    private IEnumerable<(int Place, ushort Glyph)> Covered(FontTable coverage)
    {
        var ranges = coverage.U16(0) == 2;
        for (var i = 0; i < coverage.U16(2); i++)
        {
            Step();
            if (!ranges)
            {
                yield return (i, coverage.U16(4 + 2 * i));
                continue;
            }
            int first = coverage.U16(4 + 6 * i), last = coverage.U16(6 + 6 * i), place = coverage.U16(8 + 6 * i);
            for (var glyph = first; glyph <= last; glyph++)
            {
                Step();
                yield return (place + glyph - first, (ushort)glyph);
            }
        }
    }
}
