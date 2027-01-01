namespace Druk;

/// <summary>Why a Word file cannot be opened.</summary>
public enum WordRejection
{
    /// <summary>It is no Word file, or it is damaged.</summary>
    Damaged,

    /// <summary>It is locked with a password, or it is one of the old kind (.doc). Both look the same from outside.</summary>
    LockedOrOld,

    /// <summary>It is larger than any Word file that people write.</summary>
    TooLarge,
}

/// <summary>A Word file that is open, or the reason there is none.</summary>
public abstract record WordOpenResult
{
    private WordOpenResult() { }

    /// <summary>The file is open.</summary>
    /// <param name="File">What it says.</param>
    public sealed record Opened(WordFile File) : WordOpenResult;

    /// <summary>The file cannot be opened.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for people.</param>
    public sealed record Rejected(WordRejection Reason, string Message) : WordOpenResult;
}

/// <summary>In which part of a Word file a paragraph stands.</summary>
public enum WordPlace
{
    /// <summary>In the text itself, also in its tables.</summary>
    Body,

    /// <summary>In a note at the bottom of a page.</summary>
    Footnote,

    /// <summary>In a note at the end.</summary>
    Endnote,

    /// <summary>At the top of pages.</summary>
    Header,

    /// <summary>At the bottom of pages.</summary>
    Footer,

    /// <summary>In a box that floats on a page. Its text can be read, but not changed.</summary>
    TextBox,
}

/// <summary>A paragraph of a Word file.</summary>
/// <param name="Number">What an edit calls it: its place among all paragraphs of the file, from 1. Empty ones count as well.</param>
/// <param name="Text">What it says when all changes that are marked in it are accepted. A tab is a tab, and the end of a line inside the paragraph is <c>\n</c>. Pictures, formulas and the marks of notes are not in it.</param>
public sealed record WordParagraph(int Number, string Text)
{
    /// <summary>
    /// The same text, sign by sign, with the digits that stand above or below the line as such: <c>art. 417¹</c> and <c>H₂O</c>, where <see cref="Text"/> has <c>art. 4171</c> and
    /// <c>H2O</c>. Nothing when there are none. The words that an edit looks for may be written in both ways.
    /// </summary>
    public string? Raised { get; init; }

    /// <summary>What Word writes before it by itself, such as <c>§ 3</c>, <c>2)</c> or <c>•</c>. It is not in the text, and a text that is put in must not have it.</summary>
    public string? Label { get; init; }

    /// <summary>The level of a heading from 1 to 9, or 0 for any other paragraph.</summary>
    public int Heading { get; init; }

    /// <summary>Where it stands.</summary>
    public WordPlace Place { get; init; }

    /// <summary>The cell of a table that it stands in, if it does.</summary>
    public WordCell? Cell { get; init; }

    /// <summary>What it said before the changes that are marked in it, by whomever, or nothing when there are none.</summary>
    public string? Before { get; init; }

    /// <summary>The same as <see cref="Raised"/> for <see cref="Before"/>.</summary>
    public string? RaisedBefore { get; init; }

    /// <summary>Whether something stands in it that is not in the text: a picture, a formula, a box to tick, the mark of a note, or a field that says something only by its code.</summary>
    public bool HasMore { get; init; }

    /// <summary>
    /// Whether its end is marked as deleted, so that it and the paragraph behind it are one as soon as that is accepted. Whatever is put in behind it comes behind both.
    /// </summary>
    public bool JoinsNext { get; init; }

    /// <summary>The words in it that Word hides, or nothing when all can be seen. They are in the text as well, and whoever reads the file on paper or on the screen does not know of them.</summary>
    public string? Hidden { get; init; }

    /// <summary>Why it cannot be changed, for people, or nothing when it can.</summary>
    public string? Lock { get; init; }
}

/// <summary>How <see cref="WordFile.ToText"/> writes what a Word file says.</summary>
public sealed record WordTextOptions
{
    /// <summary>
    /// Whether it is Markdown, which language models read best: headings with <c>#</c>, lists, and tables in which every cell stands in its column. Otherwise every paragraph is a
    /// line, and so is every row of a table, with <c> | </c> between its cells.
    /// </summary>
    public bool Markdown { get; init; }

    /// <summary>
    /// Whether the changes that are marked in the file are seen, in the signs of CriticMarkup: <c>{++new++}</c> and <c>{--gone--}</c>, with the name of whoever made them behind, as
    /// in <c>{&gt;&gt;Ada Example&lt;&lt;}</c>. Otherwise all of them count as made.
    /// </summary>
    public bool Changes { get; init; }

    /// <summary>Whether the comments are there as well: <c>{==words==}{&gt;&gt;Ada Example: what is said of them&lt;&lt;}</c>.</summary>
    public bool Comments { get; init; }
}

/// <summary>A cell of a table in a Word file. Every number is counted from 1.</summary>
/// <param name="Table">Which table of the file it is.</param>
/// <param name="Row">The row.</param>
/// <param name="Column">Which cell of that row. Where cells are joined, it is not the column.</param>
public readonly record struct WordCell(int Table, int Row, int Column);

/// <summary>A change that is marked in a Word file.</summary>
/// <param name="Paragraph">The number of the paragraph.</param>
/// <param name="Kind">Whether the text came or went.</param>
/// <param name="Text">The text. It is empty when only the end of the paragraph came or went, so that two became one or one two.</param>
public sealed record WordChange(int Paragraph, ChangeKind Kind, string Text)
{
    /// <summary>Who made it, as the file says.</summary>
    public string? Author { get; init; }

    /// <summary>When, as the file says. Word writes the time on the clock of the author without saying of which zone it is.</summary>
    public DateTime? Time { get; init; }
}

/// <summary>A part of a text, for a search by meaning or for a language model that cannot read all of it.</summary>
/// <param name="Text">What it says, in itself a whole: the rows of a table have the first one over them, and the notes stand behind the words that refer to them. A note for which there is no room there is a passage of its own.</param>
/// <param name="First">The <see cref="WordParagraph.Number"/> of its first paragraph, or of the one in the middle of which it begins. Paragraphs of which it has no word do not count.</param>
/// <param name="Last">The number of the last one. Parts of one long paragraph all have the same, and parts of one row those of the whole row. A note has the numbers of the words that refer to it.</param>
public sealed record WordPassage(string Text, int First, int Last)
{
    /// <summary>The headings and clauses it stands under, the highest first, such as "II. Rent" and "§ 5 Late payment". They tell whoever reads the passage where it comes from. What is looked for by its meaning is better the text alone.</summary>
    public IReadOnlyList<string> Above { get; init; } = [];
}

/// <summary>A comment in a Word file.</summary>
/// <param name="Paragraph">The number of the paragraph in which it begins, or 0 when it belongs to nothing.</param>
/// <param name="Quote">The words it is about, as far as they stand in that paragraph.</param>
/// <param name="Text">What it says.</param>
public sealed record WordComment(int Paragraph, string Quote, string Text)
{
    /// <summary>Who wrote it, as the file says.</summary>
    public string? Author { get; init; }

    /// <summary>When, as <see cref="WordChange.Time"/>.</summary>
    public DateTime? Time { get; init; }
}
