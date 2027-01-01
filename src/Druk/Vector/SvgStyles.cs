using System.Text.RegularExpressions;

namespace Druk.Vector;

/// <summary>
/// The style sheets inside an SVG file. Selectors may name an element, classes and an id, together or alone, which is what drawing programs write. Anything
/// that looks at where an element stands is a gap.
/// </summary>
internal sealed partial class SvgStyles
{
    private const int MostWork = 20_000_000, MostRules = 100_000;

    private sealed record Rule(string? Element, string? Id, string[] Classes, (int Ids, int Classes, int Elements, int Order) Weight, List<(string Name, string Value, bool Important)> Says);

    // Rules by the first of these that they name: the id, a class or the element.
    private readonly Dictionary<string, List<Rule>> _rules = new(StringComparer.Ordinal);
    private readonly Gaps _gaps;
    private int _count;
    private long _work;

    public SvgStyles(SvgNode root, Gaps gaps)
    {
        _gaps = gaps;
        for (var waiting = new Stack<SvgNode>([root]); waiting.TryPop(out var node);)
        {
            if (node.Text is { Length: > 0 } text)
            {
                if (node["type"] is null or "" or "text/css" && node["media"] is null or "" or "all" or "screen" or "print") Read(text.ToString());
                else gaps.Add($"{node} of another kind");
            }
            for (var i = node.Children.Count - 1; i >= 0; i--) waiting.Push(node.Children[i]);
        }
    }

    /// <summary>What attributes, style sheets and the element itself say about its look, the last one winning in this order.</summary>
    public Dictionary<string, string> Of(SvgNode node)
    {
        if (node.Looks is { } known) return known;
        var looks = new Dictionary<string, string>();
        foreach (var (name, value) in node.Attributes)
            if (SvgLook.Names.Contains(name) && name is not ("transform" or "d")) looks[name] = Usual(name, value.Trim());
        var important = new List<(string, string)>();
        if (_rules.Count > 0)
        {
            var classes = new HashSet<string>(node["class"]?.Split((char[])[' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries) ?? [], StringComparer.Ordinal);
            var found = new List<Rule>();
            Find("#" + node["id"]);
            foreach (var one in classes) Find("." + one);
            Find(node.Name);
            Find("*");
            found.Sort((one, other) => one.Weight.CompareTo(other.Weight));
            foreach (var rule in found) Say(rule.Says);

            void Find(string key)
            {
                if (!_rules.TryGetValue(key, out var rules)) return;
                foreach (var rule in rules)
                {
                    Work(1 + rule.Classes.Length + rule.Says.Count);
                    if ((rule.Element is null || rule.Element == node.Name) && (rule.Id is null || rule.Id == node["id"]) && rule.Classes.All(classes.Contains)) found.Add(rule);
                }
            }
        }
        if (node["style"] is { } own) Say(Declarations(own));
        foreach (var (name, value) in important) looks[name] = value;
        return node.Looks = looks;

        void Say(List<(string Name, string Value, bool Important)> says)
        {
            foreach (var (name, value, isImportant) in says)
                if (isImportant) important.Add((name, value));
                else looks[name] = value;
        }
    }

    private void Work(int amount)
    {
        if ((_work += amount) > MostWork) throw new WrongSvgException("The style sheets of the SVG file take too much work.");
    }

    private void Read(string text)
    {
        text = Comments().Replace(text, " ").Replace("<!--", " ").Replace("-->", " ");
        for (var at = 0; at < text.Length;)
        {
            var open = text.IndexOfAny(['{', ';'], at);
            var head = (open < 0 ? text[at..] : text[at..open]).Trim();
            if (open < 0)
            {
                if (head.Length > 0) _gaps.Wrong("a style sheet that is cut short");
                return;
            }
            if (text[open] == ';')
            {
                if (head.Length > 0 && !head.StartsWith("@charset", StringComparison.Ordinal)) _gaps.Add(Short(head));
                at = open + 1;
                continue;
            }
            var close = End(text, open);
            if (close < 0)
            {
                _gaps.Wrong("a style sheet that is cut short");
                return;
            }
            at = close + 1;
            if (head == "@font-face") continue; // words are set in the font of the document
            if (head.StartsWith('@')) _gaps.Add(Short(head));
            else if (text.IndexOf('{', open + 1, close - open) >= 0) _gaps.Add("rules inside rules in a style sheet");
            else
            {
                var says = Declarations(text[(open + 1)..close]);
                for (var from = 0; from <= head.Length;)
                {
                    var comma = head.IndexOf(',', from);
                    if (comma < 0) comma = head.Length;
                    Add(head[from..comma].Trim(), says);
                    from = comma + 1;
                }
            }
        }
    }

    /// <summary>The bracket that closes this one.</summary>
    private static int End(string text, int open)
    {
        var depth = 0;
        for (var at = open; at >= 0; at = text.IndexOfAny(['{', '}'], at + 1))
            if ((depth += text[at] == '{' ? 1 : -1) == 0) return at;
        return -1;
    }

    private void Add(string selector, List<(string, string, bool)> says)
    {
        if (++_count > MostRules) throw new WrongSvgException("The style sheets of the SVG file have over 100,000 rules.");
        var match = Simple().Match(selector.Length > 1000 ? "" : selector);
        if (selector.Length is 0 or > 1000 || !match.Success)
        {
            _gaps.Add($"the selector \"{Short(selector)}\" in a style sheet");
            return;
        }
        var element = match.Groups["element"] is { Success: true, Value: not "*" } named ? named.Value : null;
        var ids = match.Groups["id"].Captures.Select(id => id.Value).ToArray();
        string[] classes = [.. match.Groups["class"].Captures.Select(one => one.Value)];
        if (ids.Distinct().Count() > 1) return; // no element has two
        var key = ids is [var id, ..] ? "#" + id : classes.Length > 0 ? "." + classes[0] : element ?? "*";
        if (!_rules.TryGetValue(key, out var rules)) _rules[key] = rules = [];
        rules.Add(new(element, ids.FirstOrDefault(), classes, (ids.Length, classes.Length, element is null ? 0 : 1, _count), says));
    }

    private List<(string Name, string Value, bool Important)> Declarations(string text)
    {
        var says = new List<(string, string, bool)>();
        foreach (var part in Comments().Replace(text, " ").Split(';'))
        {
            var colon = part.IndexOf(':');
            if (colon < 0) continue;
            var (name, value) = (part[..colon].Trim().ToLowerInvariant(), part[(colon + 1)..].Trim());
            var important = value.EndsWith("!important", StringComparison.OrdinalIgnoreCase);
            if (important) value = value[..^10].TrimEnd();
            Work(1);
            if (SvgLook.Names.Contains(name)) says.Add((name, Usual(name, value), important));
            else if (name == "font") Font(value, important);
        }
        return says;

        // All in one, as in "italic bold 12px/30px Georgia, serif". What comes after the size is the name of the font.
        void Font(string value, bool important)
        {
            var (weight, style, variant) = ("normal", "normal", "normal");
            foreach (var one in value.Split((char[])[' ', '\t', '\n', '\r'], 8, StringSplitOptions.RemoveEmptyEntries))
            {
                var word = one.ToLowerInvariant();
                if (word is "italic" or "oblique") style = word;
                else if (word is "small-caps") variant = word;
                else if (word is "bold" or "bolder" or "lighter" || word.Length is 3 or 4 && word.All(char.IsAsciiDigit)) weight = word;
                else if (char.IsAsciiDigit(word[0]) || word[0] == '.' || word is "medium" or "small" or "large" or "smaller" or "larger" or "x-small" or "x-large" or "xx-small" or "xx-large")
                {
                    says.Add(("font-size", word.Split('/')[0], important));
                    says.Add(("font-weight", weight, important));
                    says.Add(("font-style", style, important));
                    says.Add(("font-variant", variant, important));
                    return;
                }
            }
        }
    }

    /// <summary>Words that stand for a value are the same in capitals and in small letters.</summary>
    private static string Usual(string name, string value) =>
        name is "display" or "visibility" or "overflow" or "fill-rule" or "clip-rule" or "stroke-linecap" or "stroke-linejoin" or "font-size" or "font-weight" or "font-style" or "font-variant" or "letter-spacing" or "word-spacing" or "text-anchor" or "text-decoration" or "text-decoration-line"
            or "text-transform" or "dominant-baseline" or "alignment-baseline" or "baseline-shift" or "white-space" or "writing-mode" or "direction" || value.Length is 4 or 7 && value.ToLowerInvariant() is "none" or "inherit" ? value.ToLowerInvariant() : value;

    public static string Short(string text) => text.Length <= 60 ? text : text[..60] + "...";

    [GeneratedRegex(@"/\*.*?(\*/|\z)", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"^(?<element>\*|[A-Za-z][\w-]*)?(\.(?<class>-?[_A-Za-z][\w-]*)|#(?<id>[\w-]+))*\z")]
    private static partial Regex Simple();
}
