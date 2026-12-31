namespace Druk;

/// <summary>
/// One change to a Word file. Paragraphs are called by their numbers in <see cref="WordFile.Paragraphs"/>, and all edits of one call speak of the file as it was before the first of
/// them, so no number moves.
/// </summary>
public abstract record WordEdit
{
    private WordEdit() { }

    /// <summary>What a comment next to the change says, for example why it is made. There is none without it.</summary>
    public string? Comment { get; init; }

    /// <summary>Whether its text comes from a file, where it may begin with what looks like the number that Word writes.</summary>
    internal bool IsExact { get; init; }

    /// <summary>Changes the words of a paragraph. Only those that differ are marked, and all others keep their look.</summary>
    /// <param name="Paragraph">The number of the paragraph.</param>
    /// <param name="Text">What it is to say, or what comes in the place of <see cref="Old"/>. <c>\n</c> ends a line inside the paragraph.</param>
    public sealed record Replace(int Paragraph, string Text) : WordEdit
    {
        /// <summary>The words that <see cref="Text"/> replaces, as they stand in the paragraph. They must stand there once. Without them it is the whole paragraph.</summary>
        public string? Old { get; init; }
    }

    /// <summary>Takes a paragraph out.</summary>
    /// <param name="Paragraph">The number of the paragraph.</param>
    public sealed record Delete(int Paragraph) : WordEdit;

    /// <summary>Puts a new paragraph in. Several at one place stand in the order of the edits.</summary>
    /// <param name="Paragraph">The number of the paragraph behind which it comes.</param>
    /// <param name="Text">What it says, without the number that Word writes before it.</param>
    public sealed record Insert(int Paragraph, string Text) : WordEdit
    {
        /// <summary>Whether it comes before that paragraph, not behind it.</summary>
        public bool Before { get; init; }

        /// <summary>The number of the paragraph whose look and numbering it takes. Without it that is the one it stands next to.</summary>
        public int? Like { get; init; }

        /// <summary>Whether a list of its own begins with it, counted from the beginning, instead of going on with that of the paragraph it is like. New ones right behind it that are like the same paragraph go on with the new list.</summary>
        public bool Restarts { get; init; }
    }

    /// <summary>Writes a comment and changes nothing.</summary>
    /// <param name="Paragraph">The number of the paragraph.</param>
    /// <param name="Text">What it says. <c>\n</c> begins a new paragraph in it.</param>
    public sealed record Remark(int Paragraph, string Text) : WordEdit
    {
        /// <summary>The words it is about, as they stand in the paragraph. They must stand there once. Without them it is the whole paragraph.</summary>
        public string? Quote { get; init; }
    }
}

/// <summary>What another version of a file says otherwise.</summary>
/// <param name="Edits">What has to be done to the file so that it says the same. All of them can be made.</param>
/// <param name="Notices">What differs and cannot be shown as a change, for people: a new row of a table, for example, or words that are locked.</param>
public sealed record WordComparison(IReadOnlyList<WordEdit> Edits, IReadOnlyList<string> Notices);

/// <summary>Whose changes these are.</summary>
public sealed record WordReviseOptions
{
    /// <summary>The name that Word shows next to them.</summary>
    public required string Author { get; init; }

    /// <summary>The letters that Word shows in some places instead of the name. Without them they are made from it.</summary>
    public string? Initials { get; init; }

    /// <summary>When they are made. Word shows the time that is on this clock. Nothing is said about it unless you give it, because the same work gives the same file.</summary>
    public DateTimeOffset? Time { get; init; }
}

/// <summary>The file with the changes, or all the reasons why there is none.</summary>
public abstract record WordReviseResult
{
    private WordReviseResult() { }

    /// <summary>All edits are in the file.</summary>
    /// <param name="Bytes">The new file.</param>
    /// <param name="Notices">What went otherwise than one may think, for people.</param>
    public sealed record Done(byte[] Bytes, IReadOnlyList<WordProblem> Notices) : WordReviseResult;

    /// <summary>Not one of the edits is in a file, because some of them cannot be.</summary>
    /// <param name="Problems">All that is wrong, so that it can be mended at once.</param>
    public sealed record Rejected(IReadOnlyList<WordProblem> Problems) : WordReviseResult;
}

/// <summary>Something about an edit, or about the file.</summary>
/// <param name="Kind">What it is, for the program.</param>
/// <param name="Edit">Which edit, from 0 in the order they were given, or -1 when it is about the whole file.</param>
/// <param name="Message">What it is, for people and for models.</param>
public sealed record WordProblem(WordProblemKind Kind, int Edit, string Message);

/// <summary>What a <see cref="WordProblem"/> is about.</summary>
public enum WordProblemKind
{
    /// <summary>There is no paragraph with this number.</summary>
    NoParagraph,

    /// <summary>The words that are to be replaced or spoken of do not stand in the paragraph.</summary>
    NotFound,

    /// <summary>The words stand in the paragraph more than once.</summary>
    FoundTwice,

    /// <summary>Two edits want the same place.</summary>
    Clash,

    /// <summary>The text is empty where it must not be, holds characters that no file can have, or begins with the number that Word writes by itself.</summary>
    Text,

    /// <summary>A list is to begin with the new paragraph, and the one that it is like has no number.</summary>
    List,

    /// <summary>The place cannot be changed: it is locked, or Word writes it by itself.</summary>
    Locked,

    /// <summary>The whole file cannot be changed: it is protected or signed.</summary>
    Protected,

    /// <summary>A notice: the edit asks for what is there already.</summary>
    Same,

    /// <summary>A notice: a field, such as a reference or a date, has become plain text, and Word will not bring it up to date any more.</summary>
    Field,

    /// <summary>A notice: a picture or the mark of a note went with the words around it.</summary>
    Thing,

    /// <summary>A notice: an empty paragraph stays where one was taken out, because something has to stand there.</summary>
    Empty,
}
