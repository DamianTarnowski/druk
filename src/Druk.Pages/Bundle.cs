using System.Text;

namespace Druk.Pages;

/// <summary>
/// Files put together as one: a list of contents with links, a stamp with numbers on every page, and a bookmark for every file. When the result may be only so
/// large, it becomes several files, each with the whole list. Only <see cref="Font"/> and <see cref="Enclosures"/> have to be set. The same bundle gives the
/// same bytes on every machine.
/// </summary>
public sealed record Bundle
{
    /// <summary>The files, in their order.</summary>
    public required IReadOnlyList<Enclosure> Enclosures { get; init => field = Fixed<Enclosure>.Of(value); }

    /// <summary>The typeface of the contents and of the stamps.</summary>
    public required FontFamily Font { get; init; }

    /// <summary>Typefaces to look in for characters the first one does not have, see <see cref="Document.Fallback"/>.</summary>
    public IReadOnlyList<FontFamily> Fallback { get; init => field = Fixed<FontFamily>.Of(value); } = Fixed<FontFamily>.Empty;

    /// <summary>Printed for characters that no typeface has, see <see cref="PdfOptions.Replacement"/>. Without it a name with such a character is a reason to refuse.</summary>
    public Rune? Replacement { get; init; }

    /// <summary>What it is, such as "Enclosures to the claim". It stands above the contents and in the window of the reader.</summary>
    public string? Title { get; init; }

    /// <summary>The language of the words, such as <c>pl-PL</c>, see <see cref="Document.Language"/>.</summary>
    public string? Language { get; init; }

    /// <summary>What the stamps and the contents say. English unless set.</summary>
    public BundleWords Words { get; init => field = value ?? new(); } = new();

    /// <summary>
    /// A stamp of your own, called for every page of the enclosures. It takes the width of the page and starts at its top; null leaves the page as it is. On paper
    /// larger than A4 it is drawn larger, so that it can be read when the page is printed on A4. Unless set, a small label stands in the upper right corner,
    /// with <see cref="BundleWords.Stamp"/> and the number of the page in the bundle.
    /// </summary>
    public Func<BundlePage, Block?>? Stamp { get; init; }

    /// <summary>Whether the stamp stands at the foot of the page and not at its top.</summary>
    public bool StampAtFoot { get; init; }

    /// <summary>
    /// Contents of your own, called for every part, and again when numbers in it change: start from <see cref="BundleContents.ToDocument"/> or make another document.
    /// Null means no contents.
    /// </summary>
    public Func<BundleContents, Document?>? Contents { get; init; }

    /// <summary>
    /// How many bytes a file may have, such as 10,000,000. When that is not enough for everything, there are several files. A new one starts with an enclosure;
    /// one that is too large alone is divided between its pages. There may be 1000 of them.
    /// </summary>
    public long? MaxBytes { get; init; }

    /// <summary>Puts everything together.</summary>
    /// <param name="ct">Stops the work.</param>
    /// <returns>One file or several, or the reason there are none. What the files hold never causes an exception; only what you gave it to call can.</returns>
    public BundleResult ToPdf(CancellationToken ct = default) => new Bundler(this, ct).Make();
}

/// <summary>A file in a <see cref="Bundle"/>, with the name it has there.</summary>
public sealed record Enclosure
{
    /// <summary>A file as it is. Whether it opens is seen when the bundle is made.</summary>
    /// <param name="name">What it is called in the contents and in the bookmarks.</param>
    /// <param name="file">The file. It is not copied, so leave it as it is.</param>
    public Enclosure(string name, ReadOnlyMemory<byte> file)
    {
        ArgumentNullException.ThrowIfNull(name);
        (Name, File) = (name, file);
    }

    /// <summary>Pages that are open already, some of a file or of several.</summary>
    /// <param name="name">What it is called in the contents and in the bookmarks.</param>
    /// <param name="pages">The pages.</param>
    public Enclosure(string name, PdfPages pages)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(pages);
        (Name, Pages) = (name, pages);
    }

    /// <summary>What it is called.</summary>
    public string Name { get; }

    /// <summary>What its bookmark says. Unless set, its number and its name.</summary>
    public string? Bookmark { get; init; }

    /// <summary>What opens the file, when it is locked.</summary>
    public string? Password { get; init; }

    internal ReadOnlyMemory<byte> File { get; }

    internal PdfPages? Pages { get; }

    /// <summary>Its name alone: no password in a log.</summary>
    public override string ToString() => $"{nameof(Enclosure)} {{ {nameof(Name)} = {Name} }}";
}

/// <summary>The words in a <see cref="Bundle"/>, English unless you take <see cref="Polish"/>. Change what you like: <c>new() { Name = "Exhibit" }</c>.</summary>
public sealed record BundleWords
{
    /// <summary>The words in Polish: "Załącznik 3, str. 2 z 5".</summary>
    public static BundleWords Polish { get; } = new()
    {
        Stamp = page => $"Załącznik {page.Enclosure}, str. {page.Number} z {page.Count}", Contents = "Spis załączników", Number = "Nr", Name = "Załącznik", Pages = "Strony", Part = "Część",
        PartOf = (part, parts) => $"Część {part} z {parts}",
    };

    /// <summary>What a stamp says beside the number of the page in the bundle, such as "Enclosure 3, page 2 of 5".</summary>
    public Func<BundlePage, string> Stamp { get; init; } = page => $"Enclosure {page.Enclosure}, page {page.Number} of {page.Count}";

    /// <summary>What stands above the contents when the bundle has no title, and what their bookmark says.</summary>
    public string Contents { get; init; } = "Contents";

    /// <summary>Above the numbers of the enclosures.</summary>
    public string Number { get; init; } = "No.";

    /// <summary>Above their names.</summary>
    public string Name { get; init; } = "Enclosure";

    /// <summary>Above the pages on which they are.</summary>
    public string Pages { get; init; } = "Pages";

    /// <summary>Above the parts in which they are, when there are several.</summary>
    public string Part { get; init; } = "Part";

    /// <summary>Which of several files this is.</summary>
    public Func<int, int, string> PartOf { get; init; } = (part, parts) => $"Part {part} of {parts}";
}

/// <summary>A page to be stamped.</summary>
public sealed record BundlePage
{
    /// <summary>Which enclosure it belongs to, from 1.</summary>
    public required int Enclosure { get; init; }

    /// <summary>The name of the enclosure.</summary>
    public required string Name { get; init; }

    /// <summary>Which page of the enclosure it is, from 1.</summary>
    public required int Number { get; init; }

    /// <summary>How many pages the enclosure has.</summary>
    public required int Count { get; init; }

    /// <summary>Which page of the bundle it is. The contents have the first numbers, and in a bundle of several parts the count goes on from one to the next.</summary>
    public required int NumberInBundle { get; init; }

    /// <summary>How many pages the bundle has.</summary>
    public required int CountInBundle { get; init; }

    /// <summary>Its size as one sees it.</summary>
    public required PageSize Size { get; init; }
}

/// <summary>What there is to say about an enclosure in a list.</summary>
public sealed record BundleEntry
{
    /// <summary>Which enclosure it is, from 1.</summary>
    public required int Number { get; init; }

    /// <summary>Its name.</summary>
    public required string Name { get; init; }

    /// <summary>The number of its first page in the bundle.</summary>
    public required int FirstPage { get; init; }

    /// <summary>The number of its last page in the bundle.</summary>
    public required int LastPage { get; init; }

    /// <summary>The part it starts in, from 1.</summary>
    public required int FirstPart { get; init; }

    /// <summary>The part it ends in. Another one only when the enclosure had to be divided.</summary>
    public required int LastPart { get; init; }

    /// <summary>
    /// Give it to a <see cref="Link"/> in the contents, and the link leads to the first page of the enclosure in the same file. Null when none of its pages is there. It
    /// works nowhere else.
    /// </summary>
    public string? Address { get; init; }

    /// <summary>Whether its file was damaged, so that something may be missing, see <see cref="OpenResult.Opened.Repaired"/>. Always false for pages that you opened yourself.</summary>
    public bool Repaired { get; init; }

    /// <summary>Whether its author asked not to change the file, see <see cref="OpenResult.Opened.Restricted"/>. Always false for pages that you opened yourself.</summary>
    public bool Restricted { get; init; }
}
