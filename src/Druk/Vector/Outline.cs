using static Druk.Shape;

namespace Druk.Vector;

/// <summary>Figures of every kind as the lines and curves they are made of.</summary>
internal static class Outline
{
    public static IReadOnlyList<Step> Of(Figure figure) => figure switch
    {
        Shape.Path path => path.Steps,
        Rectangle box => Box(box.X, box.Y, box.Width, box.Height, box.CornerRadius, box.CornerRadius),
        Ellipse ellipse => Round(ellipse),
        Shape.Line line => [Step.Move(line.X1, line.Y1), Step.Line(line.X2, line.Y2)],
        Polyline { Points: { Count: > 0 } points } line => [Step.Move(points[0].X, points[0].Y), .. points.Skip(1).Select(point => Step.Line(point.X, point.Y)), .. line.Closed ? (Step[])[Step.Close] : []],
        Several several => [.. several.Figures.SelectMany(Of)],
        _ => [],
    };

    public static Step[] Box(double x, double y, double width, double height, double radiusX, double radiusY)
    {
        if (!(width > 0 && height > 0)) return [];
        (radiusX, radiusY) = (Math.Min(radiusX, width / 2), Math.Min(radiusY, height / 2));
        double right = x + width, bottom = y + height;
        if (!(radiusX > 0 && radiusY > 0)) return [Step.Move(x, y), Step.Line(right, y), Step.Line(right, bottom), Step.Line(x, bottom), Step.Close];
        double nearX = radiusX * (1 - PathText.Quarter), nearY = radiusY * (1 - PathText.Quarter);
        var steps = new List<Step>(10) { Step.Move(x + radiusX, y) };
        // Round ends leave nothing of a side, and PDFium cuts off part of a line that has a piece without length.
        var (across, down) = (width > 2 * radiusX, height > 2 * radiusY);
        if (across) steps.Add(Step.Line(right - radiusX, y));
        steps.Add(Step.Curve(right - nearX, y, right, y + nearY, right, y + radiusY));
        if (down) steps.Add(Step.Line(right, bottom - radiusY));
        steps.Add(Step.Curve(right, bottom - nearY, right - nearX, bottom, right - radiusX, bottom));
        if (across) steps.Add(Step.Line(x + radiusX, bottom));
        steps.Add(Step.Curve(x + nearX, bottom, x, bottom - nearY, x, bottom - radiusY));
        if (down) steps.Add(Step.Line(x, y + radiusY));
        steps.Add(Step.Curve(x, y + nearY, x + nearX, y, x + radiusX, y));
        steps.Add(Step.Close);
        return [.. steps];
    }

    private static Step[] Round(Ellipse ellipse)
    {
        var (x, y, wide, high) = ellipse;
        if (!(wide > 0 && high > 0)) return [];
        double across = wide * PathText.Quarter, down = high * PathText.Quarter;
        return
        [
            Step.Move(x + wide, y), Step.Curve(x + wide, y + down, x + across, y + high, x, y + high), Step.Curve(x - across, y + high, x - wide, y + down, x - wide, y),
            Step.Curve(x - wide, y - down, x - across, y - high, x, y - high), Step.Curve(x + across, y - high, x + wide, y - down, x + wide, y), Step.Close,
        ];
    }

    public static Step Of(this Transform transform, Step step) => step.Kind == StepKind.Close ? step : new(step.Kind, transform.Of(step.First), transform.Of(step.Second), transform.Of(step.End));

    /// <summary>The outline without the pieces that are no more than a straight line. PDF would fill them with a hair, and SVG has nothing there.</summary>
    public static IReadOnlyList<Step> WithInside(IReadOnlyList<Step> steps)
    {
        List<Step>? kept = null; // stays null as long as nothing is left out
        for (int from = 0, to; from < steps.Count; from = to)
        {
            for (to = from + 1; to < steps.Count && steps[to].Kind != StepKind.Move;) to++;
            var inside = HasInside(steps, from, to);
            if (!inside && kept is null) kept = [.. steps.Take(from)];
            if (inside && kept is not null) for (var i = from; i < to; i++) kept.Add(steps[i]);
        }
        return kept ?? steps;
    }

    /// <summary>The outline with a very short line for each piece that never leaves its place. With square ends SVG draws a square there and PDF nothing, as it does not know which way to turn it.</summary>
    public static IReadOnlyList<Step> WithDots(IReadOnlyList<Step> steps, double length)
    {
        List<Step>? kept = null; // stays null as long as there is no such piece
        for (int from = 0, to; from < steps.Count; from = to)
        {
            var place = steps[from].End;
            var still = true;
            for (to = from + 1; to < steps.Count && steps[to].Kind != StepKind.Move; to++)
                still &= steps[to].Kind == StepKind.Close || steps[to].End == place && (steps[to].Kind == StepKind.Line || steps[to].First == place && steps[to].Second == place);
            still &= to > from + 1; // a move alone draws nothing
            if (still && kept is null) kept = [.. steps.Take(from)];
            if (still) kept!.AddRange([Step.Move(place.X - length / 2, place.Y), Step.Line(place.X + length / 2, place.Y)]);
            else if (kept is not null) for (var i = from; i < to; i++) kept.Add(steps[i]);
        }
        return kept ?? steps;
    }

    private static bool HasInside(IReadOnlyList<Step> steps, int from, int to)
    {
        var start = steps[from].End;
        Point? end = null;
        for (var i = from + 1; i < to; i++)
        {
            var step = steps[i];
            if (step.Kind == StepKind.Close) continue;
            foreach (var point in step.Kind == StepKind.Curve ? (ReadOnlySpan<Point>)[step.First, step.Second, step.End] : [step.End])
                if (end is not { } other) end = point == start ? null : point;
                else if (Math.Abs((other.X - start.X) * (point.Y - start.Y) - (other.Y - start.Y) * (point.X - start.X)) > 1e-9 * (Math.Abs(other.X - start.X) + Math.Abs(other.Y - start.Y))) return true;
        }
        return false;
    }

    /// <summary>The smallest box around what is inside the lines, without their thickness.</summary>
    public static Bounds Around(IReadOnlyList<Step> steps, Transform transform)
    {
        var bounds = Bounds.Nothing;
        Point here = default, start = default;
        for (var i = 0; i < steps.Count; i++)
        {
            var step = transform.Of(steps[i]);
            switch (step.Kind)
            {
                case StepKind.Close:
                    here = start;
                    continue;
                case StepKind.Move:
                    start = step.End;
                    break;
                case StepKind.Curve:
                    foreach (var at in Turns(here.X, step.First.X, step.Second.X, step.End.X)) bounds = bounds.With(On(here, step, at));
                    foreach (var at in Turns(here.Y, step.First.Y, step.Second.Y, step.End.Y)) bounds = bounds.With(On(here, step, at));
                    break;
            }
            bounds = bounds.With(step.End); // a last move counts too, though nothing is drawn from there: all programs that show SVG files have it so
            here = step.End;
        }
        return bounds;
    }

    private static Point On(Point from, Step curve, double at)
    {
        double rest = 1 - at, a = rest * rest * rest, b = 3 * rest * rest * at, c = 3 * rest * at * at, d = at * at * at;
        return new(a * from.X + b * curve.First.X + c * curve.Second.X + d * curve.End.X, a * from.Y + b * curve.First.Y + c * curve.Second.Y + d * curve.End.Y);
    }

    /// <summary>Where along a curve one of its coordinates turns back.</summary>
    private static List<double> Turns(double from, double first, double second, double to)
    {
        double a = to - 3 * second + 3 * first - from, b = 2 * (second - 2 * first + from), c = first - from;
        var turns = new List<double>(2);
        void Try(double at)
        {
            if (at is > 0 and < 1) turns.Add(at);
        }

        if (Math.Abs(a) < 1e-12)
        {
            Try(-c / b);
            return turns;
        }
        var under = b * b - 4 * a * c;
        if (under < 0) return turns;
        var root = Math.Sqrt(under);
        Try((-b + root) / (2 * a));
        Try((-b - root) / (2 * a));
        return turns;
    }
}

/// <summary>A box from its left top corner to its right bottom one.</summary>
internal readonly record struct Bounds(double Left, double Top, double Right, double Bottom)
{
    public static Bounds Nothing => new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

    public bool IsNothing => Left > Right;

    public double Width => IsNothing ? 0 : Right - Left;

    public double Height => IsNothing ? 0 : Bottom - Top;

    public Bounds With(Point place) => new(Math.Min(Left, place.X), Math.Min(Top, place.Y), Math.Max(Right, place.X), Math.Max(Bottom, place.Y));

    public Bounds With(Bounds other) => new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public Bounds Wider(double by) => new(Left - by, Top - by, Right + by, Bottom + by);

    public bool Meets(Bounds other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

    /// <summary>The box around this one as it lies after a transform.</summary>
    public Bounds Under(Transform transform) => IsNothing ? Nothing : Nothing.With(transform.Of(new(Left, Top))).With(transform.Of(new(Right, Top))).With(transform.Of(new(Left, Bottom))).With(transform.Of(new(Right, Bottom)));
}
