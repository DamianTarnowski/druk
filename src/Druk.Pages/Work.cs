namespace Druk.Pages;

/// <summary>
/// Counts what is being done, in steps that take about as long as reading a byte. A small file can ask for endless work: packed data that opens up a thousand
/// times, objects that all lie in one place. It is also where the work can be called off.
/// </summary>
internal sealed class Work(long steps, CancellationToken ct)
{
    private long _left = steps;

    /// <summary>What a file of this length may ask for. Real files need a small part of it.</summary>
    public static long For(long length) => 60_000_000 + 60 * length;

    /// <summary>
    /// How many pages may ask for work of their own. A program may take a page as often as it likes, and each time counts. A file that names one page a
    /// hundred thousand times takes no more room than for one, so there it counts once.
    /// </summary>
    public static int Pages(IEnumerable<PdfPage> pages)
    {
        var taken = new Dictionary<(Source, int), int>();
        var known = new HashSet<(Source, int, int)>();
        foreach (var page in pages)
        {
            var times = taken[(page.Source, page.Index)] = taken.GetValueOrDefault((page.Source, page.Index)) + 1;
            known.Add((page.Source, page.Leaf.Number, times));
        }
        return known.Count;
    }

    public long Left => _left;

    /// <summary>How many packed streams were found damaged, so that only a part of them, or nothing sensible, could be read.</summary>
    public int Mistakes { get; set; }

    public void Add(long steps)
    {
        ct.ThrowIfCancellationRequested();
        if ((_left -= steps) < 0) throw new StoppedException(PagesRejection.TooMuchWork, "The file asks for far more work than its length justifies.");
    }
}

/// <summary>It cannot be done. Caught where the library was called, never seen outside it.</summary>
internal sealed class StoppedException(PagesRejection reason, string message) : Exception(message)
{
    public PagesRejection Reason => reason;
}
