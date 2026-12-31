using System.Buffers.Binary;
using System.Numerics;
using Druk.Layout;

namespace Druk.Pixels;

/// <summary>
/// Decodes a JPEG (ITU-T T.81): sequential and progressive, grey, YCbCr and RGB, at its size or at a half, a quarter or an eighth of it, which takes far less time
/// when a photo of many megapixels is shown small. <see cref="Images.JpegFile"/> has looked at the headers already. Where the pixels are damaged or cut short, the
/// rest of the picture stays grey; that is what viewers of PDF files do as well.
/// </summary>
internal sealed class JpegRows : PictureRows
{
    /// <summary>A colour as the file has it.</summary>
    private sealed class Part
    {
        public int Name, Across, Down, Quantiser;
        public int BlocksWide, BlocksHigh; // with those that only fill up the last units
        public int OwnWide, OwnHigh; // without them
        public int Side; // samples along a side of what a block becomes: 8, 4, 2 or 1
        public byte[] Samples = [];
        public short[] Coefficients = []; // of a progressive picture, which come bit by bit
        public int Before; // the first number of the block before
        public Codes? First, Others;
    }

    /// <summary>Huffman codes: how long each is and what it means, by its first bits, and the longer ones by where those of each length start.</summary>
    private sealed class Codes
    {
        public const int Short = 9;

        public readonly ushort[] Known = new ushort[1 << Short]; // the length and the meaning
        public readonly int[] After = new int[18], Shift = new int[17]; // after the last code of a length, and from a code to its place among the meanings
        public readonly byte[] Meanings;

        public Codes(ReadOnlySpan<byte> counts, ReadOnlySpan<byte> meanings)
        {
            Meanings = meanings.ToArray();
            for (int length = 1, code = 0, at = 0; length <= 16; length++, code <<= 1)
            {
                Shift[length] = at - code;
                for (var i = 0; i < counts[length - 1] && at < Meanings.Length; i++, code++, at++)
                    if (length <= Short && code < 1 << length)
                        Known.AsSpan(code << Short - length, 1 << Short - length).Fill((ushort)(length << 8 | Meanings[at]));
                After[length] = code;
            }
        }
    }

    /// <summary>The bits between two markers.</summary>
    private ref struct Bits(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _at;
        private ulong _held;
        private int _count, _missing;

        /// <summary>Whether more was asked for than there is.</summary>
        public readonly bool Ended => _missing > 0 && _count < _missing;

        private void Fill()
        {
            while (_count <= 56)
            {
                var value = 0;
                if (_at < _data.Length && (value = _data[_at]) == 0xFF)
                {
                    if (_at + 1 < _data.Length && _data[_at + 1] == 0) _at += 2;
                    else value = -1; // a marker
                }
                else if (_at < _data.Length) _at++;
                else value = -1;
                if (value < 0) _missing += 8;
                _held |= (ulong)(byte)Math.Max(0, value) << 56 - _count;
                _count += 8;
            }
        }

        public int Take(int count)
        {
            if (count == 0) return 0;
            if (_count < count) Fill();
            var value = (int)(_held >> 64 - count);
            _held <<= count;
            _count -= count;
            return value;
        }

        /// <summary>A number of so many bits, of which those that begin with 0 are less than zero (F.2.2.1).</summary>
        public int Signed(int count)
        {
            var value = Take(count);
            return count > 0 && value < 1 << count - 1 ? value - (1 << count) + 1 : value;
        }

        public int Next(Codes codes)
        {
            if (_count < 16) Fill();
            var known = codes.Known[_held >> 64 - Codes.Short];
            if (known != 0)
            {
                _held <<= known >> 8;
                _count -= known >> 8;
                return known & 255;
            }
            for (var length = Codes.Short + 1; length <= 16; length++)
            {
                var code = (int)(_held >> 64 - length);
                if (code >= codes.After[length]) continue;
                _held <<= length;
                _count -= length;
                var at = code + codes.Shift[length];
                return at >= 0 && at < codes.Meanings.Length ? codes.Meanings[at] : 0;
            }
            _held <<= 16; // no such code
            _count -= 16;
            return 0;
        }

        /// <summary>Goes to the next marker that asks to start anew, and says whether there is one.</summary>
        public bool Restart()
        {
            (_held, _count, _missing) = (0, 0, 0);
            for (; _at + 1 < _data.Length; _at++)
            {
                if (_data[_at] != 0xFF || _data[_at + 1] is 0 or 0xFF) continue;
                if (_data[_at + 1] is < 0xD0 or > 0xD7) return false; // the scan is over
                _at += 2;
                return true;
            }
            return false;
        }
    }

    private static ReadOnlySpan<byte> Places =>
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    private const long MostWhole = 25_000_000; // pixels of a progressive picture whose numbers are all kept; of a larger one only the first of each block

    private readonly Effort _effort;
    private readonly ushort[][] _quantisers = new ushort[4][];
    private readonly Codes?[] _first = new Codes?[4], _others = new Codes?[4];
    private readonly int _side; // what a block of eight by eight becomes
    private Part[] _parts = [];
    private bool _progressive, _isRgb;
    private int _fullWidth, _fullHeight, _most = 1, _mostDown = 1, _restart, _row;
    private int[] _light = [], _second = [], _third = []; // rows of colours, times 16

    /// <param name="file">The file.</param>
    /// <param name="shrink">How much smaller it may become: 1, 2, 4 or 8. It becomes even smaller when it would take too much memory otherwise.</param>
    /// <param name="effort">What the work is taken from.</param>
    public JpegRows(ReadOnlySpan<byte> file, int shrink, Effort effort)
    {
        _effort = effort;
        _side = 8 / shrink;
        for (var i = 0; i < 4; i++) _quantisers[i] = new ushort[64];
        bool jfif = false, adobe = false;
        for (var at = 2; at + 4 <= file.Length;)
        {
            if (file[at] != 0xFF || file[at + 1] is 0 or 0xFF)
            {
                at++;
                continue;
            }
            var marker = file[at + 1];
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                at += 2;
                continue;
            }
            if (marker == 0xD9) break;
            int length = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);
            if (length < 2 || at + 2 + length > file.Length) break;
            var body = file.Slice(at + 4, length - 2);
            at += 2 + length;
            switch (marker)
            {
                case 0xE0:
                    jfif |= body.StartsWith("JFIF"u8);
                    break;
                case 0xEE when body.Length >= 12 && body.StartsWith("Adobe"u8):
                    adobe = true;
                    _isRgb = body[11] == 0;
                    break;
                case 0xDB:
                    ReadQuantisers(body);
                    break;
                case 0xC4:
                    ReadCodes(body);
                    break;
                case 0xDD when body.Length >= 2:
                    _restart = BinaryPrimitives.ReadUInt16BigEndian(body);
                    break;
                case 0xC0 or 0xC1 or 0xC2 when _parts.Length == 0:
                    _progressive = marker == 0xC2;
                    ReadFrame(body, ref _side);
                    break;
                case 0xDA when _parts.Length > 0:
                    Scan(body, file[at..]);
                    break;
            }
        }
        if (jfif) _isRgb = false;
        else if (_parts.Length == 3 && !adobe) _isRgb = _parts[0].Name == 'R' && _parts[1].Name == 'G' && _parts[2].Name == 'B';
        if (_progressive) foreach (var part in _parts) Finish(part);
        Shrink = 8 / _side;
        (Width, Height) = ((_fullWidth + Shrink - 1) / Shrink, (_fullHeight + Shrink - 1) / Shrink);
    }

    /// <summary>How much smaller than the file says it has become.</summary>
    public int Shrink { get; }

    public override int Width { get; }

    public override int Height { get; }

    private void ReadQuantisers(ReadOnlySpan<byte> body)
    {
        while (body.Length > 0)
        {
            var (wide, table) = (body[0] >> 4 != 0 ? 2 : 1, _quantisers[body[0] & 3]);
            if (body.Length < 1 + 64 * wide) return;
            for (var i = 0; i < 64; i++) table[Places[i]] = wide == 2 ? BinaryPrimitives.ReadUInt16BigEndian(body[(1 + 2 * i)..]) : body[1 + i];
            body = body[(1 + 64 * wide)..];
        }
    }

    private void ReadCodes(ReadOnlySpan<byte> body)
    {
        while (body.Length >= 17)
        {
            var counts = body.Slice(1, 16);
            var all = 0;
            foreach (var count in counts) all += count;
            if (all > 256 || body.Length < 17 + all) return;
            (body[0] >> 4 == 0 ? _first : _others)[body[0] & 3] = new(counts, body.Slice(17, all));
            body = body[(17 + all)..];
        }
    }

    private void ReadFrame(ReadOnlySpan<byte> body, ref int side)
    {
        (_fullHeight, _fullWidth) = (BinaryPrimitives.ReadUInt16BigEndian(body[1..]), BinaryPrimitives.ReadUInt16BigEndian(body[3..]));
        var isLarge = _progressive && (long)_fullWidth * _fullHeight > MostWhole;
        if (isLarge) side = 1;
        var parts = new Part[body[5]];
        for (var i = 0; i < parts.Length; i++)
        {
            var said = body.Slice(6 + 3 * i, 3);
            parts[i] = new() { Name = said[0], Across = Math.Clamp(said[1] >> 4, 1, 4), Down = Math.Clamp(said[1] & 15, 1, 4), Quantiser = said[2] & 3 };
            (_most, _mostDown) = (Math.Max(_most, parts[i].Across), Math.Max(_mostDown, parts[i].Down));
        }
        foreach (var part in parts)
        {
            (part.BlocksWide, part.BlocksHigh) = (Units(_fullWidth, _most) * part.Across, Units(_fullHeight, _mostDown) * part.Down);
            (part.OwnWide, part.OwnHigh) = (Own(_fullWidth, part.Across, _most), Own(_fullHeight, part.Down, _mostDown));
            // Colours mostly have half the samples. When the picture becomes smaller, theirs need not, and then they fit without being stretched.
            part.Side = side;
            while (!isLarge && part.Side < 8 && part.Side * part.Across * 2 <= side * _most && part.Side * part.Down * 2 <= side * _mostDown) part.Side *= 2;
            var blocks = (long)part.BlocksWide * part.BlocksHigh;
            _effort.Add((int)(1 + blocks * part.Side * part.Side / 64));
            part.Samples = new byte[blocks * part.Side * part.Side];
            part.Samples.AsSpan().Fill(128);
            if (_progressive) part.Coefficients = new short[side == 1 && part.Side == 1 ? blocks : blocks * 64];
        }
        _parts = parts;

        static int Units(int size, int most) => (size + 8 * most - 1) / (8 * most);

        static int Own(int size, int own, int most) => ((size * own + most - 1) / most + 7) / 8;
    }

    // Scans

    private void Scan(ReadOnlySpan<byte> head, ReadOnlySpan<byte> data)
    {
        if (head.Length < 1 || head[0] is 0 or > 3 || head.Length < 4 + 2 * head[0]) return;
        var parts = new Part[head[0]];
        for (var i = 0; i < parts.Length; i++)
        {
            var name = head[1 + 2 * i];
            if (Array.Find(_parts, one => one.Name == name) is not { } part) return;
            (part.Before, part.First, part.Others) = (0, _first[head[2 + 2 * i] >> 4 & 3], _others[head[2 + 2 * i] & 3]);
            parts[i] = part;
        }
        var said = head[(1 + 2 * parts.Length)..];
        int from = said[0], to = Math.Min((int)said[1], 63), high = said[2] >> 4, low = said[2] & 15;
        if (_progressive)
        {
            if (from > to || from == 0 && to != 0 || from > 0 && parts.Length > 1 || low > 13) return;
            // Only the first number of each block is needed when it becomes a single sample.
            if (from > 0 && parts[0].Coefficients.Length < 64L * parts[0].BlocksWide * parts[0].BlocksHigh) return;
        }
        foreach (var part in parts)
            if ((!_progressive || from == 0 && high == 0) && part.First is null || (!_progressive || from > 0) && part.Others is null) return;

        var bits = new Bits(data);
        var alone = parts.Length == 1; // then its blocks come row by row, and none that only fill up
        int wide = alone ? parts[0].OwnWide : parts[0].BlocksWide / parts[0].Across, high2 = alone ? parts[0].OwnHigh : parts[0].BlocksHigh / parts[0].Down;
        int run = 0, left = _restart, blocks = alone ? 1 : parts.Sum(part => part.Across * part.Down);
        Span<int> block = stackalloc int[64];
        for (var y = 0; y < high2; y++)
        {
            _effort.Add(1 + wide / 4);
            for (var x = 0; x < wide; x++)
            {
                if (_restart > 0 && left-- == 0)
                {
                    if (!bits.Restart()) return;
                    foreach (var part in parts) part.Before = 0;
                    (run, left) = (0, _restart - 1);
                }
                if (alone) Block(ref bits, parts[0], x, y, block, ref run);
                else
                    foreach (var part in parts)
                        for (var down = 0; down < part.Down; down++)
                            for (var across = 0; across < part.Across; across++) Block(ref bits, part, x * part.Across + across, y * part.Down + down, block, ref run);
                if (!bits.Ended) continue;
                if (_restart == 0) return;
                _effort.Add(30 * blocks); // work that no byte of the file pays for, and a file can ask for it again and again
            }
        }

        void Block(ref Bits bits, Part part, int x, int y, scoped Span<int> block, ref int run)
        {
            var at = y * part.BlocksWide + x;
            if (!_progressive)
            {
                block.Clear();
                Sequential(ref bits, part, block);
                Turn(block, part, x, y);
                return;
            }
            var size = part.Coefficients.Length == part.BlocksWide * part.BlocksHigh ? 1 : 64;
            var numbers = part.Coefficients.AsSpan(at * size, size);
            if (from == 0)
            {
                if (high == 0) numbers[0] = (short)((part.Before += bits.Signed(Math.Min(bits.Next(part.First!), 15))) << low);
                else if (bits.Take(1) != 0) numbers[0] |= (short)(1 << low);
            }
            else if (high == 0) Others(ref bits, part.Others!, numbers, from, to, low, ref run);
            else Refine(ref bits, part.Others!, numbers, from, to, (short)(1 << low), ref run);
        }
    }

    private void Sequential(ref Bits bits, Part part, scoped Span<int> block)
    {
        var table = _quantisers[part.Quantiser];
        part.Before += bits.Signed(Math.Min(bits.Next(part.First!), 15));
        block[0] = part.Before * table[0];
        for (var at = 1; at < 64; at++)
        {
            var next = bits.Next(part.Others!);
            var size = next & 15;
            if (size == 0)
            {
                if (next != 0xF0) return;
                at += 15;
                continue;
            }
            at += next >> 4;
            var value = bits.Signed(size);
            if (at > 63) return;
            var place = Places[at];
            block[place] = value * table[place];
        }
    }

    /// <summary>The first bits of the numbers after the first one (G.1.2.2).</summary>
    private static void Others(ref Bits bits, Codes codes, Span<short> numbers, int from, int to, int low, ref int run)
    {
        if (run > 0)
        {
            run--;
            return;
        }
        for (var at = from; at <= to; at++)
        {
            var next = bits.Next(codes);
            int zeros = next >> 4, size = next & 15;
            if (size == 0)
            {
                if (zeros < 15) // nothing more in this block, nor in so many after it
                {
                    run = (1 << zeros) - 1 + bits.Take(zeros);
                    return;
                }
                at += 15;
                continue;
            }
            at += zeros;
            var value = bits.Signed(size);
            if (at <= to) numbers[Places[at]] = (short)(value << low);
        }
    }

    /// <summary>One more bit of the numbers after the first one (G.1.2.3).</summary>
    private static void Refine(ref Bits bits, Codes codes, Span<short> numbers, int from, int to, short bit, ref int run)
    {
        var at = from;
        if (run == 0)
            for (; at <= to; at++)
            {
                var next = bits.Next(codes);
                int zeros = next >> 4, size = next & 15, value = 0;
                if (size != 0) value = bits.Take(1) != 0 ? bit : -bit;
                else if (zeros < 15)
                {
                    run = (1 << zeros) + bits.Take(zeros);
                    break;
                }
                // Those that are not zero yet get their bit on the way, and only the zeros are counted.
                for (; at <= to; at++)
                {
                    ref var number = ref numbers[Places[at]];
                    if (number != 0) More(ref bits, ref number, bit);
                    else if (zeros-- == 0)
                    {
                        number = (short)value;
                        break;
                    }
                }
            }
        if (run == 0) return;
        for (; at <= to; at++)
        {
            ref var number = ref numbers[Places[at]];
            if (number != 0) More(ref bits, ref number, bit);
        }
        run--;

        static void More(ref Bits bits, ref short number, short bit)
        {
            if (bits.Take(1) != 0 && (number & bit) == 0) number += number > 0 ? bit : (short)-bit;
        }
    }

    /// <summary>Turns all that was gathered of a progressive picture into samples.</summary>
    private void Finish(Part part)
    {
        var table = _quantisers[part.Quantiser];
        var size = part.Coefficients.Length == part.BlocksWide * part.BlocksHigh ? 1 : 64;
        Span<int> block = stackalloc int[64];
        block.Clear();
        for (var y = 0; y < part.BlocksHigh; y++)
        {
            _effort.Add(1 + part.BlocksWide / 8);
            for (var x = 0; x < part.BlocksWide; x++)
            {
                var numbers = part.Coefficients.AsSpan((y * part.BlocksWide + x) * size, size);
                for (var i = 0; i < numbers.Length; i++) block[i] = numbers[i] * table[i];
                Turn(block, part, x, y);
            }
        }
        part.Coefficients = [];
    }

    // From waves to samples (A.3.3). The numbers are cosines times 8192: of one sixteenth of a half turn, of two and so on.

    private const int C1 = 8035, C2 = 7568, C3 = 6811, C4 = 5793, C5 = 4551, C6 = 3135, C7 = 1598;
    private const int Kept = 11, Last = 17; // bits dropped after the columns and after the rows

    private static void Turn(Span<int> block, Part part, int x, int y)
    {
        var side = part.Side;
        var stride = part.BlocksWide * side;
        var to = part.Samples.AsSpan((y * stride + x) * side);
        if (side == 1)
        {
            to[0] = Sample(((long)block[0] + 4 >> 3) + 128);
            return;
        }
        if (side < 8 ? Quiet(block, side) : block[1..].IndexOfAnyExcept(0) < 0)
        {
            var same = Sample(((long)block[0] + 4 >> 3) + 128);
            for (var row = 0; row < side; row++) to.Slice(row * stride, side).Fill(same);
            return;
        }
        // Fewer samples are made of the slower waves alone, as if the picture had been taken with fewer.
        for (var column = 0; column < side; column++) Wave(block[column..], 8, side, 1 << Kept - 1, Kept);
        for (var row = 0; row < side; row++)
        {
            var line = block.Slice(row * 8, 8);
            Wave(line, 1, side, (1 << Last - 1) + (128 << Last), Last);
            var samples = to.Slice(row * stride, side);
            for (var i = 0; i < samples.Length; i++) samples[i] = (byte)Math.Clamp(line[i], 0, 255);
        }

        static bool Quiet(Span<int> block, int side)
        {
            for (var row = 0; row < side; row++) if (block.Slice(row * 8, side)[(row == 0 ? 1 : 0)..].IndexOfAnyExcept(0) >= 0) return false;
            return true;
        }

        static byte Sample(long value) => (byte)Math.Clamp(value, 0, 255);
    }

    private static void Wave(Span<int> n, int step, int side, int half, int bits)
    {
        if (side == 8)
        {
            int n0 = n[0], n1 = n[step], n2 = n[2 * step], n3 = n[3 * step], n4 = n[4 * step], n5 = n[5 * step], n6 = n[6 * step], n7 = n[7 * step];
            int a = C4 * (n0 + n4) + half, b = C4 * (n0 - n4) + half, c = C2 * n2 + C6 * n6, d = C6 * n2 - C2 * n6;
            int even0 = a + c, even1 = b + d, even2 = b - d, even3 = a - c;
            int odd0 = C1 * n1 + C3 * n3 + C5 * n5 + C7 * n7, odd1 = C3 * n1 - C7 * n3 - C1 * n5 - C5 * n7, odd2 = C5 * n1 - C1 * n3 + C7 * n5 + C3 * n7, odd3 = C7 * n1 - C5 * n3 + C3 * n5 - C1 * n7;
            (n[0], n[step], n[2 * step], n[3 * step]) = (even0 + odd0 >> bits, even1 + odd1 >> bits, even2 + odd2 >> bits, even3 + odd3 >> bits);
            (n[4 * step], n[5 * step], n[6 * step], n[7 * step]) = (even3 - odd3 >> bits, even2 - odd2 >> bits, even1 - odd1 >> bits, even0 - odd0 >> bits);
        }
        else if (side == 4)
        {
            int a = C4 * (n[0] + n[2 * step]) + half, b = C4 * (n[0] - n[2 * step]) + half, c = C2 * n[step] + C6 * n[3 * step], d = C6 * n[step] - C2 * n[3 * step];
            (n[0], n[step], n[2 * step], n[3 * step]) = (a + c >> bits, b + d >> bits, b - d >> bits, a - c >> bits);
        }
        else
        {
            int a = C4 * n[0] + half, b = C4 * n[step];
            (n[0], n[step]) = (a + b >> bits, a - b >> bits);
        }
    }

    // Rows

    public override void Next(Span<uint> row)
    {
        var y = _row++;
        _effort.Add(1 + row.Length / 16);
        if (_parts.Length == 0)
        {
            row.Fill(0xFF808080);
            return;
        }
        var first = _parts[0];
        if (_parts.Length == 1)
        {
            var samples = Samples(first, y);
            for (var x = 0; x < row.Length; x++) row[x] = samples[x] * 0x010101u | 0xFF000000;
            return;
        }
        if (_second.Length == 0) (_second, _third) = (new int[row.Length], new int[row.Length]);
        // The first has as many samples as the picture has pixels, but for very strange files.
        var isWhole = first.Side * first.Across == _side * _most && first.Side * first.Down == _side * _mostDown;
        if (!isWhole) Stretch(first, y, _light = _light.Length == 0 ? new int[row.Length] : _light);
        var plain = isWhole ? Samples(first, y) : default;
        Stretch(_parts[1], y, _second);
        Stretch(_parts[2], y, _third);
        for (var x = 0; x < row.Length; x++)
        {
            int one = isWhole ? plain[x] << 4 : _light[x], two = _second[x], three = _third[x];
            if (_isRgb) row[x] = Eight(one + 8 >> 4) | Eight(two + 8 >> 4) << 8 | Eight(three + 8 >> 4) << 16 | 0xFF000000;
            else
            {
                // JFIF: 1.402, 0.344136, 0.714136 and 1.772 times 65536.
                var middle = (one << 16) + (1 << 19);
                two -= 128 << 4;
                three -= 128 << 4;
                row[x] = Eight(middle + 91_881 * three >> 20) | Eight(middle - 22_554 * two - 46_802 * three >> 20) << 8 | Eight(middle + 116_130 * two >> 20) << 16 | 0xFF000000;
            }
        }

        static uint Eight(int value) => (uint)Math.Clamp(value, 0, 255);
    }

    private static ReadOnlySpan<byte> Samples(Part part, int y)
    {
        var stride = part.BlocksWide * part.Side;
        return part.Samples.AsSpan(Math.Min(y, part.BlocksHigh * part.Side - 1) * stride, stride);
    }

    /// <summary>A row of a colour that has fewer samples than the picture has pixels, with those between them mixed, times 16.</summary>
    private void Stretch(Part part, int y, Span<int> to)
    {
        int have = part.Side * part.Across, want = _side * _most, haveDown = part.Side * part.Down, wantDown = _side * _mostDown;
        if (have == want && haveDown == wantDown)
        {
            var samples = Samples(part, y);
            for (var x = 0; x < to.Length; x++) to[x] = samples[x] << 4;
            return;
        }
        // Samples stand in the middle of what they cover. Those past the last one that belongs to the picture are only there to fill up.
        int widest = ((_fullWidth * part.Across + _most - 1) / _most * part.Side + 7) / 8, highest = ((_fullHeight * part.Down + _mostDown - 1) / _mostDown * part.Side + 7) / 8;
        var (upper, lower, down) = Between(y, haveDown, wantDown, highest);
        ReadOnlySpan<byte> above = Samples(part, upper), below = Samples(part, lower);
        for (var x = 0; x < to.Length; x++)
        {
            var (left, right, across) = Between(x, have, want, widest);
            to[x] = (above[left] * (16 - across) + above[right] * across) * (16 - down) + (below[left] * (16 - across) + below[right] * across) * down + 8 >> 4;
        }

        static (int Before, int After, int Share) Between(int at, int have, int want, int most)
        {
            var place = ((2 * at + 1) * have * 8 / want) - 8; // in sixteenths
            var before = place >> 4;
            return (Math.Clamp(before, 0, most - 1), Math.Clamp(before + 1, 0, most - 1), place & 15);
        }
    }
}
