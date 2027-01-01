using System.Text;

namespace Druk.Docx;

internal static partial class Formulas
{
    private const int MostInside = 20;

    /// <summary>What Word shows for a field that has no text of its own in the file: the words on a button (<c>MACROBUTTON</c>), or a formula of the time before Word had any, such as <c>EQ \f(1;2)</c>.</summary>
    public static string? Of(string code)
    {
        var said = code.AsSpan().Trim();
        var end = said.IndexOfAny(" \t\n\\");
        if (end <= 0) return null;
        var rest = said[end..].TrimStart();
        if (said[..end].Equals("EQ", StringComparison.OrdinalIgnoreCase))
        {
            var (at, made) = (0, new StringBuilder());
            while (at < rest.Length) made.AppendJoin("", Parts(rest, ref at, 0, out _)).Append(at < rest.Length ? ")" : "");
            return Settled(made);
        }
        if (!said[..end].Equals("MACROBUTTON", StringComparison.OrdinalIgnoreCase) && !said[..end].Equals("GOTOBUTTON", StringComparison.OrdinalIgnoreCase)) return null;
        return rest.IndexOfAny(" \t\n") is > 0 and var name ? rest[name..].Trim().ToString() : null;
    }

    // What stands between brackets, up to the one that closes them.
    private static List<string> Parts(ReadOnlySpan<char> code, ref int at, int depth, out char between)
    {
        // Where semicolons part them, a comma belongs to a number.
        between = ',';
        for (int i = at, open = 0; i < code.Length && open >= 0; i++)
            if (code[i] == '\\') i++;
            else if (code[i] == ';' && open == 0) between = ';';
            else open += code[i] switch { '(' => 1, ')' => -1, _ => 0 };
        var (made, parts, inside) = (new StringBuilder(), new List<string>(), 0);
        for (; at < code.Length; at++)
        {
            var one = code[at];
            if (one == '\\')
            {
                if (at + 1 == code.Length) continue;
                if (!char.IsAsciiLetter(code[at + 1]) && code[at + 1] != '*') made.Append(code[++at]);
                else if (depth < MostInside) Command(code, ref at, made, depth);
            }
            else if (one == ')' && inside-- == 0) break;
            else if (one == between && inside == 0 && depth > 0)
            {
                parts.Add(made.ToString().Trim());
                made.Clear();
            }
            else
            {
                if (one == '(') inside++;
                made.Append(one);
            }
        }
        at++;
        parts.Add(depth > 0 ? made.ToString().Trim() : made.ToString());
        return parts;
    }

    // Leaves the place at the last sign it has read.
    private static void Command(ReadOnlySpan<char> code, ref int at, StringBuilder to, int depth)
    {
        var (name, raised, sign, opens, closes) = ("", 0, '∫', '(', ')');
        while (at + 1 < code.Length && code[at] == '\\')
        {
            at++;
            if (code[at] == '*')
            {
                // How the field looks: a word, perhaps between quotation marks.
                for (at++; at < code.Length && code[at] == ' ';) at++;
                if (at < code.Length && code[at] == '"') for (at++; at < code.Length && code[at] != '"';) at++;
                while (at < code.Length && code[at] != ' ') at++;
                at--;
                return;
            }
            var from = at;
            while (at < code.Length && char.IsAsciiLetter(code[at])) at++;
            var its = code[from..at].ToString().ToLowerInvariant();
            if (name.Length == 0) name = its;
            else if (its is "up" or "do") raised = its == "up" ? 1 : -1;
            else if (its is "su" or "pr") sign = its == "su" ? '∑' : '∏';
            else if (its is "lc" or "rc" or "bc" && at + 1 < code.Length && code[at] == '\\')
            {
                var bracket = code[at + 1];
                if (its != "rc") opens = bracket;
                if (its != "lc") closes = its == "rc" ? bracket : bracket switch { '{' => '}', '[' => ']', '(' => ')', '<' => '>', _ => bracket };
                at += 2;
            }
            while (at < code.Length && (code[at] is ' ' or '-' || char.IsAsciiDigit(code[at]))) at++;
        }
        if (at >= code.Length || code[at] != '(')
        {
            at--;
            return;
        }
        at++;
        var parts = Parts(code, ref at, depth + 1, out var between);
        at--;
        switch (name)
        {
            case "f" when parts.Count == 2:
                if (Things.IsOneNumber(to, parts[0])) to.Append(' ');
                to.Append(Grouped(parts[0])).Append('/').Append(Grouped(parts[1])).Append(Edge);
                break;
            case "r":
                if (parts.Count == 2 && parts[0].Length > 0) to.Append(Grouped(parts[0]));
                to.Append("√(").Append(parts[^1]).Append(')');
                break;
            case "s" when raised != 0 || parts.Count == 2:
                // Two stand one above the other, as the numbers before the sign of an element do.
                foreach (var (i, part) in parts.Index())
                {
                    var isUp = raised != 0 ? raised > 0 : i == 0;
                    if (part.Length > 0 && !part.AsSpan().ContainsAnyExceptInRange('0', '9')) foreach (var digit in part) to.Append(RaisedDigits.Lifted(digit, isUp));
                    else if (part.Length > 0) to.Append(isUp ? '^' : '_').Append(Grouped(part));
                }
                break;
            case "b":
                to.Append(opens).AppendJoin(between, parts).Append(closes);
                break;
            case "i" when parts.Count == 3:
                to.Append(sign);
                if (parts[0].Length > 0) to.Append('_').Append(Grouped(parts[0]));
                if (parts[1].Length > 0) to.Append('^').Append(Grouped(parts[1]));
                to.Append(' ').Append(parts[2]);
                break;
            case "a" or "l":
                to.AppendJoin(name == "a" ? "; " : $"{between} ", parts);
                break;
            default:
                foreach (var part in parts)
                {
                    if (Things.IsOneNumber(to, part)) to.Append(' ');
                    to.Append(part);
                }
                break;
        }

        static string Grouped(string part) => part.Length is > 0 and <= 30 && part.EnumerateRunes().All(one => Rune.IsLetterOrDigit(one) || one.Value is ',' or '.') ? part : $"({part})";
    }
}
