namespace Druk.Layout;

/// <summary>One page as it is drawn: the operators of a PDF, and what lies over them.</summary>
/// <param name="Setup">Its paper.</param>
/// <param name="Operations">The operators. <see cref="Painter"/> and <see cref="Sketcher"/> use only a few of those that PDF has.</param>
/// <param name="Links">Areas that open something.</param>
/// <param name="Marked">Blocks that have a name, or all of them when lines are drawn around them, the outer ones first.</param>
/// <param name="Remarks">What somebody has to say about text on the page.</param>
internal sealed record Sheet(PageSetup Setup, byte[] Operations, IReadOnlyList<(Sides Area, Lead Lead, Tag? Tag)> Links, IReadOnlyList<(Box Box, double Left, double Top)> Marked, IReadOnlyList<(Comment Comment, Tag? Tag, List<Sides> Areas)> Remarks);

/// <summary>All pages of a document as they are drawn, for whoever makes something else of them than a PDF.</summary>
internal sealed class Drawn
{
    public List<Sheet> Sheets { get; } = [];

    /// <summary>What the operators call by numbers.</summary>
    public Resources Resources { get; set; } = new();

    /// <summary>The page, counted from 0, on which stands what a link leads to.</summary>
    public Dictionary<string, int> Targets { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether a page may say something that is known only when all are laid out: how many there are, or on which one something stands.</summary>
    public bool NeedsAll { get; set; }
}

internal sealed partial class Resources
{
    /// <summary>The fonts, pictures, degrees of opacity and drawings in the order of their numbers, which start at 1.</summary>
    public (FontUse[] Fonts, Picture[] Pictures, double[] Opacities, Form[] Drawings) All => ([.. _fonts.Values], [.. _pictures.Keys], [.. _opacities.Keys], [.. _drawings?.Keys ?? Enumerable.Empty<Form>()]);
}
