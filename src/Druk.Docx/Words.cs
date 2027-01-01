using System.Text;
using System.Xml;

namespace Druk.Docx;

/// <summary>Text as an XML file can hold it.</summary>
internal static class Words
{
    /// <summary>Text for an attribute or a property: in one line, without what XML has no place for.</summary>
    public static string InAttribute(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.ReplaceLineEndings(" ").EnumerateRunes()) // which turns half of a character into U+FFFD
            if (IsAllowed(rune)) clean.Append(rune.ToString());
            else if (rune.Value == '\t') clean.Append(' ');
        return clean.ToString();
    }

    /// <summary>Whether the character is one for XML and one that can be seen. Ends of lines and tabs are not.</summary>
    public static bool IsAllowed(Rune rune) => !Rune.IsControl(rune) && (rune.Utf16SequenceLength == 2 || XmlConvert.IsXmlChar((char)rune.Value));

    /// <summary>Whether all of a text can stand in a file as it is. Ends of lines and tabs can.</summary>
    public static bool IsPlain(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (text[i] is '\n' or '\r' or '\t') continue;
            else if (!Rune.TryGetRuneAt(text, i, out var rune) || !IsAllowed(rune)) return false;
            else i += rune.Utf16SequenceLength - 1;
        return true;
    }

    /// <summary>Whether all of a text can stand in an XML file, also what nobody would write by hand.</summary>
    public static bool IsXml(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i])) i++;
            else if (!XmlConvert.IsXmlChar(text[i])) return false;
        return true;
    }

    /// <summary>The beginning of a text for a message, in one line.</summary>
    public static string Short(string text, int most)
    {
        var cut = text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 2]) ? most - 2 : most - 1)] + "…";
        return cut.Any(one => char.IsControl(one) || one is '\u2028' or '\u2029') ? string.Concat(cut.Select(one => one == '\n' ? " / " : char.IsControl(one) || one is '\u2028' or '\u2029' ? " " : one.ToString())) : cut;
    }

    /// <summary>A language as Word writes them (BCP 47), or null when it is not one. Word wants to know the country as well.</summary>
    public static string? Language(string language)
    {
        var parts = language.Replace('_', '-').Split('-');
        if (parts.Length > 5 || parts[0].Length is < 2 or > 8 || !parts[0].All(char.IsAsciiLetter) || parts.Any(part => part.Length is 0 or > 8 || !part.All(char.IsAsciiLetterOrDigit))) return null;
        if (parts.Length > 1) return string.Join('-', parts);
        return parts[0].ToLowerInvariant() switch
        {
            "en" => "en-US",
            "cs" => "cs-CZ",
            "uk" => "uk-UA",
            "da" => "da-DK",
            "sv" => "sv-SE",
            "el" => "el-GR",
            "et" => "et-EE",
            "sl" => "sl-SI",
            "pl" or "sk" or "de" or "fr" or "es" or "it" or "pt" or "nl" or "hu" or "ro" or "bg" or "hr" or "lt" or "lv" or "fi" or "ru" => $"{parts[0].ToLowerInvariant()}-{parts[0].ToUpperInvariant()}",
            var other => other,
        };
    }
}
