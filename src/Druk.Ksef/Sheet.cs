using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Druk;

/// <summary>
/// Sets a file of KSeF for people to read. Whatever is taken out of the tree for the page is remembered, so in the end it is known what was not, and nothing is lost
/// without a word: neither an element that the schema does not know nor one that this code forgot.
/// </summary>
internal abstract class Sheet(KsefResult.Done done, KsefLook look)
{
    protected const char Nbsp = '\u00A0';
    protected static readonly Colour Grey = Colour.Grey(95), Pale = Colour.Grey(246), Thin = Colour.Grey(210);
    /// <summary>What stands before a value of 9 points. The line is as much higher as it takes for both to stand on one line.</summary>
    private static readonly TextStyle Label = new() { Size = 8, Colour = Grey, LineHeight = 1.37 };

    protected static readonly TextStyle Quiet = new() { Size = 8, Colour = Grey }, Fine = new() { Size = 7, Colour = Grey };

    private readonly bool[] _shown = new bool[done.Count];
    private readonly bool[] _opened = new bool[done.Count]; // of those shown the ones whose own text nobody has looked at

    public static Sheet Of(KsefResult.Done done, KsefLook look) => done.Invoice is not null ? new InvoiceSheet(done, look) : new ReceiptSheet(done, look);

    protected KsefResult.Done Done => done;

    protected Node Root => done.Root;

    protected KsefLook Look => look;

    protected abstract string Title { get; }

    protected abstract string Number { get; }

    /// <summary>What stands at the bottom of every page beside the title.</summary>
    protected abstract string? Author { get; }

    protected abstract void Fill(List<Block> body);

    public IReadOnlyList<Block> Blocks()
    {
        var body = new List<Block>();
        if (look.Environment != KsefSystem.Production)
        {
            var words = look.Environment == KsefSystem.Demo ? Say("Środowisko przedprodukcyjne KSeF (DEMO)", "Demo environment of KSeF") : Say("Środowisko testowe KSeF (TEST)", "Test environment of KSeF");
            body.Add(new Frame(new Paragraph($"{words}. {Say("Ten dokument nie wywołuje skutków prawnych.", "This document has no legal effect.")}") { Style = new() { Size = 8, Bold = true, Colour = Colour.Hex("#7A5200") } })
            {
                Background = Colour.Hex("#FDF3DC"), LeftBar = new(3, Colour.Hex("#E0A100")), Padding = new(8, 5),
            });
        }
        Fill(body);
        return Fixed<Block>.Of(body);
    }

    public Document Document(FontFamily font) => new()
    {
        Font = font,
        Title = $"{Title} {Number}",
        Author = Author,
        Language = look.Language == KsefLanguage.English ? "en" : "pl",
        Style = new() { Size = 9 },
        Gap = 12,
        Body = Blocks(),
        Attachments = look.AttachXml ? [new(FileName, "text/xml", done.Xml) { Role = AttachmentRole.Source, Description = $"{Title} {Number}" }] : [],
        Page = Page,
    };

    /// <summary>The width of one of several parts of a line that weigh the same. A long address of e-mail may take a little from the others, and is then divided, so that nobody is left with a strip.</summary>
    protected static Width Beside(int parts) => Width.Share().AtLeast(parts > 2 ? 90 : 130);

    protected PageSetup Page => new()
    {
        Margins = new(Units.Mm(16), Units.Mm(14), Units.Mm(16), Units.Mm(12)),
        Footer = new Row(
            new Paragraph(Author is null ? $"{Title} {Number}" : $"{Title} {Number} · {Author}") { Style = Fine, MaxLines = 1 },
            new RowItem(new Paragraph(Say("Strona", "Page") + " ", new PageNumber(), "/", new PageCount()) { Align = Align.Right, Style = Fine }, 80)) { Gap = 12 },
    };

    /// <summary>A name that every system can save: the number given by KSeF, if it is one.</summary>
    private string FileName => (look.KsefNumber is { Length: > 0 and <= 60 } number && number.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-') && number[0] != '-' ? number : done.Invoice is null ? "upo" : "faktura") + ".xml";

    /// <summary>All that is in the file and was not taken for the page. An element is listed with all that is in it, and what is in one that was taken, each for itself.</summary>
    public IReadOnlyList<KsefUnshown> Unshown()
    {
        Blocks();
        var found = new List<KsefUnshown>();
        Walk(Root, "");
        return Fixed<KsefUnshown>.Of(found);

        void Walk(Node node, string where)
        {
            if ((node.HasElements || _opened[node.Number]) && !string.IsNullOrWhiteSpace(node.Text)) found.Add(new(where + "text()", Cut(node.Text)));
            Dictionary<string, int>? all = null, seen = null;
            var last = 0; // how many parts are counted in seen
            for (var i = 0; i < node.Parts.Count; i++)
            {
                var part = node.Parts[i];
                if (_shown[part.Number] && part.Parts.Count == 0) continue;
                if (all is null) // counted only where there may be something to tell
                {
                    (all, seen) = ([], []);
                    foreach (var one in node.Parts) all[one.Name] = all.GetValueOrDefault(one.Name) + 1;
                    for (var j = 0; j < i; j++) seen[node.Parts[j].Name] = seen.GetValueOrDefault(node.Parts[j].Name) + 1;
                    last = i;
                }
                for (; last <= i; last++) seen![node.Parts[last].Name] = seen.GetValueOrDefault(node.Parts[last].Name) + 1;
                var name = where + part.Name + (all[part.Name] > 1 ? $"[{seen![part.Name]}]" : "");
                if (_shown[part.Number]) Walk(part, name + "/");
                else found.Add(new(name, Cut(All(part))));
            }
        }
    }

    private static string Cut(string text) => Node.Line(text) is not { } line ? "" : line.Length <= 1000 ? line : line[..(char.IsHighSurrogate(line[999]) ? 999 : 1000)] + "…";

    private static string All(Node node)
    {
        var text = new StringBuilder();
        Add(node);
        return text.ToString();

        void Add(Node one)
        {
            if (text.Length > 4000) return;
            text.Append(one.Text).Append(' ');
            foreach (var part in one.Parts) Add(part);
        }
    }

    // ---- taking things out of the tree ----

    private Node? Next(Node? at, string name)
    {
        if (at is not null && name.Length > 0)
            foreach (var part in at.Parts)
                if (part.Name == name && !_shown[part.Number]) return part;
        return null;
    }

    /// <summary>What an element says, for the page. One that has elements where only text belongs is left, and so listed as not shown.</summary>
    protected string? Take(Node? at, string name) => Next(at, name) is { } found ? Take(found) : null;

    protected string? Take(Node found)
    {
        if (found.HasElements) return null;
        _shown[found.Number] = true;
        return found.Said;
    }

    /// <summary>The same for text of several lines, which stay.</summary>
    protected string? TakeText(Node? at, string name)
    {
        if (Next(at, name) is not { HasElements: false } found) return null;
        _shown[found.Number] = true;
        return string.Join('\n', found.Text.ReplaceLineEndings("\n").Split('\n').Select(line => Node.Line(line) ?? "")).Trim('\n') is { Length: > 0 } text ? text : null;
    }

    /// <summary>An element with others in it. Those have to be taken one by one. One that has text where they belong is left, and so listed as not shown.</summary>
    protected Node? In(Node? at, string name) => Next(at, name) is { } found && Open(found) ? found : null;

    protected bool Open(Node found) => !found.IsOnlyText && (_shown[found.Number] = _opened[found.Number] = true);

    /// <summary>All elements of this name with others in them.</summary>
    protected List<Node> All(Node? at, string name)
    {
        var all = new List<Node>();
        if (at is not null)
            foreach (var part in at.Parts)
                if (part.Name == name && !_shown[part.Number] && Open(part)) all.Add(part);
        return all;
    }

    /// <summary>What every element of this name says.</summary>
    protected List<string> TakeAll(Node? at, string name)
    {
        var all = new List<string>();
        if (at is not null)
            foreach (var part in at.Parts)
                if (part.Name == name && !_shown[part.Number] && !part.HasElements)
                {
                    _shown[part.Number] = true;
                    if (part.Said is { } said) all.Add(said);
                }
        return all;
    }

    /// <summary>Whether a mark says yes, which is 1. Some say no with 2, and that is not printed. Anything else is left, and so listed as not shown.</summary>
    protected bool Marked(Node? at, string name)
    {
        if (Next(at, name) is not { HasElements: false } found || found.Said != "1" && !(found.Said == "2" && name is "P_16" or "P_17" or "P_18" or "P_18A" or "P_23" or "P_42_5" or "JST" or "GV")) return false;
        _shown[found.Number] = true;
        return found.Said == "1";
    }

    /// <summary>A mark that what it speaks of is not there, or that a text follows: it says nothing that is not seen anyway, as long as that is so.</summary>
    protected void Pass(Node? at, string name, string? with = null, string? without = null)
    {
        if (Next(at, name) is { HasElements: false, Said: "1" } found && (with is null || at!.Say(with) is not null) && (without is null || at!.Say(without) is null)) _shown[found.Number] = true;
    }

    /// <summary>A code in words, or as it is when it is not known.</summary>
    protected string? Coded(Node? at, string name, FrozenDictionary<string, (string Polish, string English)> words) => Take(at, name) is { } code ? InWords(code, words) : null;

    protected string InWords(string code, FrozenDictionary<string, (string Polish, string English)> words) => words.TryGetValue(code, out var said) ? Say(said) : code;

    // ---- words, numbers and days ----

    protected string Say(string polish, string english) => look.Language switch
    {
        KsefLanguage.Polish => polish,
        KsefLanguage.English => english,
        _ => polish == english ? polish : $"{polish} / {english}",
    };

    protected string Say((string Polish, string English) words) => Say(words.Polish, words.English);

    /// <summary>For the header of a table: with both languages one stands above the other.</summary>
    protected string Head(string polish, string english) => look.Language == KsefLanguage.PolishAndEnglish && polish != english ? $"{polish}\n{english}" : Say(polish, english);

    /// <summary>For a narrow column: with both languages the Polish word alone, because the English one is in the notes below.</summary>
    protected string Short((string Polish, string English) words) => look.Language == KsefLanguage.English ? words.English : words.Polish;

    /// <summary>
    /// A number of the file as people write it. It is worked on as text, so not one digit is lost or made up: only noughts at the end go or come, to have at least so many
    /// decimal places. What is no number stays as it is.
    /// </summary>
    protected string Written(string number, int places, bool keep = false)
    {
        var digits = number.AsSpan();
        var below = digits.Length > 0 && digits[0] == '-';
        if (below || digits.Length > 0 && digits[0] == '+') digits = digits[1..];
        var point = digits.IndexOf('.');
        var whole = point < 0 ? digits : digits[..point];
        var rest = point < 0 ? [] : digits[(point + 1)..];
        if (whole.Length is 0 or > 30 || rest.Length > 30 || point >= 0 && rest.Length == 0 || whole.ContainsAnyExceptInRange('0', '9') || rest.ContainsAnyExceptInRange('0', '9')) return number;
        if (!keep) while (rest.Length > places && rest[^1] == '0') rest = rest[..^1];
        var english = look.Language == KsefLanguage.English;
        var text = new StringBuilder(number.Length + 12);
        if (below) text.Append('\u2212');
        for (var i = 0; i < whole.Length; i++)
        {
            if (i > 0 && (whole.Length - i) % 3 == 0) text.Append(english ? ',' : Nbsp);
            text.Append(whole[i]);
        }
        if (rest.Length > 0 || places > 0) text.Append(Mark).Append(rest).Append('0', Math.Max(0, places - rest.Length));
        return text.ToString();
    }

    protected char Mark => look.Language == KsefLanguage.English ? '.' : ',';

    protected string Written(decimal number) => Written(All(number), 2);

    /// <summary>With every digit there is.</summary>
    private static string All(decimal number) => number.ToString("0.00##########################", CultureInfo.InvariantCulture);

    protected string Money(string number, string currency) => Written(number, 2) + Nbsp + (currency == "PLN" && look.Language != KsefLanguage.English ? "zł" : currency);

    protected string Money(decimal number, string currency) => Money(All(number), currency);

    protected string Day(string text) => Values.Try(text, out var day, out var offset) ? Day(day) + (offset.Length == 0 ? "" : $"{Nbsp}({Zone(offset)})") : text;

    protected string Day(DateOnly day) => look.Language switch
    {
        KsefLanguage.Polish => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
        KsefLanguage.English => day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture).Replace(' ', Nbsp),
        _ => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };

    private static string Zone(string offset) => offset == "Z" ? "UTC" : "UTC" + offset.Replace('-', '\u2212');

    /// <summary>A day and an hour, on the clock that the file was written by, which stands behind it.</summary>
    protected string Time(string text)
    {
        if (text.Length < 19 || text[10] != 'T' || !Values.Try(text[..10], out var day, out _) || !TimeOnly.TryParseExact(text.AsSpan(11, 8), "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return text;
        var end = 19;
        if (end + 1 < text.Length && text[end] == '.' && char.IsAsciiDigit(text[end + 1]))
            for (end++; end < text.Length && char.IsAsciiDigit(text[end]);) end++;
        var offset = text[end..];
        return Values.IsOffset(offset) ? $"{Day(day)} {text[11..end]}{(offset.Length == 0 ? "" : $" {Zone(offset)}")}" : text;
    }

    // ---- blocks ----

    protected Heading Section(string title) => new(2, title) { Style = new() { Size = 9.5, Bold = true, Colour = look.Accent } };

    protected Paragraph Over(string title) => new(title) { Style = new() { Size = 8, Bold = true, Colour = look.Accent }, KeepWithNext = true };

    protected void Fact(List<TableRow> facts, string label, string? value)
    {
        if (!string.IsNullOrEmpty(value)) Fact(facts, label, (Block)new Paragraph(value));
    }

    protected void Fact(List<TableRow> facts, string label, Block value) => facts.Add(new(new Cell(new Paragraph(new Text(label, look.Language == KsefLanguage.PolishAndEnglish ? null : new() { Unbroken = true })) { Style = Label }), new Cell(value)));

    /// <summary>Labels and what they stand for, in two columns.</summary>
    protected Table Facts(List<TableRow> facts, double labels = 0) => new(labels > 0 ? labels : look.Language == KsefLanguage.PolishAndEnglish ? Width.Share(0.65) : Width.Auto, Width.Share()) { Rows = facts, Padding = new(0, 0, 8, 2.5) };

    protected static Paragraph Whole(string text, TextStyle? style = null) => new(new Text(text, new() { Unbroken = true })) { Style = style };
}
