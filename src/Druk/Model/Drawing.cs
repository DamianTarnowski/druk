using System.Diagnostics.CodeAnalysis;

namespace Druk;

/// <summary>
/// A drawing made of shapes and words, such as a logo or a chart. It has a canvas of its own, on which places are counted in points from the top left corner:
/// across, and then down. On the page the canvas may be shown larger or smaller. What goes past its edges is cut off, but a <see cref="Shape.Label"/> that does
/// is a refusal, because nobody would know that words are missing. However many times a drawing is shown, the file holds it once, as long as it is the same
/// object or a copy made of it by <c>with</c>.
/// </summary>
public sealed record Drawing : Block
{
    /// <summary>Makes a drawing.</summary>
    /// <param name="canvasWidth">Width of the canvas, in points.</param>
    /// <param name="canvasHeight">Height of the canvas, in points.</param>
    /// <param name="shapes">What is on it. Later shapes lie over earlier ones.</param>
    public Drawing(double canvasWidth, double canvasHeight, params IReadOnlyList<Shape> shapes)
    {
        (CanvasWidth, CanvasHeight, Shapes) = (canvasWidth, canvasHeight, Fixed<Shape>.Of(shapes));
    }

    /// <summary>Width of the canvas, in points.</summary>
    public double CanvasWidth { get; }

    /// <summary>Height of the canvas, in points.</summary>
    public double CanvasHeight { get; }

    /// <summary>What is on it, from the bottom.</summary>
    public IReadOnlyList<Shape> Shapes { get; }

    /// <summary>Width on the page in points. With neither width nor height the drawing is as large as its canvas, made smaller when there is no room.</summary>
    public double? Width { get; init; }

    /// <summary>Height on the page in points. When only one of the two is given, the other follows from the proportions; with both, the drawing fits inside.</summary>
    public double? Height { get; init; }

    /// <summary>Where it stands.</summary>
    public Align? Align { get; init; }

    /// <summary>What it shows, in words, for people who cannot see it.</summary>
    public string? Description { get; init; }

    /// <summary>Reads an SVG file. See <see cref="TryLoadSvg"/> for what it may hold.</summary>
    /// <exception cref="InvalidDataException">The file is damaged, or it has something Druk does not draw.</exception>
    public static Drawing LoadSvg(ReadOnlySpan<byte> file) => TryLoadSvg(file, out var drawing, out var problem) ? drawing : throw new InvalidDataException(problem);

    /// <summary>
    /// Reads an SVG file that may be anything, for example one uploaded by a user. Druk draws shapes, paths, groups, <c>use</c> and <c>symbol</c>, clipping,
    /// linear and radial gradients, opacity, words, and styles that name an element, a class or an id. It does not draw pictures, filters, masks, patterns and
    /// markers, words along a path, turned one by one, with an outline or painted with a gradient, and nothing in it moves: a file with any of them is refused, unless
    /// there is a list for what is left out. Nothing is ever fetched. A pixel of the file is 0.75 of a point, as on a web page.
    /// </summary>
    /// <remarks>
    /// Words are set in the font of the text around the drawing, bold and italic where the file says so. The names of fonts in the file are passed over, because
    /// Druk uses only fonts it was given. In another font words are longer or shorter than their author saw them. Words that would leave the drawing are made smaller,
    /// down to a half, and past that the document is refused.
    /// </remarks>
    /// <param name="file">The file, of at most 16 MB, with at most 100,000 elements and a million pieces of paths.</param>
    /// <param name="drawing">The drawing, if it can be used.</param>
    /// <param name="problem">What is wrong with it, if it cannot.</param>
    /// <param name="leftOut">
    /// Give a list here to have a drawing without what Druk does not draw or understand. Each such thing is added to the list, for example
    /// <c>&lt;text id="name"&gt;</c>. A file that is no SVG, is too large or is cut short is refused all the same.
    /// </param>
    public static bool TryLoadSvg(ReadOnlySpan<byte> file, [NotNullWhen(true)] out Drawing? drawing, [NotNullWhen(false)] out string? problem, ICollection<string>? leftOut = null)
    {
        try
        {
            (drawing, problem) = (Vector.SvgFile.Read(file, leftOut), null);
            return true;
        }
        catch (Vector.WrongSvgException wrong)
        {
            (drawing, problem) = (null, wrong.Message);
            return false;
        }
    }
}
