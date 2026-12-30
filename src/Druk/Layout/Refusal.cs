namespace Druk.Layout;

/// <summary>The document cannot be printed. Caught in <see cref="Press"/>, never seen outside the library.</summary>
internal sealed class RefusedException(PdfRejection reason, string message) : Exception(message)
{
    public PdfRejection Reason => reason;

    /// <summary>Where in the document, written as a program would.</summary>
    public string? Where { get; private set; }

    /// <summary>Adds a step from the outside to the way to the mistake. For <c>catch ... when</c>: the answer is always no, so nothing is caught on the way up.</summary>
    public bool In(string step)
    {
        Where = Where is null ? step : step + "." + Where;
        return false;
    }

    /// <summary>A length that has to be a real number within what a PDF page can be.</summary>
    public static double Check(double value, string what, double least = 0, double most = 14_400) =>
        value >= least && value <= most ? value : throw new RefusedException(PdfRejection.WrongNumber, FormattableString.Invariant($"{what} is {value}; it has to be from {least} to {most}."));
}
