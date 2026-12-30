using System.Text;

namespace Druk.Pdf;

/// <summary>
/// The colour profile PDF/A asks for, built here from the numbers in IEC 61966-2-1 and laid out after ICC.1:2010 (version 4), so there is no file with
/// somebody else's licence to carry around.
/// </summary>
internal static class SrgbProfile
{
    private static byte[]? _bytes;

    public static byte[] Bytes => _bytes ??= Build();

    private static byte[] Build()
    {
        // Primaries moved from D65 to the D50 of the profile with the Bradford matrix.
        (string Tag, byte[] Data)[] tags =
        [
            ("desc", Localised("sRGB")),
            ("cprt", Localised("No copyright, use freely")),
            ("wtpt", Xyz(0.9642, 1.0, 0.8249)),
            ("chad", Matrix(1.047886, 0.022919, -0.050216, 0.029582, 0.990484, -0.017079, -0.009252, 0.015073, 0.751678)),
            ("rXYZ", Xyz(0.436066, 0.222488, 0.013916)),
            ("gXYZ", Xyz(0.385147, 0.716873, 0.097076)),
            ("bXYZ", Xyz(0.143066, 0.060608, 0.714096)),
            ("rTRC", Curve()),
        ];
        var directory = new ByteWriter();
        var body = new ByteWriter();
        var start = 128 + 4 + 12 * (tags.Length + 2);
        directory.U32((uint)tags.Length + 2);
        foreach (var (tag, data) in tags)
        {
            var at = (uint)(start + body.Length);
            directory.Text(tag).U32(at).U32((uint)data.Length);
            if (tag == "rTRC") // one curve serves all three colours
                foreach (var other in new[] { "gTRC", "bTRC" }) directory.Text(other).U32(at).U32((uint)data.Length);
            body.Bytes(data);
            while (body.Length % 4 != 0) body.Byte(0);
        }
        var profile = new ByteWriter(1024);
        profile.U32((uint)(start + body.Length)).U32(0).U32(0x04200000).Text("mntrRGB XYZ ");
        profile.U16(2026).U16(1).U16(1).U16(0).U16(0).U16(0);
        profile.Text("acsp").U32(0).U32(0).U32(0).U32(0).U32(0).U32(0).U32(0); // no platform, flags, device or rendering intent
        profile.Bytes(Xyz(0.9642, 1.0, 0.8249).AsSpan(8)).U32(0);
        profile.Take(128 - profile.Length).Clear();
        return profile.Bytes(directory.Written).Bytes(body.Written).ToArray();
    }

    private static uint Fixed(double value) => (uint)(int)Math.Round(value * 65_536);

    private static byte[] Xyz(double x, double y, double z) => new ByteWriter(20).Text("XYZ ").U32(0).U32(Fixed(x)).U32(Fixed(y)).U32(Fixed(z)).ToArray();

    private static byte[] Matrix(params double[] values)
    {
        var data = new ByteWriter(44).Text("sf32").U32(0);
        foreach (var value in values) data.U32(Fixed(value));
        return data.ToArray();
    }

    private static byte[] Curve()
    {
        var data = new ByteWriter(32).Text("para").U32(0).U16(3).U16(0);
        foreach (var value in new[] { 2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045 }) data.U32(Fixed(value));
        return data.ToArray();
    }

    private static byte[] Localised(string text) =>
        new ByteWriter(64).Text("mluc").U32(0).U32(1).U32(12).Text("enUS").U32((uint)text.Length * 2).U32(28).Bytes(Encoding.BigEndianUnicode.GetBytes(text)).ToArray();
}
