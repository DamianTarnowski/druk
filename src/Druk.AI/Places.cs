using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Druk.AI;

/// <summary>
/// Which place of the answer every place of the document comes from. A place is written as Druk does, such as <c>Body[4].Blocks[1].Rows[*].Cells[*]</c>. An index that is a star goes
/// over to the path in the JSON, and one that is a question mark does not matter. Of two that fit equally well the later one counts.
/// </summary>
internal sealed partial class Places
{
    private const int Star = -1, Any = -2;

    private readonly record struct Step(string Name, int Index);

    private readonly List<(Step[] Steps, string Path)> _all = [];
    private readonly Dictionary<string, List<(string Path, string Text)>> _notes = new(StringComparer.Ordinal); // those that a text refers to, by its path

    public void Add(string where, string path) => _all.Add((Steps(where), path));

    /// <summary>Remembers that a note stands with a text: Druk finds what is wrong with it there.</summary>
    public void Note(string text, string path, string words)
    {
        if (!_notes.TryGetValue(text, out var all)) _notes[text] = all = [];
        if (all.Count < 100) all.Add((path, words));
    }

    private static Step[] Steps(string where) =>
        [.. Parts().Matches(where).Select(match => new Step(match.Groups[1].Value, match.Groups[2].Value switch { "" => Any, "*" => Star, "?" => Any, var index => int.TryParse(index, CultureInfo.InvariantCulture, out var number) ? number : Any }))];

    [GeneratedRegex(@"([A-Za-z]+)(?:\[([0-9]+|\*|\?)\])?")]
    private static partial Regex Parts();

    /// <summary>Another name for a path, when the model has not written the JSON itself but changes to it.</summary>
    public Func<string, string>? Named { get; set; }

    public string Find(string? where) => Named is null ? Path(where) : Named(Path(where));

    private string Path(string? where)
    {
        if (where is null) return "$";
        var asked = Steps(where);
        (Step[] Steps, string Path)? best = null;
        foreach (var one in _all) if (one.Steps.Length <= asked.Length && one.Steps.Length >= (best?.Steps.Length ?? 1) && Fits(one.Steps)) best = one;
        if (best is not var (steps, path)) return "$";
        var (said, from) = (new StringBuilder(), 0);
        for (var i = 0; i < steps.Length; i++)
        {
            if (steps[i].Index != Star || path.IndexOf('*', from) is not (>= 0 and var star)) continue;
            said.Append(path, from, star - from).Append(CultureInfo.InvariantCulture, $"{asked[i].Index}");
            from = star + 1;
        }
        return said.Append(path, from, path.Length - from).ToString();

        bool Fits(Step[] steps)
        {
            for (var i = 0; i < steps.Length; i++) if (steps[i].Name != asked[i].Name || steps[i].Index >= 0 && steps[i].Index != asked[i].Index || steps[i].Index == Star && asked[i].Index < 0) return false;
            return true;
        }
    }

    public DocumentJsonResult.Rejected Explain(PdfResult.Rejected refused)
    {
        var problems = new List<DocumentProblem>();
        foreach (var one in refused.Others.Prepend(refused))
        {
            var path = Path(one.Where);
            if (one.Reason is DocumentRejection.MissingCharacter or DocumentRejection.UnknownScript && _notes.TryGetValue(path, out var notes) && Code().Match(one.Message) is { Success: true } code
                && int.Parse(code.ValueSpan[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) is var value && Rune.IsValid(value) && notes.Find(note => note.Text.Contains(new Rune(value).ToString(), StringComparison.Ordinal)) is { Path: { } other })
                path = other;
            var problem = new DocumentProblem(Named is null ? path : Named(path), Say(one));
            if (!problems.Contains(problem)) problems.Add(problem);
        }
        return new(problems) { Edits = Named is not null };
    }

    [GeneratedRegex(@"U\+[0-9A-F]{4,6}")]
    private static partial Regex Code();

    /// <summary>What Druk said, without the advice for whoever writes the program, and with some for whoever writes the text.</summary>
    public static string Say(PdfResult.Rejected refused)
    {
        var first = refused.Message.IndexOf(". ", StringComparison.Ordinal);
        var what = first < 0 ? refused.Message : refused.Message[..(first + 1)];
        return refused.Reason switch
        {
            DocumentRejection.MissingCharacter or DocumentRejection.UnknownScript => what + " Write it with other characters, or leave it out.",
            DocumentRejection.TooLarge => what + " Use fewer columns, shorter words or less text in one place.",
            DocumentRejection.TooManyPages or DocumentRejection.TooMuchWork => what + " Write a shorter document.",
            DocumentRejection.TooMuchForQrCode => what + " Give a shorter one.",
            DocumentRejection.CannotDraw => what + " Use fewer or shorter names, another kind of chart, or a table.",
            _ => refused.Message,
        };
    }
}
