using System.Globalization;

namespace Druk.Typography;

/// <summary>Scripts that Druk cannot set. Their letters would be there, but in the wrong order or shape, and nobody would be told.</summary>
internal static class Scripts
{
    // Blocks of Unicode, each with its first and last character.
    private static ReadOnlySpan<int> Blocks =>
    [
        0x0590, 0x08FF, // from right to left: Hebrew, Arabic, Syriac, Thaana and others
        0x0900, 0x109F, // India, Thailand, Laos, Tibet and Myanmar
        0x1100, 0x11FF, // parts of Korean syllables; whole ones are elsewhere
        0x1700, 0x18AF, // the Philippines, Cambodia and Mongolia
        0x1900, 0x1C7F, 0x1CC0, 0x1CFF, // more of South and Southeast Asia
        0x200F, 0x200F, 0x202B, 0x202B, 0x202E, 0x202E, 0x2067, 0x2067, // not to be seen, but what stands by them runs from right to left
        0xA800, 0xAAFF, 0xABC0, 0xABFF,
        0xD7B0, 0xD7FF,
        0xFB1D, 0xFDFF, 0xFE70, 0xFEFE, // Hebrew and Arabic letters that are joined already still run from right to left
        0x10800, 0x11FFF,
        0x1E800, 0x1EFFF,
    ];

    /// <summary>Whether a character belongs to one of them.</summary>
    public static bool NeedMore(int character)
    {
        if (character < 0x0590) return false;
        var blocks = Blocks;
        for (var i = 0; i < blocks.Length && character >= blocks[i]; i += 2) if (character <= blocks[i + 1]) return !IsSign(character);
        return false;
    }

    /// <summary>
    /// Whether a character has nothing to say in the scripts that Druk sets, whatever a font draws for it: those that join letters or keep them apart, those that
    /// make text run from left to right, as it does here anyway, and signs of formulas that nobody writes out.
    /// </summary>
    public static bool IsSilent(int character) => character is 0x034F or (>= 0x200C and <= 0x200E) or 0x202A or 0x202C or 0x202D or (>= 0x2060 and <= 0x2064) or 0x2066 or 0x2068 or 0x2069 or 0xFEFF;

    /// <summary>Digits and signs of money, such as ฿, that run from left to right and keep their shape.</summary>
    private static bool IsSign(int character) => character is >= 0x0900 and < 0x2000 && CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.CurrencySymbol or UnicodeCategory.DecimalDigitNumber;
}
