using static Druk.Shape;

namespace Druk.Vector;

/// <summary>
/// A drawing in its simplest form, for what is not a PDF: outlines with their paints, and nothing left to look up or to refuse. Words are outlines of letters.
/// </summary>
/// <param name="width">Width of the canvas.</param>
/// <param name="height">Its height.</param>
/// <param name="layers">What is on it, from the bottom.</param>
internal sealed class Scene(double width, double height, IReadOnlyList<Layer> layers)
{
    public double Width => width;

    public double Height => height;

    public IReadOnlyList<Layer> Layers => layers;

    /// <summary>For a barcode, how wide a module is. As pixels it has to be a whole number of them, or readers take bars for wider and narrower than they are.</summary>
    public double? Module { get; init; }
}

/// <summary>Something in a <see cref="Scene"/>.</summary>
/// <param name="Box">What it cannot go beyond, in its own places.</param>
internal abstract record Layer(Bounds Box)
{
    /// <summary>An outline, filled and then drawn along.</summary>
    /// <param name="Steps">The outline.</param>
    /// <param name="EvenOdd">Whether a place surrounded twice is outside.</param>
    /// <param name="Fill">What it is filled with.</param>
    /// <param name="Pen">What it is drawn with.</param>
    public sealed record Ink(IReadOnlyList<Step> Steps, bool EvenOdd, Paint? Fill, Pen? Pen) : Layer(Around(Steps).Wider(Pen is null ? 0 : Reach(Pen)));

    /// <summary>Layers moved, cut and seen through together.</summary>
    /// <param name="Layers">The layers.</param>
    /// <param name="Transform">Where their places are outside.</param>
    /// <param name="Opacity">How much of them is seen.</param>
    /// <param name="Clip">Outlines of which any lets them through, or null when they are not cut.</param>
    public sealed record Group(IReadOnlyList<Layer> Layers, Transform Transform, double Opacity, IReadOnlyList<(IReadOnlyList<Step> Steps, bool EvenOdd)>? Clip) : Layer(Around(Layers, Clip).Under(Transform));

    /// <summary>How far from its outline a line can go.</summary>
    public static double Reach(Pen pen) => pen.Width / 2 * Math.Max(1.5, pen.Join == LineJoin.Miter ? pen.MiterLimit : 1);

    /// <summary>A box around all points of an outline, those that only bend a line included.</summary>
    private static Bounds Around(IReadOnlyList<Step> steps)
    {
        var box = Bounds.Nothing;
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.Kind == StepKind.Curve) box = box.With(step.First).With(step.Second);
            if (step.Kind != StepKind.Close) box = box.With(step.End);
        }
        return box;
    }

    private static Bounds Around(IReadOnlyList<Layer> layers, IReadOnlyList<(IReadOnlyList<Step> Steps, bool EvenOdd)>? clip)
    {
        var box = Bounds.Nothing;
        foreach (var layer in layers) box = box.With(layer.Box);
        if (clip is null) return box;
        var seen = Bounds.Nothing;
        foreach (var (steps, _) in clip) seen = seen.With(Around(steps));
        return box.Meets(seen) ? new(Math.Max(box.Left, seen.Left), Math.Max(box.Top, seen.Top), Math.Min(box.Right, seen.Right), Math.Min(box.Bottom, seen.Bottom)) : Bounds.Nothing;
    }
}
