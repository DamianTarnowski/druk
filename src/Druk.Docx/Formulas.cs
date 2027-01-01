using System.Text;
using System.Xml.Linq;

namespace Druk.Docx;

/// <summary>Writes a formula of Word in one line, as people type them: <c>(a+b)/c</c>, <c>x²</c>, <c>√(2)</c> (ISO/IEC 29500-1, 22.1).</summary>
internal static class Formulas
{
    /// <summary>Writes one element and all in it. No part of a file is deeper than it may be, or it would not have been opened.</summary>
    public static void Write(XElement one, StringBuilder to)
    {
        XElement? Part(string name) => one.Elements().FirstOrDefault(part => part.Name.LocalName == name);

        string? Says(string name) => one.Elements().FirstOrDefault(part => part.Name.LocalName == one.Name.LocalName + "Pr")?.Elements().FirstOrDefault(part => part.Name.LocalName == name)?.Attributes().FirstOrDefault(its => its.Name.LocalName == "val")?.Value;

        switch (one.Name.LocalName)
        {
            case "t":
                to.Append(one.Value);
                break;
            case "f":
                Together(Part("num"), to);
                to.Append('/');
                Together(Part("den"), to);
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
                to.Append(Says("chr") ?? "∫");
                Beside(Part("sub"), to, false);
                Beside(Part("sup"), to, true);
                to.Append(' ');
                Together(Part("e"), to);
                break;
            case "d":
                to.Append(Says("begChr") ?? "(");
                var isNext = false;
                foreach (var part in one.Elements().Where(part => part.Name.LocalName == "e"))
                {
                    if (isNext) to.Append(Says("sepChr") ?? "|");
                    isNext = true;
                    Inside(part, to);
                }
                to.Append(Says("endChr") ?? ")");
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
            else if (only is not null || one.Name.LocalName != "r") return null;
            else only = one;
        var words = only?.Elements().Where(one => one.Name.LocalName == "t").Take(2).ToArray() ?? [];
        return words.Length == 1 && words[0].Value is { Length: > 0 and <= 30 } word && word.All(char.IsLetterOrDigit) ? word : null;
    }
}
