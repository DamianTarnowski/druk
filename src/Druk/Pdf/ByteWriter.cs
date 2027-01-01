using System.Text;
using Druk.Layout;

namespace Druk.Pdf;

/// <summary>A growing buffer that writes PDF syntax without making strings on the way.</summary>
internal sealed class ByteWriter(int capacity = 1024)
{
    private byte[] _buffer = new byte[Math.Max(capacity, 16)];

    public int Length { get; private set; }

    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, Length);

    public byte[] ToArray() => Written.ToArray();

    public void Clear() => Length = 0;

    public Span<byte> Take(int count)
    {
        if (count > Array.MaxLength - Length) throw new RefusedException(DocumentRejection.TooLarge, "The file would be over 2 GB.");
        if (_buffer.Length - Length < count) Array.Resize(ref _buffer, (int)Math.Min(Array.MaxLength, Math.Max(_buffer.Length * 2L, (long)Length + count)));
        var span = _buffer.AsSpan(Length, count);
        Length += count;
        return span;
    }

    public ByteWriter Byte(byte value)
    {
        Take(1)[0] = value;
        return this;
    }

    public ByteWriter Bytes(ReadOnlySpan<byte> value)
    {
        value.CopyTo(Take(value.Length));
        return this;
    }

    /// <summary>Text whose characters all fit in one byte: names, keywords and escaped strings.</summary>
    public ByteWriter Text(string value)
    {
        Encoding.Latin1.GetBytes(value, Take(value.Length));
        return this;
    }

    public ByteWriter Int(long value)
    {
        Span<byte> digits = stackalloc byte[20];
        value.TryFormat(digits, out var count, default, System.Globalization.CultureInfo.InvariantCulture);
        return Bytes(digits[..count]);
    }

    /// <summary>A number with at most <paramref name="decimals"/> places and no needless zeros.</summary>
    public ByteWriter Number(double value, int decimals = 2)
    {
        RefusedException.Check(value, "A number in the file", -1e12, 1e12); // sizes are checked where they come in; this is for what they add up to
        var scale = decimals switch { 0 => 1, 1 => 10, 2 => 100, 3 => 1000, _ => 10_000 };
        var scaled = (long)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        if (scaled < 0)
        {
            Byte((byte)'-');
            scaled = -scaled;
        }
        var (whole, part) = Math.DivRem(scaled, scale);
        if (whole > 0 || part == 0) Int(whole);
        if (part == 0) return this;
        Byte((byte)'.');
        for (var unit = scale / 10; part > 0; unit /= 10)
        {
            Byte((byte)('0' + part / unit));
            part %= unit;
        }
        return this;
    }

    public ByteWriter Hex(ushort value)
    {
        var span = Take(4);
        for (var i = 3; i >= 0; i--, value >>= 4) span[i] = (byte)"0123456789ABCDEF"[value & 15];
        return this;
    }

    public ByteWriter U16(int value) => Byte((byte)(value >> 8)).Byte((byte)value);

    public ByteWriter U32(uint value) => U16((int)(value >> 16)).U16((int)(value & 0xFFFF));
}
