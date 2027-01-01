using System.Buffers.Binary;

namespace Druk.Typography;

/// <summary>A font file turned out to be damaged after it was accepted; becomes a refusal before it leaves the library.</summary>
internal sealed class DamagedFontException(string message) : Exception(message);

/// <summary>Part of a font file. Reading past its end is reported as damage, whatever the offsets in the file claim.</summary>
internal readonly struct FontTable(byte[] file, int start, int length)
{
    public int Length => length;

    public bool Exists => length > 0;

    public ReadOnlySpan<byte> Bytes => file.AsSpan(start, length);

    public byte U8(int at) => Slice(at, 1)[0];

    public ushort U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(Slice(at, 2));

    public short S16(int at) => BinaryPrimitives.ReadInt16BigEndian(Slice(at, 2));

    public uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(Slice(at, 4));

    /// <summary>An offset or a count that has to fit in the table.</summary>
    public int Size(int at)
    {
        var value = U32(at);
        return value <= (uint)length ? (int)value : throw Damaged();
    }

    public ReadOnlySpan<byte> Slice(int at, int count) => at >= 0 && count >= 0 && at <= length - count ? file.AsSpan(start + at, count) : throw Damaged();

    public FontTable From(int at) => at >= 0 && at <= length ? new(file, start + at, length - at) : throw Damaged();

    public FontTable Part(int at, int count) => at >= 0 && count >= 0 && at <= length - count ? new(file, start + at, count) : throw Damaged();

    private static DamagedFontException Damaged() => new("The font points outside its own tables.");
}
