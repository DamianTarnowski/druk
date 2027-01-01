using System.Buffers.Text;
using System.Text;
using Druk.Layout;
using Druk.Pdf;
using Druk.Typography;

namespace Druk.Svg;

/// <summary>
/// Turns one page into SVG 1.1. The page is there already as operators of a PDF, and of those Druk writes only a few, always in the same way; so this reads them and
/// says the same in the other language. Nothing in it knows of paragraphs or tables, and whatever a PDF shows is here as well.
/// </summary>
internal sealed class SvgSheet(SvgPress press, Sheet sheet, int number, long most, CancellationToken ct)
{
    /// <summary>
    /// What the pen is set to. <c>Outer</c> says where the places that the operators speak of lie in the element around, and <c>Open</c> how many groups were opened since the
    /// state was saved. <c>Hidden</c> is for letters under a drawing of them, and <c>Blend</c> says how colours mix with those under them.
    /// </summary>
    private readonly record struct State(Transform Outer, Colour Fill, Paint? FillPaint, Colour Stroke, Paint? StrokePaint, Paint? Masked, double Opacity, double Width, int Cap, int Join, double Miter, string Dashes, double DashStart, FontUse? Font, double Size, bool Hidden, string? Blend, int Open);

    private static readonly State Fresh = new(Transform.None, Colour.Black, null, Colour.Black, null, null, 1, 1, 0, 0, 10, "", 0, null, 0, false, null, 0);

    private readonly ByteWriter _shared = new(16 * 1024); // glyphs and pictures, which stand in front
    private readonly ByteWriter _body = new(64 * 1024);
    private readonly ByteWriter _path = new(1024); // the outline that is being drawn
    private readonly Dictionary<(FontUse Font, ushort Glyph), int> _glyphs = [];
    private readonly Dictionary<int, int> _pictures = [];
    private readonly HashSet<int> _drawings = []; // those that are on the page already
    private int _names; // of gradients, masks and the like
    private readonly StringBuilder _said = new();

    public byte[] Draw()
    {
        var setup = sheet.Setup;
        if (press.Options.Paper is { } paper)
        {
            _body.Text("<path d=\"M0 0h").Number(setup.Width).Text("v").Number(setup.Height).Text("H0z\"");
            Paint("fill", paper with { Opacity = 1 }, null, Rounding.To(paper.Opacity, 3));
            _body.Text("/>\n");
        }
        Run(sheet.Operations, null, Fresh with { Outer = new(1, 0, 0, -1, 0, Rounding.To(setup.Height, 2)) }, 0);
        Links();
        Remarks();
        if (press.Options.ShowBlocks) Blocks();

        var head = new ByteWriter(512).Text("<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" version=\"1.1\" id=\"").Text(press.Prefix).Text("page-").Int(number)
            .Text("\" width=\"").Number(setup.Width).Text("pt\" height=\"").Number(setup.Height).Text("pt\" viewBox=\"0 0 ").Number(setup.Width).Byte((byte)' ').Number(setup.Height).Text("\"");
        head.Text(" role=\"graphics-document document\" aria-label=\"");
        Write(head, press.Title.Length > 0 ? $"{press.Title} ({number}/{press.Count})" : $"{number}/{press.Count}");
        head.Text("\"");
        if (press.Language.Length > 0) head.Text(" xml:lang=\"").Text(press.Language).Text("\"");
        head.Text(" xml:space=\"preserve\">\n");
        if (_shared.Length > 0) head.Text("<defs>\n").Bytes(_shared.Written).Text("</defs>\n");
        Fits(head.Length + _body.Length);
        return head.Bytes(_body.Written).Text("</svg>\n").ToArray();
    }

    private void Fits(long bytes)
    {
        if (bytes > most) throw new RefusedException(DocumentRejection.TooLarge, $"The pages take over {press.Options.MaxBytes} bytes as SVG. Draw fewer of them at once, or allow more with {nameof(SvgOptions)}.{nameof(SvgOptions.MaxBytes)}.");
    }

    // Reading operators

    /// <summary>Does what a stream of operators says.</summary>
    /// <param name="code">The operators.</param>
    /// <param name="form">The drawing they belong to, or nothing on the page itself.</param>
    /// <param name="state">What the pen is set to at the start.</param>
    /// <param name="depth">How many drawings this one stands in. <see cref="Sketcher"/> lets there be only so many.</param>
    private void Run(ReadOnlySpan<byte> code, Form? form, State state, int depth)
    {
        var saved = new Stack<State>();
        var (parts, covers, gradients, masks) = form?.All ?? ([], [], [], []);
        Span<double> numbers = stackalloc double[8];
        var count = 0;
        int name = 0, letter = 0;
        var dashes = "";
        var clip = 0; // 1 for the usual rule, 2 for the other
        double startX = 0, startY = 0;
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
                if (count < numbers.Length) numbers[count++] = value;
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
                if (inside.Contains((byte)'<')) Text(inside, state, numbers[0], numbers[1]);
                else dashes = Encoding.ASCII.GetString(inside).Trim().Replace(' ', ',');
                continue;
            }
            var word = at;
            while (at < code.Length && code[at] is > (byte)' ' and not ((byte)'[' or (byte)'/' or (byte)'<')) at++;
            var operation = code[word..at];
            var n = numbers[..count];
            count = 0;
            if (operation.Length == 0) at++; // cannot be, but must not go on for ever
            else if (operation.Length == 1)
                switch (operation[0])
                {
                    case (byte)'q':
                        saved.Push(state);
                        state = state with { Open = 0 };
                        break;
                    case (byte)'Q' when saved.Count > 0:
                        for (; state.Open > 0; state = state with { Open = state.Open - 1 }) _body.Text("</g>\n");
                        state = saved.Pop();
                        break;
                    case (byte)'m':
                        (startX, startY) = (n[0], n[1]);
                        Point('M', state.Outer, n);
                        break;
                    case (byte)'l':
                        Point('L', state.Outer, n);
                        break;
                    case (byte)'c':
                        Point('C', state.Outer, n);
                        break;
                    case (byte)'h':
                        _path.Byte((byte)'z');
                        break;
                    case (byte)'f':
                        Paint(state, fill: true, stroke: false, even: false);
                        break;
                    case (byte)'B':
                        Paint(state, fill: true, stroke: true, even: false);
                        break;
                    case (byte)'S':
                        Paint(state, fill: false, stroke: true, even: false);
                        break;
                    case (byte)'s':
                        _path.Byte((byte)'z');
                        Paint(state, fill: false, stroke: true, even: false);
                        break;
                    case (byte)'W':
                        clip = 1;
                        break;
                    case (byte)'n':
                        if (clip > 0) state = Clip(state, clip == 2);
                        _path.Clear();
                        clip = 0;
                        break;
                    case (byte)'w':
                        state = state with { Width = n[0] };
                        break;
                    case (byte)'J':
                        state = state with { Cap = (int)n[0] };
                        break;
                    case (byte)'j':
                        state = state with { Join = (int)n[0] };
                        break;
                    case (byte)'M':
                        state = state with { Miter = n[0] };
                        break;
                    case (byte)'d':
                        state = state with { Dashes = dashes, DashStart = n[0] };
                        break;
                }
            else if (operation.SequenceEqual("re"u8)) Box(state.Outer, n[0], n[1], n[2], n[3]);
            else if (operation.SequenceEqual("cm"u8)) state = state with { Outer = new Transform(n[0], n[1], n[2], n[3], n[4], n[5]).Then(state.Outer) };
            else if (operation.SequenceEqual("rg"u8)) state = state with { Fill = Mix(n), FillPaint = null };
            else if (operation.SequenceEqual("RG"u8)) state = state with { Stroke = Mix(n), StrokePaint = null };
            else if (operation.SequenceEqual("Tf"u8)) state = state with { Font = press.Fonts[name - 1], Size = n[0] };
            else if (operation.SequenceEqual("Tr"u8)) state = state with { Hidden = n[0] == 3 };
            else if (operation.SequenceEqual("Td"u8)) (numbers[0], numbers[1]) = (n[0], n[1]); // stays there until the text comes
            else if (operation.SequenceEqual("f*"u8)) Paint(state, fill: true, stroke: false, even: true);
            else if (operation.SequenceEqual("B*"u8)) Paint(state, fill: true, stroke: true, even: true);
            else if (operation.SequenceEqual("W*"u8)) clip = 2;
            else if (operation.SequenceEqual("scn"u8)) state = state with { FillPaint = gradients[name - 1] };
            else if (operation.SequenceEqual("SCN"u8)) state = state with { StrokePaint = gradients[name - 1] };
            else if (operation.SequenceEqual("gs"u8))
                state = letter switch
                {
                    'G' => state with { Opacity = press.Opacities[name - 1] },
                    'M' => state with { Masked = masks[name - 1] },
                    'C' => Cover(state, covers[name - 1], depth),
                    'B' => state with { Blend = form!.Blends[name - 1] },
                    _ => state,
                };
            else if (operation.SequenceEqual("Do"u8))
            {
                if (letter == 'P') Picture(state, name);
                else if (letter == 'D') Drawing(state, name);
                else if (letter == 'X') Part(state, parts[name - 1], depth);
            }
        }
        for (; state.Open > 0; state = state with { Open = state.Open - 1 }) _body.Text("</g>\n");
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

    private static Colour Mix(ReadOnlySpan<double> n) => new(Part(n[0]), Part(n[1]), Part(n[2]));

    private static byte Part(double share) => (byte)Math.Round(share * 255); // three decimals are enough to get back what was there

    // Outlines

    /// <summary>Whether places can be written as they lie outside, so that the element needs no transform: when it is only the page counted from the bottom.</summary>
    private static bool IsPlain(Transform outer) => outer is { A: 1, B: 0, C: 0, D: 1 or -1, E: 0 };

    private void Point(char kind, Transform outer, ReadOnlySpan<double> places)
    {
        _path.Byte((byte)kind);
        for (var i = 0; i + 1 < places.Length; i += 2)
        {
            var (x, y) = IsPlain(outer) ? (places[i], outer.D * places[i + 1] + outer.F) : (places[i], places[i + 1]);
            if (i > 0) _path.Byte((byte)' ');
            _path.Exact(x).Byte((byte)' ').Exact(y);
        }
        ct.ThrowIfCancellationRequested();
    }

    private void Box(Transform outer, double x, double y, double width, double height)
    {
        Point('M', outer, [x, y]);
        _path.Text("h").Exact(width).Text("v").Exact(IsPlain(outer) ? outer.D * height : height).Text("h").Exact(-width).Text("z");
    }

    private void Paint(State state, bool fill, bool stroke, bool even)
    {
        if (_path.Length == 0) return;
        // Gradients are explained right in front of what they are for.
        var inside = fill && state.FillPaint is { } one ? Gradient(one, state.Masked) : 0;
        var along = stroke && state.StrokePaint is { } other ? Gradient(other, state.Masked) : 0;
        _body.Text("<path");
        if (!IsPlain(state.Outer)) Turned(state.Outer);
        _body.Text(" d=\"").Bytes(_path.Written).Text("\"");
        _path.Clear();
        if (fill)
        {
            Paint("fill", state.Fill, inside > 0 ? inside : null, state.Opacity);
            if (even) _body.Text(" fill-rule=\"evenodd\"");
        }
        else _body.Text(" fill=\"none\"");
        if (stroke)
        {
            Paint("stroke", state.Stroke, along > 0 ? along : null, state.Opacity);
            if (state.Width != 1) _body.Text(" stroke-width=\"").Exact(state.Width).Text("\"");
            if (state.Cap > 0) _body.Text(state.Cap == 1 ? " stroke-linecap=\"round\"" : " stroke-linecap=\"square\"");
            if (state.Join > 0) _body.Text(state.Join == 1 ? " stroke-linejoin=\"round\"" : " stroke-linejoin=\"bevel\"");
            else if (state.Miter != 4) _body.Text(" stroke-miterlimit=\"").Exact(state.Miter).Text("\"");
            if (state.Dashes.Length > 0) _body.Text(" stroke-dasharray=\"").Text(state.Dashes).Text("\"");
            if (state.Dashes.Length > 0 && state.DashStart != 0) _body.Text(" stroke-dashoffset=\"").Exact(state.DashStart).Text("\"");
        }
        _body.Text("/>\n");
        Fits(_body.Length);
    }

    private void Paint(string what, Colour colour, int? gradient, double opacity)
    {
        if (gradient is { } name) Named(_body.Text(" ").Text(what).Text("=\"url(#"), 'g', name).Text(")\"");
        else if (what != "fill" || colour != Colour.Black) Hex(_body.Text(" ").Text(what).Text("=\"#"), colour).Text("\""); // things are black unless they say otherwise
        if (opacity < 1) _body.Text(" ").Text(what).Text("-opacity=\"").Number(opacity, 3).Text("\"");
    }

    private static ByteWriter Hex(ByteWriter to, Colour colour) => to.Text(Convert.ToHexStringLower([colour.Red, colour.Green, colour.Blue]));

    private ByteWriter Named(ByteWriter to, char kind, int name) => to.Text(press.Prefix).Text("p").Int(number).Byte((byte)kind).Int(name);

    private void Turned(Transform transform)
    {
        if (transform == Transform.None) return;
        _body.Text(" transform=\"matrix(").Matrix(transform).Text(")\"");
    }

    /// <summary>
    /// A gradient that knows of its opacity. PDF has a mask for that, made from the same gradient, and SVG needs none. A gradient of PDF lies on the paper of the drawing;
    /// one of SVG goes along with what it fills, which is how the drawing had it at first.
    /// </summary>
    private int Gradient(Paint paint, Paint? masked)
    {
        var name = ++_names;
        IReadOnlyList<Paint.Stop> stops;
        Transform transform;
        if (paint is Druk.Paint.Radial circle)
        {
            Named(_body.Text("<radialGradient id=\""), 'g', name).Text("\" gradientUnits=\"userSpaceOnUse\" cx=\"").Exact(circle.X).Text("\" cy=\"").Exact(circle.Y).Text("\" r=\"").Exact(circle.Radius).Text("\"");
            if (circle.Focus is { } focus) _body.Text(" fx=\"").Exact(focus.X).Text("\" fy=\"").Exact(focus.Y).Text("\"");
            (stops, transform) = (circle.Stops, circle.Transform);
        }
        else
        {
            var line = (Paint.Linear)paint;
            Named(_body.Text("<linearGradient id=\""), 'g', name).Text("\" gradientUnits=\"userSpaceOnUse\" x1=\"").Exact(line.X1).Text("\" y1=\"").Exact(line.Y1).Text("\" x2=\"").Exact(line.X2).Text("\" y2=\"").Exact(line.Y2).Text("\"");
            (stops, transform) = (line.Stops, line.Transform);
        }
        if (transform != Transform.None) _body.Text(" gradientTransform=\"matrix(").Matrix(transform).Text(")\"");
        _body.Text(">");
        foreach (var (offset, colour) in stops)
        {
            Hex(_body.Text("<stop offset=\"").Exact(offset).Text("\" stop-color=\"#"), colour).Text("\"");
            if (masked is not null && colour.Opacity < 1) _body.Text(" stop-opacity=\"").Number(colour.Opacity, 3).Text("\"");
            _body.Text("/>");
        }
        _body.Text(paint is Druk.Paint.Radial ? "</radialGradient>\n" : "</linearGradient>\n");
        return name;
    }

    // Groups

    /// <summary>Opens a group that ends with the state. Inside it places are counted as the operators do.</summary>
    private State Open(State state, string how, char kind, int name)
    {
        _body.Text("<g");
        Turned(state.Outer);
        Named(_body.Text(" ").Text(how).Text("=\"url(#"), kind, name).Text(")\">\n");
        return state with { Outer = Transform.None, Open = state.Open + 1 };
    }

    private State Clip(State state, bool even)
    {
        var name = ++_names;
        Named(_body.Text("<clipPath id=\""), 'c', name).Text("\"><path");
        if (even) _body.Text(" clip-rule=\"evenodd\"");
        _body.Text(" d=\"").Bytes(_path.Written).Text("\"/></clipPath>\n"); // only drawings clip, and those are never counted from the bottom
        return Open(state, "clip-path", 'c', name);
    }

    /// <summary>Lets through only what a form paints white.</summary>
    private State Cover(State state, Form white, int depth)
    {
        var name = ++_names;
        var box = white.Bounds;
        Named(_body.Text("<mask id=\""), 'm', name).Text("\" maskUnits=\"userSpaceOnUse\" x=\"").Exact(box.Left).Text("\" y=\"").Exact(box.Top).Text("\" width=\"").Exact(box.Width).Text("\" height=\"").Exact(box.Height).Text("\">\n");
        Run(white.Operations.Written, white, Fresh, depth + 1);
        _body.Text("</mask>\n");
        return Open(state, "mask", 'm', name);
    }

    private void Part(State state, Form part, int depth)
    {
        var mixes = state.Blend is not null || part.IsTogether && part.All.Parts.Any(one => one.IsTogether);
        var group = state.Opacity < 1 || mixes;
        if (group) _body.Text("<g");
        if (state.Opacity < 1) _body.Text(" opacity=\"").Number(state.Opacity, 3).Text("\"");
        if (mixes) _body.Text(state.Blend is { } blend ? $" style=\"mix-blend-mode:{Css(blend)}\"" : " style=\"isolation:isolate\"");
        if (group) _body.Text(">\n");
        Run(part.Operations.Written, part, Fresh with { Outer = state.Outer }, depth + 1);
        if (group) _body.Text("</g>\n");

        static string Css(string blend) => string.Concat(blend.Select((ch, i) => !char.IsAsciiLetterUpper(ch) ? $"{ch}" : i == 0 ? $"{char.ToLowerInvariant(ch)}" : $"-{char.ToLowerInvariant(ch)}")); // ColorDodge is color-dodge there
    }

    /// <summary>A drawing. The first time it is there itself, so that its words can be selected; after that it is only pointed to.</summary>
    private void Drawing(State state, int index)
    {
        if (!_drawings.Add(index))
        {
            _body.Text("<use");
            Turned(state.Outer);
            Named(_body.Text(" xlink:href=\"#"), 'd', index).Text("\"/>\n");
            Fits(_body.Length);
            return;
        }
        var form = press.Drawings[index - 1];
        var (left, top, right, bottom) = form.Bounds;
        var name = ++_names;
        Named(_body.Text("<clipPath id=\""), 'c', name).Text("\"><path d=\"M").Exact(left).Text(" ").Exact(top).Text("H").Exact(right).Text("V").Exact(bottom).Text("H").Exact(left).Text("z\"/></clipPath>\n<g");
        Turned(state.Outer);
        Named(_body.Text("><g id=\""), 'd', index);
        Named(_body.Text("\" clip-path=\"url(#"), 'c', name).Text(")\">\n");
        Run(form.Operations.Written, form, Fresh, 1);
        _body.Text("</g></g>\n");
    }

    // Pictures

    private void Picture(State state, int index)
    {
        var picture = press.Pictures[index - 1];
        var (width, height) = picture.Turn >= 5 ? (picture.Height, picture.Width) : (picture.Width, picture.Height); // as it is stored
        if (!_pictures.TryGetValue(index, out var name))
        {
            _pictures[index] = name = _pictures.Count + 1;
            var (bytes, kind) = press.File(picture);
            Fits(_shared.Length + _body.Length + bytes.Length / 3L * 4);
            Named(_shared.Text("<image id=\""), 'i', name).Text("\" width=\"").Int(width).Text("\" height=\"").Int(height).Text("\" preserveAspectRatio=\"none\" xlink:href=\"data:image/").Text(kind).Text(";base64,");
            Base64.EncodeToUtf8(bytes, _shared.Take(Base64.GetMaxEncodedToUtf8Length(bytes.Length)), out _, out _);
            _shared.Text("\"/>\n");
        }
        // PDF draws a picture into a square of one by one, whose top is at 1.
        var (a, b, c, d, e, f) = state.Outer;
        _body.Text("<use");
        Turned(new(a / width, b / width, -c / height, -d / height, c + e, d + f));
        Named(_body.Text(" xlink:href=\"#"), 'i', name).Text("\"");
        if (state.Opacity < 1) _body.Text(" opacity=\"").Number(state.Opacity, 3).Text("\"");
        _body.Text("/>\n");
    }

    // Text

    /// <summary>A run of glyphs: numbers of characters in this document, and between them how far to go back, in thousandths of the size.</summary>
    private void Text(ReadOnlySpan<byte> inside, State state, double x, double y)
    {
        if (state.Font is not { } font) return;
        var unit = font.Font.UnitsPerEm;
        _said.Clear();
        double pen = 0, end = 0;
        var any = false;
        for (var at = 0; at < inside.Length;)
        {
            if (inside[at] != '<')
            {
                pen -= Number(inside, ref at);
                continue;
            }
            for (at++; at + 4 <= inside.Length && inside[at] != '>'; at += 4)
            {
                if (!Utf8Parser.TryParse(inside.Slice(at, 4), out ushort slot, out _, 'x')) return;
                var outline = state.Hidden ? [] : press.Outline(font, slot);
                if (outline.Length > 0)
                {
                    var glyph = font.Glyph(slot);
                    if (!_glyphs.TryGetValue((font, glyph), out var name))
                    {
                        _glyphs[(font, glyph)] = name = _glyphs.Count + 1;
                        Named(_shared.Text("<path id=\""), 'f', name).Text("\" d=\"").Bytes(outline).Text("\"/>\n");
                        Fits(_shared.Length + _body.Length);
                    }
                    if (!any)
                    {
                        any = true;
                        _body.Text("<g");
                        Turned(new Transform(state.Size / unit, 0, 0, state.Size / unit, x, y).Then(state.Outer));
                        Paint("fill", state.Fill, null, state.Opacity);
                        _body.Text(">");
                    }
                    Named(_body.Text("<use xlink:href=\"#"), 'f', name).Text("\"");
                    var place = Rounding.To(pen * unit / 1000, 1);
                    if (place != 0) _body.Text(" x=\"").Number(place, 1).Text("\"");
                    _body.Text("/>");
                }
                var character = font.Character(slot);
                if (character.Value >= ' ' && character.Value is not (0xFFFE or 0xFFFF or (>= 0x7F and < 0xA0))) _said.Append(font.Characters(slot));
                end = pen += font.Width(slot);
            }
            at++; // the end of the string
        }
        if (any) _body.Text("</g>\n");
        Fits(_shared.Length + _body.Length);
        var width = end * state.Size / 1000;
        if (!press.Options.Text || width <= 0 || state.Opacity == 0 || string.IsNullOrWhiteSpace(_said.ToString())) return;
        // Nobody sees these letters, so any font will do; they are only made as wide as the ones that are seen.
        var upright = new Transform(1, 0, 0, -1, x, y).Then(state.Outer);
        _body.Text("<text");
        if (upright is { A: 1, B: 0, C: 0, D: 1 }) _body.Text(" x=\"").Exact(upright.E).Text("\" y=\"").Exact(upright.F).Text("\"");
        else Turned(upright);
        _body.Text(" font-size=\"").Number(state.Size).Text("\" textLength=\"").Number(width).Text("\" lengthAdjust=\"spacingAndGlyphs\" font-family=\"sans-serif\" fill-opacity=\"0\">");
        Write(_body, _said.ToString());
        _body.Text("</text>\n");
    }

    /// <summary>Text for XML, in which nothing can end the place it stands in.</summary>
    private static void Write(ByteWriter to, string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            switch (rune.Value)
            {
                case '&':
                    to.Text("&amp;");
                    break;
                case '<':
                    to.Text("&lt;");
                    break;
                case '>':
                    to.Text("&gt;");
                    break;
                case '"':
                    to.Text("&quot;");
                    break;
                case < ' ' or 0xFFFE or 0xFFFF:
                    break;
                default:
                    rune.EncodeToUtf8(to.Take(rune.Utf8SequenceLength));
                    break;
            }
        }
    }

    // What lies over the page

    private void Area(double left, double top, double width, double height, string more) =>
        _body.Text("<rect").Text(more).Text(" x=\"").Number(left).Text("\" y=\"").Number(top).Text("\" width=\"").Number(Math.Max(0, width)).Text("\" height=\"").Number(Math.Max(0, height)).Text("\" fill-opacity=\"0\"");

    private void Links()
    {
        foreach (var (area, lead, _) in sheet.Links)
        {
            _body.Text("<a xlink:href=\"");
            if (lead.Target.StartsWith('#')) _body.Text("#").Text(press.Prefix).Text("page-").Int(press.PageOf(lead.Target[1..]));
            else Write(_body, lead.Target);
            _body.Text("\">");
            Area(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, "");
            _body.Text("/></a>\n");
            Fits(_shared.Length + _body.Length);
        }
    }

    /// <summary>Remarks open as in any other picture on a page of the web: as the title of what the pointer is on.</summary>
    private void Remarks()
    {
        foreach (var (comment, _, areas) in sheet.Remarks)
            foreach (var area in areas)
            {
                Area(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, "");
                _body.Text("><title>");
                Write(_body, string.IsNullOrEmpty(comment.Author) ? comment.Text ?? "" : $"{comment.Author}: {comment.Text}");
                _body.Text("</title></rect>\n");
                Fits(_shared.Length + _body.Length);
            }
    }

    private void Blocks()
    {
        foreach (var (box, left, top) in sheet.Marked)
        {
            if (box.Marks is not { Way: { } way } marks) continue;
            Area(left, top, marks.Width, box.Height, " class=\"druk-block\"");
            _body.Text("><title>");
            Write(_body, marks.Id is null ? way : $"{way} #{marks.Id}");
            _body.Text("</title></rect>\n");
            Fits(_shared.Length + _body.Length);
        }
    }
}
