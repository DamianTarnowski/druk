using Druk.Layout;
using static Druk.Shape;

namespace Druk.Vector;

/// <summary>
/// Turns a line of some thickness into what it covers: a rectangle for every straight piece, and at its corners and ends whatever the pen puts there. They lie
/// over one another, which does not matter as long as all are filled at once.
/// </summary>
/// <param name="edges">Where they go.</param>
/// <param name="effort">What the work is taken from.</param>
/// <param name="pen">The pen.</param>
/// <param name="transform">From the places of the line to pixels.</param>
/// <param name="area">The pixels that are drawn.</param>
internal sealed class Stroker(Edges edges, Effort effort, Pen pen, Transform transform, Area area)
{
    /// <summary>A place the line goes through.</summary>
    /// <param name="Place">The place.</param>
    /// <param name="Smooth">Whether it turns there only because a curve became straight pieces.</param>
    private readonly record struct Stop(Point Place, bool Smooth);

    private const double Near = 1.0 / 1024; // of a curve

    private readonly double _half = pen.Width / 2, _tolerance = Edges.Tolerance / Math.Max(transform.Growth, 1e-9);
    private readonly List<Stop> _stops = [], _dash = [], _first = [];
    private readonly List<Point> _corners = [];
    private readonly double[] _pattern = pen.Dashes.Count % 2 == 0 ? [.. pen.Dashes] : [.. pen.Dashes, .. pen.Dashes];
    private readonly double _round = pen.Dashes.Sum() * (1 + pen.Dashes.Count % 2);

    public void Add(IReadOnlyList<Step> steps)
    {
        Point start = default;
        var drawn = false; // since the last move
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            switch (step.Kind)
            {
                case StepKind.Move:
                    End(false);
                    start = step.End;
                    _stops.Add(new(start, false));
                    break;
                case StepKind.Close:
                    drawn = true;
                    To(start, false);
                    End(true);
                    _stops.Add(new(start, false));
                    break;
                case StepKind.Line:
                    drawn = true;
                    To(step.End, false);
                    break;
                default:
                    drawn = true;
                    var from = _stops[^1].Place;
                    var count = Edges.Pieces(from, step, _tolerance);
                    effort.Add(1 + count / 2);
                    // A corner or an end is as the curve goes just there, and not as the straight pieces do.
                    if (count > 1) To(Edges.On(from, step, Near), true);
                    for (var piece = 1; piece < count; piece++) To(Edges.On(from, step, (double)piece / count), true);
                    if (count > 1) To(Edges.On(from, step, 1 - Near), true);
                    To(step.End, false);
                    break;
            }
        }
        End(false);

        void To(Point place, bool smooth)
        {
            if (place != _stops[^1].Place) _stops.Add(new(place, smooth));
            else if (!smooth) _stops[^1] = _stops[^1] with { Smooth = false };
        }

        void End(bool closed)
        {
            if (drawn)
            {
                if (_round > 0 && _stops.Count > 1) Dash(closed && _stops.Count > 2);
                else if (_round > 0 && !Starts()) { }
                else Draw(_stops, closed && _stops.Count > 2, new(1, 0));
            }
            _stops.Clear();
            drawn = false;
        }
    }

    /// <summary>Whether a dash stands where the line starts, and not a gap.</summary>
    private bool Starts()
    {
        var far = pen.DashStart - Math.Floor(pen.DashStart / _round) * _round;
        var index = 0;
        while (index < _pattern.Length - 1 && far >= _pattern[index] && (far > 0 || index % 2 != 0)) far -= _pattern[index++];
        return index % 2 == 0;
    }

    /// <summary>Goes along the line and draws it in pieces.</summary>
    /// <param name="closed">Whether its end is joined to its start. Then a dash that ends there and one that starts there are one.</param>
    private void Dash(bool closed)
    {
        var seen = new Bounds(area.Left, area.Top, area.Right, area.Bottom).Wider(1).Under(transform.Back()).Wider(Layer.Reach(pen) + _half);
        double left = pen.DashStart - Math.Floor(pen.DashStart / _round) * _round;
        var index = 0;
        Skip(left);
        _dash.Clear();
        _first.Clear();
        if (index % 2 == 0) _dash.Add(_stops[0]);
        // Whether the dash is still the one from the start of the line, which waits for the last one.
        var opens = closed && index % 2 == 0;
        var whole = opens;
        Point way = default;
        for (var i = 1; i < _stops.Count; i++)
        {
            var (from, to) = (_stops[i - 1].Place, _stops[i].Place);
            double x = to.X - from.X, y = to.Y - from.Y, length = Math.Sqrt(x * x + y * y);
            if (!(length > 0)) continue;
            way = new(x / length, y / length);
            var (start, end) = Seen(from, way, length, seen);
            double at = 0;
            if (start > 0) Pass(start);
            while (left <= end - at)
            {
                at += left;
                effort.Add(Effort.Cell);
                if (index % 2 == 0)
                {
                    _dash.Add(new(On(at), false));
                    if (opens) _first.AddRange(_dash);
                    else Draw(_dash, false, way);
                    _dash.Clear();
                    opens = whole = false;
                }
                else _dash.Add(new(On(at), false));
                index = (index + 1) % _pattern.Length;
                left = _pattern[index];
            }
            left -= end - at;
            at = end;
            if (at < length) Pass(length);
            if (index % 2 == 0) _dash.Add(_stops[i]);

            Point On(double far) => new(from.X + way.X * far, from.Y + way.Y * far);

            // Where nobody sees it, no matter how many dashes there would be, it is enough to know where among them it comes out.
            void Pass(double far)
            {
                double before = _pattern[index] - left;
                for (var one = 0; one < index; one++) before += _pattern[one];
                before += far - at;
                left = before - Math.Floor(before / _round) * _round;
                index = 0;
                Skip(left);
                // What there is of a dash that goes on out of sight.
                if (_dash.Count > 0 && _dash[^1].Place != On(at)) _dash.Add(new(On(at), false));
                if (_dash.Count > 1) Draw(_dash, false, way);
                at = far;
                _dash.Clear();
                opens = whole = false;
                if (index % 2 == 0) _dash.Add(new(On(at), false));
            }
        }
        if (whole) Draw(_dash, true, way);
        else if (index % 2 == 0 && _dash.Count > 0)
        {
            for (var i = 1; i < _first.Count; i++) _dash.Add(_first[i]);
            Draw(_dash, false, way);
        }
        else if (_first.Count > 0) Draw(_first, false, way);
        _dash.Clear();

        // From the start of the pattern to this far in it. A dash without length that starts just there is still to come.
        void Skip(double far)
        {
            while (index < _pattern.Length - 1 && (far > _pattern[index] || far == _pattern[index] && far > 0)) far -= _pattern[index++];
            left = Math.Max(0, _pattern[index] - far);
        }
    }

    /// <summary>The part of a straight piece that may be in sight, as distances from its start.</summary>
    private static (double Start, double End) Seen(Point from, Point way, double length, Bounds seen)
    {
        double start = 0, end = length;
        foreach (var (at, along, least, most) in (ReadOnlySpan<(double, double, double, double)>)[(from.X, way.X, seen.Left, seen.Right), (from.Y, way.Y, seen.Top, seen.Bottom)])
        {
            if (Math.Abs(along) < 1e-12)
            {
                if (at < least || at > most) return (length, length);
                continue;
            }
            double one = (least - at) / along, other = (most - at) / along;
            (start, end) = (Math.Max(start, Math.Min(one, other)), Math.Min(end, Math.Max(one, other)));
        }
        return start < end ? (start, end) : (length, length);
    }

    /// <param name="stops">Where the line goes.</param>
    /// <param name="closed">Whether its end is joined to its start.</param>
    /// <param name="way">Which way it goes when it never leaves its place.</param>
    private void Draw(List<Stop> stops, bool closed, Point way)
    {
        Point? first = null;
        var before = way;
        for (var i = 1; i < stops.Count; i++)
        {
            var (from, to) = (stops[i - 1].Place, stops[i].Place);
            double x = to.X - from.X, y = to.Y - from.Y, length = Math.Sqrt(x * x + y * y);
            if (!(length > 0)) continue;
            way = new(x / length, y / length);
            double acrossX = -way.Y * _half, acrossY = way.X * _half;
            Corners([new(from.X + acrossX, from.Y + acrossY), new(to.X + acrossX, to.Y + acrossY), new(to.X - acrossX, to.Y - acrossY), new(from.X - acrossX, from.Y - acrossY)]);
            if (first is null) first = way;
            else Join(from, before, way, stops[i - 1].Smooth);
            before = way;
        }
        if (first is null && pen.Cap == LineCap.Flat) return;
        if (closed && first is { } start) Join(stops[0].Place, before, start, false);
        else
        {
            var begins = first ?? way;
            Cap(stops[0].Place, new(-begins.X, -begins.Y));
            Cap(stops[^1].Place, before);
        }
    }

    /// <summary>What the pen puts past an end of the line.</summary>
    private void Cap(Point place, Point way)
    {
        if (pen.Cap == LineCap.Flat) return;
        double x = way.X * _half, y = way.Y * _half;
        if (pen.Cap == LineCap.Square)
        {
            Corners([new(place.X - y, place.Y + x), new(place.X - y + x, place.Y + x + y), new(place.X + y + x, place.Y - x + y), new(place.X + y, place.Y - x)]);
            return;
        }
        _corners.Clear();
        _corners.Add(new(place.X - y, place.Y + x));
        Round(place, new(-y, x), new(x, y), 0);
        _corners.Add(new(place.X + x, place.Y + y));
        Round(place, new(x, y), new(y, -x), 0);
        _corners.Add(new(place.X + y, place.Y - x));
        Corners(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_corners));
    }

    /// <summary>Fills the gap on the outer side of a corner.</summary>
    private void Join(Point place, Point before, Point after, bool smooth)
    {
        double turn = before.X * after.Y - before.Y * after.X, along = before.X * after.X + before.Y * after.Y;
        if (turn == 0 && along > 0) return;
        var side = turn > 0 ? -_half : _half;
        Point one = new(-before.Y * side, before.X * side), other = new(-after.Y * side, after.X * side);
        _corners.Clear();
        _corners.Add(place);
        _corners.Add(new(place.X + one.X, place.Y + one.Y));
        if (smooth || pen.Join == LineJoin.Round)
        {
            if (along > -0.99) Round(place, one, other, 0);
            else // straight back: the middle between the two sides has no direction of its own
            {
                Point ahead = new(before.X * _half, before.Y * _half);
                Round(place, one, ahead, 0);
                _corners.Add(new(place.X + ahead.X, place.Y + ahead.Y));
                Round(place, ahead, other, 0);
            }
        }
        // The point of a corner is as far away as the thickness goes into the sine of half its angle.
        else if (pen.Join == LineJoin.Miter && 2 <= pen.MiterLimit * pen.MiterLimit * (1 + along)) _corners.Add(new(place.X + (one.X + other.X) / (1 + along), place.Y + (one.Y + other.Y) / (1 + along)));
        _corners.Add(new(place.X + other.X, place.Y + other.Y));
        Corners(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_corners));
    }

    /// <summary>Places on a circle between two others, by halves, which takes neither sine nor cosine.</summary>
    private void Round(Point centre, Point from, Point to, int depth)
    {
        const int Deepest = 8;
        double x = from.X + to.X, y = from.Y + to.Y, length = Math.Sqrt(x * x + y * y);
        if (depth == Deepest || !(length > 0) || _half - length / 2 < _tolerance) return;
        var middle = new Point(x / length * _half, y / length * _half);
        Round(centre, from, middle, depth + 1);
        _corners.Add(new(centre.X + middle.X, centre.Y + middle.Y));
        Round(centre, middle, to, depth + 1);
    }

    private void Corners(Span<Point> corners)
    {
        for (var i = 0; i < corners.Length; i++) corners[i] = transform.Of(corners[i]);
        edges.Add(corners);
    }
}
