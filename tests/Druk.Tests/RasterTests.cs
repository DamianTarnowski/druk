using System.Buffers.Binary;
using System.Text;
using Druk.Codes;
using Druk.Layout;
using Druk.Typography;
using Druk.Vector;
using static Druk.Shape;

namespace Druk.Tests;

/// <summary>Drawings as pixels.</summary>
public class RasterTests
{
    private static readonly Colour Black = Colour.Black, Red = new(255, 0, 0), Blue = new(0, 0, 255);

    private static Tracer Tracer() => new(new Shaper(new() { Body = [], Font = Fonts.Liberation.Sans }, new Resources(), new(), new Effort(100, default), tagged: false), new Effort(100, default));

    private static readonly TextStyle Plain = Shaper.Combine(new() { Font = Fonts.Liberation.Sans }, Press.Plain);

    /// <summary>A drawing of 20 by 20 with so many pixels to a point.</summary>
    private static Func<double, double, (int Red, int Green, int Blue, int Opacity)> Paint(int scale, params Shape[] shapes)
    {
        var side = 20 * scale;
        var pixels = Raster.Paint(Tracer().Trace(new Drawing(20, 20, shapes), Plain), side, side, new Effort(100, default));
        return (x, y) =>
        {
            var at = 4 * ((int)(y * scale) * side + (int)(x * scale));
            return (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]);
        };
    }

    /// <summary>How many points a drawing covers, counted from its pixels.</summary>
    private static double Covered(int scale, params Shape[] shapes)
    {
        var side = 20 * scale;
        var pixels = Raster.Paint(Tracer().Trace(new Drawing(20, 20, shapes), Plain), side, side, new Effort(100, default));
        double sum = 0;
        for (var i = 3; i < pixels.Length; i += 4) sum += pixels[i];
        return sum / 255 / scale / scale;
    }

    [Fact]
    public void Edges_are_as_dark_as_what_they_cover()
    {
        var at = Paint(1, new Rectangle(2.25, 3, 4.5, 2.5) { Fill = Black });
        Assert.Equal((0, 0, 0, 191), at(2, 3));
        Assert.Equal((0, 0, 0, 255), at(3, 3));
        Assert.Equal((0, 0, 0, 191), at(6, 4));
        Assert.Equal((0, 0, 0, 128), at(4, 5));
        Assert.Equal((0, 0, 0, 0), at(7, 3));
        Assert.Equal((0, 0, 0, 0), at(4, 2));
        Assert.Equal(11.25, Covered(1, new Rectangle(2.25, 3, 4.5, 2.5) { Fill = Black }), 0.01);
        foreach (var scale in new[] { 1, 3, 7 }) Assert.Equal(Math.PI * 49, Covered(scale, new Ellipse(10, 10, 7) { Fill = Black }), 1.0 / scale);
        // What lies outside is cut off, however far it goes.
        Assert.Equal(200, Covered(2, new Rectangle(10, -9e6, 9e6, 1.8e7) { Fill = Black }), 0.01);
        Assert.Equal(400, Covered(2, new Ellipse(10, 10, 9e6) { Fill = Black }), 0.01);
    }

    [Fact]
    public void A_ring_is_empty_inside_by_either_rule()
    {
        Step[] outer = [Step.Move(2, 2), Step.Line(18, 2), Step.Line(18, 18), Step.Line(2, 18), Step.Close], inner = [Step.Move(6, 6), Step.Line(14, 6), Step.Line(14, 14), Step.Line(6, 14)];
        Step[] back = [Step.Move(6, 6), Step.Line(6, 14), Step.Line(14, 14), Step.Line(14, 6)]; // left open, and closed when it is filled
        Assert.Equal(256, Covered(1, new Shape.Path([.. outer, .. inner]) { Fill = Black }), 0.01);
        Assert.Equal(192, Covered(1, new Shape.Path([.. outer, .. inner]) { Fill = Black, EvenOdd = true }), 0.01);
        Assert.Equal(192, Covered(1, new Shape.Path([.. outer, .. back]) { Fill = Black }), 0.01);
        Assert.Equal(192, Covered(1, new Group(new Rectangle(0, 0, 20, 20) { Fill = Black }) { Clip = new Shape.Path([.. outer, .. inner]) { EvenOdd = true } }), 0.01);
    }

    [Theory]
    [InlineData(LineCap.Flat, LineJoin.Bevel, 0, 0.5)]
    [InlineData(LineCap.Square, LineJoin.Miter, 4, 1)]
    [InlineData(LineCap.Round, LineJoin.Round, Math.PI, Math.PI / 4)]
    public void Ends_and_corners_are_as_large_as_they_should_be(LineCap cap, LineJoin join, double ends, double corner)
    {
        // A right angle: two lines of 10 by 2, whose inner squares lie over one another and whose outer one the pen fills.
        var shape = new Polyline((4, 14), (4, 4), (14, 4)) { Stroke = new Pen(2, Black) { Cap = cap, Join = join } };
        Assert.Equal(40 - 1 + corner + ends, Covered(8, shape), 0.05);
        Assert.Equal(40 - 1 + corner + ends, Covered(8, new Group(shape) { Transform = Transform.Turn(30, 10, 10) }), 0.05);
        Assert.Equal((40 - 1 + corner + ends) / 2, Covered(8, new Group(shape) { Transform = Transform.Scale(-0.5, 1).Then(Transform.Move(10, 0)) }), 0.05); // seen in a mirror
        var closed = new Polyline((4, 4), (14, 4), (14, 14), (4, 14)) { Closed = true, Stroke = new Pen(2, Black) { Cap = cap, Join = join } };
        Assert.Equal(80 - 4 + 4 * corner, Covered(8, closed), 0.05);
    }

    [Fact]
    public void Sharp_corners_have_a_limit()
    {
        var turn = new Polyline((2, 10), (12, 10), (2, 11)) { Stroke = new Pen(1, Black) };
        var limited = Covered(8, turn);
        Assert.True(Covered(8, turn with { Stroke = turn.Stroke! with { MiterLimit = 30 } }) > limited + 2);
        Assert.Equal(limited, Covered(8, turn with { Stroke = turn.Stroke with { Join = LineJoin.Bevel } }));
        // Straight back over itself there is no corner to speak of, but a round one is half a circle.
        var back = new Polyline((2, 10), (12, 10), (2, 10));
        Assert.Equal(20, Covered(8, back with { Stroke = new Pen(2, Black) { MiterLimit = 1000 } }), 0.05);
        Assert.Equal(20 + Math.PI / 2, Covered(8, back with { Stroke = new Pen(2, Black) { Join = LineJoin.Round } }), 0.05);
    }

    [Fact]
    public void A_corner_is_as_sharp_as_the_curves_that_meet_in_it()
    {
        // Just over the limit, where the straight pieces of the curves would still have a point 4 times as long as the line is wide.
        double Corner(double limit) => Covered(4, new Shape.Path(Step.Move(20, 2.5), Step.Curve(16, 0, 14, 5, 6, 10), Step.Curve(8.1, 6.25, 10, 4, 6, 0)) { Stroke = new Pen(1, Black) { MiterLimit = limit } });
        double tip = Math.Atan2(5, 8) - Math.Atan2(3.75, 2.1), sharp = 1 / Math.Sin(Math.Abs(tip) / 2);
        Assert.True(Corner(sharp + 0.02) > Corner(sharp - 0.02) + 0.3);
    }

    [Fact]
    public void What_is_cut_away_takes_nothing_else_with_it()
    {
        // Nothing of the group is left, and there is no box around nothing.
        var gone = new Group(new Rectangle(2, 2, 4, 4) { Fill = Red }) { Clip = new Rectangle(10, 10, 4, 4) };
        foreach (var turned in new[] { gone, gone with { Transform = new Transform(0.5, 0.5, -0.5, 0.5, 9, 0) } })
        {
            Assert.Equal(25, Covered(2, turned, new Rectangle(5, 5, 5, 5) { Fill = Black }), 0.01);
            Assert.Equal(25, Covered(2, new Group(turned, new Rectangle(5, 5, 5, 5) { Fill = Black }) { Transform = Transform.Move(1, 1) }), 0.01);
        }
    }

    [Fact]
    public void Dashes_go_on_around_the_start_of_a_closed_line_and_out_of_the_drawing()
    {
        // Eight pieces with corners, of which only the one where the line starts and ends would be without its point.
        double Around(params double[] dashes) => Covered(4, new Rectangle(4, 4, 12, 12) { Stroke = new Pen(4, Black) { Dashes = dashes } });
        Assert.Equal(192, Around(1000), 0.05);
        Assert.Equal(192 - 4 * 4, Around(6, 4, 50), 0.05);
        Assert.Equal(192, Around(), 0.05);
        // A line without length is a dot where there is a dash, and nothing in a gap.
        double Dot(double start) => Covered(4, new Shape.Path(Step.Move(10, 10), Step.Close) { Stroke = new Pen(4, Black) { Cap = LineCap.Square, Dashes = [3, 5], DashStart = start } });
        Assert.Equal(16, Dot(0), 0.05);
        Assert.Equal(16, Dot(-6), 0.05);
        Assert.Equal(0, Dot(4), 0.05);
        Assert.Equal(0, Dot(-2), 0.05);
        // Longer than what is in sight.
        Assert.Equal(2 * 10, Covered(4, new Polyline((10, 10), (5000, 10)) { Stroke = new Pen(2, Black) { Dashes = [900, 100] } }), 0.05);
        Assert.Equal(2 * 10, Covered(4, new Polyline((4700, 10), (10, 10)) { Stroke = new Pen(2, Black) { Dashes = [900, 100] } }), 0.05);
    }

    [Fact]
    public void Dashes_start_where_they_are_asked_to()
    {
        double Dashed(Pen pen, params Point[] points) => Covered(8, new Polyline(points) { Stroke = pen });
        var pen = new Pen(2, Black) { Dashes = [3, 1] };
        Assert.Equal(2 * 12, Dashed(pen, (2, 10), (18, 10)), 0.05);
        var at = Paint(4, new Polyline((2, 10), (18, 10)) { Stroke = pen with { DashStart = 2 } });
        Assert.Equal([255, 0, 255, 255, 255, 0], new[] { 2.5, 3.5, 4.5, 5.5, 6.5, 7.5 }.Select(x => at(x, 10).Opacity));
        Assert.Equal(2 * 12, Dashed(pen with { DashStart = -400_002 }, (2, 10), (18, 10)), 2.1);
        Assert.Equal(2 * 8, Dashed(pen with { Dashes = [2] }, (2, 10), (18, 10)), 0.05); // one number stands for both
        Assert.Equal(4 * Math.PI, Dashed(pen with { Dashes = [0, 5], Cap = LineCap.Round }, (2, 10), (18, 10)), 0.05); // only the ends of dashes without length: dots
        // Millions of dashes that nobody sees take no time, and those that are seen stand where they would.
        var far = Paint(4, new Polyline((-7_999_998, 10), (8_000_000, 10)) { Stroke = pen });
        Assert.Equal([255, 255, 255, 0], new[] { 2.5, 3.5, 4.5, 5.5 }.Select(x => far(x, 10).Opacity));
    }

    [Fact]
    public void A_line_without_length_is_a_dot_when_its_ends_are_drawn()
    {
        double Dot(LineCap cap) => Covered(8, new Shape.Path(Step.Move(10, 10), Step.Line(10, 10)) { Stroke = new Pen(4, Black) { Cap = cap } });
        Assert.Equal(0, Dot(LineCap.Flat));
        Assert.Equal(16, Dot(LineCap.Square), 0.01);
        Assert.Equal(4 * Math.PI, Dot(LineCap.Round), 0.1);
        Assert.Equal(0, Covered(8, new Shape.Path(Step.Move(10, 10), Step.Move(12, 12)) { Stroke = new Pen(4, Black) { Cap = LineCap.Round } }));
    }

    [Fact]
    public void Colours_are_seen_through_one_by_one_or_together()
    {
        Shape left = new Rectangle(0, 0, 12, 20) { Fill = Red }, right = new Rectangle(8, 0, 12, 20) { Fill = Blue };
        var each = Paint(1, new Rectangle(0, 0, 20, 10) { Fill = Colour.White }, new Rectangle(0, 0, 12, 20) { Fill = Red with { Opacity = 0.5 } }, new Rectangle(8, 0, 12, 20) { Fill = Blue with { Opacity = 0.5 } });
        Assert.Equal((255, 127, 127, 255), each(2, 2));
        Assert.Equal((127, 64, 191, 255), each(10, 2));
        Assert.Equal((255, 0, 0, 128), each(2, 15));
        Assert.Equal((85, 0, 170, 191), each(10, 15));
        var together = Paint(1, new Rectangle(0, 0, 20, 10) { Fill = Colour.White }, new Group(left, right) { Opacity = 0.5, Clip = new Rectangle(0, 0, 18, 20) });
        Assert.Equal((127, 127, 255, 255), together(10, 2)); // the red below does not show
        Assert.Equal((0, 0, 255, 128), together(10, 15));
        Assert.Equal(0, together(19, 15).Opacity);
    }

    [Fact]
    public void Gradients_change_from_place_to_place()
    {
        var line = Paint(1, new Rectangle(0, 0, 20, 20) { Fill = new Paint.Linear(5, 0, 15, 0, new Paint.Stop(0, Red), new Paint.Stop(0.5, Blue), new Paint.Stop(0.5, Colour.White), new Paint.Stop(1, Black with { Opacity = 0 })) });
        Assert.Equal((255, 0, 0, 255), line(2, 5));
        Assert.Equal((128, 0, 128, 255), line(7, 5)); // 7.5, a quarter of the way
        Assert.Equal(230, line(9, 5).Blue);
        Assert.InRange(line(10, 5).Green, 225, 235); // the other side of a sharp edge
        Assert.Equal(0, line(17, 5).Opacity);
        var round = Paint(1, new Rectangle(0, 0, 20, 20) { Fill = new Paint.Radial(10, 10, 8, new Paint.Stop(0, Red), new Paint.Stop(1, Blue)) });
        Assert.InRange(round(10, 10).Red, 230, 240);
        Assert.Equal((0, 0, 255, 255), round(1, 1));
        Assert.Equal(round(4, 10), round(15, 9));
        var focused = Paint(1, new Rectangle(0, 0, 20, 20) { Fill = new Paint.Radial(10, 10, 8, new Paint.Stop(0, Red), new Paint.Stop(1, Blue)) { Focus = new(14.5, 10.5) } });
        Assert.Equal((255, 0, 0, 255), focused(14, 10));
        Assert.True(focused(6, 10).Red > focused(17, 10).Red); // the same way takes longer on the far side
        var outside = Paint(1, new Rectangle(0, 0, 20, 20) { Fill = new Paint.Radial(14, 10, 3, new Paint.Stop(0, Red), new Paint.Stop(1, Blue)) { Focus = new(4, 10) } });
        Assert.Equal((0, 255), (outside(2, 10).Opacity, outside(8, 10).Opacity));
    }

    [Fact]
    public void Letters_are_the_outlines_of_the_font()
    {
        // The stem and the arms of a T are straight, so the font says how much it covers.
        var font = Fonts.Liberation.Sans.Regular;
        var steps = new GlyphReader(font).Outline(font.Glyph('T'));
        double size = 12, area = 0;
        Shape.Point here = default, start = default;
        foreach (var step in steps)
        {
            var next = step.Kind == StepKind.Close ? start : step.End;
            if (step.Kind == StepKind.Move) start = step.End;
            else area += here.X * next.Y - here.Y * next.X;
            here = next;
        }
        area = Math.Abs(area) / 2 * size * size / font.UnitsPerEm / font.UnitsPerEm;
        Assert.Equal(area, Covered(16, new Label("T", 2, 15) { Style = new() { Size = size, Colour = Black } }), 0.05);
        // An accent is another glyph put into this one, and a line under the text is as thick as the font says.
        Assert.True(Covered(16, new Label("ó", 2, 15) { Style = new() { Size = size } }) > Covered(16, new Label("o", 2, 15) { Style = new() { Size = size } }) + 0.5);
        Assert.True(Covered(16, new Label("T", 2, 15) { Style = new() { Size = size, Underline = true, Strike = true } }) > area + 1);
        Assert.Empty(new GlyphReader(font).Outline(font.Glyph(' ')));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Postscript_outlines_become_the_same_shapes(bool numbered)
    {
        var font = OutlineTests.Capitals(numbered);
        var reader = new GlyphReader(font);
        for (ushort glyph = 0; glyph < font.GlyphCount; glyph++)
        {
            var steps = reader.Outline(glyph);
            var box = Outline.Around(steps, Transform.None);
            if (steps.Length == 0) continue;
            Assert.Equal(StepKind.Close, steps[^1].Kind);
            Assert.Equal(steps.Count(step => step.Kind == StepKind.Move), steps.Count(step => step.Kind == StepKind.Close));
            Assert.InRange(box.Top, font.Box.Bottom - 1, font.Box.Top + 1); // counted upwards, so the top is the bottom
            Assert.InRange(box.Bottom, font.Box.Bottom - 1, font.Box.Top + 1);
        }
    }

    [Fact]
    public void Damaged_fonts_are_refused_and_never_more()
    {
        var random = new Random(1);
        var damaged = 0;
        foreach (var file in new[] { FontTests.Liberation("LiberationSans-Regular"), OutlineTests.CapitalsFile(false), OutlineTests.CapitalsFile(true) })
        {
            // Only the outlines are spoilt, as otherwise few of the fonts would be read at all.
            var (from, length) = (0, 0);
            for (var i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(4)); i++)
                if (Encoding.ASCII.GetString(file, 12 + 16 * i, 4) is "glyf" or "CFF ") (from, length) = (BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20 + 16 * i)), BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(24 + 16 * i)));
            for (var i = 0; i < 300; i++)
            {
                var bytes = file.ToArray();
                for (var j = length / random.Next(20, 400); j >= 0; j--) bytes[from + random.Next(length)] = (byte)random.Next(256);
                if (!Font.TryLoad(bytes, out var font, out _)) continue;
                var reader = new GlyphReader(font);
                for (ushort glyph = 0; glyph < Math.Min(font.GlyphCount, 500); glyph++)
                    try
                    {
                        reader.Outline(glyph);
                    }
                    catch (DamagedFontException)
                    {
                        damaged++;
                    }
            }
        }
        Assert.True(damaged > 1000);
    }

    [Fact]
    public void Bars_are_whole_pixels()
    {
        foreach (var module in new[] { 0.3, 0.9354, 1, 2.7 })
        {
            var builder = new Builder(new() { Body = [], Font = Fonts.Liberation.Sans }, new Shaper(new() { Body = [], Font = Fonts.Liberation.Sans }, new Resources(), new(), new Effort(100, default), tagged: false), new Effort(100, default));
            var code = new Barcode("590123412345", BarcodeKind.Ean13) { ModuleWidth = module };
            var box = builder.MakeBarcode(code, 1000, new(Plain, Align.Left));
            var scene = Tracer().Trace(box);
            var (width, height) = Raster.Size(scene, box.Width, box.Height, 220 / 72.0);
            var pixels = Raster.Paint(scene, width, height, new Effort(100, default));
            var modules = box.Bars.Left + box.Bars.Modules + box.Bars.Right;
            Assert.Equal(0, width % modules);
            Assert.True(width / modules >= 4);
            var row = string.Concat(Enumerable.Range(0, width).Select(x => pixels[4 * (width * 3 + x)]).Select(shade => shade == 0 ? '1' : shade == 255 ? '0' : '?'));
            var wanted = new string('0', box.Bars.Left) + string.Concat(box.Bars.Widths.Select((wide, i) => new string(i % 2 == 0 ? '1' : '0', wide))) + new string('0', box.Bars.Right);
            Assert.Equal(string.Concat(wanted.Select(one => new string(one, width / modules))), row);
        }
    }

    [Fact]
    public void Large_drawings_have_fewer_pixels_and_too_many_shapes_are_refused()
    {
        Shape everything = new Rectangle(0, 0, 1000, 1000) { Fill = Red };
        var scene = Tracer().Trace(new Drawing(1000, 1000, everything), Plain);
        var (width, height) = Raster.Size(scene, 1000, 1000, 220 / 72.0);
        Assert.InRange((long)width * height, Raster.MostPixels * 0.99, Raster.MostPixels * 1.01);
        Shape deep = everything;
        for (var i = 0; i < 30; i++) deep = new Group(deep) { Opacity = 0.9 };
        scene = Tracer().Trace(new Drawing(1000, 1000, deep), Plain);
        (width, height) = Raster.Size(scene, 1000, 1000, 220 / 72.0);
        Assert.InRange((long)width * height, 100_000, 500_000); // thirty of them lie over one another
        Assert.Equal(4 * width * height, Raster.Paint(scene, width, height, new Effort(1000, default)).Length);
        var many = Tracer().Trace(new Drawing(1000, 1000, [.. Enumerable.Repeat(everything, 5000)]), Plain);
        Assert.Equal(DocumentRejection.TooMuchWork, Assert.Throws<RefusedException>(() => Raster.Paint(many, 2000, 2000, new Effort(100, default))).Reason);
    }

    [Fact]
    public void Random_drawings_come_out_the_same_twice_and_break_nothing()
    {
        Parallel.For(0, 400, seed =>
        {
            var random = new Random(seed);
            var drawing = new Drawing(100, 100, [.. Enumerable.Range(0, 6).Select(_ => Any(random, 3))]);
            if ((Document(drawing)).ToPdf() is PdfResult.Rejected) return;
            var scene = Tracer().Trace(drawing, Plain);
            var pixels = Raster.Paint(scene, 150, 150, new Effort(1000, default));
            Assert.Equal(pixels, Raster.Paint(scene, 150, 150, new Effort(1000, default)));
        });

        static double Number(Random random) => random.Next(12) switch { 0 => 0, 1 => 100, 2 => -random.NextDouble() * 1e7, 3 => random.NextDouble() * 1e7, _ => random.NextDouble() * 140 - 20 };

        static Paint? Ink(Random random)
        {
            var colour = new Colour((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), random.Next(3) == 0 ? random.NextDouble() : 1);
            Paint.Stop[] stops = [new(0, colour), new(random.NextDouble(), Red), new(1, Blue with { Opacity = random.NextDouble() })];
            return random.Next(5) switch
            {
                0 => null,
                1 => new Paint.Linear(Number(random), Number(random), Number(random), Number(random), stops),
                2 => new Paint.Radial(Number(random), Number(random), Math.Abs(Number(random)), stops) { Focus = random.Next(2) == 0 ? new(Number(random), Number(random)) : null },
                _ => colour,
            };
        }

        static Shape Any(Random random, int depth)
        {
            if (depth > 0 && random.Next(3) == 0)
                return new Group([.. Enumerable.Range(0, 3).Select(_ => Any(random, depth - 1))])
                {
                    Opacity = random.Next(2) == 0 ? 1 : random.NextDouble(), Clip = random.Next(2) == 0 ? null : Shaped(random) as Figure,
                    Transform = random.Next(2) == 0 ? Transform.None : new(random.NextDouble() * 4 - 2, random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() * 4 - 2, Number(random), Number(random)),
                };
            var figure = Shaped(random);
            var ink = Ink(random) ?? Black;
            return figure with
            {
                Fill = Ink(random), EvenOdd = random.Next(2) == 0,
                Stroke = random.Next(2) == 0 ? null : new Pen(random.NextDouble() * 20, ink) { Cap = (LineCap)random.Next(3), Join = (LineJoin)random.Next(3), MiterLimit = 1 + random.NextDouble() * 20, Dashes = random.Next(3) == 0 ? [random.NextDouble() * 9, random.NextDouble() * 9, 1] : [], DashStart = Number(random) / 20 },
            };
        }

        static Figure Shaped(Random random) => random.Next(5) switch
        {
            0 => new Rectangle(Number(random), Number(random), Math.Abs(Number(random)), Math.Abs(Number(random))) { CornerRadius = random.Next(2) * random.NextDouble() * 30 },
            1 => new Ellipse(Number(random), Number(random), Math.Abs(Number(random)), Math.Abs(Number(random))),
            2 => new Shape.Line(Number(random), Number(random), Number(random), Number(random)),
            3 => new Polyline([.. Enumerable.Range(0, random.Next(5)).Select(_ => new Point(Number(random), Number(random)))]) { Closed = random.Next(2) == 0 },
            _ => new Shape.Path([Step.Move(Number(random), Number(random)), .. Enumerable.Range(0, random.Next(8)).Select(_ => random.Next(4) switch
            {
                0 => Step.Close, 1 => Step.Move(Number(random), Number(random)), 2 => Step.Line(Number(random), Number(random)),
                _ => Step.Curve(Number(random), Number(random), Number(random), Number(random), Number(random), Number(random)),
            })]),
        };
    }

    private static Document Document(params Block[] body) => new() { Body = body, Font = Fonts.Liberation.Sans };
}
