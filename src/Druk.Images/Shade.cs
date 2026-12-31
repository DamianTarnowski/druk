namespace Druk.Pixels;

/// <summary>What gives every pixel a colour of its own: a gradient or a picture.</summary>
internal abstract class Shade
{
    /// <summary>The colours of some pixels next to one another, ready to be laid over what is there.</summary>
    /// <param name="x">The first of them.</param>
    /// <param name="y">Their row.</param>
    /// <param name="colours">Where they go.</param>
    public abstract void Row(int x, int y, Span<uint> colours);
}

/// <summary>The colours of a gradient.</summary>
/// <param name="colours">The colours from its start to its end, at even distances, and then the one before its start.</param>
/// <param name="paint">The gradient.</param>
/// <param name="here">From its places to pixels.</param>
/// <param name="opacity">How much of it is seen, up to 255.</param>
internal sealed class GradientShade(uint[] colours, Paint paint, Transform here, uint opacity) : Shade
{
    private const int Count = 1024;

    private readonly Transform _back = (paint is Paint.Linear line ? line.Transform : ((Paint.Radial)paint).Transform).Then(here).Back();

    /// <summary>The colours of a gradient from its start to its end, and the one before that, which is another when several stand at the start.</summary>
    /// <param name="paint">The gradient.</param>
    /// <param name="seenThrough">Whether its colours have an opacity of their own. In a drawing that is said beside the gradient.</param>
    public static uint[] Colours(Paint paint, bool seenThrough)
    {
        var stops = paint is Paint.Linear line ? line.Stops : ((Paint.Radial)paint).Stops;
        var colours = new uint[Count + 1];
        for (int i = 0, next = 0; i <= Count; i++)
        {
            var at = i / (Count - 1.0);
            if (i == Count) next = 0;
            else while (next < stops.Count && stops[next].Offset <= at) next++;
            Colour before = stops[Math.Max(0, next - 1)].Colour, after = stops[Math.Min(next, stops.Count - 1)].Colour;
            var share = next == 0 || next == stops.Count ? 0 : (at - stops[next - 1].Offset) / (stops[next].Offset - stops[next - 1].Offset);
            var opacity = seenThrough ? Between(before.Opacity * 255, after.Opacity * 255) : 255;
            colours[i] = Ink.Times(0xFF000000 | Between(before.Red, after.Red) | Between(before.Green, after.Green) << 8 | Between(before.Blue, after.Blue) << 16, opacity);

            uint Between(double from, double to) => (uint)Math.Round(from + (to - from) * share);
        }
        return colours;
    }

    public override void Row(int x, int y, Span<uint> to)
    {
        // Along a row a place moves by the same distance from one pixel to the next.
        double startX = _back.A * (x + 0.5) + _back.C * (y + 0.5) + _back.E, startY = _back.B * (x + 0.5) + _back.D * (y + 0.5) + _back.F;
        if (paint is Paint.Linear line)
        {
            double acrossX = line.X2 - line.X1, acrossY = line.Y2 - line.Y1, length = acrossX * acrossX + acrossY * acrossY;
            double first = ((startX - line.X1) * acrossX + (startY - line.Y1) * acrossY) / length, step = (_back.A * acrossX + _back.B * acrossY) / length;
            for (var i = 0; i < to.Length; i++) to[i] = At(first + i * step);
        }
        else
        {
            var circle = (Paint.Radial)paint;
            var focus = circle.Focus ?? new(circle.X, circle.Y);
            double acrossX = circle.X - focus.X, acrossY = circle.Y - focus.Y, square = circle.Radius * circle.Radius, length = acrossX * acrossX + acrossY * acrossY - square;
            for (var i = 0; i < to.Length; i++)
            {
                // The circles go from a point, the focus, to the whole circle, and this is the largest of them that passes the place.
                double dx = startX + i * _back.A - focus.X, dy = startY + i * _back.B - focus.Y, along = dx * acrossX + dy * acrossY, far = dx * dx + dy * dy, at;
                if (Math.Abs(length) < 1e-9 * square) at = far == 0 ? 0 : along > 0 ? far / (2 * along) : double.NaN;
                else
                {
                    var under = along * along - length * far;
                    at = under < 0 ? double.NaN : (along + (length < 0 ? -1 : 1) * Math.Sqrt(under)) / length;
                }
                to[i] = at >= 0 ? At(at) : 0;
            }
        }
        if (opacity < 255) foreach (ref var pixel in to) pixel = Ink.Times(pixel, opacity);

        uint At(double at) => colours[at >= 1 ? Count - 1 : at >= 0 ? (int)(at * (Count - 1) + 0.5) : Count];
    }
}
