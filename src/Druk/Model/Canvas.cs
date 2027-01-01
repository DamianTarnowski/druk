using Druk.Layout;

namespace Druk;

/// <summary>
/// A block that draws itself once it knows how much room there is and what the text around looks like. Make a record of your own from it for what Druk does not
/// have, such as a gauge or a plan of a hall:
/// <code>
/// public sealed record Gauge(double Share) : Canvas
/// {
///     protected override Drawing Draw(CanvasSpace space) => new(space.Width, 6, new Shape.Rectangle(0, 0, space.Width * Share, 6) { Fill = Colour.Hex("257de0") });
/// }
/// </code>
/// </summary>
public abstract record Canvas : Block
{
    /// <summary>For blocks made from this one.</summary>
    protected Canvas() { }

    /// <summary>How much room it takes across, in points. Unless set it takes all there is, and 200 points in a column that is as wide as its contents.</summary>
    public double? Width { get; init; }

    /// <summary>Where it stands when it is narrower than the room.</summary>
    public Align? Align { get; init; }

    /// <summary>What it shows, in words, for people who cannot see it. Unless set, what the drawing says about itself.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// Draws it. This may happen more than once for one document, and has to come out the same every time. A drawing as wide as the room is printed as it is; a
    /// wider one is made smaller.
    /// </summary>
    /// <param name="space">The room, and what measures text.</param>
    protected internal abstract Drawing Draw(CanvasSpace space);
}

/// <summary>What a <see cref="Canvas"/> draws itself in.</summary>
public sealed class CanvasSpace
{
    private readonly Shaper _shaper;

    internal CanvasSpace(Shaper shaper, double width, TextStyle style, string? language) => (_shaper, Width, Style, Language) = (shaper, width, style, language);

    /// <summary>How much room there is across, in points.</summary>
    public double Width { get; }

    /// <summary>The look of the text around, with nothing left open. Labels have it wherever they do not say otherwise.</summary>
    public TextStyle Style { get; }

    /// <summary>The language of the text around, such as <c>pl</c>, if the document says one.</summary>
    public string? Language { get; }

    /// <summary>How wide a text is in one line, in points, just as a <see cref="Shape.Label"/> prints it.</summary>
    /// <param name="text">The text.</param>
    /// <param name="style">What differs from the text around.</param>
    public double Measure(string text, TextStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? 0 : _shaper.InOneLine(text.ReplaceLineEndings(" "), Shaper.Combine(style, Style), null).Line.Width;
    }

    /// <summary>How high capital letters and digits are, in points.</summary>
    /// <param name="style">What differs from the text around.</param>
    public double CapHeight(TextStyle? style = null) => Of(style, font => font.CapHeight);

    /// <summary>How far below the line the lowest letters go, in points. A label needs that much room under it.</summary>
    /// <param name="style">What differs from the text around.</param>
    public double Depth(TextStyle? style = null) => Of(style, font => -font.Descender);

    private double Of(TextStyle? style, Func<Font, int> what)
    {
        var look = Shaper.Combine(style, Style);
        var font = look.Font!.Pick(look.Bold!.Value, look.Italic!.Value) ?? look.Font.Regular;
        return look.Size!.Value * what(font) / font.UnitsPerEm;
    }

    /// <summary>
    /// For what cannot be drawn: <c>throw space.Refuse("There are more parts than colours.")</c>. The document is then refused as
    /// <see cref="DocumentRejection.CannotDraw"/>, with this message and the place of the block.
    /// </summary>
    /// <param name="message">What is wrong, and what would help.</param>
    public Exception Refuse(string message) => new RefusedException(DocumentRejection.CannotDraw, message);
}
