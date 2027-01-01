using System.Security.Cryptography;
using System.Text;

namespace Druk.Pdf;

/// <summary>
/// The file itself: numbered objects, packed into object streams, and the cross-reference stream at the end (ISO 32000-1, 7.5). It holds no clock and no
/// random numbers; the identifier of the file comes from its contents.
/// </summary>
/// <param name="password">What opens the file, or nothing.</param>
internal sealed class PdfFile(string? password = null)
{
    private const int ObjectsPerStream = 128;

    private readonly ByteWriter _output = new ByteWriter(64 * 1024).Text("%PDF-1.7\n%âãÏÓ\n");
    private readonly List<(byte Kind, int Place, int Index)> _entries = [(0, 0, 65_535)];
    private readonly List<(int Number, byte[] Body)> _waiting = [];

    // Streams wait to be encrypted, because the key comes from all of them.
    private readonly List<(int Number, string Dictionary, byte[] Data)> _open = [];

    public bool IsProtected => password is not null;

    /// <summary>How long the file is so far, without the last few objects, which wait to be packed.</summary>
    public int Length => _output.Length;

    public int Reserve()
    {
        _entries.Add(default);
        return _entries.Count - 1;
    }

    public void Set(int number, string body) => Set(number, Encoding.Latin1.GetBytes(body));

    public void Set(int number, byte[] body)
    {
        _waiting.Add((number, body));
        if (_waiting.Count == ObjectsPerStream) Pack();
    }

    public int Add(string body)
    {
        var number = Reserve();
        Set(number, body);
        return number;
    }

    /// <summary>A stream. <paramref name="dictionary"/> holds everything but the length and, when the data is packed here, the filter.</summary>
    public void SetStream(int number, string dictionary, ReadOnlySpan<byte> data, bool pack = true)
    {
        if (pack)
        {
            var packed = Deflate.Zlib(data);
            if (packed.Length < data.Length)
            {
                data = packed;
                dictionary += " /Filter /FlateDecode";
            }
        }
        if (IsProtected) _open.Add((number, dictionary, data.ToArray()));
        else Write(number, dictionary, data);
    }

    private void Write(int number, string dictionary, ReadOnlySpan<byte> data)
    {
        _entries[number] = (1, _output.Length, 0);
        _output.Int(number).Text(" 0 obj\n<<").Text(dictionary).Text(" /Length ").Int(data.Length).Text(">>\nstream\n").Bytes(data).Text("\nendstream\nendobj\n");
    }

    public int AddStream(string dictionary, ReadOnlySpan<byte> data, bool pack = true)
    {
        var number = Reserve();
        SetStream(number, dictionary, data, pack);
        return number;
    }

    private void Pack()
    {
        if (_waiting.Count == 0) return;
        var index = new StringBuilder();
        var bodies = new ByteWriter(4096);
        var stream = Reserve();
        for (var i = 0; i < _waiting.Count; i++)
        {
            var (number, body) = _waiting[i];
            index.Append(number).Append(' ').Append(bodies.Length).Append(' ');
            bodies.Bytes(body).Byte((byte)'\n');
            _entries[number] = (2, stream, i);
        }
        byte[] all = [.. Encoding.Latin1.GetBytes(index.ToString()), .. bodies.Written];
        SetStream(stream, $"/Type /ObjStm /N {_waiting.Count} /First {index.Length}", all);
        _waiting.Clear();
    }

    /// <param name="root">The document catalogue.</param>
    /// <param name="info">The information dictionary.</param>
    public byte[] Finish(int root, int info)
    {
        Pack();
        var encryption = IsProtected ? $" /Encrypt {Protect(password!)} 0 R" : "";
        var id = Convert.ToHexString(SHA256.HashData(_output.Written).AsSpan(0, 16));
        var self = Reserve();
        var start = _output.Length;
        _entries[self] = (1, start, 0);
        var rows = new ByteWriter(_entries.Count * 8);
        Span<byte> above = stackalloc byte[7], row = stackalloc byte[7];
        above.Clear();
        foreach (var (kind, place, index) in _entries)
        {
            row[0] = kind;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(row[1..], place);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(row[5..], (ushort)index);
            rows.Byte(2); // each row as its difference from the one above, which packs far better
            for (var i = 0; i < 7; i++) rows.Byte((byte)(row[i] - above[i]));
            row.CopyTo(above);
        }
        Write(self, $"/Type /XRef /Size {_entries.Count} /W [1 4 2] /Root {root} 0 R /Info {info} 0 R /ID [<{id}> <{id}>]{encryption}" +
            " /DecodeParms <</Predictor 12 /Columns 7>> /Filter /FlateDecode", Deflate.Zlib(rows.Written));
        _output.Text("startxref\n").Int(start).Text("\n%%EOF\n");
        return _output.ToArray();
    }

    /// <summary>Writes all streams encrypted, and the only object that has to stand on its own: the one that says how.</summary>
    private int Protect(string password)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (_, dictionary, data) in _open)
        {
            hash.AppendData(SHA256.HashData(Encoding.Latin1.GetBytes(dictionary)));
            hash.AppendData(SHA256.HashData(data));
        }
        var encryption = new Encryption(password, hash.GetHashAndReset());
        foreach (var (number, dictionary, data) in _open) Write(number, dictionary, encryption.Encrypt(number, data));
        var self = Reserve();
        _entries[self] = (1, _output.Length, 0);
        _output.Int(self).Text(" 0 obj\n").Text(encryption.Dictionary).Text("\nendobj\n");
        return self;
    }

    /// <summary>A text string for people to read, in UTF-16 when it needs more than ASCII.</summary>
    public static string TextString(string value)
    {
        var plain = true;
        foreach (var ch in value) plain &= ch is >= ' ' and <= '~';
        if (plain) return Literal(value);
        Fits(2 + 2 * (long)value.Length, value);
        return "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";
    }

    /// <summary>A string of bytes in parentheses.</summary>
    public static string Literal(string ascii)
    {
        Fits(ascii.Length, ascii);
        var text = new StringBuilder(ascii.Length + 2).Append('(');
        foreach (var ch in ascii)
        {
            if (ch is '(' or ')' or '\\') text.Append('\\');
            text.Append(ch);
        }
        return text.Append(')').ToString();
    }

    /// <summary>PDF/A allows no string of more bytes.</summary>
    private static void Fits(long bytes, string value)
    {
        if (bytes > 32_767) throw new Layout.RefusedException(DocumentRejection.TooLarge, $"A title, an address or the like has {value.Length} characters, more than a PDF can hold in one place: '{value[..40]}...'.");
    }

    public static string Number(double value, int decimals = 2) => Encoding.ASCII.GetString(new ByteWriter(24).Number(value, decimals).Written);
}
