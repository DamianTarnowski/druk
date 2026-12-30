using System.Buffers.Binary;
using Druk.Pdf;

namespace Druk.Images;

/// <summary>
/// Reads just enough of a JPEG (ITU-T T.81) to place it: size, colours, orientation and profile. The pixels are copied, not decoded, so damage inside them is
/// not noticed here.
/// </summary>
internal static class JpegFile
{
    public static Picture Read(ReadOnlySpan<byte> file)
    {
        var kept = new ByteWriter(file.Length).Byte(0xFF).Byte(0xD8);
        int width = 0, height = 0, channels = 0;
        byte turn = 1;
        bool adobe = false, jfif = false, letters = false, scanned = false;
        var profile = new SortedDictionary<int, byte[]>();
        var at = 2;
        while (true)
        {
            if (at + 1 >= file.Length) throw Cut();
            if (file[at] != 0xFF) throw new DamagedPictureException("The JPEG file is damaged.");
            var marker = file[at + 1];
            if (marker == 0xFF) // padding
            {
                at++;
                continue;
            }
            if (marker == 0xD9) break;
            if (marker is < 0xC0 or 0xD8 or (>= 0xD0 and <= 0xD7)) throw new DamagedPictureException("The JPEG file is damaged.");
            if (at + 4 > file.Length) throw Cut();
            var length = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);
            if (length < 2) throw new DamagedPictureException("The JPEG file is damaged.");
            if (at + 2 + length > file.Length) throw Cut();
            var segment = file.Slice(at, 2 + length);
            var body = segment[4..];
            at += segment.Length;
            var keep = true;
            switch (marker)
            {
                case 0xC0 or 0xC1 or 0xC2:
                    if (channels != 0 || body.Length < 6) throw new DamagedPictureException("The JPEG file is damaged.");
                    (height, width, channels) = (BinaryPrimitives.ReadUInt16BigEndian(body[1..]), BinaryPrimitives.ReadUInt16BigEndian(body[3..]), body[5]);
                    if (body[0] != 8) throw new DamagedPictureException("JPEG files with 12 bits a sample are not supported.");
                    if (channels == 4) throw new DamagedPictureException("The JPEG file has CMYK colours. Convert it to RGB first.");
                    if (channels is not (1 or 3) || width == 0 || height == 0 || body.Length != 6 + 3 * channels) throw new DamagedPictureException("The JPEG file is damaged.");
                    if ((long)width * height > Picture.MaxPixels) throw new DamagedPictureException($"The picture has over {Picture.MaxPixels} pixels.");
                    letters = channels == 3 && body[6] == 'R' && body[9] == 'G' && body[12] == 'B';
                    break;
                case 0xC4 or 0xDB or 0xDD: // tables and the restart interval
                    break;
                case 0xDA:
                    if (channels == 0) throw new DamagedPictureException("The JPEG file is damaged.");
                    scanned = true;
                    kept.Bytes(segment);
                    var end = EndOfScan(file, at);
                    kept.Bytes(file[at..end]);
                    at = end;
                    continue;
                case >= 0xC3 and <= 0xCF:
                    throw new DamagedPictureException("The JPEG file is lossless, hierarchical or arithmetic coded, which PDF readers cannot show.");
                case 0xE0 when !jfif && body.Length == 14 && body.StartsWith("JFIF\0"u8):
                    jfif = true;
                    break;
                case 0xEE when !adobe && body.Length >= 12 && body.StartsWith("Adobe"u8): // says how the colours are stored
                    adobe = true;
                    break;
                case 0xE1 when body.StartsWith("Exif\0\0"u8):
                    if (Orientation(body[6..]) is var found and not 0) turn = found;
                    keep = false;
                    break;
                case 0xE2 when body.Length > 14 && body.StartsWith("ICC_PROFILE\0"u8):
                    profile.TryAdd(body[12], body[14..].ToArray());
                    keep = false;
                    break;
                default: // comments, thumbnails, places, camera notes
                    keep = false;
                    break;
            }
            if (keep) kept.Bytes(segment);
        }
        if (!scanned) throw new DamagedPictureException("The JPEG file has no picture in it.");
        kept.Byte(0xFF).Byte(0xD9);
        var icc = profile.Count == 0 ? null : IccHeader.Accept([.. profile.Values.SelectMany(part => part)], channels);
        var dictionary = $"/Width {width} /Height {height} /BitsPerComponent 8 /Filter /DCTDecode" +
            (letters && !adobe && !jfif ? " /DecodeParms <</ColorTransform 0>>" : "");
        return new(width, height, new(dictionary, kept.ToArray(), channels, Profile: icc), turn);
    }

    private static DamagedPictureException Cut() => new("The JPEG file is cut short.");

    private static int EndOfScan(ReadOnlySpan<byte> file, int at)
    {
        while (true)
        {
            var next = file[at..].IndexOf((byte)0xFF);
            if (next < 0 || at + next + 1 >= file.Length) throw Cut();
            at += next;
            if (file[at + 1] is not (0 or 0xFF or (>= 0xD0 and <= 0xD7))) return at;
            at += file[at + 1] == 0xFF ? 1 : 2;
        }
    }

    /// <summary>The orientation from the first directory of an EXIF block, or 0.</summary>
    private static byte Orientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8) return 0;
        var little = tiff[0] == 'I';
        var start = little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (start > (uint)tiff.Length - 2) return 0;
        var directory = tiff[(int)start..];
        var count = Short(directory, little);
        for (var i = 0; i < count && 2 + 12 * i + 12 <= directory.Length; i++)
        {
            var entry = directory.Slice(2 + 12 * i, 12);
            if (Short(entry, little) == 0x0112) return Short(entry[8..], little) is var value and >= 1 and <= 8 ? (byte)value : (byte)0;
        }
        return 0;

        static ushort Short(ReadOnlySpan<byte> data, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(data) : BinaryPrimitives.ReadUInt16BigEndian(data);
    }
}
