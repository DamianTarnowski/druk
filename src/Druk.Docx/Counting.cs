using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>
/// The styles and numbers of a Word file, as far as somebody needs them who reads its text: which paragraphs are headings, and what Word writes before a paragraph by itself, such
/// as "§ 3" or "2)" (ISO/IEC 29500-1, 17.9). That stands nowhere in the text, and a contract speaks of nothing else.
/// </summary>
internal sealed class Counting
{
    private const int Levels = 9, Longest = 200;

    private sealed record Level(int Start, string Format, string Text, int? Restart, bool Plain, string? Style);

    private sealed class Counts
    {
        public int?[] Now { get; } = new int?[Levels];
    }

    private sealed record Kind(Level?[] Levels, Counts Counts);

    private sealed record Number(Kind Kind, Level?[] Own, int?[] Starts);

    private sealed record Style(string? Under, int? Number, int? Level, int? Outline, bool? Hides, string? Side, int? Script);

    private readonly Dictionary<string, Style> _styles = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Number> _numbers = [];
    private readonly HashSet<(int Number, int Level)> _begun = [];
    private readonly string? _usual, _side;

    public Counting(XElement? styles, XElement? numbers)
    {
        if (styles is not null)
        {
            var w = styles.Name.Namespace;
            _side = Side(styles.Element(w + "docDefaults")?.Element(w + "pPrDefault")?.Element(w + "pPr"));
            foreach (var style in styles.Elements(w + "style"))
            {
                if ((string?)style.Attribute(w + "styleId") is not { } id) continue;
                var look = style.Element(w + "pPr");
                var number = look?.Element(w + "numPr");
                _styles.TryAdd(id, new((string?)style.Element(w + "basedOn")?.Attribute(w + "val"), Whole(number?.Element(w + "numId")), Whole(number?.Element(w + "ilvl")), Whole(look?.Element(w + "outlineLvl")), Hides(style.Element(w + "rPr")), Side(look), Script(style.Element(w + "rPr"))));
                if ((string?)style.Attribute(w + "type") == "paragraph" && IsOn((string?)style.Attribute(w + "default"))) _usual ??= id;
            }
        }
        if (numbers is null) return;
        var n = numbers.Name.Namespace;
        var kinds = new Dictionary<int, (Kind Kind, string? Link)>();
        foreach (var kind in numbers.Elements(n + "abstractNum"))
            if (Whole(kind.Attribute(n + "abstractNumId")) is { } id)
                kinds.TryAdd(id, (new(Read(kind), new()), (string?)kind.Element(n + "numStyleLink")?.Attribute(n + "val")));
        var made = new Dictionary<int, XElement>();
        foreach (var number in numbers.Elements(n + "num")) if (Whole(number.Attribute(n + "numId")) is { } id) made.TryAdd(id, number);
        foreach (var (id, number) in made)
        {
            var kind = Of(number, 0);
            if (kind is null) continue;
            var (own, starts) = (new Level?[Levels], new int?[Levels]);
            foreach (var other in number.Elements(n + "lvlOverride"))
            {
                if (Whole(other.Attribute(n + "ilvl")) is not (>= 0 and < Levels and var level)) continue;
                starts[level] = Whole(other.Element(n + "startOverride"));
                if (other.Element(n + "lvl") is { } its) own[level] = Counting.Read(its, n);
            }
            _numbers[id] = new(kind, own, starts);
        }

        // Some kinds of lists only name a style, whose list they are.
        Kind? Of(XElement number, int depth)
        {
            if (Whole(number.Element(n + "abstractNumId")) is not { } id || !kinds.TryGetValue(id, out var found)) return null;
            // It has their look, and counts for itself.
            return found.Link is { } link && depth < 5 && _styles.GetValueOrDefault(link)?.Number is { } other && made.TryGetValue(other, out var its) && Of(its, depth + 1) is { } kind ? kind with { Counts = found.Kind.Counts } : found.Kind;
        }

        Level?[] Read(XElement kind)
        {
            var levels = new Level?[Levels];
            foreach (var level in kind.Elements(n + "lvl")) if (Whole(level.Attribute(n + "ilvl")) is >= 0 and < Levels and var at) levels[at] ??= Counting.Read(level, n);
            return levels;
        }
    }

    private static Level Read(XElement level, XNamespace n) => new(Whole(level.Element(n + "start")) ?? 0, (string?)level.Element(n + "numFmt")?.Attribute(n + "val") ?? "decimal",
        (string?)level.Element(n + "lvlText")?.Attribute(n + "val") ?? "", Whole(level.Element(n + "lvlRestart")), level.Element(n + "isLgl") is { } plain && IsOn((string?)plain.Attribute(n + "val") ?? "1"),
        (string?)level.Element(n + "pStyle")?.Attribute(n + "val"));

    private static bool? Hides(XElement? look) => look?.Element(look.Name.Namespace + "vanish") is { } said ? IsOn((string?)said.Attribute(said.Name.Namespace + "val") ?? "1") : null;

    /// <summary>Whether Word hides the text of a run, by what is said of it itself or by a style.</summary>
    public bool IsHidden(XElement run, XElement? paragraph)
    {
        var w = run.Name.Namespace;
        return Hides(run.Element(w + "rPr")) ?? In((string?)run.Element(w + "rPr")?.Element(w + "rStyle")?.Attribute(w + "val")) ?? In((string?)paragraph?.Element(w + "pStyle")?.Attribute(w + "val") ?? _usual) ?? false;

        bool? In(string? id)
        {
            for (var depth = 0; id is not null && depth < 50 && _styles.TryGetValue(id, out var style); depth++, id = style.Under) if (style.Hides is { } hides) return hides;
            return null;
        }
    }

    private static int? Script(XElement? look) => (string?)look?.Element(look.Name.Namespace + "vertAlign")?.Attribute(look.Name.Namespace + "val") switch { null => null, "superscript" => 1, "subscript" => -1, _ => 0 };

    /// <summary>The text of a paragraph with raised and lowered digits as such, sign by sign, or nothing when it has none. Without that, "art. 417¹" is read as article 4171.</summary>
    /// <param name="phrase">The text.</param>
    /// <param name="paragraph">What is said of the paragraph.</param>
    public string? Raise(Phrase phrase, XElement? paragraph)
    {
        char[]? made = null;
        foreach (var piece in phrase.Pieces)
        {
            if (piece.Kind != Bit.Text || !phrase.Text.AsSpan(piece.From, piece.To - piece.From).ContainsAnyInRange('0', '9') || ScriptOf(piece.Run, paragraph) == 0) continue;
            made ??= phrase.Text.ToCharArray();
            Raise(made.AsSpan(piece.From, piece.To - piece.From), piece.Run, paragraph);
        }
        return Signed(made, phrase.Text, phrase.Pieces.Where(piece => piece.Kind == Bit.Text).Select(piece => (piece.Run, piece.To)), paragraph);
    }

    /// <summary>The same for what it said before the changes that are marked in it.</summary>
    public string? RaiseBefore(Phrase phrase, XElement? paragraph)
    {
        char[]? made = null;
        foreach (var (run, from, to) in phrase.Earlier)
        {
            if (ScriptOf(run, paragraph) == 0) continue;
            made ??= phrase.Before.ToCharArray();
            Raise(made.AsSpan(from, to - from), run, paragraph);
        }
        return Signed(made, phrase.Before, phrase.Earlier.Select(one => (one.Run, one.To)), paragraph);
    }

    // The sign of an exponent stands often in a run of its own.
    private string? Signed(char[]? made, string text, IEnumerable<(XElement Run, int To)> runs, XElement? paragraph)
    {
        foreach (var (run, to) in runs)
            if (to > 0 && to < text.Length && text[to - 1] is '-' or '\u2212' or '\u2013' && RaisedDigits.SideOf(made is null ? text[to] : made[to]) is not 0 and var side && ScriptOf(run, paragraph) == side)
                (made ??= text.ToCharArray())[to - 1] = side > 0 ? '\u207B' : '\u208B';
        return made is null ? null : new(made);
    }

    /// <summary>The same for the text of one run, in its place.</summary>
    public void Raise(Span<char> text, XElement run, XElement? paragraph)
    {
        if (!text.ContainsAnyInRange('0', '9') || ScriptOf(run, paragraph) is not (not 0 and var script)) return;
        for (var i = text.Length - 1; i >= 0; i--)
            if (char.IsAsciiDigit(text[i])) text[i] = RaisedDigits.Lifted(text[i], script > 0);
            else if (text[i] is '-' or '\u2212' or '\u2013' && i + 1 < text.Length && text[i + 1] > '\u007F' && char.IsNumber(text[i + 1])) text[i] = script > 0 ? '\u207B' : '\u208B';
    }

    /// <summary>Above the line (1), below it (-1), or neither, by what is said of a run itself or by a style.</summary>
    public int ScriptOf(XElement run, XElement? paragraph)
    {
        var w = run.Name.Namespace;
        return Script(run.Element(w + "rPr")) ?? In((string?)run.Element(w + "rPr")?.Element(w + "rStyle")?.Attribute(w + "val")) ?? In((string?)paragraph?.Element(w + "pStyle")?.Attribute(w + "val") ?? _usual) ?? 0;

        int? In(string? id)
        {
            for (var depth = 0; id is not null && depth < 50 && _styles.TryGetValue(id, out var style); depth++, id = style.Under) if (style.Script is { } script) return script;
            return null;
        }
    }

    private static string? Side(XElement? look) => (string?)look?.Element(look.Name.Namespace + "jc")?.Attribute(look.Name.Namespace + "val");

    /// <summary>Where in its cell a paragraph stands, by what is said of it itself or by a style: at the side where the cell begins, in the middle, or where it ends.</summary>
    public Align SideOf(XElement paragraph)
    {
        var w = paragraph.Name.Namespace;
        var look = paragraph.Element(w + "pPr");
        return (Side(look) ?? In((string?)look?.Element(w + "pStyle")?.Attribute(w + "val") ?? _usual) ?? _side) switch { "right" or "end" => Align.Right, "center" => Align.Centre, _ => Align.Left };

        string? In(string? id)
        {
            for (var depth = 0; id is not null && depth < 50 && _styles.TryGetValue(id, out var style); depth++, id = style.Under) if (style.Side is { } side) return side;
            return null;
        }
    }

    private static bool IsOn(string? value) => value is "1" or "true" or "on";

    private static int? Whole(XElement? element) => element is null ? null : Whole(element.Attribute(element.Name.Namespace + "val"));

    private static int? Whole(XAttribute? value) => int.TryParse(value?.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>What a paragraph is, by what it says itself and by its style: the level of a heading or 0, and what stands before it. Every paragraph is asked for once and in its order.</summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <param name="isSeen">Whether Word shows it. One that it does not show has no number, and the next one does not feel it.</param>
    /// <param name="joins">Whether its end is marked as deleted. Word then shows its number, and gives the same one to the next.</param>
    public (int Heading, string? Label) Next(XElement paragraph, bool isSeen, bool joins)
    {
        var (heading, number, level) = Of(paragraph);
        if (!isSeen || number is not { } its) return (heading, null);
        var list = _numbers[its];
        if (!joins) return (heading, Count(its, list, level));
        var (before, begun) = ((int?[])[.. list.Kind.Counts.Now], Enumerable.Range(0, level + 1).Where(at => !_begun.Contains((its, at))).ToArray());
        var label = Count(its, list, level);
        before.CopyTo(list.Kind.Counts.Now, 0);
        foreach (var at in begun) _begun.Remove((its, at));
        return (heading, label);
    }

    private (int Heading, int? Number, int Level) Of(XElement paragraph)
    {
        var w = paragraph.Name.Namespace;
        var look = paragraph.Element(w + "pPr");
        int? outline = Whole(look?.Element(w + "outlineLvl")), number = Whole(look?.Element(w + "numPr")?.Element(w + "numId")), level = Whole(look?.Element(w + "numPr")?.Element(w + "ilvl"));
        var id = (string?)look?.Element(w + "pStyle")?.Attribute(w + "val");
        if (id is null || !_styles.ContainsKey(id)) id = _usual;
        var own = id;
        for (var depth = 0; id is not null && depth < 50 && _styles.TryGetValue(id, out var style); depth++, id = style.Under)
        {
            outline ??= style.Outline;
            number ??= style.Number; // which list it is and which level may come from two styles
            level ??= style.Level;
        }
        var heading = outline is >= 0 and < Levels ? outline.Value + 1 : 0;
        if (number is not (> 0 and var its) || !_numbers.TryGetValue(its, out var list)) return (heading, null, 0);
        // A level may name the style that belongs to it.
        if (level is null && own is not null && Array.FindIndex(list.Kind.Levels, one => one?.Style == own) is >= 0 and var named) level = named;
        return (heading, its, Math.Clamp(level ?? 0, 0, Levels - 1));
    }

    /// <summary>In which level of a list a paragraph stands, and whether that has a sign instead of a number.</summary>
    public (int Level, bool IsSign) KindOf(XElement paragraph) => Of(paragraph) is (_, { } number, var level) ? (level, (_numbers[number].Own[level] ?? _numbers[number].Kind.Levels[level])?.Format == "bullet") : default;

    /// <summary>The list a paragraph belongs to, if it does, with its level there, the number with which that begins, and whether that says nothing of the levels above.</summary>
    public (int Number, int Level, int Start, bool IsAlone)? ListOf(XElement paragraph) => Of(paragraph) is (_, { } number, var level) && _numbers[number] is var list && (list.Own[level] ?? list.Kind.Levels[level]) is { } its && its.Format != "bullet" ? (number, level, its.Start, !Enumerable.Range(1, level).Any(other => its.Text.Contains($"%{other}", StringComparison.Ordinal))) : null;

    private string? Count(int number, Number list, int level)
    {
        if (Of(level) is not { } its) return null;
        var now = list.Kind.Counts.Now;
        // A list that starts with a number of its own does so once, and goes on afterwards.
        for (var i = 0; i <= level; i++) if (list.Starts[i] is { } start && _begun.Add((number, i))) now[i] = i == level ? start - 1 : start;
        now[level] = now[level] is { } last ? last == int.MaxValue ? last : last + 1 : its.Start;
        for (var i = 0; i < level; i++) now[i] ??= Of(i)?.Start ?? 1;
        for (var i = level + 1; i < Levels; i++) if (Of(i) is not { Restart: { } after } || after != 0 && level < after) now[i] = null;
        if (its.Format == "bullet") return its.Text.Length == 0 ? null : its.Text.EnumerateRunes().All(rune => rune.Value is >= 0xE000 and <= 0xF8FF) ? "•" : its.Text.Length > Longest ? its.Text[..Longest] : its.Text;
        var text = new StringBuilder();
        for (var i = 0; i < its.Text.Length && text.Length < Longest; i++)
            if (its.Text[i] == '%' && i + 1 < its.Text.Length && its.Text[i + 1] is >= '1' and <= '9' and var digit)
            {
                i++;
                var other = digit - '1';
                if (other <= level) text.Append(Write(now[other] ?? 0, Of(other)?.Format is { } format && (!its.Plain || format == "decimalZero") ? format : "decimal"));
            }
            else text.Append(its.Text[i]);
        return text.ToString().Trim() is { Length: > 0 } label ? label : null;

        Level? Of(int at) => list.Own[at] ?? list.Kind.Levels[at];
    }

    /// <summary>A number as Word writes it. Kinds of numbers that Druk does not know, most of them of Asian languages, are written with digits.</summary>
    private static string Write(int number, string format) => format switch
    {
        "none" => "",
        "decimalZero" => number is >= 0 and < 10 ? $"0{number}" : Digits(number),
        "lowerLetter" => Letters(number, 'a'),
        "upperLetter" => Letters(number, 'A'),
        "lowerRoman" => Marks.Write("lowerRoman", number) ?? Digits(number),
        "upperRoman" => Marks.Write("upperRoman", number) ?? Digits(number),
        _ => Digits(number),
    };

    private static string Digits(int number) => number.ToString(CultureInfo.InvariantCulture);

    // After z comes aa, and then bb.
    private static string Letters(int number, char first) => number is < 1 or > 780 ? Digits(number) : new((char)(first + (number - 1) % 26), (number - 1) / 26 + 1);
}
