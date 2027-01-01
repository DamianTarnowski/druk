using System.Text;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>Writes a formula of Word in one line, as people type them: <c>(a+b)/c</c>, <c>x²</c>, <c>√(2)</c> (ISO/IEC 29500-1, 22.1).</summary>
internal static partial class Formulas
{
    private const char Edge = '\u0001'; // behind a fraction, until it is known what follows; no XML holds it

    /// <summary>What a formula says. No part of a file is deeper than it may be, or it would not have been opened.</summary>
    public static string Of(XElement formula)
    {
        var made = new StringBuilder();
        Write(formula, made);
        return Settled(made);
    }

    private static string Settled(StringBuilder made)
    {
        for (var i = made.Length - 1; i >= 0; i--)
            if (made[i] == Edge && i + 1 < made.Length && (char.IsLetterOrDigit(made[i + 1]) || char.IsHighSurrogate(made[i + 1]))) made[i] = ' ';
        return made.Replace(Edge.ToString(), "").ToString();
    }

    private static void Write(XElement one, StringBuilder to)
    {
        var start = to.Length;
        Say(one, to);
        // Three and three quarters are not 33/4. What stands in runs side by side is one number.
        if (one.Name.LocalName is not ("f" or "sSup" or "sSub" or "sSubSup" or "sPre" or "rad") || start == 0 || to.Length == start) return;
        var said = to.ToString(start, Math.Min(2, to.Length - start));
        var tail = to.ToString(start, to.Length - start);
        to.Length = start;
        if (Things.IsOneNumber(to, said)) to.Append(' ');
        to.Append(tail);
    }

    private static void Say(XElement one, StringBuilder to)
    {
        XElement? Part(string name) => one.Elements().FirstOrDefault(part => part.Name.LocalName == name);

        string? Sign(string name) => First(one.Elements().FirstOrDefault(part => part.Name.LocalName == one.Name.LocalName + "Pr")?.Elements().FirstOrDefault(part => part.Name.LocalName == name)?.Attributes().FirstOrDefault(its => its.Name.LocalName == "val")?.Value);

        switch (one.Name.LocalName)
        {
            case "r" when IsHidden(one):
                break;
            case "t":
                to.Append(one.Value);
                break;
            case "f":
                Together(Part("num"), to);
                to.Append('/');
                Together(Part("den"), to);
                to.Append(Edge);
                break;
            case "sSup" or "sSub" or "sSubSup":
                Together(Part("e"), to);
                Beside(Part("sub"), to, false);
                Beside(Part("sup"), to, true);
                break;
            case "rad":
                if (Part("deg") is { } root && root.Elements().Any(its => its.Name.LocalName is not "ctrlPr")) Together(root, to);
                to.Append("√(");
                Inside(Part("e"), to);
                to.Append(')');
                break;
            case "nary":
                to.Append(Sign("chr") ?? "∫");
                Beside(Part("sub"), to, false);
                Beside(Part("sup"), to, true);
                to.Append(' ');
                Together(Part("e"), to);
                break;
            case "d":
                to.Append(Sign("begChr") ?? "(");
                var (isNext, between) = (false, Sign("sepChr") ?? "|");
                foreach (var part in one.Elements().Where(part => part.Name.LocalName == "e"))
                {
                    if (isNext) to.Append(between);
                    isNext = true;
                    Inside(part, to);
                }
                to.Append(Sign("endChr") ?? ")");
                break;
            case "mr" or "eqArr":
                foreach (var part in one.Elements().Where(part => part.Name.LocalName == "e"))
                {
                    Inside(part, to);
                    to.Append("; ");
                }
                break;
            case var name when name.EndsWith("Pr", StringComparison.Ordinal) || name is "del" or "moveFrom":
                break;
            default:
                Inside(one, to);
                break;
        }
    }

    // It is one sign, whatever a file says.
    private static string? First(string? text) => text is { Length: > 1 } ? text[..(char.IsHighSurrogate(text[0]) ? 2 : 1)] : text;

    private static bool IsHidden(XElement run) => run.Elements().Any(one => one.Name.LocalName == "rPr" && one.Name.Namespace != run.Name.Namespace && one.Elements().FirstOrDefault(its => its.Name.LocalName == "vanish") is { } hides && Phrase.Is(hides));

    private static void Inside(XElement? around, StringBuilder to)
    {
        foreach (var one in around?.Elements() ?? []) Write(one, to);
    }

    // One number or one letter needs nothing around it.
    private static void Together(XElement? part, StringBuilder to)
    {
        if (Alone(part) is { } word) to.Append(word);
        else
        {
            to.Append('(');
            Inside(part, to);
            to.Append(')');
        }
    }

    private static void Beside(XElement? part, StringBuilder to, bool isRaised)
    {
        if (part is null || !part.Elements().Any(one => one.Name.LocalName != "ctrlPr")) return;
        if (Alone(part) is { } word && !word.AsSpan().ContainsAnyExceptInRange('0', '9')) foreach (var digit in word) to.Append(RaisedDigits.Lifted(digit, isRaised));
        else
        {
            to.Append(isRaised ? '^' : '_');
            Together(part, to);
        }
    }

    private static string? Alone(XElement? part)
    {
        XElement? only = null;
        foreach (var one in part?.Elements() ?? [])
            if (one.Name.LocalName == "ctrlPr") continue;
            else if (only is not null || one.Name.LocalName != "r" || IsHidden(one)) return null;
            else only = one;
        var words = only?.Elements().Where(one => one.Name.LocalName == "t").Take(2).ToArray() ?? [];
        return words.Length == 1 && words[0].Value is { Length: > 0 and <= 30 } word && word.EnumerateRunes().All(Rune.IsLetterOrDigit) ? word : null;
    }
}
