using System.Globalization;
using System.Text;
using Druk.Typography;

namespace Druk.Pdf;

/// <summary>An address to link to. In a PDF it has only ASCII characters, so other letters are written the way browsers send them.</summary>
internal static class Address
{
    /// <summary>The address as it goes into the file, or null when it is not one that a document may open.</summary>
    public static string? Clean(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto" or "tel")) return null;
        var address = uri.AbsoluteUri; // only the name of the server still has letters of its own here
        if (!Ascii.IsValid(uri.Host))
        {
            if (Host(uri.Host) is not { } host) return null;
            address = address.Replace(uri.Host, host, StringComparison.Ordinal);
        }
        return address.AsSpan().ContainsAnyExceptInRange('!', '~') ? null : address;
    }

    /// <summary>
    /// The name of a server as it is looked up. Capitals, separate accents, full stops of East Asian scripts and letters as wide as theirs become plain ones. Of
    /// everything else that a browser would read as something other than it is (Unicode Technical Standard 46), nothing is guessed: the answer is null.
    /// </summary>
    private static string? Host(string host)
    {
        var name = new StringBuilder(host.Length);
        foreach (var rune in host.EnumerateRunes())
        {
            var letter = rune.Value switch { 0x3002 or 0xFF61 => new('.'), >= 0xFF01 and <= 0xFF5E => new(rune.Value - 0xFEE0), _ => rune };
            if (letter.IsAscii ? !(Rune.IsLetterOrDigit(letter) || letter.Value is '-' or '_' or '.') : IsReadOtherwise(letter)) return null;
            name.Append(letter.ToString());
        }
        var composed = Accents.Compose(name.ToString()); // which may make one of those out of two that are not
        foreach (var letter in composed.EnumerateRunes()) if (!letter.IsAscii && IsReadOtherwise(letter)) return null;
        var labels = composed.ToLowerInvariant().Split('.');
        for (var i = 0; i < labels.Length; i++)
        {
            if (labels[i].Length > 63 || labels[i].Length == 0 && i < labels.Length - 1) return null;
            if (!Ascii.IsValid(labels[i])) labels[i] = "xn--" + Punycode(labels[i]);
            if (labels[i].Length > 63) return null;
        }
        return string.Join('.', labels);
    }

    private static bool IsReadOtherwise(Rune rune)
    {
        if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || rune == Rune.ReplacementChar) return true;
        for (var i = 0; i < Otherwise.Length && Otherwise[i] <= rune.Value; i += 2) if (rune.Value <= Otherwise[i + 1]) return true;
        return false;
    }

    /// <summary>
    /// First and last of characters that stand for others in the name of a server, such as ligatures, superscripts and letters in circles, or for nothing: those
    /// whose compatibility form without capitals (Unicode Standard Annex 15, form KC) is not simply the small letter, and the ones to be ignored. Computed from
    /// the Unicode Character Database 16.
    /// </summary>
    private static ReadOnlySpan<int> Otherwise =>
    [
        0xA8, 0xA8, 0xAA, 0xAA, 0xAF, 0xAF, 0xB2, 0xB5, 0xB8, 0xBA, 0xBC, 0xBE, 0x130, 0x130, 0x132, 0x133, 0x13F, 0x140, 0x149, 0x149, 0x17F, 0x17F, 0x1C4, 0x1CC,
        0x1F1, 0x1F3, 0x2B0, 0x2B8, 0x2D8, 0x2DD, 0x2E0, 0x2E4, 0x345, 0x345, 0x34F, 0x34F, 0x37A, 0x37A, 0x384, 0x385, 0x3D0, 0x3D6, 0x3F0, 0x3F2, 0x3F5, 0x3F5,
        0x3F9, 0x3F9, 0x587, 0x587, 0x675, 0x678, 0xE33, 0xE33, 0xEB3, 0xEB3, 0xEDC, 0xEDD, 0xF0C, 0xF0C, 0xF77, 0xF77, 0xF79, 0xF79, 0x10FC, 0x10FC, 0x115F, 0x1160,
        0x13A0, 0x13FD, 0x17B4, 0x17B5, 0x180B, 0x180F, 0x1C80, 0x1C88, 0x1D2C, 0x1D2E, 0x1D30, 0x1D3A, 0x1D3C, 0x1D4D, 0x1D4F, 0x1D6A, 0x1D78, 0x1D78, 0x1D9B, 0x1DBF,
        0x1E9A, 0x1E9B, 0x1F80, 0x1FAF, 0x1FB2, 0x1FB4, 0x1FB7, 0x1FB7, 0x1FBC, 0x1FBD, 0x1FBF, 0x1FC4, 0x1FC7, 0x1FC7, 0x1FCC, 0x1FCF, 0x1FDD, 0x1FDF, 0x1FED, 0x1FEE,
        0x1FF2, 0x1FF4, 0x1FF7, 0x1FF7, 0x1FFC, 0x1FFE, 0x2011, 0x2011, 0x2017, 0x2017, 0x2024, 0x2026, 0x2033, 0x2034, 0x2036, 0x2037, 0x203C, 0x203C, 0x203E, 0x203E,
        0x2047, 0x2049, 0x2057, 0x2057, 0x2070, 0x209C, 0x20A8, 0x20A8, 0x2100, 0x2103, 0x2105, 0x2107, 0x2109, 0x2113, 0x2115, 0x2116, 0x2119, 0x211D, 0x2120, 0x2122,
        0x2124, 0x2124, 0x2128, 0x2128, 0x212C, 0x212D, 0x212F, 0x2131, 0x2133, 0x2139, 0x213B, 0x2140, 0x2145, 0x2149, 0x2150, 0x217F, 0x2189, 0x2189, 0x222C, 0x222D,
        0x222F, 0x2230, 0x2460, 0x24EA, 0x2A0C, 0x2A0C, 0x2A74, 0x2A76, 0x2C7C, 0x2C7D, 0x2D6F, 0x2D6F, 0x2E9F, 0x2E9F, 0x2EF3, 0x2FD5, 0x3036, 0x3036, 0x3038, 0x303A,
        0x309B, 0x309C, 0x309F, 0x309F, 0x30FF, 0x30FF, 0x3131, 0x318E, 0x3192, 0x319F, 0x3200, 0x3247, 0x3250, 0x327E, 0x3280, 0x33FF, 0xA69C, 0xA69D, 0xA770, 0xA770,
        0xA7F2, 0xA7F4, 0xA7F8, 0xA7F9, 0xAB5C, 0xAB5F, 0xAB69, 0xAB69, 0xAB70, 0xABBF, 0xFB00, 0xFB17, 0xFB20, 0xFB29, 0xFB4F, 0xFBB1, 0xFBD3, 0xFD3D, 0xFD50, 0xFDC7,
        0xFDF0, 0xFDFC, 0xFE00, 0xFE19, 0xFE30, 0xFE44, 0xFE47, 0xFE72, 0xFE74, 0xFFEE, 0x10781, 0x107BA, 0x1CCD6, 0x1CCF9, 0x1D400, 0x1D7FF, 0x1E030, 0x1E06D,
        0x1EE00, 0x1EEBB, 0x1F100, 0x1F10A, 0x1F110, 0x1F12E, 0x1F130, 0x1F14F, 0x1F16A, 0x1F16C, 0x1F190, 0x1F190, 0x1F200, 0x1F251, 0x1FBF0, 0x1FBF9, 0xE0100,
        0xE01EF,
    ];

    /// <summary>A name with any letters written with a to z, digits and hyphens (RFC 3492).</summary>
    private static string Punycode(string label)
    {
        const int Base = 36, Least = 1, Most = 26, Skew = 38, Damp = 700;
        var points = label.EnumerateRunes().Select(rune => rune.Value).ToArray();
        var output = new StringBuilder(string.Concat(label.Where(char.IsAscii)));
        int plain = output.Length, done = plain, bias = 72, next = 128, delta = 0;
        if (plain > 0) output.Append('-');
        while (done < points.Length)
        {
            var least = points.Where(point => point >= next).Min();
            delta += (least - next) * (done + 1);
            next = least;
            foreach (var point in points)
            {
                if (point < next) delta++;
                if (point != next) continue;
                var rest = delta;
                for (var k = Base; ; k += Base)
                {
                    var threshold = Math.Clamp(k - bias, Least, Most);
                    if (rest < threshold) break;
                    output.Append(Digit(threshold + (rest - threshold) % (Base - threshold)));
                    rest = (rest - threshold) / (Base - threshold);
                }
                output.Append(Digit(rest));
                delta = done == plain ? delta / Damp : delta / 2;
                done++;
                delta += delta / done;
                for (bias = 0; delta > (Base - Least) * Most / 2; bias += Base) delta /= Base - Least;
                bias += (Base - Least + 1) * delta / (delta + Skew);
                delta = 0;
            }
            delta++;
            next++;
        }
        return output.ToString();

        static char Digit(int value) => (char)(value < 26 ? 'a' + value : '0' + value - 26);
    }
}
