namespace Druk.Docx;

/// <summary>What the signs of fonts mean that have pictures in the places of letters. Word still writes the boxes of many forms with them.</summary>
internal static class Symbols
{
    // From 0x41 and 0x61 on, as Adobe's Symbol has them.
    private const string Capitals = "ΑΒΧΔΕΦΓΗΙϑΚΛΜΝΟΠΘΡΣΤΥςΩΞΨΖ", Small = "αβχδεφγηιϕκλμνοπθρστυϖωξψζ";

    /// <summary>The sign that looks like it, or U+FFFD where nobody can tell.</summary>
    /// <param name="font">The name of the font.</param>
    /// <param name="sign">The sign, in the private area from U+F000 on or without that.</param>
    public static char Of(string? font, char sign)
    {
        if (sign is >= '\uF000' and <= '\uF0FF') sign -= '\uF000';
        else if (sign is >= '\uE000' and <= '\uF8FF') return '\uFFFD';
        var known = font?.Trim().ToUpperInvariant() switch
        {
            "WINGDINGS" => sign switch
            {
                '\u006C' or '\u009F' => '●', '\u006E' => '■', '\u006F' or '\u00A8' or '\u0071' or '\u0072' => '☐', '\u00A7' => '▪', '\u00FD' => '☒', '\u00FE' => '☑', '\u00FC' => '✓', '\u00FB' => '✗',
                '\u00DF' or '\u00E7' => '←', '\u00E0' or '\u00E8' => '→', '\u00E1' or '\u00E9' => '↑', '\u00E2' or '\u00EA' => '↓', '\u00D8' => '➢', '\u0076' => '❖', '\u0075' => '◆', '\u0028' or '\u0029' => '☎', '\u002A' => '✉', '\u004A' => '☺', '\u004C' => '☹',
                _ => '\0',
            },
            "WINGDINGS 2" => sign switch { '\u0050' => '✓', '\u004F' => '✗', '\u0051' or '\u0053' or '\u0054' => '☒', '\u0052' => '☑', '\u00A3' or '\u0030' => '☐', _ => '\0' },
            "SYMBOL" => sign switch
            {
                >= 'A' and <= 'Z' => Capitals[sign - 'A'],
                >= 'a' and <= 'z' => Small[sign - 'a'],
                '\u0022' => '∀', '\u0024' => '∃', '\u0027' => '∋', '\u002D' => '−', '\u0040' => '≅', '\u005C' => '∴', '\u005E' => '⊥',
                >= ' ' and <= '~' => sign,
                '\u00A0' => '€', '\u00A2' => '′', '\u00A3' => '≤', '\u00A4' => '⁄', '\u00A5' => '∞', '\u00AB' => '↔', '\u00AC' => '←', '\u00AD' => '↑', '\u00AE' => '→', '\u00AF' => '↓', '\u00B0' => '°', '\u00B1' => '±', '\u00B2' => '″', '\u00B3' => '≥',
                '\u00B4' => '×', '\u00B6' => '∂', '\u00B7' => '•', '\u00B8' => '÷', '\u00B9' => '≠', '\u00BA' => '≡', '\u00BB' => '≈', '\u00BC' => '…', '\u00C6' => '∅', '\u00C7' => '∩', '\u00C8' => '∪', '\u00CC' => '⊂', '\u00CE' => '∈', '\u00CF' => '∉',
                '\u00D2' => '®', '\u00D3' => '©', '\u00D4' => '™', '\u00D5' => '∏', '\u00D6' => '√', '\u00D7' => '⋅', '\u00D8' => '¬', '\u00D9' => '∧', '\u00DA' => '∨', '\u00DB' => '⇔', '\u00DC' => '⇐', '\u00DE' => '⇒', '\u00E5' => '∑', '\u00F2' => '∫',
                _ => '\0',
            },
            _ => sign is > ' ' and <= '~' or > '\u00FF' ? sign : '\0', // an ordinary font
        };
        return known == '\0' ? sign > '\u00FF' ? sign : '\uFFFD' : known;
    }
}
