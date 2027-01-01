namespace Druk;

/// <summary>What happened to a piece of text between two versions of a document.</summary>
public enum ChangeKind
{
    /// <summary>It is new.</summary>
    Inserted,

    /// <summary>It is gone. The document still shows it, so that readers see what was there.</summary>
    Deleted,
}

/// <summary>
/// Marks text as new or as gone. In a PDF it looks as <see cref="MarkupStyles.Inserted"/> and <see cref="MarkupStyles.Deleted"/> say; in a Word file it is a tracked
/// change that somebody can accept or reject. <see cref="Document.ChangesSince"/> makes such marks out of two versions.
/// </summary>
/// <param name="Kind">Whether it is new or gone.</param>
public sealed record TextChange(ChangeKind Kind)
{
    private readonly Moment? _time;

    /// <summary>Whose change it is. Left out, Word shows the author of the document.</summary>
    public string? Author { get; init; }

    /// <summary>When it was made. Nothing is said unless given, because the same document always gives the same file.</summary>
    public DateTimeOffset? Time { get => _time?.Time; init => _time = Moment.Of(value); }
}

/// <summary>
/// A remark about a piece of text, for whoever works on the document. In a Word file it is a comment; in a PDF the text is marked, and the remark opens when a reader
/// points at it. It is not printed. One object is one remark, even when it stands around several pieces of text; a Word file then shows it at the first paragraph.
/// </summary>
/// <param name="Text">What it says. <c>\n</c> starts a new line.</param>
public sealed record Comment(string Text)
{
    private readonly Moment? _time;

    /// <summary>Whose remark it is. Left out, it is that of the author of the document.</summary>
    public string? Author { get; init; }

    /// <summary>When it was made. Nothing is said unless given.</summary>
    public DateTimeOffset? Time { get => _time?.Time; init => _time = Moment.Of(value); }
}

/// <summary>How the pages show what is there only while a document is worked on. A style lays itself over that of the text, so its colour wins.</summary>
public sealed record MarkupStyles
{
    /// <summary>New text. Blue and underlined unless set.</summary>
    public TextStyle Inserted { get; init; } = new() { Colour = new(11, 87, 208), Underline = true };

    /// <summary>Text that is gone. Red and struck through unless set.</summary>
    public TextStyle Deleted { get; init; } = new() { Colour = new(179, 38, 30), Strike = true, Underline = false };

    /// <summary>Text with a <see cref="Comment"/>. On light orange unless set. A Word file has a look of its own for it.</summary>
    public TextStyle Comment { get; init; } = new() { Highlight = new(255, 224, 178) };

    /// <summary>What stands for a <see cref="Blank"/>. On light yellow unless set.</summary>
    public TextStyle Blank { get; init; } = new() { Highlight = new(255, 241, 118) };
}

/// <summary>Two versions of a document in one.</summary>
/// <param name="Document">The new version, with what was in the old one and is gone. <see cref="Druk.Document.AcceptChanges"/> gives the new one back, and <see cref="Druk.Document.RejectChanges"/> what the old one said.</param>
/// <param name="Changes">What is different, from the top. Empty when both say the same.</param>
public sealed record Comparison(Document Document, IReadOnlyList<DocumentChange> Changes)
{
    /// <summary>Whether there are more differences than <see cref="Changes"/> tells, which are at most ten thousand. The <see cref="Document"/> shows all of them.</summary>
    public bool IsTruncated { get; init; }
}

/// <summary>One difference between two versions of a document.</summary>
/// <param name="Before">What the old version said. Empty when something was added.</param>
/// <param name="After">What the new version says. Empty when something was taken out.</param>
public sealed record DocumentChange(string Before, string After)
{
    /// <summary>Where in <see cref="Comparison.Document"/> it is, such as <c>Body[4].Items[2]</c>.</summary>
    public string? Where { get; init; }

    /// <summary>The heading under which it stands, with its number.</summary>
    public string? Section { get; init; }

    /// <summary>The whole new text of the paragraph it is in. Null when all of a block came or went.</summary>
    public string? Text { get; init; }
}
