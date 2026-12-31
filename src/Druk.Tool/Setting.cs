namespace Druk.Tool;

/// <summary>What one can say about a document. The command line and the server for models both know it from here.</summary>
/// <param name="Name">Its name: <c>--name</c> on the command line.</param>
/// <param name="About">What it does.</param>
internal sealed record Setting(string Name, string About)
{
    /// <summary>What its value may be, when it is one of a few.</summary>
    public string[]? Choices { get; init; }

    /// <summary>Whether it is there or not, without a value.</summary>
    public bool IsFlag { get; init; }

    public static readonly Setting[] OfDocuments =
    [
        new("title", "Title of the file. Left out, it is the first heading."),
        new("author", "Who wrote it."),
        new("language", "Language of the text, such as en or pl-PL. Long words are divided and read aloud by its rules. Left out, it is en."),
        new("page", "Size of the paper. Left out, it is a4.") { Choices = ["a4", "a5", "letter"] },
        new("landscape", "Turns the paper on its side.") { IsFlag = true },
        new("font", "Typeface: sans, serif, mono, or a .ttf or .otf file whose bold and italic are beside it under names like Name-Regular, Name-Bold, Name-Italic and Name-BoldItalic, or a .ttc file, which has them all (Name.ttc#Name-Light begins with another of them). Left out, it is sans."),
        new("fallback", "A .ttf or .otf file for characters that the typeface does not have."),
        new("size", "Size of the text in points, from 6 to 20. Left out, it is 10.5."),
        new("accent", "Colour of headings and links, such as #1B5FAA."),
        new("justify", "Text reaches both margins, with long words divided.") { IsFlag = true },
        new("contents", "Puts a list of contents with page numbers after the title.") { IsFlag = true },
        new("numbered", "Numbers the headings: 1, 1.1, 1.1.1.") { IsFlag = true },
        new("header", "Text at the top of every page."),
        new("footer", "Text at the foot of every page, beside the page number."),
        new("unnumbered", "Leaves out the page numbers.") { IsFlag = true },
        new("watermark", "Large pale text across every page, such as DRAFT."),
        new("letterhead", "A PDF file drawn under the pages: its first page under the first, its last one under all that are left. Only for PDF."),
        new("width", "How wide the pictures of a .png file are, in pixels, from 100 to 4000. Left out, it is 1200."),
        new("since", "Name of a file with an earlier version of the text. What is new and what is gone since then is marked, in Word as changes that somebody can accept or reject, and the answer lists it."),
        new("archive", "Writes PDF/A-2a, for archives that keep files for decades. Every picture then needs a description.") { IsFlag = true },
    ];

    public static readonly Setting[] OfPages =
    [
        new("title", "Title of the new file."),
        new("stamp", "A PDF file drawn over the pages: its first page over the first, its last one over all that are left."),
        new("letterhead", "A PDF file drawn under the pages, in the same way."),
        new("contents", "Makes a bundle of enclosures: a list of the files with links comes first, and every page says which enclosure it is from and which page of how many.") { IsFlag = true },
        new("language", "Language of the words in a bundle. Left out, it is en.") { Choices = ["en", "pl"] },
        new("max-size", "Largest size of a file in MB, such as 10. A bundle that is larger becomes several files, name-1.pdf, name-2.pdf and so on, each with the whole list."),
    ];
}
