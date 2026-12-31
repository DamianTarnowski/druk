using System.Text;

namespace Druk;

/// <summary>An element of the file, or an attribute, whose name then begins with <c>@</c>. An element of a foreign namespace is called <c>{namespace}name</c>.</summary>
internal sealed class Node(string name, int number)
{
    private static readonly List<Node> None = [];

    public string Name => name;

    /// <summary>Which it is in the whole file, counted from 0, so that whoever goes through the tree can remember what was seen.</summary>
    public int Number => number;

    private string _text = "";
    private StringBuilder? _more;

    public string Text => _text;

    /// <summary>Adds text. A file may have it in very many pieces, so they are not put together one by one but by <see cref="Close"/>.</summary>
    public void Write(string piece)
    {
        if (_text.Length == 0 && _more is null) _text = piece;
        else (_more ??= new(_text)).Append(piece);
    }

    /// <summary>Adds the room between two pieces of text, which is no room between elements.</summary>
    public void Space(string room)
    {
        if (_text.Length > 0 && !HasElements) Write(room);
    }

    /// <summary>Nothing is added after this, so that any number of threads can read it.</summary>
    public void Close()
    {
        if (_more is null) return;
        _text = _more.ToString();
        _more = null;
    }

    public List<Node> Parts { get; private set; } = None;

    public bool HasElements { get; private set; }

    public void Add(Node part)
    {
        if (ReferenceEquals(Parts, None)) Parts = [];
        Parts.Add(part);
        HasElements |= part.Name[0] != '@';
    }

    /// <summary>The first part of this name.</summary>
    public Node? this[string wanted]
    {
        get
        {
            foreach (var part in Parts)
                if (part.Name == wanted) return part;
            return null;
        }
    }

    public IEnumerable<Node> All(string wanted) => Parts.Where(part => part.Name == wanted);

    /// <summary>Whether it has text and nothing else, not even an attribute.</summary>
    public bool IsOnlyText => Parts.Count == 0 && Line(Text) is not null;

    /// <summary>What it says, on one line, or nothing.</summary>
    public string? Said => HasElements ? null : Line(Text);

    /// <summary>What the part of this name says.</summary>
    public string? Say(string wanted) => this[wanted]?.Said;

    /// <summary>Text with one space wherever there was any room, as the types of the schema mean it.</summary>
    public static string? Line(string text)
    {
        var span = text.AsSpan().Trim();
        if (span.IsEmpty) return null;
        var tight = span.Length == text.Length;
        for (var i = 0; tight && i < text.Length; i++) tight = text[i] is not ('\n' or '\r' or '\t') && (text[i] != ' ' || text[i + 1] != ' ');
        return tight ? text : string.Join(' ', text.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } line ? line : null;
    }
}
