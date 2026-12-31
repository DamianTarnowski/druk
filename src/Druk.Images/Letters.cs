using Druk.Layout;
using Druk.Typography;
using Druk.Vector;
using static Druk.Shape;

namespace Druk.Pixels;

/// <summary>A letter as pixels: how much of each it covers, up to 255.</summary>
/// <param name="Left">How far right of the pen it starts.</param>
/// <param name="Top">How far below the pen it starts, so mostly less than zero.</param>
/// <param name="Width">Its width.</param>
/// <param name="Shares">Row by row.</param>
internal sealed record Stamp(int Left, int Top, int Width, byte[] Shares)
{
    public static readonly Stamp Nothing = new(0, 0, 0, []);

    public int Height => Width == 0 ? 0 : Shares.Length / Width;
}

/// <summary>
/// Letters as pixels. Each is worked out once for each quarter of a pixel at which it may stand, and then only put down where it comes back, on this page and on the
/// others.
/// </summary>
internal sealed class Letters(Effort effort)
{
    /// <summary>Places across a pixel at which a letter may stand.</summary>
    public const int Places = 4;

    /// <summary>
    /// Shades from nothing to all of a pixel, with these two. More cannot be told apart around a letter, and with 16 a page of black text takes half a byte for a pixel.
    /// </summary>
    public const int Steps = 15;

    private const int Largest = 128; // pixels across; a larger one is painted as any other shape
    private const int MostBytes = 32 * 1024 * 1024, MostSteps = 2_000_000; // before all is forgotten

    /// <summary>Letters of one font in one size.</summary>
    internal sealed class Set
    {
        internal required Font Font { get; init; }

        /// <summary>From units of the font to pixels, without the place.</summary>
        internal required Transform Transform { get; init; }

        internal Dictionary<int, Stamp?> Known { get; } = [];
    }

    private readonly Dictionary<(Font, Transform), Set> _sets = [];
    private readonly Dictionary<Font, GlyphReader> _readers = [];
    private readonly Cells _cells = new();
    private long _bytes, _steps;

    public Set Of(Font font, Transform transform)
    {
        var key = (font, transform with { E = 0, F = 0 });
        if (_sets.TryGetValue(key, out var set)) return set;
        if (_bytes > MostBytes || _sets.Count > 1000)
        {
            _sets.Clear();
            _bytes = 0;
        }
        return _sets[key] = new() { Font = font, Transform = key.Item2 };
    }

    public Step[] Outline(Font font, ushort glyph)
    {
        if (_steps > MostSteps)
        {
            _readers.Clear();
            _steps = 0;
        }
        if (!_readers.TryGetValue(font, out var reader)) _readers[font] = reader = new(font);
        var before = reader.Count;
        var steps = reader.Outline(glyph);
        if (reader.Count == before) return steps;
        _steps += steps.Length;
        effort.Add(10 + 8 * steps.Length); // it was put together of parts, perhaps many times over
        return steps;
    }

    /// <summary>A letter that stands so many quarters of a pixel right of the pen, or null when it is too large to be kept.</summary>
    public Stamp? Stamp(Set set, ushort glyph, int place)
    {
        var key = glyph * Places + place;
        if (set.Known.TryGetValue(key, out var known)) return known;
        if (_bytes > MostBytes) // a font may have very many letters
        {
            foreach (var one in _sets.Values) one.Known.Clear();
            set.Known.Clear();
            _bytes = 0;
        }
        var made = Make(Outline(set.Font, glyph), set.Transform with { E = place / (double)Places });
        _bytes += 100 + (made?.Shares.Length ?? 0);
        return set.Known[key] = made;
    }

    private Stamp? Make(Step[] steps, Transform transform)
    {
        var box = Bounds.Nothing;
        foreach (var step in steps)
        {
            if (step.Kind == StepKind.Close) continue;
            if (step.Kind == StepKind.Curve) box = box.With(transform.Of(step.First)).With(transform.Of(step.Second));
            box = box.With(transform.Of(step.End));
        }
        if (box.IsNothing) return Pixels.Stamp.Nothing;
        double left = Math.Floor(box.Left), top = Math.Floor(box.Top), width = Math.Ceiling(box.Right) - left, height = Math.Ceiling(box.Bottom) - top;
        if (!(width <= Largest && height <= Largest && Math.Abs(left) < 1e6 && Math.Abs(top) < 1e6)) return null;
        if (width == 0 || height == 0) return Pixels.Stamp.Nothing;
        effort.Add(10 + steps.Length + (int)(width * height) / 16);
        _cells.Start((int)width, (int)height);
        var here = transform with { E = transform.E - left, F = transform.F - top };
        Point start = default, from = default;
        foreach (var one in steps)
        {
            var step = here.Of(one);
            switch (step.Kind)
            {
                case StepKind.Move:
                    _cells.Line(from, start);
                    from = start = step.End;
                    break;
                case StepKind.Close:
                    _cells.Line(from, start);
                    from = start;
                    break;
                case StepKind.Line:
                    _cells.Line(from, step.End);
                    from = step.End;
                    break;
                default:
                    var pieces = Edges.Pieces(from, step, Edges.Tolerance);
                    effort.Add(pieces / 8);
                    var before = from;
                    for (var piece = 1; piece < pieces; piece++)
                    {
                        var next = Edges.On(from, step, (double)piece / pieces);
                        _cells.Line(before, next);
                        before = next;
                    }
                    _cells.Line(before, step.End);
                    from = step.End;
                    break;
            }
        }
        _cells.Line(from, start);
        return new((int)left, (int)top, (int)width, _cells.Shares());
    }
}

/// <summary>
/// Works out how much of each pixel lies inside an outline, exactly for a single one. Every line says how much it changes what lies right of it, and the sum along a row is the answer. Where
/// outlines cross within a pixel it is a little off, which nobody sees in a letter.
/// </summary>
internal sealed class Cells
{
    private float[] _changes = [];
    private int _width, _height;

    public void Start(int width, int height)
    {
        (_width, _height) = (width, height);
        var size = (width + 2) * height;
        if (_changes.Length < size) _changes = new float[size]; // else it is all zeros from the last time
    }

    /// <summary>Adds a line, which has to lie within the pixels. By the last digit of a number it may lie beside them.</summary>
    public void Line(Point a, Point b)
    {
        (a, b) = (new(Math.Clamp(a.X, 0, _width), Math.Clamp(a.Y, 0, _height)), new(Math.Clamp(b.X, 0, _width), Math.Clamp(b.Y, 0, _height)));
        if (a.Y == b.Y) return;
        var turns = 1.0;
        if (a.Y > b.Y) (a, b, turns) = (b, a, -1);
        double slope = (b.X - a.X) / (b.Y - a.Y), least = Math.Min(a.X, b.X), most = Math.Max(a.X, b.X);
        double x = a.X, y = a.Y, end = b.Y;
        for (var row = (int)y; y < end; row++)
        {
            double below = Math.Min(row + 1, end), next = Math.Clamp(a.X + (below - a.Y) * slope, least, most);
            Row(row * (_width + 2), Math.Min(x, next), Math.Max(x, next), (below - y) * turns);
            (x, y) = (next, below);
        }
    }

    /// <summary>The part of a line that lies in one row.</summary>
    private void Row(int start, double left, double right, double height)
    {
        var column = (int)left;
        if (right <= column + 1)
        {
            Cell(start + column, height, (left + right) / 2 - column);
            return;
        }
        var share = height / (right - left);
        for (double at = left, end; at < right; at = end, column++)
        {
            end = Math.Min(column + 1, right);
            Cell(start + column, (end - at) * share, (at + end) / 2 - column);
        }
    }

    /// <param name="at">The pixel.</param>
    /// <param name="height">How much of its height the line takes.</param>
    /// <param name="aside">How far from its left side that is, on average.</param>
    private void Cell(int at, double height, double aside)
    {
        _changes[at] += (float)(height * (1 - aside));
        _changes[at + 1] += (float)(height * aside);
    }

    /// <summary>
    /// How much more ink a pixel gets that a letter covers in part. Thin strokes never fill a pixel, and black that is spread over two looks paler than it is. Viewers make
    /// up for that as well: small print of PDFium has a tenth more ink than its outlines, and with this so has ours.
    /// </summary>
    private const float Stronger = 0.25f;

    public byte[] Shares()
    {
        var shares = new byte[_width * _height];
        for (int y = 0, to = 0; y < _height; y++)
        {
            var row = _changes.AsSpan(y * (_width + 2), _width + 2);
            float sum = 0;
            for (var x = 0; x < _width; x++, to++)
            {
                sum += row[x];
                var share = Math.Min(Math.Abs(sum), 1);
                share += Stronger * share * (1 - share);
                shares[to] = (byte)((int)(share * Letters.Steps + 0.5f) * (255 / Letters.Steps));
            }
            row.Clear();
        }
        return shares;
    }
}
