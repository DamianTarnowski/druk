using Druk.Layout;
using Druk.Vector;

namespace Druk.Docx;

/// <summary>What the body, the headers and the footers of a document have in common.</summary>
internal sealed class Shared(Document document, Builder builder, Shaper shaper, Effort effort, Notes notes, Faces faces, Styles styles, Numbers numbers, List<Step> path, Func<Dictionary<string, (string Number, NumberStyle Style)>?> print)
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal); // of bookmarks, by the Id of a block
    private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase); // for Word they are the same with capitals and without
    private readonly Dictionary<string, string?> _said = new(StringComparer.Ordinal); // each Id with the header or footer it stands in, or null in the body
    private readonly Dictionary<string, string?> _wanted = new(StringComparer.Ordinal); // each Id that a link leads to, and where the first such link is
    private readonly Dictionary<Picture, string> _pictures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string, QrCorrection, int, Colour, Colour?), string> _codes = [];
    private readonly Dictionary<object, Sketch> _sketches = []; // by the form of a drawing, or by all that makes a barcode look as it does
    private Tracer? _tracer;
    private Dictionary<string, (string Number, NumberStyle Style)>? _pages; // on paper, once somebody has asked
    private bool _printed, _outlined;
    private int _number;

    public Document Document => document;
    public Builder Builder => builder;
    public Shaper Shaper => shaper;
    public Effort Effort => effort;
    public Notes Notes => notes;
    public Faces Faces => faces;
    public Styles Styles => styles;
    public Numbers Numbers => numbers;

    /// <summary>The numbers of headings, if Word counts them. It asks for all of them, so it has to wait until the first is written.</summary>
    public Outline? Outline
    {
        get
        {
            if (_outlined) return field;
            _outlined = true;
            return field = document.HeadingNumbers.Count == 0 ? null : Outline.Find(document, shaper.Chapters, effort);
        }
    }

    /// <summary>The notes at the bottom of pages.</summary>
    public required Footnotes Footnotes { get; set; }

    /// <summary>How wide the page is, and so the notes on it.</summary>
    public double NoteWidth
    {
        get;
        set => builder.NoteWidth = field = value;
    }

    /// <summary>Where in the document the work is, one step after another.</summary>
    public List<Step> Path => path;

    /// <summary>Files with pictures, in the order they came up. Drawings are made only when all is known of them, and so have no bytes yet.</summary>
    public List<(string Path, byte[]? Bytes, Sketch? Sketch)> Pictures { get; } = [];

    /// <summary>The language of the document, as Word writes it.</summary>
    public string? Language { get; init; }

    /// <summary>Whether a list of contents stands somewhere, for which headings need names.</summary>
    public bool Lists { get; init; }

    /// <summary>Whether long words are divided anywhere.</summary>
    public bool Divides { get; set; }

    /// <summary>Whether the number of some page is not known, so that Word has to find it.</summary>
    public bool Guesses { get; private set; }

    /// <summary>How many headings have been written.</summary>
    public int Passed { get; set; }

    /// <summary>A new number for something that needs one of its own in the whole file.</summary>
    public int Next() => ++_number;

    public void Normal(TextStyle look, double gap)
    {
        Style("Normal", look, Lengths.Twips(gap));
        for (var level = 1; level <= Math.Min(document.Headings.Count, 6); level++) Heading(level);
    }

    public ParagraphStyle Style(string name, TextStyle look, int after) => styles.Of(name, Plain(look), Letters, after);

    /// <summary>A look without what belongs to a place in the text and not to a style.</summary>
    private static TextStyle Plain(TextStyle look) => (look.Change ?? (object?)look.Comment) is null ? look : look with { Change = null, Comment = null };

    /// <summary>Whose work something is when nobody says so. Word itself writes this where a name has been taken out, and shows no change without one.</summary>
    public string Author(string? own) => Words.InAttribute(own) is { Length: > 0 } name ? name : Words.InAttribute(document.Author) is { Length: > 0 } author ? author : "Author";

    /// <summary>The remarks that stand beside the text in Word.</summary>
    public required Comments Comments { get; set; }

    /// <summary>
    /// The style of headings of this level, for a place where text looks as in the body. Word puts everything that has the style of a heading into its lists of
    /// contents, so headings that are not to be there have another.
    /// </summary>
    public ParagraphStyle Heading(int level, bool listed = true)
    {
        var look = builder.HeadingLook(new(level), new(styles.Normal.Look, Align.Left)).Style;
        return styles.Of($"{(listed ? "heading" : "Unlisted Heading")} {level}", look, Letters, styles.Normal.After, listed ? level : 10);
    }

    /// <summary>The style that a document has a name for, made for the first paragraph that asks for it.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="text">The look of its text.</param>
    /// <param name="look">What the paragraph is like.</param>
    /// <param name="before">The room above that it asks for, in twentieths of a point. The first on a page has none.</param>
    public ParagraphStyle? Own(string name, TextStyle text, Look look, int before) => styles.Own(name, (id, full) =>
        new(id, full, Plain(text), Letters(text), Lengths.Twips(look.After), Styles.Line(text), 0, null) { Before = before, First = Lengths.Twips(look.First), Align = look.Align });

    /// <summary>The style of the lines of a list of contents that lead to headings of this level.</summary>
    public ParagraphStyle Entry(int level, TextStyle look, double gap, Entry entry) => styles.Of($"toc {level}", Plain(look), Letters, Lengths.Twips(gap), entry: entry);

    /// <summary>The room above and below a block.</summary>
    public (double Before, double After) Room(Block block) => Builder.Room(document, block);

    /// <summary>A builder for trying something out. Whatever goes wrong in it stays in it.</summary>
    public Builder Trial() => new(document, shaper, builder.Effort) { NoteWidth = NoteWidth };

    /// <summary>Whether some pages have numbers other than in figures.</summary>
    public bool Lettered { get; set; }

    /// <summary>How many documents there are in this one.</summary>
    public int Parts { get; set; } = 1;

    /// <summary>Whether one of them has several sections for Word, which can count the pages of a section and of the whole file, and of nothing else.</summary>
    public bool Divided { get; set; }

    /// <summary>The number of the page on which this block starts in the PDF, as it is written, or nothing when there can be no PDF. Laid out for that only when somebody asks.</summary>
    public (string Number, NumberStyle Style)? PageOf(string id)
    {
        if (!_printed) (_printed, _pages) = (true, print());
        if (_pages?.GetValueOrDefault(id) is { Number: not null } place) return place;
        Guesses = true;
        return null;
    }

    public Letters Letters(TextStyle look) => Letters(look, faces.Of(look.Font!, look.Bold!.Value, look.Italic!.Value)[0]);

    public Letters Letters(TextStyle look, Face face)
    {
        var size = look.Size!.Value;
        if (size > 1638) notes.Add(DocxChangeKind.Size, "Letters are larger than 1638 points, the most that Word can have.");
        return new(face, notes.Solid(look.Colour!.Value), Lengths.Twips(look.LetterSpacing!.Value), Lengths.Halves(Math.Clamp(look.Rise!.Value, -Lengths.Most, Lengths.Most)), Math.Clamp(Lengths.Halves(size), 2, 3276), look.Underline!.Value, look.Strike!.Value, look.Unbroken == true, Spoken(look.Language), look.Highlight is { } behind ? notes.Solid(behind) : null);
    }

    private string? Spoken(string? own)
    {
        if (string.IsNullOrEmpty(own) || own == document.Language) return Language;
        if (Words.Language(own) is { } language) return language;
        notes.Add(DocxChangeKind.Language, "The language of a text is not written like pl-PL, so the file does not say which it is.");
        return Language;
    }

    /// <summary>The name of the bookmark at a heading or a point, such as Word itself gives them for its lists of contents and its references. It does not show them.</summary>
    public static string BookmarkOf(int number, string kind = "Toc") => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"_{kind}{number:D9}");

    private readonly HashSet<int> _pointed = [];
    private readonly Dictionary<List, bool> _counted = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether the bookmark of a point is still to be written. One list may stand in a document many times.</summary>
    public bool Point(int number) => _pointed.Add(number);

    /// <summary>Whether Word counts the points of a list itself.</summary>
    public bool Counted(List list)
    {
        if (_counted.TryGetValue(list, out var known)) return known;
        effort.Add(list.Items.Count);
        var marks = list.Items.Select((_, i) => list.Marker?.Invoke(unchecked(list.Start + i)) ?? "–").ToArray();
        foreach (var mark in marks) effort.Add(mark.Length);
        if (Marks.Find(marks, list.Start) is null or { Format: "bullet" }) return _counted[list] = false;
        if (Shaper.Chapters.Lists < Numbers.Most / 2) return _counted[list] = true;
        Notes.Add(DocxChangeKind.Numbering, "References to points of lists are plain text, because there are more lists than Word can surely number.");
        return _counted[list] = false;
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
        return edge is null || _said[id] is not { } other || other == edge ? throw new RefusedException(DocumentRejection.WrongLink, $"Two blocks have the Id '{id}'.") : false;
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

    /// <summary>A drawing, in the file once however often it is shown.</summary>
    /// <param name="key">What is the same when the drawing is.</param>
    /// <param name="width">Its width here.</param>
    /// <param name="height">Its height here.</param>
    /// <param name="trace">Makes its outlines.</param>
    public Sketch File(object key, double width, double height, Func<Tracer, Scene> trace)
    {
        if (!_sketches.TryGetValue(key, out var sketch))
        {
            _tracer ??= new(shaper, effort);
            sketch = _sketches[key] = new($"media/image{Pictures.Count + 1}", Step.Join(path), _tracer, trace);
            Pictures.Add((sketch.Name, null, sketch));
        }
        if (width > sketch.Width) (sketch.Width, sketch.Height) = (width, height);
        return sketch;
    }

    private string Keep(byte[] bytes, string kind)
    {
        var path = $"media/image{Pictures.Count + 1}.{kind}";
        Pictures.Add((path, bytes, null));
        return path;
    }
}

/// <summary>A drawing in two files that show the same: outlines for the Word of today, and pixels for every other program.</summary>
/// <param name="name">What both files are called, without the ending.</param>
/// <param name="where">Where in the document it stands first.</param>
/// <param name="tracer">What the outlines are made with.</param>
/// <param name="trace">Makes them. They take much more room than the drawing itself and are needed only for a while.</param>
internal sealed class Sketch(string name, string? where, Tracer tracer, Func<Tracer, Scene> trace)
{
    private const double Density = 220 / 72.0; // what Word itself keeps pictures at

    public string Name => name;

    /// <summary>The largest it is anywhere on the pages, in points.</summary>
    public double Width { get; set; }

    public double Height { get; set; }

    /// <summary>Makes the files.</summary>
    public (byte[] Outlines, byte[] Pixels) Make(Shared shared)
    {
        var effort = shared.Effort;
        try
        {
            tracer.Forget();
            var scene = trace(tracer);
            shared.Path.Clear();
            if (where is not null) shared.Path.Add(new(where));
            if (tracer.Misses) shared.Notes.Add(DocxChangeKind.Character, "No font of the document has a character in a drawing, so it is left out. Word cannot look for one, because the words of a drawing are outlines.");
            if (tracer.IsPlain) shared.Notes.Add(DocxChangeKind.Font, "Words in a drawing are plain, because their typeface has no bold or italic font.");
            shared.Path.Clear();
            var (width, height) = Raster.Size(scene, Width, Height, Density);
            effort.Add(width * height / 4); // to pack them takes longer than to paint them
            return (SvgFile.Of(scene), PictureFile.Of(width, height, Raster.Paint(scene, width, height, effort)));
        }
        catch (RefusedException refused) when (refused.In(where ?? "")) { throw; }
    }
}
