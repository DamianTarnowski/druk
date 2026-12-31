namespace Druk.Formulas;

/// <summary>A part of a formula with its place in it known. Measures are in points; up is up.</summary>
internal class Box
{
    /// <summary>A box in another one, moved to the right and up.</summary>
    public readonly record struct Placed(Box Box, double X, double Y);

    public double Width { get; set; }

    /// <summary>How far it reaches over the line.</summary>
    public double Height { get; set; }

    /// <summary>How far it reaches under the line.</summary>
    public double Depth { get; set; }

    /// <summary>How far the top of its last letter leans over the width.</summary>
    public double Slant { get; set; }

    public List<Placed> Parts { get; } = [];

    public double Total => Height + Depth;

    /// <summary>Puts a box into this one and makes this one high enough for it.</summary>
    public Box Put(Box box, double x, double y)
    {
        Parts.Add(new(box, x, y));
        (Height, Depth) = (Math.Max(Height, box.Height + y), Math.Max(Depth, box.Depth - y));
        return this;
    }

    /// <summary>A box as high as what is put in it.</summary>
    public static Box Around(double width) => new() { Width = width, Height = double.NegativeInfinity, Depth = double.NegativeInfinity };
}

/// <summary>A glyph.</summary>
/// <param name="font">Its font.</param>
/// <param name="size">Its size.</param>
/// <param name="colour">Its colour.</param>
/// <param name="glyph">Its number.</param>
/// <param name="means">The characters it stands for.</param>
internal sealed class GlyphBox(Font font, double size, Colour colour, ushort glyph, string means) : Box
{
    public Font Font => font;

    public double Size => size;

    public Colour Colour => colour;

    public ushort Glyph => glyph;

    public string Means => means;

    /// <summary>Whether it is a leaning letter.</summary>
    public bool Leans { get; init; }
}

/// <summary>A piece of a large sign, in units of the font.</summary>
/// <param name="Glyph">What it is.</param>
/// <param name="X">Where its origin is.</param>
/// <param name="Y">The same, up.</param>
/// <param name="Stretch">How many times longer it is than drawn, measured from its origin; only straight bars are.</param>
internal readonly record struct Piece(ushort Glyph, double X, double Y, double Stretch = 1);

/// <summary>A sign put together from pieces, which is one outline: at a seam of two outlines a screen shows a line.</summary>
internal sealed class PiecesBox(double size, Colour colour, bool across, List<Piece> pieces) : Box
{
    /// <summary>Whether it grows to the right, and not up.</summary>
    public bool Across => across;

    /// <summary>How long and how thick the line is that goes on from its upper right corner, as over a root.</summary>
    public (double Length, double Thickness) Line { get; set; }

    public double Size => size;

    public Colour Colour => colour;

    public List<Piece> Pieces => pieces;
}

/// <summary>A filled rectangle as large as the box.</summary>
internal sealed class RuleBox(Colour colour) : Box
{
    public Colour Colour => colour;
}

/// <summary>A straight line from one corner of the box to the other, for what is crossed out.</summary>
internal sealed class LineBox(Colour colour, double thickness, bool rises) : Box
{
    public Colour Colour => colour;

    public double Thickness => thickness;

    public bool Rises => rises;
}
