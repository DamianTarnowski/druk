using System.Collections.Frozen;

namespace Druk.Vector;

/// <summary>What an element hands down to those inside it.</summary>
internal sealed record SvgLook
{
    /// <summary>What Druk does not do, unless it is set to nothing.</summary>
    private static readonly string[] Others =
        ["filter", "mask", "marker", "marker-start", "marker-mid", "marker-end", "mix-blend-mode", "vector-effect", "color-interpolation", "transform-origin", "transform-box", "animation", "animation-name", "backdrop-filter", "rotate", "scale", "translate", "offset-path", "d"];

    /// <summary>Everything in a style that changes what is seen, whether Druk can do it or not. The rest is passed over.</summary>
    public static readonly FrozenSet<string> Names = FrozenSet.Create(StringComparer.Ordinal,
    [
        "fill", "fill-opacity", "fill-rule", "stroke", "stroke-opacity", "stroke-width", "stroke-linecap", "stroke-linejoin", "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset",
        "paint-order", "color", "background", "background-color", "visibility", "clip-rule", "display", "opacity", "clip-path", "overflow", "stop-color", "stop-opacity", "transform",
        "x", "y", "width", "height", "cx", "cy", "r", "rx", "ry",
        "font-size", "font-weight", "font-style", "font-variant", "letter-spacing", "word-spacing", "text-anchor", "text-decoration", "text-decoration-line", "text-transform",
        "dominant-baseline", "alignment-baseline", "baseline-shift", "white-space", "writing-mode", "direction",
        .. Others,
    ]);

    public SvgPaint Fill { get; init; } = new(SvgPaintKind.Colour, Colour.Black);

    public SvgPaint Stroke { get; init; }

    public double FillOpacity { get; init; } = 1;

    public double StrokeOpacity { get; init; } = 1;

    public bool FillEvenOdd { get; init; }

    public bool ClipEvenOdd { get; init; }

    public double StrokeWidth { get; init; } = 1;

    public LineCap Cap { get; init; }

    public LineJoin Join { get; init; }

    public double Miter { get; init; } = 4;

    public IReadOnlyList<double> Dashes { get; init; } = [];

    public double DashStart { get; init; }

    /// <summary>Whether the line is drawn before the inside, which then covers half of it.</summary>
    public bool StrokeUnder { get; init; }

    public Colour Color { get; init; } = Colour.Black;

    public bool Visible { get; init; } = true;

    public double Size { get; init; } = 16;

    public int Weight { get; init; } = 400;

    public bool Italic { get; init; }

    public double Spacing { get; init; }

    public Align Anchor { get; init; }

    public bool Underline { get; init; }

    public bool Strike { get; init; }

    /// <summary>The colours of the element that asked for the first of these two lines, which are theirs as well.</summary>
    public (SvgPaint, SvgPaint, double, double, Colour?) Lined { get; init; }

    /// <summary>All that says which colours letters have.</summary>
    public (SvgPaint, SvgPaint, double, double, Colour?) Colours => (Fill, Stroke, FillOpacity, StrokeOpacity, Fill.Kind == SvgPaintKind.Current || Stroke.Kind == SvgPaintKind.Current ? Color : null);

    public Shape.WordLine Line { get; init; }

    /// <summary>Whether every space in a text counts.</summary>
    public bool Spaces { get; init; }

    /// <summary>What Druk cannot do with words. It stands in many files that have none, so it is told of only when there are some.</summary>
    public SvgWordGaps WordGaps { get; init; }

    /// <summary>Whether something that Druk cannot do is there, and not just mentioned.</summary>
    public static bool IsGap(string name, string value) => Array.IndexOf(Others, name) >= 0 && value.ToLowerInvariant() is not ("" or "0" or "none" or "normal" or "auto" or "srgb" or "initial" or "inherit" or "unset")
        && !(name == "transform-origin" && value.Trim('0', ' ', 'p', 'x', ',', '%').Length == 0);
}

/// <summary>Named as in a style, but for the capital letters.</summary>
[Flags]
internal enum SvgWordGaps : byte { None = 0, FontVariant = 1, WordSpacing = 2, TextTransform = 4, TextDecoration = 8, WritingMode = 16, Direction = 32, DominantBaseline = 64 }

internal enum SvgPaintKind : byte { None, Colour, Current, Link }

/// <param name="Kind">Which of them.</param>
/// <param name="Colour">For a colour.</param>
/// <param name="Link">The id of a gradient.</param>
/// <param name="Otherwise">What to use when there is no such gradient.</param>
internal readonly record struct SvgPaint(SvgPaintKind Kind, Colour Colour = default, string? Link = null, string? Otherwise = null);
