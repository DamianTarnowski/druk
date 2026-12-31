namespace Druk.Images;

/// <summary>A picture file cannot be used; becomes a refusal before it leaves the library.</summary>
internal sealed class DamagedPictureException(string message) : Exception(message);

/// <summary>A picture as it goes into the file.</summary>
/// <param name="Dictionary">Size, depth, filter: everything but the colours, the profile and the mask.</param>
/// <param name="Bytes">Compressed samples.</param>
/// <param name="Channels">1 or 3.</param>
/// <param name="Palette">Red, green and blue of each entry when samples are numbers of colours.</param>
/// <param name="Profile">ICC profile when the colours are not sRGB.</param>
/// <param name="MaskDictionary">The same as <paramref name="Dictionary"/>, for opacity.</param>
/// <param name="Mask">Compressed opacity.</param>
/// <param name="Depth">Bits of a sample.</param>
internal sealed record PictureData(string Dictionary, byte[] Bytes, int Channels, byte[]? Palette = null, byte[]? Profile = null, string? MaskDictionary = null, byte[]? Mask = null, int Depth = 8);

internal static class IccHeader
{
    /// <summary>The profile, if it is one that PDF allows for this kind of picture. Otherwise the picture is taken as sRGB, as programs do that ignore profiles.</summary>
    public static byte[]? Accept(byte[] profile, int channels)
    {
        if (profile.Length < 132 || U32(0) != profile.Length) return null;
        var space = profile.AsSpan(16, 4);
        var kind = profile.AsSpan(12, 4);
        var fits = channels == 3 ? space.SequenceEqual("RGB "u8) : space.SequenceEqual("GRAY"u8);
        var known = kind.SequenceEqual("mntr"u8) || kind.SequenceEqual("scnr"u8) || kind.SequenceEqual("prtr"u8) || kind.SequenceEqual("spac"u8);
        if (!fits || !known || profile[8] is < 2 or > 4 || !profile.AsSpan(36, 4).SequenceEqual("acsp"u8)) return null;
        var tags = U32(128);
        if (tags == 0 || tags > (profile.Length - 132) / 12) return null;
        for (var i = 0; i < tags; i++) if (U32(132 + 12 * i + 4) + (ulong)U32(132 + 12 * i + 8) > (ulong)profile.Length) return null;
        return profile;

        uint U32(int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(profile.AsSpan(at));
    }
}
