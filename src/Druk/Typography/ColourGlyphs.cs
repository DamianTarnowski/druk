using Druk.Pdf;
using Druk.Vector;
using static Druk.Shape;

namespace Druk.Typography;

/// <summary>
/// Glyphs of more than one colour, such as emoji: the tables <c>COLR</c>, of both versions, and <c>CPAL</c> of OpenType. Each becomes a <see cref="Drawing"/> in units
/// of the font. Of several palettes the first is used, and colours do not change along the axes of a variable font.
/// </summary>
internal sealed class ColourGlyphs
{
    private const int Deepest = 48, MostParts = 100_000; // of one glyph; the flags with the finest coats of arms have over 20,000
    private const ushort OfText = 0xFFFF; // the number of the colour that the text has

    private readonly Font _font;
    private readonly FontTable _bases, _layers, _paints, _paintLayers, _clips, _palette;
    private readonly int _baseCount, _layerCount, _paintCount, _paintLayerCount, _clipCount, _colours;
    private readonly GlyphReader _outlines;
    private readonly HashSet<Shape> _onOthers = new(ReferenceEqualityComparer.Instance); // shapes cut to those that lie under them
    private Colour _text;
    private bool _usesText;
    private int _parts;

    public ColourGlyphs(Font font, FontTable table, FontTable palettes)
    {
        (_font, _outlines) = (font, new(font));
        _baseCount = table.U16(2);
        _layerCount = table.U16(12);
        if (_baseCount > 0) _bases = table.From(table.Size(4));
        if (_layerCount > 0) _layers = table.From(table.Size(8));
        if (table.U16(0) >= 1)
        {
            if (table.Size(14) is var paints and not 0) _paintCount = (_paints = table.From(paints)).Size(0);
            if (table.Size(18) is var layers and not 0) _paintLayerCount = (_paintLayers = table.From(layers)).Size(0);
            if (table.Size(22) is var clips and not 0) _clipCount = (_clips = table.From(clips)).Size(1);
        }
        if (palettes.U16(4) == 0) return;
        _colours = palettes.U16(2);
        _palette = palettes.From(palettes.Size(8)).From(4 * palettes.U16(12));
    }

    /// <summary>Whether a glyph has colours of its own.</summary>
    public bool Has(ushort glyph) => Paint(glyph) is not null || Record(glyph) is not null;

    /// <summary>A glyph in its colours, or null when it has none.</summary>
    /// <param name="glyph">The glyph.</param>
    /// <param name="text">The colour of the text, for parts that are to have it.</param>
    /// <returns>The drawing, how far its left edge lies from the pen and its upper one from the line, and whether it would look different in text of another colour.</returns>
    /// <exception cref="DamagedFontException">The font is damaged, or draws the glyph in a way that Druk does not know.</exception>
    public (Drawing Drawing, double Left, double Top, bool UsesText)? Draw(ushort glyph, Colour text)
    {
        var shapes = new List<Shape>();
        (_text, _usesText, _parts) = (text with { Opacity = 1 }, text.Opacity < 1, 0);
        _onOthers.Clear();
        var whole = Clip(glyph);
        if (Paint(glyph) is { } paint) Draw(paint, Transform.None, whole ?? new(_font.Box.Left, _font.Box.Bottom, _font.Box.Right, _font.Box.Top), shapes, 0);
        else if (Record(glyph) is var (first, count))
        {
            for (var i = first; i < first + count; i++)
            {
                if (i >= _layerCount) throw Damaged();
                Fill(_layers.U16(4 * i), Transform.None, Coloured(_layers.U16(4 * i + 2), 1), shapes);
            }
        }
        else return null;
        var box = whole ?? Around(shapes);
        if (shapes.Count == 0 || !(box.Width > 0 && box.Height > 0)) return (new(1, 1), 0, 0, _usesText);
        // Places of a font are counted upwards, and those of a drawing down.
        var (left, top) = (Math.Floor(box.Left), Math.Ceiling(box.Bottom));
        return (new(Math.Ceiling(box.Right) - left, top - Math.Floor(box.Top), new Group(shapes) { Transform = new(1, 0, 0, -1, -left, top), Opacity = text.Opacity }), left, top, _usesText);
    }

    private static DamagedFontException Damaged() => new("The font has glyphs in colours that do not hold together.");

    private DamagedFontException Unknown(string what) => new($"The font {_font.Name} draws a character with {what}, which Druk does not know. Leave the character out, or take another font.");

    private (int First, int Count)? Record(ushort glyph)
    {
        for (int low = 0, high = _baseCount - 1; low <= high;)
        {
            var middle = (low + high) / 2;
            var found = _bases.U16(6 * middle);
            if (found == glyph) return (_bases.U16(6 * middle + 2), _bases.U16(6 * middle + 4));
            if (found < glyph) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }

    private FontTable? Paint(ushort glyph)
    {
        for (int low = 0, high = _paintCount - 1; low <= high;)
        {
            var middle = (int)(((long)low + high) / 2);
            var found = _paints.U16(4 + 6 * middle);
            if (found == glyph) return _paints.From(_paints.Size(6 + 6 * middle));
            if (found < glyph) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }

    /// <summary>The box a glyph is cut to, if the font gives one. The top of it is what the font calls the bottom.</summary>
    private Bounds? Clip(ushort glyph)
    {
        for (int low = 0, high = _clipCount - 1; low <= high;)
        {
            var middle = (int)(((long)low + high) / 2);
            var record = 5 + 7 * middle;
            if (glyph < _clips.U16(record)) high = middle - 1;
            else if (glyph > _clips.U16(record + 2)) low = middle + 1;
            else
            {
                var box = _clips.From(Offset(_clips, record + 4));
                return new(box.S16(1), box.S16(3), box.S16(5), box.S16(7));
            }
        }
        return null;
    }

    private static int Offset(FontTable table, int at) => table.U8(at) << 16 | table.U16(at + 1);

    private static double Part(FontTable table, int at) => table.S16(at) / 16_384.0;

    private static double Whole(FontTable table, int at) => (int)table.U32(at) / 65_536.0;

    private Colour Coloured(ushort number, double alpha)
    {
        alpha = Math.Clamp(alpha, 0, 1);
        if (number == OfText)
        {
            _usesText = true;
            return _text with { Opacity = Rounding.To(_text.Opacity * alpha, 3) };
        }
        if (number >= _colours) throw Damaged();
        var colour = _palette.Slice(4 * number, 4); // from blue to red
        return new(colour[2], colour[1], colour[0]) { Opacity = Rounding.To(colour[3] / 255.0 * alpha, 3) };
    }

    private Bounds Around(List<Shape> shapes)
    {
        var box = Bounds.Nothing;
        foreach (var shape in shapes)
        {
            if (shape is Shape.Path path) box = box.With(Outline.Around(path.Steps, Transform.None));
            else if (shape is Group { Clip: Shape.Path clip }) box = box.With(Outline.Around(clip.Steps, Transform.None));
            else if (shape is Group group) box = box.With(Around([.. group.Shapes]));
        }
        return box;
    }

    private Step[] Steps(ushort glyph, Transform here)
    {
        if (glyph >= _font.GlyphCount) throw Damaged();
        var steps = _outlines.Outline(glyph);
        if ((_parts += 1 + steps.Length / 16) > MostParts) throw Damaged();
        return here == Transform.None ? steps : Array.ConvertAll(steps, step => here.Of(step));
    }

    private void Fill(ushort glyph, Transform here, Paint? paint, List<Shape> shapes)
    {
        if (paint is not null && Steps(glyph, here) is { Length: > 0 } steps) shapes.Add(new Shape.Path(steps) { Fill = paint });
    }

    /// <summary>Adds what a paint draws.</summary>
    /// <param name="table">The paint.</param>
    /// <param name="here">Where its places lie on those of the glyph.</param>
    /// <param name="room">What a paint without an outline fills.</param>
    /// <param name="shapes">What to add it to.</param>
    /// <param name="depth">How many paints it is in.</param>
    private void Draw(FontTable table, Transform here, Bounds room, List<Shape> shapes, int depth)
    {
        if (depth > Deepest || ++_parts > MostParts) throw Damaged();
        var (kind, inner) = Turned(table, ref here);
        switch (kind)
        {
            case 1:
                for (long i = inner.U32(2), end = i + inner.U8(1); i < end; i++)
                {
                    if (i >= _paintLayerCount) throw Damaged();
                    Draw(_paintLayers.From(_paintLayers.Size(4 + 4 * (int)i)), here, room, shapes, depth + 1);
                }
                break;
            case >= 2 and <= 9:
                if (Paint(kind, inner, here) is { } flood) shapes.Add(new Shape.Path(Outline.Box(room.Left, room.Top, room.Width, room.Height, 0, 0)) { Fill = flood });
                break;
            case 10:
                var (own, around) = (inner.From(Offset(inner, 1)), here);
                var (filled, paint) = Turned(own, ref around);
                if (filled is >= 2 and <= 9)
                {
                    Fill(inner.U16(4), here, Paint(filled, paint, around), shapes);
                    break;
                }
                var parts = new List<Shape>();
                Draw(own, here, room, parts, depth + 1);
                if (parts.Count > 0 && Steps(inner.U16(4), here) is { Length: > 0 } clip) shapes.Add(new Group(parts) { Clip = new Shape.Path(clip) });
                break;
            case 11:
                if (Paint(inner.U16(1)) is { } other) Draw(other, here, room, shapes, depth + 1);
                else if (Record(inner.U16(1)) is var (first, count))
                    for (var i = first; i < first + count; i++)
                    {
                        if (i >= _layerCount) throw Damaged();
                        Fill(_layers.U16(4 * i), here, Coloured(_layers.U16(4 * i + 2), 1), shapes);
                    }
                break;
            case 32:
                Together(inner, here, room, shapes, depth);
                break;
            default:
                throw Damaged();
        }
    }

    /// <summary>Goes through paints that only move, turn or stretch another one.</summary>
    private static (int Kind, FontTable Paint) Turned(FontTable table, ref Transform here)
    {
        for (var i = 0; i < Deepest; i++)
        {
            var kind = table.U8(0);
            if (!(Math.Abs(here.A) + Math.Abs(here.B) + Math.Abs(here.C) + Math.Abs(here.D) < 1e6 && Math.Abs(here.E) + Math.Abs(here.F) < 1e9)) throw Damaged();
            if (kind is < 12 or > 31) return (kind, table);
            // The odd ones are those of variable fonts, with the number of a change after the rest.
            double x = 0, y = 0; // the place that stays where it is
            Transform turn;
            switch (kind & ~1)
            {
                case 12:
                    var numbers = table.From(Offset(table, 4));
                    turn = new(Whole(numbers, 0), Whole(numbers, 4), Whole(numbers, 8), Whole(numbers, 12), Whole(numbers, 16), Whole(numbers, 20));
                    break;
                case 14:
                    turn = Transform.Move(table.S16(4), table.S16(6));
                    break;
                case 16 or 18:
                    turn = Transform.Scale(Part(table, 4), Part(table, 6));
                    if (kind >= 18) (x, y) = (table.S16(8), table.S16(10));
                    break;
                case 20 or 22:
                    turn = Transform.Scale(Part(table, 4));
                    if (kind >= 22) (x, y) = (table.S16(6), table.S16(8));
                    break;
                case 24 or 26:
                    turn = Transform.Turn(-180 * Part(table, 4)); // where places are counted upwards, the same numbers turn the other way
                    if (kind >= 26) (x, y) = (table.S16(6), table.S16(8));
                    break;
                default:
                    turn = new(1, Slope(Part(table, 6)), -Slope(Part(table, 4)), 1, 0, 0);
                    if (kind >= 30) (x, y) = (table.S16(8), table.S16(10));
                    break;
            }
            here = Transform.Move(-x, -y).Then(turn).Then(Transform.Move(x, y)).Then(here);
            table = table.From(Offset(table, 1));
        }
        throw Damaged();

        static double Slope(double half) => Rounding.To(Math.Tan(half * Math.PI), 9);
    }

    /// <summary>What an outline is filled with, or null when nothing would be seen.</summary>
    private Paint? Paint(int kind, FontTable table, Transform here)
    {
        if (kind is 2 or 3) return Coloured(table.U16(1), Part(table, 3)) is { Opacity: > 0 } colour ? colour : null;
        if (kind is 8 or 9) throw Unknown("colours that change around a point");
        if (here.IsFlat) return null;
        var line = table.From(Offset(table, 1));
        if (line.U8(0) != 0) throw Unknown("a gradient that starts again where it ends");
        var stops = new Paint.Stop[line.U16(1)];
        if ((_parts += stops.Length) > MostParts) throw Damaged();
        if (stops.Length == 0) return null;
        var size = kind % 2 == 0 ? 6 : 10;
        for (var i = 0; i < stops.Length; i++) stops[i] = new(Part(line, 3 + size * i), Coloured(line.U16(5 + size * i), Part(line, 7 + size * i)));
        stops = [.. stops.OrderBy(stop => stop.Offset)];
        double start = stops[0].Offset, end = stops[^1].Offset;
        if (start == end) return stops[^1].Colour;

        Point one = new(table.S16(4), table.S16(6)), two;
        if (kind is 4 or 5)
        {
            // The colours go from the first place to the second, along a line at right angles to the one that goes from the first place to the third.
            (two, var side) = (new(table.S16(8), table.S16(10)), new Point(table.S16(12) - one.X, table.S16(14) - one.Y));
            var (x, y, square) = (two.X - one.X, two.Y - one.Y, side.X * side.X + side.Y * side.Y);
            if (square == 0) return null;
            var share = (x * side.X + y * side.Y) / square;
            (x, y) = (x - share * side.X, y - share * side.Y);
            if (Math.Abs(x) + Math.Abs(y) < 1e-6) return null;
            return new Paint.Linear(one.X + start * x, one.Y + start * y, one.X + end * x, one.Y + end * y, Over(start, end)) { Transform = here };
        }
        double inner = table.U16(8), outer = table.U16(14);
        two = new(table.S16(10), table.S16(12));
        if (inner == outer) return inner == 0 ? null : throw Unknown("a gradient between two circles of one size"); // circles without a size cover nothing
        if (inner > outer)
        {
            (one, two, inner, outer, start, end) = (two, one, outer, inner, 1 - end, 1 - start);
            stops = [.. stops.Reverse().Select(stop => stop with { Offset = 1 - stop.Offset })];
        }
        // Druk's gradients grow from a point. The circles are taken back to where they would be one, and there the first colour stays as it is.
        var point = -inner / (outer - inner);
        if (end <= point) return stops[^1].Colour;
        Point from = At(point), to = At(end);
        return new Paint.Radial(to.X, to.Y, inner + end * (outer - inner), Over(point, end)) { Focus = from, Transform = here };

        Point At(double place) => new(one.X + place * (two.X - one.X), one.Y + place * (two.Y - one.Y));

        IReadOnlyList<Paint.Stop> Over(double from, double to)
        {
            var next = Array.FindIndex(stops, stop => stop.Offset > from);
            // What lies before the point is not seen, but it has a say in the colour there.
            var first = next < 1 ? stops[0].Colour : Between(stops[next - 1], stops[next], from);
            return [new(0, first), .. stops.Skip(Math.Max(0, next)).Select(stop => stop with { Offset = Math.Clamp((stop.Offset - from) / (to - from), 0, 1) })];
        }

        static Colour Between(Paint.Stop one, Paint.Stop two, double at)
        {
            var share = (at - one.Offset) / (two.Offset - one.Offset);
            byte Mix(byte from, byte to) => (byte)Math.Round(from + share * (to - from));
            return new(Mix(one.Colour.Red, two.Colour.Red), Mix(one.Colour.Green, two.Colour.Green), Mix(one.Colour.Blue, two.Colour.Blue)) { Opacity = Rounding.To(one.Colour.Opacity + share * (two.Colour.Opacity - one.Colour.Opacity), 3) };
        }
    }

    /// <summary>Two paints that are not simply laid one over the other.</summary>
    private void Together(FontTable table, Transform here, Bounds room, List<Shape> shapes, int depth)
    {
        FontTable source = table.From(Offset(table, 1)), backdrop = table.From(Offset(table, 5));
        var mode = table.U8(4);
        if (mode is 4 or 6) (source, backdrop, mode) = (backdrop, source, (byte)(mode - 1));
        List<Shape> over = [], under = [];
        switch (mode)
        {
            case 0:
                break;
            case 1:
                Draw(source, here, room, shapes, depth + 1);
                break;
            case 2:
                Draw(backdrop, here, room, shapes, depth + 1);
                break;
            case 3:
                Draw(backdrop, here, room, shapes, depth + 1);
                Draw(source, here, room, shapes, depth + 1);
                break;
            case 5 or 9:
                Draw(source, here, room, over, depth + 1);
                if (mode == 5 && backdrop.U8(0) is 2 or 3) // this is how fonts say that several shapes are seen through together
                {
                    if (over.Count > 0 && Coloured(backdrop.U16(1), Part(backdrop, 3)).Opacity is > 0 and var opacity) shapes.Add(new Group(over) { Opacity = opacity });
                    break;
                }
                Draw(backdrop, here, room, under, depth + 1);
                if (mode == 9) shapes.AddRange(under);
                under.RemoveAll(_onOthers.Contains); // they cover nothing that the rest does not, and every paint inside would double the work
                if (over.Count == 0 || under.Count == 0) break;
                var cut = new Group(over) { Clip = new Several(under) };
                if (mode == 9) _onOthers.Add(cut);
                shapes.Add(cut);
                break;
            case >= 13 and <= 27:
                Draw(backdrop, here, room, under, depth + 1);
                Draw(source, here, room, over, depth + 1);
                if (over.Count > 0) under.Add(new Group(over) { Blend = Modes[mode - 13] });
                if (under.Count > 0) shapes.Add(new Group(under) { Blend = Group.Apart }); // the colours mix with each other only, not with what lies under both
                break;
            default:
                throw Unknown("one shape cut out of another");
        }
    }

    /// <summary>What <c>COLR</c> calls 13 to 27, as a PDF says it (ISO 32000-1, 11.3.5).</summary>
    private static readonly string[] Modes = ["Screen", "Overlay", "Darken", "Lighten", "ColorDodge", "ColorBurn", "HardLight", "SoftLight", "Difference", "Exclusion", "Multiply", "Hue", "Saturation", "Color", "Luminosity"];
}
