namespace Druk.Formulas;

/// <summary>The formula cannot be set. Caught before it leaves the library.</summary>
internal sealed class WrongFormulaException(string message) : Exception(message);

/// <summary>Something in a formula, as it was written.</summary>
internal abstract class Node
{
    public Kind Kind { get; set; }

    public Colour? Colour { get; init; }

    /// <summary>Where in the source it begins, for saying where a mistake is.</summary>
    public int At { get; init; }
}

/// <summary>Things one after another.</summary>
internal sealed class Row : Node
{
    public List<Node> Nodes { get; } = [];

    /// <summary>Whether it stands in a line of words, where sums are small also when the formula around has a line of its own.</summary>
    public bool IsInText { get; set; }
}

/// <summary>A letter, a digit or a sign.</summary>
internal sealed class Letter(int character) : Node
{
    public int Character => character;

    /// <summary>Whether it is a part of a word, whose letters are kerned.</summary>
    public bool InWord { get; init; }
}

/// <summary>Words that are not mathematics: <c>\text</c> and names of functions.</summary>
internal sealed class Words(string text) : Node
{
    public string Text => text;

    public bool Bold { get; init; }

    public bool Italic { get; init; }

    /// <summary>Letters without serifs or all of one width, which are those of the font of the formula.</summary>
    public Alphabet Alphabet { get; init; }

    /// <summary>Whether it is the name of a function, which is always in the font of the formula.</summary>
    public bool IsName { get; init; }
}

/// <summary>Room, in sizes of the letters.</summary>
internal sealed class Space(double width) : Node
{
    public double Width => width;
}

/// <summary>From here on, letters are of this size.</summary>
internal sealed class Resize(Size size) : Node
{
    public Size Size => size;
}

/// <summary>Where limits stand.</summary>
internal enum Limits { None, InDisplay, Always }

/// <summary>Something that is an operator only by what it is used for: <c>\operatorname</c>, <c>\mathop</c>.</summary>
internal sealed class Operator(Node name) : Node
{
    public Node Name => name;

    public Limits Limits { get; set; }
}

/// <summary>Superscripts and subscripts, or limits.</summary>
internal sealed class Scripted(Node body) : Node
{
    public Node Body => body;

    public Row? Above { get; set; }

    public Row? Below { get; set; }
}

internal sealed class Fraction(Row above, Row below) : Node
{
    public Row Above => above;

    public Row Below => below;

    public bool HasLine { get; init; } = true;

    /// <summary>Brackets around it, as a binomial coefficient has them.</summary>
    public (int Open, int Close) Brackets { get; init; }

    public Size? Size { get; init; }

    /// <summary>Whether what stands above and below keeps the size of the fraction, as in a continued one.</summary>
    public bool IsContinued { get; init; }
}

internal sealed class Root(Row inside, Row? degree) : Node
{
    public Row Inside => inside;

    public Row? Degree => degree;
}

/// <summary>Brackets as high as what they hold.</summary>
internal sealed class Fence(List<Row> parts, List<int> marks) : Node
{
    /// <summary>What stands between the marks.</summary>
    public List<Row> Parts => parts;

    /// <summary>The brackets, one more than there are parts. 0 is one that is not seen.</summary>
    public List<int> Marks => marks;
}

/// <summary>A bracket of a given size: <c>\big</c> and the like, from 1 to 4.</summary>
internal sealed class Big(int character, int level) : Node
{
    public int Character => character;

    public int Level => level;
}

/// <summary>A sign over or under something.</summary>
internal sealed class Accent(int mark, Row body) : Node
{
    public int Mark => mark;

    public Row Body => body;

    public bool IsUnder { get; init; }

    /// <summary>Whether it grows with what it stands over, and whether it has to be as wide: a brace does, a hat only comes near.</summary>
    public (bool Grows, bool Covers) Width { get; init; }
}

/// <summary>A line along something.</summary>
internal sealed class Ruled(Row body, Ruling ruling) : Node
{
    public Row Body => body;

    public Ruling Ruling => ruling;
}

internal enum Ruling { Over, Under, Box, Rising, Falling, Cross, Not }

/// <summary>Something small over or under something else.</summary>
internal sealed class Stack(Node body) : Node
{
    public Node Body => body;

    public Row? Above { get; init; }

    public Row? Below { get; init; }

    /// <summary>Whether the middle is an arrow that grows with what stands there.</summary>
    public bool Grows { get; init; }
}

/// <summary>Room as large as something that is not seen.</summary>
internal sealed class Phantom(Row body, bool wide, bool high) : Node
{
    public Row Body => body;

    public bool Wide => wide;

    public bool High => high;

    /// <summary>Whether it is seen all the same, and only its room is not counted.</summary>
    public bool IsSeen { get; init; }
}

/// <summary>What an environment looks like.</summary>
internal enum GridLook { Matrix, Small, Cases, DisplayCases, Aligned, Gathered, Array, Lines }

/// <summary>Rows and columns.</summary>
internal sealed class Grid(List<List<Row>> rows, GridLook look) : Node
{
    public List<List<Row>> Rows => rows;

    public GridLook Look => look;

    /// <summary>How the columns are aligned: l, c or r for each. Further ones are like the last.</summary>
    public string Columns { get; init; } = "c";

    public (int Open, int Close) Brackets { get; init; }

    /// <summary>Between which columns lines stand: the number of columns before each.</summary>
    public List<int> Uprights { get; init; } = [];

    /// <summary>Over which rows lines run: the number of rows before each.</summary>
    public List<int> Lines { get; init; } = [];

    /// <summary>More room asked for after a row, in sizes of the letters.</summary>
    public Dictionary<int, double> Gaps { get; init; } = [];
}

/// <summary>How large things are: on a line of their own, in text, in a script, and in a script of a script.</summary>
internal enum Size { Display, Text, Script, Smallest }
