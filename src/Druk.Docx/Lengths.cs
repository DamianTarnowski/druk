namespace Druk.Docx;

/// <summary>Lengths in what a Word file counts in. Druk's points are rounded to the nearest one.</summary>
internal static class Lengths
{
    /// <summary>The longest that Word can have, 22 inches, in points.</summary>
    public const double Most = 1584;

    /// <summary>Twentieths of a point, for nearly everything.</summary>
    public static int Twips(double points) => (int)Math.Round(Math.Clamp(points, -Most, Most) * 20, MidpointRounding.AwayFromZero);

    /// <summary>Halves of a point, for sizes of letters.</summary>
    public static int Halves(double points) => (int)Math.Round(points * 2, MidpointRounding.AwayFromZero);

    /// <summary>English metric units, 12,700 to a point, for pictures.</summary>
    public static long Emus(double points) => Math.Max(1, (long)Math.Round(points * 12_700, MidpointRounding.AwayFromZero));
}
