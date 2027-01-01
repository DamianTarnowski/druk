using System.Buffers.Binary;
using System.IO.Compression;
using Druk.Codes;
using Druk.Images;
using Druk.Layout;
using Druk.Pdf;

namespace Druk.Docx;

/// <summary>
/// Pictures as files again. A JPEG and most PNGs keep the bytes they came with; only what PDF wants in two pieces, colours and opacity, is put together anew.
/// </summary>
internal static class PictureFile
{
    /// <summary>The picture as a file, and what its name ends with.</summary>
    public static (byte[] Bytes, string Kind) Of(Picture picture)
    {
        var data = picture.Data;
        var (width, height) = picture.Turn >= 5 ? (picture.Height, picture.Width) : (picture.Width, picture.Height);
        if (data.Dictionary.Contains("/DCTDecode")) return (Jpeg(data), "jpeg");
        if (data.Mask is null) return (Png(width, height, data.Depth, data.Palette is not null ? 3 : data.Channels == 3 ? 2 : 0, data.Bytes, data.Palette, null, data.Profile), "png");
        var channels = data.Palette is not null ? 3 : data.Channels;
        if (((long)width * (channels + 1) + 1) * height > Array.MaxLength) throw new RefusedException(DocumentRejection.TooLarge, "A picture with opacity is over 2 GB.");
        var colours = Samples(data.Bytes, width, height, data.Channels);
        var opacity = Samples(data.Mask, width, height, 1);
        var pixels = new byte[width * height * (channels + 1)];
        for (int i = 0, to = 0; i < opacity.Length; i++)
        {
            if (data.Palette is { } palette) palette.AsSpan(3 * colours[i], 3).CopyTo(pixels.AsSpan(to));
            else colours.AsSpan(i * channels, channels).CopyTo(pixels.AsSpan(to));
            to += channels;
            pixels[to++] = opacity[i];
        }
        return (Png(width, height, 8, channels == 3 ? 6 : 4, PngFile.PackPlane(width, height, channels + 1, pixels, plain: false).Bytes, null, null, data.Profile), "png");
    }

    /// <summary>A QR code with its quiet zone, a few pixels to a module so that programs which smooth pictures leave the edges sharp.</summary>
    public static byte[] Of(QrMatrix code, int quiet, Colour dark, Colour? light)
    {
        const int Pixels = 8;
        var side = (code.Size + 2 * quiet) * Pixels;
        var row = side / 8 + 1; // one bit for a pixel, and every row starts with the number of its filter
        var rows = new byte[row * side];
        for (var y = 0; y < side; y++)
            for (var x = 0; x < code.Size + 2 * quiet; x++)
                if (code[x - quiet, y / Pixels - quiet]) rows[y * row + 1 + x] = 0xFF; // eight pixels are just one byte
        var behind = light ?? new(255, 255, 255, 0);
        byte[] opacity = [Eight(behind.Opacity), Eight(dark.Opacity)];
        return Png(side, side, 1, 3, Deflate.Zlib(rows), [behind.Red, behind.Green, behind.Blue, dark.Red, dark.Green, dark.Blue], opacity is [255, 255] ? null : opacity, null);

        static byte Eight(double opacity) => (byte)Math.Round(opacity * 255);
    }

    /// <summary>Pixels of four bytes each, written with as few of the four as they need.</summary>
    public static byte[] Of(int width, int height, byte[] pixels)
    {
        bool isOpaque = true, isGrey = true;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            isOpaque &= pixels[i + 3] == 255;
            isGrey &= pixels[i] == pixels[i + 1] && pixels[i] == pixels[i + 2];
        }
        var channels = (isGrey ? 1 : 3) + (isOpaque ? 0 : 1);
        var samples = channels == 4 ? pixels : new byte[pixels.Length / 4 * channels];
        if (channels < 4)
            for (int i = 0, to = 0; i < pixels.Length; i += 4)
            {
                samples[to++] = pixels[i];
                if (!isGrey) (samples[to++], samples[to++]) = (pixels[i + 1], pixels[i + 2]);
                if (!isOpaque) samples[to++] = pixels[i + 3];
            }
        return Png(width, height, 8, (isGrey ? 0 : 2) + (isOpaque ? 0 : 4), PngFile.PackPlane(width, height, channels, samples, plain: false).Bytes, null, null, null);
    }

    private static byte[] Png(int width, int height, int depth, int kind, byte[] packed, byte[]? palette, byte[]? opacity, byte[]? profile)
    {
        var file = new ByteWriter(packed.Length + 1024).Bytes([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk("IHDR", new ByteWriter().U32((uint)width).U32((uint)height).Byte((byte)depth).Byte((byte)kind).Byte(0).Byte(0).Byte(0).Written);
        if (profile is not null) Chunk("iCCP", new ByteWriter().Text("ICC").U16(0).Bytes(Deflate.Zlib(profile)).Written);
        if (palette is not null) Chunk("PLTE", palette);
        if (opacity is not null) Chunk("tRNS", opacity);
        Chunk("IDAT", packed);
        Chunk("IEND", []);
        return file.ToArray();

        void Chunk(string name, ReadOnlySpan<byte> body)
        {
            file.U32((uint)body.Length);
            var start = file.Length;
            file.Text(name).Bytes(body);
            file.U32(PngFile.Check(file.Written[start..]));
        }
    }

    /// <summary>Druk takes the colour profile out of a JPEG, because in a PDF it has a place of its own. Here it goes back in (ICC.1, annex B.4).</summary>
    private static byte[] Jpeg(PictureData data)
    {
        const int Most = 65_519;
        if (data.Profile is not { } profile || profile.Length > 255 * Most) return data.Bytes;
        ReadOnlySpan<byte> bytes = data.Bytes;
        var at = bytes[2] == 0xFF && bytes[3] == 0xE0 ? 4 + BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]) : 2; // after the header, which has to stay first
        var file = new ByteWriter(bytes.Length + profile.Length + 256).Bytes(bytes[..at]);
        var count = (profile.Length + Most - 1) / Most;
        for (var i = 0; i < count; i++)
        {
            var piece = profile.AsSpan(i * Most, Math.Min(Most, profile.Length - i * Most));
            file.Byte(0xFF).Byte(0xE2).U16(piece.Length + 16).Text("ICC_PROFILE\0").Byte((byte)(i + 1)).Byte((byte)count).Bytes(piece);
        }
        return file.Bytes(bytes[at..]).ToArray();
    }

    /// <summary>Opens what <see cref="PngFile.PackPlane"/> packed. Druk made it itself, so it is known to be whole.</summary>
    private static byte[] Samples(byte[] packed, int width, int height, int channels)
    {
        var size = width * channels;
        using var stream = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress);
        var samples = new byte[size * height];
        ReadOnlySpan<byte> above = new byte[size];
        for (var y = 0; y < height; y++)
        {
            var filter = stream.ReadByte();
            var line = samples.AsSpan(y * size, size);
            stream.ReadExactly(line);
            PngFile.Unfilter((byte)filter, line, above, channels);
            above = line;
        }
        return samples;
    }
}
