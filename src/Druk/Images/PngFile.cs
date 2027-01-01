using System.Buffers.Binary;
using System.IO.Compression;
using Druk.Pdf;

namespace Druk.Images;

/// <summary>
/// Reads PNG files (W3C, third edition). Most go into the document as they are, because PDF packs pictures the same way; those with transparency or interlacing
/// are unpacked and packed again.
/// </summary>
internal static class PngFile
{
    private readonly record struct Header(int Width, int Height, int Depth, int Kind, bool Interlaced)
    {
        public int Channels => Kind switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };

        public int BytesPerPixel => Math.Max(1, Channels * Depth / 8);

        public long RowBytes(int width) => ((long)width * Channels * Depth + 7) / 8;
    }

    private static readonly uint[] Checks = MakeChecks();

    // Where the seven passes of an interlaced picture start and how far apart their pixels lie.
    private static ReadOnlySpan<byte> PassX => [0, 4, 0, 2, 0, 1, 0];
    private static ReadOnlySpan<byte> PassY => [0, 0, 4, 0, 2, 0, 1];
    private static ReadOnlySpan<byte> StepX => [8, 8, 4, 4, 2, 2, 1];
    private static ReadOnlySpan<byte> StepY => [8, 8, 8, 4, 4, 2, 2];

    public static Picture Read(ReadOnlySpan<byte> file)
    {
        Header header = default;
        byte[]? palette = null, transparency = null, profile = null;
        var data = new ByteWriter(file.Length);
        var at = 8;
        var done = false; // with the pixels, which lie in neighbouring chunks
        var profiled = false; // there may be one profile, and opening a thousand of them takes long
        for (var first = true; ; first = false)
        {
            if (at + 12 > file.Length) throw new DamagedPictureException("The PNG file is cut short.");
            var length = BinaryPrimitives.ReadUInt32BigEndian(file[at..]);
            if (length > file.Length - at - 12) throw new DamagedPictureException("The PNG file is cut short.");
            var chunk = file.Slice(at + 4, 4 + (int)length);
            if (Check(chunk) != BinaryPrimitives.ReadUInt32BigEndian(file[(at + 8 + (int)length)..])) throw new DamagedPictureException("The PNG file is damaged.");
            at += 12 + (int)length;
            var kind = chunk[..4];
            var body = chunk[4..];
            if (first)
            {
                if (!kind.SequenceEqual("IHDR"u8) || body.Length != 13) throw new DamagedPictureException("The PNG file is damaged.");
                header = ReadHeader(body);
                continue;
            }
            if (kind.SequenceEqual("IDAT"u8))
            {
                if (done) throw new DamagedPictureException("The PNG file is damaged.");
                data.Bytes(body);
                continue;
            }
            done = data.Length > 0;
            if (kind.SequenceEqual("PLTE"u8))
            {
                if (palette is not null || done || body.Length == 0 || body.Length % 3 != 0 || body.Length > 768) throw new DamagedPictureException("The PNG file is damaged.");
                palette = body.ToArray();
            }
            else if (kind.SequenceEqual("tRNS"u8)) transparency = body.ToArray();
            else if (kind.SequenceEqual("iCCP"u8))
            {
                if (!profiled) profile = ReadProfile(body, header.Kind is 0 or 4 ? 1 : 3);
                profiled = true;
            }
            else if (kind.SequenceEqual("IEND"u8)) break;
            else if ((kind[0] & 0x20) == 0) throw new DamagedPictureException("The PNG file has a part that Druk does not know and that matters for the picture.");
        }
        if (header.Kind == 3 && palette is null) throw new DamagedPictureException("The PNG file has no palette.");
        if (header.Kind != 3) palette = null;
        else Array.Resize(ref palette, 3 << header.Depth); // a colour that the palette leaves out is black
        if (header.Kind is 4 or 6) transparency = null;

        long size = 0;
        for (var pass = 0; pass < (header.Interlaced ? 7 : 1); pass++)
        {
            var (columns, rows) = PassSize(header, pass);
            if (columns > 0) size += rows * (1 + header.RowBytes(columns));
        }
        // Packed data never opens up to more than 1032 times its size, so a file too short for its picture is turned away before memory is taken.
        if (size > Array.MaxLength || size > data.Length * 1032L) throw new DamagedPictureException("The PNG file is cut short.");
        var rowsData = Unpack(data.Written, (int)size, out var exact);

        if (exact && !header.Interlaced && transparency is null && header.Kind is 0 or 2 or 3)
        {
            var row = (int)header.RowBytes(header.Width) + 1;
            for (var y = 0; y < header.Height; y++) if (rowsData[y * row] > 4) throw new DamagedPictureException("The PNG file is damaged.");
            var dictionary = $"/Width {header.Width} /Height {header.Height} /BitsPerComponent {header.Depth} /Filter /FlateDecode /DecodeParms <</Predictor 15" +
                $" /Colors {header.Channels} /BitsPerComponent {header.Depth} /Columns {header.Width}>>";
            return new(header.Width, header.Height, new(dictionary, data.ToArray(), header.Channels, palette, profile, Depth: header.Depth));
        }

        var channels = header.Kind is 2 or 6 ? 3 : 1;
        var colours = new byte[(long)header.Width * header.Height * channels];
        var opacity = new byte[(long)header.Width * header.Height];
        opacity.AsSpan().Fill(255);
        Decode(header, rowsData, transparency, colours, opacity);
        return new(header.Width, header.Height, Pack(header.Width, header.Height, channels, colours, opacity, palette, profile));
    }

    private static Header ReadHeader(ReadOnlySpan<byte> body)
    {
        uint width = BinaryPrimitives.ReadUInt32BigEndian(body), height = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
        var (depth, kind) = (body[8], body[9]);
        var allowed = kind switch { 0 => depth is 1 or 2 or 4 or 8 or 16, 3 => depth is 1 or 2 or 4 or 8, 2 or 4 or 6 => depth is 8 or 16, _ => false };
        if (!allowed || width == 0 || height == 0 || body[10] != 0 || body[11] != 0 || body[12] > 1) throw new DamagedPictureException("The PNG file is damaged.");
        if ((ulong)width * height > (ulong)Picture.MaxPixels) throw new DamagedPictureException($"The picture has over {Picture.MaxPixels} pixels.");
        return new((int)width, (int)height, depth, kind, body[12] == 1);
    }

    private static byte[]? ReadProfile(ReadOnlySpan<byte> body, int channels)
    {
        const int Most = 4 * 1024 * 1024;
        var name = body.IndexOf((byte)0);
        if (name < 0 || name + 2 > body.Length) return null;
        try
        {
            using var packed = new ZLibStream(new MemoryStream(body[(name + 2)..].ToArray()), CompressionMode.Decompress);
            var profile = new ByteWriter(4096);
            var part = new byte[4096];
            for (int read; (read = packed.Read(part)) > 0;)
            {
                profile.Bytes(part.AsSpan(0, read));
                if (profile.Length > Most) return null;
            }
            return IccHeader.Accept(profile.ToArray(), channels);
        }
        catch (Exception problem) when (problem is InvalidDataException or IOException) // the second when the data asks for a dictionary
        {
            return null;
        }
    }

    private static byte[] Unpack(ReadOnlySpan<byte> packed, int size, out bool exact)
    {
        var data = new byte[size];
        try
        {
            using var stream = new ZLibStream(new MemoryStream(packed.ToArray()), CompressionMode.Decompress);
            if (stream.ReadAtLeast(data, size, throwOnEndOfStream: false) < size) throw new DamagedPictureException("The PNG file is cut short.");
            exact = stream.ReadByte() < 0;
            // The packed data may go into the document as it is, so its own check has to be there and be right.
            if (exact && (packed.Length < 6 || BinaryPrimitives.ReadUInt32BigEndian(packed[^4..]) != Deflate.Adler(data))) throw new DamagedPictureException("The PNG file is damaged.");
            return data;
        }
        catch (Exception problem) when (problem is InvalidDataException or IOException) // the second when the data asks for a dictionary
        {
            throw new DamagedPictureException("The PNG file is damaged.");
        }
    }

    private static (int Columns, int Rows) PassSize(Header header, int pass) => !header.Interlaced ? (header.Width, header.Height)
        : ((header.Width - PassX[pass] + StepX[pass] - 1) / StepX[pass], (header.Height - PassY[pass] + StepY[pass] - 1) / StepY[pass]);

    private static void Decode(Header header, byte[] data, byte[]? transparency, byte[] colours, byte[] opacity)
    {
        var at = 0;
        for (var pass = 0; pass < (header.Interlaced ? 7 : 1); pass++)
        {
            var (columns, rows) = PassSize(header, pass);
            if (columns == 0) continue;
            var (x, y, stepX, stepY) = header.Interlaced ? (PassX[pass], PassY[pass], StepX[pass], StepY[pass]) : ((byte)0, (byte)0, (byte)1, (byte)1);
            var size = (int)header.RowBytes(columns);
            ReadOnlySpan<byte> above = new byte[size];
            for (var row = 0; row < rows; row++)
            {
                var line = data.AsSpan(at + 1, size);
                Unfilter(data[at], line, above, header.BytesPerPixel);
                Spread(header, line, columns, transparency, colours, opacity, (y + row * stepY) * header.Width + x, stepX);
                above = line;
                at += size + 1;
            }
        }
    }

    public static void Unfilter(byte filter, Span<byte> line, ReadOnlySpan<byte> above, int step)
    {
        switch (filter)
        {
            case 0:
                return;
            case 1:
                for (var i = step; i < line.Length; i++) line[i] += line[i - step];
                return;
            case 2:
                for (var i = 0; i < line.Length; i++) line[i] += above[i];
                return;
            case 3:
                for (var i = 0; i < line.Length; i++) line[i] += (byte)(((i >= step ? line[i - step] : 0) + above[i]) / 2);
                return;
            case 4:
                for (var i = 0; i < line.Length; i++) line[i] += i >= step ? Paeth(line[i - step], above[i], above[i - step]) : above[i];
                return;
            default:
                throw new DamagedPictureException("The PNG file is damaged.");
        }
    }

    private static byte Paeth(byte left, byte above, byte corner)
    {
        int toLeft = Math.Abs(above - corner), toAbove = Math.Abs(left - corner), toCorner = Math.Abs(left + above - 2 * corner);
        return toLeft <= toAbove && toLeft <= toCorner ? left : toAbove <= toCorner ? above : corner;
    }

    /// <summary>Puts one row of samples where it belongs, eight bits each; deeper samples lose their lower half.</summary>
    private static void Spread(Header header, ReadOnlySpan<byte> line, int columns, byte[]? transparency, byte[] colours, byte[] opacity, int to, int step)
    {
        var wide = header.Depth == 16 ? 2 : 1;
        switch (header.Kind)
        {
            case 0 or 3:
                var most = (1 << header.Depth) - 1;
                var scale = header.Kind == 0 && header.Depth < 8 ? 255 / most : 1;
                var clear = header.Kind == 0 && transparency is { Length: >= 2 } ? BinaryPrimitives.ReadUInt16BigEndian(transparency) : -1;
                for (var i = 0; i < columns; i++, to += step)
                {
                    var value = header.Depth switch
                    {
                        16 => BinaryPrimitives.ReadUInt16BigEndian(line[(2 * i)..]),
                        8 => line[i],
                        var depth => line[i * depth / 8] >> (8 - depth - i * depth % 8) & most,
                    };
                    colours[to] = (byte)(header.Depth == 16 ? value >> 8 : value * scale);
                    if (value == clear) opacity[to] = 0;
                    if (header.Kind == 3 && transparency is not null && value < transparency.Length) opacity[to] = transparency[value];
                }
                break;
            case 2:
                for (var i = 0; i < columns; i++, to += step)
                {
                    var pixel = line.Slice(i * 3 * wide, 3 * wide);
                    for (var c = 0; c < 3; c++) colours[to * 3 + c] = pixel[c * wide];
                    if (transparency is not { Length: >= 6 }) continue;
                    var same = true;
                    for (var c = 0; c < 3; c++) same &= (wide == 2 ? BinaryPrimitives.ReadUInt16BigEndian(pixel[(2 * c)..]) : pixel[c]) == BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2 * c));
                    if (same) opacity[to] = 0;
                }
                break;
            default:
                var channels = header.Kind == 4 ? 1 : 3;
                for (var i = 0; i < columns; i++, to += step)
                {
                    var pixel = line.Slice(i * (channels + 1) * wide, (channels + 1) * wide);
                    for (var c = 0; c < channels; c++) colours[to * channels + c] = pixel[c * wide];
                    opacity[to] = pixel[channels * wide];
                }
                break;
        }
    }

    /// <summary>Packs samples of eight bits, with a mask only when something can be seen through.</summary>
    public static PictureData Pack(int width, int height, int channels, byte[] colours, byte[] opacity, byte[]? palette, byte[]? profile)
    {
        var (dictionary, bytes) = PackPlane(width, height, channels, colours, plain: palette is not null);
        if (opacity.AsSpan().IndexOfAnyExcept((byte)255) < 0) return new(dictionary, bytes, channels, palette, profile);
        var (maskDictionary, mask) = PackPlane(width, height, 1, opacity, plain: false);
        return new(dictionary, bytes, channels, palette, profile, maskDictionary, mask);
    }

    public static (string Dictionary, byte[] Bytes) PackPlane(int width, int height, int channels, byte[] samples, bool plain)
    {
        var size = width * channels;
        var filtered = new ByteWriter((int)Math.Min(Array.MaxLength, (size + 1L) * height));
        ReadOnlySpan<byte> above = new byte[size];
        byte[] chosen = new byte[size], tried = new byte[size];
        for (var y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> line = samples.AsSpan(y * size, size);
            var best = 0;
            if (!plain)
            {
                var least = long.MaxValue;
                for (var filter = 0; filter < 5; filter++)
                {
                    var sum = Filter(filter, line, above, channels, tried);
                    if (sum >= least) continue;
                    (least, best) = (sum, filter);
                    (chosen, tried) = (tried, chosen);
                }
            }
            filtered.Byte((byte)best).Bytes(plain ? line : chosen);
            above = line;
        }
        return ($"/Width {width} /Height {height} /BitsPerComponent 8 /Filter /FlateDecode /DecodeParms <</Predictor 15 /Colors {channels} /Columns {width}>>", Deflate.Zlib(filtered.Written));
    }

    public static long Filter(int filter, ReadOnlySpan<byte> line, ReadOnlySpan<byte> above, int step, byte[] to)
    {
        long sum = 0;
        for (var i = 0; i < line.Length; i++)
        {
            byte left = i >= step ? line[i - step] : (byte)0, corner = i >= step ? above[i - step] : (byte)0;
            var value = (byte)(line[i] - filter switch { 0 => 0, 1 => left, 2 => above[i], 3 => (left + above[i]) / 2, _ => Paeth(left, above[i], corner) });
            to[i] = value;
            sum += value < 128 ? value : 256 - value;
        }
        return sum;
    }

    public static uint Check(ReadOnlySpan<byte> data)
    {
        var check = uint.MaxValue;
        foreach (var value in data) check = Checks[(byte)(check ^ value)] ^ check >> 8;
        return ~check;
    }

    private static uint[] MakeChecks()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? 0xEDB88320 ^ value >> 1 : value >> 1;
            table[i] = value;
        }
        return table;
    }
}
