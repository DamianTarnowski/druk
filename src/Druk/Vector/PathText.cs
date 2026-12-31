using static Druk.Shape;

namespace Druk.Vector;

/// <summary>Reads the outlines of SVG (SVG 1.1, chapter 8.3): the <c>d</c> attribute with all its shortcuts.</summary>
internal static class PathText
{
    /// <summary>How far the two points of a curve stand from its ends to make a quarter of a circle of radius 1.</summary>
    public const double Quarter = 0.5522847498307936;

    /// <param name="text">The attribute.</param>
    /// <param name="most">How many pieces there may be.</param>
    /// <param name="steps">The same outline with places counted from the corner of the canvas, and nothing but straight lines and cubic curves.</param>
    public static bool TryRead(ReadOnlySpan<char> text, int most, out List<Step> steps)
    {
        steps = [];
        var scan = new Scanner(text);
        Point here = default, start = default, control = default; // control: the second point of the last curve
        var command = '\0';
        var last = '\0'; // the command before, in capitals
        scan.Space();
        while (!scan.Ended)
        {
            if (char.IsAsciiLetter(scan.Next))
            {
                command = scan.Next;
                scan.Skip();
            }
            else if (command is '\0' or 'Z' or 'z') return false;
            else if (command is 'M' or 'm') command = command == 'M' ? 'L' : 'l'; // more places after a move are lines
            if (steps.Count >= most || steps.Count == 0 && command is not ('M' or 'm')) return false;
            var from = char.IsAsciiLetterLower(command) ? here : default;
            var kind = char.ToUpperInvariant(command);
            if (last == 'Z' && kind is not ('M' or 'Z')) steps.Add(Step.Move(here.X, here.Y));
            double a = 0, b = 0, c = 0, d = 0, x = 0, y = 0;
            switch (kind)
            {
                case 'Z':
                    if (last != 'Z') steps.Add(Step.Close);
                    here = start;
                    break;
                case 'M' or 'L' or 'T':
                    if (!Pair(ref scan, from, out x, out y)) return false;
                    if (kind == 'M') start = new(x, y);
                    if (kind == 'T')
                    {
                        control = last is 'Q' or 'T' ? new(2 * here.X - control.X, 2 * here.Y - control.Y) : here;
                        steps.Add(Quadratic(here, control, new(x, y)));
                    }
                    else if (kind == 'M' && steps.Count > 0 && steps[^1].Kind == StepKind.Move) steps[^1] = Step.Move(x, y);
                    else steps.Add(kind == 'M' ? Step.Move(x, y) : Step.Line(x, y));
                    here = new(x, y);
                    break;
                case 'H':
                    if (!scan.Number(out x)) return false;
                    here = here with { X = from.X + x };
                    steps.Add(Step.Line(here.X, here.Y));
                    break;
                case 'V':
                    if (!scan.Number(out y)) return false;
                    here = here with { Y = from.Y + y };
                    steps.Add(Step.Line(here.X, here.Y));
                    break;
                case 'C' or 'S':
                    if (kind == 'S') (a, b) = last is 'C' or 'S' ? (2 * here.X - control.X, 2 * here.Y - control.Y) : (here.X, here.Y);
                    else if (!Pair(ref scan, from, out a, out b) || Comma(ref scan)) return false;
                    if (!Pair(ref scan, from, out c, out d) || Comma(ref scan) || !Pair(ref scan, from, out x, out y)) return false;
                    steps.Add(Step.Curve(a, b, c, d, x, y));
                    (control, here) = (new(c, d), new(x, y));
                    break;
                case 'Q':
                    if (!Pair(ref scan, from, out a, out b) || Comma(ref scan) || !Pair(ref scan, from, out x, out y)) return false;
                    control = new(a, b);
                    steps.Add(Quadratic(here, control, new(x, y)));
                    here = new(x, y);
                    break;
                case 'A':
                    if (!scan.Number(out a) || Comma(ref scan) || !scan.Number(out b) || Comma(ref scan) || !scan.Number(out c) || Comma(ref scan) || !scan.Flag(out var large) || Comma(ref scan)
                        || !scan.Flag(out var sweep) || Comma(ref scan) || !Pair(ref scan, from, out x, out y)) return false;
                    Arc(steps, here, Math.Abs(a), Math.Abs(b), c, large, sweep, new(x, y));
                    here = new(x, y);
                    break;
                default:
                    return false;
            }
            if (!(Math.Abs(here.X) <= Scanner.Most && Math.Abs(here.Y) <= Scanner.Most)) return false;
            last = kind;
            if (scan.Comma() && scan.Next is not ('+' or '-' or '.' or (>= '0' and <= '9'))) return false; // a comma promises one more number
        }
        return true;

        static bool Comma(ref Scanner scan)
        {
            scan.Comma();
            return false;
        }

        static bool Pair(ref Scanner scan, Point from, out double x, out double y)
        {
            y = 0;
            if (!scan.Number(out x)) return false;
            scan.Comma();
            if (!scan.Number(out y)) return false;
            (x, y) = (x + from.X, y + from.Y);
            return true;
        }
    }

    private static Step Quadratic(Point from, Point control, Point to) => Step.Curve(
        from.X + (control.X - from.X) * 2 / 3, from.Y + (control.Y - from.Y) * 2 / 3, to.X + (control.X - to.X) * 2 / 3, to.Y + (control.Y - to.Y) * 2 / 3, to.X, to.Y);

    /// <summary>
    /// An arc of an ellipse as curves, after SVG 1.1, appendix F.6. Angles are never worked out: the arc is cut into quarters from its start and what is left
    /// over, and square roots are enough for both. Square roots are the same on every processor, and sines are not.
    /// </summary>
    private static void Arc(List<Step> steps, Point from, double radiusX, double radiusY, double degrees, bool large, bool sweep, Point to)
    {
        if (from == to) return;
        if (radiusX == 0 || radiusY == 0)
        {
            steps.Add(Step.Line(to.X, to.Y));
            return;
        }
        var turn = Transform.Turn(-degrees); // clockwise on the canvas
        var (cos, sin) = (turn.A, turn.B);
        double halfX = (from.X - to.X) / 2, halfY = (from.Y - to.Y) / 2;
        double x = (cos * halfX + sin * halfY) / radiusX, y = (cos * halfY - sin * halfX) / radiusY; // from here on in radii, so the ellipse is a circle
        var far = x * x + y * y;
        if (far > 1) // too small to reach: as large as it has to be
        {
            var grow = Math.Sqrt(far);
            (radiusX, radiusY, x, y, far) = (radiusX * grow, radiusY * grow, x / grow, y / grow, 1);
        }
        var off = Math.Sqrt(Math.Max(0, 1 / far - 1)) * (large == sweep ? -1 : 1);
        double centreX = off * y, centreY = -off * x;
        double middleX = (from.X + to.X) / 2 + cos * radiusX * centreX - sin * radiusY * centreY, middleY = (from.Y + to.Y) / 2 + sin * radiusX * centreX + cos * radiusY * centreY;
        double way = sweep ? 1 : -1, startX = x - centreX, startY = y - centreY, endX = -x - centreX, endY = -y - centreY;
        if (!double.IsFinite(middleX + middleY + startX + startY + endX + endY))
        {
            steps.Add(Step.Line(to.X, to.Y));
            return;
        }
        for (var quarter = 0; ; quarter++)
        {
            double sine = way * (startX * endY - startY * endX), cosine = startX * endX + startY * endY; // of what is left
            if (quarter == 4 || (quarter > 0 || !large) && cosine > -1e-9 && (sine > -1e-9 || !large))
            {
                var half = Math.Max(0, sine) / (1 + cosine);
                Add(endX, endY, 4.0 / 3 * half / (1 + Math.Sqrt(1 + half * half)), true);
                return;
            }
            Add(-way * startY, way * startX, Quarter, false);
        }

        void Add(double nextX, double nextY, double reach, bool last)
        {
            var first = Place(startX - way * reach * startY, startY + way * reach * startX);
            var second = Place(nextX + way * reach * nextY, nextY - way * reach * nextX);
            var end = last ? to : Place(nextX, nextY);
            steps.Add(new(StepKind.Curve, first, second, end));
            (startX, startY) = (nextX, nextY);
        }

        Point Place(double across, double down) => new(middleX + cos * radiusX * across - sin * radiusY * down, middleY + sin * radiusX * across + cos * radiusY * down);
    }
}
