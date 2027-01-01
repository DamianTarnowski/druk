using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;

namespace Druk.Tests;

/// <summary>Writes PNG files of every kind with random contents and knows what they show.</summary>
internal static class PngMaker
{
    public static IEnumerable<(int Kind, int Depth, bool Interlaced)> Kinds() =>
        from pair in new (int Kind, int[] Depths)[] { (0, [1, 2, 4, 8, 16]), (2, [8, 16]), (3, [1, 2, 4, 8]), (4, [8, 16]), (6, [8, 16]) }
        from depth in pair.Depths
        from interlaced in new[] { false, true }
        select (pair.Kind, depth, interlaced);

    public static (byte[] File, byte[] Rgba) Make(int kind, int depth, bool interlaced, int width, int height, bool clear, Random random)
    {
        var channels = kind switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
        var most = (1 << depth) - 1;
        var palette = new byte[3 * Math.Min(256, 1 << depth)];
        random.NextBytes(palette);
        var paletteOpacity = new byte[palette.Length / 3 / 2 + 1];
        random.NextBytes(paletteOpacity);
        var samples = new int[width * height * channels];
        for (var i = 0; i < samples.Length; i++) samples[i] = random.Next(4) == 0 && i > 0 ? samples[i - 1] : random.Next(most + 1);
        var key = samples.AsSpan(0, channels).ToArray(); // the colour of the first pixel is the one to be clear

        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var pixel = samples.AsSpan(i * channels, channels);
            byte Eight(int value) => (byte)(depth == 16 ? value >> 8 : value * 255 / most);
            var isKey = clear && pixel.SequenceEqual(key);
            var (red, green, blue, opacity) = kind switch
            {
                0 => (Eight(pixel[0]), Eight(pixel[0]), Eight(pixel[0]), isKey ? (byte)0 : (byte)255),
                2 => (Eight(pixel[0]), Eight(pixel[1]), Eight(pixel[2]), isKey ? (byte)0 : (byte)255),
                3 => (palette[3 * pixel[0]], palette[3 * pixel[0] + 1], palette[3 * pixel[0] + 2], clear && pixel[0] < paletteOpacity.Length ? paletteOpacity[pixel[0]] : (byte)255),
                4 => (Eight(pixel[0]), Eight(pixel[0]), Eight(pixel[0]), Eight(pixel[1])),
                _ => (Eight(pixel[0]), Eight(pixel[1]), Eight(pixel[2]), Eight(pixel[3])),
            };
            (rgba[4 * i], rgba[4 * i + 1], rgba[4 * i + 2], rgba[4 * i + 3]) = (red, green, blue, opacity);
        }

        using var rows = new MemoryStream();
        (int X, int Y, int StepX, int StepY)[] passes = interlaced ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)] : [(0, 0, 1, 1)];
        foreach (var (x0, y0, stepX, stepY) in passes)
        {
            var columns = (width - x0 + stepX - 1) / stepX;
            if (columns <= 0) continue;
            var size = (columns * channels * depth + 7) / 8;
            var step = Math.Max(1, channels * depth / 8);
            var above = new byte[size];
            for (var y = y0; y < height; y += stepY)
            {
                var line = new byte[size];
                for (var column = 0; column < columns; column++)
                    for (var channel = 0; channel < channels; channel++)
                    {
                        var value = samples[(y * width + x0 + column * stepX) * channels + channel];
                        var at = column * channels + channel;
                        if (depth == 16) BinaryPrimitives.WriteUInt16BigEndian(line.AsSpan(2 * at), (ushort)value);
                        else line[at * depth / 8] |= (byte)(value << (8 - depth - at * depth % 8));
                    }
                var filter = random.Next(5);
                rows.WriteByte((byte)filter);
                for (var i = 0; i < size; i++)
                {
                    int left = i >= step ? line[i - step] : 0, up = above[i], corner = i >= step ? above[i - step] : 0;
                    int guess = left + up - corner, a = Math.Abs(guess - left), b = Math.Abs(guess - up), c = Math.Abs(guess - corner);
                    rows.WriteByte((byte)(line[i] - filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, _ => a <= b && a <= c ? left : b <= c ? up : corner }));
                }
                above = line;
            }
        }
        using var packed = new MemoryStream();
        using (var stream = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) stream.Write(rows.ToArray());

        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9], header[12]) = ((byte)depth, (byte)kind, interlaced ? (byte)1 : (byte)0);
        Chunk(file, "IHDR", header);
        if (kind == 3) Chunk(file, "PLTE", palette);
        if (clear && kind == 3) Chunk(file, "tRNS", paletteOpacity);
        if (clear && kind is 0 or 2 && clear) Chunk(file, "tRNS", [.. key.SelectMany(value => new[] { (byte)(value >> 8), (byte)value })]);
        var data = packed.ToArray();
        var cut = random.Next(data.Length);
        Chunk(file, "IDAT", data[..cut]);
        Chunk(file, "IDAT", data[cut..]);
        Chunk(file, "IEND", []);
        return (file.ToArray(), rgba);
    }

    /// <summary>Colours that go softly into one another and into nothing. However a program makes it larger, it looks nearly the same.</summary>
    public static byte[] Soft(int size)
    {
        using var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk(file, "IHDR", [0, 0, 0, (byte)size, 0, 0, 0, (byte)size, 8, 6, 0, 0, 0]);
        using var packed = new MemoryStream();
        using (var pack = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            for (var y = 0; y < size; y++)
            {
                pack.WriteByte(0);
                for (var x = 0; x < size; x++) pack.Write([(byte)(255 * x / size), (byte)(255 * y / size), 90, (byte)(255 - 127 * (x + y) / size)]);
            }
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", []);
        return file.ToArray();
    }

    internal static void Chunk(Stream file, string kind, byte[] body)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, body.Length);
        file.Write(number);
        byte[] whole = [.. System.Text.Encoding.ASCII.GetBytes(kind), .. body];
        file.Write(whole);
        BinaryPrimitives.WriteUInt32BigEndian(number, Checksum(whole));
        file.Write(number);
    }

    /// <summary>Damages a file but puts the checksums right again, so that the damage gets past the first gate.</summary>
    public static byte[] Damage(byte[] file, Random random)
    {
        var damaged = file.ToArray();
        for (var i = random.Next(1, 6); i > 0; i--) damaged[random.Next(8, damaged.Length)] = (byte)random.Next(256);
        Repair(damaged);
        return random.Next(5) == 0 ? damaged[..random.Next(damaged.Length)] : damaged;
    }

    /// <summary>Puts right the checksums of all chunks.</summary>
    public static byte[] Repair(byte[] file)
    {
        for (var at = 8; at + 12 <= file.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            if (length < 0 || length > file.Length - at - 12) break;
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at + 8 + length), Checksum(file.AsSpan(at + 4, 4 + length)));
            at += 12 + length;
        }
        return file;
    }

    private static uint Checksum(ReadOnlySpan<byte> data) => Crc32.HashToUInt32(data);
}
