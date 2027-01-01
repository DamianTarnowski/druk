using System.Buffers.Text;
using Druk.Layout;
using Druk.Vector;
using static Druk.Shape;

namespace Druk.Pixels;

using Area = Druk.Vector.Area;

/// <summary>
/// Paints one page. The page is there already as operators of a PDF, and of those Druk writes only a few, always in the same way; so this reads them and paints what they
/// say. Nothing in it knows of paragraphs or tables, and whatever a PDF shows is here as well.
/// </summary>
/// <param name="press">What all pages share.</param>
/// <param name="effort">What the work is taken from.</param>
/// <param name="most">How many pixels there may be at one time in what is painted apart from the page.</param>
internal sealed class PagePainter(ImagePress press, Effort effort, long most)
{
    /// <summary>What the pen is set to.</summary>
    private struct State
    {
        public Transform Here; // to pixels
        public Area Area; // the pixels that may change
        public Mask? Mask; // and how much of each
        public Colour Fill, Stroke;
        public Paint? FillPaint, StrokePaint;
        public bool IsMasked; // whether the opacity of a gradient counts
        public bool IsCovered; // whether only what another drawing lets through is seen
        public double Opacity, Width, Miter, DashStart, Size;
        public int Cap, Join;
        public double[] Dashes;
        public FontUse? Font;
        public bool IsHidden;
        public string? Blend;
        public long Masks; // the pixels of all masks up to here, which are kept until the state before comes back

        public static State Fresh(Transform here, Area area, Mask? mask) => new() { Here = here, Area = area, Mask = mask, Fill = Colour.Black, Stroke = Colour.Black, Opacity = 1, Width = 1, Miter = 10, Dashes = [] };
    }

    private readonly Edges _edges = new(effort);
    private readonly List<Step> _path = [];
    private readonly Dictionary<Paint, uint[]> _gradients = new(ReferenceEqualityComparer.Instance), _masked = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<uint[]> _spare = [];
    private long _apart; // pixels in use now for what is painted apart
    private long _masks; // and in masks, which take a byte each
    private uint[] _colours = [];

    /// <param name="operations">What the page says.</param>
    /// <param name="to">Where to paint.</param>
    /// <param name="here">From points, counted from the bottom, to pixels.</param>
    public void Paint(ReadOnlySpan<byte> operations, Surface to, Transform here) => Run(operations, null, State.Fresh(here, to.Area, null), to, 0);

    /// <summary>Does what a stream of operators says.</summary>
    /// <param name="code">The operators.</param>
    /// <param name="form">The drawing they belong to, or nothing on the page itself.</param>
    /// <param name="state">What the pen is set to at the start.</param>
    /// <param name="to">Where to paint.</param>
    /// <param name="depth">How many drawings this one stands in. <see cref="Sketcher"/> lets there be only so many.</param>
    private void Run(ReadOnlySpan<byte> code, Form? form, State state, Surface to, int depth)
    {
        var saved = new Stack<State>();
        var masksBefore = state.Masks = _masks;
        var (parts, covers, gradients, masks) = form?.All ?? ([], [], [], []);
        Span<double> n = stackalloc double[8];
        int count = 0, name = 0, letter = 0;
        double[] dashes = [];
        var clip = 0; // 1 for the usual rule, 2 for the other
        _path.Clear();
        for (var at = 0; at < code.Length;)
        {
            var first = code[at];
            if (first is (byte)' ' or (byte)'\n')
            {
                at++;
                continue;
            }
            if (first is >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'.')
            {
                var value = Number(code, ref at);
                if (count < n.Length) n[count++] = value;
                continue;
            }
            if (first == '/') // a letter and a number, or a name that says something to PDF alone
            {
                letter = ++at < code.Length ? code[at++] : 0;
                name = 0;
                for (; at < code.Length && code[at] > ' '; at++) name = code[at] is >= (byte)'0' and <= (byte)'9' and var digit && name < 100_000_000 ? 10 * name + digit - '0' : name;
                continue;
            }
            if (first == '<') // what a tagged file says of a piece of the page
            {
                var end = code[at..].IndexOf(">>"u8);
                at = end < 0 ? code.Length : at + end + 2;
                continue;
            }
            if (first == '[')
            {
                var end = code[at..].IndexOf((byte)']');
                if (end < 0) break;
                var inside = code.Slice(at + 1, end - 1);
                at += end + 1;
                if (inside.Contains((byte)'<')) Text(inside, state, n[0], n[1], to); // Td has left its numbers there
                else dashes = Numbers(inside);
                continue;
            }
            var word = at;
            while (at < code.Length && code[at] is > (byte)' ' and not ((byte)'[' or (byte)'/' or (byte)'<')) at++;
            var operation = code[word..at];
            count = 0;
            if (operation.Length == 0) at++; // cannot be, but must not go on for ever
            else if (operation.Length == 1)
                switch (operation[0])
                {
                    case (byte)'q':
                        saved.Push(state);
                        break;
                    case (byte)'Q' when saved.Count > 0:
                        state = saved.Pop();
                        _masks = state.Masks;
                        break;
                    case (byte)'m':
                        _path.Add(Step.Move(n[0], n[1]));
                        break;
                    case (byte)'l':
                        _path.Add(Step.Line(n[0], n[1]));
                        break;
                    case (byte)'c':
                        _path.Add(Step.Curve(n[0], n[1], n[2], n[3], n[4], n[5]));
                        break;
                    case (byte)'h':
                        _path.Add(Step.Close);
                        break;
                    case (byte)'f':
                        Paint(state, to, fill: true, stroke: false, even: false);
                        break;
                    case (byte)'B':
                        Paint(state, to, fill: true, stroke: true, even: false);
                        break;
                    case (byte)'S':
                        Paint(state, to, fill: false, stroke: true, even: false);
                        break;
                    case (byte)'s':
                        _path.Add(Step.Close);
                        Paint(state, to, fill: false, stroke: true, even: false);
                        break;
                    case (byte)'W':
                        clip = 1;
                        break;
                    case (byte)'n':
                        if (clip > 0) Clip(ref state, clip == 2);
                        _path.Clear();
                        clip = 0;
                        break;
                    case (byte)'w':
                        state.Width = n[0];
                        break;
                    case (byte)'J':
                        state.Cap = (int)n[0];
                        break;
                    case (byte)'j':
                        state.Join = (int)n[0];
                        break;
                    case (byte)'M':
                        state.Miter = n[0];
                        break;
                    case (byte)'d':
                        (state.Dashes, state.DashStart) = (dashes, n[0]);
                        break;
                }
            else if (operation.SequenceEqual("re"u8))
            {
                double x = n[0], y = n[1], width = n[2], height = n[3];
                _path.AddRange([Step.Move(x, y), Step.Line(x + width, y), Step.Line(x + width, y + height), Step.Line(x, y + height), Step.Close]);
            }
            else if (operation.SequenceEqual("cm"u8)) state.Here = new Transform(n[0], n[1], n[2], n[3], n[4], n[5]).Then(state.Here);
            else if (operation.SequenceEqual("rg"u8)) (state.Fill, state.FillPaint) = (Mix(n), null);
            else if (operation.SequenceEqual("RG"u8)) (state.Stroke, state.StrokePaint) = (Mix(n), null);
            else if (operation.SequenceEqual("Tf"u8)) (state.Font, state.Size) = (press.Fonts[name - 1], n[0]);
            else if (operation.SequenceEqual("Tr"u8)) state.IsHidden = n[0] == 3;
            else if (operation.SequenceEqual("f*"u8)) Paint(state, to, fill: true, stroke: false, even: true);
            else if (operation.SequenceEqual("B*"u8)) Paint(state, to, fill: true, stroke: true, even: true);
            else if (operation.SequenceEqual("W*"u8)) clip = 2;
            else if (operation.SequenceEqual("scn"u8)) state.FillPaint = gradients[name - 1];
            else if (operation.SequenceEqual("SCN"u8)) state.StrokePaint = gradients[name - 1];
            else if (operation.SequenceEqual("gs"u8))
                switch (letter)
                {
                    case 'G':
                        state.Opacity = press.Opacities[name - 1];
                        break;
                    case 'M': // made of the gradient that comes next
                        state.IsMasked = masks.Length > 0;
                        break;
                    case 'C':
                        Cover(ref state, covers[name - 1], depth);
                        break;
                    case 'B':
                        state.Blend = form!.Blends[name - 1];
                        break;
                }
            else if (operation.SequenceEqual("Do"u8))
            {
                if (letter == 'P') Picture(state, press.Pictures[name - 1], to);
                else if (letter == 'D') Drawing(state, press.Drawings[name - 1], to, depth);
                else if (letter == 'X') Part(state, parts[name - 1], to, depth);
            }
        }
        _masks = masksBefore;
    }

    private static double Number(ReadOnlySpan<byte> code, ref int at)
    {
        long digits = 0, below = 0; // how much less the digits count because of those after the point
        var less = false;
        for (; at < code.Length; at++)
        {
            if (code[at] == '-') less = true;
            else if (code[at] == '.') below = 1;
            else if (code[at] is >= (byte)'0' and <= (byte)'9' and var digit)
            {
                if (digits > long.MaxValue / 10 - 1) continue;
                digits = 10 * digits + digit - '0';
                below *= 10;
            }
            else break;
        }
        var value = below == 0 ? digits : digits / (double)below;
        return less ? -value : value;
    }

    private static double[] Numbers(ReadOnlySpan<byte> code)
    {
        var numbers = new List<double>();
        for (var at = 0; at < code.Length;)
            if (code[at] == ' ') at++;
            else
            {
                var before = at;
                numbers.Add(Number(code, ref at));
                if (at == before) at++;
            }
        return [.. numbers];
    }

    private static Colour Mix(ReadOnlySpan<double> n) => new(Part(n[0]), Part(n[1]), Part(n[2]));

    private static byte Part(double share) => (byte)Math.Round(share * 255); // three decimals are enough to get back what was there

    // Outlines

    private void Paint(in State state, Surface to, bool fill, bool stroke, bool even)
    {
        if (_path.Count == 0) return;
        if (fill) Fill(state, to, even);
        if (stroke) Stroke(state, to);
        _path.Clear();
    }

    private static Bounds Around(List<Step> steps, Transform here)
    {
        var box = Bounds.Nothing;
        foreach (var step in steps)
        {
            if (step.Kind == StepKind.Close) continue;
            if (step.Kind == StepKind.Curve) box = box.With(here.Of(step.First)).With(here.Of(step.Second));
            box = box.With(here.Of(step.End));
        }
        return box;
    }

    /// <summary>Whether a path is one rectangle whose sides run along the rows and columns of pixels.</summary>
    private static bool IsBox(List<Step> steps, Transform here) =>
        steps is [{ Kind: StepKind.Move }, { Kind: StepKind.Line }, { Kind: StepKind.Line }, { Kind: StepKind.Line }, { Kind: StepKind.Close }] && (here is { B: 0, C: 0 } or { A: 0, D: 0 }) &&
        steps[0].End.Y == steps[1].End.Y && steps[1].End.X == steps[2].End.X && steps[2].End.Y == steps[3].End.Y && steps[3].End.X == steps[0].End.X;

    private void Fill(in State state, Surface to, bool even)
    {
        var box = Around(_path, state.Here);
        if (IsBox(_path, state.Here) && ToPixels(box) is var (whole, share))
        {
            var part = new Area(Math.Max(whole.Left, state.Area.Left), Math.Max(whole.Top, state.Area.Top), Math.Min(whole.Right, state.Area.Right), Math.Min(whole.Bottom, state.Area.Bottom));
            if (part.IsNothing) return;
            effort.Add(1 + part.Height + part.Width * part.Height / Quick(state.FillPaint, null));
            to.Touch(part);
            if (state.FillPaint is { } paint)
            {
                var shade = new GradientShade(Colours(paint, state.IsMasked), paint, state.Here, Ink.Opacity(state.Opacity));
                for (var y = part.Top; y < part.Bottom; y++) Lay(to, y, part.Left, part.Right, shade, share, state.Mask);
                return;
            }
            var ink = Ink.Of(state.Fill, Ink.Share(Ink.Opacity(state.Opacity), share));
            for (var y = part.Top; y < part.Bottom; y++) Lay(to, y, part.Left, part.Right, ink, 255, state.Mask);
            return;
        }
        var area = state.Area.Within(box);
        if (area.IsNothing) return;
        _edges.Start(area);
        _edges.Add(_path, state.Here);
        Inside(to, area, state.Mask, even, state.Fill, state.FillPaint, state);
    }

    /// <summary>
    /// A rectangle as whole pixels, and how much of them it covers when it is thinner than one. Two that touch then have no line of the paper between them, and thin lines
    /// are as sharp as they can be. Nothing for the very small ones, of which a picture may be made: those are painted as they are.
    /// </summary>
    private static (Area Area, uint Share)? ToPixels(Bounds box)
    {
        const double Far = 1e8, Least = 0.35; // a line is never quite lost, however small the page is
        if (!(box.Left > -Far && box.Top > -Far && box.Right < Far && box.Bottom < Far)) return null;
        double width = box.Width, height = box.Height;
        if (width < 1 && height < 1) return null;
        var (left, right, across) = Side(box.Left, box.Right);
        var (top, bottom, down) = Side(box.Top, box.Bottom);
        return (new(left, top, right, bottom), Ink.Opacity(across * down));

        static (int From, int To, double Share) Side(double from, double to)
        {
            var size = to - from;
            if (size < 1) // where its middle is
            {
                var middle = (int)Math.Floor((from + to) / 2);
                return (middle, middle + 1, Math.Max(size, Least));
            }
            int start = (int)Math.Floor(from + 0.5), end = (int)Math.Floor(to + 0.5);
            return (start, Math.Max(end, start + 1), 1);
        }
    }

    private void Stroke(in State state, Surface to)
    {
        if (!(state.Width > 0)) return;
        var here = state.Here;
        if (state.StrokePaint is null && Straight(state) is var (line, share))
        {
            var part = new Area(Math.Max(line.Left, state.Area.Left), Math.Max(line.Top, state.Area.Top), Math.Min(line.Right, state.Area.Right), Math.Min(line.Bottom, state.Area.Bottom));
            if (part.IsNothing) return;
            effort.Add(1 + part.Height + part.Width * part.Height / 32);
            to.Touch(part);
            var ink = Ink.Of(state.Stroke, Ink.Share(Ink.Opacity(state.Opacity), share));
            for (var y = part.Top; y < part.Bottom; y++) Lay(to, y, part.Left, part.Right, ink, 255, state.Mask);
            return;
        }
        var pen = new Pen(state.Width, state.Stroke) { Cap = (LineCap)state.Cap, Join = (LineJoin)state.Join, MiterLimit = state.Miter, Dashes = state.Dashes, DashStart = state.DashStart };
        var area = state.Area.Within(Around(_path, here).Wider(Layer.Reach(pen) * here.Growth + 1));
        if (area.IsNothing) return;
        _edges.Start(area);
        new Stroker(_edges, effort, pen, here, area).Add(_path);
        Inside(to, area, state.Mask, false, state.Stroke, state.StrokePaint, state);
    }

    /// <summary>A line along a row or a column of pixels, as whole pixels.</summary>
    private (Area Area, uint Share)? Straight(in State state)
    {
        if (_path is not [{ Kind: StepKind.Move }, { Kind: StepKind.Line }] || state.Dashes.Length > 0 || state.Cap == 1 || state.Here is not ({ B: 0, C: 0 } or { A: 0, D: 0 })) return null;
        var (a, b, half) = (_path[0].End, _path[1].End, state.Width / 2);
        if (a.X == b.X == (a.Y == b.Y)) return null;
        var end = state.Cap == 2 ? half : 0;
        var (x, y) = a.X == b.X ? (half, end) : (end, half);
        return ToPixels(new Bounds(Math.Min(a.X, b.X) - x, Math.Min(a.Y, b.Y) - y, Math.Max(a.X, b.X) + x, Math.Max(a.Y, b.Y) + y).Under(state.Here));
    }

    /// <summary>Paints what lies inside the edges.</summary>
    private void Inside(Surface to, Area area, Mask? mask, bool even, Colour colour, Paint? paint, in State state)
    {
        to.Touch(area);
        var opacity = Ink.Opacity(state.Opacity);
        var ink = paint is null ? Ink.Of(colour, opacity) : 0;
        var shade = paint is null ? null : new GradientShade(Colours(paint, state.IsMasked), paint, state.Here, opacity);
        var quick = Quick(paint, mask);
        _edges.Fill(even, (y, from, end, inside) =>
        {
            effort.Add(1 + (end - from) / quick);
            var share = Rough(inside);
            if (share == 0) return;
            if (shade is null) Lay(to, y, from, end, ink, share, mask);
            else Lay(to, y, from, end, shade, share, mask);
        });
    }

    /// <summary>How many pixels are painted in about the same time, whatever they are painted with.</summary>
    private static int Quick(Paint? paint, Mask? mask) => paint switch { null => mask is null ? 32 : 8, Druk.Paint.Radial => 2, _ => 4 };

    /// <summary>As few steps as letters have, so that a page has few colours.</summary>
    private static uint Rough(int inside) => (uint)((inside * Letters.Steps + Edges.Full / 2) / Edges.Full * (255 / Letters.Steps));

    private uint[] Colours(Paint paint, bool isMasked)
    {
        var known = isMasked ? _masked : _gradients;
        if (known.TryGetValue(paint, out var colours)) return colours;
        effort.Add(1000);
        if (known.Count > 1000) known.Clear();
        return known[paint] = GradientShade.Colours(paint, isMasked);
    }

    private static void Lay(Surface to, int y, int from, int end, uint ink, uint share, Mask? mask)
    {
        var row = to.Row(y, from, end);
        ink = Ink.Times(ink, share);
        if (mask is null)
        {
            Ink.Cover(row, ink);
            return;
        }
        var through = mask.Row(y, from, end);
        for (var i = 0; i < row.Length; i++)
            if (through[i] == 255) row[i] = Ink.Over(ink, row[i]);
            else if (through[i] > 0) row[i] = Ink.Over(Ink.Times(ink, through[i]), row[i]);
    }

    private void Lay(Surface to, int y, int from, int end, Shade shade, uint share, Mask? mask)
    {
        var row = to.Row(y, from, end);
        if (_colours.Length < row.Length) _colours = new uint[row.Length];
        var colours = _colours.AsSpan(0, row.Length);
        shade.Row(from, y, colours);
        var through = mask is null ? default : mask.Row(y, from, end);
        for (var i = 0; i < row.Length; i++)
        {
            var ink = Ink.Times(colours[i], mask is null ? share : Ink.Share(share, through[i]));
            row[i] = ink >> 24 == 255 ? ink : Ink.Over(ink, row[i]);
        }
    }

    // Clips and groups

    private void Clip(ref State state, bool even)
    {
        var box = Around(_path, state.Here);
        var area = state.Area.Within(box);
        if (IsBox(_path, state.Here) && ToPixels(box) is var (whole, share) && share == 255)
        {
            state.Area = new(Math.Max(whole.Left, area.Left), Math.Max(whole.Top, area.Top), Math.Min(whole.Right, area.Right), Math.Min(whole.Bottom, area.Bottom));
            return;
        }
        state.Area = area;
        if (area.IsNothing) return;
        effort.Add(1 + area.Width * area.Height / 32);
        var (mask, before) = (Masked(ref state, area), state.Mask);
        _edges.Start(area);
        _edges.Add(_path, state.Here);
        _edges.Fill(even, (y, from, end, inside) =>
        {
            effort.Add(1 + (end - from) / 32);
            var row = mask.Row(y, from, end);
            var through = (uint)(inside * 255 + Edges.Full / 2) / Edges.Full;
            if (before is null) row.Fill((byte)through);
            else
            {
                var other = before.Row(y, from, end);
                for (var i = 0; i < row.Length; i++) row[i] = (byte)Ink.Share(other[i], through);
            }
        });
        state.Mask = mask;
    }

    /// <summary>Lets through only what a form paints white.</summary>
    private void Cover(ref State state, Form white, int depth)
    {
        var area = state.Area.Within(white.Bounds.Under(state.Here));
        (state.Area, state.IsCovered) = (area, true);
        if (area.IsNothing) return;
        var kept = _path.ToArray();
        var apart = Apart(area);
        Run(white.Operations.Written, white, State.Fresh(state.Here, area, null), apart, depth + 1);
        _path.Clear();
        _path.AddRange(kept);
        var mask = Masked(ref state, area);
        for (var y = area.Top; y < area.Bottom; y++)
        {
            ReadOnlySpan<uint> from = apart.Row(y, area.Left, area.Right);
            var to = mask.Row(y, area.Left, area.Right);
            var before = state.Mask is { } other ? other.Row(y, area.Left, area.Right) : default;
            for (var i = 0; i < to.Length; i++)
            {
                if (from[i] == 0) continue;
                var light = ((from[i] & 255) * 77 + (from[i] >> 8 & 255) * 151 + (from[i] >> 16 & 255) * 28 + 128) >> 8;
                to[i] = (byte)(before.Length == 0 ? light : Ink.Share(light, before[i]));
            }
        }
        Done(apart);
        state.Mask = mask;
    }

    private Mask Masked(ref State state, Area area)
    {
        state.Masks = _masks += area.Width * area.Height;
        Check();
        return new(area);
    }

    private void Check()
    {
        if (_apart + _masks / 4 > most) throw new RefusedException(DocumentRejection.TooMuchWork, "A drawing has too many layers over one another to be painted at this size.");
    }

    /// <summary>A place to paint something that is then seen as a whole.</summary>
    private Surface Apart(Area area)
    {
        var size = area.Width * area.Height;
        effort.Add(10 + size / 16);
        _apart += size;
        Check();
        if (_spare.TryPop(out var pixels) && pixels.Length >= size) return new(area, pixels);
        return new(area, new uint[size]);
    }

    private void Done(Surface surface)
    {
        var (area, touched) = (surface.Area, surface.Touched);
        _apart -= area.Width * area.Height;
        for (var y = touched.Top; y < touched.Bottom; y++) surface.Row(y, touched.Left, touched.Right).Clear();
        if (_spare.Count < 4) _spare.Push(surface.Pixels);
    }

    private void Part(in State state, Form part, Surface to, int depth)
    {
        var area = state.Area.Within(part.Bounds.Under(state.Here));
        if (area.IsNothing) return;
        if (state.Opacity == 1 && state.Blend is null && !state.IsCovered && !(part.IsTogether && part.All.Parts.Count > 0))
        {
            Run(part.Operations.Written, part, State.Fresh(state.Here, area, state.Mask), to, depth + 1);
            return;
        }
        var apart = Apart(area);
        Run(part.Operations.Written, part, State.Fresh(state.Here, area, null), apart, depth + 1);
        var (touched, opacity) = (apart.Touched, Ink.Opacity(state.Opacity));
        to.Touch(touched);
        effort.Add(touched.Width * touched.Height / (state.Blend is null ? 8 : 1));
        for (var y = touched.Top; y < touched.Bottom; y++)
        {
            Span<uint> upper = apart.Row(y, touched.Left, touched.Right), lower = to.Row(y, touched.Left, touched.Right);
            var through = state.Mask is { } mask ? mask.Row(y, touched.Left, touched.Right) : default;
            for (var i = 0; i < upper.Length; i++)
            {
                if (upper[i] == 0) continue;
                var ink = Ink.Times(upper[i], through.Length == 0 ? opacity : Ink.Share(opacity, through[i]));
                lower[i] = state.Blend is null ? Ink.Over(ink, lower[i]) : Blending.Over(state.Blend, ink, lower[i]);
            }
        }
        Done(apart);
    }

    private void Drawing(in State state, Form form, Surface to, int depth)
    {
        effort.Add(Effort.Cell);
        var area = state.Area.Within(form.Bounds.Under(state.Here));
        if (!area.IsNothing) Run(form.Operations.Written, form, State.Fresh(state.Here, area, state.Mask), to, depth + 1);
    }

    private void Picture(in State state, Picture picture, Surface to)
    {
        // PDF draws a picture into a square of one by one, whose top is at 1.
        var here = state.Here;
        var corners = new Bounds(0, 0, 1, 1).Under(here);
        double wide = Math.Sqrt(here.A * here.A + here.B * here.B), high = Math.Sqrt(here.C * here.C + here.D * here.D);
        if (state.Area.Within(corners).IsNothing || !(wide > 0 && high > 0)) return;
        effort.Add(100);
        var opacity = Ink.Opacity(state.Opacity);
        if (here is { B: 0, C: 0 } or { A: 0, D: 0 } && ToPixels(corners) is var (whole, share))
        {
            var area = new Area(Math.Max(whole.Left, state.Area.Left), Math.Max(whole.Top, state.Area.Top), Math.Min(whole.Right, state.Area.Right), Math.Min(whole.Bottom, state.Area.Bottom));
            if (area.IsNothing) return;
            var turned = here.A == 0;
            var shade = new StraightPicture(press.Bitmap(picture, wide, high), whole, area, turned, turned ? here.C > 0 : here.A < 0, turned ? here.B < 0 : here.D > 0, effort);
            to.Touch(area);
            for (var y = area.Top; y < area.Bottom; y++) Lay(to, y, area.Left, area.Right, shade, Ink.Share(opacity, share), state.Mask);
            return;
        }
        if (here.IsFlat) return;
        var bitmap = press.Bitmap(picture, wide, high);
        var part = state.Area.Within(corners);
        var turnedShade = new TurnedPicture(bitmap, new Transform(1 / bitmap.Across, 0, 0, -1 / bitmap.Down, 0, 1).Then(here).Back());
        _edges.Start(part);
        _edges.Add([here.Of(new Point(0, 0)), here.Of(new Point(1, 0)), here.Of(new Point(1, 1)), here.Of(new Point(0, 1))]);
        to.Touch(part);
        var mask = state.Mask;
        _edges.Fill(false, (y, from, end, inside) =>
        {
            effort.Add(1 + (end - from) / 4);
            if (Rough(inside) is not 0 and var seen) Lay(to, y, from, end, turnedShade, Ink.Share(opacity, seen), mask);
        });
    }

    // Text

    /// <summary>A run of glyphs: numbers of characters in this document, and between them how far to go back, in thousandths of the size.</summary>
    private void Text(ReadOnlySpan<byte> inside, in State state, double x, double y, Surface to)
    {
        if (state.IsHidden || state.Font is not { } font) return;
        var scale = state.Size / font.Font.UnitsPerEm;
        var here = new Transform(scale, 0, 0, scale, x, y).Then(state.Here);
        // Letters that stand upright stand on a whole row of pixels, which makes their feet sharp.
        if (here is { B: 0, C: 0 }) here = here with { F = Math.Floor(here.F + 0.5) };
        var set = press.Letters.Of(font.Font, here);
        double pen = 0, perUnit = state.Size / 1000; // of the pen to a point
        var ink = Ink.Of(state.Fill, Ink.Opacity(state.Opacity));
        for (var at = 0; at < inside.Length;)
        {
            if (inside[at] != '<')
            {
                var before = at;
                pen -= Number(inside, ref at);
                if (at == before) at++;
                continue;
            }
            for (at++; at + 4 <= inside.Length && inside[at] != '>'; at += 4)
            {
                if (!Utf8Parser.TryParse(inside.Slice(at, 4), out ushort slot, out _, 'x')) return;
                effort.Add(1);
                double left = here.E + pen * perUnit * state.Here.A, top = here.F + pen * perUnit * state.Here.B;
                pen += font.Width(slot);
                if (!(Math.Abs(left) < 1e8 && Math.Abs(top) < 1e8)) continue;
                var glyph = font.Glyph(slot);
                var quarter = (int)Math.Floor(left * Letters.Places + 0.5);
                if (here is { B: 0, C: 0 } && press.Letters.Stamp(set, glyph, quarter & Letters.Places - 1) is { } stamp) Put(stamp, quarter >> 2, (int)top, ink, state, to);
                else
                {
                    _path.Clear();
                    _path.AddRange(press.Letters.Outline(font.Font, glyph));
                    var placed = here with { E = left, F = top };
                    var area = state.Area.Within(Around(_path, placed));
                    if (!area.IsNothing)
                    {
                        _edges.Start(area);
                        _edges.Add(_path, placed);
                        Inside(to, area, state.Mask, false, state.Fill, null, state);
                    }
                    _path.Clear();
                }
            }
            at++; // the end of the string
        }
    }

    private void Put(Stamp stamp, int x, int y, uint ink, in State state, Surface to)
    {
        int left = x + stamp.Left, top = y + stamp.Top;
        var part = new Area(Math.Max(left, state.Area.Left), Math.Max(top, state.Area.Top), Math.Min(left + stamp.Width, state.Area.Right), Math.Min(top + stamp.Height, state.Area.Bottom));
        if (part.IsNothing) return;
        effort.Add(part.Width * part.Height / 32);
        to.Touch(part);
        for (var row = part.Top; row < part.Bottom; row++)
        {
            var shares = stamp.Shares.AsSpan((row - top) * stamp.Width + part.Left - left, part.Width);
            var pixels = to.Row(row, part.Left, part.Right);
            var through = state.Mask is { } mask ? mask.Row(row, part.Left, part.Right) : default;
            for (var i = 0; i < pixels.Length; i++)
            {
                uint share = shares[i];
                if (share == 0) continue;
                if (through.Length > 0) share = Ink.Share(share, through[i]);
                pixels[i] = Ink.Over(Ink.Times(ink, share), pixels[i]);
            }
        }
    }
}
