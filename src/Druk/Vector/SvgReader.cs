using System.Text;
using Druk.Pdf;
using static Druk.Shape;

namespace Druk.Vector;

/// <summary>Turns the elements of an SVG file into shapes (SVG 1.1, with what browsers took over from SVG 2).</summary>
internal sealed class SvgReader
{
    private const int MostShapes = 200_000, MostSteps = 1_000_000, MostGroups = 60; // a drawing takes 64 of them, one in another
    private const long MostLetters = 400_000_000; // in values that are read, again each time a thing is drawn; 200,000 things with a page of them each

    private readonly SvgNode _root;
    private readonly Gaps _gaps;
    private readonly SvgStyles _styles;
    private readonly Dictionary<string, SvgNode> _ids = new(StringComparer.Ordinal);
    private readonly HashSet<SvgNode> _open = []; // what a use is being drawn of right now
    private int _shapes, _steps;

    /// <summary>How large the letters of the whole file are.</summary>
    private double _rem = 16;

    /// <summary>What percentages are counted from.</summary>
    private readonly record struct Port(double Width, double Height)
    {
        public double Across => Math.Sqrt((Width * Width + Height * Height) / 2);
    }

    private enum Way { X, Y, Both }

    public SvgReader(SvgNode root, Gaps gaps)
    {
        (_root, _gaps, _styles) = (root, gaps, new(root, gaps));
        for (var waiting = new Stack<SvgNode>([root]); waiting.TryPop(out var node);)
        {
            if (node["id"] is { Length: > 0 } id) _ids.TryAdd(id, node);
            for (var i = node.Children.Count - 1; i >= 0; i--) waiting.Push(node.Children[i]);
        }
    }

    public Drawing Read()
    {
        var box = ViewBox(_root);
        double? Side(string name, double whole)
        {
            if (Look(_root, name) is not { } said || said is "" or "auto") return null;
            var scan = Scan(said);
            if (scan.Number(out var number) && scan.Rest is "%") return box is null ? null : whole * number / 100;
            return Length(_root, name, said, default, Way.X);
        }

        double? wide = Side("width", box?.Width ?? 0), high = Side("height", box?.Height ?? 0);
        var (width, height) = (wide, high, box) switch
        {
            ({ } w, { } h, _) => (w, h),
            ({ } w, null, { Width: > 0 } from) => (w, w * from.Height / from.Width),
            (null, { } h, { Height: > 0 } from) => (h * from.Width / from.Height, h),
            (null, null, { } from) => (from.Width, from.Height),
            _ => throw new WrongSvgException("The SVG file says neither how large it is nor has a viewBox."),
        };
        if (!(width >= 0.01 && height >= 0.01 && width <= 1_000_000 && height <= 1_000_000)) throw new WrongSvgException(FormattableString.Invariant($"The SVG file has a size of {width} by {height}, which cannot be shown."));
        const double Pixel = 0.75;
        var (port, fit) = (new Port(width, height), Transform.None);
        if (box is { } view) (port, fit) = (new(view.Width, view.Height), Fit(view, width, height, _root["preserveAspectRatio"]));
        var shapes = new List<Shape>();
        if (box is not { } seen || seen is { Width: > 0, Height: > 0 })
        {
            var inside = new List<Shape>();
            if ((Look(_root, "background-color") ?? Look(_root, "background")) is { } behind && behind is not ("" or "none" or "transparent"))
                if (SvgColour.TryRead(behind, out var colour)) inside.Add(new Rectangle(0, 0, width, height) { Fill = colour });
                else _gaps.Add($"{_root}: background");
            if (_root["systemLanguage"] is not null) _gaps.Add($"{_root}: systemLanguage");
            if (_root["transform"] is not (null or "" or "none") || Look(_root, "transform") is not (null or "none")) _gaps.Add($"{_root}: transform");
            else if (Look(_root, "display") != "none") Container(_root, new(), port, inside, 0, fit, null);
            Add(shapes, new Group(inside) { Transform = Transform.Scale(Pixel) });
        }
        if (Depth(shapes) > MostGroups) throw new WrongSvgException($"The SVG file has groups inside groups over {MostGroups} deep.");
        return new(width * Pixel, height * Pixel, shapes);
    }

    private static int Depth(IReadOnlyList<Shape> shapes)
    {
        var most = 0;
        foreach (var shape in shapes) if (shape is Group group) most = Math.Max(most, 1 + Depth(group.Shapes));
        return most;
    }

    /// <summary>Puts a group among the others, or only what is in it when it changes nothing.</summary>
    private static void Add(List<Shape> into, Group group)
    {
        if (group.Shapes.Count == 0 || group.Opacity <= 0 || group.Transform.IsFlat) return;
        if (group is { Clip: null, Opacity: >= 1 } && group.Transform == Transform.None) into.AddRange(group.Shapes);
        else if (group is { Clip: null, Opacity: >= 1, Shapes: [Group { } only] }) into.Add(only with { Transform = only.Transform.Then(group.Transform) });
        else into.Add(group);
    }

    // Elements

    /// <param name="node">What to draw.</param>
    /// <param name="around">What it takes from outside.</param>
    /// <param name="port">What percentages are counted from.</param>
    /// <param name="into">Where its shapes go.</param>
    /// <param name="depth">How many elements there are around it.</param>
    /// <param name="use">The element that asks for it from elsewhere.</param>
    private void Render(SvgNode node, SvgLook around, Port port, List<Shape> into, int depth, SvgNode? use = null)
    {
        if (++_shapes > MostShapes) throw new WrongSvgException("The SVG file draws over 200,000 things.");
        if (depth > SvgFile.Deepest) throw new WrongSvgException($"The SVG file has elements inside elements over {SvgFile.Deepest} deep.");
        if (Look(node, "display") == "none" || node["requiredExtensions"] is { Length: > 0 }) return;
        if (node["systemLanguage"] is not null) _gaps.Add($"{node}: systemLanguage"); // a drawing does not know who reads it
        switch (node.Name)
        {
            case "g" or "a":
                Container(node, around, port, into, depth, Transform.None, null);
                return;
            case "svg" or "symbol" when node.Name == "svg" || use is not null:
                Window(node, around, port, into, depth, use);
                return;
            case "switch":
                Container(node, around, port, into, depth, Transform.None, node.Children.FirstOrDefault(child => child["requiredExtensions"] is null or "" && child["systemLanguage"] is null) ?? node.Children.FirstOrDefault());
                return;
            case "use":
                Use(node, around, port, into, depth);
                return;
            case "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon":
                Draw(node, around, port, into);
                return;
            case "text":
                Write(node, around, port, into);
                return;
            case "defs" or "symbol" or "clipPath" or "mask" or "marker" or "pattern" or "linearGradient" or "radialGradient" or "filter" or "style" or "title" or "desc" or "metadata" or "view" or "cursor" or "font" or "font-face" or "color-profile" or "solidColor"
                or "script" or "animate" or "animateTransform" or "animateMotion" or "animateColor" or "set" or "handler" or "listener" or "discard": // the last ones were told of when the file was read
                return;
            default:
                _gaps.Add(node.ToString());
                return;
        }
    }

    /// <summary>
    /// Everything inside an element, moved, cut and seen through as it says. What is inside may have places of its own (<paramref name="inner"/>), there may be
    /// only one child to draw, and an element may show no more than a part (<paramref name="edge"/>).
    /// </summary>
    private void Container(SvgNode node, SvgLook around, Port port, List<Shape> into, int depth, Transform inner, SvgNode? only, Figure? edge = null)
    {
        var look = Apply(around, node, port);
        var inside = new List<Shape>();
        Inside(inside);
        Finish(node, port, into, inside, Inside, inner, Moved(node), edge);

        void Inside(List<Shape> shapes)
        {
            foreach (var child in only is null ? node.Children : [only]) Render(child, look, port, shapes, depth + 1);
        }
    }

    /// <summary>
    /// What every element may say about itself as a whole. When it is cut to a part of its own size, what is inside is drawn <paramref name="again"/> to find
    /// out how large it is, because things that are not seen count too.
    /// </summary>
    private void Finish(SvgNode node, Port port, List<Shape> into, List<Shape> shapes, Action<List<Shape>> again, Transform inner, Transform outer, Figure? edge = null)
    {
        if (shapes.Count == 0) return;
        if (_outlines)
        {
            into.Add(new Group(shapes) { Transform = inner.Then(outer) });
            return;
        }
        if (inner != Transform.None || edge is not null)
        {
            var moved = new List<Shape>();
            Add(moved, new Group(shapes) { Transform = inner });
            if (edge is not null) moved = [new Group(moved) { Clip = edge }];
            shapes = moved;
        }
        if (Clips(node, port, Size, 0) is not { } clips) return;
        for (var i = clips.Count - 1; i > 0; i--) shapes = [new Group(shapes) { Clip = clips[i] }];
        Add(into, new Group(shapes) { Transform = outer, Opacity = Share(node, "opacity", 1), Clip = clips.Count > 0 ? clips[0] : null });

        Bounds Size()
        {
            var all = new List<Shape>();
            _outlines = true;
            again(all);
            _outlines = false;
            return Around(all, inner);
        }
    }

    private bool _outlines; // whether things are drawn only to see how large they are

    /// <summary>An element with a canvas of its own: <c>svg</c> inside another one, or a <c>symbol</c>.</summary>
    private void Window(SvgNode node, SvgLook around, Port port, List<Shape> into, int depth, SvgNode? use)
    {
        // The size may come from the element that uses it.
        double Side(string name, Way way, double whole) =>
            (use is null ? null : Look(use, name)) is { } said and not "auto" ? Length(use!, name, said, port, way) ?? whole : Look(node, name) is { } own and not "auto" ? Length(node, name, own, port, way) ?? whole : whole;

        double width = Side("width", Way.X, port.Width), height = Side("height", Way.Y, port.Height), x, y;
        (x, y) = (Length(node, "x", port, Way.X), Length(node, "y", port, Way.Y));
        if (!(width > 0 && height > 0)) return;
        var (inner, inside) = (Transform.Move(x, y), new Port(width, height));
        if (ViewBox(node) is { } box)
        {
            if (box.Width == 0 || box.Height == 0) return;
            (inner, inside) = (Fit(box, width, height, node["preserveAspectRatio"]).Then(inner), new(box.Width, box.Height));
        }
        var edge = Look(node, "overflow") is "visible" or "auto" ? null : new Rectangle(x, y, width, height);
        Container(node, around, inside, into, depth, inner, null, edge);
    }

    private void Use(SvgNode node, SvgLook around, Port port, List<Shape> into, int depth)
    {
        if (Target(node["href"]) is not { } target)
        {
            _gaps.Wrong($"{node} leads nowhere{(node["href"] is { } link ? $", to {SvgStyles.Short(link)}" : "")}");
            return;
        }
        if (!_open.Add(target))
        {
            _gaps.Wrong($"{node} goes round in a circle");
            return;
        }
        var inside = new List<Shape>();
        var look = Apply(around, node, port);
        Inside(inside);
        Finish(node, port, into, inside, Inside, Transform.None, Transform.Move(Length(node, "x", port, Way.X), Length(node, "y", port, Way.Y)).Then(Moved(node)));
        _open.Remove(target);

        void Inside(List<Shape> shapes) => Render(target, look, port, shapes, depth + 1, node);
    }

    private void Draw(SvgNode node, SvgLook around, Port port, List<Shape> into)
    {
        var look = Apply(around, node, port);
        if (!look.Visible && !_outlines || Read(node, port) is not { } figure) return;
        var steps = Outline.Of(figure);
        Count(steps.Count);
        if (steps.Count == 0) return;
        if (_outlines)
        {
            into.Add(new Group([figure]) { Transform = Moved(node) });
            return;
        }
        if (look.Dashes.Count > 0 && node["pathLength"] is not null) _gaps.Add($"{node}: pathLength");
        Bounds? bounds = null;
        Bounds Around() => bounds ??= Outline.Around(steps, Transform.None);
        var fill = figure is Shape.Line ? null : Painted(look.Fill, look.FillOpacity, look, port, node, Around);
        var stroke = look.StrokeWidth > 0 ? Painted(look.Stroke, look.StrokeOpacity, look, port, node, Around) : null;
        if (fill is null && stroke is null) return;
        if (Clips(node, port, Around, 0) is not { } clips) return;
        var opacity = Share(node, "opacity", 1);
        if (opacity <= 0) return;
        if (opacity < 1 && (fill is null || stroke is null)) (fill, stroke, opacity) = (Faded(fill, opacity), Faded(stroke, opacity), 1);
        var whole = figure with { Fill = fill, EvenOdd = look.FillEvenOdd, Stroke = stroke is null ? null : Edge(look, stroke) };
        List<Shape> shapes = look.StrokeUnder && fill is not null && stroke is not null ? [whole with { Fill = null }, whole with { Stroke = null }] : [whole];
        for (var i = clips.Count - 1; i > 0; i--) shapes = [new Group(shapes) { Clip = clips[i] }];
        Add(into, new Group(shapes) { Transform = Moved(node), Opacity = opacity, Clip = clips.Count > 0 ? clips[0] : null });
    }

    private static Pen Edge(SvgLook look, Paint paint) => new(look.StrokeWidth, paint) { Cap = look.Cap, Join = look.Join, MiterLimit = look.Miter, Dashes = look.Dashes, DashStart = look.DashStart };

    private void Count(int steps)
    {
        if ((_steps += steps) > MostSteps) throw new WrongSvgException("The SVG file draws over a million lines, curves and letters.");
    }

    // Words

    /// <summary>An element inside a text: where the letters in it stand, if it says so, counted from its first one.</summary>
    private sealed record Level(int Start, List<double> X, List<double> Y, List<double> Right, List<double> Down);

    /// <summary>
    /// Words in the font of the document, whichever one the file names. How wide they are is known only there, so here every group of letters with a look or a place of
    /// its own just says where it stands or which one it follows.
    /// </summary>
    private void Write(SvgNode node, SvgLook around, Port port, List<Shape> into)
    {
        if (_outlines)
        {
            _gaps.Add($"{node} in something that is cut to a share of its own size");
            return;
        }
        var parts = new List<WordPart>();
        var levels = new List<Level>();
        var text = new StringBuilder();
        var (count, ended) = (0, true); // whether a space would be the second one in a row, or the first in the text
        var (smallest, largest) = (double.MaxValue, 0.0);
        (double? X, double? Y, double Right, double Down) unseen = default; // where letters without any size stand, and so what comes after them
        Inside(node, Apply(around, node, port), 0, 0);
        Flush();
        if (ended && parts.Count > 0 && parts[^1] is { Text: [.. var start, ' '] } last)
        {
            if (start.Length > 0) parts[^1] = last with { Text = start };
            else parts.RemoveAt(parts.Count - 1);
        }
        if (parts.All(part => part.Hidden)) return;
        if (Clips(node, port, Size, 0) is not { } clips) return;
        // Very small and very large letters are set at a usual size and then made to fit.
        var scale = largest is >= 8 and <= 500 ? 1 : largest / 16;
        if (smallest / scale < 1) scale = smallest;
        if (largest / scale > 2000) throw new WrongSvgException("The SVG file has letters over 2000 times as large as others in the same text.");
        List<Shape> shapes = [new Words(Fixed<WordPart>.Of(scale == 1 ? parts : [.. parts.Select(part => part with
        {
            X = part.X / scale, Y = part.Y / scale, Right = part.Right / scale, Down = part.Down / scale, Rise = part.Rise / scale, Length = part.Length / scale,
            Style = part.Style with { Size = part.Style.Size / scale, LetterSpacing = part.Style.LetterSpacing / scale }, Edge = part.Edge is { } edge ? edge with { Width = edge.Width / scale } : null,
        })]))];
        if (scale != 1) shapes = [new Group(shapes) { Transform = Transform.Scale(scale) }];
        for (var i = clips.Count - 1; i > 0; i--) shapes = [new Group(shapes) { Clip = clips[i] }];
        Add(into, new Group(shapes) { Transform = Moved(node), Opacity = Share(node, "opacity", 1), Clip = clips.Count > 0 ? clips[0] : null });

        Bounds Size()
        {
            _gaps.Add($"{node} that is cut to a share of its own size");
            return default;
        }

        string? Inherited(SvgNode? node, string name)
        {
            for (; node is not null; node = node.Parent) if (Look(node, name) is not "inherit") return Look(node, name);
            return null;
        }

        // The letters read so far go into the last part.
        void Flush()
        {
            if (text.Length == 0) return;
            parts[^1] = parts[^1] with { Text = text.ToString() };
            text.Clear();
        }

        // Parts before the given one belong to others, and nothing may be added to them.
        void Inside(SvgNode node, SvgLook look, double rise, int own)
        {
            if (node.Name != "text")
                foreach (var name in (ReadOnlySpan<string>)["opacity", "clip-path", "transform"])
                    if (Look(node, name) is { } said && said is not ("" or "none" or "1")) _gaps.Add($"{node}: {name}");
            foreach (SvgWordGaps gap in (ReadOnlySpan<SvgWordGaps>)[SvgWordGaps.FontVariant, SvgWordGaps.WordSpacing, SvgWordGaps.TextTransform, SvgWordGaps.TextDecoration, SvgWordGaps.WritingMode, SvgWordGaps.Direction, SvgWordGaps.DominantBaseline])
                if ((look.WordGaps & gap) != 0) _gaps.Add($"{node}: {string.Concat(gap.ToString().Select((ch, i) => char.IsAsciiLetterUpper(ch) ? (i > 0 ? "-" : "") + char.ToLowerInvariant(ch) : ch.ToString()))}");
            rise += Shift(node, look);
            if ((look.Underline || look.Strike) && look.Colours != look.Lined) _gaps.Add($"{node}: text-decoration of another colour");
            var line = Inherited(node, "alignment-baseline") is { } said1 and not ("" or "auto" or "baseline") && Lines(said1) is { } other ? other : look.Line;
            var colour = Colour(node, look);
            var style = new TextStyle
            {
                Size = look.Size, Bold = look.Weight >= 600, Italic = look.Italic, LetterSpacing = look.Spacing, Underline = look.Underline, Strike = look.Strike, Rise = 0, Script = TextScript.Normal,
                Colour = colour ?? Druk.Colour.Black,
            };
            var hidden = !look.Visible || colour is null;
            var edge = hidden || look.StrokeWidth <= 0 ? null : Around(node, look);
            var level = new Level(count, Places(node, "x", port, Way.X, look), Places(node, "y", port, Way.Y, look), Places(node, "dx", port, Way.X, look), Places(node, "dy", port, Way.Y, look));
            var places = level.X.Count + level.Y.Count + level.Right.Count + level.Down.Count > 0;
            if (places) levels.Add(level);
            var (before, first) = (parts.Count, true);
            if (node["textLength"] is { Length: > 0 }) own = before;
            foreach (var child in node.Children)
                switch (child.Name)
                {
                    case "#text":
                        foreach (var rune in child.Words!.EnumerateRunes()) One(rune);
                        first = true;
                        break;
                    case "tspan" or "a":
                        if (child["systemLanguage"] is not null) _gaps.Add($"{child}: systemLanguage");
                        if (Look(child, "display") != "none" && child["requiredExtensions"] is null or "") Inside(child, Apply(look, child, port), rise, own);
                        first = true;
                        break;
                    case "title" or "desc" or "metadata" or "script" or "animate" or "animateTransform" or "animateMotion" or "animateColor" or "set":
                        break;
                    default:
                        _gaps.Add(child.ToString());
                        break;
                }
            if (places) levels.RemoveAt(levels.Count - 1);
            if (node["textLength"] is not { Length: > 0 } wanted || Length(node, "textLength", wanted, port, Way.X, look.Size) is not { } length) return;
            if (parts.Count != before + 1 || node["lengthAdjust"] is "spacingAndGlyphs") _gaps.Add($"{node}: textLength");
            else if (NotLess(node, "textLength", length)) parts[^1] = parts[^1] with { Length = length };

            void One(Rune rune)
            {
                Count(1 + levels.Count);
                if (rune.Value is ' ' or '\n' or '\r' or '\t')
                {
                    if (ended && !look.Spaces) return;
                    rune = new(' ');
                }
                ended = rune.Value == ' ' && !look.Spaces;
                double? x = null, y = null;
                double right = 0, down = 0;
                foreach (var one in levels) // what is said further inside counts
                {
                    var at = count - one.Start;
                    if (at < one.X.Count) x = one.X[at];
                    if (at < one.Y.Count) y = one.Y[at];
                    if (at < one.Right.Count) right = one.Right[at];
                    if (at < one.Down.Count) down = one.Down[at];
                }
                count++;
                if (x is not null) unseen = unseen with { X = null, Right = 0 };
                if (y is not null) unseen = unseen with { Y = null, Down = 0 };
                (x, y, right, down) = (x ?? unseen.X, y ?? unseen.Y, right + unseen.Right, down + unseen.Down);
                unseen = look.Size < 1e-6 ? (x, y, right, down) : default;
                if (look.Size < 1e-6) return;
                if (first || x is not null || y is not null || right != 0 || down != 0)
                {
                    first = false;
                    var part = new WordPart("", style) { X = x, Y = y, Right = right, Down = down, Rise = rise, Anchor = look.Anchor, Line = line, Hidden = hidden, Edge = edge, EdgeUnder = edge is not null && look.StrokeUnder };
                    // When the look is the same again, the letters go on in the same part.
                    if (parts.Count <= own || x is not null || y is not null || right != 0 || down != 0 || part != parts[^1] with { Text = "", X = null, Y = null, Right = 0, Down = 0 })
                    {
                        if (++_shapes > MostShapes) throw new WrongSvgException("The SVG file draws over 200,000 things.");
                        Flush();
                        parts.Add(part);
                        (smallest, largest) = (Math.Min(smallest, look.Size), Math.Max(largest, look.Size));
                    }
                }
                text.Append(rune.ToString());
            }
        }

        Colour? Colour(SvgNode node, SvgLook look)
        {
            if (look.Fill.Kind != SvgPaintKind.Link)
            {
                if (Painted(look.Fill, look.FillOpacity, look, port, node, Size) is Paint.Solid { Colour: { Opacity: > 0 } colour }) return colour;
                if (look.Visible && look.StrokeWidth > 0 && look.StrokeOpacity > 0 && look.Stroke.Kind != SvgPaintKind.None) _gaps.Add($"{node}: stroke without a fill");
                return null;
            }
            _gaps.Add($"{node}: fill {SvgStyles.Short(look.Fill.Link!)}");
            return null;
        }

        Pen? Around(SvgNode node, SvgLook look)
        {
            if (look.Stroke.Kind is SvgPaintKind.None || look.StrokeOpacity <= 0) return null;
            if (look.Stroke.Kind != SvgPaintKind.Link && look.Dashes.Count == 0) return Painted(look.Stroke, look.StrokeOpacity, look, port, node, Size) is { } paint ? Edge(look, paint) : null;
            _gaps.Add($"{node}: stroke {(look.Dashes.Count > 0 ? "with dashes" : SvgStyles.Short(look.Stroke.Link!))}");
            return null;
        }

        double Shift(SvgNode node, SvgLook look)
        {
            if (node.Name == "text" || Look(node, "baseline-shift") is not { } said || said is "" or "baseline" or "inherit") return 0;
            var whole = look.Size;
            return said switch
            {
                "super" => whole * 0.35,
                "sub" => -whole * 0.15,
                _ when said.EndsWith('%') && Scan(said) is var scan && scan.Number(out var share) => whole * share / 100,
                _ => Length(node, "baseline-shift", said, port, Way.Y, whole) ?? 0,
            };
        }
    }

    /// <summary>The places for one letter after another.</summary>
    private List<double> Places(SvgNode node, string name, Port port, Way way, SvgLook look)
    {
        var places = new List<double>();
        if (node[name] is not { } said) return places;
        for (int from = 0, to; from < said.Length; from = to + 1)
        {
            to = said.AsSpan(from).IndexOfAny(" ,\t\n\r") is var found and >= 0 ? from + found : said.Length;
            Count(1);
            if (to == from) continue;
            if (Length(node, name, said[from..to], port, way, look.Size) is not { } place) break;
            places.Add(place);
        }
        return places;
    }

    private static WordLine? Lines(string said) => said switch
    {
        "auto" or "alphabetic" or "" or "use-script" => WordLine.Foot,
        "middle" => WordLine.Middle,
        "central" => WordLine.Centre,
        "mathematical" => WordLine.Mathematical,
        "hanging" => WordLine.Hanging,
        "text-before-edge" or "before-edge" or "text-top" or "top" => WordLine.Top,
        "text-after-edge" or "after-edge" or "text-bottom" or "bottom" or "ideographic" => WordLine.Bottom,
        _ => null,
    };

    /// <summary>The outline of an element, or null when there is none or it says it wrongly.</summary>
    private Figure? Read(SvgNode node, Port port)
    {
        double X(string name) => Length(node, name, port, Way.X);
        double Y(string name) => Length(node, name, port, Way.Y);
        double? Radius(string name, Way way) => Look(node, name) is { } said and not "auto" ? Length(node, name, said, port, way) : null;
        switch (node.Name)
        {
            case "path":
                if (node.Figure is null)
                {
                    var text = node["d"] ?? "";
                    if (!PathText.TryRead(text is "none" ? "" : text, MostSteps, out var steps))
                    {
                        _gaps.Wrong($"{node} has an outline that cannot be read");
                        steps = [];
                    }
                    node.Figure = new Shape.Path(steps); // shared by all that use it
                }
                return node.Figure is Shape.Path { Steps.Count: 0 } ? null : node.Figure;
            case "rect":
                double x = X("x"), y = Y("y"), width = X("width"), height = Y("height");
                double? across = Radius("rx", Way.X), down = Radius("ry", Way.Y);
                if (across is < 0) across = null;
                if (down is < 0) down = null;
                double radiusX = Math.Min(across ?? down ?? 0, Math.Max(0, width) / 2), radiusY = Math.Min(down ?? across ?? 0, Math.Max(0, height) / 2);
                if (!NotLess(node, "width", width) || !NotLess(node, "height", height)) return null;
                return radiusX == radiusY || radiusX == 0 || radiusY == 0 ? new Rectangle(x, y, width, height) { CornerRadius = Math.Min(radiusX, radiusY) } : new Shape.Path(Outline.Box(x, y, width, height, radiusX, radiusY));
            case "circle":
                var radius = Length(node, "r", port, Way.Both);
                return NotLess(node, "r", radius) ? new Ellipse(X("cx"), Y("cy"), radius) : null;
            case "ellipse":
                double? wide = Radius("rx", Way.X), high = Radius("ry", Way.Y);
                return NotLess(node, "rx", wide ?? high ?? 0) && NotLess(node, "ry", high ?? wide ?? 0) ? new Ellipse(X("cx"), Y("cy"), wide ?? high ?? 0, high ?? wide ?? 0) : null;
            case "line":
                return new Shape.Line(Attribute("x1", Way.X), Attribute("y1", Way.Y), Attribute("x2", Way.X), Attribute("y2", Way.Y));
            default:
                node.Figure ??= new Polyline(Points()) { Closed = node.Name == "polygon" };
                return node.Figure is Polyline { Points.Count: 0 } ? null : node.Figure;
        }

        List<Point> Points()
        {
            var points = new List<Point>();
            var scan = new Scanner(node["points"] ?? "");
            while (scan.Number(out var left))
            {
                scan.Comma();
                if (!scan.Number(out var top))
                {
                    _gaps.Wrong($"{node} has a place with one number");
                    return points;
                }
                points.Add((left, top));
                scan.Comma();
            }
            if (!scan.Ended) _gaps.Wrong($"{node} has places that cannot be read");
            return points;
        }

        double Attribute(string name, Way way) => node[name] is { } said ? Length(node, name, said, port, way) ?? 0 : 0;
    }

    private bool NotLess(SvgNode node, string name, double value)
    {
        if (value < 0) _gaps.Wrong($"{node} has a {name} of less than nothing");
        return value > 0;
    }

    // Looks

    private string? Look(SvgNode node, string name) => _styles.Of(node).GetValueOrDefault(name);

    private long _letters;

    /// <summary>A value that is about to be read. One element may be drawn two hundred thousand times, and each time what it says is read again.</summary>
    private string Counted(string said)
    {
        if ((_letters += said.Length) > MostLetters) throw new WrongSvgException("The SVG file takes too much work: long values are used too many times.");
        return said;
    }

    private Scanner Scan(string said) => new(Counted(said));

    /// <summary>What an element hands down, given what it got.</summary>
    private SvgLook Apply(SvgLook look, SvgNode node, Port port)
    {
        if (node["xml:space"] is { } spaces) look = look with { Spaces = spaces == "preserve" };
        if (_styles.Of(node).GetValueOrDefault("font-size") is { } letters and not "inherit") Size("font-size", letters); // others are counted in it
        if (node.Parent is null) _rem = look.Size; // but its own size is counted in the usual one
        var lined = look.Underline || look.Strike;
        foreach (var (name, value) in _styles.Of(node))
        {
            if (value is "inherit") continue;
            Counted(value);
            if (SvgLook.IsGap(name, value) && !(name == "d" && node["d"] == value))
            {
                _gaps.Add($"{node}: {name}");
                continue;
            }
            switch (name)
            {
                case "color":
                    if (SvgColour.TryRead(value, out var colour)) look = look with { Color = colour };
                    else if (!value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) Wrong(name, value);
                    break;
                case "fill":
                    look = look with { Fill = Said(name, value) ?? look.Fill };
                    break;
                case "stroke":
                    look = look with { Stroke = Said(name, value) ?? look.Stroke };
                    break;
                case "fill-opacity":
                    look = look with { FillOpacity = Share(node, name, look.FillOpacity) };
                    break;
                case "stroke-opacity":
                    look = look with { StrokeOpacity = Share(node, name, look.StrokeOpacity) };
                    break;
                case "fill-rule" when value is "nonzero" or "evenodd":
                    look = look with { FillEvenOdd = value == "evenodd" };
                    break;
                case "clip-rule" when value is "nonzero" or "evenodd":
                    look = look with { ClipEvenOdd = value == "evenodd" };
                    break;
                case "stroke-width":
                    var width = Length(node, name, value, port, Way.Both) ?? look.StrokeWidth;
                    if (width < 0) Wrong(name, value);
                    else look = look with { StrokeWidth = width };
                    break;
                case "stroke-linecap" when value is "butt" or "round" or "square":
                    look = look with { Cap = value switch { "round" => LineCap.Round, "square" => LineCap.Square, _ => LineCap.Flat } };
                    break;
                case "stroke-linejoin" when value is "miter" or "round" or "bevel":
                    look = look with { Join = value switch { "round" => LineJoin.Round, "bevel" => LineJoin.Bevel, _ => LineJoin.Miter } };
                    break;
                case "stroke-linejoin" when value is "miter-clip" or "arcs":
                    _gaps.Add($"{node}: {name} {value}");
                    break;
                case "stroke-miterlimit":
                    var scan = Scan(value);
                    if (scan.Number(out var limit) && scan.Ended && limit >= 1) look = look with { Miter = limit };
                    else Wrong(name, value);
                    break;
                case "stroke-dasharray":
                    look = look with { Dashes = Dashes(value) ?? [] };
                    break;
                case "stroke-dashoffset":
                    look = look with { DashStart = Length(node, name, value, port, Way.Both) ?? 0 };
                    break;
                case "paint-order": // what is not named comes last, in the usual order
                    var order = Scanner.Words(value.ToLowerInvariant(), 5);
                    if (order is [] or ["normal"]) look = look with { StrokeUnder = false };
                    else if (order.All(one => one is "fill" or "stroke" or "markers") && order.Distinct().Count() == order.Count) look = look with { StrokeUnder = order.First(one => one != "markers" || order.Count == 1) == "stroke" };
                    else Wrong(name, value);
                    break;
                case "visibility" when value is "visible" or "hidden" or "collapse":
                    look = look with { Visible = value == "visible" };
                    break;
                case "font-weight":
                    if (value is "normal" or "") look = look with { Weight = 400 };
                    else if (value is "bold") look = look with { Weight = 700 };
                    else if (value is "bolder") look = look with { Weight = look.Weight < 350 ? 400 : look.Weight < 550 ? 700 : Math.Max(look.Weight, 900) };
                    else if (value is "lighter") look = look with { Weight = look.Weight < 100 ? look.Weight : look.Weight < 550 ? 100 : look.Weight < 750 ? 400 : 700 };
                    else if (Scan(value) is var weight && weight.Number(out var heavy) && weight.Ended && heavy is >= 1 and <= 1000) look = look with { Weight = (int)heavy };
                    else Wrong(name, value);
                    break;
                case "font-style":
                    if (value.StartsWith("italic", StringComparison.Ordinal) || value.StartsWith("oblique", StringComparison.Ordinal)) look = look with { Italic = true };
                    else if (value is "normal" or "") look = look with { Italic = false };
                    else Wrong(name, value);
                    break;
                case "letter-spacing":
                    look = look with { Spacing = value is "normal" or "" ? 0 : Length(node, name, value, port, Way.X, look.Size) ?? look.Spacing };
                    break;
                case "text-anchor":
                    if (value is "start" or "middle" or "end" or "") look = look with { Anchor = value switch { "middle" => Align.Centre, "end" => Align.Right, _ => Align.Left } };
                    else Wrong(name, value);
                    break;
                case "text-decoration" or "text-decoration-line":
                    look = look with { Underline = look.Underline || value.Contains("underline", StringComparison.Ordinal), Strike = look.Strike || value.Contains("line-through", StringComparison.Ordinal) };
                    Gap(SvgWordGaps.TextDecoration, value.Contains("overline", StringComparison.Ordinal));
                    break;
                case "dominant-baseline":
                    look = look with { Line = Lines(value) ?? look.Line };
                    Gap(SvgWordGaps.DominantBaseline, Lines(value) is null && value is not ("no-change" or "reset-size"));
                    break;
                case "white-space":
                    look = look with { Spaces = value is "pre" or "pre-wrap" or "break-spaces" };
                    break;
                case "font-variant":
                    Gap(SvgWordGaps.FontVariant, value is not ("normal" or "none" or ""));
                    break;
                case "text-transform":
                    Gap(SvgWordGaps.TextTransform, value is not ("none" or ""));
                    break;
                case "direction":
                    Gap(SvgWordGaps.Direction, value is not ("ltr" or ""));
                    break;
                case "writing-mode":
                    Gap(SvgWordGaps.WritingMode, value is not ("horizontal-tb" or "lr-tb" or "lr" or "rl-tb" or "rl" or ""));
                    break;
                case "word-spacing":
                    Gap(SvgWordGaps.WordSpacing, value is not ("normal" or "") && !(Scan(value) is var apart && apart.Number(out var room) && room == 0));
                    break;
                case "fill-rule" or "clip-rule" or "stroke-linecap" or "stroke-linejoin" or "visibility":
                    Wrong(name, value);
                    break;
            }
        }
        return !lined && (look.Underline || look.Strike) ? look with { Lined = look.Colours } : look;

        void Size(string name, string value)
        {
            double? size = value switch
            {
                "xx-small" => 9, "x-small" => 10, "small" => 13, "medium" => 16, "large" => 18, "x-large" => 24, "xx-large" => 32,
                "smaller" => look.Size / 1.2, "larger" => look.Size * 1.2, "" => look.Size,
                _ when value.EndsWith('%') && Scan(value) is var part && part.Number(out var share) => look.Size * share / 100,
                _ => Length(node, name, value, port, Way.Both, look.Size),
            };
            if (size is < 0) Wrong(name, value);
            else look = look with { Size = size ?? look.Size };
        }

        void Gap(SvgWordGaps gap, bool there) => look = look with { WordGaps = there ? look.WordGaps | gap : look.WordGaps & ~gap };

        void Wrong(string name, string value) => _gaps.Wrong($"{node} has the {name} '{SvgStyles.Short(value)}'");

        SvgPaint? Said(string name, string value)
        {
            if (ReadPaint(value) is { } paint) return paint;
            Wrong(name, value);
            return null;
        }

        IReadOnlyList<double>? Dashes(string value)
        {
            if (value is "none" or "") return null;
            var dashes = new List<double>();
            double sum = 0;
            foreach (var part in Scanner.Words(value, 1001, " ,\t\n\r"))
            {
                if (Length(node, "stroke-dasharray", part, port, Way.Both) is not { } dash) return null;
                if (dash < 0 || dashes.Count == 1000)
                {
                    Wrong("stroke-dasharray", value);
                    return null;
                }
                _letters += 50; // each of them is read as a length and kept, which takes as long
                dashes.Add(dash);
                sum += dash;
            }
            return sum > 0 ? dashes : null;
        }
    }

    /// <summary>What an element would get from the ones around it where it stands, for those that are drawn elsewhere.</summary>
    private SvgLook Handed(SvgNode node, Port port)
    {
        if (_handed.TryGetValue((node, port), out var known)) return known;
        var above = new Stack<SvgNode>();
        for (var one = node; one is not null; one = one.Parent) above.Push(one);
        if ((_worked += above.Sum(one => 1L + _styles.Of(one).Count)) > 20L * MostSteps) throw new WrongSvgException("The SVG file has too many gradients and clips that ask what stands around them.");
        var look = new SvgLook();
        foreach (var one in above) look = Apply(look, one, port);
        return _handed[(node, port)] = look;
    }

    private readonly Dictionary<(SvgNode, Port), SvgLook> _handed = [];
    private long _worked;

    private static SvgPaint? ReadPaint(string value)
    {
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase)) return new(SvgPaintKind.None);
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) return new(SvgPaintKind.Current);
        if (SvgColour.TryRead(value, out var colour)) return new(SvgPaintKind.Colour, colour);
        return Link(value, out var rest) is { } link && (rest.Length == 0 || !rest.StartsWith("url", StringComparison.OrdinalIgnoreCase) && ReadPaint(rest) is not null) ? new(SvgPaintKind.Link, default, link, rest) : null;
    }

    /// <summary>The id in <c>url(#id)</c>.</summary>
    private static string? Link(string value, out string rest)
    {
        rest = "";
        if (!value.StartsWith("url(", StringComparison.OrdinalIgnoreCase) || value.IndexOf(')') is var end && end < 0) return null;
        rest = value[(end + 1)..].Trim();
        var link = value[4..end].Trim().Trim('"', '\'').Trim();
        return link is ['#', _, ..] ? link[1..] : null;
    }

    private SvgNode? Target(string? link) => link is not null && Counted(link).Trim() is ['#', _, ..] id ? _ids.GetValueOrDefault(id[1..]) : null;

    private Paint? Painted(SvgPaint said, double opacity, SvgLook look, Port port, SvgNode node, Func<Bounds> around)
    {
        switch (said.Kind)
        {
            case SvgPaintKind.Colour:
                return Faded(said.Colour, opacity);
            case SvgPaintKind.Current:
                return Faded(look.Color, opacity);
            case SvgPaintKind.Link:
                var target = _ids.GetValueOrDefault(said.Link!);
                if (target?.Name is "linearGradient" or "radialGradient")
                {
                    // On a line that runs straight across or down there is no box to count the gradient in.
                    if (Gradient(target, port, around, out var boxless) is { } gradient) return Faded(gradient, opacity);
                    return boxless && said.Otherwise!.Length > 0 ? Painted(ReadPaint(Counted(said.Otherwise))!.Value, opacity, look, port, node, around) : null;
                }
                if (target?.Name is "pattern") _gaps.Add($"{node} with a {target}");
                else if (said.Otherwise!.Length == 0) _gaps.Wrong($"{node} is painted with #{SvgStyles.Short(said.Link!)}, which is not there");
                return said.Otherwise!.Length == 0 ? null : Painted(ReadPaint(Counted(said.Otherwise))!.Value, opacity, look, port, node, around);
            default:
                return null;
        }
    }

    private static Paint? Faded(Paint? paint, double opacity)
    {
        Colour Less(Colour colour) => colour with { Opacity = colour.Opacity * opacity };
        if (opacity >= 1 && paint is not Paint.Solid) return paint;
        return paint switch
        {
            Paint.Solid { Colour: var colour } => colour.Opacity * opacity <= 0 ? null : Less(colour),
            Paint.Linear line => new Paint.Linear(line.X1, line.Y1, line.X2, line.Y2, [.. line.Stops.Select(stop => stop with { Colour = Less(stop.Colour) })]) { Transform = line.Transform },
            Paint.Radial circle => new Paint.Radial(circle.X, circle.Y, circle.Radius, [.. circle.Stops.Select(stop => stop with { Colour = Less(stop.Colour) })]) { Transform = circle.Transform, Focus = circle.Focus },
            _ => null,
        };
    }

    private Paint? Gradient(SvgNode node, Port port, Func<Bounds> around, out bool boxless)
    {
        boxless = false;
        var chain = new List<SvgNode> { node }; // what one leaves out, the next one says
        while (chain[^1]["href"] is { } href)
        {
            if (Target(href) is not { Name: "linearGradient" or "radialGradient" } next || chain.Contains(next) || chain.Count == 20)
            {
                _gaps.Wrong($"{chain[^1]} leads to {SvgStyles.Short(href)}, which is no gradient for it");
                break;
            }
            chain.Add(next);
        }
        string? Said(string name) => chain.Select(one => one[name]).FirstOrDefault(value => value is not (null or "none")); // browsers agree that a gradient whose transform is none takes that of the other
        _ = Handed(node, port); // says so if colours are to be mixed in another way
        var stops = Stops(chain.FirstOrDefault(one => one.Children.Any(child => child.Name == "stop")), port);
        if (stops.Count == 0) return null;
        if (stops.Count == 1) return stops[0].Colour;
        if (Said("spreadMethod") is { } spread and not "pad") _gaps.Add($"{node}: spreadMethod {SvgStyles.Short(spread)}");
        var own = Said("gradientUnits") != "userSpaceOnUse"; // counted in the box of the shape, from 0 to 1
        var unit = own ? new Port(1, 1) : port;
        double Place(string name, Way way, string otherwise) => Length(node, name, Said(name) ?? otherwise, unit, way) ?? 0;
        var transform = Said("gradientTransform") is { } said ? ReadTransform(node, "gradientTransform", said) : Transform.None;
        if (own)
        {
            var box = around();
            if (boxless = box.Width <= 0 || box.Height <= 0) return null;
            transform = transform.Then(new(box.Width, 0, 0, box.Height, box.Left, box.Top));
        }
        if (transform.IsFlat) return null;
        if (node.Name == "linearGradient")
        {
            double x1 = Place("x1", Way.X, "0"), y1 = Place("y1", Way.Y, "0"), x2 = Place("x2", Way.X, "100%"), y2 = Place("y2", Way.Y, "0");
            return x1 == x2 && y1 == y2 ? stops[^1].Colour : new Paint.Linear(x1, y1, x2, y2, stops) { Transform = transform };
        }
        double x = Place("cx", Way.X, "50%"), y = Place("cy", Way.Y, "50%"), radius = Place("r", Way.Both, "50%");
        if (Said("fr") is not null && Place("fr", Way.Both, "0") > 0) _gaps.Add($"{node}: fr");
        if (radius < 0) _gaps.Wrong(FormattableString.Invariant($"{node} has the r {radius}"));
        if (radius <= 0) return stops[^1].Colour;
        double focusX = Said("fx") is null ? x : Place("fx", Way.X, "0"), focusY = Said("fy") is null ? y : Place("fy", Way.Y, "0");
        return new Paint.Radial(x, y, radius, stops) { Transform = transform, Focus = focusX == x && focusY == y ? null : new(focusX, focusY) };
    }

    private List<Paint.Stop> Stops(SvgNode? node, Port port)
    {
        var stops = new List<Paint.Stop>();
        double least = 0;
        SvgLook? handed = null;
        foreach (var child in node?.Children ?? [])
        {
            if (child.Name != "stop") continue;
            Count(1);
            double offset = 0;
            if (child["offset"] is { } said)
            {
                var scan = Scan(said);
                if (!scan.Number(out offset)) _gaps.Wrong($"a stop of {node} has the offset '{SvgStyles.Short(said)}'");
                if (scan.Rest.Trim() is "%") offset /= 100;
                else if (scan.Rest.Trim().Length > 0)
                {
                    _gaps.Wrong($"a stop of {node} has the offset '{SvgStyles.Short(said)}'");
                    offset = 0;
                }
            }
            least = Math.Max(least, Math.Clamp(offset, 0, 1));
            var colour = Colour.Black;
            if (Look(child, "stop-color") is { } text && (text != "inherit" || (text = Look(node!, "stop-color")) is not (null or "inherit")))
            {
                if (text.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) colour = Apply(handed ??= Handed(node!, port), child, port).Color;
                else if (!SvgColour.TryRead(Counted(text), out colour))
                {
                    _gaps.Wrong($"a stop of {node} has the colour '{SvgStyles.Short(text)}'");
                    colour = Colour.Black;
                }
            }
            stops.Add(new(least, colour with { Opacity = colour.Opacity * Share(child, "stop-opacity", 1) }));
        }
        return stops;
    }

    // Clipping

    /// <summary>What the element is cut to: all of these figures, one after another. Null when nothing is left of it.</summary>
    private List<Figure>? Clips(SvgNode node, Port port, Func<Bounds> size, int depth)
    {
        if (Look(node, "clip-path") is not { } said || said is "none" or "") return [];
        if (Link(Counted(said), out var rest) is not { } id || rest.Length > 0)
        {
            _gaps.Add($"{node}: clip-path {SvgStyles.Short(said)}");
            return [];
        }
        if (_ids.GetValueOrDefault(id) is not { Name: "clipPath" } clip || depth > 10)
        {
            _gaps.Wrong($"{node} is cut to #{SvgStyles.Short(id)}, which is not there");
            return [];
        }
        var transform = Moved(clip);
        if (clip["clipPathUnits"] == "objectBoundingBox")
        {
            var box = size();

            if (box.Width <= 0 || box.Height <= 0) return null;
            transform = new Transform(box.Width, 0, 0, box.Height, box.Left, box.Top).Then(transform);
        }
        var look = Handed(clip, port);
        var parts = new List<(IReadOnlyList<Step> Steps, bool EvenOdd)>();
        foreach (var child in clip.Children) Cut(child, look, port, transform, parts, false);
        if (Clips(clip, port, size, depth + 1) is not { } more || Join(parts) is not { } whole) return null;
        return [whole, .. more];
    }

    /// <summary>Adds the outline of one element to those a clip is made of.</summary>
    private void Cut(SvgNode node, SvgLook around, Port port, Transform outer, List<(IReadOnlyList<Step>, bool)> parts, bool used)
    {
        if (++_shapes > MostShapes) throw new WrongSvgException("The SVG file draws over 200,000 things.");
        if (node.Name is "title" or "desc" or "metadata" or "animate" or "animateTransform" or "set" or "script" || Look(node, "display") == "none") return;
        var look = Apply(around, node, port);
        if (Look(node, "clip-path") is { } said and not ("none" or "")) _gaps.Add($"{node} inside a clipPath with a clip-path of its own");
        var transform = Moved(node).Then(outer);
        if (node.Name == "use" && !used)
        {
            if (Target(node["href"]) is { } target) Cut(target, look, port, Transform.Move(Length(node, "x", port, Way.X), Length(node, "y", port, Way.Y)).Then(transform), parts, true);
            else _gaps.Wrong($"{node} leads nowhere");
            return;
        }
        if (node.Name is not ("path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon"))
        {
            _gaps.Add($"{node} inside a clipPath");
            return;
        }
        if (!look.Visible || Read(node, port) is not { } figure) return;
        var steps = Outline.Of(figure);
        Count(steps.Count);
        if (steps.Count > 0) parts.Add(([.. steps.Select(step => transform.Of(step))], look.ClipEvenOdd));
    }

    /// <summary>One figure that covers what any of the parts does, or null when there are none.</summary>
    private static Figure? Join(List<(IReadOnlyList<Step> Steps, bool EvenOdd)> parts)
    {
        if (parts.Count == 0) return null;
        if (parts.Count == 1) return new Shape.Path(parts[0].Steps) { EvenOdd = parts[0].EvenOdd };
        // Parts that do not touch can stand in one outline. Where they do, one could cut a hole in another.
        var boxes = parts.Select(part => Outline.Around(part.Steps, Transform.None)).ToArray();
        var apart = boxes.Length <= 1000;
        for (var i = 0; apart && i < boxes.Length; i++)
            for (var j = 0; apart && j < i; j++) apart = !boxes[i].Meets(boxes[j]);
        if (apart && parts.All(part => part.EvenOdd == parts[0].EvenOdd)) return new Shape.Path([.. parts.SelectMany(part => part.Steps)]) { EvenOdd = parts[0].EvenOdd };
        return new Several([.. parts.Select(part => new Shape.Path(part.Steps) { EvenOdd = part.EvenOdd })]);
    }

    private Bounds Around(IReadOnlyList<Shape> shapes, Transform transform)
    {
        var bounds = Bounds.Nothing;
        foreach (var shape in shapes)
            if (shape is Group group)
            {
                if (Around(group.Shapes, group.Transform.Then(transform)) is { IsNothing: false } inside) bounds = bounds.With(inside);
            }
            else if (shape is Figure figure && Outline.Of(figure) is var steps)
            {
                if ((_boxed += steps.Count) > 20L * MostSteps) throw new WrongSvgException("The SVG file cuts too many things to their own size.");
                bounds = bounds.With(Outline.Around(steps, transform));
            }
        return bounds;
    }

    private long _boxed;

    // Numbers

    private double Length(SvgNode node, string name, Port port, Way way) => Look(node, name) is { } said ? Length(node, name, said, port, way) ?? 0 : 0;

    /// <summary>A length in the units of the drawing, or null when it is none.</summary>
    /// <param name="node">The element.</param>
    /// <param name="name">What it says.</param>
    /// <param name="said">The length.</param>
    /// <param name="port">What percentages are counted from.</param>
    /// <param name="way">Across or down.</param>
    /// <param name="size">How large the letters are, if a length may be counted in them.</param>
    private double? Length(SvgNode node, string name, string said, Port port, Way way, double? size = null)
    {
        var scan = Scan(said);
        if (scan.Number(out var number))
        {
            double? unit = scan.Rest.Trim().ToString().ToLowerInvariant() switch
            {
                "" or "px" => 1,
                "%" => (way switch { Way.X => port.Width, Way.Y => port.Height, _ => port.Across }) / 100,
                "pt" => 96 / 72.0,
                "pc" => 16,
                "mm" => 96 / 25.4,
                "cm" => 960 / 25.4,
                "in" => 96,
                "q" => 96 / 101.6,
                "em" => size,
                "ex" => size / 2,
                "rem" when size is not null => node.Parent is null && name == "font-size" ? 16 : _rem,
                _ => null,
            };
            if (unit is { } one) return number * one;
        }
        _gaps.Wrong($"{node} has the {name} '{SvgStyles.Short(said)}'");
        return null;
    }

    /// <summary>A number from 0 to 1, or a percentage.</summary>
    private double Share(SvgNode node, string name, double otherwise)
    {
        if (Look(node, name) is not { } said || said is "") return otherwise;
        if (said is "inherit") return name is "opacity" or "stop-opacity" && node.Parent is { } above ? Share(above, name, otherwise) : otherwise;
        var scan = Scan(said);
        if (scan.Number(out var number))
        {
            if (scan.Rest.Trim() is "%") return Math.Clamp(number / 100, 0, 1);
            if (scan.Ended) return Math.Clamp(number, 0, 1);
        }
        _gaps.Wrong($"{node} has the {name} '{SvgStyles.Short(said)}'");
        return otherwise;
    }

    private Transform Moved(SvgNode node)
    {
        var said = Look(node, "transform") ?? node["transform"]; // a style sheet has the last word
        return said is null or "" or "none" ? Transform.None : ReadTransform(node, "transform", said);
    }

    private Transform ReadTransform(SvgNode node, string name, string said)
    {
        var result = Transform.None;
        var scan = Scan(said);
        Span<double> numbers = stackalloc double[6];
        if (said is "none") return result;
        for (scan.Space(); !scan.Ended; scan.Comma())
        {
            var kind = scan.Name().ToString();
            scan.Space();
            if (scan.Next != '(') return Wrong();
            scan.Skip();
            var count = 0;
            for (; count < 6 && scan.Number(out numbers[count]); count++)
            {
                if (scan.Rest.StartsWith("px")) scan.Skip(2);
                else if (scan.Rest.StartsWith("deg")) scan.Skip(3);
                scan.Comma();
            }
            if (scan.Next != ')') return Wrong();
            scan.Skip();
            double a = numbers[0], b = count > 1 ? numbers[1] : 0;
            Transform? one = (kind, count) switch
            {
                ("matrix", 6) => new(a, b, numbers[2], numbers[3], numbers[4], numbers[5]),
                ("translate", 1 or 2) => Transform.Move(a, b),
                ("scale", 1) => Transform.Scale(a),
                ("scale", 2) => Transform.Scale(a, b),
                ("rotate", 1) => Transform.Turn(-a),
                ("rotate", 3) => Transform.Turn(-a, b, numbers[2]),
                ("skewX", 1) => new(1, 0, Slope(a), 1, 0, 0),
                ("skewY", 1) => new(1, Slope(a), 0, 1, 0, 0),
                _ => null,
            };
            if (one is not { } next) return Wrong();
            result = next.Then(result);
        }
        return result;

        Transform Wrong()
        {
            _gaps.Wrong($"{node} has the {name} '{SvgStyles.Short(said)}'");
            return Transform.None;
        }

        static double Slope(double degrees) => Rounding.To(Math.Tan(degrees * Math.PI / 180), 9); // the last digits may differ from one processor to another
    }

    private Bounds? ViewBox(SvgNode node)
    {
        if (node["viewBox"] is not { } said || said.Trim() is "" or "none") return null;
        var scan = Scan(said);
        Span<double> numbers = stackalloc double[4];
        var count = 0;
        for (; count < 4 && scan.Number(out numbers[count]); count++) scan.Comma();
        if (count == 4 && scan.Ended && numbers[2] >= 0 && numbers[3] >= 0) return new(numbers[0], numbers[1], numbers[0] + numbers[2], numbers[1] + numbers[3]);
        _gaps.Wrong($"{node} has the viewBox '{SvgStyles.Short(said)}'");
        return null;
    }

    /// <summary>Where a viewBox lies in a place of this size.</summary>
    private Transform Fit(Bounds box, double width, double height, string? how)
    {
        if (box.Width <= 0 || box.Height <= 0) return Transform.None;
        double x = width / box.Width, y = height / box.Height;
        var words = Scanner.Words(Counted(how ?? ""), 3);
        if (words is ["defer", ..]) words.RemoveAt(0);
        var place = words.Count > 0 ? words[0] : "xMidYMid";
        if (place == "none") return new(x, 0, 0, y, -box.Left * x, -box.Top * y);
        if (place is not ['x', 'M', _, _, 'Y', 'M', _, _] || Part(place.AsSpan(2, 2)) is not { } across || Part(place.AsSpan(6, 2)) is not { } down || words.Count > 1 && words[1] is not ("meet" or "slice"))
        {
            _gaps.Wrong($"a preserveAspectRatio of '{SvgStyles.Short(how!)}'");
            (across, down) = (0.5, 0.5);
        }
        var scale = words.Count > 1 && words[1] == "slice" ? Math.Max(x, y) : Math.Min(x, y);
        return new(scale, 0, 0, scale, (width - box.Width * scale) * across - box.Left * scale, (height - box.Height * scale) * down - box.Top * scale);

        static double? Part(ReadOnlySpan<char> name) => name switch { "in" => 0, "id" => 0.5, "ax" => 1, _ => null };
    }
}
