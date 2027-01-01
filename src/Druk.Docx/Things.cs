using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>What people see in a paragraph and the file does not hold as text, in words: symbols, boxes to tick, formulas and some fields.</summary>
internal static class Things
{
    /// <summary>What one of them says. Pictures and the marks of notes are not among them.</summary>
    public static (string Text, bool IsNumber)? Say(in Sight step, Counting counting)
    {
        var (node, w) = (step.Node, step.Node.Name.Namespace);
        switch (node.Name.LocalName)
        {
            case "sym" when int.TryParse((string?)node.Attribute(w + "char"), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var sign) && sign is > ' ' and < 0x10000 and not (>= 0xD800 and < 0xE000):
                return (Symbols.Of((string?)node.Attribute(w + "font"), (char)sign).ToString(), false);
            case "fldChar" when node.Element(w + "ffData")?.Element(w + "checkBox") is { } box:
                return (Phrase.Is(box.Element(w + "checked") ?? box.Element(w + "default")) ? "☒" : "☐", false);
            case "ruby": // how Chinese and Japanese signs are read stands above them, and behind them in a line
                string Inside(string name) => string.Concat(node.Elements(w + name).Descendants(w + "t").Where(one => one.Parent is { } run && !counting.IsHidden(run, null)).Select(one => one.Value));
                var (signs, sound) = (Inside("rubyBase"), Inside("rt"));
                return (sound.Length > 0 ? $"{signs}({sound})" : signs, false);
            case "oMath" or "oMathPara":
                return (Formulas.Of(node).Trim(), true);
            default:
                return step.Field is { } field && field.From == field.To && Formulas.Of(field.Code.ToString()) is { } words ? (words.Trim(), true) : null;
        }
    }

    /// <summary>Whether two texts would be one number side by side, such as 1 and ½ as a formula.</summary>
    public static bool IsOneNumber(StringBuilder before, ReadOnlySpan<char> after)
    {
        if (before.Length == 0) return false;
        ReadOnlySpan<char> last = before.Length > 1 ? [before[^2], before[^1]] : [before[^1]];
        return Rune.DecodeFromUtf16(after, out var first, out _) == System.Buffers.OperationStatus.Done && Rune.IsDigit(first) && Rune.DecodeLastFromUtf16(last, out var end, out _) == System.Buffers.OperationStatus.Done && Rune.IsDigit(end);
    }
}
