using Druk.Layout;

namespace Druk.Docx;

/// <summary>What the body, the headers and the footers of a document have in common.</summary>
internal sealed class Shared(Document document, Builder builder, Shaper shaper, Effort effort, Notes notes, Faces faces, Styles styles, Numbers numbers, List<Step> path)
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal); // of bookmarks, by the Id of a block
    private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase); // for Word they are the same with capitals and without
    private readonly Dictionary<string, string?> _said = new(StringComparer.Ordinal); // each Id with the header or footer it stands in, or null in the body
    private readonly Dictionary<string, string?> _wanted = new(StringComparer.Ordinal); // each Id that a link leads to, and where the first such link is
    private readonly Dictionary<Picture, string> _pictures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string, QrCorrection, int, Colour, Colour?), string> _codes = [];
    private int _number;

    public Document Document => document;
    public Builder Builder => builder;
    public Shaper Shaper => shaper;
    public Effort Effort => effort;
    public Notes Notes => notes;
    public Faces Faces => faces;
    public Styles Styles => styles;
    public Numbers Numbers => numbers;

    /// <summary>Where in the document the work is, one step after another.</summary>
    public List<Step> Path => path;

    /// <summary>Files with pictures, in the order they came up.</summary>
    public List<(string Path, byte[] Bytes)> Pictures { get; } = [];

    /// <summary>A new number for something that needs one of its own in the whole file.</summary>
    public int Next() => ++_number;

    public void Normal(TextStyle look, double gap)
    {
        Style("Normal", look, Lengths.Twips(gap));
        for (var level = 1; level <= Math.Min(document.Headings.Count, 6); level++) Heading(level);
    }

    public ParagraphStyle Style(string name, TextStyle look, int after) => styles.Of(name, look, Letters, after);

    /// <summary>The style of headings of this level, for a place where text looks as in the body.</summary>
    public ParagraphStyle Heading(int level)
    {
        var look = builder.HeadingLook(new(level), new(styles.Normal.Look, Align.Left)).Style;
        return styles.Of($"heading {level}", look, Letters, styles.Normal.After, level);
    }

    public Letters Letters(TextStyle look) => Letters(look, faces.Of(look.Font!, look.Bold!.Value, look.Italic!.Value)[0]);

    public Letters Letters(TextStyle look, Face face)
    {
        var size = look.Size!.Value;
        if (size > 1638) notes.Add(DocxChangeKind.Size, "Letters are larger than 1638 points, the most that Word can have.");
        return new(face, notes.Solid(look.Colour!.Value), Lengths.Twips(look.LetterSpacing!.Value), Lengths.Halves(Math.Clamp(look.Rise!.Value, -Lengths.Most, Lengths.Most)), Math.Clamp(Lengths.Halves(size), 2, 3276), look.Underline!.Value, look.Strike!.Value);
    }

    /// <summary>The name of the bookmark for a block. Word allows letters, digits and underlines, 40 at most, and a letter first.</summary>
    public string Bookmark(string id)
    {
        if (_names.TryGetValue(id, out var known)) return known;
        var name = string.Concat(id.Take(30).Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '_'));
        if (name.Length == 0 || !char.IsAsciiLetter(name[0])) name = "b" + name;
        var free = name;
        for (var i = 2; !_taken.Add(free); i++) free = $"{name}_{i}";
        return _names[id] = free;
    }

    /// <summary>Says that a block with this Id stands here. False when it was there before, as part of a header that comes in more than one form.</summary>
    /// <param name="id">The Id.</param>
    /// <param name="edge">The file of the header or footer, or null in the body.</param>
    public bool Say(string id, string? edge)
    {
        if (_said.TryAdd(id, edge)) return true;
        return edge is null || _said[id] is not { } other || other == edge ? throw new RefusedException(PdfRejection.WrongLink, $"Two blocks have the Id '{id}'.") : false;
    }

    public void Want(string id)
    {
        if (!_wanted.ContainsKey(id)) _wanted[id] = Step.Join(path);
    }

    public void CheckLinks()
    {
        foreach (var (id, where) in _wanted)
        {
            if (_said.ContainsKey(id)) continue;
            path.Clear();
            if (where is not null) path.Add(new(where));
            throw Shaper.LeadsNowhere("#" + id);
        }
    }

    public string File(Picture picture)
    {
        if (_pictures.TryGetValue(picture, out var known)) return known;
        var (bytes, kind) = PictureFile.Of(picture);
        return _pictures[picture] = Keep(bytes, kind);
    }

    public string File(QrCode code, Codes.QrMatrix matrix)
    {
        var key = (code.Text ?? "", code.Correction, code.QuietZone, code.Colour, code.Background);
        return _codes.TryGetValue(key, out var known) ? known : _codes[key] = Keep(PictureFile.Of(matrix, code.QuietZone, code.Colour, code.Background), "png");
    }

    private string Keep(byte[] bytes, string kind)
    {
        var path = $"media/image{Pictures.Count + 1}.{kind}";
        Pictures.Add((path, bytes));
        return path;
    }
}
