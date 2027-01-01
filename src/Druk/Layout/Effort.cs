namespace Druk.Layout;

/// <summary>
/// Counts what is being laid out. The same block may stand in a document any number of times, so a few objects can stand for more pages than there is paper;
/// this stops them long before the memory is gone. It is also where the work can be called off.
/// </summary>
internal sealed class Effort(int pages, CancellationToken ct)
{
    public const int Block = 40, Cell = 10, Inline = 5;

    private const long OnPage = 20_000; // a page full of small print has some 6,000 characters, one full of a table some 200 cells

    private long _left = Math.Max(100, pages) * OnPage;

    /// <summary>Starts to count anew, because the same document is laid out again.</summary>
    public void Restart() => _left = Math.Max(100, pages) * OnPage;

    /// <summary>How much more there may be.</summary>
    public long Left => _left;

    public void Add(int amount)
    {
        ct.ThrowIfCancellationRequested();
        if ((_left -= amount) < 0) throw new RefusedException(DocumentRejection.TooMuchWork, $"The document holds more than fits on {Math.Max(100, pages)} pages.");
    }
}
