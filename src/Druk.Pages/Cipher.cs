using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Druk.Pages;

/// <summary>Opens files locked with a password (ISO 32000-1, 7.6, and ISO 32000-2 for AES with 256 bits).</summary>
internal sealed class Cipher
{
    private enum Method { None, Rc4, Aes, Aes256 }

    private static ReadOnlySpan<byte> Padding =>
    [
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    ];

    private readonly byte[] _key;
    private readonly Method _texts, _streams;

    private Cipher(byte[] key, Method texts, Method streams, bool restricted, bool leavesMetadata)
    {
        (_key, _texts, _streams, Restricted, LeavesMetadata) = (key, texts, streams, restricted, leavesMetadata);
        // Each way of locking has keys of its own length, and a file may name one way and the revision of another.
        foreach (var method in (ReadOnlySpan<Method>)[texts, streams])
            if (method == Method.Aes && key.Length < 16 || method == Method.Aes256 && key.Length != 32) throw Damaged();
    }

    /// <summary>Whether it was opened as a reader, and readers were asked not to change the file or take it apart.</summary>
    public bool Restricted { get; }

    /// <summary>Whether the description of the file stays readable without the password.</summary>
    public bool LeavesMetadata { get; }

    /// <param name="about">The encryption dictionary with everything it refers to put in place.</param>
    /// <param name="id">The first part of the identifier of the file.</param>
    /// <param name="password">What the user knows, or nothing.</param>
    public static Cipher Make(Entries about, byte[] id, string? password)
    {
        if (!about["Filter"].Is("Standard")) throw new StoppedException(PagesRejection.UnknownEncryption, "The file is locked in a way that no password opens, such as with a certificate.");
        var (version, revision) = (about["V"].AsInteger ?? 0, about["R"].AsInteger ?? 0);
        var (texts, streams) = version switch
        {
            1 or 2 => (Method.Rc4, Method.Rc4),
            4 or 5 => (Named(about, "StrF"), Named(about, "StmF")),
            _ => throw new StoppedException(PagesRejection.UnknownEncryption, $"The file is locked in version {version} of the format, which is not described anywhere."),
        };
        byte[] owner = about["O"].AsText ?? [], user = about["U"].AsText ?? [];
        var allowed = (int)(about["P"].AsInteger ?? -1);
        var openMetadata = revision >= 4 && about["EncryptMetadata"] is { Kind: Kind.Bool, AsBool: false };
        try
        {
            if (revision is 5 or 6)
            {
                if (owner.Length < 48 || user.Length < 48 || about["OE"].AsText is not { Length: >= 32 } ownerKey || about["UE"].AsText is not { Length: >= 32 } userKey) throw Damaged();
                foreach (var word in Words(password, modern: true))
                {
                    if (Hash(word, user.AsSpan(32, 8), [], revision).AsSpan().SequenceEqual(user.AsSpan(0, 32)))
                        return new(Unlock(Hash(word, user.AsSpan(40, 8), [], revision), userKey), texts, streams, Forbids(allowed), openMetadata);
                    if (Hash(word, owner.AsSpan(32, 8), user.AsSpan(0, 48), revision).AsSpan().SequenceEqual(owner.AsSpan(0, 32)))
                        return new(Unlock(Hash(word, owner.AsSpan(40, 8), user.AsSpan(0, 48), revision), ownerKey), texts, streams, false, openMetadata);
                }
            }
            else if (revision is 2 or 3 or 4)
            {
                if (owner.Length < 32 || user.Length < 16) throw Damaged();
                var length = (int)Math.Clamp((version == 4 ? 128 : revision == 2 ? 40 : about["Length"].AsInteger ?? 40) / 8, 5, 16);
                foreach (var word in Words(password, modern: false))
                {
                    if (UserKey(word) is { } key) return new(key, texts, streams, Forbids(allowed), openMetadata);
                    // The word of the owner opens the word of the user.
                    var secret = Rounds(MD5.HashData(Padded(word)), revision == 2 ? 0 : 50, 16)[..length];
                    var opened = owner[..32];
                    for (var i = revision == 2 ? 0 : 19; i >= 0; i--) Rc4(Mixed(secret, i), opened);
                    if (UserKey(opened) is { } other) return new(other, texts, streams, false, openMetadata);
                }

                byte[]? UserKey(byte[] word)
                {
                    var bytes = new byte[72 + id.Length + (openMetadata ? 4 : 0)];
                    Padded(word).CopyTo(bytes, 0);
                    owner.AsSpan(0, 32).CopyTo(bytes.AsSpan(32));
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(64), allowed);
                    id.CopyTo(bytes, 68);
                    var used = 68 + id.Length;
                    if (openMetadata) bytes.AsSpan(used, 4).Fill(255);
                    var key = Rounds(MD5.HashData(bytes.AsSpan(0, used + (openMetadata ? 4 : 0))), revision == 2 ? 0 : 50, length)[..length];
                    var check = Padding.ToArray();
                    if (revision > 2)
                    {
                        check = MD5.HashData((byte[])[.. Padding, .. id]);
                        for (var i = 0; i < 20; i++) Rc4(Mixed(key, i), check);
                    }
                    else Rc4(key, check);
                    return check.AsSpan().SequenceEqual(user.AsSpan(0, Math.Min(check.Length, user.Length))) ? key : null;
                }
            }
            else throw new StoppedException(PagesRejection.UnknownEncryption, $"The file is locked in revision {revision} of the format, which Druk does not know.");
        }
        catch (PlatformNotSupportedException) // a browser has no MD5
        {
            throw new StoppedException(PagesRejection.UnknownEncryption, "This system lacks what it takes to open a locked file.");
        }
        if (texts == Method.None && streams == Method.None) return new([], texts, streams, Forbids(allowed), openMetadata); // only attached files are locked
        throw new StoppedException(PagesRejection.NeedsPassword, password is null ? "The file asks for a password." : "The password is not the right one.");
    }

    private static StoppedException Damaged() => new(PagesRejection.Damaged, "What the file says about its password is damaged.");

    private static Method Named(Entries about, string key)
    {
        if (about[key].AsName is not { } name || name == "Identity") return Method.None;
        var method = about["CF"].AsDictionary?[name].AsDictionary?["CFM"].AsName;
        return method switch
        {
            "V2" => Method.Rc4,
            "AESV2" => Method.Aes,
            "AESV3" => Method.Aes256,
            "None" or null => Method.None,
            _ => throw new StoppedException(PagesRejection.UnknownEncryption, $"The file is locked with {method}, which Druk does not know."),
        };
    }

    /// <summary>Bits 4 and 11 of the permissions: changing the file, and putting it together from pages.</summary>
    private static bool Forbids(int allowed) => (allowed & (1 << 3 | 1 << 10)) != (1 << 3 | 1 << 10);

    /// <summary>The bytes a password may stand for. Old files count letters in one byte; some programs did not care.</summary>
    private static IEnumerable<byte[]> Words(string? password, bool modern)
    {
        if (string.IsNullOrEmpty(password))
        {
            yield return [];
            yield break;
        }
        if (!modern)
        {
            yield return Encoding.Latin1.GetBytes(password);
            yield return Encoding.UTF8.GetBytes(password);
            yield break;
        }
        yield return Short(password);
        // As RFC 4013 wants it: characters that cannot be seen go, all spaces are one, and letters that look the same become the same.
        var letters = new StringBuilder(password.Length);
        foreach (var letter in password)
            if (letter is not ('\u00AD' or '\u034F' or '\u1806' or >= '\u180B' and <= '\u180D' or >= '\u200B' and <= '\u200D' or '\u2060' or >= '\uFE00' and <= '\uFE0F' or '\uFEFF'))
                letters.Append(char.GetUnicodeCategory(letter) == System.Globalization.UnicodeCategory.SpaceSeparator ? ' ' : letter);
        string plain;
        try
        {
            plain = letters.ToString().Normalize(NormalizationForm.FormKC);
        }
        catch (Exception problem) when (problem is ArgumentException or PlatformNotSupportedException)
        {
            yield break;
        }
        if (plain != password) yield return Short(plain);

        static byte[] Short(string word) => Encoding.UTF8.GetBytes(word) is var bytes && bytes.Length > 127 ? bytes[..127] : bytes;
    }

    private static byte[] Padded(byte[] word)
    {
        var bytes = new byte[32];
        var length = Math.Min(32, word.Length);
        word.AsSpan(0, length).CopyTo(bytes);
        Padding[..(32 - length)].CopyTo(bytes.AsSpan(length));
        return bytes;
    }

    private static byte[] Rounds(byte[] hash, int times, int length)
    {
        for (var i = 0; i < times; i++) hash = MD5.HashData(hash.AsSpan(0, length));
        return hash;
    }

    private static byte[] Mixed(byte[] key, int round) => [.. key.Select(value => (byte)(value ^ round))];

    /// <summary>Algorithm 2.B of ISO 32000-2, and for revision 5 the plain sum it replaced.</summary>
    private static byte[] Hash(byte[] word, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> user, long revision)
    {
        var key = SHA256.HashData((byte[])[.. word, .. salt, .. user]);
        if (revision == 5) return key;
        using var aes = Aes.Create();
        for (var round = 1; ; round++)
        {
            byte[] once = [.. word, .. key, .. user];
            var many = new byte[once.Length * 64];
            for (var i = 0; i < 64; i++) once.CopyTo(many, i * once.Length);
            aes.Key = key[..16];
            var locked = aes.EncryptCbc(many, key.AsSpan(16, 16), PaddingMode.None);
            var sum = 0;
            for (var i = 0; i < 16; i++) sum += locked[i];
            key = (sum % 3) switch { 0 => SHA256.HashData(locked), 1 => SHA384.HashData(locked), _ => SHA512.HashData(locked) };
            if (round >= 64 && locked[^1] <= round - 32) return key[..32];
        }
    }

    private static byte[] Unlock(byte[] key, byte[] locked)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(locked.AsSpan(0, 32), new byte[16], PaddingMode.None);
    }

    public byte[] Text(byte[] data, int number, int generation) => Open(_texts, data, number, generation);

    public byte[] Stream(ReadOnlySpan<byte> data, int number, int generation) => Open(_streams, data, number, generation);

    private byte[] Open(Method method, ReadOnlySpan<byte> data, int number, int generation)
    {
        if (method == Method.None) return data.ToArray();
        var key = _key;
        if (method != Method.Aes256)
        {
            var bytes = new byte[_key.Length + (method == Method.Aes ? 9 : 5)];
            _key.CopyTo(bytes, 0);
            var at = _key.Length;
            (bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3], bytes[at + 4]) = ((byte)number, (byte)(number >> 8), (byte)(number >> 16), (byte)generation, (byte)(generation >> 8));
            if (method == Method.Aes) "sAlT"u8.CopyTo(bytes.AsSpan(at + 5));
            key = MD5.HashData(bytes)[..Math.Min(16, _key.Length + 5)];
            if (method == Method.Rc4)
            {
                var plain = data.ToArray();
                Rc4(key, plain);
                return plain;
            }
        }
        if (data.Length < 32) return [];
        using var aes = Aes.Create();
        aes.Key = key;
        var whole = aes.DecryptCbc(data[16..(data.Length & ~15)], data[..16], PaddingMode.None);
        return whole[^1] is >= 1 and <= 16 and var filling ? whole[..^filling] : whole;
    }

    private static void Rc4(byte[] key, Span<byte> data)
    {
        Span<byte> state = stackalloc byte[256];
        for (var i = 0; i < 256; i++) state[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = j + state[i] + key[i % key.Length] & 255;
            (state[i], state[j]) = (state[j], state[i]);
        }
        for (int at = 0, i = 0, j = 0; at < data.Length; at++)
        {
            i = i + 1 & 255;
            j = j + state[i] & 255;
            (state[i], state[j]) = (state[j], state[i]);
            data[at] ^= state[state[i] + state[j] & 255];
        }
    }
}
