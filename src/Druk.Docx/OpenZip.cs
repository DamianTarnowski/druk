using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Druk.Images;
using Druk.Pdf;

namespace Druk.Docx;

/// <summary>The file is not what it should be. Whoever opened it hears why.</summary>
internal sealed class UnreadableException(WordRejection reason, string message) : Exception(message)
{
    public WordRejection Reason => reason;
}

/// <summary>
/// The files in a ZIP archive that somebody else has made (APPNOTE.TXT 6.3). What nobody changes is copied as it is, packed, so that it stays the same byte by byte and
/// nothing has to be unpacked for it.
/// </summary>
internal sealed class OpenZip
{
    private const uint LocalHeader = 0x04034B50, Listed = 0x02014B50, Ending = 0x06054B50, Ending64 = 0x06064B50, Locator64 = 0x07064B50;
    private const int Unicode = 0x0800, SizesBehind = 0x0008, MostFiles = 20_000, MostUnpacked = 200_000_000;

    /// <summary>One file in it.</summary>
    /// <param name="Name">Its name, without a slash in front.</param>
    /// <param name="Written">The name as it stands there.</param>
    /// <param name="Flags">What its bits say.</param>
    /// <param name="Method">How it is packed: 0 for not at all, 8 for Deflate.</param>
    /// <param name="Time">When it was changed, as it stands there.</param>
    /// <param name="Check">The CRC-32 of what is in it.</param>
    /// <param name="Size">How long that is.</param>
    /// <param name="From">Where the packed bytes begin.</param>
    /// <param name="Packed">How many there are.</param>
    public sealed record File(string Name, ReadOnlyMemory<byte> Written, int Flags, int Method, uint Time, uint Check, long Size, int From, int Packed);

    private readonly ReadOnlyMemory<byte> _bytes;
    private readonly Dictionary<string, File> _named = new(StringComparer.OrdinalIgnoreCase); // names of parts are the same whatever the case of their letters

    private readonly HashSet<File> _read = new(ReferenceEqualityComparer.Instance);
    private long _unpacked;

    public OpenZip(ReadOnlyMemory<byte> bytes)
    {
        _bytes = bytes;
        var span = bytes.Span;
        if (span.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]))
            throw new UnreadableException(WordRejection.LockedOrOld, "The file is locked with a password, or it is one of the old kind (.doc). Save it in Word as .docx without a password.");
        // The list of files is at the end, before a remark that may be there.
        var end = -1;
        for (var at = span.Length - 22; at >= Math.Max(0, span.Length - 22 - 0xFFFF) && end < 0; at--)
            if (At32(at) == Ending && at + 22 + At16(at + 20) <= span.Length) end = at;
        if (end < 0) throw Damaged("There is no list of files in it.");
        long count = At16(end + 10), from = At32(end + 16);
        if ((count == 0xFFFF || from == uint.MaxValue) && end >= 20 && At32(end - 20) == Locator64 && At64(end - 12) is var other && other >= 0 && other <= span.Length - 56 && At32((int)other) == Ending64)
            (count, from) = (At64((int)other + 32), At64((int)other + 48));
        if (count is < 0 or > MostFiles) throw new UnreadableException(WordRejection.TooLarge, $"There are more than {MostFiles:N0} files in it.");
        for (var (i, at) = (0L, from); i < count; i++)
        {
            if (at < 0 || at > span.Length - 46 || At32((int)at) != Listed) throw Damaged("The list of files in it ends too early.");
            var here = (int)at;
            var (name, extra, remark) = (At16(here + 28), At16(here + 30), At16(here + 32));
            if (at + 46 + name + extra + remark > span.Length) throw Damaged("The list of files in it ends too early.");
            long packed = At32(here + 20), size = At32(here + 24), start = At32(here + 42);
            // What does not fit into 32 bits stands behind the name, in this order and only what is needed.
            for (var more = here + 46 + name; more + 4 <= here + 46 + name + extra; more += 4 + At16(more + 2))
            {
                var (field, last) = (more + 4, Math.Min(more + 4 + At16(more + 2), here + 46 + name + extra));
                // Some programs go by another name that stands here, and would open another document than Word does.
                if (At16(more) == 0x7075 && last > field + 5 && !span[(field + 5)..last].SequenceEqual(span.Slice(here + 46, name))) throw Damaged("A file in it has two names.");
                if (At16(more) != 1) continue;
                if (size == uint.MaxValue && field + 8 <= last) (size, field) = (At64(field), field + 8);
                if (packed == uint.MaxValue && field + 8 <= last) (packed, field) = (At64(field), field + 8);
                if (start == uint.MaxValue && field + 8 <= last) start = At64(field);
            }
            if (start < 0 || packed < 0 || size < 0 || start > span.Length - 30 || At32((int)start) != LocalHeader) throw Damaged("A file in it is not where the list says.");
            var data = start + 30 + At16((int)start + 26) + At16((int)start + 28);
            if (packed > span.Length - data) throw Damaged("A file in it goes on behind the end.");
            if (size > uint.MaxValue) throw new UnreadableException(WordRejection.TooLarge, "A file in it is longer than 4 GB.");
            var written = bytes.Slice(here + 46, name);
            var file = new File(Encoding.UTF8.GetString(written.Span).Replace('\\', '/').TrimStart('/'), written, At16(here + 8), At16(here + 10), At32(here + 12), At32(here + 16), size, (int)data, (int)packed);
            // Of two with one name nobody knows which one Word would take.
            if (!_named.TryAdd(file.Name, file)) throw Damaged($"There are two files in it with the name '{file.Name}'.");
            Files.Add(file);
            at += 46 + name + extra + remark;
        }
    }

    public List<File> Files { get; } = [];

    public File? Find(string name) => _named.GetValueOrDefault(name);

    /// <summary>Unpacks a file.</summary>
    /// <param name="file">Which one.</param>
    /// <param name="most">How long it may be.</param>
    public byte[] Read(File file, int most)
    {
        if ((file.Flags & 1) != 0) throw new UnreadableException(WordRejection.LockedOrOld, "The file is locked with a password.");
        if (file.Size > most) throw TooLarge();
        // Many small files may say that they are long, and many names may lead to one place.
        lock (_read) if (_read.Add(file) && (_unpacked += file.Size) > MostUnpacked) throw new UnreadableException(WordRejection.TooLarge, $"There are more than {MostUnpacked / 1_000_000} MB of text in it.");
        if (file.Method is not (0 or 8)) throw Damaged($"'{file.Name}' in it is packed in a way that Word does not know.");
        if (file.Size > file.Packed * 1032L + 1032) throw Damaged($"'{file.Name}' in it is not as long as it says."); // Deflate can do no more
        var packed = _bytes.Slice(file.From, file.Packed);
        var made = new byte[(int)file.Size];
        if (file.Method == 0 && file.Packed == file.Size) packed.Span.CopyTo(made);
        else if (file.Method == 8)
            try
            {
                using var stream = new DeflateStream(new MemoryStream(packed.ToArray(), writable: false), CompressionMode.Decompress);
                if (stream.ReadAtLeast(made, made.Length, throwOnEndOfStream: false) < made.Length || stream.ReadByte() >= 0) throw Damaged($"'{file.Name}' in it is not as long as it says.");
            }
            catch (InvalidDataException)
            {
                throw Damaged($"'{file.Name}' in it cannot be unpacked.");
            }
        else throw Damaged($"'{file.Name}' in it is not as long as it says.");
        return PngFile.Check(made) == file.Check ? made : throw Damaged($"'{file.Name}' in it is damaged.");

        UnreadableException TooLarge() => new(WordRejection.TooLarge, $"'{file.Name}' in it is longer than {most / 1_000_000} MB.");
    }

    /// <summary>The archive once more, with other contents for some files and with some new ones at the end.</summary>
    public byte[] With(IReadOnlyDictionary<string, byte[]> changed, CancellationToken ct)
    {
        var (to, list, count) = (new ByteWriter(_bytes.Length + 1024), new ByteWriter(), 0);
        foreach (var file in Files)
        {
            ct.ThrowIfCancellationRequested();
            if (changed.TryGetValue(file.Name, out var other)) New(file.Written.Span, file.Flags & Unicode, file.Time, other);
            else Add(file.Written.Span, file.Flags & ~SizesBehind, file.Method, file.Time, file.Check, _bytes.Span.Slice(file.From, file.Packed), file.Size);
        }
        foreach (var (name, data) in changed.Where(one => Find(one.Key) is null).OrderBy(one => one.Key, StringComparer.Ordinal))
            New(Encoding.UTF8.GetBytes(name), Unicode, Files.Count > 0 ? Files[0].Time : 0x00210000, data);
        var start = to.Length;
        to.Bytes(list.Written);
        return to.Int32(unchecked((int)Ending)).Int16(0).Int16(0).Int16(count).Int16(count).Int32(list.Length).Int32(start).Int16(0).ToArray();

        void New(ReadOnlySpan<byte> name, int flags, uint time, byte[] data) => Add(name, flags, 8, time, PngFile.Check(data), Deflate.Zlib(data).AsSpan()[2..^4], data.Length);

        void Add(ReadOnlySpan<byte> name, int flags, int method, uint time, uint check, ReadOnlySpan<byte> packed, long size)
        {
            if (to.Length + (long)packed.Length + name.Length + 100 > int.MaxValue - 1_000_000) throw new UnreadableException(WordRejection.TooLarge, "The file would be over 2 GB.");
            count++;
            var from = to.Length;
            About(to.Int32(unchecked((int)LocalHeader)), packed.Length);
            to.Int16(name.Length).Int16(0).Bytes(name).Bytes(packed);
            About(list.Int32(unchecked((int)Listed)).Int16(20), packed.Length);
            list.Int16(name.Length).Int16(0).Int16(0).Int16(0).Int16(0).Int32(0).Int32(from).Bytes(name);

            void About(ByteWriter to, int length) => to.Int16(20).Int16(flags).Int16(method).Int32((int)time).Int32((int)check).Int32(length).Int32((int)size);
        }
    }

    private static UnreadableException Damaged(string what) => new(WordRejection.Damaged, "This is no Word file, or it is damaged. " + what);

    private int At16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_bytes.Span[at..]);

    private uint At32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_bytes.Span[at..]);

    private long At64(int at) => BinaryPrimitives.ReadInt64LittleEndian(_bytes.Span[at..]);
}
