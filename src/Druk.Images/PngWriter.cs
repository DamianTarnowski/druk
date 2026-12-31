using System.Buffers;
using Druk.Images;
using Druk.Pdf;

namespace Druk.Pixels;

/// <summary>Writes PNG files (W3C, third edition) as small as pages allow: most have a few colours, and then a pixel takes a byte or less.</summary>
internal static class PngWriter
{
    private const int MostColours = 256;

    public static byte[] Write(int width, int height, byte[] pixels) => Write(width, height, Ink.Pixels(pixels));

    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="pixels">Colours as bright as they are, whatever their opacity.</param>
    public static byte[] Write(int width, int height, ReadOnlySpan<uint> pixels)
    {
        var numbers = ArrayPool<byte>.Shared.Rent(width * height);
        try
        {
            Span<uint> colours = stackalloc uint[MostColours];
            return Number(pixels, numbers, colours) is >= 0 and var count ? OfFew(width, height, numbers, colours[..count]) : OfMany(width, height, pixels);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(numbers);
        }
    }

    /// <summary>Gives every colour a number in the order in which they come. Says how many there are, or less than zero when there are too many.</summary>
    private static int Number(ReadOnlySpan<uint> pixels, Span<byte> numbers, Span<uint> colours)
    {
        const int Size = 1024;
        Span<short> places = stackalloc short[Size]; // the number of a colour and one, by a sum of its bits
        places.Clear();
        var count = 0;
        var last = ~pixels[0];
        byte number = 0;
        for (var at = 0; at < pixels.Length; at++)
        {
            var pixel = pixels[at];
            if (pixel != last)
            {
                last = pixel;
                var place = (int)(pixel * 0x9E3779B1u >> 22);
                while (places[place] is not 0 and var known && colours[known - 1] != pixel) place = place + 1 & Size - 1;
                if (places[place] == 0)
                {
                    if (count == MostColours) return -1;
                    colours[count++] = pixel;
                    places[place] = (short)count;
                }
                number = (byte)(places[place] - 1);
            }
            numbers[at] = number;
        }
        return count;
    }

    private static byte[] OfFew(int width, int height, byte[] numbers, ReadOnlySpan<uint> colours)
    {
        bool isGrey = true, isOpaque = true, inSixteen = true, inFour = true, inTwo = true; // greys that a few bits can say
        foreach (var colour in colours)
        {
            var value = colour & 255;
            isOpaque &= colour >> 24 == 255;
            isGrey &= (colour >> 8 & 255) == value && (colour >> 16 & 255) == value;
            (inSixteen, inFour, inTwo) = (inSixteen & value % 17 == 0, inFour & value % 85 == 0, inTwo & value % 255 == 0);
        }
        var fits = colours.Length switch { <= 2 => 1, <= 4 => 2, <= 16 => 4, _ => 8 };
        var needs = inTwo ? 1 : inFour ? 2 : inSixteen ? 4 : 8;
        isGrey &= isOpaque && needs <= fits;
        var depth = isGrey ? needs : fits;
        Span<byte> samples = stackalloc byte[MostColours];
        for (var i = 0; i < colours.Length; i++) samples[i] = isGrey ? (byte)((colours[i] & 255) / (255 / ((1 << depth) - 1))) : (byte)i;

        var size = (width * depth + 7) / 8;
        var rows = new byte[(size + 1) * height]; // each starts with the number of its filter, which is none: with so few colours nothing would be gained by one
        for (int y = 0, from = 0; y < height; y++)
        {
            var row = rows.AsSpan(y * (size + 1) + 1, size);
            if (depth == 8) for (var x = 0; x < width; x++) row[x] = samples[numbers[from++]];
            else if (depth == 4)
            {
                for (var x = 0; x < width - 1; x += 2, from += 2) row[x >> 1] = (byte)(samples[numbers[from]] << 4 | samples[numbers[from + 1]]);
                if (width % 2 != 0) row[^1] = (byte)(samples[numbers[from++]] << 4);
            }
            else for (var x = 0; x < width; x++) row[x * depth >> 3] |= (byte)(samples[numbers[from++]] << 8 - depth - (x * depth & 7));
        }
        if (isGrey) return File(width, height, depth, 0, rows, [], []);
        var (palette, opacities) = (new byte[3 * colours.Length], new byte[colours.Length]);
        for (var i = 0; i < colours.Length; i++) (palette[3 * i], palette[3 * i + 1], palette[3 * i + 2], opacities[i]) = ((byte)colours[i], (byte)(colours[i] >> 8), (byte)(colours[i] >> 16), (byte)(colours[i] >> 24));
        return File(width, height, depth, 3, rows, palette, opacities.AsSpan(0, opacities.AsSpan().LastIndexOfAnyExcept((byte)255) + 1));
    }

    private static byte[] OfMany(int width, int height, ReadOnlySpan<uint> pixels)
    {
        var isOpaque = true;
        foreach (var pixel in pixels) isOpaque &= pixel >> 24 == 255;
        int step = isOpaque ? 3 : 4, size = width * step;
        if ((size + 1L) * height > Array.MaxLength) throw new InvalidOperationException("The picture is too large for a PNG file.");
        var rows = new byte[(size + 1) * height];
        byte[] line = new byte[size], above = new byte[size], tried = new byte[size];
        for (var y = 0; y < height; y++)
        {
            var from = pixels.Slice(y * width, width);
            var changes = 0;
            var last = from[0];
            for (int x = 0, to = 0; x < from.Length; x++, to += step)
            {
                var pixel = from[x];
                if (pixel != last) changes++;
                last = pixel;
                (line[to], line[to + 1], line[to + 2]) = ((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
                if (!isOpaque) line[to + 3] = (byte)(pixel >> 24);
            }
            var row = rows.AsSpan(y * (size + 1), size + 1);
            // Where many pixels are like the one before, the packing does best with the colours themselves. Filters are for photos.
            if (y > 0 && line.AsSpan().SequenceEqual(above)) row[0] = 2;
            else if (changes < width / 4) line.CopyTo(row[1..]);
            else
            {
                var least = long.MaxValue;
                foreach (var filter in (ReadOnlySpan<byte>)[1, 2, 4])
                {
                    var sum = PngFile.Filter(filter, line, above, step, tried);
                    if (sum >= least) continue;
                    least = sum;
                    row[0] = filter;
                    tried.CopyTo(row[1..]);
                }
            }
            (line, above) = (above, line);
        }
        return File(width, height, 8, isOpaque ? 2 : 6, rows, [], []);
    }

    private static byte[] File(int width, int height, int depth, int kind, byte[] rows, ReadOnlySpan<byte> palette, ReadOnlySpan<byte> opacities)
    {
        var packed = Deflate.Zlib(rows, 16); // twice as quick as with all the care a PDF gets, and hardly larger
        var file = new ByteWriter(packed.Length + 1024).Bytes([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk("IHDR", new ByteWriter().U32((uint)width).U32((uint)height).Byte((byte)depth).Byte((byte)kind).Byte(0).Byte(0).Byte(0).Written);
        if (palette.Length > 0) Chunk("PLTE", palette);
        if (opacities.Length > 0) Chunk("tRNS", opacities);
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
}
