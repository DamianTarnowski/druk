using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Druk.Pdf;

/// <summary>
/// AES-256 as in ISO 32000-2, 7.6.4: revision 6 of the standard security handler. The standard asks for random numbers in several places. Here they are made from
/// the password and all that the file holds, so the same document gives the same file. They tell nobody anything: to make one takes the password.
/// </summary>
internal sealed class Encryption
{
    public const int LongestPassword = 127; // in UTF-8; readers look at no more

    private const int Everything = -4; // all that a reader may allow is allowed

    private readonly byte[] _key;

    /// <param name="password">The password, checked.</param>
    /// <param name="seed">A hash of what the file holds.</param>
    public Encryption(string password, byte[] seed)
    {
        var secret = Encoding.UTF8.GetBytes(password);
        // Whoever knows all that is in the file, and wants the password, has no quicker way through this than through what the standard itself puts in the file.
        _key = HMACSHA256.HashData(Hash(secret, seed.AsSpan(0, 8), []), seed);
        var salts = HMACSHA256.HashData(_key, "salts"u8);
        var user = Entry(secret, salts.AsSpan(0, 16), []);
        var owner = Entry(secret, salts.AsSpan(16, 16), user.Check);
        Span<byte> permissions = stackalloc byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(permissions, Everything);
        permissions[4..8].Fill(0xFF);
        "Tadb"u8.CopyTo(permissions[8..]);
        HMACSHA256.HashData(_key, "end"u8).AsSpan(0, 4).CopyTo(permissions[12..]);
        using var aes = Aes.Create();
        aes.Key = _key;
        Dictionary = $"<</Filter /Standard /V 5 /R 6 /Length 256 /P {Everything} /U {Hex(user.Check)} /UE {Hex(user.Key)} /O {Hex(owner.Check)} /OE {Hex(owner.Key)}" +
            $" /Perms {Hex(aes.EncryptEcb(permissions, PaddingMode.None))} /CF <</StdCF <</CFM /AESV3 /AuthEvent /DocOpen /Length 32>>>> /StmF /StdCF /StrF /StdCF>>";
    }

    private Encryption(byte[] key) => (_key, Dictionary) = (key, "");

    /// <summary>The encryption of a file made before, or nothing when this is not its password.</summary>
    /// <param name="password">The password, checked.</param>
    /// <param name="check">Its /U, of 48 bytes.</param>
    /// <param name="key">Its /UE, of 32 bytes.</param>
    public static Encryption? Open(string password, byte[] check, byte[] key)
    {
        var secret = Encoding.UTF8.GetBytes(password);
        if (!Hash(secret, check.AsSpan(32, 8), []).AsSpan().SequenceEqual(check.AsSpan(0, 32))) return null;
        using var aes = Aes.Create();
        aes.Key = Hash(secret, check.AsSpan(40, 8), []);
        return new(aes.DecryptCbc(key, new byte[16], PaddingMode.None));
    }

    /// <summary>What the file says about it, itself not encrypted.</summary>
    public string Dictionary { get; }

    /// <summary>The data of one stream, with the first block for the cipher in front.</summary>
    public byte[] Encrypt(int number, ReadOnlySpan<byte> data)
    {
        // Equal streams under different numbers must not look equal.
        using var first = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, _key);
        Span<byte> name = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(name, number);
        first.AppendData(name);
        first.AppendData(data);
        using var aes = Aes.Create();
        aes.Key = _key;
        var all = new byte[16 + aes.GetCiphertextLengthCbc(data.Length)];
        first.GetHashAndReset().AsSpan(0, 16).CopyTo(all);
        aes.EncryptCbc(data, all.AsSpan(0, 16), all.AsSpan(16));
        return all;
    }

    /// <summary>The data of one stream as it was before. Throws a <see cref="CryptographicException"/> when it is damaged.</summary>
    public byte[] Decrypt(ReadOnlySpan<byte> data)
    {
        if (data.Length < 32 || data.Length % 16 != 0) throw new CryptographicException("The length is not one that this encryption gives.");
        using var aes = Aes.Create();
        aes.Key = _key;
        return aes.DecryptCbc(data[16..], data[..16]);
    }

    /// <summary>What lets a reader check a password (/U or /O) and then unwrap the key with it (/UE or /OE).</summary>
    private (byte[] Check, byte[] Key) Entry(byte[] secret, ReadOnlySpan<byte> salts, byte[] user)
    {
        using var aes = Aes.Create();
        aes.Key = Hash(secret, salts[8..], user);
        return ([.. Hash(secret, salts[..8], user), .. salts], aes.EncryptCbc(_key, new byte[16], PaddingMode.None));
    }

    /// <summary>Algorithm 2.B of the standard, slow on purpose.</summary>
    private static byte[] Hash(byte[] secret, ReadOnlySpan<byte> salt, byte[] user)
    {
        byte[] hash = SHA256.HashData([.. secret, .. salt, .. user]);
        for (int round = 1; ; round++)
        {
            byte[] once = [.. secret, .. hash, .. user];
            var many = new byte[once.Length * 64];
            for (var i = 0; i < 64; i++) once.CopyTo(many, i * once.Length);
            using var aes = Aes.Create();
            aes.Key = hash[..16];
            var mixed = aes.EncryptCbc(many, hash.AsSpan(16, 16), PaddingMode.None);
            var sum = 0;
            foreach (var value in mixed.AsSpan(0, 16)) sum += value; // the first 16 bytes as one number, divided by 3, leave the same as their sum
            hash = (sum % 3) switch { 0 => SHA256.HashData(mixed), 1 => SHA384.HashData(mixed), _ => SHA512.HashData(mixed) };
            if (round >= 64 && mixed[^1] <= round - 32) return hash[..32];
        }
    }

    private static string Hex(byte[] value) => $"<{Convert.ToHexString(value)}>";

    /// <summary>
    /// Why a password will not do, or nothing. Before it is used, a reader turns look-alikes into one another (SASLprep, RFC 4013), and not every reader does. So only
    /// characters are taken that this leaves as they are, and that people type.
    /// </summary>
    public static string? Refuses(string password)
    {
        if (password.Length == 0) return "The password is empty.";
        foreach (var rune in password.EnumerateRunes()) if (!IsPlain(rune.Value)) return "The password has a character that not every program reads alike. Use letters, digits and the marks of a keyboard.";
        return Encoding.UTF8.GetByteCount(password) > LongestPassword ? $"The password is too long. It may have {LongestPassword} bytes in UTF-8, which is as many letters without accents." : null;
    }

    /// <summary>Whether everybody reads it alike (RFC 4013). Only letters of Unicode 3.2 are, which that standard is about.</summary>
    private static bool IsPlain(int ch) => ch switch
    {
        >= 0x20 and <= 0x7E => true,
        0xA8 or 0xAA or 0xAD or 0xAF or >= 0xB2 and <= 0xB5 or >= 0xB8 and <= 0xBA or >= 0xBC and <= 0xBE => false,
        >= 0xA1 and <= 0x131 or >= 0x134 and <= 0x13E or >= 0x141 and <= 0x148 or >= 0x14A and <= 0x17E or >= 0x180 and <= 0x1C3 or >= 0x1CD and <= 0x1F0 or >= 0x1F4 and <= 0x220 or >= 0x222 and <= 0x233 => true,
        0x386 or >= 0x388 and <= 0x38A or 0x38C or >= 0x38E and <= 0x3A1 or >= 0x3A3 and <= 0x3CE => true, // Greek
        >= 0x400 and <= 0x481 or >= 0x48A and <= 0x4CE or >= 0x4D0 and <= 0x4F5 or 0x4F8 or 0x4F9 or >= 0x500 and <= 0x50F => true, // Cyrillic
        0x20AC => true, // the euro
        >= 0x3041 and <= 0x3096 or >= 0x30A1 and <= 0x30FA or 0x30FC or >= 0x4E00 and <= 0x9FA5 or >= 0xAC00 and <= 0xD7A3 => true, // Japanese, Chinese, Korean
        _ => false,
    };
}
