using System.Buffers;

namespace Druk.Pdf;

/// <summary>
/// Compression after RFC 1950 and RFC 1951. The one in .NET gives different bytes on different systems, because some of them build it with another zlib;
/// this one depends on nothing but its input, so a document is the same everywhere and stays the same after an update of .NET.
/// </summary>
internal static class Deflate
{
    private const int Window = 32_768, HashSize = 1 << 15, MinMatch = 3, MaxMatch = 258;
    private const int Chain = 96;         // earlier places looked at for one match
    private const int Good = 32;          // with a match this long in hand the next byte gets only a short look
    private const int BlockSymbols = 24_576;
    private const int LiteralCodes = 286, DistanceCodes = 30, EndOfBlock = 256;

    private static ReadOnlySpan<byte> LengthOrder => [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private static readonly ushort[] LengthBase = new ushort[29], DistanceBase = new ushort[30];
    private static readonly byte[] LengthExtra = new byte[29], DistanceExtra = new byte[30], LengthCode = new byte[MaxMatch + 1], DistanceCode = new byte[512];

    static Deflate()
    {
        for (int code = 0, length = 3; code < 28; code++)
        {
            LengthExtra[code] = (byte)(code < 8 ? 0 : (code - 4) / 4);
            LengthBase[code] = (ushort)length;
            for (var i = 0; i < 1 << LengthExtra[code]; i++, length++) if (length <= MaxMatch) LengthCode[length] = (byte)code;
        }
        LengthBase[28] = MaxMatch;
        LengthCode[MaxMatch] = 28;
        for (int code = 0, distance = 1; code < 30; code++)
        {
            DistanceExtra[code] = (byte)(code < 4 ? 0 : (code - 2) / 2);
            DistanceBase[code] = (ushort)distance;
            for (var i = 0; i < 1 << DistanceExtra[code]; i++, distance++) DistanceCode[Slot(distance)] = (byte)code;
        }
    }

    /// <summary>Distances up to 256 have a place each, longer ones share a place with their 127 neighbours, which always have the same code.</summary>
    private static int Slot(int distance) => distance <= 256 ? distance - 1 : 256 + ((distance - 1) >> 7);

    /// <summary>The data as a zlib stream, which is what /FlateDecode reads.</summary>
    public static byte[] Zlib(ReadOnlySpan<byte> data)
    {
        var bits = new Bits(data.Length / 3 + 64);
        bits.Output.Byte(0x78).Byte(0xDA);
        Compress(data, bits);
        bits.Align();
        bits.Output.U32(Adler(data));
        return bits.Output.ToArray();
    }

    internal static uint Adler(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        while (!data.IsEmpty)
        {
            var part = data[..Math.Min(data.Length, 5552)]; // as many as the sums can take before they overflow
            foreach (var value in part)
            {
                a += value;
                b += a;
            }
            a %= 65_521;
            b %= 65_521;
            data = data[part.Length..];
        }
        return (b << 16) | a;
    }

    private static void Compress(ReadOnlySpan<byte> data, Bits bits)
    {
        var head = ArrayPool<int>.Shared.Rent(HashSize);
        var previous = ArrayPool<int>.Shared.Rent(Window);
        var symbols = ArrayPool<uint>.Shared.Rent(BlockSymbols + 1);
        try
        {
            head.AsSpan(0, HashSize).Fill(-1);
            var block = new Block(symbols);
            int at = 0, start = 0, heldLength = 0, heldDistance = 0;
            var held = false; // the byte before this one is waiting to see whether a longer match starts here
            while (at < data.Length)
            {
                int length = 0, distance = 0;
                if (at + MinMatch <= data.Length)
                {
                    var candidate = Enter(data, at, head, previous);
                    if (heldLength < MaxMatch) (length, distance) = Longest(data, at, candidate, previous, heldLength, heldLength >= Good ? Chain / 4 : Chain);
                    if (length == MinMatch && distance > 4096) length = 0; // costs more than three bytes on their own
                }
                if (held && heldLength >= MinMatch && length <= heldLength)
                {
                    block.Match(heldLength, heldDistance);
                    var end = at - 1 + heldLength;
                    for (at++; at < end; at++) if (at + MinMatch <= data.Length) Enter(data, at, head, previous);
                    held = false;
                    heldLength = 0;
                }
                else
                {
                    if (held) block.Literal(data[at - 1]);
                    held = true;
                    (heldLength, heldDistance) = (length, distance);
                    at++;
                }
                if (block.Count < BlockSymbols) continue;
                var covered = held ? at - 1 : at;
                block.Write(bits, data[start..covered], last: false);
                start = covered;
            }
            if (held) block.Literal(data[^1]);
            block.Write(bits, data[start..], last: true);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(head);
            ArrayPool<int>.Shared.Return(previous);
            ArrayPool<uint>.Shared.Return(symbols);
        }
    }

    /// <summary>Records this place under its next three bytes and gives the latest earlier place with the same ones.</summary>
    private static int Enter(ReadOnlySpan<byte> data, int at, int[] head, int[] previous)
    {
        var hash = (int)(((uint)(data[at] | data[at + 1] << 8 | data[at + 2] << 16) * 0x9E3779B1u) >> 17);
        var candidate = head[hash];
        previous[at & (Window - 1)] = candidate;
        head[hash] = at;
        return candidate;
    }

    private static (int Length, int Distance) Longest(ReadOnlySpan<byte> data, int at, int candidate, int[] previous, int atLeast, int tries)
    {
        var here = data.Slice(at, Math.Min(MaxMatch, data.Length - at));
        int best = Math.Max(atLeast, MinMatch - 1), distance = 0;
        if (best >= here.Length) return (0, 0);
        for (; candidate >= 0 && at - candidate <= Window && tries > 0; tries--)
        {
            if (data[candidate + best] == here[best] && data[candidate] == here[0])
            {
                var length = here.CommonPrefixLength(data.Slice(candidate, here.Length));
                if (length > best)
                {
                    (best, distance) = (length, at - candidate);
                    if (length == here.Length) break;
                }
            }
            var next = previous[candidate & (Window - 1)];
            if (next >= candidate) break; // that place has been taken over by a newer one
            candidate = next;
        }
        return distance == 0 ? (0, 0) : (best, distance);
    }

    private sealed class Block(uint[] symbols)
    {
        private readonly int[] _literals = new int[LiteralCodes], _distances = new int[DistanceCodes];

        public int Count { get; private set; }

        public void Literal(byte value)
        {
            symbols[Count++] = value;
            _literals[value]++;
        }

        public void Match(int length, int distance)
        {
            symbols[Count++] = (uint)length << 16 | (uint)distance;
            _literals[257 + LengthCode[length]]++;
            _distances[DistanceCode[Slot(distance)]]++;
        }

        public void Write(Bits bits, ReadOnlySpan<byte> source, bool last)
        {
            _literals[EndOfBlock] = 1;
            var literals = Huffman(_literals, 15);
            var distances = Huffman(_distances, 15);
            var literalCount = LiteralCodes;
            while (literalCount > 257 && literals[literalCount - 1] == 0) literalCount--;
            var distanceCount = DistanceCodes;
            while (distanceCount > 1 && distances[distanceCount - 1] == 0) distanceCount--;
            var packed = PackLengths([.. literals.AsSpan(0, literalCount), .. distances.AsSpan(0, distanceCount)], out var lengthUse);
            var lengths = Huffman(lengthUse, 7);
            var lengthCount = 19;
            while (lengthCount > 4 && lengths[LengthOrder[lengthCount - 1]] == 0) lengthCount--;

            var fixedLiterals = FixedLiterals();
            var extra = Extra();
            long own = 14 + 3 * lengthCount + extra + Cost(_literals, literals) + Cost(_distances, distances);
            foreach (var (code, _, count) in packed) own += lengths[code] + count;
            long common = extra + Cost(_literals, fixedLiterals);
            foreach (var use in _distances) common += 5 * use;
            var plain = 8L * source.Length + 40L * (source.Length / 65_535 + 1);

            if (plain < own && plain < common) Stored(bits, source, last);
            else if (common <= own)
            {
                bits.Put(last ? 1u : 0, 1);
                bits.Put(1, 2);
                var five = new byte[DistanceCodes];
                five.AsSpan().Fill(5);
                Symbols(bits, fixedLiterals, five);
            }
            else
            {
                bits.Put(last ? 1u : 0, 1);
                bits.Put(2, 2);
                bits.Put((uint)(literalCount - 257), 5);
                bits.Put((uint)(distanceCount - 1), 5);
                bits.Put((uint)(lengthCount - 4), 4);
                for (var i = 0; i < lengthCount; i++) bits.Put(lengths[LengthOrder[i]], 3);
                var codes = Codes(lengths);
                foreach (var (code, value, count) in packed)
                {
                    bits.Put(codes[code], lengths[code]);
                    if (count > 0) bits.Put((uint)value, count);
                }
                Symbols(bits, literals, distances);
            }
            Array.Clear(_literals);
            Array.Clear(_distances);
            Count = 0;
        }

        private long Extra()
        {
            long bits = 0;
            for (var i = 0; i < 29; i++) bits += _literals[257 + i] * LengthExtra[i];
            for (var i = 0; i < DistanceCodes; i++) bits += _distances[i] * DistanceExtra[i];
            return bits;
        }

        private static long Cost(int[] uses, byte[] lengths)
        {
            long bits = 0;
            for (var i = 0; i < uses.Length; i++) bits += (long)uses[i] * lengths[i];
            return bits;
        }

        private static void Stored(Bits bits, ReadOnlySpan<byte> source, bool last)
        {
            do
            {
                var part = source[..Math.Min(source.Length, 65_535)];
                source = source[part.Length..];
                bits.Put(last && source.IsEmpty ? 1u : 0, 1);
                bits.Put(0, 2);
                bits.Align();
                bits.Output.Byte((byte)part.Length).Byte((byte)(part.Length >> 8)).Byte((byte)~part.Length).Byte((byte)(~part.Length >> 8)).Bytes(part);
            }
            while (!source.IsEmpty);
        }

        private void Symbols(Bits bits, byte[] literalLengths, byte[] distanceLengths)
        {
            var literals = Codes(literalLengths);
            var distances = Codes(distanceLengths);
            foreach (var symbol in symbols.AsSpan(0, Count))
            {
                if (symbol < 256)
                {
                    bits.Put(literals[symbol], literalLengths[symbol]);
                    continue;
                }
                int length = (int)(symbol >> 16), distance = (int)(symbol & 0xFFFF);
                var code = LengthCode[length];
                bits.Put(literals[257 + code], literalLengths[257 + code]);
                if (LengthExtra[code] > 0) bits.Put((uint)(length - LengthBase[code]), LengthExtra[code]);
                code = DistanceCode[Slot(distance)];
                bits.Put(distances[code], distanceLengths[code]);
                if (DistanceExtra[code] > 0) bits.Put((uint)(distance - DistanceBase[code]), DistanceExtra[code]);
            }
            bits.Put(literals[EndOfBlock], literalLengths[EndOfBlock]);
        }

        private static byte[] FixedLiterals()
        {
            var lengths = new byte[288];
            for (var i = 0; i < 288; i++) lengths[i] = (byte)(i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8);
            return lengths;
        }

        /// <summary>Code lengths as they stand in the header: 16 repeats the last one, 17 and 18 stand for runs of zeros.</summary>
        private static List<(byte Code, int Value, int Bits)> PackLengths(ReadOnlySpan<byte> lengths, out int[] uses)
        {
            var packed = new List<(byte, int, int)>();
            uses = new int[19];
            for (var at = 0; at < lengths.Length;)
            {
                var value = lengths[at];
                var run = 1;
                while (at + run < lengths.Length && lengths[at + run] == value) run++;
                at += run;
                if (value != 0)
                {
                    Add(value, 0, 0, uses);
                    run--;
                }
                while (run >= 3)
                {
                    var (code, most, bits) = value != 0 ? ((byte)16, 6, 2) : run < 11 ? ((byte)17, 10, 3) : ((byte)18, 138, 7);
                    var taken = Math.Min(run, most);
                    Add(code, taken - (code == 18 ? 11 : 3), bits, uses);
                    run -= taken;
                }
                for (; run > 0; run--) Add(value, 0, 0, uses);
            }
            return packed;

            void Add(byte code, int value, int bits, int[] uses)
            {
                packed.Add((code, value, bits));
                uses[code]++;
            }
        }
    }

    /// <summary>Lengths of a Huffman code, none over the limit. Two symbols always get a code, because some readers refuse a code with fewer.</summary>
    private static byte[] Huffman(int[] uses, int limit)
    {
        var lengths = new byte[uses.Length];
        var order = new List<(int Use, int Symbol)>();
        for (var i = 0; i < uses.Length; i++) if (uses[i] > 0) order.Add((uses[i], i));
        for (var i = 0; order.Count < 2; i++) if (uses[i] == 0) order.Add((0, i));
        order.Sort(); // the symbol settles a tie, so the result never depends on how the sort works
        var count = order.Count;

        // The classic construction with two queues: the sorted leaves and the pairs, which come out sorted by themselves.
        var weights = new long[count * 2];
        var parents = new int[count * 2];
        for (var i = 0; i < count; i++) weights[i] = order[i].Use;
        int leaf = 0, pair = count;
        for (var next = count; next < count * 2 - 1; next++)
        {
            for (var side = 0; side < 2; side++)
            {
                var pick = leaf < count && (pair >= next || weights[leaf] <= weights[pair]) ? leaf++ : pair++;
                weights[next] += weights[pick];
                parents[pick] = next;
            }
        }
        var depths = new int[count * 2];
        var perLength = new int[limit + 1];
        for (var i = count * 2 - 3; i >= 0; i--)
        {
            depths[i] = depths[parents[i]] + 1;
            if (i < count) perLength[Math.Min(depths[i], limit)]++;
        }

        // Codes cut to the limit take more room than there is; lengthen shorter ones until everything fits.
        long room = 0;
        for (var i = 1; i <= limit; i++) room += (long)perLength[i] << (limit - i);
        while (room > 1L << limit)
        {
            var from = limit - 1;
            while (perLength[from] == 0) from--;
            perLength[limit]--;
            perLength[from]--;
            perLength[from + 1] += 2;
            room--;
        }
        var symbol = 0;
        for (var length = limit; length > 0; length--)
            for (var i = 0; i < perLength[length]; i++) lengths[order[symbol++].Symbol] = (byte)length;
        return lengths;
    }

    /// <summary>The codes themselves, already turned round, because they are written from the highest bit.</summary>
    private static ushort[] Codes(byte[] lengths)
    {
        Span<int> next = stackalloc int[17];
        next.Clear();
        foreach (var length in lengths) if (length > 0) next[length + 1]++;
        for (int i = 1, code = 0; i <= 16; i++) next[i] = code = (code + next[i]) << 1;
        var codes = new ushort[lengths.Length];
        for (var i = 0; i < lengths.Length; i++)
        {
            if (lengths[i] == 0) continue;
            var value = next[lengths[i]]++;
            var turned = 0;
            for (var bit = 0; bit < lengths[i]; bit++, value >>= 1) turned = turned << 1 | value & 1;
            codes[i] = (ushort)turned;
        }
        return codes;
    }

    private sealed class Bits(int capacity)
    {
        private ulong _held;
        private int _count;

        public ByteWriter Output { get; } = new(capacity);

        public void Put(uint value, int count)
        {
            _held |= (ulong)value << _count;
            _count += count;
            while (_count >= 8)
            {
                Output.Byte((byte)_held);
                _held >>= 8;
                _count -= 8;
            }
        }

        public void Align()
        {
            if (_count > 0) Output.Byte((byte)_held);
            _held = 0;
            _count = 0;
        }
    }
}
