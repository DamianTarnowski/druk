using Druk.Layout;
using static Druk.Shape;

namespace Druk.Vector;

/// <summary>A rectangle of pixels, up to but without the last ones.</summary>
internal readonly record struct Area(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);

    public int Height => Math.Max(0, Bottom - Top);

    public bool IsNothing => Right <= Left || Bottom <= Top;

    /// <summary>The pixels of this area that a box touches.</summary>
    public Area Within(Bounds box) => box.IsNothing ? default : new(
        (int)Math.Clamp(Math.Floor(box.Left), Left, Right), (int)Math.Clamp(Math.Floor(box.Top), Top, Bottom),
        (int)Math.Clamp(Math.Ceiling(box.Right), Left, Right), (int)Math.Clamp(Math.Ceiling(box.Bottom), Top, Bottom));
}

/// <summary>
/// Finds out how much of every pixel lies inside some outlines. Each row of pixels is looked at along 16 lines, on which it is known to 1/256 of a pixel where
/// the inside starts and ends.
/// </summary>
internal sealed class Edges(Effort effort)
{
    /// <summary>What is said about a pixel that lies inside as a whole.</summary>
    public const int Full = Rows * Parts;

    private const int Rows = 16, Parts = 256;

    /// <summary>The farthest a curve may be from the straight lines drawn in its place, in pixels.</summary>
    public const double Tolerance = 0.03;

    /// <summary>A straight line down.</summary>
    /// <param name="X">Where it is on the first line that meets it.</param>
    /// <param name="Slope">How much further it is on each next one.</param>
    /// <param name="From">The first line, 16 to a pixel.</param>
    /// <param name="To">After the last.</param>
    /// <param name="Turns">1 when the outline goes down here, and -1 when up.</param>
    private readonly record struct Edge(double X, double Slope, int From, int To, int Turns);

    /// <summary>Told about pixels next to one another of which the same part is inside.</summary>
    public delegate void Found(int y, int from, int to, int inside);

    private Edge[] _edges = new Edge[64];
    private int _count;
    private int[] _here = new int[16];
    private long[] _crossings = new long[16];
    private int[] _changes = [];
    private Area _area;

    /// <summary>Starts anew, looking only at these pixels.</summary>
    public void Start(Area area) => (_area, _count) = (area, 0);

    /// <summary>Adds a figure. Lines that are left open are closed.</summary>
    public void Add(IReadOnlyList<Step> steps, Transform transform)
    {
        Point start = default, here = default;
        for (var i = 0; i < steps.Count; i++)
        {
            var step = transform.Of(steps[i]);
            switch (step.Kind)
            {
                case StepKind.Move:
                    Add(here, start);
                    here = start = step.End;
                    break;
                case StepKind.Close:
                    Add(here, start);
                    here = start;
                    break;
                case StepKind.Line:
                    Add(here, step.End);
                    here = step.End;
                    break;
                default:
                    var count = Sees(here, step) ? Pieces(here, step, Tolerance) : 1;
                    effort.Add(1 + count / 8);
                    for (var piece = 1; piece < count; piece++)
                    {
                        var next = On(here, step, (double)piece / count);
                        Add(piece == 1 ? here : On(here, step, (piece - 1.0) / count), next);
                    }
                    Add(count == 1 ? here : On(here, step, (count - 1.0) / count), step.End);
                    here = step.End;
                    break;
            }
        }
        Add(here, start);
    }

    /// <summary>Adds a figure of a few corners. All those added this way run round in one direction, so that one never takes away from another.</summary>
    public void Add(ReadOnlySpan<Point> corners)
    {
        double around = 0;
        for (var i = 2; i < corners.Length; i++)
            around += (corners[i - 1].X - corners[0].X) * (corners[i].Y - corners[0].Y) - (corners[i - 1].Y - corners[0].Y) * (corners[i].X - corners[0].X);
        for (var i = 0; i < corners.Length; i++)
        {
            var next = corners[(i + 1) % corners.Length];
            if (around >= 0) Add(corners[i], next);
            else Add(next, corners[i]);
        }
    }

    /// <summary>Whether a curve may come up in the area. Elsewhere it matters only on which side of the area it passes.</summary>
    private bool Sees(Point from, Step curve)
    {
        var box = Bounds.Nothing.With(from).With(curve.First).With(curve.Second).With(curve.End);
        return box.Right > _area.Left && box.Left < _area.Right && box.Bottom > _area.Top && box.Top < _area.Bottom;
    }

    /// <summary>How many straight lines it takes for a curve. The distance between the two falls with the square of their number.</summary>
    public static int Pieces(Point from, Step curve, double tolerance)
    {
        const int Most = 2000;
        double x = Math.Max(Math.Abs(from.X - 2 * curve.First.X + curve.Second.X), Math.Abs(curve.First.X - 2 * curve.Second.X + curve.End.X));
        double y = Math.Max(Math.Abs(from.Y - 2 * curve.First.Y + curve.Second.Y), Math.Abs(curve.First.Y - 2 * curve.Second.Y + curve.End.Y));
        return (int)Math.Clamp(Math.Ceiling(Math.Sqrt(0.75 * Math.Sqrt(x * x + y * y) / tolerance)), 1, Most);
    }

    /// <summary>A place on a curve.</summary>
    public static Point On(Point from, Step curve, double at)
    {
        double rest = 1 - at, a = rest * rest * rest, b = 3 * rest * rest * at, c = 3 * rest * at * at, d = at * at * at;
        return new(a * from.X + b * curve.First.X + c * curve.Second.X + d * curve.End.X, a * from.Y + b * curve.First.Y + c * curve.Second.Y + d * curve.End.Y);
    }

    private void Add(Point a, Point b)
    {
        var turns = 1;
        if (a.Y > b.Y) (a, b, turns) = (b, a, -1);
        double top = a.Y * Rows, bottom = b.Y * Rows, first = _area.Top * Rows, last = _area.Bottom * Rows;
        // A line counts for those whose middle it passes.
        int from = (int)Math.Ceiling(Math.Clamp(top, first, last) - 0.5), to = (int)Math.Ceiling(Math.Clamp(bottom, first, last) - 0.5);
        if (from >= to) return;
        var slope = (b.X - a.X) / (bottom - top);
        effort.Add(1 + (to - from) / 4); // each line it meets is sorted among the others
        if (_count == _edges.Length) Array.Resize(ref _edges, 2 * _count);
        _edges[_count++] = new(a.X + (from + 0.5 - top) * slope, slope, from, to, turns);
    }

    /// <summary>Tells about all pixels of which something is inside, row by row.</summary>
    public void Fill(bool evenOdd, Found found)
    {
        var edges = _edges.AsSpan(0, _count);
        edges.Sort(static (a, b) => a.From.CompareTo(b.From));
        var width = _area.Width;
        if (_changes.Length < width + 2) _changes = new int[width + 2];
        double left = _area.Left, right = _area.Right;
        int here = 0, next = 0;
        for (var y = _area.Top; y < _area.Bottom; y++)
        {
            if (here == 0)
            {
                if (next == edges.Length) return;
                y = edges[next].From / Rows;
            }
            int least = width, most = 0;
            for (var line = y * Rows; line < (y + 1) * Rows; line++)
            {
                for (; next < edges.Length && edges[next].From == line; next++)
                {
                    if (here == _here.Length)
                    {
                        Array.Resize(ref _here, 2 * here);
                        Array.Resize(ref _crossings, 2 * here);
                    }
                    _here[here++] = next;
                }
                if (here == 0) continue;
                var kept = 0;
                for (var i = 0; i < here; i++)
                {
                    ref readonly var edge = ref edges[_here[i]];
                    var x = Math.Clamp(edge.X + (line - edge.From) * edge.Slope, left, right) - left;
                    _crossings[i] = (long)(x * Parts + 0.5) << 1 | (edge.Turns > 0 ? 1L : 0);
                    if (edge.To > line + 1) _here[kept++] = _here[i];
                }
                var crossings = _crossings.AsSpan(0, here);
                here = kept;
                crossings.Sort();
                int turns = 0, start = 0;
                foreach (var crossing in crossings)
                {
                    var before = turns;
                    turns = evenOdd ? turns ^ 1 : turns + ((crossing & 1) != 0 ? 1 : -1);
                    var at = (int)(crossing >> 1);
                    if (before == 0) start = at;
                    else if (turns == 0 && at > start) Inside(start, at);
                }
            }
            if (least <= most) Tell(y, least, Math.Min(most, width - 1), found);

            void Inside(int from, int to)
            {
                // Kept as what changes from one pixel to the next, so that it takes no longer when there are many of them.
                int first = from / Parts, last = to / Parts;
                _changes[first] += Parts - from % Parts;
                _changes[first + 1] += from % Parts;
                _changes[last] -= Parts - to % Parts;
                _changes[last + 1] -= to % Parts;
                (least, most) = (Math.Min(least, first), Math.Max(most, last));
            }
        }
    }

    private void Tell(int y, int least, int most, Found found)
    {
        var inside = 0;
        for (var x = least; x <= most;)
        {
            inside += _changes[x];
            var same = _changes.AsSpan(x + 1, most - x).IndexOfAnyExcept(0);
            var next = same < 0 ? most + 1 : x + 1 + same;
            if (inside > 0) found(y, _area.Left + x, _area.Left + next, inside);
            x = next;
        }
        _changes.AsSpan(least, Math.Min(_changes.Length, most + 3) - least).Clear();
    }
}
