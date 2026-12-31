using System.Buffers.Binary;
using System.Text;
using Druk.Pdf;

namespace Druk.Typography;

/// <summary>One of the many fonts that a variable font holds, after the chapters on OpenType Font Variations: where it is on every axis, and what that does to a number.</summary>
internal sealed class Variation
{
    private const int MostAxes = 64; // the richest fonts there are have some fifteen
    private const int MostRegions = 4096; // that one number may depend on; such a font has some twenty

    private readonly double[] _place; // on every axis from -1 to 1, and 0 where the font is as it was drawn
    private readonly Store? _store;

    private Variation(double[] place, FontTable gdef)
    {
        _place = place;
        if (gdef.Length >= 18 && gdef.U32(0) >= 0x00010003 && gdef.Size(14) is > 0 and var store) _store = new(gdef.From(store), place);
    }

    /// <summary>The axes of a font, or none when it is an ordinary one.</summary>
    /// <param name="fvar">The table that lists them.</param>
    /// <param name="name">Finds a name by its number.</param>
    public static FontAxis[] Axes(FontTable fvar, Func<int, string?> name)
    {
        if (fvar.Length < 16) return [];
        int start = fvar.U16(4), count = fvar.U16(8), size = fvar.U16(10);
        if (count > MostAxes || size < 20) throw new DamagedFontException("The font has a damaged list of axes.");
        var axes = new FontAxis[count];
        for (var i = 0; i < count; i++)
        {
            var axis = fvar.From(start + i * size);
            var (tag, least, usual, most) = (Encoding.Latin1.GetString(axis.Slice(0, 4)), Fixed(axis, 4), Fixed(axis, 8), Fixed(axis, 12));
            if (!(least <= usual && usual <= most)) throw new DamagedFontException("The font has a damaged list of axes.");
            axes[i] = new(tag, name(axis.U16(18)) ?? tag, least, usual, most);
        }
        return axes;

        static double Fixed(FontTable table, int at) => (int)table.U32(at) / 65_536.0;
    }

    /// <summary>The number in the name table of what the font calls these places, such as SemiBold, or null when they have no name.</summary>
    public static int? Named(FontTable fvar, IReadOnlyList<double> values)
    {
        int start = fvar.U16(4) + fvar.U16(8) * fvar.U16(10), size = fvar.U16(14);
        if (size < 4 + 4 * values.Count) return null;
        for (var i = 0; i < fvar.U16(12); i++)
        {
            var one = fvar.From(start + i * size);
            var same = true;
            for (var j = 0; same && j < values.Count; j++) same = Math.Abs((int)one.U32(4 + 4 * j) / 65_536.0 - values[j]) < 0.001;
            if (same) return one.U16(0);
        }
        return null;
    }

    /// <summary>Brings places on the axes to the scale of the font.</summary>
    public static Variation At(IReadOnlyList<FontAxis> axes, IReadOnlyList<double> values, FontTable avar, FontTable gdef)
    {
        var place = new double[axes.Count];
        for (var i = 0; i < place.Length; i++)
        {
            var (axis, value) = (axes[i], values[i]);
            place[i] = value < axis.Usual ? (value - axis.Usual) / (axis.Usual - axis.Least) : value > axis.Usual ? (value - axis.Usual) / (axis.Most - axis.Usual) : 0;
        }
        if (avar.Length >= 8)
        {
            if (avar.U16(0) != 1) throw new DamagedFontException("The axes of the variable font depend on one another (avar 2), which is not supported.");
            var at = 8;
            for (var i = 0; i < Math.Min(place.Length, avar.U16(6)); i++)
            {
                var count = avar.U16(at);
                var map = avar.From(at + 2);
                at += 2 + 4 * count;
                for (var j = 1; j < count; j++)
                {
                    double from = Short(map, 4 * j - 4), to = Short(map, 4 * j), first = Short(map, 4 * j - 2), second = Short(map, 4 * j + 2);
                    if (place[i] < from || place[i] > to) continue;
                    place[i] = to > from ? first + (second - first) * (place[i] - from) / (to - from) : first;
                    break;
                }
            }
        }
        for (var i = 0; i < place.Length; i++) place[i] = Math.Clamp(Math.Round(place[i] * 16_384, MidpointRounding.AwayFromZero) / 16_384, -1, 1);
        return new(place, gdef);
    }

    /// <summary>Whether this is the font as it was drawn.</summary>
    public bool IsUsual => _place.All(one => one == 0);

    private static double Short(FontTable table, int at) => table.S16(at) / 16_384.0;

    /// <summary>What a value of the positioning tables gains here. <paramref name="device"/> is the small table that belongs to it.</summary>
    public int Change(FontTable device) => device.U16(4) != 0x8000 || _store is null ? 0 : Round(_store.Change(device.U16(0), device.U16(2)));

    /// <summary>The numbers of the whole font, such as its height, that change: the tag of each and by how much.</summary>
    public List<(string Tag, int Change)> Metrics(FontTable mvar)
    {
        var changes = new List<(string, int)>();
        if (mvar.Length < 12 || mvar.U16(10) == 0) return changes;
        var store = new Store(mvar.From(mvar.U16(10)), _place);
        if (mvar.U16(6) < 8 || mvar.U16(8) > 1000) throw new DamagedFontException("The font has a damaged table of varying measures."); // there are some forty kinds
        for (var i = 0; i < mvar.U16(8); i++)
        {
            var record = mvar.From(12 + i * mvar.U16(6));
            changes.Add((Encoding.Latin1.GetString(record.Slice(0, 4)), Round(store.Change(record.U16(4), record.U16(6)))));
        }
        return changes;
    }

    /// <summary>The features that are others here than in the font as it was drawn, by their numbers.</summary>
    public Dictionary<int, FontTable> Features(FontTable layout)
    {
        var others = new Dictionary<int, FontTable>();
        if (layout.Length < 14 || layout.U32(0) != 0x00010001 || layout.Size(10) is not (> 0 and var start)) return others;
        var table = layout.From(start);
        if (table.U32(4) > 10_000) throw new DamagedFontException("The font has far too many conditions.");
        for (var i = 0; i < (int)table.U32(4); i++)
        {
            if (table.Size(8 + 8 * i) is > 0 and var set && !Holds(table.From(set))) continue;
            if (table.Size(12 + 8 * i) is not (> 0 and var place)) return others;
            var substitutes = table.From(place);
            for (var j = 0; j < substitutes.U16(4); j++) others.TryAdd(substitutes.U16(6 + 6 * j), substitutes.From(substitutes.Size(8 + 6 * j)));
            return others; // the first whose conditions hold
        }
        return others;

        bool Holds(FontTable conditions)
        {
            if (conditions.U16(0) > MostAxes) throw new DamagedFontException("The font has far too many conditions.");
            for (var i = 0; i < conditions.U16(0); i++)
            {
                var condition = conditions.From(conditions.Size(2 + 4 * i));
                if (condition.U16(0) != 1) return false; // of a kind that came later
                if (condition.U16(2) >= _place.Length) return false;
                var here = _place[condition.U16(2)];
                if (here < Short(condition, 4) || here > Short(condition, 6)) return false;
            }
            return true;
        }
    }

    /// <summary>To the nearest whole unit. No letter is a million of them wide, and what is held to that never overflows later.</summary>
    public static int Round(double value) => (int)Math.Floor(Math.Clamp(value, -1_000_000, 1_000_000) + 0.5);

    /// <summary>How much a change that is drawn for one place counts here, from 0 to 1.</summary>
    private static double Share(double here, double from, double peak, double to)
    {
        if (peak == 0 || here == peak || from > peak || peak > to || from < 0 && to > 0) return 1;
        if (here <= from || here >= to) return 0;
        return here < peak ? (here - from) / (peak - from) : (to - here) / (to - peak);
    }

    /// <summary>Numbers and how they change with the axes. Many tables of a font have one of these.</summary>
    private sealed class Store
    {
        private readonly FontTable _table;
        private readonly double[] _shares; // of every region

        public Store(FontTable table, double[] place)
        {
            _table = table;
            if (table.U16(0) != 1) throw new DamagedFontException("The font has variations of an unknown kind.");
            var regions = table.From(table.Size(2));
            int axes = regions.U16(0), count = regions.U16(2);
            if (axes != place.Length || regions.Length < 4 + 6L * axes * count) throw new DamagedFontException("The font has damaged variations.");
            _shares = new double[count];
            for (var i = 0; i < count; i++)
            {
                var share = 1.0;
                for (var j = 0; share != 0 && j < axes; j++)
                {
                    var at = 4 + 6 * (axes * i + j);
                    share *= Share(place[j], Short(regions, at), Short(regions, at + 2), Short(regions, at + 4));
                }
                _shares[i] = share;
            }
        }

        public double Change(int outer, int inner)
        {
            if (outer >= _table.U16(6) || _table.Size(8 + 4 * outer) is not (> 0 and var start)) return 0;
            var data = _table.From(start);
            int words = data.U16(2) & 0x7FFF, count = data.U16(4);
            if (inner >= data.U16(0)) return 0;
            if (words > count || count > MostRegions) throw new DamagedFontException("The font has damaged variations.");
            int large = (data.U16(2) & 0x8000) != 0 ? 4 : 2, small = large / 2;
            var row = data.From((int)Math.Min(int.MaxValue / 2, 6 + 2L * count + (long)inner * (words * large + (count - words) * small)));
            double sum = 0;
            for (int i = 0, at = 0; i < count; i++)
            {
                var size = i < words ? large : small;
                var region = data.U16(6 + 2 * i);
                if (region >= _shares.Length) throw new DamagedFontException("The font has damaged variations.");
                if (_shares[region] != 0) sum += _shares[region] * (size == 4 ? (int)row.U32(at) : size == 2 ? row.S16(at) : (sbyte)row.U8(at));
                at += size;
            }
            return sum;
        }
    }

    /// <summary>Draws all glyphs of a font anew for this place.</summary>
    public sealed class Outlines
    {
        private const long MostWork = 600_000_000; // changes of points; the largest font for Chinese takes a tenth of it
        private const int MostPoints = 65_535 + 4;

        private readonly Variation _at;
        private readonly FontTable _gvar;
        private readonly double[] _shared; // peaks that many glyphs have in common
        private readonly double[] _dx = new double[MostPoints], _dy = new double[MostPoints], _x = new double[MostPoints], _y = new double[MostPoints];
        private readonly int[] _oldX = new int[MostPoints], _oldY = new int[MostPoints];
        private readonly byte[] _flags = new byte[MostPoints];
        private readonly bool[] _touched = new bool[MostPoints];
        private readonly ushort[] _numbers = new ushort[MostPoints], _common = new ushort[MostPoints];
        private readonly short[] _changes = new short[2 * MostPoints];
        private long _work;

        public Outlines(Variation at, FontTable gvar)
        {
            (_at, _gvar) = (at, gvar);
            var axes = at._place.Length;
            if (gvar.U16(0) != 1 || gvar.U16(4) != axes) throw Damaged();
            _shared = new double[gvar.U16(6) * axes];
            var tuples = gvar.From(gvar.Size(8));
            for (var i = 0; i < _shared.Length; i++) _shared[i] = Short(tuples, 2 * i);
        }

        /// <summary>Writes one glyph and says how it stands on the line: how far from the pen it starts, and how far the pen goes.</summary>
        /// <param name="output">Where to.</param>
        /// <param name="glyph">Its number.</param>
        /// <param name="data">Its outline as it was drawn.</param>
        /// <param name="advance">Its width as it was drawn.</param>
        /// <param name="bearing">How far from the pen it started.</param>
        public (int Advance, int Start) Write(ByteWriter output, int glyph, ReadOnlySpan<byte> data, int advance, int bearing)
        {
            var bytes = data.Length < 10 ? [] : data.ToArray();
            var old = new FontTable(bytes, 0, bytes.Length);
            int contours = bytes.Length == 0 ? 0 : old.S16(0), left = bytes.Length == 0 ? 0 : old.S16(2) - bearing;
            var parts = contours < 0 ? Parts(old) : null;
            var points = contours > 0 ? Points(old, contours) : parts?.Count ?? 0;
            (_oldX[points], _oldX[points + 1], _oldX[points + 2], _oldX[points + 3]) = (left, left + advance, 0, 0);
            _oldY.AsSpan(points, 4).Clear();
            _dx.AsSpan(0, points + 4).Clear();
            _dy.AsSpan(0, points + 4).Clear();
            Work(points); // many glyphs may be one place in the file
            Vary(glyph, points, contours > 0 ? old : default, contours);
            int start = Round(_oldX[points] + _dx[points]), end = Round(_oldX[points + 1] + _dx[points + 1]);
            if (contours > 0) Simple(output, old, contours, points);
            else if (parts is not null) Composed(output, old, parts);
            return (Math.Clamp(end - start, 0, ushort.MaxValue), start);
        }

        /// <summary>Counts what is done for the font, as any number of its glyphs may ask for the same.</summary>
        public void Work(long steps)
        {
            if ((_work += steps) > MostWork) throw new DamagedFontException("The font asks for far too much work.");
        }

        /// <summary>Adds up what the font says about the points of a glyph.</summary>
        private void Vary(int glyph, int points, FontTable outline, int contours)
        {
            if (glyph >= _gvar.U16(12)) return;
            var isLong = (_gvar.U16(14) & 1) != 0;
            long from = isLong ? _gvar.U32(20 + 4 * glyph) : 2L * _gvar.U16(20 + 2 * glyph), to = isLong ? _gvar.U32(24 + 4 * glyph) : 2L * _gvar.U16(22 + 2 * glyph);
            if (to <= from) return;
            var start = _gvar.Size(16) + from;
            if (start + to - from > _gvar.Length) throw Damaged();
            var data = _gvar.From((int)start);
            var axes = _at._place.Length;
            int count = data.U16(0) & 0x0FFF, at = data.U16(2), header = 4, all = points + 4;
            var common = (data.U16(0) & 0x8000) != 0 ? Numbers(data, ref at, _common, all) : 0; // -1 stands for all points
            for (var i = 0; i < count; i++)
            {
                int size = data.U16(header), kind = data.U16(header + 2);
                header += 4;
                int own = header, between = (kind & 0x8000) != 0 ? own + 2 * axes : own, shared = (kind & 0x0FFF) * axes;
                if (own == between && shared + axes > _shared.Length) throw Damaged();
                header = between + ((kind & 0x4000) != 0 ? 4 * axes : 0);
                var share = 1.0;
                for (var j = 0; share != 0 && j < axes; j++)
                {
                    var peak = own == between ? _shared[shared + j] : Short(data, own + 2 * j);
                    share *= (kind & 0x4000) != 0 ? Share(_at._place[j], Short(data, between + 2 * j), peak, Short(data, between + 2 * (axes + j))) : Share(_at._place[j], Math.Min(0, peak), peak, Math.Max(0, peak));
                }
                Work(axes);
                if (share != 0)
                {
                    var place = at;
                    var (numbers, chosen) = (kind & 0x2000) != 0 ? (_numbers, Numbers(data, ref place, _numbers, all)) : (_common, common);
                    var changed = chosen < 0 ? all : chosen;
                    Work(changed + (chosen < 0 ? 0 : points));
                    Changes(data, ref place, _changes.AsSpan(0, changed));
                    Changes(data, ref place, _changes.AsSpan(changed, changed));
                    if (chosen < 0)
                        for (var j = 0; j < all; j++) (_dx[j], _dy[j]) = (_dx[j] + share * _changes[j], _dy[j] + share * _changes[all + j]);
                    else Some(numbers.AsSpan(0, chosen), share, points, outline, contours);
                }
                at += size;
            }
        }

        /// <summary>Changes of some points. Those between them on a line go along with their neighbours.</summary>
        private void Some(ReadOnlySpan<ushort> numbers, double share, int points, FontTable outline, int contours)
        {
            var all = points + 4;
            _touched.AsSpan(0, all).Clear();
            _x.AsSpan(0, all).Clear();
            _y.AsSpan(0, all).Clear();
            for (var i = 0; i < numbers.Length; i++)
            {
                var point = numbers[i];
                if (point >= all) continue;
                _touched[point] = true;
                (_x[point], _y[point]) = (_x[point] + _changes[i], _y[point] + _changes[numbers.Length + i]);
            }
            for (int contour = 0, first = 0; contour < contours; contour++)
            {
                var last = outline.U16(10 + 2 * contour);
                var touched = first;
                while (touched <= last && !_touched[touched]) touched++;
                if (touched <= last)
                    for (int before = touched, after; ; before = after)
                    {
                        after = before;
                        do after = after == last ? first : after + 1; while (!_touched[after]);
                        for (var i = before == last ? first : before + 1; i != after; i = i == last ? first : i + 1)
                            (_x[i], _y[i]) = (Between(_oldX[i], _oldX[before], _oldX[after], _x[before], _x[after]), Between(_oldY[i], _oldY[before], _oldY[after], _y[before], _y[after]));
                        if (after == touched) break;
                    }
                first = last + 1;
            }
            for (var i = 0; i < all; i++) (_dx[i], _dy[i]) = (_dx[i] + share * _x[i], _dy[i] + share * _y[i]);

            static double Between(int here, int one, int other, double first, double second)
            {
                if (one == other) return first == second ? first : 0;
                if (one > other) (one, other, first, second) = (other, one, second, first);
                return here <= one ? first : here >= other ? second : first + (second - first) * ((double)here - one) / ((double)other - one);
            }
        }

        /// <summary>Numbers of points, and how many there are; -1 when all are meant.</summary>
        private static int Numbers(FontTable data, ref int at, ushort[] numbers, int most)
        {
            int count = data.U8(at++);
            if (count == 0) return -1;
            if ((count & 0x80) != 0) count = (count & 0x7F) << 8 | data.U8(at++);
            if (count > most) throw Damaged();
            for (int i = 0, number = 0; i < count;)
            {
                int run = data.U8(at++), size = (run & 0x80) != 0 ? 2 : 1;
                for (var j = 0; j <= (run & 0x7F) && i < count; j++, at += size)
                {
                    number += size == 2 ? data.U16(at) : data.U8(at);
                    numbers[i++] = (ushort)Math.Min(number, ushort.MaxValue);
                }
            }
            return count;
        }

        private static void Changes(FontTable data, ref int at, Span<short> changes)
        {
            while (changes.Length > 0)
            {
                int run = data.U8(at++), count = Math.Min((run & 0x3F) + 1, changes.Length);
                if ((run & 0x80) != 0) changes[..count].Clear();
                else if ((run & 0x40) != 0)
                    for (var i = 0; i < count; i++, at += 2) changes[i] = data.S16(at);
                else
                {
                    var bytes = data.Slice(at, count);
                    for (var i = 0; i < count; i++) changes[i] = (sbyte)bytes[i];
                    at += count;
                }
                changes = changes[count..];
            }
        }

        /// <summary>Reads the points of an outline.</summary>
        private int Points(FontTable data, int contours)
        {
            const int ShortX = 0x02, ShortY = 0x04, Repeat = 0x08, SameX = 0x10, SameY = 0x20;
            var count = data.U16(8 + 2 * contours) + 1;
            for (int i = 0, before = -1; i < contours; i++)
            {
                int last = data.U16(10 + 2 * i);
                if (last <= before || last >= count) throw new DamagedFontException("The font has a damaged outline.");
                before = last;
            }
            if (count > MostPoints - 4) throw new DamagedFontException("The font has a damaged outline.");
            var at = 12 + 2 * contours + data.U16(10 + 2 * contours);
            for (var i = 0; i < count;)
            {
                var flag = data.U8(at++);
                var times = (flag & Repeat) != 0 ? data.U8(at++) + 1 : 1;
                if (times > count - i) throw new DamagedFontException("The font has a damaged outline.");
                _flags.AsSpan(i, times).Fill(flag);
                i += times;
            }
            for (int i = 0, x = 0; i < count; i++) _oldX[i] = x += Next(_flags[i], ShortX, SameX);
            for (int i = 0, y = 0; i < count; i++) _oldY[i] = y += Next(_flags[i], ShortY, SameY);
            return count;

            int Next(byte flag, int isShort, int same)
            {
                if ((flag & isShort) != 0) return (flag & same) != 0 ? data.U8(at++) : -data.U8(at++);
                if ((flag & same) != 0) return 0;
                at += 2;
                return data.S16(at - 2);
            }
        }

        /// <summary>One glyph that another is built of.</summary>
        /// <param name="Flags">How the rest is to be read.</param>
        /// <param name="Glyph">Its number.</param>
        /// <param name="Scale">Where its size and slant are written.</param>
        /// <param name="ScaleBytes">How long that is.</param>
        private readonly record struct Part(int Flags, int Glyph, int Scale, int ScaleBytes);

        private const int WideNumbers = 0x0001, Places = 0x0002, OneScale = 0x0008, More = 0x0020, TwoScales = 0x0040, Matrix = 0x0080, Hints = 0x0100;

        /// <summary>Reads what a glyph is built of. Where each part goes is a point that can move.</summary>
        private List<Part> Parts(FontTable data)
        {
            var parts = new List<Part>();
            for (var at = 10; ;)
            {
                int flags = data.U16(at), glyph = data.U16(at + 2);
                at += 4;
                var places = (flags & Places) != 0;
                var i = parts.Count;
                if (i == 1000) throw new DamagedFontException("The font has a damaged outline.");
                if ((flags & WideNumbers) != 0)
                {
                    (_oldX[i], _oldY[i]) = places ? ((int)data.S16(at), (int)data.S16(at + 2)) : (data.U16(at), data.U16(at + 2));
                    at += 4;
                }
                else
                {
                    (_oldX[i], _oldY[i]) = places ? ((int)(sbyte)data.U8(at), (int)(sbyte)data.U8(at + 1)) : (data.U8(at), data.U8(at + 1));
                    at += 2;
                }
                var size = (flags & OneScale) != 0 ? 2 : (flags & TwoScales) != 0 ? 4 : (flags & Matrix) != 0 ? 8 : 0;
                parts.Add(new(flags, glyph, at, size));
                at += size;
                if ((flags & More) == 0) return parts;
            }
        }

        /// <summary>The frame of such a glyph is known only when all glyphs are written.</summary>
        private void Composed(ByteWriter output, FontTable old, List<Part> parts)
        {
            output.Bytes(old.Slice(0, 10));
            for (var i = 0; i < parts.Count; i++)
            {
                var (flags, glyph, scale, scaleBytes) = parts[i];
                var places = (flags & Places) != 0;
                var (x, y) = places ? (Within(_oldX[i] + _dx[i]), Within(_oldY[i] + _dy[i])) : (_oldX[i], _oldY[i]);
                flags &= ~(Hints | WideNumbers);
                if (places ? x is < -128 or > 127 || y is < -128 or > 127 : x > 255 || y > 255) flags |= WideNumbers;
                output.U16(flags).U16(glyph);
                if ((flags & WideNumbers) != 0) output.U16(x).U16(y);
                else output.Byte((byte)x).Byte((byte)y);
                output.Bytes(old.Slice(scale, scaleBytes));
            }
        }

        private void Simple(ByteWriter output, FontTable old, int contours, int points)
        {
            const int Kept = 0x41, ShortX = 0x02, ShortY = 0x04, Repeat = 0x08, SameX = 0x10, SameY = 0x20; // kept: on the line, and that lines overlap
            int left = int.MaxValue, bottom = int.MaxValue, right = int.MinValue, top = int.MinValue;
            for (int i = 0, beforeX = 0, beforeY = 0; i < points; i++)
            {
                var (x, y) = (Within(_oldX[i] + _dx[i]), Within(_oldY[i] + _dy[i]));
                (left, bottom, right, top) = (Math.Min(left, x), Math.Min(bottom, y), Math.Max(right, x), Math.Max(top, y));
                (_oldX[i], _oldY[i]) = (x - beforeX, y - beforeY); // from here on how far each is from the one before
                _flags[i] = (byte)(_flags[i] & Kept | Size(x - beforeX, ShortX, SameX) | Size(y - beforeY, ShortY, SameY));
                (beforeX, beforeY) = (x, y);
            }
            output.U16(contours).U16(left).U16(bottom).U16(right).U16(top).Bytes(old.Slice(10, 2 * contours)).U16(0);
            for (int i = 0, run; i < points; i += run)
            {
                for (run = 1; run < 256 && i + run < points && _flags[i + run] == _flags[i];) run++;
                if (run == 1) output.Byte(_flags[i]);
                else output.Byte((byte)(_flags[i] | Repeat)).Byte((byte)(run - 1));
            }
            Steps(_oldX);
            Steps(_oldY);

            static int Size(int step, int isShort, int same) => step == 0 ? same : Math.Abs(step) > 255 ? 0 : step > 0 ? isShort | same : isShort;

            void Steps(int[] steps)
            {
                foreach (var step in steps.AsSpan(0, points))
                    if (Math.Abs(step) > 255) output.U16(step);
                    else if (step != 0) output.Byte((byte)Math.Abs(step));
            }
        }

        private static int Within(double value) => Math.Clamp(Round(value), -16_384, 16_383);

        private static DamagedFontException Damaged() => new("The font has damaged variations of its outlines.");
    }
}
