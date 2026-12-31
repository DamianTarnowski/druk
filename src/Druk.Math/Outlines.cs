using System.Runtime.CompilerServices;
using Druk.Typography;

namespace Druk.Formulas;

/// <summary>How far an outline reaches: to the left and right of the pen, and below and above the line.</summary>
internal readonly record struct Ink(double Left, double Bottom, double Right, double Top);

/// <summary>The outlines of a font, in its units. One stands for one font and serves any number of threads.</summary>
internal sealed class Outlines
{
    private static readonly ConditionalWeakTable<Font, Outlines> Known = [];

    private readonly GlyphReader _reader;
    private readonly Dictionary<ushort, Ink> _inks = [];
    private readonly Lock _reading = new();

    private Outlines(Font font) => _reader = new(font);

    public static Outlines Of(Font font) => Known.GetValue(font, one => new(one));

    /// <summary>How far the outline of a glyph reaches. The points that only bend its curves count too; in fonts made with care they do not lie further out.</summary>
    public Ink Reach(ushort glyph)
    {
        lock (_reading)
        {
            if (_inks.TryGetValue(glyph, out var known)) return known;
            double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
            foreach (var step in _reader.Outline(glyph))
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
        lock (_reading) return _reader.Outline(glyph);
    }
}
