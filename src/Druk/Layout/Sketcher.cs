using System.Runtime.CompilerServices;
using Druk.Pdf;
using Druk.Typography;
using Druk.Vector;
using static Druk.Layout.RefusedException;

namespace Druk.Layout;

/// <summary>
/// Turns drawings into the operators of a PDF, each once in a document. It is done while the document is laid out, so that a refusal can say where the mistake
/// is.
/// </summary>
internal sealed class Sketcher(Shaper shaper, Effort effort, Way way)
{
    private const int Deepest = 64;

    /// <summary>PDF/A allows 28 states of the pen in one another. After this many the rest goes to a part of its own, which counts anew.</summary>
    private const int MostSaved = 20;

    /// <summary>The same shapes on the same canvas with the same look around. Drawings copied by <c>with</c> share the list of shapes.</summary>
    private readonly struct Same(Drawing drawing, TextStyle? style) : IEquatable<Same>
    {
        private readonly IReadOnlyList<Shape> _shapes = drawing.Shapes;
        private readonly double _width = drawing.CanvasWidth, _height = drawing.CanvasHeight;
        private readonly TextStyle? _style = style;

        public bool Equals(Same other) => ReferenceEquals(_shapes, other._shapes) && _width == other._width && _height == other._height && _style == other._style;

        public override bool Equals(object? other) => other is Same same && Equals(same);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_shapes), _width, _height, _style);
    }

    /// <summary>What the pen is set to. Nothing where it is not known, as at the start of a form, which takes over whatever was set outside.</summary>
    private readonly record struct State(Transform Here, int Decimals, double Opacity, Colour? Fill, Colour? Stroke, double? Width, LineCap? Cap, LineJoin? Join, double? Miter, IReadOnlyList<double>? Dashes, double DashStart);

    /// <summary>One stream of operators on its way.</summary>
    /// <param name="form">Where they go.</param>
    /// <param name="whole">The drawing they belong to.</param>
    /// <param name="canvas">The canvas of the drawing.</param>
    /// <param name="outside">Where the places of the form lie on the canvas.</param>
    private sealed class Sheet(Form form, Form whole, Bounds canvas, Transform outside)
    {
        private readonly Stack<State> _saved = [];
        private State _state = new(Transform.None, Decimals(outside, canvas), 1, null, null, null, null, null, null, null, 0);

        public Form Form => form;

        public Form Whole => whole;

        public Bounds Canvas => canvas;

        public ByteWriter Ops => form.Operations;

        public int Saved => _saved.Count;

        /// <summary>From where the pen is to the places of the form.</summary>
        public Transform Here => _state.Here;

        public Transform ToCanvas => _state.Here.Then(outside);

        /// <summary>As many decimals as it takes for a hundred thousandth of the canvas, however much the shapes are made larger.</summary>
        private static int Decimals(Transform transform, Bounds canvas)
        {
            var wanted = Math.Max(canvas.Width, canvas.Height) / 100_000;
            var decimals = 0;
            for (var off = transform.Growth / 2; off > wanted && decimals < 9; off /= 10) decimals++;
            return decimals;
        }

        public void Save()
        {
            _saved.Push(_state);
            Ops.Text("q ");
        }

        public void Restore()
        {
            _state = _saved.Pop();
            Ops.Text("Q\n");
        }

        public void Turn(Transform transform)
        {
            var here = transform.Then(_state.Here);
            CheckNumbers(here);
            if (here.Then(outside).IsFlat) throw new RefusedException(DocumentRejection.WrongNumber, "The transforms together make everything flat, so nothing of it could be seen.");
            _state = _state with { Here = here, Decimals = Decimals(here.Then(outside), canvas) };
            Ops.Matrix(transform).Text(" cm\n");
        }

        private static void CheckNumbers(Transform transform)
        {
            foreach (var number in (ReadOnlySpan<double>)[transform.A, transform.B, transform.C, transform.D, transform.E, transform.F]) Check(number, "A number in all the transforms together", -1e9, 1e9);
        }

        /// <summary>How the places of a paint lie in the form.</summary>
        private Transform Lying(Paint paint)
        {
            var own = Own(paint).Then(Here);
            CheckNumbers(own);
            return own;
        }

        /// <summary>A part of the canvas as something that lies in another way sees it. PDF has no numbers for what is made too small.</summary>
        public static Bounds Checked(Bounds box)
        {
            foreach (var number in (ReadOnlySpan<double>)[box.Left, box.Top, box.Right, box.Bottom]) Check(number, "The room for something made smaller", -2e9, 2e9);
            return box;
        }

        private ByteWriter Point(Shape.Point place) => Ops.Real(place.X, _state.Decimals).Byte((byte)' ').Real(place.Y, _state.Decimals).Byte((byte)' ');

        /// <summary>The outline of a figure, not yet painted.</summary>
        public void Trace(Shape.Figure figure, IReadOnlyList<Shape.Step> steps)
        {
            if (figure is Shape.Rectangle { CornerRadius: 0 } box)
            {
                Point(new(box.X, box.Y));
                Point(new(box.Width, box.Height)).Text("re ");
                return;
            }
            Shape.Point start = default;
            var closed = false;
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (step.Kind == StepKind.Close)
                {
                    if (!closed) Ops.Text("h ");
                    closed = true;
                    continue;
                }
                if (closed && step.Kind != StepKind.Move) Point(start).Text("m ");
                closed = false;
                switch (step.Kind)
                {
                    case StepKind.Move:
                        start = step.End;
                        Point(start).Text("m ");
                        break;
                    case StepKind.Line:
                        Point(step.End).Text("l ");
                        break;
                    default:
                        Point(step.First);
                        Point(step.Second);
                        Point(step.End).Text("c ");
                        break;
                }
            }
        }

        public void Opacity(double opacity)
        {
            if (opacity < 1) whole.Transparent = true;
            if (_state.Opacity == opacity) return;
            form.Uses(opacity);
            Ops.Text("/G").Int(Numbers!.Opacity(opacity)).Text(" gs\n");
            _state = _state with { Opacity = opacity };
        }

        public required Resources Numbers { get; init; }

        public void Fill(Paint paint)
        {
            if (paint is Paint.Solid { Colour: var colour })
            {
                Opacity(colour.Opacity);
                colour = colour with { Opacity = 1 };
                if (_state.Fill == colour) return;
                Ops.Colour(colour).Text(" rg\n");
                _state = _state with { Fill = colour };
                return;
            }
            Ops.Text("/Pattern cs /P").Int(form.Gradient(paint, Lying(paint))).Text(" scn\n");
            _state = _state with { Fill = null };
        }

        public void Stroke(Paint paint, Pen pen)
        {
            if (paint is Paint.Solid { Colour: var colour })
            {
                Opacity(colour.Opacity);
                colour = colour with { Opacity = 1 };
                if (_state.Stroke != colour) Ops.Colour(colour).Text(" RG\n");
                _state = _state with { Stroke = colour };
            }
            else
            {
                Ops.Text("/Pattern CS /P").Int(form.Gradient(paint, Lying(paint))).Text(" SCN\n");
                _state = _state with { Stroke = null };
            }
            if (_state.Width != pen.Width) Ops.Exact(pen.Width).Text(" w\n");
            if (_state.Cap != pen.Cap) Ops.Int((int)pen.Cap).Text(" J\n");
            if (_state.Join != pen.Join) Ops.Int((int)pen.Join).Text(" j\n");
            if (pen.Join == LineJoin.Miter && _state.Miter != pen.MiterLimit)
            {
                Ops.Exact(pen.MiterLimit).Text(" M\n");
                _state = _state with { Miter = pen.MiterLimit };
            }
            if (_state.Dashes is null || !_state.Dashes.Equals(pen.Dashes) || _state.DashStart != pen.DashStart)
            {
                Ops.Text("[");
                // An odd number of dashes is written twice, which means the same: Poppler takes dashes for gaps when the line starts beyond the first round of them.
                var times = 1 + pen.Dashes.Count % 2;
                for (var i = 0; i < times; i++)
                    foreach (var dash in pen.Dashes) Ops.Exact(dash).Text(" ");
                // PDF has no place for a start below zero: it goes on by whole rounds.
                var round = pen.Dashes.Sum() * times;
                Ops.Text("] ").Exact(round == 0 ? 0 : pen.DashStart < 0 ? pen.DashStart - Math.Floor(pen.DashStart / round) * round : pen.DashStart).Text(" d\n");
            }
            _state = _state with { Width = pen.Width, Cap = pen.Cap, Join = pen.Join, Dashes = pen.Dashes, DashStart = pen.DashStart };
        }

        private static Transform Own(Paint paint) => paint switch { Paint.Linear line => line.Transform, Paint.Radial circle => circle.Transform, _ => Transform.None };

        /// <summary>Mixes the colours of what comes next with those under it, until the state is restored.</summary>
        public void Blend(string mode)
        {
            whole.Transparent = true;
            Ops.Text("/B").Int(form.Blend(mode)).Text(" gs\n");
        }

        /// <summary>Lets nothing through but where this form is white, until the state is restored.</summary>
        public void Cover(Form white)
        {
            whole.Transparent = true;
            Ops.Text("/C").Int(form.Cover(white)).Text(" gs\n");
        }

        /// <summary>Lets only as much through as the opacity of a gradient says, until the state is restored.</summary>
        public void Mask(Paint paint, Bounds area)
        {
            whole.Transparent = true;
            Opacity(1);
            Ops.Text("/M").Int(form.Mask(paint, Own(paint), Checked(area))).Text(" gs\n");
        }
    }

    private readonly Dictionary<Same, Form> _known = [];
    private readonly Dictionary<Font, GlyphReader> _fonts = [];

    public Form Make(Drawing drawing, TextStyle around)
    {
        if (_known.TryGetValue(new(drawing, null), out var known) || _known.TryGetValue(new(drawing, around), out known)) return known;
        Check(drawing.CanvasWidth, "The width of a canvas", 0.01, 1_000_000);
        Check(drawing.CanvasHeight, "The height of a canvas", 0.01, 1_000_000);
        var canvas = new Bounds(0, 0, drawing.CanvasWidth, drawing.CanvasHeight);
        var form = new Form(canvas, together: false);
        Draw(drawing.Shapes, nameof(Drawing.Shapes), new(form, form, canvas, Transform.None) { Numbers = shaper.Resources }, around, 0);
        return _known[new(drawing, form.HasLabels ? around : null)] = form;
    }

    private void Draw(IReadOnlyList<Shape> shapes, string name, Sheet sheet, TextStyle around, int depth)
    {
        if (depth > Deepest) throw new RefusedException(DocumentRejection.Misplaced, $"Groups of shapes stand inside groups over {Deepest} deep.");
        var length = way.Length;
        for (var i = 0; i < shapes.Count; i++)
        {
            way.Enter(name, i);
            effort.Add(Effort.Cell);
            switch (shapes[i])
            {
                case null:
                    break;
                case Shape.Figure figure:
                    Draw(figure, sheet);
                    break;
                case Shape.Group group:
                    Draw(group, sheet, around, depth);
                    break;
                case Shape.Label label:
                    Draw(label, sheet, around);
                    break;
                case Shape.Words words:
                    foreach (var one in WordPlaces.Of(words, around, shaper, sheet.Canvas, sheet.ToCanvas))
                    {
                        var edge = one.Edge is null ? null : one.Outline(_fonts, effort);
                        if (edge is not null && one.EdgeUnder) Draw(edge, sheet);
                        Write(one.Shape, one.Line, one.Left, one.Baseline, sheet);
                        if (edge is not null && !one.EdgeUnder) Draw(edge, sheet);
                    }
                    sheet.Whole.HasLabels = true;
                    break;
                case Shape.Signs signs:
                    if (Ready(signs.Colour) is null) break;
                    effort.Add(signs.Glyphs.Count);
                    var (set, all, x, y) = Place(signs, shaper);
                    Write(set, all, x, y, sheet);
                    break;
                default:
                    throw new RefusedException(DocumentRejection.Misplaced, $"Druk does not know {shapes[i].GetType().Name}.");
            }
            way.Back(length);
        }
    }

    private void Draw(Shape.Group group, Sheet sheet, TextStyle around, int depth)
    {
        var opacity = Rounding.To(Check(group.Opacity, "The opacity of a group", 0, 1), 3);
        var transform = group.Transform;
        foreach (var number in (ReadOnlySpan<double>)[transform.A, transform.B, transform.C, transform.D, transform.E, transform.F]) Check(number, "A number in a transform", -Scanner.Most, Scanner.Most);
        if (transform.IsFlat) throw new RefusedException(DocumentRejection.WrongNumber, "A transform makes everything in a group flat, so nothing of it could be seen.");
        var several = group.Clip as Shape.Several;
        var steps = several is null && group.Clip is { } clip ? Steps(clip) : null;
        if (group.Shapes.Count == 0 || opacity == 0 || steps is { Count: 0 }) return;

        var together = opacity < 1 || several is not null || group.Blend is not null;
        var apart = together || sheet.Saved >= MostSaved;
        if (!apart && steps is null && transform == Transform.None)
        {
            Draw(group.Shapes, nameof(Shape.Group.Shapes), sheet, around, depth + 1);
            return;
        }
        sheet.Save();
        if (transform != Transform.None) sheet.Turn(transform);
        if (steps is not null)
        {
            sheet.Trace(group.Clip!, steps);
            sheet.Ops.Text(group.Clip!.EvenOdd ? "W* n\n" : "W n\n");
        }
        if (!apart) Draw(group.Shapes, nameof(Shape.Group.Shapes), sheet, around, depth + 1);
        else
        {
            // It is as large as the canvas, seen from where the group is.
            var box = Sheet.Checked(sheet.Canvas.Under(sheet.ToCanvas.Back()));
            var part = new Form(box, together);
            Draw(group.Shapes, nameof(Shape.Group.Shapes), new(part, sheet.Whole, sheet.Canvas, sheet.ToCanvas) { Numbers = shaper.Resources }, around, depth + 1);
            sheet.Opacity(opacity);
            if (group.Blend is { } mode and not Shape.Group.Apart) sheet.Blend(mode);
            if (several is not null) sheet.Cover(White(several, box, sheet, around, depth));
            sheet.Ops.Text("/X").Int(sheet.Form.Part(part)).Text(" Do\n");
        }
        sheet.Restore();
    }

    /// <summary>These shapes in white, to see something only where they are, and as little of it as there is of them.</summary>
    private Form White(Shape.Several several, Bounds box, Sheet around, TextStyle style, int depth)
    {
        var form = new Form(box, together: true);
        Draw([.. several.Shapes.Select(Whitened)], nameof(Shape.Group.Clip), new(form, around.Whole, around.Canvas, around.ToCanvas) { Numbers = shaper.Resources }, style, depth + 1);
        return form;
    }

    private static Shape Whitened(Shape shape) => shape switch
    {
        Shape.Figure figure => figure with { Fill = Whitened(figure.Fill), Stroke = null },
        Shape.Group group => new Shape.Group([.. group.Shapes.Select(Whitened)]) { Transform = group.Transform, Opacity = group.Opacity, Clip = group.Clip },
        _ => shape,
    };

    private static Paint Whitened(Paint? fill)
    {
        IReadOnlyList<Paint.Stop> Stops(IReadOnlyList<Paint.Stop> stops) => [.. stops.Select(stop => stop with { Colour = Colour.White with { Opacity = stop.Colour.Opacity } })];
        return fill switch
        {
            Paint.Solid solid => Colour.White with { Opacity = solid.Colour.Opacity },
            Paint.Linear line when line.Stops.Any(stop => stop.Colour.Opacity < 1) => new Paint.Linear(line.X1, line.Y1, line.X2, line.Y2, Stops(line.Stops)) { Transform = line.Transform },
            Paint.Radial circle when circle.Stops.Any(stop => stop.Colour.Opacity < 1) => new Paint.Radial(circle.X, circle.Y, circle.Radius, Stops(circle.Stops)) { Focus = circle.Focus, Transform = circle.Transform },
            _ => Colour.White,
        };
    }

    /// <summary>The outline of a figure whose numbers make sense.</summary>
    private IReadOnlyList<Shape.Step> Steps(Shape.Figure figure)
    {
        if (figure is Shape.Rectangle box)
        {
            Check(box.Width, "The width of a rectangle", 0, Scanner.Most);
            Check(box.Height, "The height of a rectangle", 0, Scanner.Most);
            Check(box.CornerRadius, nameof(Shape.Rectangle.CornerRadius), 0, Scanner.Most);
        }
        else if (figure is Shape.Ellipse ellipse)
        {
            Check(ellipse.RadiusX, "The radius of an ellipse", 0, Scanner.Most);
            Check(ellipse.RadiusY, "The radius of an ellipse", 0, Scanner.Most);
        }
        var steps = Outline.Of(figure);
        effort.Add((int)Math.Min(int.MaxValue, 4L * steps.Count));
        if (steps.Count > 0 && steps[0].Kind != StepKind.Move) throw new RefusedException(DocumentRejection.Misplaced, "A path has to start with a move.");
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.Kind == StepKind.Curve)
            {
                Place(step.First);
                Place(step.Second);
            }
            if (step.Kind != StepKind.Close) Place(step.End);
        }
        return steps;

        static void Place(Shape.Point place)
        {
            Check(place.X, "A place in a drawing", -Scanner.Most, Scanner.Most);
            Check(place.Y, "A place in a drawing", -Scanner.Most, Scanner.Most);
        }
    }

    private void Draw(Shape.Figure figure, Sheet sheet)
    {
        var steps = Steps(figure);
        var fill = figure is Shape.Line ? null : Ready(figure.Fill);
        var pen = figure.Stroke;
        if (pen is not null) CheckPen(pen, sheet);
        var stroke = pen is { Width: > 0 } ? Ready(pen.Paint) : null;
        if (steps.Count == 0) return;
        var along = pen is { Cap: LineCap.Square } ? Outline.WithDots(steps, pen.Width / 50) : steps;
        if (fill is { Opacity: 1 } && stroke is { Opacity: 1, Paint: Paint.Solid }) // PDFium paints a gradient along the line before the inside, not after
        {
            sheet.Opacity(1);
            sheet.Fill(fill.Value.Paint);
            sheet.Stroke(stroke.Value.Paint, pen!);
            sheet.Trace(figure, along);
            sheet.Ops.Text(figure.EvenOdd ? "B*\n" : "B\n");
            return;
        }
        // One after the other, because the line is seen through together with what it covers of the inside.
        if (fill is { } inside && Outline.WithInside(steps) is { Count: > 0 } filled)
        {
            var masked = Start(inside, 0);
            sheet.Fill(inside.Paint);
            sheet.Trace(figure, filled);
            sheet.Ops.Text(figure.EvenOdd ? "f*\n" : "f\n");
            if (masked) sheet.Restore();
        }
        if (stroke is { } edge)
        {
            var masked = Start(edge, pen!.Width * Math.Max(pen.Join == LineJoin.Miter ? pen.MiterLimit : 1, 1.5));
            sheet.Stroke(edge.Paint, pen);
            sheet.Trace(figure, along);
            sheet.Ops.Text("S\n");
            if (masked) sheet.Restore();
        }

        bool Start((Paint Paint, double? Opacity) look, double wider)
        {
            if (look.Opacity is { } same)
            {
                sheet.Opacity(same);
                return false;
            }
            sheet.Save();
            sheet.Mask(look.Paint, Outline.Around(steps, Transform.None).Wider(wider + 1));
            return true;
        }
    }

    private static void CheckPen(Pen pen, Sheet sheet)
    {
        Check(pen.Width, "The thickness of a line", 0, 1_000_000);
        Check(pen.MiterLimit, nameof(Pen.MiterLimit), 1, 1_000_000);
        Check(pen.DashStart, nameof(Pen.DashStart), -1_000_000, 1_000_000);
        if (!Enum.IsDefined(pen.Cap) || !Enum.IsDefined(pen.Join)) throw new RefusedException(DocumentRejection.WrongNumber, "A line has an end or a corner there is no name for.");
        if (pen.Dashes.Count == 0) return;
        double sum = 0;
        foreach (var dash in pen.Dashes) sum += Check(dash, "A dash", 0, 1_000_000);
        // With dashes too small to be seen, a program that shows the file would draw millions of them.
        if (!(sum * sheet.ToCanvas.Growth * 20_000 >= Math.Max(sheet.Canvas.Width, sheet.Canvas.Height))) throw new RefusedException(DocumentRejection.WrongNumber, "The dashes of a line are too short to be seen.");
    }

    /// <summary>A paint with numbers that make sense, and its opacity when that is the same everywhere. Nothing when it cannot be seen.</summary>
    public static (Paint Paint, double? Opacity)? Ready(Paint? paint)
    {
        switch (paint)
        {
            case null:
                return null;
            case Paint.Solid { Colour: var colour }:
                colour = colour with { Opacity = Rounding.To(Check(colour.Opacity, "The opacity of a colour", 0, 1), 3) };
                return colour.Opacity == 0 ? null : (colour, colour.Opacity);
        }
        var (stops, transform) = paint switch { Paint.Linear line => (line.Stops, line.Transform), Paint.Radial circle => (circle.Stops, circle.Transform), _ => throw new RefusedException(DocumentRejection.Misplaced, $"Druk does not know {paint.GetType().Name}.") };
        if (stops.Count == 0) return null;
        double at = 0, least = 1, most = 0;
        foreach (var stop in stops)
        {
            if (!(stop.Offset >= at && stop.Offset <= 1)) throw new RefusedException(DocumentRejection.WrongNumber, FormattableString.Invariant($"A gradient has a stop at {stop.Offset} after one at {at}; they go from 0 to 1 in this order."));
            at = stop.Offset;
            var opacity = Rounding.To(Check(stop.Colour.Opacity, "The opacity of a colour", 0, 1), 3);
            (least, most) = (Math.Min(least, opacity), Math.Max(most, opacity));
        }
        foreach (var number in (ReadOnlySpan<double>)[transform.A, transform.B, transform.C, transform.D, transform.E, transform.F]) Check(number, "A number in the transform of a gradient", -Scanner.Most, Scanner.Most);
        var flat = transform.IsFlat;
        switch (paint)
        {
            case Paint.Linear line:
                foreach (var number in (ReadOnlySpan<double>)[line.X1, line.Y1, line.X2, line.Y2]) Check(number, "A place in a gradient", -Scanner.Most, Scanner.Most);
                flat |= line.X1 == line.X2 && line.Y1 == line.Y2;
                break;
            case Paint.Radial circle:
                foreach (var number in (ReadOnlySpan<double>)[circle.X, circle.Y, circle.Focus?.X ?? 0, circle.Focus?.Y ?? 0]) Check(number, "A place in a gradient", -Scanner.Most, Scanner.Most);
                Check(circle.Radius, "The radius of a gradient", 0, Scanner.Most);
                flat |= circle.Radius == 0;
                break;
        }
        if (most == 0) return null;
        return flat ? Ready(stops[^1].Colour) : (paint, least == most ? least : null);
    }

    private void Draw(Shape.Label label, Sheet sheet, TextStyle around)
    {
        Check(label.X, "The place of a label", -Scanner.Most, Scanner.Most);
        Check(label.Y, "The place of a label", -Scanner.Most, Scanner.Most);
        if (string.IsNullOrEmpty(label.Text)) return;
        var (shape, line, left, baseline, high, low) = Place(label, around, shaper);
        var (canvas, seen) = (sheet.Canvas, new Bounds(left, baseline - high, left + line.Width, baseline + low).Under(sheet.ToCanvas));
        var spare = 0.05 + Math.Max(canvas.Width, canvas.Height) / 10_000;
        var text = label.Text.ReplaceLineEndings(" ");
        foreach (var (over, edge) in (ReadOnlySpan<(double, string)>)[(canvas.Left - seen.Left, "left"), (seen.Right - canvas.Right, "right"), (canvas.Top - seen.Top, "upper"), (seen.Bottom - canvas.Bottom, "lower")])
            if (!(over <= spare)) throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"The label '{(text.Length > 40 ? text[..40] + "..." : text)}' goes {over:0.#} points past the {edge} edge of the drawing. Make room, or set {nameof(Shape.Label.MaxWidth)}."));

        Write(shape, line, left, baseline, sheet);
        sheet.Whole.HasLabels = true;
    }

    private void Write(TextShape shape, TextShape.Line line, double left, double baseline, Sheet sheet)
    {
        sheet.Opacity(1);
        sheet.Save();
        sheet.Turn(new(1, 0, 0, -1, left, baseline)); // letters stand upright only where places are counted from the bottom
        shape.Draw(new Painter(shaper.Resources, 0, sheet.Ops), line, Align.Left, 0, -line.Above, line.Width);
        sheet.Restore();
        var pictures = false;
        foreach (var glyph in shape.Glyphs)
        {
            var run = shape.Runs[glyph.Run];
            if (!run.Font.Font.IsColoured || glyph.Slot == 0 || run.Font.InColours(glyph.Slot, run.Colour) is not { Form: { Operations.Length: > 0 } emblem }) continue;
            pictures = true;
            sheet.Form.Uses(emblem);
            sheet.Whole.Transparent |= emblem.Transparent;
        }
        foreach (var one in shape.Runs)
        {
            sheet.Form.Uses(one.Font);
            var opacity = Rounding.To(one.Colour.Opacity, 3);
            if (opacity == 1) continue;
            sheet.Form.Uses(opacity);
            if (pictures) sheet.Form.Uses(1); // for them it was set back
            sheet.Whole.Transparent = true;
        }
    }

    /// <summary>Glyphs that are placed already, as a line of text.</summary>
    public static (TextShape Shape, TextShape.Line Line, double Left, double Baseline) Place(Shape.Signs signs, Shaper shaper)
    {
        var font = shaper.Resources.Use(signs.Font);
        var glyphs = new Glyph[signs.Glyphs.Count];
        double width = 0;
        for (var i = 0; i < glyphs.Length; i++)
        {
            var (glyph, means, advance) = signs.Glyphs[i];
            glyphs[i] = new(font.Slot(means, glyph), 0, GlyphKind.Visible, advance, 0);
            width += advance;
        }
        return (new(glyphs, [new(font, Check(signs.Size, "The size of a sign", 0.01), signs.Colour, 0, false, false, null, 0, 0, false, null)], [], null, 0, 0), new(0, glyphs.Length, false, true, width, 0, 0, 0), signs.X, signs.Y);
    }

    /// <summary>The words of a label with the place where they start, and how far they reach above and below the line they stand on.</summary>
    public static (TextShape Shape, TextShape.Line Line, double Left, double Baseline, double High, double Low) Place(Shape.Label label, TextStyle around, Shaper shaper)
    {
        var (shape, line) = shaper.InOneLine(label.Text.ReplaceLineEndings(" "), Shaper.Combine(label.Style, around), label.MaxWidth is { } most ? Check(most, nameof(Shape.Label.MaxWidth), 0.1, Scanner.Most) : null);
        var run = shape.Runs[0];
        double high = run.Size * run.Font.Font.CapHeight / run.Font.Font.UnitsPerEm, low = -run.Size * run.Font.Font.Descender / run.Font.Font.UnitsPerEm;
        var left = label.X - label.Anchor switch { Align.Centre => line.Width / 2, Align.Right => line.Width, _ => 0 };
        return (shape, line, left, label.Y + label.Vertical switch { VerticalAlign.Top or VerticalAlign.Stretch => high, VerticalAlign.Middle => high / 2, _ => 0 }, high, low);
    }
}
