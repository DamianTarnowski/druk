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

    /// <summary>Digits and signs of money, such as ฿, that run from left to right and keep their shape.</summary>
    private static bool IsSign(int character) => character is >= 0x0900 and < 0x2000 && CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.CurrencySymbol or UnicodeCategory.DecimalDigitNumber;
}
