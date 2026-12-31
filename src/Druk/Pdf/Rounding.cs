namespace Druk.Pdf;

/// <summary>
/// Rounding to a number of decimal places that gives the same everywhere. That of .NET does not: .NET 11 looks at the exact value of a number, and .NET 10 at that of the
/// number multiplied by a power of ten, so 6.825 becomes 6.83 in one and 6.82 in the other.
/// </summary>
internal static class Rounding
{
    public static double To(double value, int places)
    {
        var scale = 1.0;
        for (var i = 0; i < places; i++) scale *= 10;
        return Math.Round(value * scale, MidpointRounding.AwayFromZero) / scale;
    }
}
