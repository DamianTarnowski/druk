using System.Buffers.Binary;
using Druk.Pdf;
using static Druk.Shape;

namespace Druk.Typography;

/// <summary>
/// Outlines of the letters of one font as lines and curves, for what has to be drawn without the font. They are in units of the font, and places are counted
/// upwards from the line the letters stand on. TrueType outlines after the chapter <c>glyf</c> of OpenType, PostScript ones after Adobe Technical Note 5177.
/// </summary>
internal sealed class GlyphReader(Font font)
{
    private const int Deepest = 8, MostParts = 256, MostPoints = 100_000; // of one glyph; real ones have a few hundred points
    private const int MostBytes = 4 * 1024 * 1024;

    /// <summary>A point of a TrueType outline.</summary>
    /// <param name="X">Across.</param>
    /// <param name="Y">Up.</param>
    /// <param name="On">Whether the line goes through it; otherwise it only bends the line.</param>
    /// <param name="Last">Whether a closed line ends here.</param>
    private readonly record struct Dot(double X, double Y, bool On, bool Last);

    private readonly Dictionary<ushort, Step[]> _known = [];
    private readonly ByteWriter _code = new(256);
    private readonly List<Dot> _dots = [];
    private OutlineWriter? _writer;
    private int _parts;

    /// <summary>How many glyphs have been read.</summary>
    public int Count => _known.Count;

    public Step[] Outline(ushort glyph) => _known.TryGetValue(glyph, out var known) ? known : _known[glyph] = font.Compact is { } compact ? OfCompact(compact, glyph) : OfTrueType(glyph);

    /// <summary>The frame around all points of a TrueType outline, and how many there are.</summary>
    public (int[] Box, int Points) Frame(ushort glyph)
    {
        _dots.Clear();
        _parts = 0;
        double aside = 0;
        Collect(glyph, 0, ref aside);
        if (_dots.Count == 0) return ([0, 0, 0, 0], _parts);
        double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
        foreach (var dot in _dots) (left, bottom, right, top) = (Math.Min(left, dot.X), Math.Min(bottom, dot.Y), Math.Max(right, dot.X), Math.Max(top, dot.Y));
        return ([Whole(left), Whole(bottom), Whole(right), Whole(top)], _parts + _dots.Count);

        static int Whole(double value) => Variation.Round(Math.Clamp(value, -1e6, 1e6));
    }

    /// <summary>All points of a TrueType outline, also those that only bend its lines.</summary>
    public List<Point> Places(ushort glyph)
    {
        Frame(glyph);
        return [.. _dots.Select(dot => new Point(dot.X, dot.Y))];
    }

    private Step[] OfTrueType(ushort glyph)
    {
        _dots.Clear();
        _parts = 0;
        double aside = 0;
        Collect(glyph, 0, ref aside);
        var steps = new List<Step>(_dots.Count + 8);
        for (int from = 0, to; from < _dots.Count; from = to)
        {
            for (to = from; !_dots[to].Last;) to++;
            to++;
            Close(steps, from, to, aside);
        }
        return [.. steps];
    }

    /// <summary>One closed line. Between two points that only bend it, it goes through their middle.</summary>
    private void Close(List<Step> steps, int from, int to, double aside)
    {
        var count = to - from;
        if (count < 2) return; // some fonts have single points to hang accents on
        var first = 0;
        while (first < count && !_dots[from + first].On) first++;
        Point start = first < count ? At(first) : Middle(At(0), At(count - 1)), here = start;
        if (first == count) first = count - 1;
        steps.Add(Step.Move(start.X, start.Y));
        for (var i = 1; i <= count; i++)
        {
            var one = (first + i) % count;
            var place = At(one);
            if (_dots[from + one].On)
            {
                if (i < count) steps.Add(Step.Line(place.X, place.Y)); // the way back to the start comes with the end
                here = place;
                continue;
            }
            var next = (one + 1) % count;
            var end = i == count ? start : _dots[from + next].On ? At(next) : Middle(place, At(next));
            steps.Add(Step.Curve(here.X + (place.X - here.X) * 2 / 3, here.Y + (place.Y - here.Y) * 2 / 3, end.X + (place.X - end.X) * 2 / 3, end.Y + (place.Y - end.Y) * 2 / 3, end.X, end.Y));
            here = end;
            if (i < count && _dots[from + next].On) i++;
        }
        steps.Add(Step.Close);

        Point At(int index) => new(_dots[from + index].X + aside, _dots[from + index].Y);

        static Point Middle(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    }

    /// <param name="glyph">The glyph or a part of one.</param>
    /// <param name="depth">How many glyphs it is a part of.</param>
    /// <param name="aside">How far to move all of it, so that it starts as far from the pen as the table of widths says.</param>
    private void Collect(ushort glyph, int depth, ref double aside)
    {
        const int WideNumbers = 0x0001, Places = 0x0002, OneScale = 0x0008, More = 0x0020, TwoScales = 0x0040, Matrix = 0x0080, OwnWidth = 0x0200, ScaledPlaces = 0x0800;
        if (depth > Deepest || ++_parts > MostParts) throw Damaged();
        var bytes = font.GlyphData(glyph).ToArray();
        if (bytes.Length < 10) return; // a space
        var data = new FontTable(bytes, 0, bytes.Length);
        aside = font.Bearing(glyph) - data.S16(2);
        int contours = data.S16(0);
        if (contours >= 0)
        {
            Simple(data, contours);
            return;
        }
        var whole = _dots.Count; // points are counted from the start of this glyph, also when it is a part of another
        for (var at = 10; ;)
        {
            int flags = data.U16(at), part = data.U16(at + 2), first, second;
            if (part >= font.GlyphCount) throw new DamagedFontException("The font builds a glyph from one it does not have.");
            at += 4;
            var places = (flags & Places) != 0;
            if ((flags & WideNumbers) != 0)
            {
                (first, second) = places ? ((int)data.S16(at), (int)data.S16(at + 2)) : (data.U16(at), data.U16(at + 2));
                at += 4;
            }
            else
            {
                (first, second) = places ? ((int)(sbyte)data.U8(at), (int)(sbyte)data.U8(at + 1)) : (data.U8(at), data.U8(at + 1));
                at += 2;
            }
            double a = 1, b = 0, c = 0, d = 1;
            if ((flags & OneScale) != 0) a = d = Scale(0);
            else if ((flags & TwoScales) != 0) (a, d) = (Scale(0), Scale(1));
            else if ((flags & Matrix) != 0) (a, b, c, d) = (Scale(0), Scale(1), Scale(2), Scale(3));
            at += (flags & OneScale) != 0 ? 2 : (flags & TwoScales) != 0 ? 4 : (flags & Matrix) != 0 ? 8 : 0;

            var start = _dots.Count;
            double own = 0;
            Collect((ushort)part, depth + 1, ref own);
            if ((flags & OwnWidth) != 0) aside = own;
            double x = first, y = second;
            if (places && (flags & ScaledPlaces) != 0) (x, y) = (x * Math.Sqrt(a * a + b * b), y * Math.Sqrt(c * c + d * d));
            for (var i = start; i < _dots.Count; i++) _dots[i] = _dots[i] with { X = _dots[i].X * a + _dots[i].Y * c, Y = _dots[i].X * b + _dots[i].Y * d };
            if (!places) // a point of the part goes where a point of what is there already lies
            {
                first += whole;
                if (first >= start || start + second >= _dots.Count) throw Damaged();
                (x, y) = (_dots[first].X - _dots[start + second].X, _dots[first].Y - _dots[start + second].Y);
            }
            for (var i = start; i < _dots.Count; i++) _dots[i] = _dots[i] with { X = _dots[i].X + x, Y = _dots[i].Y + y };
            if ((flags & More) == 0) return;

            double Scale(int index) => data.S16(at + 2 * index) / 16_384.0;
        }
    }

    private void Simple(FontTable data, int contours)
    {
        const int On = 0x01, ShortX = 0x02, ShortY = 0x04, Repeat = 0x08, SameX = 0x10, SameY = 0x20;
        if (contours == 0) return;
        var count = data.U16(8 + 2 * contours) + 1;
        if (_dots.Count + count > MostPoints) throw Damaged();
        var at = 12 + 2 * contours + data.U16(10 + 2 * contours);
        var flags = new byte[count];
        for (var i = 0; i < count;)
        {
            var flag = data.U8(at++);
            var times = (flag & Repeat) != 0 ? data.U8(at++) + 1 : 1;
            if (times > count - i) throw Damaged();
            flags.AsSpan(i, times).Fill(flag);
            i += times;
        }
        var across = new int[count];
        for (int i = 0, x = 0; i < count; i++) across[i] = x += Next(flags[i], ShortX, SameX);
        var start = _dots.Count;
        for (int i = 0, y = 0; i < count; i++) _dots.Add(new(across[i], y += Next(flags[i], ShortY, SameY), (flags[i] & On) != 0, false));
        for (int i = 0, before = -1; i < contours; i++)
        {
            int last = data.U16(10 + 2 * i);
            if (last <= before || last >= count) throw Damaged();
            _dots[start + last] = _dots[start + last] with { Last = true };
            before = last;
        }

        int Next(byte flag, int isShort, int same)
        {
            if ((flag & isShort) != 0) return (flag & same) != 0 ? data.U8(at++) : -data.U8(at++);
            if ((flag & same) != 0) return 0;
            at += 2;
            return data.S16(at - 2);
        }
    }

    /// <summary>The program that draws the glyph, once <see cref="OutlineWriter"/> has made it as simple as it gets: numbers and what to draw with them.</summary>
    private Step[] OfCompact(CompactFont compact, ushort glyph)
    {
        _writer ??= new(compact, _code, MostBytes);
        _code.Clear();
        _writer.Write(glyph, null);
        var steps = new List<Step>();
        Span<double> all = stackalloc double[48];
        int count = 0, at = 0;
        double x = 0, y = 0;
        var open = false;
        for (var code = _code.Written; at < code.Length;)
        {
            int first = code[at++];
            if (first is 28 or >= 32)
            {
                all[count++] = first switch
                {
                    28 => BinaryPrimitives.ReadInt16BigEndian(code[at..]),
                    255 => BinaryPrimitives.ReadInt32BigEndian(code[at..]) / 65_536.0,
                    >= 251 => (251 - first) * 256 - code[at] - 108,
                    >= 247 => (first - 247) * 256 + code[at] + 108,
                    _ => first - 139,
                };
                at += first switch { 28 => 2, 255 => 4, >= 247 => 1, _ => 0 };
                continue;
            }
            if (first == 12) first = 1200 + code[at++];
            var n = all[..count];
            count = 0;
            switch (first)
            {
                case 14 or 21 or 22 or 4:
                    if (open) steps.Add(Step.Close);
                    open = first != 14;
                    if (!open) break;
                    (x, y) = (x + (first == 4 ? 0 : n[0]), y + (first == 22 ? 0 : n[^1]));
                    steps.Add(Step.Move(x, y));
                    break;
                case 5:
                    for (var i = 0; i < n.Length; i += 2) Line(n[i], n[i + 1]);
                    break;
                case 6 or 7:
                    for (var i = 0; i < n.Length; i++)
                        if (i % 2 == 0 == (first == 6)) Line(n[i], 0);
                        else Line(0, n[i]);
                    break;
                case 8 or 24:
                    for (var i = 0; i + 6 <= n.Length; i += 6) Curve(n[i], n[i + 1], n[i + 2], n[i + 3], n[i + 4], n[i + 5]);
                    if (first == 24) Line(n[^2], n[^1]);
                    break;
                case 25:
                    for (var i = 0; i < n.Length - 6; i += 2) Line(n[i], n[i + 1]);
                    Curve(n[^6], n[^5], n[^4], n[^3], n[^2], n[^1]);
                    break;
                case 26 or 27:
                    for (var i = n.Length % 4; i < n.Length; i += 4)
                    {
                        var other = i == 1 ? n[0] : 0;
                        if (first == 26) Curve(other, n[i], n[i + 1], n[i + 2], 0, n[i + 3]);
                        else Curve(n[i], other, n[i + 1], n[i + 2], n[i + 3], 0);
                    }
                    break;
                case 30 or 31:
                    var across = first == 31;
                    for (var i = 0; i + 4 <= n.Length; i += 4, across = !across)
                    {
                        var other = i + 5 == n.Length ? n[^1] : 0;
                        if (across) Curve(n[i], 0, n[i + 1], n[i + 2], other, n[i + 3]);
                        else Curve(0, n[i], n[i + 1], n[i + 2], n[i + 3], other);
                    }
                    break;
                case 1234:
                    Curve(n[0], 0, n[1], n[2], n[3], 0);
                    Curve(n[4], 0, n[5], -n[2], n[6], 0);
                    break;
                case 1235:
                    Curve(n[0], n[1], n[2], n[3], n[4], n[5]);
                    Curve(n[6], n[7], n[8], n[9], n[10], n[11]);
                    break;
                case 1236:
                    Curve(n[0], n[1], n[2], n[3], n[4], 0);
                    Curve(n[5], 0, n[6], n[7], n[8], -(n[1] + n[3] + n[7]));
                    break;
                case 1237:
                    double wide = n[0] + n[2] + n[4] + n[6] + n[8], high = n[1] + n[3] + n[5] + n[7] + n[9];
                    Curve(n[0], n[1], n[2], n[3], n[4], n[5]);
                    if (Math.Abs(wide) > Math.Abs(high)) Curve(n[6], n[7], n[8], n[9], n[10], -high);
                    else Curve(n[6], n[7], n[8], n[9], -wide, n[10]);
                    break;
            }
        }
        return [.. steps];

        void Line(double dx, double dy) => steps.Add(Step.Line(x += dx, y += dy));

        void Curve(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            double firstX = x + x1, firstY = y + y1, secondX = firstX + x2, secondY = firstY + y2;
            (x, y) = (secondX + x3, secondY + y3);
            steps.Add(Step.Curve(firstX, firstY, secondX, secondY, x, y));
        }
    }

    private static DamagedFontException Damaged() => new("The font has a damaged outline.");
}
