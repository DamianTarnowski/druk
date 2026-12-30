using System.Text;

namespace Druk.Codes;

/// <summary>
/// Makes QR codes after ISO/IEC 18004. The whole text goes in one mode: digits, capital letters with digits, or bytes in UTF-8, which every reader in use
/// recognises without being told.
/// </summary>
internal sealed class QrMatrix
{
    private const string Capitals = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    // Check bytes in each block and the number of blocks, for versions 1 to 40 (table 9 of the standard). Rows: low, medium, quartile, high.
    private static readonly byte[][] CheckBytes =
    [
        [7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        [13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];

    private static readonly byte[][] Blocks =
    [
        [1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    private readonly bool[] _dark, _fixed;

    private QrMatrix(int version)
    {
        Version = version;
        Size = 17 + 4 * version;
        _dark = new bool[Size * Size];
        _fixed = new bool[Size * Size];
    }

    public int Version { get; }

    public int Size { get; }

    public bool this[int x, int y] => (uint)x < (uint)Size && (uint)y < (uint)Size && _dark[y * Size + x];

    /// <summary>The smallest code that holds the text, or null when none does.</summary>
    public static QrMatrix? Make(string text, QrCorrection correction)
    {
        var level = (int)correction;
        var bytes = Encoding.UTF8.GetBytes(text);
        var mode = text.Length > 0 && text.All(char.IsAsciiDigit) ? 0 : text.All(ch => Capitals.Contains(ch)) ? 1 : 2;
        var count = mode == 2 ? bytes.Length : text.Length;
        var bits = mode switch { 0 => count / 3 * 10 + (count % 3) switch { 0 => 0, 1 => 4, _ => 7 }, 1 => count / 2 * 11 + count % 2 * 6, _ => count * 8 };
        for (var version = 1; version <= 40; version++)
        {
            var counter = (mode, version) switch { (0, < 10) => 10, (0, < 27) => 12, (0, _) => 14, (1, < 10) => 9, (1, < 27) => 11, (1, _) => 13, (_, < 10) => 8, _ => 16 };
            if (count >= 1 << counter || 4 + counter + bits > 8 * DataBytes(version, level)) continue;
            var matrix = new QrMatrix(version);
            matrix.DrawPatterns();
            matrix.DrawData(Protect(Encode(text, bytes, mode, counter, DataBytes(version, level)), version, level));
            matrix.Mask(level);
            return matrix;
        }
        return null;
    }

    /// <summary>All modules that carry data and check bytes, in bits.</summary>
    private static int RawBits(int version)
    {
        var bits = (16 * version + 128) * version + 64;
        if (version < 2) return bits;
        var marks = version / 7 + 2;
        bits -= (25 * marks - 10) * marks - 55;
        return version >= 7 ? bits - 36 : bits;
    }

    private static int DataBytes(int version, int level) => RawBits(version) / 8 - CheckBytes[level][version - 1] * Blocks[level][version - 1];

    private static byte[] Encode(string text, byte[] bytes, int mode, int counter, int capacity)
    {
        var data = new byte[capacity];
        var at = 0;
        void Put(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--, at++) if ((value >> i & 1) != 0) data[at >> 3] |= (byte)(0x80 >> (at & 7));
        }
        Put(1 << mode, 4);
        Put(mode == 2 ? bytes.Length : text.Length, counter);
        switch (mode)
        {
            case 0:
                for (var i = 0; i < text.Length; i += 3)
                {
                    var part = text.AsSpan(i, Math.Min(3, text.Length - i));
                    Put(int.Parse(part, System.Globalization.CultureInfo.InvariantCulture), 3 * part.Length + 1);
                }
                break;
            case 1:
                for (var i = 0; i < text.Length; i += 2)
                    if (i + 1 < text.Length) Put(45 * Capitals.IndexOf(text[i]) + Capitals.IndexOf(text[i + 1]), 11);
                    else Put(Capitals.IndexOf(text[i]), 6);
                break;
            default:
                foreach (var value in bytes) Put(value, 8);
                break;
        }
        at = Math.Min(8 * capacity, at + 4) + 7 >> 3; // four zeros end the text, then up to a whole byte
        for (byte filler = 0xEC; at < capacity; filler ^= 0xEC ^ 0x11) data[at++] = filler;
        return data;
    }

    /// <summary>Splits data into blocks, adds check bytes to each and mixes the blocks, so that one stain never falls on a single block.</summary>
    private static byte[] Protect(byte[] data, int version, int level)
    {
        int blocks = Blocks[level][version - 1], checks = CheckBytes[level][version - 1], total = RawBits(version) / 8;
        int shorter = blocks - total % blocks, length = total / blocks - checks;
        var generator = Generator(checks);
        var result = new byte[total];
        for (int block = 0, from = 0; block < blocks; block++)
        {
            var part = data.AsSpan(from, length + (block < shorter ? 0 : 1));
            from += part.Length;
            for (var i = 0; i < part.Length; i++) result[i < length ? i * blocks + block : length * blocks + block - shorter] = part[i];
            var check = Remainder(part, generator);
            for (var i = 0; i < checks; i++) result[data.Length + i * blocks + block] = check[i];
        }
        return result;
    }

    private static byte[] Generator(int degree)
    {
        var result = new byte[degree];
        result[^1] = 1;
        byte root = 1;
        for (var i = 0; i < degree; i++, root = Multiply(root, 2))
            for (var j = 0; j < degree; j++) result[j] = (byte)(Multiply(result[j], root) ^ (j + 1 < degree ? result[j + 1] : 0));
        return result;
    }

    private static byte[] Remainder(ReadOnlySpan<byte> data, byte[] generator)
    {
        var result = new byte[generator.Length];
        foreach (var value in data)
        {
            var factor = (byte)(value ^ result[0]);
            result.AsSpan(1).CopyTo(result);
            result[^1] = 0;
            for (var i = 0; i < result.Length; i++) result[i] ^= Multiply(generator[i], factor);
        }
        return result;
    }

    private static byte Multiply(byte a, byte b)
    {
        var result = 0;
        for (var i = 7; i >= 0; i--) result = (result << 1) ^ ((result >> 7) * 0x11D) ^ ((b >> i & 1) * a);
        return (byte)result;
    }

    private void Set(int x, int y, bool dark)
    {
        _dark[y * Size + x] = dark;
        _fixed[y * Size + x] = true;
    }

    private void DrawPatterns()
    {
        for (var i = 0; i < Size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        foreach (var (left, top) in new[] { (0, 0), (Size - 7, 0), (0, Size - 7) })
            for (var y = -1; y <= 7; y++)
                for (var x = -1; x <= 7; x++)
                {
                    if ((uint)(left + x) >= (uint)Size || (uint)(top + y) >= (uint)Size) continue;
                    var ring = Math.Max(Math.Abs(x - 3), Math.Abs(y - 3));
                    Set(left + x, top + y, ring is not (2 or 4));
                }
        var marks = Marks();
        foreach (var x in marks)
            foreach (var y in marks)
            {
                if ((x, y) == (6, 6) || (x, y) == (6, Size - 7) || (x, y) == (Size - 7, 6)) continue;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++) Set(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
        DrawFormat(0, 0);
        if (Version < 7) return;
        var rest = Version;
        for (var i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25;
        var bits = Version << 12 | rest;
        for (var i = 0; i < 18; i++)
        {
            var dark = (bits >> i & 1) != 0;
            Set(Size - 11 + i % 3, i / 3, dark);
            Set(i / 3, Size - 11 + i % 3, dark);
        }
    }

    private int[] Marks()
    {
        if (Version == 1) return [];
        var count = Version / 7 + 2;
        var step = (Version * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
        var places = new int[count];
        places[0] = 6;
        for (int i = count - 1, at = Size - 7; i > 0; i--, at -= step) places[i] = at;
        return places;
    }

    private void DrawFormat(int level, int mask)
    {
        var data = (level ^ 1) << 3 | mask; // the standard numbers the levels 1, 0, 3, 2
        var rest = data;
        for (var i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
        var bits = (data << 10 | rest) ^ 0x5412;
        for (var i = 0; i < 15; i++)
        {
            var dark = (bits >> i & 1) != 0;
            if (i < 6) Set(8, i, dark);
            else if (i < 8) Set(8, i + 1, dark);
            else if (i == 8) Set(7, 8, dark);
            else Set(14 - i, 8, dark);
            if (i < 8) Set(Size - 1 - i, 8, dark);
            else Set(8, Size - 15 + i, dark);
        }
        Set(8, Size - 8, true);
    }

    private void DrawData(byte[] data)
    {
        var at = 0;
        for (var right = Size - 1; right > 0; right -= 2)
        {
            if (right == 6) right = 5;
            for (var step = 0; step < Size; step++)
            {
                var y = (right + 1 & 2) == 0 ? Size - 1 - step : step;
                for (var x = right; x > right - 2; x--)
                {
                    if (_fixed[y * Size + x] || at >= data.Length * 8) continue;
                    _dark[y * Size + x] = (data[at >> 3] >> (7 - (at & 7)) & 1) != 0;
                    at++;
                }
            }
        }
    }

    /// <summary>Turns over modules in one of eight ways, the one that leaves the fewest shapes that could mislead a reader.</summary>
    private void Mask(int level)
    {
        int best = 0, least = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            Turn(mask);
            DrawFormat(level, mask);
            var penalty = Penalty();
            if (penalty < least) (best, least) = (mask, penalty);
            Turn(mask);
        }
        Turn(best);
        DrawFormat(level, best);
    }

    private void Turn(int mask)
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                if (_fixed[y * Size + x]) continue;
                _dark[y * Size + x] ^= mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                };
            }
    }

    private int Penalty()
    {
        var penalty = 0;
        for (var turned = 0; turned < 2; turned++)
            for (var line = 0; line < Size; line++)
            {
                int run = 0, seen = 0;
                var last = false;
                for (var i = 0; i < Size; i++)
                {
                    var dark = turned == 0 ? _dark[line * Size + i] : _dark[i * Size + line];
                    run = dark == last && i > 0 ? run + 1 : 1;
                    last = dark;
                    if (run == 5) penalty += 3;
                    else if (run > 5) penalty++;
                    seen = (seen << 1 | (dark ? 1 : 0)) & 0x7FF;
                    if (i >= 10 && seen is 0b10111010000 or 0b00001011101) penalty += 40; // looks like a corner of the code
                }
            }
        var count = 0;
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var dark = _dark[y * Size + x];
                if (dark) count++;
                if (x + 1 < Size && y + 1 < Size && dark == _dark[y * Size + x + 1] && dark == _dark[(y + 1) * Size + x] && dark == _dark[(y + 1) * Size + x + 1]) penalty += 3;
            }
        var total = Size * Size;
        return penalty + Math.Abs(count * 20 - total * 10) / total * 10;
    }

    /// <summary>Outlines of the dark areas, as corners in modules. One shape, not a tile per module, so no hairlines show between them on a screen.</summary>
    public List<List<(int X, int Y)>> Outlines()
    {
        // Edges run with the dark side on their right: 0 east, 1 south, 2 west, 3 north. One bit each in the corner they start from.
        var edges = new byte[(Size + 1) * (Size + 1)];
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                if (!this[x, y]) continue;
                if (!this[x, y - 1]) edges[y * (Size + 1) + x] |= 1;
                if (!this[x + 1, y]) edges[y * (Size + 1) + x + 1] |= 2;
                if (!this[x, y + 1]) edges[(y + 1) * (Size + 1) + x + 1] |= 4;
                if (!this[x - 1, y]) edges[(y + 1) * (Size + 1) + x] |= 8;
            }
        var outlines = new List<List<(int, int)>>();
        for (var start = 0; start < edges.Length; start++)
        {
            while ((edges[start] & 1) != 0)
            {
                var outline = new List<(int, int)>();
                int x = start % (Size + 1), y = start / (Size + 1), way = 0;
                do
                {
                    outline.Add((x, y));
                    do
                    {
                        edges[y * (Size + 1) + x] &= (byte)~(1 << way);
                        (x, y) = way switch { 0 => (x + 1, y), 1 => (x, y + 1), 2 => (x - 1, y), _ => (x, y - 1) };
                    }
                    while (Edges(x, y) is var here && (here & 1 << (way + 1) % 4) == 0 && (here & 1 << way) != 0);
                    var next = Edges(x, y);
                    way = (next & 1 << (way + 1) % 4) != 0 ? (way + 1) % 4 : (way + 3) % 4;
                }
                while ((Edges(x, y) & 1 << way) != 0);
                outlines.Add(outline);
            }
        }
        return outlines;

        int Edges(int x, int y) => edges[y * (Size + 1) + x];
    }
}
