using System.Globalization;
using Druk.Charts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Charts, and blocks that draw themselves.</summary>
public class ChartTests
{
    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>What a chart draws in so much room.</summary>
    private static Drawing Draw(Canvas canvas, double width = 400)
    {
        Drawing? drawn = null;
        var result = Document(new Peek(canvas, (drawing, _) => drawn = drawing) { Width = width }) with { Page = new() { Width = width + 20, Height = 3000, Margins = 10 }, Language = "pl" };
        return result.ToPdf() is PdfResult.Rejected refused ? throw new InvalidOperationException($"{refused.Reason}: {refused.Message}") : drawn!;
    }

    private sealed record Peek(Canvas Inside, Action<Drawing, CanvasSpace> Tell) : Canvas
    {
        protected internal override Drawing Draw(CanvasSpace space)
        {
            var drawing = Inside.Draw(space);
            Tell(drawing, space);
            return drawing;
        }
    }

    private static (DocumentRejection Reason, string Message) Refuse(Canvas canvas, double width = 400)
    {
        var refused = Assert.IsType<PdfResult.Rejected>((Document(canvas) with { Page = new() { Width = width + 20, Height = 3000, Margins = 10 } }).ToPdf());
        Assert.Equal("Body[0]", refused.Where);
        return (refused.Reason, refused.Message);
    }

    /// <summary>The box around every bar, in the order in which they were drawn.</summary>
    private static List<(double Left, double Top, double Right, double Bottom)> Bars(Drawing drawing) => [.. drawing.Shapes.OfType<Shape.Path>().Select(path =>
    {
        var places = path.Steps.Where(step => step.Kind != StepKind.Close).Select(step => step.End).ToArray();
        return (places.Min(at => at.X), places.Min(at => at.Y), places.Max(at => at.X), places.Max(at => at.Y));
    })];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bars_are_as_long_as_their_values(bool sideways)
    {
        double[] values = [312, 298, -41.5, 356, 0.5, 287];
        var bars = Bars(Draw(new Chart(Months[..6], new Bars("a", values)) { Sideways = sideways, Height = 200 }));
        Assert.Equal(6, bars.Count);
        var unit = Length(3) / 356;
        for (var i = 0; i < 6; i++) Assert.Equal(Math.Abs(values[i]) * unit, Length(i), 0.001);
        // All of them stand on one line, the negative one on its other side.
        if (sideways) Assert.All([0, 1, 3, 5], i => Assert.Equal(bars[2].Right, bars[i].Left, 0.001));
        else Assert.All([0, 1, 3, 5], i => Assert.Equal(bars[2].Top, bars[i].Bottom, 0.001));

        double Length(int i) => sideways ? bars[i].Right - bars[i].Left : bars[i].Bottom - bars[i].Top;
    }

    [Fact]
    public void Bars_on_one_another_are_as_high_as_the_sum()
    {
        var bars = Bars(Draw(new Chart(["a", "b"], new Bars("x", [100, 50]), new Bars("y", [40, -30]), new Bars("z", [60, 20])) { Stacked = true, Height = 300 }));
        double High(IEnumerable<(double Left, double Top, double Right, double Bottom)> some) => some.Max(bar => bar.Bottom) - some.Min(bar => bar.Top);
        Assert.Equal(6, bars.Count);
        Assert.Equal(2, High(bars[..3]) / High(bars[3..]), 0.001); // 200 to 70 and 30 below
        Assert.All(bars[..3], bar => Assert.Equal(bars[0].Left, bar.Left, 0.001));
    }

    [Fact]
    public void Lines_go_through_their_values_and_break_where_there_is_none()
    {
        double[] values = [5, 7, double.NaN, 9, 11, 8, double.NaN, 6, double.NaN];
        var drawing = Draw(new Chart(Months[..9], new Trend("t", values)) { Axis = new() { From = 0, To = 20 } });
        var lines = drawing.Shapes.OfType<Shape.Polyline>().ToArray();
        Assert.Equal([2, 3], lines.Select(line => line.Points.Count));
        var points = lines.SelectMany(line => line.Points).ToArray();
        var ticks = drawing.Shapes.OfType<Shape.Line>().Where(line => line.Y1 == line.Y2).Select(line => line.Y1).ToArray();
        double top = ticks.Min(), bottom = ticks.Max();
        Assert.Equal([5, 7, 9, 11, 8], points.Select(point => Math.Round((bottom - point.Y) / (bottom - top) * 20, 6)));
        Assert.Equal("t: Jan 5, Feb 7, Apr 9, May 11, Jun 8, Aug 6", drawing.Description);
    }

    [Theory]
    [InlineData(0, 447, 5, true, "0 100 200 300 400 500")]
    [InlineData(0, 9.2, 4, false, "0 2.5 5 7.5 10")]
    [InlineData(0, 3, 6, true, "0 1 2 3")]
    [InlineData(0.012, 0.034, 5, false, "0.01 0.015 0.02 0.025 0.03 0.035")]
    [InlineData(-9, 6, 4, true, "-10 -5 0 5 10")]
    [InlineData(5, 5, 5, true, "0 1 2 3 4 5")]
    [InlineData(0, 0, 5, true, "0 1")]
    [InlineData(0, 26400000, 6, true, "0 5000000 10000000 15000000 20000000 25000000 30000000")]
    public void An_axis_ends_on_round_numbers(double low, double high, int parts, bool whole, string ticks) =>
        Assert.Equal(ticks, string.Join(' ', Scale.Make(low, high, new(), parts, whole).Ticks.Select(tick => tick.ToString(CultureInfo.InvariantCulture))));

    [Fact]
    public void Any_axis_holds_its_values_and_has_few_numbers()
    {
        var random = new Random(3);
        for (var i = 0; i < 20_000; i++)
        {
            double one = (random.NextDouble() - 0.3) * Math.Pow(10, random.Next(-6, 15)), other = random.Next(4) == 0 ? 0 : one * (random.NextDouble() * 3 - 1);
            var (low, high, parts) = (Math.Min(one, other), Math.Max(one, other), random.Next(1, 9));
            var scale = Scale.Make(low, high, new(), parts, false);
            var slack = 1e-8 * Math.Max(Math.Abs(low), Math.Abs(high)) + 1e-9;
            Assert.True(scale.From <= low + slack && scale.To >= high - slack && scale.Ticks.Length >= 2 && scale.Ticks.Length <= parts + 2, $"{low} {high} {parts}: {string.Join(' ', scale.Ticks)}");
        }
    }

    [Theory]
    [InlineData(1234.5, 1, "pl", true, "1 234,5")]
    [InlineData(1234.5, 2, "en-GB", false, "1234.50")]
    [InlineData(-0.04, 1, null, false, "0.0")]
    [InlineData(-1234567, 0, "de", true, "\u22121 234 567")]
    public void Numbers_look_as_the_language_has_them(double value, int places, string? language, bool grouped, string text) =>
        Assert.Equal(text, Scale.Write(value, places, language, grouped).Replace('\u00A0', ' '));

    [Fact]
    public void Percentages_make_a_hundred()
    {
        Assert.Equal(["34%", "33%", "33%"], Shares.Percents([33.3333, 33.3333, 33.3333]));
        Assert.Equal(["60%", "<1%", "40%"], Shares.Percents([60, 0.3, 39.7]));
        var random = new Random(9);
        for (var i = 0; i < 2000; i++)
        {
            var parts = Enumerable.Range(0, random.Next(1, 9)).Select(_ => random.NextDouble()).ToArray();
            var sum = parts.Sum();
            Assert.Equal(100, Shares.Percents([.. parts.Select(part => part / sum * 100)]).Sum(text => text == "<1%" ? 0 : int.Parse(text[..^1], CultureInfo.InvariantCulture)));
        }
    }

    [Fact]
    public void What_cannot_be_read_is_refused_with_what_would_help()
    {
        string Why(Canvas canvas, double width = 400) => Refuse(canvas, width) is var (reason, message) && reason == DocumentRejection.CannotDraw ? message : throw new InvalidOperationException($"{reason}: {message}");
        Bars three = new("a", [1, 2, 3]);
        string[] abc = ["a", "b", "c"];
        Assert.Contains("nothing to show", Why(new Chart([], new Bars("a", []))));
        Assert.Contains("has 3 numbers, and the chart has 2 names", Why(new Chart(["a", "b"], three)));
        Assert.Contains("bars start at zero", Why(new Chart(abc, three) { Axis = new() { From = 1 } }));
        Assert.Contains("would be missing", Why(new Chart(abc, three) { Axis = new() { To = 2 } }));
        Assert.Contains("is a line", Why(new Chart(abc, new Trend("t", [1, 2, 3])) { Sideways = true }));
        Assert.Contains("colours", Why(new Chart(abc, [.. Enumerable.Range(0, 9).Select(i => new Trend($"t{i}", [1, 2, 3]))])));
        Assert.Contains("Sideways", Why(new Chart(["Department of long names", "Another department", "c"], three), 120));
        Assert.Contains("over 100 numbers", Why(new Chart(abc, three) { Axis = new() { Step = 0.001 } }));
        Assert.Contains("twice", Why(new Chart(abc, three, three)));
        Assert.Contains("never less than nothing", Why(new Shares(new("a", 5), new("b", -1))));
        Assert.Contains("nothing to divide", Why(new Shares(new Part("a", 0))));
        Assert.Contains("Leave its Height out", Why(new Chart(Months, new Bars("a", new double[12])) { Sideways = true, Height = 60 }));
        foreach (var wrong in new[] { double.PositiveInfinity, double.NegativeInfinity, 1e16, -1e300 })
        {
            Why(new Chart(["a"], new Bars("a", [wrong])));
            Why(new Chart(["a"], new Trend("a", [1])) { Limits = [new("l", wrong)] });
            Why(new Shares(new Part("a", wrong)));
            Why(new Sparkline([wrong, 1]));
        }
    }

    [Fact]
    public void Axes_that_were_asked_for_have_numbers_on_them()
    {
        static string[] Said(Chart chart) => [.. Draw(chart).Shapes.OfType<Shape.Label>().Select(label => label.Text)];
        // Two values alike, and an axis that ends at them.
        Assert.Contains("100", Said(new Chart(["a", "b"], new Trend("t", [100, 100])) { Axis = new() { To = 100 }, Labels = Labels.None }));
        Assert.Contains("99", Said(new Chart(["a", "b"], new Trend("t", [99, 99])) { Axis = new() { To = 99 } }));
        // An axis that starts below all values, but not at zero, and its mirror.
        Said(new Chart(["a", "b", "c"], new Trend("t", [10, 20, 30])) { Axis = new() { From = 5 } });
        Said(new Chart(["a", "b", "c"], new Trend("t", [-30, -20, -10]) { Filled = true }) { Axis = new() { To = -5 } });
        // Between such ends, a number is found even where the usual step would jump over.
        Assert.Contains("1,6", Said(new Chart(["a", "b"], new Trend("t", [1.3, 1.7])) { Axis = new() { From = 1.2, To = 1.8 }, Height = 40, Labels = Labels.None }));
        Assert.Equal(DocumentRejection.CannotDraw, Document(new Chart(["a", "b"], new Trend("t", [1.2, 1.8])) { Axis = new() { From = 1.1, To = 1.9, Step = 5 } }).Refuse());
        Assert.Contains("0,000002", Said(new Chart(["a", "b"], new Trend("t", [0, 0.000005])) { Axis = new() { Step = 1e-6 } }));
    }

    [Fact]
    public void Values_stand_over_their_own_bars()
    {
        // On a wide chart the bars are as thick as they may be, and close together.
        var labels = Draw(new Chart(["a", "b"], new Bars("x", [100, 120]) { BelowZero = Colour.Black }, new Bars("y", [110, -140])) { Labels = Labels.All, Axis = new() { Hidden = true } }).Shapes.OfType<Shape.Label>();
        var values = new[] { "100", "110", "120", "\u2212140" }.Select(text => labels.Single(label => label.Text == text).X).ToArray();
        Assert.Equal((19, 19), (Math.Round(values[1] - values[0], 1), Math.Round(values[3] - values[2], 1)));
        // A stack with bars on both sides of zero has a sum on each.
        var stack = Draw(new Chart(["a"], new Bars("x", [100]), new Bars("y", [-80]), new Bars("z", [7])) { Stacked = true, Labels = Labels.All, Axis = new() { Hidden = true } }).Shapes.OfType<Shape.Label>().Select(label => label.Text).ToArray();
        Assert.Contains("107", stack);
        Assert.Contains("\u221280", stack);
    }

    [Fact]
    public void What_a_program_leaves_out_is_as_usual()
    {
        var chart = new Chart(["a", null!], new Bars("x", [1, 2])) { Look = new() { Small = null!, Value = null!, Colours = null! }, Axis = null!, Limits = null! };
        Document(chart, chart with { Look = null! }, new Shares(new Part("a", 1), new(null!, 2)) { Look = null!, Middle = "a\nb" }, new Sparkline([100, double.NaN, 10, 20]) { LineWidth = 4 }).Print();
        Assert.Equal(DocumentRejection.CannotDraw, Document(new Chart(["a"], new Bars("x", [1]) { Highlight = 1 })).Refuse());
        Assert.Equal(DocumentRejection.CannotDraw, Document(new Shares(new Part("a", 1)) { Size = 40, Middle = "far too many words for a small ring" }).Refuse());
    }

    [Fact]
    public void Any_chart_ends_in_a_file_or_a_refusal()
    {
        int drawn = 0, refused = 0;
        Parallel.For(0, 4000, seed =>
        {
            var random = new Random(seed);
            var names = random.Next(1, random.Next(4) == 0 ? 60 : 13);
            double size = Math.Pow(10, random.Next(-5, 12));
            double[] Some() => [.. Enumerable.Range(0, names).Select(_ => random.Next(12) == 0 ? double.NaN : random.Next(9) == 0 ? 0 : Math.Round((random.NextDouble() - (seed % 3 == 0 ? 0.4 : 0)) * size, random.Next(0, 6)))];
            var sideways = random.Next(4) == 0;
            var series = Enumerable.Range(0, random.Next(1, 5)).Select(i => sideways || random.Next(2) == 0 ? (Series)new Bars($"bars {i}", Some()) { Highlight = random.Next(4) == 0 ? random.Next(names) : null } : new Trend($"line {i}", Some()) { Filled = random.Next(3) == 0, Dashed = random.Next(3) == 0 }).ToArray();
            Canvas canvas = random.Next(8) switch
            {
                0 => new Shares([.. Enumerable.Range(0, random.Next(1, 9)).Select(i => new Part($"part {i}", Math.Round(random.NextDouble() * size, 4)))]) { Size = random.Next(20, 150), OnlyPercent = random.Next(2) == 0, Middle = random.Next(2) == 0 ? "all" : null },
                1 => new Sparkline(Some()) { Width = random.Next(5, 60) },
                _ => new Chart([.. Enumerable.Range(0, names).Select(i => string.Concat(Enumerable.Repeat("name ", random.Next(1, 4))) + i)], series)
                {
                    Height = random.Next(2) == 0 ? random.Next(30, 300) : null, Sideways = sideways, Stacked = random.Next(3) == 0, Labels = (Labels)random.Next(3),
                    Limits = [.. Enumerable.Range(0, random.Next(0, 3)).Select(i => new Limit($"limit {i}", Math.Round(random.NextDouble() * size, 3)))],
                    Axis = new() { Hidden = random.Next(4) == 0 },
                },
            };
            var width = random.Next(60, 600);
            string? touching = null;
            var result = (Document(new Peek(canvas, (drawing, space) => touching = Touching(drawing, space)) { Width = canvas.Width }) with { Page = new() { Width = width + 20, Height = 6000, Margins = 10 }, Title = "t", Language = "en" }).ToPdf(new() { Accessible = true });
            // Nothing may stick out: that would be another refusal than the one a chart gives.
            if (result is PdfResult.Rejected rejected)
            {
                Assert.True(rejected.Reason == DocumentRejection.CannotDraw, $"seed {seed}: {rejected.Reason}: {rejected.Message}");
                Interlocked.Increment(ref refused);
                return;
            }
            Assert.True(touching is null, $"seed {seed}: {touching}");
            Interlocked.Increment(ref drawn);
            var file = new PrintedFile(((PdfResult.Done)result).Bytes);
            Assert.Equal(1, file.Structure().All.Count(element => element.Kind == "Figure") + (canvas is Sparkline line && line.Values.All(double.IsNaN) ? 1 : 0));
        });
        Assert.True(drawn > 2000 && refused > 50, $"{drawn} drawn, {refused} refused");
    }

    /// <summary>Two words that lie on one another, if there are any.</summary>
    private static string? Touching(Drawing drawing, CanvasSpace space)
    {
        var boxes = drawing.Shapes.OfType<Shape.Label>().Select(label =>
        {
            double wide = space.Measure(label.Text, label.Style), high = space.CapHeight(label.Style);
            var left = label.X - label.Anchor switch { Align.Centre => wide / 2, Align.Right => wide, _ => 0 };
            var bottom = label.Y + label.Vertical switch { VerticalAlign.Top => high, VerticalAlign.Middle => high / 2, _ => 0 };
            return (label.Text, Left: left, Top: bottom - high, Right: left + wide, Bottom: bottom);
        }).ToArray();
        for (var i = 0; i < boxes.Length; i++)
            for (var j = 0; j < i; j++)
                if (boxes[i].Left < boxes[j].Right - 0.01 && boxes[j].Left < boxes[i].Right - 0.01 && boxes[i].Top < boxes[j].Bottom - 0.01 && boxes[j].Top < boxes[i].Bottom - 0.01) return $"{boxes[j]} and {boxes[i]}";
        return null;
    }

    [Fact]
    public void A_block_may_draw_itself()
    {
        var seen = new List<double>();
        var plate = new Plate(space =>
        {
            seen.Add(space.Width);
            Assert.Equal(("pl", 10.0), (space.Language, space.Style.Size));
            var wide = space.Measure("Room 7", TextStyle.Strong);
            return new(space.Width, 20, new Shape.Rectangle(0, 0, wide + 8, 20) { Fill = Colour.Grey(200) }, new Shape.Label("Room 7", 4, 10) { Style = TextStyle.Strong, Vertical = VerticalAlign.Middle });
        });
        var document = Document(new Row(new RowItem(plate, 120), "beside")) with { Language = "pl", Style = new() { Size = 10 } };
        var file = document.Read();
        Assert.Single(file.Numbers, number => file.Object(number).Contains("/Subtype /Form", StringComparison.Ordinal) && System.Text.Encoding.ASCII.GetString(file.Stream(number)).Contains("BT ", StringComparison.Ordinal));
        Assert.All(seen, width => Assert.Equal(120, width));
        Assert.Equal((DocumentRejection.CannotDraw, "The plate is empty."), (Document(new Plate(space => throw space.Refuse("The plate is empty."))).ToPdf() is PdfResult.Rejected refused ? (refused.Reason, refused.Message) : default));
        Assert.Equal(DocumentRejection.CannotDraw, Document(new Plate(_ => null!)).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, Document(new Plate(space => new(space.Width, 5)) { Width = 5000 }).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Plate(space => new(space.Width, 5)) { Width = double.NaN }).Refuse());
        // Without words for those who cannot see it, a tagged file is refused; the words may come from the block or from the drawing.
        Assert.Equal(DocumentRejection.NotAccessible, (Document(plate) with { Title = "t", Language = "pl", Style = new() { Size = 10 } }).ToPdf(new() { Accessible = true }) is PdfResult.Rejected silent ? silent.Reason : default);
        Assert.IsType<PdfResult.Done>((Document(plate with { Description = "Room 7" }) with { Title = "t", Language = "pl", Style = new() { Size = 10 } }).ToPdf(new() { Accessible = true }));
    }

    private sealed record Plate(Func<CanvasSpace, Drawing> Make) : Canvas
    {
        protected internal override Drawing Draw(CanvasSpace space) => Make(space);
    }
}
