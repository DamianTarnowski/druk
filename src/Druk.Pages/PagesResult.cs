namespace Druk.Pages;

/// <summary>Why a file could not be opened or written.</summary>
public enum PagesRejection
{
    /// <summary>It is not a PDF file at all.</summary>
    NotPdf,

    /// <summary>So much of it is damaged or missing that no page is left.</summary>
    Damaged,

    /// <summary>It asks for a password, or the one given is not the right one.</summary>
    NeedsPassword,

    /// <summary>It is locked in a way that no password opens, such as with a certificate.</summary>
    UnknownEncryption,

    /// <summary>It asks for far more work than its length justifies: packed data that open up without end, pages in one another. Such files are made on purpose.</summary>
    TooMuchWork,

    /// <summary>The result would be larger than 2 GB.</summary>
    TooLarge,

    /// <summary>There are no pages to write.</summary>
    NoPages,
}

/// <summary>What the pages had where they came from and do not have in the new file.</summary>
public enum PagesLoss
{
    /// <summary>A digital signature. What it looks like is still on the page, but it proves nothing any more: it was made for the bytes of the old file.</summary>
    Signatures,

    /// <summary>Fields to fill in. What stood in them is part of the page now.</summary>
    Fields,

    /// <summary>Text in fields to fill in for which the file does not say how it looks, so it is not on the page. Some viewers make up a look; open such a file in one and print it.</summary>
    UnseenFields,

    /// <summary>Notes and marks, such as a line under a text, for which the file does not say how they look, on a page that is drawn on another. On pages of their own they stay as they are.</summary>
    UnseenNotes,

    /// <summary>Files attached to the document, such as the data of an electronic invoice. Those attached to a place on a page stay.</summary>
    Attachments,

    /// <summary>What tells people who cannot see the page what is a heading, a paragraph or a table.</summary>
    Structure,

    /// <summary>The claim to follow PDF/A, PDF/UA or another such standard.</summary>
    Standard,

    /// <summary>
    /// Scripts and whatever else happened on its own or at a click, other than following a link. Of films, sounds and models in three dimensions the picture
    /// stays that stood for them on the page.
    /// </summary>
    Actions,

    /// <summary>Links to pages that are not in the new file.</summary>
    Links,

    /// <summary>Bookmarks to pages that are not in the new file.</summary>
    Bookmarks,

    /// <summary>The numbers that viewers show for the pages, such as i, ii and iii before page 1. The new file has its pages counted from 1.</summary>
    PageNumbers,
}

/// <summary>An open PDF or the reason there is none. A file that cannot be read is an ordinary outcome here, not an exception.</summary>
public abstract record OpenResult
{
    private OpenResult() { }

    /// <summary>The file is open.</summary>
    /// <param name="Pages">Its pages.</param>
    public sealed record Opened(PdfPages Pages) : OpenResult
    {
        /// <summary>Whether the file was damaged. What could be found is there; something may be missing, so somebody should look at it.</summary>
        public bool Repaired { get; init; }

        /// <summary>Whether the file is locked with a password, perhaps an empty one that everybody has. The pages leave it unlocked.</summary>
        public bool Encrypted { get; init; }

        /// <summary>Whether its author asked those without the password of the owner not to change it or take it apart. Druk does not stop you; whether you may is for you to know.</summary>
        public bool Restricted { get; init; }
    }

    /// <summary>The file cannot be opened.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(PagesRejection Reason, string Message) : OpenResult;
}

/// <summary>A new PDF or the reason there is none.</summary>
public abstract record PagesResult
{
    private PagesResult() { }

    /// <summary>The new PDF.</summary>
    /// <param name="Bytes">The file.</param>
    /// <param name="Pages">How many pages it has.</param>
    /// <param name="Lost">What did not come along, each kind once.</param>
    public sealed record Done(byte[] Bytes, int Pages, IReadOnlyList<PagesLoss> Lost) : PagesResult;

    /// <summary>There is no file.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(PagesRejection Reason, string Message) : PagesResult;
}
