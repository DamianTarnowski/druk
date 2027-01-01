namespace Druk.Pages;

/// <summary>Why there is no bundle.</summary>
public enum BundleRejection
{
    /// <summary>Some files do not open. <see cref="BundleResult.Rejected.Unopened"/> says which and why.</summary>
    Unopened,

    /// <summary>There are no enclosures.</summary>
    NoEnclosures,

    /// <summary>The contents cannot be printed. <see cref="BundleResult.Rejected.Document"/> says why, such as a name with a character that no font has.</summary>
    Contents,

    /// <summary>The stamps cannot be printed. <see cref="BundleResult.Rejected.Document"/> says why.</summary>
    Stamp,

    /// <summary><see cref="Bundle.MaxBytes"/> has no room even for the contents.</summary>
    LimitTooSmall,

    /// <summary>The files ask for far more work than their length justifies, or would be repeated in part after part: a small limit and pages that share something large.</summary>
    TooMuchWork,

    /// <summary>The result would be larger than 2 GB.</summary>
    TooLarge,
}

/// <summary>One of the files of a bundle.</summary>
/// <param name="Bytes">The file. It opens on its own.</param>
/// <param name="Pages">How many pages it has, with its contents.</param>
/// <param name="FirstPage">The number in the bundle of its first page after the contents.</param>
/// <param name="LastPage">The number in the bundle of its last page.</param>
public sealed record BundlePart(byte[] Bytes, int Pages, int FirstPage, int LastPage)
{
    /// <summary>
    /// Whether it is larger than <see cref="Bundle.MaxBytes"/> all the same. Then it holds, besides the contents, one page that cannot be divided, <see cref="FirstPage"/>: most often
    /// a scan that somebody has to make smaller.
    /// </summary>
    public bool TooLarge { get; init; }
}

/// <summary>A file that does not open.</summary>
/// <param name="Number">Which enclosure it is, from 1.</param>
/// <param name="Enclosure">The enclosure.</param>
/// <param name="Reason">Why, for the program.</param>
/// <param name="Message">Why, for the log.</param>
public sealed record UnopenedEnclosure(int Number, Enclosure Enclosure, PagesRejection Reason, string Message);

/// <summary>A <see cref="Bundle"/> as files or the reason there are none.</summary>
public abstract record BundleResult
{
    private BundleResult() { }

    /// <summary>The bundle is made.</summary>
    /// <param name="Parts">The files, only one unless <see cref="Bundle.MaxBytes"/> asked for several.</param>
    /// <param name="Entries">Where each enclosure is. An address stands only at those in the first part.</param>
    /// <param name="Lost">For the enclosures that had something which did not come along, by their numbers, what that was.</param>
    public sealed record Done(IReadOnlyList<BundlePart> Parts, IReadOnlyList<BundleEntry> Entries, IReadOnlyDictionary<int, IReadOnlyList<PagesLoss>> Lost) : BundleResult;

    /// <summary>There is no bundle.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(BundleRejection Reason, string Message) : BundleResult
    {
        /// <summary>
        /// All files that do not open. To go on without them, leave out the enclosures with these numbers, which count from 1:
        /// <c>bundle with { Enclosures = [.. bundle.Enclosures.Where((_, i) => !rejected.Unopened.Any(one => one.Number == i + 1))] }</c>.
        /// </summary>
        public IReadOnlyList<UnopenedEnclosure> Unopened { get; init; } = [];

        /// <summary>Why the contents or the stamps were refused.</summary>
        public PdfResult.Rejected? Document { get; init; }
    }
}
