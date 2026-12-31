using Druk.Typography;

namespace Druk.Formulas;

/// <summary>The measures a font gives for formulas, in the order in which the table <c>MATH</c> has them.</summary>
internal enum Constant
{
    Leading, AxisHeight, AccentBaseHeight, FlattenedAccentBaseHeight, SubscriptShiftDown, SubscriptTopMax, SubscriptBaselineDropMin, SuperscriptShiftUp, SuperscriptShiftUpCramped,
    SuperscriptBottomMin, SuperscriptBaselineDropMax, SubSuperscriptGapMin, SuperscriptBottomMaxWithSubscript, SpaceAfterScript, UpperLimitGapMin, UpperLimitBaselineRiseMin,
    LowerLimitGapMin, LowerLimitBaselineDropMin, StackTopShiftUp, StackTopDisplayStyleShiftUp, StackBottomShiftDown, StackBottomDisplayStyleShiftDown, StackGapMin,
    StackDisplayStyleGapMin, StretchStackTopShiftUp, StretchStackBottomShiftDown, StretchStackGapAboveMin, StretchStackGapBelowMin, FractionNumeratorShiftUp,
    FractionNumeratorDisplayStyleShiftUp, FractionDenominatorShiftDown, FractionDenominatorDisplayStyleShiftDown, FractionNumeratorGapMin, FractionNumDisplayStyleGapMin,
    FractionRuleThickness, FractionDenominatorGapMin, FractionDenomDisplayStyleGapMin, SkewedFractionHorizontalGap, SkewedFractionVerticalGap, OverbarVerticalGap,
    OverbarRuleThickness, OverbarExtraAscender, UnderbarVerticalGap, UnderbarRuleThickness, UnderbarExtraDescender, RadicalVerticalGap, RadicalDisplayStyleVerticalGap,
    RadicalRuleThickness, RadicalExtraAscender, RadicalKernBeforeDegree, RadicalKernAfterDegree,
}

/// <summary>A corner of a glyph where a script may stand, in the order of the table.</summary>
internal enum Corner { TopRight, TopLeft, BottomRight, BottomLeft }

/// <summary>A piece of a sign that is put together from several.</summary>
/// <param name="Glyph">The piece.</param>
/// <param name="Start">How much of its start may lie under the piece before.</param>
/// <param name="End">How much of its end may lie under the next one.</param>
/// <param name="Length">Its whole length.</param>
/// <param name="Repeats">Whether it may be left out or stand there many times.</param>
internal readonly record struct Part(ushort Glyph, int Start, int End, int Length, bool Repeats);

/// <summary>
/// The table <c>MATH</c> of a font (OpenType, chapter MATH), with the shapes of letters for small scripts and for letters under accents from <c>GSUB</c>, and how far the
/// outlines reach. Everything is in units of the font. One stands for one font and serves any number of threads.
/// </summary>
internal sealed class MathTable
{
    private const int MostSizes = 100, MostParts = 32; // of one sign; real fonts have some 13 sizes and 5 parts

    private readonly FontTable _table, _slants, _hooks, _kerns, _variants;
    private readonly int[] _constants = new int[Enum.GetValues<Constant>().Length];
    private readonly Dictionary<ushort, ushort[]> _small, _undotted, _flat;
    private readonly GlyphReader _outlines;
    private readonly Dictionary<ushort, Ink> _inks = [];
    private readonly Lock _reading = new();

    /// <summary>How far an outline reaches: to the left and right of the pen, and below and above the line.</summary>
    public readonly record struct Ink(double Left, double Bottom, double Right, double Top);

    public MathTable(Font font)
    {
        Font = font;
        _outlines = new(font);
        _table = font.Extra("MATH");
        if (!_table.Exists) throw new DamagedFontException($"The font {font.Name} has no table MATH, which says how formulas are set. Fonts made for mathematics have it.");
        if (_table.U16(0) != 1) throw new DamagedFontException("The font has a table MATH of an unknown version.");
        var constants = _table.From(_table.U16(4));
        (ScriptScale, SmallestScale) = (Share(constants.S16(0)), Share(constants.S16(2)));
        (LeastDelimiter, LeastOperator) = (constants.U16(4), constants.U16(6));
        for (var i = 0; i < _constants.Length; i++) _constants[i] = constants.S16(8 + 4 * i);
        DegreeRise = Math.Clamp((int)constants.S16(8 + 4 * _constants.Length), 0, 100) / 100.0;
        if (_table.U16(6) is > 0 and var about)
        {
            var glyphs = _table.From(about);
            (_slants, _hooks, _kerns) = (At(glyphs, 0), At(glyphs, 2), At(glyphs, 6));
        }
        _variants = At(_table, 8);
        var shapes = font.Extra("GSUB");
        (_small, _undotted, _flat) = (Shapes(shapes, "ssty"), Shapes(shapes, "dtls"), Shapes(shapes, "flac"));

        static FontTable At(FontTable table, int place) => table.U16(place) is > 0 and var offset ? table.From(offset) : default;

        static double Share(int percent) => percent is >= 10 and <= 100 ? percent / 100.0 : throw new DamagedFontException("The font makes scripts of an impossible size.");
    }

    public Font Font { get; }

    /// <summary>How large scripts are, and scripts of scripts.</summary>
    public double ScriptScale { get; }

    /// <inheritdoc cref="ScriptScale"/>
    public double SmallestScale { get; }

    /// <summary>How high at least a bracket is that grows with what it holds.</summary>
    public int LeastDelimiter { get; }

    /// <summary>How high at least a sum or an integral is in a formula on a line of its own.</summary>
    public int LeastOperator { get; }

    /// <summary>How far up a root its degree stands.</summary>
    public double DegreeRise { get; }

    public int this[Constant constant] => _constants[(int)constant];

    /// <summary>How far the top of a slanted glyph leans over its width. Null when the font does not say.</summary>
    public int? Slant(ushort glyph) => _slants.Exists && Covered(_slants, glyph) is >= 0 and var i && i < _slants.U16(2) ? _slants.S16(4 + 4 * i) : null;

    /// <summary>Where across an accent hangs on a glyph, and where an accent is held.</summary>
    public int? Hook(ushort glyph) => _hooks.Exists && Covered(_hooks, glyph) is >= 0 and var i && i < _hooks.U16(2) ? _hooks.S16(4 + 4 * i) : null;

    /// <summary>How much closer a script may stand to a corner of a glyph, at a height.</summary>
    public int Kern(ushort glyph, Corner corner, double height)
    {
        if (!_kerns.Exists || Covered(_kerns, glyph) is not (>= 0 and var i) || i >= _kerns.U16(2) || _kerns.U16(4 + 8 * i + 2 * (int)corner) is not (> 0 and var offset)) return 0;
        var steps = _kerns.From(offset);
        int low = 0, high = steps.U16(0), count = high;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (height < steps.S16(2 + 4 * middle)) high = middle;
            else low = middle + 1;
        }
        return steps.S16(2 + 4 * count + 4 * low);
    }

    /// <summary>The sizes in which the font has a sign, from the smallest, each with its length in the direction in which it grows.</summary>
    public List<(ushort Glyph, int Length)> Sizes(ushort glyph, bool across)
    {
        var sizes = new List<(ushort, int)>();
        if (Construction(glyph, across) is not { Exists: true } table) return sizes;
        for (var i = 0; i < Math.Min((int)table.U16(2), MostSizes); i++) sizes.Add((Known(table.U16(4 + 4 * i)), table.U16(6 + 4 * i)));
        return sizes;
    }

    /// <summary>The pieces of which a sign of any length can be put together, from the bottom or from the left. Empty when it cannot.</summary>
    public Part[] Parts(ushort glyph, bool across)
    {
        if (Construction(glyph, across) is not { Exists: true } table || table.U16(0) is not (> 0 and var offset)) return [];
        var assembly = table.From(offset);
        var parts = new Part[Math.Min((int)assembly.U16(4), MostParts)];
        for (var i = 0; i < parts.Length; i++)
        {
            var at = 6 + 10 * i;
            parts[i] = new(Known(assembly.U16(at)), assembly.U16(at + 2), assembly.U16(at + 4), assembly.U16(at + 6), (assembly.U16(at + 8) & 1) != 0);
        }
        return parts;
    }

    /// <summary>How much two pieces have to lie over each other at least.</summary>
    public int LeastOverlap => _variants.Exists ? _variants.U16(0) : 0;

    /// <summary>The shape of a glyph for a script (1) or a script of a script (2).</summary>
    public ushort Small(ushort glyph, int level) => level > 0 && _small.TryGetValue(glyph, out var found) ? Known(found[Math.Min(level, found.Length) - 1]) : glyph;

    /// <summary>An i or a j without its dot, to have an accent instead.</summary>
    public ushort Undotted(ushort glyph) => _undotted.TryGetValue(glyph, out var found) ? Known(found[0]) : glyph;

    /// <summary>A lower shape of an accent, for a high letter.</summary>
    public ushort Flat(ushort glyph) => _flat.TryGetValue(glyph, out var found) ? Known(found[0]) : glyph;

    /// <summary>Whether a glyph is an upright rectangle, which can be made longer without a change in its shape.</summary>
    public bool IsBar(ushort glyph)
    {
        var (steps, reach) = (Outline(glyph), Reach(glyph));
        return steps.Length is 5 or 6 && reach.Right > reach.Left && reach.Top > reach.Bottom && steps.Count(step => step.Kind == StepKind.Move) == 1
            && steps.All(step => step.Kind == StepKind.Close || step.Kind != StepKind.Curve && (step.End.X == reach.Left || step.End.X == reach.Right) && (step.End.Y == reach.Bottom || step.End.Y == reach.Top));
    }

    /// <summary>How far the outline of a glyph reaches. The points that only bend its curves count too; in fonts made with care they do not lie further out.</summary>
    public Ink Reach(ushort glyph)
    {
        lock (_reading)
        {
            if (_inks.TryGetValue(glyph, out var known)) return known;
            double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
            foreach (var step in _outlines.Outline(glyph))
            {
                if (step.Kind == StepKind.Close) continue;
                if (step.Kind == StepKind.Curve)
                {
                    Take(step.First);
                    Take(step.Second);
                }
                Take(step.End);
            }
            return _inks[glyph] = left > right ? default : new(left, bottom, right, top);

            void Take(Shape.Point place) => (left, bottom, right, top) = (Math.Min(left, place.X), Math.Min(bottom, place.Y), Math.Max(right, place.X), Math.Max(top, place.Y));
        }
    }

    public Shape.Step[] Outline(ushort glyph)
    {
        lock (_reading) return _outlines.Outline(glyph);
    }

    private ushort Known(ushort glyph) => glyph < Font.GlyphCount ? glyph : throw new DamagedFontException("The font asks for a glyph it does not have.");

    private FontTable? Construction(ushort glyph, bool across)
    {
        if (!_variants.Exists || _variants.U16(across ? 4 : 2) is not (> 0 and var coverage)) return null;
        int upright = _variants.U16(6), i = Find(_variants.From(coverage), glyph);
        if (i < 0 || i >= (across ? _variants.U16(8) : upright)) return null;
        return _variants.U16(10 + 2 * (across ? upright + i : i)) is > 0 and var offset ? _variants.From(offset) : null;
    }

    /// <summary>The place of a glyph in a table that begins with its coverage, or less than 0.</summary>
    private static int Covered(FontTable table, ushort glyph) => table.U16(0) is > 0 and var offset ? Find(table.From(offset), glyph) : -1;

    private static int Find(FontTable coverage, ushort glyph)
    {
        var ranges = coverage.U16(0) == 2;
        int low = 0, high = coverage.U16(2) - 1, size = ranges ? 6 : 2;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            int first = coverage.U16(4 + size * middle), last = ranges ? coverage.U16(6 + size * middle) : first;
            if (glyph < first) high = middle - 1;
            else if (glyph > last) low = middle + 1;
            else return ranges ? coverage.U16(8 + size * middle) + glyph - first : middle;
        }
        return -1;
    }

    /// <summary>Glyphs for which a feature has others: one, or several to choose from.</summary>
    private static Dictionary<ushort, ushort[]> Shapes(FontTable table, string feature)
    {
        const int MostSteps = 100_000;
        var found = new Dictionary<ushort, ushort[]>();
        if (table.Length < 10) return found;
        var tag = (uint)(feature[0] << 24 | feature[1] << 16 | feature[2] << 8 | feature[3]);
        var (features, lookups) = (table.From(table.U16(6)), table.From(table.U16(8)));
        var steps = 0;
        var seen = new HashSet<int>();
        for (var i = 0; i < features.U16(0); i++)
        {
            Step();
            if (features.U32(2 + 6 * i) != tag) continue;
            var own = features.From(features.U16(6 + 6 * i));
            for (var j = 0; j < own.U16(2); j++)
            {
                Step();
                if (seen.Add(own.U16(4 + 2 * j)) && own.U16(4 + 2 * j) < lookups.U16(0)) Read(lookups.From(lookups.U16(2 + 2 * own.U16(4 + 2 * j))));
            }
        }
        return found;

        // Many entries may point to one place, so a small table can ask for a great deal of work.
        void Step()
        {
            if (++steps > MostSteps) throw new DamagedFontException("The font has far too many shapes of letters.");
        }

        void Read(FontTable lookup)
        {
            for (var i = 0; i < lookup.U16(4); i++)
            {
                Step();
                var (kind, one) = ((int)lookup.U16(0), lookup.From(lookup.U16(6 + 2 * i)));
                if (kind == 7) (kind, one) = (one.U16(2), one.From(one.Size(4)));
                if (kind is not (1 or 3)) continue;
                var coverage = one.From(one.U16(2));
                var ranges = coverage.U16(0) == 2;
                for (var j = 0; j < coverage.U16(2); j++)
                {
                    int first = coverage.U16(4 + (ranges ? 6 : 2) * j), last = ranges ? coverage.U16(6 + 6 * j) : first, place = ranges ? coverage.U16(8 + 6 * j) : j;
                    for (var glyph = first; glyph <= last; glyph++, place++)
                    {
                        Step();
                        if (kind == 1 && one.U16(0) == 1) found.TryAdd((ushort)glyph, [(ushort)(glyph + one.U16(4))]);
                        else if (place >= one.U16(4)) break;
                        else if (kind == 1) found.TryAdd((ushort)glyph, [one.U16(6 + 2 * place)]);
                        else if (one.From(one.U16(6 + 2 * place)) is var choices && choices.U16(0) is > 0 and var count)
                            found.TryAdd((ushort)glyph, count == 1 ? [choices.U16(2)] : [choices.U16(2), choices.U16(4)]);
                    }
                }
            }
        }
    }
}
