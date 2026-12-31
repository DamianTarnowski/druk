using Druk.Layout;
using Druk.Pdf;
using Druk.Vector;

namespace Druk.Docx;

/// <summary>
/// Scenes as SVG files (SVG 1.1), which Word shows sharp at any size. They hold nothing but outlines, groups, gradients and clips written into attributes, because
/// every program that knows SVG at all knows these.
/// </summary>
internal sealed class SvgFile
{
    private readonly ByteWriter _shared = new(512), _body = new(8 * 1024);
    private readonly Dictionary<Paint, int> _gradients = [];
    private readonly double _smallest;
    private int _clips;

    private SvgFile(Scene scene) => _smallest = Math.Max(scene.Width, scene.Height) / 100_000;

    public static byte[] Of(Scene scene)
    {
        var file = new SvgFile(scene);
        file.Write(scene.Layers, Transform.None);
        // A pixel is 0.75 of a point. Programs that do not ask the Word file for the size take it from here.
        var all = new ByteWriter(file._shared.Length + file._body.Length + 256).Text("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Exact(scene.Width / 0.75).Text("\" height=\"").Exact(scene.Height / 0.75)
            .Text("\" viewBox=\"0 0 ").Exact(scene.Width).Text(" ").Exact(scene.Height).Text("\">");
        if (file._shared.Length > 0) all.Text("<defs>").Bytes(file._shared.Written).Text("</defs>");
        return all.Bytes(file._body.Written).Text("</svg>").ToArray();
    }

    private void Write(IReadOnlyList<Layer> layers, Transform here)
    {
        var decimals = 0;
        for (var off = here.Growth / 2; off > _smallest && decimals < 9; off /= 10) decimals++;
        foreach (var layer in layers)
        {
            if (layer is Layer.Ink ink)
            {
                var (fill, stroke) = (ink.Fill is null ? 0 : Gradient(ink.Fill), ink.Pen is null ? 0 : Gradient(ink.Pen.Paint));
                _body.Text("<path");
                Colour("fill", ink.Fill, fill);
                if (ink is { EvenOdd: true, Fill: not null }) _body.Text(" fill-rule=\"evenodd\"");
                if (ink.Pen is { } pen) Pen(pen, stroke);
                Outline(_body, ink.Steps, decimals);
                _body.Text("/>");
                continue;
            }
            var group = (Layer.Group)layer;
            _body.Text("<g");
            var inside = group.Transform.Then(here);
            if (group.Transform != Transform.None) Matrix(_body, "transform", group.Transform);
            if (group.Opacity < 1) _body.Text(" opacity=\"").Number(group.Opacity, 3).Text("\"");
            if (group.Clip is { } clip)
            {
                _body.Text(" clip-path=\"url(#c").Int(++_clips).Text(")\"");
                _shared.Text("<clipPath id=\"c").Int(_clips).Text("\">");
                foreach (var (steps, evenOdd) in clip)
                {
                    _shared.Text(evenOdd ? "<path clip-rule=\"evenodd\"" : "<path");
                    Outline(_shared, steps, Math.Min(9, decimals + 2));
                    _shared.Text("/>");
                }
                _shared.Text("</clipPath>");
            }
            _body.Text(">");
            Write(group.Layers, inside);
            _body.Text("</g>");
        }
    }

    private void Colour(string name, Paint? paint, int gradient)
    {
        _body.Text(" ").Text(name).Text("=\"");
        if (paint is not Paint.Solid { Colour: var colour }) _ = paint is null ? _body.Text("none\"") : _body.Text("url(#g").Int(gradient).Text(")\"");
        else
        {
            Hex(_body, colour).Text("\"");
            if (colour.Opacity < 1) _body.Text(" ").Text(name).Text("-opacity=\"").Number(colour.Opacity, 3).Text("\"");
        }
    }

    private void Pen(Pen pen, int gradient)
    {
        Colour("stroke", pen.Paint, gradient);
        _body.Text(" stroke-width=\"").Exact(pen.Width).Text("\"");
        if (pen.Cap != LineCap.Flat) _body.Text(pen.Cap == LineCap.Round ? " stroke-linecap=\"round\"" : " stroke-linecap=\"square\"");
        if (pen.Join != LineJoin.Miter) _body.Text(pen.Join == LineJoin.Round ? " stroke-linejoin=\"round\"" : " stroke-linejoin=\"bevel\"");
        else if (pen.MiterLimit != 4) _body.Text(" stroke-miterlimit=\"").Exact(pen.MiterLimit).Text("\"");
        if (pen.Dashes.Count == 0) return;
        _body.Text(" stroke-dasharray=\"");
        for (var i = 0; i < pen.Dashes.Count; i++) _body.Text(i == 0 ? "" : " ").Exact(pen.Dashes[i]);
        _body.Text("\"");
        if (pen.DashStart != 0) _body.Text(" stroke-dashoffset=\"").Exact(pen.DashStart).Text("\"");
    }

    /// <summary>The number of a gradient, written down the first time it comes up. 0 for a colour.</summary>
    private int Gradient(Paint paint)
    {
        if (paint is Paint.Solid) return 0;
        if (_gradients.TryGetValue(paint, out var known)) return known;
        var number = _gradients[paint] = _gradients.Count + 1;
        var kind = paint is Paint.Linear ? "linearGradient" : "radialGradient";
        _shared.Text("<").Text(kind).Text(" id=\"g").Int(number).Text("\" gradientUnits=\"userSpaceOnUse\"");
        IReadOnlyList<Paint.Stop> stops;
        if (paint is Paint.Linear line)
        {
            stops = line.Stops;
            _shared.Text(" x1=\"").Exact(line.X1).Text("\" y1=\"").Exact(line.Y1).Text("\" x2=\"").Exact(line.X2).Text("\" y2=\"").Exact(line.Y2).Text("\"");
            if (line.Transform != Transform.None) Matrix(_shared, "gradientTransform", line.Transform);
        }
        else
        {
            var circle = (Paint.Radial)paint;
            stops = circle.Stops;
            _shared.Text(" cx=\"").Exact(circle.X).Text("\" cy=\"").Exact(circle.Y).Text("\" r=\"").Exact(circle.Radius).Text("\"");
            if (circle.Focus is { } focus) _shared.Text(" fx=\"").Exact(focus.X).Text("\" fy=\"").Exact(focus.Y).Text("\"");
            if (circle.Transform != Transform.None) Matrix(_shared, "gradientTransform", circle.Transform);
        }
        _shared.Text(">");
        foreach (var stop in stops)
        {
            Hex(_shared.Text("<stop offset=\"").Exact(stop.Offset).Text("\" stop-color=\""), stop.Colour).Text("\"");
            if (stop.Colour.Opacity < 1) _shared.Text(" stop-opacity=\"").Number(stop.Colour.Opacity, 3).Text("\"");
            _shared.Text("/>");
        }
        _shared.Text("</").Text(kind).Text(">");
        return number;
    }

    private static ByteWriter Hex(ByteWriter to, Colour colour) => to.Text("#").Text(Convert.ToHexStringLower([colour.Red, colour.Green, colour.Blue]));

    private static void Matrix(ByteWriter to, string name, Transform transform) => to.Text(" ").Text(name).Text("=\"matrix(").Matrix(transform).Text(")\"");

    private static void Outline(ByteWriter to, IReadOnlyList<Shape.Step> steps, int decimals)
    {
        to.Text(" d=\"");
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            to.Text(step.Kind switch { StepKind.Move => "M", StepKind.Line => "L", StepKind.Curve => "C", _ => "Z" });
            if (step.Kind == StepKind.Curve)
            {
                Point(step.First).Text(" ");
                Point(step.Second).Text(" ");
            }
            if (step.Kind != StepKind.Close) Point(step.End);
        }
        to.Text("\"");

        ByteWriter Point(Shape.Point place) => to.Real(place.X, decimals).Text(" ").Real(place.Y, decimals);
    }
}
