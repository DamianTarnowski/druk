namespace Druk.Docx;

/// <summary>How letters look, in the units of Word.</summary>
/// <param name="Face">The typeface.</param>
/// <param name="Colour">Red, green and blue in one number.</param>
/// <param name="Spacing">Extra room between letters, in twentieths of a point.</param>
/// <param name="Position">How far above the line, in halves of a point.</param>
/// <param name="Size">Size, in halves of a point.</param>
/// <param name="Underline">Whether they are underlined.</param>
/// <param name="Strike">Whether they are struck through.</param>
/// <param name="Whole">Whether nobody is to look for words in them, neither to correct nor to divide them.</param>
/// <param name="Language">The language, as Word writes it.</param>
/// <param name="Behind">The colour behind them, or nothing.</param>
internal readonly record struct Letters(Face Face, int Colour, int Spacing, int Position, int Size, bool Underline, bool Strike, bool Whole, string? Language, int? Behind = null);

/// <summary>What the lines of a list of contents have besides their letters: where they start and end, in twentieths of a point, and what leads to the number of the page.</summary>
internal sealed record Entry(int Left, int End, string Leader);

/// <summary>A named style of paragraphs.</summary>
/// <param name="Id">Its name inside the file.</param>
/// <param name="Name">Its name for people.</param>
/// <param name="Look">The look it was made for.</param>
/// <param name="Letters">The same in the units of Word.</param>
/// <param name="After">Room below, in twentieths of a point.</param>
/// <param name="Line">Height of lines, 240 for the one the font asks for.</param>
/// <param name="Level">Level of a heading, 10 for one that is not to be listed, or 0.</param>
/// <param name="Entry">What it has as a line of a list of contents.</param>
internal sealed record ParagraphStyle(string Id, string Name, TextStyle Look, Letters Letters, int After, int Line, int Level, Entry? Entry)
{
    /// <summary>Room above, in twentieths of a point.</summary>
    public int Before { get; init; }

    /// <summary>How much further the first line starts, in twentieths of a point.</summary>
    public int First { get; init; }

    /// <summary>Where lines stand.</summary>
    public Align Align { get; init; }

    /// <summary>Whether long words are divided at the ends of lines.</summary>
    public bool Divides => Look.Hyphenation is not null;
}

/// <summary>
/// The styles of the file. Whoever goes on editing changes a style once instead of every paragraph, so each kind of place in a document, such as the cells of
/// tables, has a style with the look that is usual there, and paragraphs say only what is different about them.
/// </summary>
internal sealed class Styles
{
    /// <summary>Places of one kind may look different from table to table; from this many on they say what they differ in themselves.</summary>
    private const int MostOfOneKind = 20;

    private readonly List<ParagraphStyle> _all = [];
    private readonly Dictionary<(string Name, TextStyle Look, int After, Entry? Entry), ParagraphStyle> _known = [];
    private readonly Dictionary<string, List<ParagraphStyle>> _kinds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ParagraphStyle> _own = new(StringComparer.OrdinalIgnoreCase); // those that the document has names for
    private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase) { Link, "Default Paragraph Font", "Normal Table", "No List", "footnote reference" };

    public ParagraphStyle Normal => _all[0];

    /// <summary>A style for places of this kind with this look.</summary>
    /// <param name="name">The kind, by the name Word has for it if there is one.</param>
    /// <param name="look">The complete look of text there.</param>
    /// <param name="letters">The same in the units of Word.</param>
    /// <param name="after">Room below, in twentieths of a point.</param>
    /// <param name="level">Level of a heading, 10 for one that is not to be listed, or 0.</param>
    /// <param name="entry">What it has as a line of a list of contents.</param>
    public ParagraphStyle Of(string name, TextStyle look, Func<TextStyle, Letters> letters, int after, int level = 0, Entry? entry = null)
    {
        if (_known.TryGetValue((name, look, after, entry), out var known)) return known;
        if (!_kinds.TryGetValue(name, out var kind)) _kinds[name] = kind = [];
        if (kind.Count == MostOfOneKind) return kind[0];
        var full = Free(name, kind.Count + 1);
        var id = string.Concat(full.Split(' ').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        var style = new ParagraphStyle(id, full, look, letters(look), after, Line(look), level, entry);
        kind.Add(style);
        _all.Add(style);
        return _known[(name, look, after, entry)] = style;
    }

    /// <summary>The style that the document calls so. The first paragraph of that name says what it looks like. Null when there is no such name.</summary>
    /// <param name="name">The name.</param>
    /// <param name="make">Makes the style, given its name inside the file and the one for people.</param>
    public ParagraphStyle? Own(string name, Func<string, string, ParagraphStyle> make)
    {
        // Word takes a comma for the end of a name, and has no names with the others.
        name = string.Join(' ', Words.InAttribute(name).Split([' ', ',', ';', '{', '}', '\\'], StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > Longest) name = name[..(char.IsHighSurrogate(name[Longest - 1]) ? Longest - 1 : Longest)].TrimEnd(' ');
        if (name.Length == 0) return null;
        if (_own.TryGetValue(name, out var known)) return known;
        if (_own.Count == MostOwn) return null;
        // Word makes lists of contents of everything with these names.
        var listed = name.StartsWith("heading ", StringComparison.OrdinalIgnoreCase) || name.StartsWith("toc ", StringComparison.OrdinalIgnoreCase);
        var style = make($"Own{_own.Count + 1}", Free(listed ? "Text " + name : name, 1));
        _all.Add(style);
        return _own[name] = style;
    }

    private const int Longest = 100, MostOwn = 1000;

    /// <summary>This name, or with the first number behind it that no other style has.</summary>
    private string Free(string name, int number)
    {
        for (; ; number++)
            if ((number == 1 ? name : $"{name} {number}") is var full && _taken.Add(full)) return full;
    }

    /// <summary>The style of headings of this level that are listed, if there is one.</summary>
    public ParagraphStyle? Heading(int level) => _all.Find(style => style.Level == level);

    public static int Line(TextStyle look) => Math.Max(1, (int)Math.Round(look.LineHeight!.Value * 240, MidpointRounding.AwayFromZero));

    /// <summary>What is different about these letters, in the order the standard has.</summary>
    public static void Write(Part part, Letters look, Letters? under, string? link = null, Action? first = null)
    {
        if (look == under && link is null && first is null) return;
        part.Start("rPr");
        first?.Invoke();
        if (link is not null) part.Value("rStyle", link);
        if (look.Face.Name != under?.Face.Name) Fonts(part, look.Face.Name);
        if (look.Face.Bold != (under?.Face.Bold ?? false)) part.Switch("b", look.Face.Bold);
        if (look.Face.Italic != (under?.Face.Italic ?? false)) part.Switch("i", look.Face.Italic);
        if (look.Strike != (under?.Strike ?? false)) part.Switch("strike", look.Strike);
        if (look.Whole != (under?.Whole ?? false)) part.Switch("noProof", look.Whole);
        if (look.Colour != under?.Colour) part.Value("color", Hex(look.Colour));
        if (look.Spacing != (under?.Spacing ?? 0)) part.Value("spacing", look.Spacing);
        if (look.Position != (under?.Position ?? 0)) part.Value("position", look.Position);
        if (look.Size != under?.Size)
        {
            part.Value("sz", look.Size);
            part.Value("szCs", look.Size);
        }
        if (look.Underline != (under?.Underline ?? false)) part.Value("u", look.Underline ? "single" : "none");
        if (look.Behind != under?.Behind)
        {
            part.Start("shd");
            part.With("val", "clear").With("color", "auto").With("fill", look.Behind is { } behind ? Hex(behind) : "auto");
            part.End();
        }
        if (under is { } around && look.Language is { } language && language != around.Language) part.Value("lang", language); // that of the whole document stands with the defaults
        part.End();
    }

    private static void Fonts(Part part, string name)
    {
        part.Start("rFonts");
        part.With("ascii", name).With("hAnsi", name).With("eastAsia", name).With("cs", name);
        part.End();
    }

    /// <summary>The name Word has for this.</summary>
    public static string Side(Align align) => align switch { Align.Left => "left", Align.Centre => "center", Align.Right => "right", _ => "both" };

    public static string Hex(int colour) => colour.ToString("X6", System.Globalization.CultureInfo.InvariantCulture);

    /// <param name="part">Where to write.</param>
    /// <param name="divides">Whether words are divided anywhere in the document.</param>
    /// <param name="outline">The numbers of headings, if Word counts them.</param>
    /// <param name="notes">Whether there are notes at the bottom of pages.</param>
    public void Write(Part part, bool divides, Outline? outline, bool notes)
    {
        part.Root("styles");
        part.Start("docDefaults");
        part.Start("rPrDefault");
        part.Start("rPr");
        Fonts(part, Normal.Letters.Face.Name);
        part.Value("kern", 1); // pairs of letters stand closer from half a point up, as in Druk
        part.Value("sz", Normal.Letters.Size);
        part.Value("szCs", Normal.Letters.Size);
        if (Normal.Letters.Language is { } language) part.Value("lang", language);
        part.End();
        part.End();
        part.Empty("pPrDefault");
        part.End();

        foreach (var style in _all)
        {
            var normal = ReferenceEquals(style, Normal);
            part.Start("style");
            part.With("type", "paragraph");
            if (normal) part.With("default", "1");
            part.With("styleId", style.Id);
            part.Value("name", style.Name);
            if (!normal) part.Value("basedOn", Normal.Id);
            if (style.Level > 0)
            {
                part.Value("next", Normal.Id);
                part.Value("uiPriority", 9);
            }
            if (style.Entry is not null) part.Value("uiPriority", 39);
            part.Empty("qFormat");
            part.Start("pPr");
            if (style.Level > 0)
            {
                part.Empty("keepNext");
                part.Empty("keepLines");
            }
            if (normal) part.Switch("widowControl", true);
            if (style.Level is >= 1 and <= Outline.Levels && outline is not null && outline.Has(style.Level) && ReferenceEquals(style, Heading(style.Level)))
            {
                part.Start("numPr");
                part.Value("ilvl", style.Level - 1);
                part.Value("numId", Outline.List);
                part.End();
            }
            if (style.Entry is { } entry)
            {
                part.Start("tabs");
                part.Start("tab");
                part.With("val", "right").With("leader", entry.Leader).With("pos", entry.End);
                part.End();
                part.End();
            }
            if (divides && (normal ? !style.Divides : style.Divides != Normal.Divides)) part.Switch("suppressAutoHyphens", !style.Divides);
            if (normal || style.Before != 0 || style.After != Normal.After || style.Line != Normal.Line)
            {
                part.Start("spacing");
                if (normal || style.Before != 0) part.With("before", style.Before);
                if (normal || style.After != Normal.After) part.With("after", style.After);
                if (normal || style.Line != Normal.Line) part.With("line", style.Line).With("lineRule", "auto");
                part.End();
            }
            if (style.Entry is { Left: not 0 and var left })
            {
                part.Start("ind");
                part.With("left", left);
                part.End();
            }
            if (style.First != 0)
            {
                part.Start("ind");
                part.With("firstLine", style.First);
                part.End();
            }
            if (style.Align != Align.Left) part.Value("jc", Side(style.Align));
            if (style.Level > 0) part.Value("outlineLvl", style.Level - 1);
            part.End();
            Write(part, style.Letters, normal ? null : Normal.Letters);
            part.End();
        }

        Other("character", "DefaultParagraphFont", "Default Paragraph Font", true);
        part.End();
        Other("table", "TableNormal", "Normal Table", true);
        part.Start("tblPr");
        part.Start("tblInd");
        part.With("w", 0).With("type", "dxa");
        part.End();
        part.Start("tblCellMar");
        foreach (var side in (ReadOnlySpan<string>)["top", "left", "bottom", "right"])
        {
            part.Start(side);
            part.With("w", 0).With("type", "dxa");
            part.End();
        }
        part.End();
        part.End();
        part.End();
        Other("numbering", "NoList", "No List", true);
        part.End();
        Other("character", Link, Link, false); // looks like the text around it, as links in a document do unless it says otherwise
        part.End();
        if (notes)
        {
            Other("character", Footnotes.Style, "footnote reference", false);
            part.Start("rPr");
            part.Value("vertAlign", "superscript");
            part.End();
            part.End();
        }
        part.End();

        void Other(string type, string id, string name, bool standard)
        {
            part.Start("style");
            part.With("type", type);
            if (standard) part.With("default", "1");
            part.With("styleId", id);
            part.Value("name", name);
            if (!standard) part.Value("basedOn", "DefaultParagraphFont");
            part.Value("uiPriority", 99);
            if (!standard) return;
            part.Empty("semiHidden");
            part.Empty("unhideWhenUsed");
        }
    }

    public const string Link = "Hyperlink";
}
