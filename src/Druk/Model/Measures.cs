namespace Druk;

/// <summary>Lengths in points, the unit Druk counts in. There are 72 points in an inch. Handy with <c>using static Druk.Units;</c>.</summary>
public static class Units
{
    /// <summary>Millimetres as points.</summary>
    public static double Mm(double millimetres) => millimetres * 72 / 25.4;

    /// <summary>Centimetres as points.</summary>
    public static double Cm(double centimetres) => centimetres * 720 / 25.4;

    /// <summary>Inches as points.</summary>
    public static double Inches(double inches) => inches * 72;
}

/// <summary>A colour in sRGB.</summary>
/// <param name="Red">From 0 to 255.</param>
/// <param name="Green">From 0 to 255.</param>
/// <param name="Blue">From 0 to 255.</param>
/// <param name="Opacity">From 0, which cannot be seen, to 1.</param>
public readonly record struct Colour(byte Red, byte Green, byte Blue, double Opacity = 1)
{
    /// <summary>Black.</summary>
    public static Colour Black => new(0, 0, 0);

    /// <summary>White.</summary>
    public static Colour White => new(255, 255, 255);

    /// <summary>A shade of grey from 0, black, to 255, white.</summary>
    public static Colour Grey(byte shade) => new(shade, shade, shade);

    /// <summary>A colour written as in a style sheet: <c>#1f5fa8</c>, <c>1f5fa8</c>, <c>#fff</c>, or with opacity <c>#1f5fa880</c>.</summary>
    /// <exception cref="FormatException">The text is not such a colour.</exception>
    public static Colour Hex(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var digits = text.StartsWith('#') ? text[1..] : text;
        if (digits.Length == 3) digits = string.Concat(digits[0], digits[0], digits[1]) + string.Concat(digits[1], digits[2], digits[2]);
        if (digits.Length is not (6 or 8) || !digits.All(char.IsAsciiHexDigit)) throw new FormatException($"'{text}' is not a colour. Write it as #rrggbb.");
        var bytes = Convert.FromHexString(digits);
        return new(bytes[0], bytes[1], bytes[2], bytes.Length == 4 ? bytes[3] / 255.0 : 1);
    }
}

/// <summary>A drawn line.</summary>
/// <param name="Width">Thickness in points.</param>
/// <param name="Colour">Its colour.</param>
public readonly record struct Line(double Width, Colour Colour);

/// <summary>Distances on the four sides, in points.</summary>
/// <param name="Left">On the left.</param>
/// <param name="Top">At the top.</param>
/// <param name="Right">On the right.</param>
/// <param name="Bottom">At the bottom.</param>
public readonly record struct Sides(double Left, double Top, double Right, double Bottom)
{
    /// <summary>The same distance on every side.</summary>
    public Sides(double all) : this(all, all, all, all) { }

    /// <summary>One distance on the left and right, another at the top and bottom.</summary>
    public Sides(double horizontal, double vertical) : this(horizontal, vertical, horizontal, vertical) { }

    /// <summary>The same distance on every side.</summary>
    public static implicit operator Sides(double all) => new(all);

    internal double Across => Left + Right;

    internal double Down => Top + Bottom;
}

/// <summary>Where lines stand between the left and right edge.</summary>
public enum Align
{
    /// <summary>At the left.</summary>
    Left,

    /// <summary>In the middle.</summary>
    Centre,

    /// <summary>At the right.</summary>
    Right,

    /// <summary>From edge to edge, with wider spaces. The last line of a paragraph stays at the left.</summary>
    Justify,
}

/// <summary>Where something lower than its place stands.</summary>
public enum VerticalAlign
{
    /// <summary>At the top.</summary>
    Top,

    /// <summary>In the middle.</summary>
    Middle,

    /// <summary>At the bottom.</summary>
    Bottom,
}

/// <summary>How wide a column of a table or a part of a row is. A plain number means points.</summary>
public readonly record struct Width
{
    private Width(WidthKind kind, double value, double floor = 0) => (Kind, Value, Floor) = (kind, value, floor);

    internal WidthKind Kind { get; }

    internal double Value { get; }

    internal double Floor { get; }

    /// <summary>What the contents ask for, with the least width taken into account.</summary>
    internal (double Least, double Most) Of((double Least, double Most) contents) =>
        Kind == WidthKind.Points ? (Value, Value) : (Math.Max(Floor, contents.Least), Math.Max(Floor, contents.Most));

    /// <summary>As wide as its contents ask for, narrower when there is no room.</summary>
    public static Width Auto => new(WidthKind.Auto, 0);

    /// <summary>A share of the width that the others leave: with 1 and 3 the second is three times as wide as the first.</summary>
    public static Width Share(double parts = 1) => new(WidthKind.Share, parts);

    /// <summary>Exactly this many points.</summary>
    public static Width Points(double points) => new(WidthKind.Points, points);

    /// <summary>The same, but never narrower than this many points: <c>Width.Auto.AtLeast(50)</c>.</summary>
    public Width AtLeast(double points) => Kind == WidthKind.Points ? Points(Math.Max(Value, points)) : new(Kind, Value, points);

    /// <summary>Exactly this many points.</summary>
    public static implicit operator Width(double points) => Points(points);
}

internal enum WidthKind { Auto, Share, Points }
