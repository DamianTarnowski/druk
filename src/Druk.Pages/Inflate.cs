namespace Druk.Pages;

/// <summary>
/// Opens data packed after RFC 1950 and 1951. The one in .NET would do for sound data; of damaged data this one gives what comes before the damage, the same on
/// every system, and it stops when the data opens up to more than is allowed.
/// </summary>
internal ref struct Inflate
{
    private const int FastBits = 10, MostBits = 15;

    private static ReadOnlySpan<byte> LengthOrder => [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];
    private static ReadOnlySpan<ushort> LengthBase => [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
    private static ReadOnlySpan<byte> LengthExtra => [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
    private static ReadOnlySpan<ushort> DistanceBase => [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
    private static ReadOnlySpan<byte> DistanceExtra => [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];

    private static readonly Codes FixedLiterals = Codes.Of([.. Enumerable.Range(0, 288).Select(i => (byte)(i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8))])!;
    private static readonly Codes FixedDistances = Codes.Of([.. Enumerable.Repeat((byte)5, 30)])!;

    private readonly ReadOnlySpan<byte> _data;
    private readonly Work _work;
    private int _at, _count, _length;
    private ulong _bits;
    private byte[] _output;
    private bool _isWhole; // the last block was there and in order

    private Inflate(ReadOnlySpan<byte> data, Work work)
    {
        _data = data;
        _work = work;
        _output = new byte[Math.Clamp(data.Length * 4L, 256, 1 << 20)];
    }

    /// <summary>What the data opens up to, or what there is of it before the first mistake.</summary>
    public static byte[] Zlib(ReadOnlySpan<byte> data, Work work)
    {
        while (data.Length > 0 && Reader.IsSpace(data[0])) data = data[1..]; // some writers put a line too many before the data
        if (data.Length < 2)
        {
            work.Mistakes++;
            return [];
        }
        var self = new Inflate(data[2..], work);
        while (self.Block()) { }
        if (!self._isWhole || (data[0] & 15) != 8 || data[0] >> 4 > 7 || (data[0] << 8 | data[1]) % 31 != 0 || (data[1] & 32) != 0) work.Mistakes++; // the last is a dictionary that nobody has
        return self._length == self._output.Length ? self._output : self._output[..self._length];
    }

    /// <summary>Reads a block. False after the last one and when something is wrong.</summary>
    private bool Block()
    {
        if (!Need(3)) return false;
        var last = Take(1) == 1;
        switch (Take(2))
        {
            case 0:
                Take(_count & 7);
                if (!Need(32)) return false;
                int length = Take(16), check = Take(16);
                if ((length ^ check) != 0xFFFF) return false;
                _at -= _count / 8; // whole bytes read ahead go back
                (_bits, _count) = (0, 0);
                var there = Math.Min(length, _data.Length - _at);
                Grow(there);
                _data.Slice(_at, there).CopyTo(_output.AsSpan(_length));
                _at += there;
                _length += there;
                if (there < length) return false;
                break;
            case 1:
                if (!Symbols(FixedLiterals, FixedDistances)) return false;
                break;
            case 2:
                if (!ReadCodes(out var literals, out var distances) || !Symbols(literals, distances)) return false;
                break;
            default:
                return false;
        }
        _isWhole = last;
        return !last;
    }

    private bool ReadCodes(out Codes literals, out Codes distances)
    {
        literals = distances = FixedDistances;
        if (!Need(14)) return false;
        int literalCount = Take(5) + 257, distanceCount = Take(5) + 1, lengthCount = Take(4) + 4;
        Span<byte> lengths = stackalloc byte[320];
        lengths.Clear();
        for (var i = 0; i < lengthCount; i++)
        {
            if (!Need(3)) return false;
            lengths[LengthOrder[i]] = (byte)Take(3);
        }
        if (Codes.Of(lengths[..19]) is not { } codes) return false;
        lengths.Clear();
        _work.Add(2000);
        for (var i = 0; i < literalCount + distanceCount;)
        {
            var symbol = Symbol(codes);
            if (symbol < 0) return false;
            if (symbol < 16)
            {
                lengths[i++] = (byte)symbol;
                continue;
            }
            if (!Need(7) && _count < (symbol == 16 ? 2 : symbol == 17 ? 3 : 7) || symbol == 16 && i == 0) return false;
            var (value, times) = symbol switch { 16 => (lengths[i - 1], 3 + Take(2)), 17 => ((byte)0, 3 + Take(3)), _ => ((byte)0, 11 + Take(7)) };
            if (i + times > literalCount + distanceCount) return false;
            lengths.Slice(i, times).Fill(value);
            i += times;
        }
        if (Codes.Of(lengths[..literalCount]) is not { } first || Codes.Of(lengths.Slice(literalCount, distanceCount)) is not { } second) return false;
        (literals, distances) = (first, second);
        return true;
    }

    private bool Symbols(Codes literals, Codes distances)
    {
        var output = _output;
        var length = _length;
        while (true)
        {
            var symbol = Symbol(literals);
            if ((uint)symbol < 256)
            {
                if (length == output.Length)
                {
                    _length = length;
                    Grow(1);
                    output = _output;
                }
                output[length++] = (byte)symbol;
                continue;
            }
            _length = length;
            if (symbol is 256) return true;
            symbol -= 257;
            if ((uint)symbol >= 29) return false;
            Need(5);
            if (_count < LengthExtra[symbol]) return false;
            var count = LengthBase[symbol] + Take(LengthExtra[symbol]);
            var far = Symbol(distances);
            if ((uint)far >= 30) return false;
            Need(13);
            if (_count < DistanceExtra[far]) return false;
            var distance = DistanceBase[far] + Take(DistanceExtra[far]);
            if (distance > length) return false;
            if (output.Length - length < count)
            {
                Grow(count);
                output = _output;
            }
            if (distance >= count) output.AsSpan(length - distance, count).CopyTo(output.AsSpan(length));
            else for (var i = 0; i < count; i++) output[length + i] = output[length - distance + i];
            length += count;
        }
    }

    private int Symbol(Codes codes)
    {
        if (_count < MostBits) Need(MostBits);
        var entry = codes.Fast[(int)_bits & (1 << FastBits) - 1];
        if (entry != 0)
        {
            if ((entry & 15) > _count) return -1;
            _bits >>= entry & 15;
            _count -= entry & 15;
            return entry >> 4;
        }
        // Longer than the table knows: one bit after another.
        int code = 0, first = 0, index = 0;
        for (var length = 1; length <= MostBits && length <= _count; length++)
        {
            code |= (int)(_bits >> length - 1) & 1;
            var count = codes.Counts[length];
            if (code - first < count)
            {
                _bits >>= length;
                _count -= length;
                return codes.Symbols[index + code - first];
            }
            index += count;
            first = first + count << 1;
            code <<= 1;
        }
        return -1;
    }

    /// <summary>Fetches at least this many bits, if there are so many left.</summary>
    private bool Need(int bits)
    {
        while (_count <= 56 && _at < _data.Length)
        {
            _bits |= (ulong)_data[_at++] << _count;
            _count += 8;
        }
        return _count >= bits;
    }

    private int Take(int bits)
    {
        var value = (int)(_bits & (1UL << bits) - 1);
        _bits >>= bits;
        _count -= bits;
        return value;
    }

    private void Grow(int count)
    {
        if (_output.Length - _length >= count) return;
        _work.Add(_output.Length); // as much again as there is already
        Array.Resize(ref _output, (int)Math.Min(Array.MaxLength, Math.Max(_output.Length * 2L, _length + (long)count)));
    }
}

/// <summary>Codes of up to 15 bits, given by their lengths.</summary>
internal sealed class Codes
{
    /// <summary>For the next ten bits the symbol, shifted by four, and the length of its code; 0 when the code is longer.</summary>
    public readonly ushort[] Fast = new ushort[1024];

    public readonly ushort[] Counts = new ushort[16];

    public ushort[] Symbols { get; private init; } = [];

    /// <summary>Null when there are more codes than fit. Fewer are fine: what no code stands for is a mistake only when it comes.</summary>
    public static Codes? Of(ReadOnlySpan<byte> lengths)
    {
        var codes = new Codes { Symbols = new ushort[lengths.Length] };
        foreach (var length in lengths) codes.Counts[length]++;
        codes.Counts[0] = 0;
        Span<int> starts = stackalloc int[16], next = stackalloc int[16];
        starts.Clear();
        next.Clear();
        int left = 1, code = 0;
        for (var length = 1; length < 16; length++)
        {
            left = left * 2 - codes.Counts[length];
            if (left < 0) return null;
            code = code + codes.Counts[length - 1] << 1;
            next[length] = code;
            starts[length] = starts[length - 1] + codes.Counts[length - 1];
        }
        for (var symbol = 0; symbol < lengths.Length; symbol++)
        {
            int length = lengths[symbol];
            if (length == 0) continue;
            codes.Symbols[starts[length]++] = (ushort)symbol;
            var own = next[length]++;
            if (length > 10) continue;
            var turned = 0; // the first bit of a code comes first in the data
            for (var i = 0; i < length; i++) turned |= (own >> i & 1) << length - 1 - i;
            for (; turned < 1024; turned += 1 << length) codes.Fast[turned] = (ushort)(symbol << 4 | length);
        }
        return codes;
    }
}
