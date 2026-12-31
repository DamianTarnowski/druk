namespace Druk.Marked;

/// <summary>What a block of Markdown is.</summary>
internal enum Kind { Document, Quote, List, Item, Paragraph, Heading, Code, Html, Break, Table, Note, Formula }

/// <summary>A block of Markdown: a container with others in it, or a leaf with text.</summary>
internal sealed class Node(Kind kind, Node? parent)
{
    public Kind Kind { get; set; } = kind;

    public Node? Parent { get; } = parent;

    public List<Node> Kids { get; } = [];

    /// <summary>The lines of a leaf.</summary>
    public System.Text.StringBuilder Text { get; } = new();

    public bool Open { get; set; } = true;

    /// <summary>The level of a heading, or the first number of a list.</summary>
    public int Number { get; set; }

    /// <summary>The bullet of a list, or what stands after its numbers.</summary>
    public char Mark { get; set; }

    public bool Ordered { get; set; }

    /// <summary>Whether the paragraphs of a list stand apart.</summary>
    public bool Loose { get; set; }

    /// <summary>How far the contents of an item stand from where the list does.</summary>
    public int Indent { get; set; }

    /// <summary>Whether an item is something to do, and whether it is done.</summary>
    public bool? Done { get; set; }

    /// <summary>Whether code stands between fences, with how many characters of which kind and how far in they are.</summary>
    public (char Mark, int Length, int Indent)? Fence { get; set; }

    /// <summary>The language of code, or the name of a note, or what a formula ends with.</summary>
    public string Info { get; set; } = "";

    /// <summary>Which of the seven ways to begin HTML it was.</summary>
    public int HtmlKind { get; set; }

    /// <summary>The lines of the text it begins and ends in.</summary>
    public int Start { get; set; }

    public int End { get; set; }

    /// <summary>Where in <see cref="Text"/> the last line begins, and where the last one that is not empty ends.</summary>
    public int LastLine { get; set; }

    public int Filled { get; set; }

    /// <summary>How the columns of a table stand.</summary>
    public Align?[] Columns { get; set; } = [];

    /// <summary>The rows of a table, the header first. The others may have fewer cells.</summary>
    public List<string[]> Rows { get; } = [];

    /// <summary>The lines of the rows that had more cells than the header.</summary>
    public List<int> Longer { get; } = [];

    /// <summary>What <see cref="Text"/> says, once it has been read.</summary>
    public List<Piece> Pieces { get; set; } = [];
}

/// <summary>What a piece of a line is. Those that open something have one that closes it, and pairs never cross.</summary>
internal enum Mark { Text, Code, Html, SoftBreak, HardBreak, OpenEmphasis, CloseEmphasis, OpenStrong, CloseStrong, OpenStrike, CloseStrike, OpenLink, CloseLink, OpenImage, CloseImage, Note, Formula, AloneFormula }

/// <summary>A piece of a line, in a flat list: text can ask for any depth, and a list needs no recursion.</summary>
/// <param name="Mark">What it is.</param>
/// <param name="Value">Its text, or where a link leads, or the name of a note.</param>
/// <param name="Title">The title of a link, or what stood in front of a formula.</param>
internal readonly record struct Piece(Mark Mark, string Value = "", string? Title = null);
