using System.Buffers.Binary;
using System.Text;

namespace Druk.Pixels;

/// <summary>
/// What the colours of a photo mean, by its ICC profile (ISO 15076-1), when that is made of three curves and a matrix, as those of cameras, phones and screens are, or of
/// one curve for greys. Any other is left aside, and the colours are taken for sRGB.
/// </summary>
internal sealed class ColourProfile
{
    private const int Fine = 14; // bits of light in the table back to sRGB

    // From the light of a profile, which is seen under D50, to that of sRGB (IEC 61966-2-1, with its white moved to D50 as Bradford does).
    private static ReadOnlySpan<double> ToSrgb => [3.1338561, -1.6168667, -0.4906146, -0.9787684, 1.9161415, 0.0334540, 0.0719453, -0.2289914, 1.4052427];

    private static readonly byte[] Written = Table(1 << Fine, 255, light => light <= 0.0031308 ? 12.92 * light : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055).Select(value => (byte)value).ToArray();

    private readonly int[][] _light = new int[3][]; // of the 256 values of a colour, out of 65535
    private readonly int[] _matrix = new int[9]; // times 4096, or nothing for greys

    private ColourProfile() { }

    /// <summary>Reads a profile. Nothing when it is of another kind or changes next to nothing.</summary>
    public static ColourProfile? Read(byte[]? profile, int channels)
    {
        if (profile is not { Length: > 132 }) return null;
        var made = new ColourProfile();
        var file = profile.AsSpan();
        if (channels == 1)
        {
            if (!file[16..].StartsWith("GRAY"u8) || Curve(Tag(file, "kTRC"u8)) is not { } curve) return null;
            made._light.AsSpan().Fill(Table(256, 65535, curve));
            (made._matrix[0], made._matrix[4], made._matrix[8]) = (4096, 4096, 4096);
        }
        else
        {
            if (!file[16..].StartsWith("RGB XYZ "u8)) return null;
            Span<double> from = stackalloc double[9]; // a row for each of X, Y and Z
            for (var i = 0; i < 3; i++)
            {
                var name = "rgb"[i];
                var place = Tag(file, Encoding.ASCII.GetBytes($"{name}XYZ"));
                if (place.Length < 20 || Curve(Tag(file, Encoding.ASCII.GetBytes($"{name}TRC"))) is not { } curve) return null;
                made._light[i] = Table(256, 65535, curve);
                for (var j = 0; j < 3; j++) from[3 * j + i] = BinaryPrimitives.ReadInt32BigEndian(place[(8 + 4 * j)..]) / 65536.0;
            }
            for (var row = 0; row < 3; row++)
                for (var column = 0; column < 3; column++)
                {
                    var sum = 0.0;
                    for (var i = 0; i < 3; i++) sum += ToSrgb[3 * row + i] * from[3 * i + column];
                    made._matrix[3 * row + column] = (int)Math.Clamp(Math.Floor(sum * 4096 + 0.5), -40_000, 40_000);
                }
        }

        // Most say sRGB in their own words.
        uint[] colours = [0xFF000000, 0xFFFFFFFF, 0xFF808080, 0xFF303030, 0xFF2030E0, 0xFF30D040, 0xFFE05020, 0xFF90A0D0];
        var changed = colours.ToArray();
        made.Change(changed);
        var most = 0;
        for (var i = 0; i < colours.Length; i++) for (var shift = 0; shift < 24; shift += 8) most = Math.Max(most, Math.Abs((int)(colours[i] >> shift & 255) - (int)(changed[i] >> shift & 255)));
        return most > 2 ? made : null;
    }

    /// <summary>Turns colours into those of sRGB.</summary>
    public void Change(Span<uint> row)
    {
        int[] red = _light[0], green = _light[1], blue = _light[2], m = _matrix;
        foreach (ref var pixel in row)
        {
            long r = red[pixel & 255], g = green[pixel >> 8 & 255], b = blue[pixel >> 16 & 255];
            pixel = pixel & 0xFF000000 | Back(m[0] * r + m[1] * g + m[2] * b) | Back(m[3] * r + m[4] * g + m[5] * b) << 8 | Back(m[6] * r + m[7] * g + m[8] * b) << 16;
        }

        static uint Back(long light) => Written[(int)Math.Clamp((light + (1 << 27 - Fine)) >> 28 - Fine, 0, (1 << Fine) - 1)];
    }

    private static ReadOnlySpan<byte> Tag(ReadOnlySpan<byte> file, ReadOnlySpan<byte> name)
    {
        var count = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(file[128..]), 100);
        for (var i = 0; i < count && 132 + 12 * i + 12 <= file.Length; i++)
        {
            var entry = file[(132 + 12 * i)..];
            if (!entry.StartsWith(name)) continue;
            uint at = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]), size = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            return at <= file.Length && size <= file.Length - at ? file.Slice((int)at, (int)size) : [];
        }
        return [];
    }

    /// <summary>How much light a value from 0 to 1 is (10.6 and 10.18).</summary>
    private static Func<double, double>? Curve(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 12) return null;
        if (tag.StartsWith("curv"u8))
        {
            var count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if (count == 0) return value => value;
            if (count > Math.Min((tag.Length - 12) / 2, 65536)) return null;
            var points = new double[count];
            for (var i = 0; i < points.Length; i++) points[i] = BinaryPrimitives.ReadUInt16BigEndian(tag[(12 + 2 * i)..]);
            if (count == 1) return value => Math.Pow(value, points[0] / 256);
            return value =>
            {
                var place = value * (points.Length - 1);
                var before = Math.Min((int)place, points.Length - 2);
                return (points[before] + (points[before + 1] - points[before]) * (place - before)) / 65535;
            };
        }
        if (!tag.StartsWith("para"u8)) return null;
        int kind = BinaryPrimitives.ReadUInt16BigEndian(tag[8..]), needed = kind switch { 0 => 1, 1 => 3, 2 => 4, 3 => 5, 4 => 7, _ => 0 };
        if (needed == 0 || tag.Length < 12 + 4 * needed) return null;
        var said = new double[7];
        for (var i = 0; i < needed; i++) said[i] = BinaryPrimitives.ReadInt32BigEndian(tag[(12 + 4 * i)..]) / 65536.0;
        double gamma = said[0], a = kind == 0 ? 1 : said[1], b = said[2], c = said[3], d = said[4], e = said[5], f = said[6];
        return kind switch
        {
            0 => value => Math.Pow(value, gamma),
            1 => value => value >= -b / a ? Math.Pow(a * value + b, gamma) : 0,
            2 => value => value >= -b / a ? Math.Pow(a * value + b, gamma) + c : c,
            3 => value => value >= d ? Math.Pow(a * value + b, gamma) : c * value,
            _ => value => value >= d ? Math.Pow(a * value + b, gamma) + e : c * value + f,
        };
    }

    private static int[] Table(int count, int most, Func<double, double> curve)
    {
        var table = new int[count];
        for (var i = 0; i < count; i++) table[i] = curve(i / (count - 1.0)) is var value && double.IsFinite(value) ? (int)(Math.Clamp(value, 0, 1) * most + 0.5) : 0;
        return table;
    }
}
