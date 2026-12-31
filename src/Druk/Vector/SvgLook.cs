using System.Collections.Frozen;

namespace Druk.Vector;

/// <summary>What an element hands down to those inside it.</summary>
internal sealed record SvgLook
{
    /// <summary>What Druk does not do, unless it is set to nothing.</summary>
    private static readonly string[] Others =
        ["filter", "mask", "marker", "marker-start", "marker-mid", "marker-end", "mix-blend-mode", "vector-effect", "paint-order", "color-interpolation", "transform-origin", "transform-box", "animation", "animation-name", "backdrop-filter", "rotate", "scale", "translate", "offset-path", "d"];

    /// <summary>Everything in a style that changes what is seen, whether Druk can do it or not. The rest is passed over.</summary>
    public static readonly FrozenSet<string> Names = FrozenSet.Create(StringComparer.Ordinal,
    [
        "fill", "fill-opacity", "fill-rule", "stroke", "stroke-opacity", "stroke-width", "stroke-linecap", "stroke-linejoin", "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset",
        "color", "background", "background-color", "visibility", "clip-rule", "display", "opacity", "clip-path", "overflow", "stop-color", "stop-opacity", "transform",
        "x", "y", "width", "height", "cx", "cy", "r", "rx", "ry",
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

    public Colour Color { get; init; } = Colour.Black;

    public bool Visible { get; init; } = true;

    /// <summary>Whether something that Druk cannot do is there, and not just mentioned.</summary>
    public static bool IsGap(string name, string value) => Array.IndexOf(Others, name) >= 0 && value.ToLowerInvariant() is not ("" or "none" or "normal" or "auto" or "srgb" or "initial" or "inherit" or "unset")
        && !(name == "paint-order" && value.StartsWith("fill", StringComparison.Ordinal) && !value.Contains("markers stroke", StringComparison.Ordinal)) && !(name == "transform-origin" && value.Trim('0', ' ', 'p', 'x', ',', '%').Length == 0);
}

internal enum SvgPaintKind : byte { None, Colour, Current, Link }

/// <param name="Kind">Which of them.</param>
/// <param name="Colour">For a colour.</param>
/// <param name="Link">The id of a gradient.</param>
/// <param name="Otherwise">What to use when there is no such gradient.</param>
internal readonly record struct SvgPaint(SvgPaintKind Kind, Colour Colour = default, string? Link = null, string? Otherwise = null);
