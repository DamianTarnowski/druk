using System.Text;
using Druk.Fonts;
using static Druk.Shape;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Drawings made of shapes. How they look is for eng/judge.py, which compares SVG files with what another program makes of them.</summary>
public class DrawingTests
{
    private static readonly Paint Fade = new Paint.Linear(0, 0, 100, 0, new Paint.Stop(0, Colour.Black), new Paint.Stop(1, Colour.White));

    private static Drawing Logo => new(100, 50, new Rectangle(0, 0, 100, 50) { Fill = Fade, CornerRadius = 5 }, new Label("Logo", 50, 30) { Anchor = Align.Centre }, new Group(new Ellipse(20, 20, 10, 10) { Fill = Colour.Black }) { Opacity = 0.5 });

    private static int Forms(byte[] file) => new PrintedFile(file) is var read ? read.Numbers.Count(number => read.Object(number).Contains("/Subtype /Form", StringComparison.Ordinal)) : 0;

    /// <summary>The operators of the first drawing in the file.</summary>
    private static string Operators(params IReadOnlyList<Shape> shapes)
    {
        var file = Document(new Drawing(100, 100, shapes)).Read();
        var number = file.Numbers.FirstOrDefault(number => file.Object(number).Contains("/Subtype /Form", StringComparison.Ordinal));
        return number == 0 ? "" : Encoding.ASCII.GetString(file.Stream(number)).ReplaceLineEndings(" ");
    }

    [Fact]
    public void A_drawing_shown_many_times_is_in_the_file_once()
    {
        var logo = Logo;
        var once = Document(logo).Print().Bytes;
        var body = Enumerable.Range(0, 40).SelectMany(i => (Block[])[logo with { Width = 20 + i }, new Paragraph(logo.ToString()!.Length + ""), new Row(logo, "b")]).ToArray();
        var many = (Document(body) with { Page = new() { Header = logo, Footer = logo with { Height = 10, Description = "x" } } }).Print();
        Assert.True(many.Pages > 5);
        Assert.Equal(2, Forms(once));
        Assert.Equal(2, Forms(many.Bytes));
    }

    [Theory]
    [InlineData(-2, "[29 29 ] 56 d")] // an odd number of dashes comes round only after two times
    [InlineData(-60, "[29 29 ] 56 d")]
    [InlineData(-58, "[29 29 ] 0 d")]
    [InlineData(7, "[29 29 ] 7 d")]
    public void Dashes_never_start_below_zero_in_the_file(double start, string wanted) =>
        Assert.Contains(wanted, Operators(new Shape.Line(0, 0, 90, 0) { Stroke = new Pen(1, Colour.Black) { Dashes = [29], DashStart = start } }), StringComparison.Ordinal);

    [Fact]
    public void What_sets_how_much_is_seen_through_is_among_the_resources()
    {
        // The picture of an emoji sets it back to 1 in the middle of a label.
        var drawing = new Drawing(200, 40, new Label("A😀B😀", 5, 20) { Style = new() { Colour = Colour.Black with { Opacity = 0.5 }, Size = 20 } });
        var file = (Document(drawing) with { Fallback = [Noto.Emoji] }).Read();
        var forms = file.Numbers.Where(number => file.Object(number).Contains("/Subtype /Form", StringComparison.Ordinal)).ToList();
        Assert.True(forms.Count >= 2);
        var all = 0;
        foreach (var form in forms)
            foreach (System.Text.RegularExpressions.Match used in System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(file.Stream(form)), @"/(G\d+) gs"))
            {
                Assert.Matches($"/{used.Groups[1].Value}\\b", file.Object(form));
                all++;
            }
        Assert.True(all >= 2, $"{all}");
    }

    [Fact]
    public void A_point_with_square_ends_is_a_square()
    {
        var point = new Shape.Path(Step.Move(20, 30), Step.Close, Step.Move(5, 5), Step.Line(9, 5));
        Assert.Contains("19.9 30 m 20.1 30 l 5 5 m 9 5 l S", Operators(point with { Stroke = new Pen(10, Colour.Black) { Cap = LineCap.Square } }), StringComparison.Ordinal);
        Assert.Contains("20 30 m h 5 5 m 9 5 l S", Operators(point with { Stroke = new Pen(10, Colour.Black) { Cap = LineCap.Round } }), StringComparison.Ordinal);
    }

    [Fact]
    public void Words_in_a_drawing_follow_the_text_around_it()
    {
        // Another size makes another form, but only where there are words.
        var plain = new Drawing(100, 50, new Ellipse(20, 20, 10, 10) { Fill = Colour.Black });
        Block Large(Block block) => new Table(200) { Style = new() { Size = 14 }, Rows = [new(block)] };
        Assert.Equal(1, Forms(Document(plain, Large(plain)).Print().Bytes));
        Assert.Equal(4, Forms(Document(Logo, Large(Logo)).Print().Bytes));
    }

    [Fact]
    public void A_drawing_takes_the_room_it_is_given()
    {
        static double After(Drawing drawing) => (Document(drawing, "a") with { Page = new() { Width = 220, Height = 500, Margins = 10 } }).Read().Text(1)[0].Top;
        var plain = new Drawing(100, 50, new Ellipse(20, 20, 10, 10) { Fill = Colour.Black });
        var top = After(plain);
        Assert.Equal(top + 25, After(plain with { Height = 75 }), 0.01);
        Assert.Equal(top + 50, After(plain with { Width = 200 }), 0.01);
        Assert.Equal(top, After(plain with { Width = 200, Height = 50 }), 0.01);
        Assert.Equal(top + 50, After(new Drawing(1000, 500)), 0.01); // made smaller to fit
    }

    [Fact]
    public void Operators_are_as_few_as_they_can_be()
    {
        Assert.Equal("0 0 0 rg 1 2 30 40 re f ", Operators(new Rectangle(1, 2, 30, 40) { Fill = Colour.Black }));
        Assert.Equal("0 0 0 rg 1 2 3 4 re f 5 6 7 8 re f ", Operators(new Rectangle(1, 2, 3, 4) { Fill = Colour.Black }, new Rectangle(5, 6, 7, 8) { Fill = Colour.Black }));
        Assert.Equal("", Operators(new Rectangle(1, 2, 3, 4), new Shape.Line(1, 2, 3, 4), new Group(), null!, new Label("", 1, 1), new Rectangle(1, 2, 3, 0) { Fill = Colour.Black }));
        Assert.Contains("0 0 m 9 9 l 9 0 l h 0 0 m 5 5 l S", Operators(new Shape.Path(Step.Move(0, 0), Step.Line(9, 9), Step.Line(9, 0), Step.Close, Step.Close, Step.Line(5, 5)) { Stroke = new Druk.Line(1, Colour.Black) }));
        Assert.DoesNotContain(" f ", Operators(new Shape.Path(Step.Move(0, 0), Step.Line(9, 9)) { Fill = Colour.Black })); // PDF would paint a hair where there is no inside
    }

    [Theory]
    [InlineData("M10 20 30 40", "M10 20 L30 40")]
    [InlineData("m10-20.5.5 1e1z", "M10 -20.5 L10.5 -10.5 Z")]
    [InlineData("M0 0h5v5H0zl3 3", "M0 0 L5 0 L5 5 L0 5 Z M0 0 L3 3")]
    [InlineData("M0 0Q3 3 6 0T12 0", "M0 0 C2 2 4 2 6 0 C8 -2 10 -2 12 0")]
    [InlineData("M0 0C1 1 2 1 3 0s2-1 3 0", "M0 0 C1 1 2 1 3 0 C4 -1 5 -1 6 0")]
    [InlineData("M0 0A5 5 0 0110 0", "M0 0 C0 -2.761 2.239 -5 5 -5 C7.761 -5 10 -2.761 10 0")]
    [InlineData("M0 0a0 5 0 0 1 10 0", "M0 0 L10 0")]
    [InlineData("", "")]
    public void Paths_are_read_as_svg_has_them(string text, string wanted)
    {
        static string N(double number) => Math.Round(number + 0.0, 3).ToString(System.Globalization.CultureInfo.InvariantCulture) is var said && said == "-0" ? "0" : said;
        Assert.Equal(wanted, string.Join(' ', Shape.Path.Parse(text).Steps.Select(step => step.Kind switch
        {
            StepKind.Move => $"M{N(step.End.X)} {N(step.End.Y)}", StepKind.Line => $"L{N(step.End.X)} {N(step.End.Y)}", StepKind.Close => "Z",
            _ => $"C{N(step.First.X)} {N(step.First.Y)} {N(step.Second.X)} {N(step.Second.Y)} {N(step.End.X)} {N(step.End.Y)}",
        })));
    }

    [Theory]
    [InlineData("10 20")]
    [InlineData("M10")]
    [InlineData("M10 20 L")]
    [InlineData("M10 20 X5")]
    [InlineData("M0 0A5 5 0 2 1 10 0")]
    [InlineData("M1e400 0")]
    [InlineData("M٣ 0")]
    public void A_path_with_a_mistake_is_not_read(string text) => Assert.Throws<FormatException>(() => Shape.Path.Parse(text));

    [Fact]
    public void Numbers_out_of_place_are_refused()
    {
        foreach (var wrong in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e300, -1e9 })
        {
            Druk.Line line = new(1, Colour.Black);
            Shape[] shapes =
            [
                new Rectangle(wrong, 0, 5, 5) { Fill = Colour.Black }, new Rectangle(0, 0, wrong, 5) { Fill = Colour.Black }, new Rectangle(0, 0, 5, 5) { CornerRadius = wrong }, new Ellipse(5, 5, wrong, 5) { Fill = Colour.Black },
                new Shape.Line(0, wrong, 5, 5) { Stroke = line }, new Polyline((1, 1), (wrong, 3)) { Stroke = line }, new Shape.Path(Step.Move(1, 1), Step.Curve(1, 1, wrong, 1, 1, 1)) { Fill = Colour.Black }, new Label("a", wrong, 5), new Label("a", 5, 50) { MaxWidth = wrong },
                new Group(new Ellipse(5, 5, 5, 5)) { Transform = Transform.Move(wrong, 0) }, new Group(new Ellipse(5, 5, 5, 5)) { Opacity = wrong }, new Group(new Ellipse(5, 5, 5, 5)) { Clip = new Rectangle(0, 0, wrong, 5) },
                new Shape.Line(0, 0, 5, 5) { Stroke = new Pen(wrong, Colour.Black) }, new Shape.Line(0, 0, 5, 5) { Stroke = new Pen(1, Colour.Black) { Dashes = [1, wrong] } }, new Shape.Line(0, 0, 5, 5) { Stroke = new Pen(1, Colour.Black) { MiterLimit = wrong } },
                new Shape.Line(0, 0, 5, 5) { Stroke = new Pen(1, Colour.Black) { DashStart = wrong } }, new Ellipse(5, 5, 5, 5) { Fill = new Paint.Linear(0, 0, wrong, 0, ((Paint.Linear)Fade).Stops) }, new Ellipse(5, 5, 5, 5) { Fill = new Paint.Radial(0, 0, wrong, ((Paint.Linear)Fade).Stops) },
                new Ellipse(5, 5, 5, 5) { Fill = new Paint.Linear(0, 0, 5, 0, new Paint.Stop(wrong, Colour.Black)) }, new Ellipse(5, 5, 5, 5) { Fill = new Colour(0, 0, 0, wrong) },
            ];
            foreach (var shape in shapes) Assert.True(Document(new Drawing(100, 100, shape)).ToPdf() is PdfResult.Rejected { Reason: DocumentRejection.WrongNumber or DocumentRejection.TooLarge, Where: "Body[0].Shapes[0]" }, $"{wrong}: {shape}: {Document(new Drawing(100, 100, shape)).ToPdf()}");
            foreach (var drawing in new[] { new Drawing(wrong, 5), new Drawing(5, wrong), new Drawing(5, 5) { Width = wrong }, new Drawing(5, 5) { Height = wrong } })
                foreach (var around in new Block[] { drawing, new Row(new RowItem(drawing, Width.Auto), "b") }) Assert.True(Document(around).ToPdf() is PdfResult.Rejected { Reason: DocumentRejection.WrongNumber }, $"{wrong}: {drawing}: {around is Row}");
        }
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Drawing(9, 9, new Group(new Label("a", 1, 1)) { Transform = Transform.Scale(1, 0) })).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Drawing(1e6, 9, new Shape.Line(0, 0, 1e6, 0) { Stroke = new Pen(1, Colour.Black) { Dashes = [0.001] } })).Refuse());
        Assert.Equal(DocumentRejection.Misplaced, Document(new Drawing(9, 9, new Shape.Path(Step.Line(1, 1)) { Fill = Colour.Black })).Refuse());
    }

    [Fact]
    public void A_refusal_says_which_shape_it_is_about()
    {
        var refused = Assert.IsType<PdfResult.Rejected>(Document("a", new Row("b", new Drawing(100, 100, new Ellipse(5, 5, 5, 5), new Group(new Ellipse(5, 5, 5, 5), new Label("漢", 5, 50))))).ToPdf());
        Assert.Equal((DocumentRejection.MissingCharacter, "Body[1].Items[1].Shapes[1].Shapes[1]"), (refused.Reason, refused.Where));
    }

    [Fact]
    public void A_label_past_the_edge_is_refused_and_one_with_a_width_is_made_smaller()
    {
        var label = new Label("a label with many words", 50, 50) { Anchor = Align.Centre };
        var refused = Assert.IsType<PdfResult.Rejected>(Document(new Drawing(60, 60, label)).ToPdf());
        Assert.Equal(DocumentRejection.TooLarge, refused.Reason);
        Assert.Contains("edge", refused.Message, StringComparison.Ordinal);
        Document(new Drawing(100, 60, label with { MaxWidth = 60 })).Print();
        Document(new Drawing(60, 200, new Group(label with { X = 0, Y = 0 }) { Transform = Transform.Turn(90).Then(Transform.Move(30, 100)) })).Print();
        Assert.Equal(DocumentRejection.TooLarge, Document(new Drawing(60, 60, new Label("a", 0, 0))).Refuse());
        Document(new Drawing(60, 60, new Label("a", 0, 0) { Vertical = VerticalAlign.Top }, new Label("a", 60, 57) { Anchor = Align.Right })).Print();
    }

    [Fact]
    public void Shapes_that_stand_for_very_many_are_refused_quickly()
    {
        Shape twice = new Ellipse(5, 5, 5, 5) { Fill = Colour.Black }, deep = twice;
        for (var i = 0; i < 60; i++) twice = new Group(twice, twice) { Opacity = 0.9 };
        for (var i = 0; i < 1000; i++) deep = new Group(deep);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(DocumentRejection.TooMuchWork, Document(new Drawing(9, 9, twice)).Refuse(new() { MaxPages = 100 }));
        Assert.Equal(DocumentRejection.Misplaced, Document(new Drawing(9, 9, deep)).Refuse());
        Assert.True(clock.Elapsed < Patience(60), clock.Elapsed.ToString()); // Half a second on a free machine.
        Shape nested = new Ellipse(5, 5, 5, 5) { Fill = Colour.Black };
        for (var i = 0; i < 60; i++) nested = new Group(nested) { Transform = Transform.Move(0.1, 0) };
        Document(new Drawing(9, 9, nested)).Print();
    }

    [Fact]
    public void Random_drawings_print_or_are_refused_and_never_disturb_the_page()
    {
        var printed = 0;
        Parallel.For(0, 1500, seed =>
        {
            var random = new Random(seed);
            if (Document("before", new Drawing(random.Next(1, 300), random.Next(1, 300), [.. Enumerable.Range(0, random.Next(5)).Select(_ => Any(random, 0))]), "after").ToPdf() is not PdfResult.Done done) return;
            var file = new PrintedFile(done.Bytes);
            Assert.Equal(["before", "after"], Enumerable.Range(1, done.Pages).SelectMany(file.Lines));
            foreach (var number in file.Numbers.Where(number => file.Object(number).Contains("/Subtype /Form", StringComparison.Ordinal)))
            {
                var words = Encoding.Latin1.GetString(file.Stream(number)).Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(words.Count(word => word == "q"), words.Count(word => word == "Q"));
                var (deep, most) = (0, 0);
                foreach (var word in words) most = Math.Max(most, deep += word == "q" ? 1 : word == "Q" ? -1 : 0);
                Assert.InRange(most, 0, 27);
            }
            Interlocked.Increment(ref printed);
        });
        Assert.InRange(printed, 500, 1499);
    }

    internal static Shape Any(Random random, int depth)
    {
        double Number() => random.Next(60) switch { 0 => 1e6, 1 => -1e6, 2 => 1e-9, _ => random.NextDouble() * 200 - 20 };
        Colour Tint() => new((byte)random.Next(256), (byte)random.Next(256), 9, random.Next(3) == 0 ? random.NextDouble() : 1);
        Transform Moved() => random.Next(4) switch { 0 => Transform.Turn(Number(), Number(), Number()), 1 => Transform.Scale(random.NextDouble() + 0.1, random.NextDouble() - 0.6), 2 => new(1, Number() / 100, Number() / 100, 1, 0, 0), _ => Transform.Move(Number(), Number()) };
        Paint.Stop[] Stops() => [.. Enumerable.Range(0, random.Next(5)).Select(_ => Math.Round(random.NextDouble(), 1)).Order().Select(at => new Paint.Stop(at, Tint()))];
        Paint? Look() => random.Next(5) switch { 0 => null, 1 => new Paint.Linear(Number(), Number(), Number(), Number(), Stops()) { Transform = random.Next(2) == 0 ? Moved() : Transform.None }, 2 => new Paint.Radial(Number(), Number(), Math.Abs(Number()), Stops()) { Focus = random.Next(2) == 0 ? new(Number(), Number()) : null }, _ => Tint() };
        Figure Outline() => random.Next(6) switch
        {
            0 => new Rectangle(Number(), Number(), Math.Abs(Number()), Math.Abs(Number())) { CornerRadius = random.Next(9) },
            1 => new Ellipse(Number(), Number(), Math.Abs(Number()), Math.Abs(Number())),
            2 => new Shape.Line(Number(), Number(), Number(), Number()),
            3 => new Polyline([.. Enumerable.Range(0, random.Next(5)).Select(_ => new Point(Number(), Number()))]) { Closed = random.Next(2) == 0 },
            _ => new Shape.Path([Step.Move(Number(), Number()), .. Enumerable.Range(0, random.Next(6)).Select(_ => random.Next(4) switch { 0 => Step.Close, 1 => Step.Move(Number(), Number()), 2 => Step.Line(Number(), Number()), _ => Step.Curve(Number(), Number(), Number(), Number(), Number(), Number()) })]),
        };
        return random.Next(depth > 40 ? 4 : 9) switch
        {
            0 => new Label("word", Number() / 2 + 20, Number() / 2 + 20) { Anchor = (Align)random.Next(4), Vertical = (VerticalAlign)random.Next(3), MaxWidth = random.Next(2) == 0 ? 20 : null },
            < 6 => Outline() with { Fill = Look(), EvenOdd = random.Next(2) == 0, Stroke = random.Next(2) == 0 || Look() is not { } look ? null : new Pen(random.Next(5), look) { Dashes = random.Next(3) == 0 ? [5, 0, 3] : [], Cap = (LineCap)random.Next(3), Join = (LineJoin)random.Next(3) } },
            _ => new Group([.. Enumerable.Range(0, random.Next(1, 3)).Select(_ => Any(random, depth + 1))]) { Transform = random.Next(2) == 0 ? Moved() : Transform.None, Opacity = random.Next(3) == 0 ? random.NextDouble() : 1, Clip = random.Next(4) == 0 ? Outline() : null },
        };
    }

    [Fact]
    public void Transforms_do_what_they_say()
    {
        static void Same(Point wanted, Point got) => Assert.True(Math.Abs(wanted.X - got.X) < 1e-6 && Math.Abs(wanted.Y - got.Y) < 1e-6, $"{wanted} {got}");
        Same((0, -1), Transform.Turn(90).Of((1, 0))); // against the clock, and up is less
        Same((5, 5), Transform.Turn(37, 5, 5).Of((5, 5)));
        Same((12, 3), Transform.Scale(2).Then(Transform.Move(10, 1)).Of((1, 1)));
        var some = Transform.Turn(20).Then(Transform.Scale(2, -3)).Then(Transform.Move(1, 2));
        Same((7, 8), some.Back().Of(some.Of((7, 8))));
    }
}
