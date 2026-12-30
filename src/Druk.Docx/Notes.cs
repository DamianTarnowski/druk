using Druk.Layout;

namespace Druk.Docx;

/// <summary>A step on the way to a place in the document. Written out only when somebody asks, because there is one for every cell.</summary>
internal readonly record struct Step(string Name, int Index = -1, string? Inner = null, int Within = 0)
{
    public override string ToString() => (Index < 0 ? Name : $"{Name}[{Index}]") + (Inner is null ? "" : $".{Inner}[{Within}]");

    /// <summary>The whole way, or null when it has no steps.</summary>
    public static string? Join(IEnumerable<Step> steps) => string.Join('.', steps) is { Length: > 0 } way ? way : null;
}

/// <summary>What the file shows otherwise than the document asks. The same thing is told once, however many times it comes up.</summary>
internal sealed class Notes(Func<string?> where)
{
    private readonly Dictionary<(DocxChangeKind, string), int> _known = [];
    private readonly List<DocxChange> _changes = [];
    private const int Most = 1000;

    public IReadOnlyList<DocxChange> All => _changes;

    public void Add(DocxChangeKind kind, string message, bool placed = true)
    {
        if (_known.TryGetValue((kind, message), out var at)) _changes[at] = _changes[at] with { Count = _changes[at].Count + 1 };
        else if (_changes.Count < Most)
        {
            _known[(kind, message)] = _changes.Count;
            _changes.Add(new(kind, message) { Where = placed ? where() : null });
        }
    }

    /// <summary>A colour as six digits. Word has no letters or lines to be seen through, so such a colour becomes what it looks like on white paper.</summary>
    public int Solid(Colour colour)
    {
        RefusedException.Check(colour.Opacity, "The opacity of a colour", 0, 1);
        if (colour.Opacity < 1) Add(DocxChangeKind.Opacity, "A colour that can be seen through is written as it looks on white paper.");
        return Mix(colour.Red) << 16 | Mix(colour.Green) << 8 | Mix(colour.Blue);

        int Mix(byte value) => (int)Math.Round(255 + (value - 255) * colour.Opacity, MidpointRounding.AwayFromZero);
    }
}
