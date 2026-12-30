using System.Buffers;
using System.Globalization;
using System.Net;
using System.Text;

namespace Druk.Marked;

/// <summary>Kinds of characters, and characters written in other ways.</summary>
internal static class Characters
{
    private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

    private static readonly SearchValues<char> Written = SearchValues.Create("\\&");

    public static bool IsAsciiPunctuation(char c) => Punctuation.Contains(c);

    public static bool IsSpace(Rune rune) => rune.Value is '\t' or '\n' or '\f' or '\r' || Rune.GetUnicodeCategory(rune) == UnicodeCategory.SpaceSeparator;

    public static bool IsPunctuation(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
        or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation
        or UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol;

    /// <summary>Reads a character written as <c>&amp;name;</c> or <c>&amp;#number;</c>. Of the names those of HTML 4 are known.</summary>
    public static string? Entity(string text, int at, out int length)
    {
        length = 0;
        var end = text.AsSpan(at, Math.Min(40, text.Length - at)).IndexOf(';');
        if (end < 2) return null;
        var name = text.AsSpan(at + 1, end - 1);
        string? said;
        if (name[0] == '#')
        {
            var hex = name.Length > 1 && name[1] is 'x' or 'X';
            var digits = name[(hex ? 2 : 1)..];
            if (digits.Length == 0 || digits.Length > (hex ? 6 : 7) || !int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
            said = Rune.IsValid(value) && value != 0 ? new Rune(value).ToString() : "\uFFFD";
        }
        else
        {
            foreach (var c in name) if (!char.IsAsciiLetterOrDigit(c)) return null;
            var written = text.Substring(at, end + 1);
            said = WebUtility.HtmlDecode(written);
            if (said == written) return null;
        }
        length = end + 1;
        return said;
    }

    /// <summary>The text without its backslashes and with the characters that its names stand for.</summary>
    public static string Plain(string text)
    {
        if (text.AsSpan().IndexOfAny(Written) < 0) return text;
        var plain = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
            if (text[i] == '\\' && i + 1 < text.Length && IsAsciiPunctuation(text[i + 1])) plain.Append(text[++i]);
            else if (text[i] == '&' && Entity(text, i, out var length) is { } said)
            {
                plain.Append(said);
                i += length - 1;
            }
            else plain.Append(text[i]);
        return plain.ToString();
    }
}

/// <summary>The parts of links.</summary>
internal static class LinkRules
{
    private const int LongestName = 999, DeepestParentheses = 32;

    /// <summary>The name in brackets that begins here, and where the brackets end. Null when there is none.</summary>
    public static (string Name, int End)? Name(string text, int at)
    {
        if (at >= text.Length || text[at] != '[') return null;
        for (var i = at + 1; i < text.Length && i - at <= LongestName + 1; i++)
            if (text[i] == '\\') i++;
            else if (text[i] == '[') return null;
            else if (text[i] == ']') return (text[(at + 1)..i], i + 1);
        return null;
    }

    /// <summary>A name as it is compared: without the difference between small and capital letters or between one space and several.</summary>
    public static string Folded(string name)
    {
        var folded = new StringBuilder(name.Length);
        foreach (var c in name)
            if (c is ' ' or '\t' or '\n' or '\r')
            {
                if (folded.Length > 0 && folded[^1] != ' ') folded.Append(' ');
            }
            else if (c is 'ß' or 'ẞ') folded.Append("SS");
            else folded.Append(char.ToUpperInvariant(char.ToLowerInvariant(c)));
        if (folded.Length > 0 && folded[^1] == ' ') folded.Length--;
        return folded.ToString();
    }

    /// <summary>Where a link leads, as it is written here.</summary>
    public static (string Target, int End)? Target(string text, int at)
    {
        if (at < text.Length && text[at] == '<')
        {
            for (var i = at + 1; i < text.Length; i++)
                if (text[i] == '\\') i++;
                else if (text[i] is '<' or '\n') return null;
                else if (text[i] == '>') return (Characters.Plain(text[(at + 1)..i]), i + 1);
            return null;
        }
        var (deep, end) = (0, at);
        for (; end < text.Length && text[end] > ' ' && text[end] != '\x7f'; end++)
            if (text[end] == '\\' && end + 1 < text.Length && Characters.IsAsciiPunctuation(text[end + 1])) end++;
            else if (text[end] == '(' && ++deep > DeepestParentheses) return null;
            else if (text[end] == ')' && --deep < 0) break;
        return deep > 0 ? null : (Characters.Plain(text[at..end]), end);
    }

    /// <summary>A title in quotes or parentheses.</summary>
    public static (string Title, int End)? Title(string text, int at)
    {
        if (at >= text.Length || text[at] is not ('"' or '\'' or '(')) return null;
        var close = text[at] == '(' ? ')' : text[at];
        for (var i = at + 1; i < text.Length; i++)
            if (text[i] == '\\') i++;
            else if (text[i] == close) return (Characters.Plain(text[(at + 1)..i]), i + 1);
            else if (text[i] == '(' && close == ')') return null;
        return null;
    }

    /// <summary>Passes over spaces and at most one end of a line.</summary>
    public static int Space(string text, int at)
    {
        var broken = false;
        for (; at < text.Length; at++)
            if (text[at] == '\n')
            {
                if (broken) break;
                broken = true;
            }
            else if (text[at] is not (' ' or '\t')) break;
        return at;
    }

    /// <summary>What a name of a link stands for: <c>[name]: target "title"</c>.</summary>
    public static (string Name, string Target, string? Title, int End)? Definition(string text, int at)
    {
        if (Name(text, at) is not var (name, colon) || colon >= text.Length || text[colon] != ':' || Folded(name) is not { Length: > 0 } folded) return null;
        var from = Space(text, colon + 1);
        if (Target(text, from) is not var (target, end) || end == from) return null;
        var next = Space(text, end);
        if (next > end && Title(text, next) is var (title, after) && LineEnd(text, after) is { } whole) return (folded, target, title, whole);
        return LineEnd(text, end) is { } line ? (folded, target, null, line) : null;
    }

    /// <summary>Where the next line begins, when nothing but spaces is left in this one.</summary>
    private static int? LineEnd(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at == text.Length ? at : text[at] == '\n' ? at + 1 : null;
    }
}

/// <summary>What is HTML in Markdown.</summary>
internal static class HtmlRules
{
    private static readonly string[] Raw = ["script", "pre", "style", "textarea"];

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "base", "basefont", "blockquote", "body", "caption", "center", "col", "colgroup", "dd", "details", "dialog", "dir", "div", "dl", "dt", "fieldset", "figcaption",
        "figure", "footer", "form", "frame", "frameset", "h1", "h2", "h3", "h4", "h5", "h6", "head", "header", "hr", "html", "iframe", "legend", "li", "link", "main", "menu", "menuitem", "nav",
        "noframes", "ol", "optgroup", "option", "p", "param", "search", "section", "summary", "table", "tbody", "td", "tfoot", "th", "thead", "title", "tr", "track", "ul",
    };

    /// <summary>Which of the seven ways to begin a block of HTML this line is, or 0.</summary>
    public static int Begins(ReadOnlySpan<char> line, bool alone)
    {
        if (line.StartsWith("<!--")) return 2;
        if (line.StartsWith("<?")) return 3;
        if (line.StartsWith("<![CDATA[")) return 5;
        if (line.StartsWith("<!") && line.Length > 2 && char.IsAsciiLetter(line[2])) return 4;
        var closing = line.StartsWith("</");
        var from = closing ? 2 : 1;
        var to = from;
        while (to < line.Length && (char.IsAsciiLetterOrDigit(line[to]) || line[to] == '-')) to++;
        var name = line[from..to].ToString();
        var after = line[to..];
        var ends = after.Length == 0 || after[0] is ' ' or '\t' or '>';
        var raw = Raw.Contains(name, StringComparer.OrdinalIgnoreCase);
        if (!closing && raw && ends) return 1;
        if (Blocks.Contains(name) && (ends || after.StartsWith("/>"))) return 6;
        return alone && !(raw && !closing) && Tag(line, 0) is > 0 and var length && line[length..].Trim(" \t").Length == 0 ? 7 : 0;
    }

    /// <summary>Whether a block that began in one of the first five ways ends in this line.</summary>
    public static bool Ends(int kind, ReadOnlySpan<char> line) => kind switch
    {
        1 => line.Contains("</script>", StringComparison.OrdinalIgnoreCase) || line.Contains("</pre>", StringComparison.OrdinalIgnoreCase) || line.Contains("</style>", StringComparison.OrdinalIgnoreCase) || line.Contains("</textarea>", StringComparison.OrdinalIgnoreCase),
        2 => line.Contains("-->", StringComparison.Ordinal),
        3 => line.Contains("?>", StringComparison.Ordinal),
        4 => line.Contains('>'),
        5 => line.Contains("]]>", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>The length of the tag that begins here, or 0.</summary>
    public static int Tag(ReadOnlySpan<char> text, int at)
    {
        var i = at + 1;
        var closing = i < text.Length && text[i] == '/';
        if (closing) i++;
        if (i >= text.Length || !char.IsAsciiLetter(text[i])) return 0;
        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '-')) i++;
        while (true)
        {
            var before = i;
            i = Blank(text, i);
            if (i < text.Length && text[i] == '>') return i + 1 - at;
            if (closing) return 0;
            if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '>') return i + 2 - at;
            if (i == before || i >= text.Length || !(char.IsAsciiLetter(text[i]) || text[i] is '_' or ':')) return 0;
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '_' or ':' or '.' or '-')) i++;
            var equals = Blank(text, i);
            if (equals >= text.Length || text[equals] != '=') continue;
            i = Blank(text, equals + 1);
            if (i >= text.Length) return 0;
            if (text[i] is '"' or '\'')
            {
                var close = text[(i + 1)..].IndexOf(text[i]);
                if (close < 0) return 0;
                i += close + 2;
            }
            else
            {
                var from = i;
                while (i < text.Length && !(text[i] is ' ' or '\t' or '\n' or '"' or '\'' or '=' or '<' or '>' or '`')) i++;
                if (i == from) return 0;
            }
        }
    }

    private static int Blank(ReadOnlySpan<char> text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t' or '\n') at++;
        return at;
    }
}
