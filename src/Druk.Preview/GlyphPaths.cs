using System.Buffers.Binary;
using Druk.Layout;
using Druk.Pdf;
using Druk.Typography;

namespace Druk.Svg;

/// <summary>
/// Outlines of the glyphs of one font as paths, in the units of the font and counted from the bottom up, as fonts do. TrueType outlines are read from the table
/// <c>glyf</c> (OpenType 1.9); PostScript ones come out of <see cref="OutlineWriter"/>, which leaves only what draws.
/// </summary>
internal sealed class GlyphPaths(Font font)
{
    private const int MostBytes = 64 * 1024 * 1024, Deepest = 16;
    private const int MostSteps = 50_000_000; // for all glyphs of a document, because many parts may point to one outline

    private readonly record struct Place(double X, double Y, bool OnCurve, bool Last);

    private readonly Dictionary<ushort, byte[]> _known = [];
    private readonly ByteWriter _program = new(256);
    private readonly ByteWriter _path = new(256);
    private OutlineWriter? _outlines;
    private long _x, _y; // where the pen is, in hundredths
    private int _steps;

    /// <summary>The path, or nothing when the glyph is empty.</summary>
    public byte[] Of(ushort glyph)
    {
        if (_known.TryGetValue(glyph, out var known)) return known;
        _path.Clear();
        (_x, _y) = (0, 0);
        if (font.Compact is { } compact)
        {
            _program.Clear();
            (_outlines ??= new(compact, _program, MostBytes)).Write(glyph, null);
            Follow(_program.Written);
        }
        else
        {
            var places = new List<Place>();
            var shift = Read(glyph, places, 0);
            Trace(places, shift);
        }
        return _known[glyph] = _path.ToArray();
    }

    private void Work(int steps)
    {
        if ((_steps += steps) > MostSteps) throw new DamagedFontException("The outlines of the font take far too much work.");
    }

    private static DamagedFontException Damaged() => new("The font has a damaged outline.");

    /// <summary>Adds the points of a glyph to the list. Says how far the whole has to be moved for it to start where the table of widths says.</summary>
    private double Read(ushort glyph, List<Place> places, int depth)
    {
        if (depth > Deepest) throw new DamagedFontException("The font builds glyphs from one another without end.");
        Work(10);
        var data = font.GlyphData(glyph);
        if (data.Length < 10) return 0;
        int contours = S16(data, 0);
        double shift = font.Bearing(glyph) - S16(data, 2);
        if (contours == 0) return 0;
        if (contours > 0)
        {
            ReadPoints(data, contours, places);
            return shift;
        }
        const int WideNumbers = 0x0001, AreDistances = 0x0002, OneScale = 0x0008, More = 0x0020, TwoScales = 0x0040, Matrix = 0x0080, ItsWidth = 0x0200, ScaledDistances = 0x0800;
        for (var at = 10; ;)
        {
            int flags = U16(data, at), part = U16(data, at + 2);
            if (part >= font.GlyphCount) throw new DamagedFontException("The font builds a glyph from one it does not have.");
            at += 4;
            int first, second;
            if ((flags & WideNumbers) != 0)
            {
                (first, second) = (flags & AreDistances) != 0 ? (S16(data, at), S16(data, at + 2)) : (U16(data, at), U16(data, at + 2));
                at += 4;
            }
            else
            {
                if (at + 2 > data.Length) throw Damaged();
                (first, second) = (flags & AreDistances) != 0 ? ((int)(sbyte)data[at], (int)(sbyte)data[at + 1]) : (data[at], data[at + 1]);
                at += 2;
            }
            double a = 1, b = 0, c = 0, d = 1;
            if ((flags & OneScale) != 0) a = d = Share(ref at, data);
            else if ((flags & TwoScales) != 0) (a, d) = (Share(ref at, data), Share(ref at, data));
            else if ((flags & Matrix) != 0) (a, b, c, d) = (Share(ref at, data), Share(ref at, data), Share(ref at, data), Share(ref at, data));

            var start = places.Count;
            var own = Read((ushort)part, places, depth + 1);
            if ((flags & ItsWidth) != 0) shift = own;
            Work(places.Count - start);
            for (var i = start; i < places.Count; i++) places[i] = places[i] with { X = a * places[i].X + c * places[i].Y, Y = b * places[i].X + d * places[i].Y };
            double x = first, y = second;
            if ((flags & AreDistances) == 0) // two points that have to meet: one of what is there already and one of the part
            {
                if (first >= start || start + second >= places.Count) throw Damaged();
                (x, y) = (places[first].X - places[start + second].X, places[first].Y - places[start + second].Y);
            }
            else if ((flags & ScaledDistances) != 0) (x, y) = (x * Math.Sqrt(a * a + b * b), y * Math.Sqrt(c * c + d * d));
            for (var i = start; i < places.Count; i++) places[i] = places[i] with { X = places[i].X + x, Y = places[i].Y + y };
            if ((flags & More) == 0) return shift;
        }

        static double Share(ref int at, ReadOnlySpan<byte> data) => S16(data, (at += 2) - 2) / 16_384.0;
    }

    private void ReadPoints(ReadOnlySpan<byte> data, int contours, List<Place> places)
    {
        const int OnCurve = 0x01, ShortX = 0x02, ShortY = 0x04, Repeat = 0x08, SameX = 0x10, SameY = 0x20;
        var count = U16(data, 8 + 2 * contours) + 1;
        var at = 12 + 2 * contours + U16(data, 10 + 2 * contours); // the program that fits it to pixels stays out
        Work(count);
        var flags = new byte[count];
        for (var i = 0; i < count;)
        {
            if (at >= data.Length) throw Damaged();
            var flag = data[at++];
            var times = 1;
            if ((flag & Repeat) != 0) times += at < data.Length ? data[at++] : throw Damaged();
            if (times > count - i) throw Damaged();
            flags.AsSpan(i, times).Fill(flag);
            i += times;
        }
        var across = Numbers(data, ref at, flags, ShortX, SameX);
        var up = Numbers(data, ref at, flags, ShortY, SameY);
        for (int contour = 0, i = 0; contour < contours; contour++)
        {
            int last = U16(data, 10 + 2 * contour);
            if (last >= count || last < i - 1) throw Damaged();
            for (; i <= last; i++) places.Add(new(across[i], up[i], (flags[i] & OnCurve) != 0, i == last));
        }
    }

    private static int[] Numbers(ReadOnlySpan<byte> data, ref int at, byte[] flags, int isShort, int isSame)
    {
        var numbers = new int[flags.Length];
        var value = 0;
        for (var i = 0; i < numbers.Length; i++)
        {
            if ((flags[i] & isShort) != 0)
            {
                if (at >= data.Length) throw Damaged();
                value += (flags[i] & isSame) != 0 ? data[at] : -data[at];
                at++;
            }
            else if ((flags[i] & isSame) == 0)
            {
                value += S16(data, at);
                at += 2;
            }
            numbers[i] = value;
        }
        return numbers;
    }

    private static int U16(ReadOnlySpan<byte> data, int at) => at + 2 <= data.Length ? BinaryPrimitives.ReadUInt16BigEndian(data[at..]) : throw Damaged();

    private static int S16(ReadOnlySpan<byte> data, int at) => (short)U16(data, at);

    /// <summary>Contours of points on the curve and beside it. Between two that lie beside it there is one on it, halfway.</summary>
    private void Trace(List<Place> places, double shift)
    {
        for (int from = 0, to; from < places.Count; from = to + 1)
        {
            for (to = from; !places[to].Last; ) to++;
            var count = to - from + 1;
            if (count < 2) continue; // a single point draws nothing; it is there for others to be placed by
            Place At(int i) => places[from + i % count];
            var first = 0;
            while (first < count && !At(first).OnCurve) first++;
            var start = first < count ? At(first) : Middle(At(count - 1), At(first = 0));
            var (left, next) = At(first).OnCurve ? (count - 1, first + 1) : (count, first);
            Move(start.X + shift, start.Y);
            for (; left > 0; left--, next++)
            {
                var here = At(next);
                if (here.OnCurve)
                {
                    Line(here.X + shift, here.Y);
                    continue;
                }
                var end = left == 1 ? start : At(next + 1) is { OnCurve: false } other ? Middle(here, other) : At(next + 1);
                Curve('q', here.X + shift, here.Y, end.X + shift, end.Y);
                if (left > 1 && At(next + 1).OnCurve) (left, next) = (left - 1, next + 1);
            }
            _path.Byte((byte)'z');
            (_x, _y) = (Hundredths(start.X + shift), Hundredths(start.Y)); // closing brings the pen back
        }

        static Place Middle(Place one, Place other) => new((one.X + other.X) / 2, (one.Y + other.Y) / 2, true, false);
    }

    /// <summary>Follows what <see cref="OutlineWriter"/> wrote: numbers, moves, lines, curves and the end (Adobe Technical Note 5177).</summary>
    private void Follow(ReadOnlySpan<byte> code)
    {
        var numbers = new double[48];
        int count = 0;
        double x = 0, y = 0, startX = 0, startY = 0;
        var open = false;
        for (var at = 0; at < code.Length;)
        {
            var first = code[at++];
            if (first >= 32 || first == 28)
            {
                var bytes = first switch { 28 => 2, 255 => 4, >= 247 => 1, _ => 0 };
                var value = 0;
                for (var i = 0; i < bytes; i++) value = value << 8 | code[at++];
                numbers[count++] = first switch { 28 => (short)value, 255 => value / 65_536.0, >= 251 => (251 - first) * 256 - value - 108, >= 247 => (first - 247) * 256 + value + 108, _ => first - 139 };
                continue;
            }
            var kind = first == 12 ? 1200 + code[at++] : first;
            Work(1 + count);
            Draw(kind, numbers.AsSpan(0, count));
            count = 0;
        }

        void Draw(int kind, ReadOnlySpan<double> n)
        {
            var i = 0;
            switch (kind)
            {
                case 14:
                    Close();
                    return;
                case 4 or 21 or 22:
                    Close();
                    if (kind != 4) x += n[i++];
                    if (kind != 22) y += n[i];
                    (startX, startY, open) = (x, y, true);
                    Move(x, y);
                    return;
                case 5:
                    for (; i + 1 < n.Length; i += 2) By(n[i], n[i + 1]);
                    return;
                case 6 or 7:
                    for (; i < n.Length; i++) By((i % 2 == 0) == (kind == 6) ? n[i] : 0, (i % 2 == 0) == (kind == 6) ? 0 : n[i]);
                    return;
                case 8 or 24:
                    for (; i + 5 < n.Length; i += 6) Bend(n[i], n[i + 1], n[i + 2], n[i + 3], n[i + 4], n[i + 5]);
                    if (kind == 24) By(n[i], n[i + 1]);
                    return;
                case 25:
                    for (; i + 7 < n.Length; i += 2) By(n[i], n[i + 1]);
                    Bend(n[i], n[i + 1], n[i + 2], n[i + 3], n[i + 4], n[i + 5]);
                    return;
                case 26:
                    var aside = n.Length % 4 == 1 ? n[i++] : 0;
                    for (; i + 3 < n.Length; i += 4, aside = 0) Bend(aside, n[i], n[i + 1], n[i + 2], 0, n[i + 3]);
                    return;
                case 27:
                    var above = n.Length % 4 == 1 ? n[i++] : 0;
                    for (; i + 3 < n.Length; i += 4, above = 0) Bend(n[i], above, n[i + 1], n[i + 2], n[i + 3], 0);
                    return;
                case 30 or 31:
                    for (var across = kind == 31; i + 3 < n.Length; i += 4, across = !across)
                    {
                        var more = n.Length - i == 5 ? n[i + 4] : 0;
                        if (across) Bend(n[i], 0, n[i + 1], n[i + 2], more, n[i + 3]);
                        else Bend(0, n[i], n[i + 1], n[i + 2], n[i + 3], more);
                    }
                    return;
                case 1234:
                    Bend(n[0], 0, n[1], n[2], n[3], 0);
                    Bend(n[4], 0, n[5], -n[2], n[6], 0);
                    return;
                case 1235:
                    Bend(n[0], n[1], n[2], n[3], n[4], n[5]);
                    Bend(n[6], n[7], n[8], n[9], n[10], n[11]);
                    return;
                case 1236:
                    Bend(n[0], n[1], n[2], n[3], n[4], 0);
                    Bend(n[5], 0, n[6], n[7], n[8], -(n[1] + n[3] + n[7]));
                    return;
                case 1237:
                    double dx = n[0] + n[2] + n[4] + n[6] + n[8], dy = n[1] + n[3] + n[5] + n[7] + n[9];
                    Bend(n[0], n[1], n[2], n[3], n[4], n[5]);
                    if (Math.Abs(dx) > Math.Abs(dy)) Bend(n[6], n[7], n[8], n[9], n[10], -dy);
                    else Bend(n[6], n[7], n[8], n[9], -dx, n[10]);
                    return;
            }
        }

        void By(double dx, double dy) => Line(x += dx, y += dy);

        void Bend(double ax, double ay, double bx, double by, double cx, double cy)
        {
            double x1 = x + ax, y1 = y + ay, x2 = x1 + bx, y2 = y1 + by;
            (x, y) = (x2 + cx, y2 + cy);
            Curve('c', x1, y1, x2, y2, x, y);
        }

        void Close()
        {
            if (!open) return;
            open = false;
            _path.Byte((byte)'z');
            (_x, _y) = (Hundredths(startX), Hundredths(startY));
        }
    }

    // Each place is rounded in full and written as the way from the one before, which is shorter and never adds up to a mistake.

    private static long Hundredths(double value) => (long)Math.Round(value * 100, MidpointRounding.AwayFromZero);

    private void Move(double x, double y)
    {
        var (toX, toY) = (Hundredths(x), Hundredths(y));
        // The first move counts from nothing, and so does one after a closed contour from where that began.
        _path.Byte((byte)'m');
        Number(toX - _x, false);
        Number(toY - _y, true);
        (_x, _y) = (toX, toY);
    }

    private void Line(double x, double y)
    {
        var (toX, toY) = (Hundredths(x), Hundredths(y));
        if (toX == _x && toY == _y) return;
        _path.Byte((byte)(toY == _y ? 'h' : toX == _x ? 'v' : 'l'));
        if (toX != _x) Number(toX - _x, false);
        if (toY != _y) Number(toY - _y, toX != _x);
        (_x, _y) = (toX, toY);
        Fits();
    }

    private void Curve(char kind, params ReadOnlySpan<double> places)
    {
        _path.Byte((byte)kind);
        long x = _x, y = _y;
        for (var i = 0; i < places.Length; i += 2)
        {
            (x, y) = (Hundredths(places[i]), Hundredths(places[i + 1]));
            Number(x - _x, i > 0);
            Number(y - _y, true);
        }
        (_x, _y) = (x, y);
        Fits();
    }

    private void Fits()
    {
        if (_path.Length > MostBytes) throw new DamagedFontException("The outlines of the font take over 64 MB.");
    }

    private void Number(long hundredths, bool apart)
    {
        if (apart && hundredths >= 0) _path.Byte((byte)' ');
        _path.Number(hundredths / 100.0);
    }
}
