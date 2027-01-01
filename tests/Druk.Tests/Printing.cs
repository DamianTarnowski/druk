using Druk.Fonts;

namespace Druk.Tests;

/// <summary>Short ways to print something and look at it.</summary>
internal static class Printing
{
    public static Document Document(params IReadOnlyList<Block> body) => new() { Font = Liberation.Sans, Body = body };

    public static PdfResult.Done Print(this Document document, PdfOptions? options = null)
    {
        var result = document.ToPdf(options);
        return result as PdfResult.Done ?? throw new Xunit.Sdk.XunitException($"Refused: {result}");
    }

    public static PrintedFile Read(this Document document) => new(document.Print().Bytes);

    public static DocumentRejection Refuse(this Document document, PdfOptions? options = null) => Assert.IsType<PdfResult.Rejected>(document.ToPdf(options)).Reason;

    /// <summary>A page with room for exactly this many lines of 10 points, 200 points wide.</summary>
    public static PageSetup Small(int lines) => new() { Width = 220, Height = 20 + lines * LineHeight + 0.5, Margins = 10 };

    public static double LineHeight => 10 * 1.15 * (1854 + 434 + 67) / 2048.0;

    /// <summary>How long something may take. Where many others work on the same machine, DRUK_PATIENCE says how many times longer.</summary>
    public static TimeSpan Patience(double seconds) => TimeSpan.FromSeconds(seconds * (double.TryParse(Environment.GetEnvironmentVariable("DRUK_PATIENCE"), System.Globalization.CultureInfo.InvariantCulture, out var times) ? times : 1));

    /// <summary>A paragraph of this many short lines: "a1", "a2" and so on.</summary>
    public static Paragraph Lines(string name, int count) => new(string.Join('\n', Enumerable.Range(1, count).Select(i => name + i)));
}
