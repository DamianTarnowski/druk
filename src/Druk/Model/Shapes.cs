using Druk.Pdf;

namespace Druk;

/// <summary>Something on the canvas of a <see cref="Drawing"/>. Places are counted from the top left corner: X across and Y down.</summary>
public abstract record Shape
{
    private protected Shape() { }

    /// <summary>A place on the canvas. A pair of numbers works as one too: <c>(10, 20)</c>.</summary>
    /// <param name="X">How far across.</param>
    /// <param name="Y">How far down.</param>
    public readonly record struct Point(double X, double Y)
    {
        /// <summary>A pair of numbers as a place.</summary>
        public static implicit operator Point((double X, double Y) place) => new(place.X, place.Y);
    }

    /// <summary>A shape with an inside and an edge. With neither <see cref="Fill"/> nor <see cref="Stroke"/> it cannot be seen.</summary>
    public abstract record Figure : Shape
    {
        private protected Figure() { }

        /// <summary>What it is filled with: a colour or a gradient.</summary>
        public Paint? Fill { get; init; }

        /// <summary>
        /// Whether a place surrounded twice counts as outside, so that a ring can be made of two circles. Otherwise the inside of a ring is empty only when
        /// its two edges run in opposite directions.
        /// </summary>
        public bool EvenOdd { get; init; }

        /// <summary>The line along its edge, half of it inside and half outside.</summary>
        public Pen? Stroke { get; init; }
    }

    /// <summary>A rectangle.</summary>
    /// <param name="X">Its left edge.</param>
    /// <param name="Y">Its top edge.</param>
    /// <param name="Width">Its width.</param>
    /// <param name="Height">Its height.</param>
    public sealed record Rectangle(double X, double Y, double Width, double Height) : Figure
    {
        /// <summary>Radius of rounded corners.</summary>
        public double CornerRadius { get; init; }
    }

    /// <summary>An ellipse, or a circle when both radii are the same.</summary>
    /// <param name="X">Its centre.</param>
    /// <param name="Y">Its centre.</param>
    /// <param name="RadiusX">Half of its width.</param>
    /// <param name="RadiusY">Half of its height.</param>
    public sealed record Ellipse(double X, double Y, double RadiusX, double RadiusY) : Figure
    {
        /// <summary>A circle.</summary>
        public Ellipse(double x, double y, double radius) : this(x, y, radius, radius) { }
    }

    /// <summary>A straight line. It is seen only with a <see cref="Figure.Stroke"/>.</summary>
    /// <param name="X1">Where it starts.</param>
    /// <param name="Y1">Where it starts.</param>
    /// <param name="X2">Where it ends.</param>
    /// <param name="Y2">Where it ends.</param>
    public sealed record Line(double X1, double Y1, double X2, double Y2) : Figure;

    /// <summary>Straight lines from one place to the next.</summary>
    public sealed record Polyline : Figure
    {
        /// <summary>Joins places with straight lines.</summary>
        public Polyline(params IReadOnlyList<Point> points)
        {
            Points = Fixed<Point>.Of(points);
        }

        /// <summary>The places.</summary>
        public IReadOnlyList<Point> Points { get; }

        /// <summary>Whether a line leads from the last place back to the first.</summary>
        public bool Closed { get; init; }
    }

    /// <summary>An outline of any shape, made of straight lines and curves.</summary>
    public sealed record Path : Figure
    {
        /// <summary>Puts an outline together. It has to start with a <see cref="Step.Move"/>.</summary>
        public Path(params IReadOnlyList<Step> steps)
        {
            Steps = Fixed<Step>.Of(steps);
        }

        /// <summary>The pieces, one after another.</summary>
        public IReadOnlyList<Step> Steps { get; }

        /// <summary>An outline written as in the <c>d</c> attribute of an SVG file: <c>M 0 0 h 10 v 10 z</c>.</summary>
        /// <exception cref="FormatException">The text is not such an outline.</exception>
        public static Path Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            return Vector.PathText.TryRead(text, 1_000_000, out var steps) ? new(steps) : throw new FormatException("The text is not an outline as in SVG, or it has over a million pieces.");
        }
    }

    /// <summary>A piece of a <see cref="Path"/>.</summary>
    public readonly record struct Step
    {
        internal Step(StepKind kind, Point first, Point second, Point end) => (Kind, First, Second, End) = (kind, first, second, end);

        internal StepKind Kind { get; }

        internal Point First { get; }

        internal Point Second { get; }

        internal Point End { get; }

        /// <summary>Lifts the pen and goes to a place.</summary>
        public static Step Move(double x, double y) => new(StepKind.Move, default, default, new(x, y));

        /// <summary>A straight line to a place.</summary>
        public static Step Line(double x, double y) => new(StepKind.Line, default, default, new(x, y));

        /// <summary>A Bézier curve to a place. It leaves in the direction of the first point and arrives from that of the second.</summary>
        public static Step Curve(double x1, double y1, double x2, double y2, double x, double y) => new(StepKind.Curve, new(x1, y1), new(x2, y2), new(x, y));

        /// <summary>A straight line back to the last <see cref="Move"/>, joined there.</summary>
        public static Step Close => new(StepKind.Close, default, default, default);
    }

    /// <summary>
    /// A few words in one line. They are kerned, look in the <see cref="Document.Fallback"/> fonts and are refused when a character is missing, like any other
    /// text. To turn them, put them in a <see cref="Group"/>.
    /// </summary>
    /// <param name="Text">What it says.</param>
    /// <param name="X">Where it stands across: see <see cref="Anchor"/>.</param>
    /// <param name="Y">Where it stands down: see <see cref="Vertical"/>.</param>
    public sealed record Label(string Text, double X, double Y) : Shape
    {
        /// <summary>What differs from the text around the drawing.</summary>
        public TextStyle? Style { get; init; }

        /// <summary>Which part of the text stands at <see cref="X"/>: its start, its middle or its end.</summary>
        public Align Anchor { get; init; }

        /// <summary>What stands at <see cref="Y"/>: the top of capital letters, their middle, or, unless set, the line they stand on.</summary>
        public VerticalAlign Vertical { get; init; } = VerticalAlign.Bottom;

        /// <summary>The most room it may take across. Longer text is set in smaller letters.</summary>
        public double? MaxWidth { get; init; }
    }

    /// <summary>
    /// The words of an SVG file. Each of them stands where the one before ends, so nobody knows its place before it is known how wide the letters are in the font of the
    /// document: see <see cref="Layout.WordPlaces"/>.
    /// </summary>
    /// <param name="Parts">The words, one look after another.</param>
    internal sealed record Words(Fixed<WordPart> Parts) : Shape;

    /// <summary>Some of the <see cref="Words"/>.</summary>
    /// <param name="Text">What they say, spaces at both ends included.</param>
    /// <param name="Style">How they look.</param>
    internal sealed record WordPart(string Text, TextStyle Style)
    {
        /// <summary>Where they stand across. Without it, and without <see cref="Y"/>, they go on after the ones before.</summary>
        public double? X { get; init; }

        /// <summary>Where they stand down.</summary>
        public double? Y { get; init; }

        /// <summary>How far they move on across.</summary>
        public double Right { get; init; }

        /// <summary>How far they move on down, and all that follow with them.</summary>
        public double Down { get; init; }

        /// <summary>How far they alone are lifted.</summary>
        public double Rise { get; init; }

        /// <summary>Which part of all that go on from this one stands at <see cref="X"/>.</summary>
        public Align Anchor { get; init; }

        /// <summary>What stands at <see cref="Y"/>.</summary>
        public WordLine Line { get; init; }

        /// <summary>How long they have to be: the letters are moved apart or together.</summary>
        public double? Length { get; init; }

        /// <summary>Whether they only take up room.</summary>
        public bool Hidden { get; init; }

        /// <summary>The line around every letter.</summary>
        public Pen? Edge { get; init; }

        /// <summary>Whether the letters cover the inner half of that line.</summary>
        public bool EdgeUnder { get; init; }
    }

    /// <summary>The lines of a font that <see cref="Words"/> may stand by.</summary>
    internal enum WordLine : byte
    {
        /// <summary>The one that letters stand on.</summary>
        Foot,

        /// <summary>Half way up a small letter.</summary>
        Middle,

        /// <summary>Half way between the top and the bottom of the font.</summary>
        Centre,

        /// <summary>Half way up to the top of the font.</summary>
        Mathematical,

        /// <summary>The one that letters of some Indian scripts hang from.</summary>
        Hanging,

        /// <summary>The top of the font.</summary>
        Top,

        /// <summary>The bottom of the font.</summary>
        Bottom,
    }

    /// <summary>
    /// Glyphs of a font that somebody has chosen and placed already, as a formula does with its letters and with signs that no character stands for, such as a large
    /// root. In a file they are text all the same: every glyph says which characters it means. Whoever makes them sees to it that they do not leave the canvas.
    /// </summary>
    /// <param name="Font">The font.</param>
    /// <param name="Size">Its size.</param>
    /// <param name="Colour">The colour.</param>
    /// <param name="X">Where the first one stands.</param>
    /// <param name="Y">The line they stand on.</param>
    /// <param name="Glyphs">The glyphs, one after another.</param>
    internal sealed record Signs(Font Font, double Size, Colour Colour, double X, double Y, Fixed<Sign> Glyphs) : Shape;

    /// <summary>One of <see cref="Signs"/>.</summary>
    /// <param name="Glyph">Its number in the font.</param>
    /// <param name="Means">The characters it stands for, at least one.</param>
    /// <param name="Advance">How far from it the next one stands.</param>
    internal readonly record struct Sign(ushort Glyph, string Means, double Advance);

    /// <summary>Shapes that are moved, turned, cut or seen through together.</summary>
    public sealed record Group : Shape
    {
        /// <summary>Puts shapes together. Later ones lie over earlier ones.</summary>
        public Group(params IReadOnlyList<Shape> shapes)
        {
            Shapes = Fixed<Shape>.Of(shapes);
        }

        /// <summary>The shapes, from the bottom.</summary>
        public IReadOnlyList<Shape> Shapes { get; }

        /// <summary>Where the places inside lie on what is outside.</summary>
        public Transform Transform { get; init; } = Transform.None;

        /// <summary>From 0, which cannot be seen, to 1. The group is seen through as one picture: shapes in it do not show through each other.</summary>
        public double Opacity { get; init; } = 1;

        /// <summary>Only what lies inside this figure is seen. Its places are counted as those of the shapes in the group; how it is painted does not matter.</summary>
        public Figure? Clip { get; init; }

        /// <summary>How its colours mix with those under it, as a PDF calls it. Only emoji need it.</summary>
        internal string? Blend { get; init; }

        /// <summary>Nothing mixes, and what is in the group does not mix with anything outside it either.</summary>
        internal const string Apart = "Normal";
    }

    /// <summary>
    /// What any of these shapes covers, and only as much as they do where one can see through them. One outline cannot always say that. SVG files and emoji need it, and
    /// only to cut something to it.
    /// </summary>
    internal sealed record Several : Figure
    {
        public Several(IReadOnlyList<Shape> shapes) => Shapes = Fixed<Shape>.Of(shapes);

        public IReadOnlyList<Shape> Shapes { get; }

        /// <summary>Their outlines, for those who cut to nothing else.</summary>
        public IEnumerable<Figure> Figures => Of(Shapes);

        private static IEnumerable<Figure> Of(IReadOnlyList<Shape> shapes) => shapes.SelectMany(shape => shape switch
        {
            Figure figure => [figure],
            Group { Clip: { } clip and not Several } => [clip],
            Group group => Of(group.Shapes),
            _ => [],
        });
    }
}

internal enum StepKind : byte { Move, Line, Curve, Close }

/// <summary>
/// Moves, turns and stretches places: X goes to <c>A * X + C * Y + E</c> and Y to <c>B * X + D * Y + F</c>, as in <c>matrix(a b c d e f)</c> of SVG.
/// </summary>
/// <param name="A">How much X gives to X.</param>
/// <param name="B">How much X gives to Y.</param>
/// <param name="C">How much Y gives to X.</param>
/// <param name="D">How much Y gives to Y.</param>
/// <param name="E">How far across it moves.</param>
/// <param name="F">How far down it moves.</param>
public readonly record struct Transform(double A, double B, double C, double D, double E, double F)
{
    /// <summary>Leaves everything where it is.</summary>
    public static Transform None => new(1, 0, 0, 1, 0, 0);

    /// <summary>Moves across and down.</summary>
    public static Transform Move(double x, double y) => new(1, 0, 0, 1, x, y);

    /// <summary>Makes larger or smaller, away from the top left corner.</summary>
    public static Transform Scale(double size) => new(size, 0, 0, size, 0, 0);

    /// <summary>Stretches across and down.</summary>
    public static Transform Scale(double x, double y) => new(x, 0, 0, y, 0, 0);

    /// <summary>Turns around a place, in degrees against the clock, as <see cref="Watermark.Angle"/> does.</summary>
    public static Transform Turn(double degrees, double x = 0, double y = 0)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        (sin, cos) = (Rounding.To(sin, 9), Rounding.To(cos, 9)); // sine and cosine may differ in the last digit from one processor to another
        return new(cos, -sin, sin, cos, x - x * cos - y * sin, y + x * sin - y * cos);
    }

    /// <summary>This and after it another one.</summary>
    public Transform Then(Transform next) => new(
        A * next.A + B * next.C, A * next.B + B * next.D,
        C * next.A + D * next.C, C * next.B + D * next.D,
        E * next.A + F * next.C + next.E, E * next.B + F * next.D + next.F);

    internal Shape.Point Of(Shape.Point place) => new(A * place.X + C * place.Y + E, B * place.X + D * place.Y + F);

    internal double Area => A * D - B * C;

    /// <summary>Whether it leaves nothing of a shape but a line or a point.</summary>
    internal bool IsFlat => !(Math.Abs(Area) > 1e-12 * Growth * Growth);

    /// <summary>The most that a length can grow.</summary>
    internal double Growth => Math.Max(Math.Sqrt(A * A + B * B), Math.Sqrt(C * C + D * D));

    internal Transform Back() => new(D / Area, -B / Area, -C / Area, A / Area, (C * F - D * E) / Area, (B * E - A * F) / Area);
}
