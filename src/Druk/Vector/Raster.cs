using Druk.Layout;
using static Druk.Shape;

namespace Druk.Vector;

/// <summary>
/// A scene as pixels, for programs that show no outlines. Edges are softened by how much of a pixel they cover. It counts in whole numbers wherever something
/// adds up, and uses no function that differs from one processor to another, so a drawing gives the same pixels everywhere.
/// </summary>
internal sealed class Raster
{
    /// <summary>The most pixels of one picture. A larger one has fewer to an inch.</summary>
    public const int MostPixels = 4_000_000;

    private const long MostBytes = 96L * 1024 * 1024; // for all the sheets that lie over one another
    private const uint One = 65_535; // all of a colour, or a pixel with nothing to be seen through it

    /// <summary>A picture that is being painted. Every colour has 16 bits and is made darker by what is seen through it, which is the highest 16.</summary>
    private sealed class Sheet(Area area)
    {
        public Area Area => area;

        public ulong[] Pixels { get; } = new ulong[area.Width * area.Height];

        public Span<ulong> Row(int y, int from, int to) => Pixels.AsSpan((y - area.Top) * area.Width + from - area.Left, to - from);
    }

    /// <summary>How much of each pixel is let through.</summary>
    private sealed class Mask(Area area)
    {
        public Area Area => area;

        public byte[] Pixels { get; } = new byte[area.Width * area.Height];

        public Span<byte> Row(int y, int from, int to) => Pixels.AsSpan((y - area.Top) * area.Width + from - area.Left, to - from);
    }

    private readonly Effort _effort;
    private readonly Edges _edges;

    private Raster(Effort effort) => (_effort, _edges) = (effort, new(effort));

    /// <summary>How many pixels a scene gets when it is as large as this on the page.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="width">Its width on the page, in points.</param>
    /// <param name="height">Its height.</param>
    /// <param name="density">Pixels to a point.</param>
    public static (int Width, int Height) Size(Scene scene, double width, double height, double density)
    {
        const int Longest = 30_000;
        double most = Math.Min(MostPixels, MostBytes / BytesPerPixel(scene.Layers, 0));
        double wide = width * density, high = height * density;
        if (scene.Module is { } module)
        {
            // Every module as many whole pixels, at least four unless there are too many of them. Down there is nothing to be exact about.
            var modules = Math.Max(1, Math.Round(scene.Width / module));
            wide = modules * Math.Max(1, Math.Min(Math.Floor(Longest / modules), Math.Max(4, Math.Round(wide / modules))));
            high = Math.Min(Math.Min(high * wide / (width * density), Longest), Math.Max(1, Math.Floor(most / wide)));
        }
        else
        {
            var less = Math.Min(1, Math.Min(Math.Sqrt(most / (wide * high)), Longest / Math.Max(wide, high)));
            (wide, high) = (wide * less, high * less);
        }
        return ((int)Math.Max(1, Math.Round(wide)), (int)Math.Max(1, Math.Round(high)));
    }

    /// <summary>What the sheets and masks take that are in use at the same time.</summary>
    private static int BytesPerPixel(IReadOnlyList<Layer> layers, int depth)
    {
        var most = 0;
        if (depth <= 64) // no drawing goes deeper
            foreach (var layer in layers)
                if (layer is Layer.Group group) most = Math.Max(most, (group.Clip is null ? 0 : group.Clip.Count > 1 ? 2 : 1) + (group.Opacity < 1 ? sizeof(ulong) : 0) + BytesPerPixel(group.Layers, depth + 1));
        return depth == 0 ? most + sizeof(ulong) + 4 : most;
    }

    /// <summary>Paints a scene.</summary>
    /// <returns>Red, green, blue and opacity of every pixel.</returns>
    public static byte[] Paint(Scene scene, int width, int height, Effort effort)
    {
        var raster = new Raster(effort);
        var sheet = raster.New(new(0, 0, width, height));
        raster.Paint(scene.Layers, Transform.Scale(width / scene.Width, height / scene.Height), sheet, sheet.Area, null);
        return Finish(sheet.Pixels);
    }

    private Sheet New(Area area)
    {
        _effort.Add(area.Width * area.Height / 16);
        return new(area);
    }

    /// <param name="layers">What to paint.</param>
    /// <param name="here">From its places to pixels.</param>
    /// <param name="sheet">Where to paint.</param>
    /// <param name="area">The pixels that may change.</param>
    /// <param name="mask">How much of each of them, or null for all.</param>
    private void Paint(IReadOnlyList<Layer> layers, Transform here, Sheet sheet, Area area, Mask? mask)
    {
        foreach (var layer in layers)
        {
            _effort.Add(1);
            var part = area.Within(layer.Box.Under(here).Wider(1));
            if (part.IsNothing) continue;
            if (layer is Layer.Ink ink)
            {
                if (ink.Fill is { } fill)
                {
                    _edges.Start(part);
                    _edges.Add(ink.Steps, here);
                    Fill(ink.EvenOdd, fill, here, sheet, part, mask);
                }
                if (ink.Pen is { } pen)
                {
                    _edges.Start(part);
                    new Stroker(_edges, _effort, pen, here, part).Add(ink.Steps);
                    Fill(false, pen.Paint, here, sheet, part, mask);
                }
                continue;
            }
            var group = (Layer.Group)layer;
            var inside = group.Transform.Then(here);
            var cut = group.Clip is null ? mask : Cut(group.Clip, inside, part, mask);
            if (group.Opacity >= 1)
            {
                Paint(group.Layers, inside, sheet, part, cut);
                continue;
            }
            var own = New(part);
            Paint(group.Layers, inside, own, part, null);
            Lay(own, sheet, (uint)Math.Round(group.Opacity * One), cut);
        }
    }

    /// <summary>A mask that lets through what lies in any of these outlines and got through before.</summary>
    private Mask Cut(IReadOnlyList<(IReadOnlyList<Step> Steps, bool EvenOdd)> outlines, Transform here, Area area, Mask? before)
    {
        _effort.Add(area.Width * area.Height / 32);
        var mask = new Mask(area);
        foreach (var (steps, evenOdd) in outlines)
        {
            _edges.Start(area);
            _edges.Add(steps, here);
            _edges.Fill(evenOdd, (y, from, to, inside) =>
            {
                _effort.Add(1 + (to - from) / 32);
                var row = mask.Row(y, from, to);
                var through = (byte)((inside * 255 + Edges.Full / 2) / Edges.Full);
                if (through == 255) row.Fill(255);
                else foreach (ref var pixel in row) pixel = (byte)(pixel + Eighth(255 - pixel, through));
            });
        }
        if (before is null) return mask;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            Span<byte> row = mask.Row(y, area.Left, area.Right), other = before.Row(y, area.Left, area.Right);
            for (var i = 0; i < row.Length; i++) row[i] = Eighth(row[i], other[i]);
        }
        return mask;

        static byte Eighth(int a, int b) => (byte)((a * b + 127) / 255);
    }

    /// <summary>Paints what lies within the edges.</summary>
    private void Fill(bool evenOdd, Paint paint, Transform here, Sheet sheet, Area area, Mask? mask)
    {
        var shade = paint is Paint.Solid ? null : new Shade(paint, here);
        var colour = paint is Paint.Solid solid ? Shade.Of(solid.Colour) : 0;
        _edges.Fill(evenOdd, (y, from, to, inside) =>
        {
            var row = sheet.Row(y, from, to);
            var part = (uint)(((long)inside * One + Edges.Full / 2) / Edges.Full);
            if (shade is null && mask is null)
            {
                var through = Share((uint)(colour >> 48), part);
                _effort.Add(through == One ? 1 + row.Length / 64 : 1 + row.Length / 16);
                var ink = Darker(colour, through);
                if (through == One) row.Fill(ink);
                else foreach (ref var pixel in row) pixel = ink + Lighter(pixel, One - through);
                return;
            }
            _effort.Add(1 + row.Length / 4);
            var cut = mask is null ? default : mask.Row(y, from, to);
            for (var i = 0; i < row.Length; i++)
            {
                var through = mask is null ? part : Share(part, cut[i] * 257u);
                if (through == 0) continue;
                var ink = shade is null ? colour : shade.At(from + i + 0.5, y + 0.5);
                through = Share((uint)(ink >> 48), through);
                row[i] = Darker(ink, through) + Lighter(row[i], One - through);
            }
        });
    }

    /// <summary>Lays a sheet over another one.</summary>
    private void Lay(Sheet from, Sheet to, uint opacity, Mask? mask)
    {
        var area = from.Area;
        _effort.Add(area.Width * area.Height / 8);
        for (var y = area.Top; y < area.Bottom; y++)
        {
            Span<ulong> upper = from.Row(y, area.Left, area.Right), lower = to.Row(y, area.Left, area.Right);
            var cut = mask is null ? default : mask.Row(y, area.Left, area.Right);
            for (var i = 0; i < upper.Length; i++)
            {
                if (upper[i] == 0) continue;
                var ink = Lighter(upper[i], mask is null ? opacity : Share(opacity, cut[i] * 257u));
                lower[i] = ink + Lighter(lower[i], One - (uint)(ink >> 48));
            }
        }
    }

    /// <summary>A share of a share, both of <see cref="One"/>.</summary>
    private static uint Share(uint a, uint b)
    {
        var both = a * b + One / 2 + 1;
        return both + (both >> 16) >> 16;
    }

    /// <summary>A colour as much as it is seen, with that as its opacity.</summary>
    private static ulong Darker(ulong colour, uint through) =>
        through == One ? colour | (ulong)One << 48 : Share((uint)(colour & One), through) | (ulong)Share((uint)(colour >> 16 & One), through) << 16 | (ulong)Share((uint)(colour >> 32 & One), through) << 32 | (ulong)through << 48;

    /// <summary>Less of a pixel, its opacity included.</summary>
    private static ulong Lighter(ulong pixel, uint left) => pixel == 0 || left == 0 ? 0 : left == One ? pixel :
        Share((uint)(pixel & One), left) | (ulong)Share((uint)(pixel >> 16 & One), left) << 16 | (ulong)Share((uint)(pixel >> 32 & One), left) << 32 | (ulong)Share((uint)(pixel >> 48), left) << 48;

    /// <summary>Eight bits for everything, and colours as bright as they are without what is seen through them, which is how pictures are kept.</summary>
    private static byte[] Finish(ulong[] pixels)
    {
        var bytes = new byte[4 * pixels.Length];
        var last = 0ul;
        byte red = 0, green = 0, blue = 0, opacity = 0;
        for (int i = 0, to = 0; i < pixels.Length; i++, to += 4)
        {
            var pixel = pixels[i];
            if (pixel != last) // neighbours are mostly alike
            {
                last = pixel;
                var through = (uint)(pixel >> 48);
                opacity = (byte)((through * 255 + One / 2) / One);
                (red, green, blue) = opacity == 0 ? default : (Whole((uint)(pixel & One)), Whole((uint)(pixel >> 16 & One)), Whole((uint)(pixel >> 32 & One)));

                byte Whole(uint value) => (byte)Math.Min(255, (value * 255 + through / 2) / through);
            }
            (bytes[to], bytes[to + 1], bytes[to + 2], bytes[to + 3]) = (red, green, blue, opacity);
        }
        return bytes;
    }

    /// <summary>The colours of a gradient.</summary>
    private sealed class Shade
    {
        private readonly Transform _back;
        private readonly (double At, Colour Colour)[] _stops;
        private readonly bool _isRound;
        private readonly double _x, _y, _acrossX, _acrossY, _length, _radius;

        public Shade(Paint paint, Transform here)
        {
            if (paint is Paint.Linear line)
            {
                (_x, _y, _acrossX, _acrossY) = (line.X1, line.Y1, line.X2 - line.X1, line.Y2 - line.Y1);
                _length = _acrossX * _acrossX + _acrossY * _acrossY;
                (_back, _stops) = (line.Transform.Then(here).Back(), All(line.Stops));
                return;
            }
            var circle = (Paint.Radial)paint;
            var focus = circle.Focus ?? new(circle.X, circle.Y);
            (_isRound, _x, _y, _acrossX, _acrossY, _radius) = (true, focus.X, focus.Y, circle.X - focus.X, circle.Y - focus.Y, circle.Radius);
            _length = _acrossX * _acrossX + _acrossY * _acrossY - _radius * _radius;
            (_back, _stops) = (circle.Transform.Then(here).Back(), All(circle.Stops));

            static (double, Colour)[] All(IReadOnlyList<Paint.Stop> stops) => [.. stops.Select(stop => (stop.Offset, stop.Colour))];
        }

        public static ulong Of(Colour colour) => Pack(colour.Red, colour.Green, colour.Blue, colour.Opacity);

        private static ulong Pack(double red, double green, double blue, double opacity) =>
            (ulong)Math.Round(red * 257) | (ulong)Math.Round(green * 257) << 16 | (ulong)Math.Round(blue * 257) << 32 | (ulong)Math.Round(opacity * One) << 48;

        /// <summary>The colour at a place among the pixels, 0 where the gradient has none.</summary>
        public ulong At(double x, double y)
        {
            var place = _back.Of(new(x, y));
            double dx = place.X - _x, dy = place.Y - _y, along = dx * _acrossX + dy * _acrossY, at;
            if (!_isRound) at = along / _length;
            else
            {
                // The circles go from a point, the focus, to the whole circle, and this is the largest of them that passes the place.
                var far = dx * dx + dy * dy;
                if (Math.Abs(_length) < 1e-9 * _radius * _radius) at = far == 0 ? 0 : along > 0 ? far / (2 * along) : double.NaN;
                else
                {
                    var under = along * along - _length * far;
                    at = under < 0 ? double.NaN : (along + (_length < 0 ? -1 : 1) * Math.Sqrt(under)) / _length;
                }
                if (!(at >= 0)) return 0;
            }
            if (!(at >= _stops[0].At)) return Of(_stops[0].Colour);
            int low = 0, high = _stops.Length - 1;
            while (low < high) // the last stop here or before
            {
                var middle = (low + high + 1) / 2;
                if (_stops[middle].At <= at) low = middle;
                else high = middle - 1;
            }
            var (from, colour) = _stops[low];
            if (low == _stops.Length - 1) return Of(colour);
            var (to, next) = _stops[low + 1];
            var share = (at - from) / (to - from);
            return Pack(colour.Red + (next.Red - colour.Red) * share, colour.Green + (next.Green - colour.Green) * share, colour.Blue + (next.Blue - colour.Blue) * share, colour.Opacity + (next.Opacity - colour.Opacity) * share);
        }
    }
}
