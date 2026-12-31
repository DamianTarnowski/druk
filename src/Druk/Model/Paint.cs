namespace Druk;

/// <summary>What a shape is filled or drawn with. A <see cref="Colour"/> works as one.</summary>
public abstract record Paint
{
    private protected Paint() { }

    /// <summary>One colour everywhere.</summary>
    public static implicit operator Paint(Colour colour) => new Solid(colour);

    /// <summary>One colour everywhere.</summary>
    /// <param name="Colour">The colour.</param>
    public sealed record Solid(Colour Colour) : Paint;

    /// <summary>A colour at a place of a gradient.</summary>
    /// <param name="Offset">How far along, from 0 to 1.</param>
    /// <param name="Colour">The colour there. It may have an opacity.</param>
    public readonly record struct Stop(double Offset, Colour Colour);

    /// <summary>Colours that change along a line. Before its start and past its end they stay as they are there.</summary>
    public sealed record Linear : Paint
    {
        /// <summary>Makes a gradient along a line from one place of the drawing to another.</summary>
        /// <param name="x1">Where it starts.</param>
        /// <param name="y1">Where it starts.</param>
        /// <param name="x2">Where it ends.</param>
        /// <param name="y2">Where it ends.</param>
        /// <param name="stops">The colours, in order of their places.</param>
        public Linear(double x1, double y1, double x2, double y2, params IReadOnlyList<Stop> stops)
        {
            (X1, Y1, X2, Y2, Stops) = (x1, y1, x2, y2, Fixed<Stop>.Of(stops));
        }

        /// <summary>Where it starts, across.</summary>
        public double X1 { get; }

        /// <summary>Where it starts, down.</summary>
        public double Y1 { get; }

        /// <summary>Where it ends, across.</summary>
        public double X2 { get; }

        /// <summary>Where it ends, down.</summary>
        public double Y2 { get; }

        /// <summary>The colours.</summary>
        public IReadOnlyList<Stop> Stops { get; }

        /// <summary>Where the places of the gradient lie on those of the shape.</summary>
        public Transform Transform { get; init; } = Transform.None;
    }

    /// <summary>Colours that change from the middle of a circle to its edge. Outside they stay as they are at the edge.</summary>
    public sealed record Radial : Paint
    {
        /// <summary>Makes a gradient in a circle.</summary>
        /// <param name="x">The centre.</param>
        /// <param name="y">The centre.</param>
        /// <param name="radius">The radius.</param>
        /// <param name="stops">The colours, from the middle to the edge.</param>
        public Radial(double x, double y, double radius, params IReadOnlyList<Stop> stops)
        {
            (X, Y, Radius, Stops) = (x, y, radius, Fixed<Stop>.Of(stops));
        }

        /// <summary>The centre, across.</summary>
        public double X { get; }

        /// <summary>The centre, down.</summary>
        public double Y { get; }

        /// <summary>The radius.</summary>
        public double Radius { get; }

        /// <summary>The colours.</summary>
        public IReadOnlyList<Stop> Stops { get; }

        /// <summary>Where the first colour is, if not at the centre. When it lies outside the circle, only the cone between the two is painted.</summary>
        public Shape.Point? Focus { get; init; }

        /// <summary>Where the places of the gradient lie on those of the shape.</summary>
        public Transform Transform { get; init; } = Transform.None;
    }
}

/// <summary>How a line of a drawing looks. A <see cref="Line"/> works as one.</summary>
/// <param name="Width">Thickness.</param>
/// <param name="Paint">A colour or a gradient.</param>
public sealed record Pen(double Width, Paint Paint)
{
    /// <summary>Lengths of dashes and of the gaps between them, one after another and then again from the first. Left out, the line is whole.</summary>
    public IReadOnlyList<double> Dashes { get; init => field = Fixed<double>.Of(value); } = Fixed<double>.Empty;

    /// <summary>How far into the dashes the line starts. Below zero, it starts that much before the first dash.</summary>
    public double DashStart { get; init; }

    /// <summary>How it ends.</summary>
    public LineCap Cap { get; init; }

    /// <summary>How it turns a corner.</summary>
    public LineJoin Join { get; init; }

    /// <summary>How long the point of a sharp corner may be, in thicknesses of the line. A longer one is cut off.</summary>
    public double MiterLimit { get; init; } = 4;

    /// <summary>A plain line.</summary>
    public static implicit operator Pen(Line line) => new(line.Width, line.Colour);
}

/// <summary>How a line ends.</summary>
public enum LineCap
{
    /// <summary>Just where it ends.</summary>
    Flat,

    /// <summary>With half a circle around the end.</summary>
    Round,

    /// <summary>Straight, half its thickness further.</summary>
    Square,
}

/// <summary>How a line turns a corner.</summary>
public enum LineJoin
{
    /// <summary>With a point, as long as it is not too sharp: see <see cref="Pen.MiterLimit"/>.</summary>
    Miter,

    /// <summary>Rounded.</summary>
    Round,

    /// <summary>With the corner cut off.</summary>
    Bevel,
}
