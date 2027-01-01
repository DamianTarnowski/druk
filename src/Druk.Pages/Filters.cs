namespace Druk.Pages;

/// <summary>Opens packed streams (ISO 32000-1, 7.4), as far as they hold objects or drawing. Pictures stay as they are.</summary>
internal static class Filters
{
    /// <summary>The data after one filter, or null when the filter is for pictures or is not known.</summary>
    public static byte[]? Open(string filter, byte[] data, Entries? parameters, Work work)
    {
        work.Add(data.Length / 4 + 100);
        switch (filter)
        {
            case "FlateDecode" or "Fl":
                return Predict(Inflate.Zlib(data, work), parameters, work);
            case "LZWDecode" or "LZW":
                return Predict(Lzw(data, parameters?["EarlyChange"].AsInteger != 0, work), parameters, work);
            case "ASCIIHexDecode" or "AHx":
                return Hex(data);
            case "ASCII85Decode" or "A85":
                return Ascii85(data, work);
            case "RunLengthDecode" or "RL":
                return RunLength(data, work);
            default:
                return null;
        }
    }

    private static byte[] Hex(byte[] data)
    {
        var bytes = new byte[data.Length / 2 + 1];
        var count = 0;
        foreach (var value in data)
        {
            if (value == '>') break;
            if (Reader.Digit(value) is not (>= 0 and var digit)) continue;
            bytes[count / 2] |= (byte)(count % 2 == 0 ? digit << 4 : digit);
            count++;
        }
        return bytes[..((count + 1) / 2)];
    }

    private static byte[] Ascii85(byte[] data, Work work)
    {
        work.Add(4L * data.AsSpan().Count((byte)'z')); // four bytes each
        var output = new Pdf.ByteWriter(data.Length);
        ulong group = 0;
        var count = 0;
        foreach (var value in data)
        {
            if (value == 'z' && count == 0) output.U32(0);
            else if (value is >= (byte)'!' and <= (byte)'u')
            {
                group = group * 85 + value - '!';
                if (++count < 5) continue;
                output.U32((uint)group);
                (group, count) = (0, 0);
            }
            else if (value == '~') break;
        }
        if (count < 2) return output.ToArray();
        for (var i = count; i < 5; i++) group = group * 85 + 84;
        for (var i = 0; i < count - 1; i++) output.Byte((byte)(group >> 24 - 8 * i));
        return output.ToArray();
    }

    private static byte[] RunLength(byte[] data, Work work)
    {
        var output = new Pdf.ByteWriter(data.Length);
        for (var at = 0; at < data.Length;)
        {
            int length = data[at++];
            if (length == 128) break;
            if (length < 128)
            {
                var part = data.AsSpan(at, Math.Min(length + 1, data.Length - at));
                output.Bytes(part);
                at += part.Length;
            }
            else if (at < data.Length)
            {
                work.Add(257 - length);
                output.Take(257 - length).Fill(data[at++]);
            }
        }
        return output.ToArray();
    }

    private static byte[] Lzw(byte[] data, bool early, Work work)
    {
        const int Clear = 256, End = 257;
        // Each entry is where its bytes were last written and how many they are, so none is kept apart.
        var (places, lengths) = (new int[4096], new int[4096]);
        var output = new Pdf.ByteWriter(data.Length * 2);
        int bits = 0, count = 0, width = 9, next = 258, before = -1, beforeAt = 0, beforeLength = 0;
        foreach (var value in data)
        {
            bits = bits << 8 | value;
            count += 8;
            if (count < width) continue;
            count -= width;
            var code = bits >> count & (1 << width) - 1;
            bits &= (1 << count) - 1;
            if (code == End) break;
            if (code == Clear)
            {
                (width, next, before) = (9, 258, -1);
                continue;
            }
            var at = output.Length;
            var length = code < 256 ? 1 : code < next ? lengths[code] : code == next && before >= 0 ? beforeLength + 1 : 0;
            if (length == 0 || code == next && next > 4095) break;
            work.Add(length);
            var from = code < 256 ? 0 : code < next ? places[code] : beforeAt;
            var to = output.Take(length);
            if (code < 256) to[0] = (byte)code;
            else for (var i = 0; i < length; i++) to[i] = output.Written[from + i]; // may reach into what is being written
            if (before >= 0 && next < 4096) (places[next], lengths[next++]) = (beforeAt, beforeLength + 1); // the byte after it is there by now
            (before, beforeAt, beforeLength) = (code, at, length);
            var full = next + (early ? 1 : 0);
            width = full >= 2048 ? 12 : full >= 1024 ? 11 : full >= 512 ? 10 : 9;
        }
        return output.ToArray();
    }

    private static byte[] Predict(byte[] data, Entries? parameters, Work work)
    {
        if (parameters?["Predictor"].AsInteger is not (> 1 and var predictor)) return data;
        var (colours, depth, columns) = (parameters["Colors"].AsInteger ?? 1, parameters["BitsPerComponent"].AsInteger ?? 8, parameters["Columns"].AsInteger ?? 1);
        if (colours is < 1 or > 64 || depth is not (1 or 2 or 4 or 8 or 16) || columns is < 1 or > 1 << 26) return data;
        var step = (int)Math.Max(1, colours * depth / 8);
        var size = (colours * depth * columns + 7) / 8;
        work.Add(data.Length);
        if (predictor == 2) return Tiff(data, size, (int)colours, (int)depth);
        if (predictor < 10) return data;
        // Each row says how it differs from the one above; a last one that is cut short counts as far as it goes.
        var row = (int)Math.Min(size, data.Length);
        var rows = (data.Length + row) / (row + 1);
        var output = new byte[data.Length - rows];
        ReadOnlySpan<byte> above = new byte[row];
        for (int from = 0, to = 0; from < data.Length;)
        {
            var filter = data[from++];
            var line = output.AsSpan(to, Math.Min(row, data.Length - from));
            data.AsSpan(from, line.Length).CopyTo(line);
            Unfilter(filter, line, above, step);
            above = line;
            from += line.Length;
            to += line.Length;
        }
        return output;
    }

    private static void Unfilter(byte filter, Span<byte> line, ReadOnlySpan<byte> above, int step)
    {
        for (var i = 0; i < line.Length; i++)
        {
            int left = i >= step ? line[i - step] : 0, up = above[i], corner = i >= step ? above[i - step] : 0;
            line[i] += filter switch { 1 => (byte)left, 2 => (byte)up, 3 => (byte)((left + up) / 2), 4 => Paeth(left, up, corner), _ => 0 };
        }
    }

    private static byte Paeth(int left, int above, int corner)
    {
        int toLeft = Math.Abs(above - corner), toAbove = Math.Abs(left - corner), toCorner = Math.Abs(left + above - 2 * corner);
        return (byte)(toLeft <= toAbove && toLeft <= toCorner ? left : toAbove <= toCorner ? above : corner);
    }

    private static byte[] Tiff(byte[] data, long size, int colours, int depth)
    {
        if (depth is not (8 or 16)) return data; // nobody packs objects or drawing so
        var step = colours * depth / 8;
        for (long row = 0; row < data.Length; row += size)
        {
            var line = data.AsSpan((int)row, (int)Math.Min(size, data.Length - row));
            if (depth == 8) for (var i = step; i < line.Length; i++) line[i] += line[i - step];
            else for (var i = step; i + 1 < line.Length; i += 2)
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(line[i..], (ushort)(System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(line[i..]) + System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(line[(i - step)..])));
        }
        return data;
    }
}
