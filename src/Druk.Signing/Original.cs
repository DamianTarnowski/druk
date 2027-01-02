using System.IO.Compression;
using System.Security.Cryptography;
using Druk.Pdf;

namespace Druk.Signing;

/// <summary>
/// The file as it comes: the objects of a PDF that Druk wrote or this package signed, found through its cross-reference streams (ISO 32000-1, 7.5.8). Only
/// what is asked for is unpacked, and all of it together has a bound, because a small file can say that it is a very large one.
/// </summary>
internal sealed class Original
{
    private const int MostRead = 256 << 20, MostParts = 10_000, MostObjects = 8_388_607; // the last is what PDF itself allows

    /// <summary>Rows of one table for objects whose numbers follow one another.</summary>
    private readonly record struct Part(int First, int Count, byte[] Rows, int Start, int Kind, int Place, int Index);

    private readonly ReadOnlyMemory<byte> _file;
    private readonly List<Part> _parts = []; // from the newest
    private readonly Dictionary<int, (byte[] Data, int Count, int First)> _holders = [];
    private int _left = MostRead;

    public Original(ReadOnlyMemory<byte> file, string? password)
    {
        _file = file;
        if (!file.Span.StartsWith("%PDF-"u8)) throw NotSignedException.Damaged("it is not a PDF or its beginning is missing");
        var tail = file.Span[Math.Max(0, file.Length - 1024)..];
        var mark = tail.LastIndexOf("startxref"u8);
        if (mark < 0) throw NotSignedException.Damaged("its end is missing");
        tail = tail[(mark + 9)..];
        Start = Values.Int(tail[Values.Skip(tail, 0)..], out _) ?? throw NotSignedException.Damaged("it does not say where its table is");
        Trailer = Tables();
        if (Trailer["Encrypt"] is { } encryption) Encryption = Unlock(encryption, password);
        else if (password is not null) throw new NotSignedException(SigningRejection.WrongPassword, "The file has no password, but one was given.");
    }

    /// <summary>Counts what is read, because many entries may lead to one place.</summary>
    private void Spend(int bytes)
    {
        if ((_left -= bytes) < 0) throw NotSignedException.Unknown("it holds more to go through than any document of Druk");
    }

    /// <summary>Where its last table is.</summary>
    public int Start { get; }

    /// <summary>What the last table says about the file.</summary>
    public Entries Trailer { get; }

    /// <summary>The first number that no object has.</summary>
    public int Free { get; private set; }

    public Encryption? Encryption { get; }

    private Entries Tables()
    {
        Entries? newest = null;
        var seen = new HashSet<int>();
        for (int? next = Start; next is { } at;)
        {
            if (!seen.Add(at)) throw NotSignedException.Damaged("its tables point to one another in a circle");
            if (at < _file.Length && _file.Span[at..].StartsWith("xref"u8)) throw NotSignedException.Unknown("it has a table in the old form, which Druk does not write");
            var (about, start, length) = StreamAt(at, null);
            if (!about.Is("Type", "/XRef")) throw NotSignedException.Damaged("there is something else where its table should be");
            newest ??= about;
            Read(about, Unpack(about, _file.Slice(start, length)));
            next = about["Prev"] is null ? null : about.Int("Prev");
        }
        return newest!;
    }

    private void Read(Entries about, byte[] rows)
    {
        var widths = Values.List(about["W"] ?? throw NotSignedException.Damaged("its table has no columns"), 3).ConvertAll(width => Values.Int(width.Span, out _) is { } number and <= 8 ? number : throw NotSignedException.Damaged("the columns of its table make no sense"));
        if (widths.Count != 3 || widths[1] == 0) throw NotSignedException.Damaged("the columns of its table make no sense");
        var size = about.Int("Size");
        var index = about["Index"] is { } given ? Values.List(given, 2 * MostParts).ConvertAll(one => Values.Int(one.Span, out _) ?? throw NotSignedException.Damaged("its table is broken")) : [0, size];
        var at = 0;
        Free = Math.Max(Free, size);
        for (var i = 0; i + 1 < index.Count; i += 2)
        {
            var (first, count) = (index[i], index[i + 1]);
            var length = (long)count * widths.Sum();
            if (length > rows.Length - at || (long)first + count > MostObjects || _parts.Count == MostParts) throw NotSignedException.Damaged("its table is cut off or too long");
            _parts.Add(new(first, count, rows, at, widths[0], widths[1], widths[2]));
            at += (int)length;
            Free = Math.Max(Free, first + count);
        }
        if (Free > MostObjects - 100) throw NotSignedException.Damaged("it has more objects than a PDF can");
    }

    private (int Kind, int Place, int Index) Find(int number)
    {
        foreach (var part in _parts)
        {
            if (number < part.First || number - part.First >= part.Count) continue;
            var row = part.Rows.AsSpan(part.Start + (number - part.First) * (part.Kind + part.Place + part.Index));
            return (part.Kind == 0 ? 1 : Column(row[..part.Kind]), Column(row.Slice(part.Kind, part.Place)), Column(row.Slice(part.Kind + part.Place, part.Index)));
        }
        throw NotSignedException.Damaged($"object {number} is missing");

        static int Column(ReadOnlySpan<byte> bytes)
        {
            long value = 0;
            foreach (var one in bytes) value = Math.Min(int.MaxValue, value << 8 | one);
            return (int)value;
        }
    }

    /// <summary>The value of an object that is no stream.</summary>
    public ReadOnlyMemory<byte> Object(int number)
    {
        var (kind, place, index) = Find(number);
        if (kind == 1)
        {
            var at = Head(place, number);
            var end = Values.End(_file.Span, at);
            Spend(end - at);
            return _file[at..end];
        }
        if (kind != 2) throw NotSignedException.Damaged($"object {number} is missing");
        if (!_holders.TryGetValue(place, out var holder))
        {
            if (Find(place) is not (1, var start, _)) throw NotSignedException.Damaged($"the objects in {place} are missing");
            var (about, from, length) = StreamAt(start, place);
            _holders[place] = holder = (Plain(place, about, from, length), about.Int("N"), about.Int("First"));
        }
        var (all, count, first) = holder;
        if (index >= count || first > all.Length) throw NotSignedException.Damaged($"object {number} is missing");
        ReadOnlySpan<byte> heads = all.AsSpan(0, first);
        for (var i = 0; ; i++)
        {
            var (own, offset) = (Next(ref heads), Next(ref heads));
            if (i < index) continue;
            if (own != number || offset > all.Length - first) throw NotSignedException.Damaged($"object {number} is missing");
            var at = Values.Skip(all, first + offset);
            var end = Values.End(all, at);
            Spend(end - at + first);
            return all.AsMemory(at..end);
        }

        static int Next(ref ReadOnlySpan<byte> text)
        {
            text = text[Values.Skip(text, 0)..];
            var number = Values.Int(text, out var end) ?? throw NotSignedException.Damaged("a list of objects is broken");
            text = text[end..];
            return number;
        }
    }

    /// <summary>What is in a stream.</summary>
    public byte[] Data(int number)
    {
        if (Find(number) is not (1, var start, _)) throw NotSignedException.Damaged($"object {number} is missing");
        var (about, from, length) = StreamAt(start, number);
        return Plain(number, about, from, length);
    }

    private byte[] Plain(int number, Entries about, int from, int length)
    {
        var data = _file.Slice(from, length);
        Spend(length);
        try
        {
            if (Encryption is not null) data = Encryption.Decrypt(data.Span);
        }
        catch (CryptographicException)
        {
            throw NotSignedException.Damaged($"object {number} cannot be deciphered");
        }
        return Unpack(about, data);
    }

    /// <summary>The value itself, or what it points to.</summary>
    public ReadOnlyMemory<byte> Resolve(ReadOnlyMemory<byte> value) => Values.Reference(value) is { } number ? Object(number) : value;

    /// <summary>Goes past the head of an object, such as <c>12 0 obj</c>.</summary>
    private int Head(int at, int? number)
    {
        var text = _file.Span;
        if (at >= text.Length || Values.Int(text[at..], out var end) is not { } own || number is not null && own != number) throw Missing();
        at = Values.Skip(text, at + end);
        if (Values.Int(text[at..], out end) is not 0) throw Missing();
        at = Values.Skip(text, at + end);
        return text[at..].StartsWith("obj"u8) ? Values.Skip(text, at + 3) : throw Missing();

        NotSignedException Missing() => NotSignedException.Damaged(number is null ? "its table is not where it should be" : $"object {number} is not where it should be");
    }

    private (Entries About, int Start, int Length) StreamAt(int place, int? number)
    {
        var at = Head(place, number);
        var about = Entries.Read(_file[at..], out var end);
        at = Values.Skip(_file.Span, at + end);
        if (!_file.Span[at..].StartsWith("stream"u8)) throw NotSignedException.Damaged("the data of an object is missing");
        at += 6;
        if (at < _file.Length && _file.Span[at] == '\r') at++;
        if (at < _file.Length && _file.Span[at] == '\n') at++;
        var length = about.Int("Length");
        return length <= _file.Length - at ? (about, at, length) : throw NotSignedException.Damaged("the data of an object is cut off");
    }

    private byte[] Unpack(Entries about, ReadOnlyMemory<byte> data)
    {
        byte[] plain;
        if (about["Filter"] is null)
        {
            Spend(data.Length);
            plain = data.ToArray();
        }
        else if (!about.Is("Filter", "/FlateDecode")) throw NotSignedException.Unknown("its objects are packed in a way Druk does not use");
        else
        {
            using var all = new MemoryStream();
            try
            {
                using var stream = new ZLibStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
                var piece = new byte[32_768];
                for (int count; (count = stream.Read(piece)) > 0;)
                {
                    Spend(count);
                    all.Write(piece, 0, count);
                }
            }
            catch (InvalidDataException)
            {
                throw NotSignedException.Damaged("its objects cannot be unpacked");
            }
            plain = all.ToArray();
        }
        if (about["DecodeParms"] is not { } parameters) return plain;
        // Each row as its difference from the one above.
        var how = Entries.Read(parameters, out _);
        if (how["Predictor"] is null || how.Is("Predictor", "1")) return plain;
        var width = how.Int("Columns");
        if (!how.Is("Predictor", "12") || width is 0 or > 100 || plain.Length % (width + 1) != 0) throw NotSignedException.Unknown("its table is packed in a way Druk does not use");
        var rows = new byte[plain.Length / (width + 1) * width];
        for (var row = 0; row * width < rows.Length; row++)
        {
            var kind = plain[row * (width + 1)];
            if (kind is not (0 or 2)) throw NotSignedException.Unknown("its table is packed in a way Druk does not use");
            for (var i = 0; i < width; i++) rows[row * width + i] = (byte)(plain[row * (width + 1) + 1 + i] + (kind == 2 && row > 0 ? rows[(row - 1) * width + i] : 0));
        }
        return rows;
    }

    private Encryption Unlock(ReadOnlyMemory<byte> value, string? password)
    {
        if (password is null) throw new NotSignedException(SigningRejection.WrongPassword, $"The file has a password. Say it in {nameof(SignatureOptions)}.{nameof(SignatureOptions.Password)}.");
        var about = Entries.Read(Resolve(value), out _);
        if (!about.Is("Filter", "/Standard") || !about.Is("V", "5") || !about.Is("R", "6")) throw NotSignedException.Unknown("it is encrypted in a way Druk does not use");
        var (check, key) = (Bytes("U", 48), Bytes("UE", 32));
        return (Encryption.Refuses(password) is null ? Encryption.Open(password, check, key) : null) ?? throw new NotSignedException(SigningRejection.WrongPassword, "The password does not open the file.");

        byte[] Bytes(string name, int length)
        {
            var text = about[name] is { Length: > 2 } known && known.Span[0] == '<' ? known.Span[1..^1] : default;
            var bytes = new byte[length];
            return text.Length == 2 * length && Convert.FromHexString(text, bytes, out _, out _) == System.Buffers.OperationStatus.Done ? bytes : throw NotSignedException.Damaged($"/{name} of its encryption is broken");
        }
    }
}
