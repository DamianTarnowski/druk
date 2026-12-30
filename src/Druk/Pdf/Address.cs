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

    private static string? Host(string host)
    {
        var labels = Accents.Compose(host).ToLowerInvariant().Split('.');
        for (var i = 0; i < labels.Length; i++)
        {
            if (labels[i].Length > 63) return null;
            if (!Ascii.IsValid(labels[i])) labels[i] = "xn--" + Punycode(labels[i]);
            if (labels[i].Length > 63) return null;
        }
        return string.Join('.', labels);
    }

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
