using System.Text;
using System.Xml;
using Druk.Images;
using Druk.Layout;
using Druk.Pdf;

namespace Druk.Docx;

/// <summary>Names of the XML vocabularies in a Word file (ISO/IEC 29500, the transitional ones that every version of Word reads).</summary>
internal static class Names
{
    public const string
        Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main",
        Relation = "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
        Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main",
        InText = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing",
        Picture = "http://schemas.openxmlformats.org/drawingml/2006/picture",
        Vml = "urn:schemas-microsoft-com:vml",
        Office = "urn:schemas-microsoft-com:office:office",
        Relations = "http://schemas.openxmlformats.org/package/2006/relationships",
        Types = "http://schemas.openxmlformats.org/package/2006/content-types",
        SvgPicture = "http://schemas.microsoft.com/office/drawing/2016/SVG/main",
        CoreProperties = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
}

/// <summary>How much XML may still be written. A document of a few objects can stand for very much of it.</summary>
internal sealed class Allowance(long bytes)
{
    private long _left = bytes;

    public void Take(int count)
    {
        if ((_left -= count) < 0) throw new RefusedException(DocumentRejection.TooMuchWork, "The document holds more than a Word file of so many pages.");
    }
}

/// <summary>One XML file of the package, with the things it refers to.</summary>
internal sealed class Part
{
    private readonly ByteWriter _bytes = new(4096);
    private readonly Allowance _allowance;
    private readonly List<(string Kind, string Target, bool Outside)> _relations = [];
    private readonly Dictionary<(string Kind, string Target), string> _known = [];

    /// <param name="path">Where it is in the package, without a slash in front.</param>
    /// <param name="type">Its content type.</param>
    /// <param name="allowance">What it is taken from.</param>
    public Part(string path, string type, Allowance allowance)
    {
        (Path, Type, _allowance) = (path, type, allowance);
        // Nothing here may follow the system it runs on, least of all the ends of lines.
        Xml = XmlWriter.Create(new Sink(_bytes, allowance), new() { Encoding = new UTF8Encoding(false), NewLineChars = "\n", NewLineHandling = NewLineHandling.None, CloseOutput = false });
        Xml.WriteStartDocument(true);
    }

    public string Path { get; }

    public string Type { get; }

    public XmlWriter Xml { get; }

    public IReadOnlyList<(string Kind, string Target, bool Outside)> Relations => _relations;

    /// <summary>The name under which this file refers to another one or to an address.</summary>
    public string Refer(string kind, string target, bool outside = false)
    {
        if (_known.TryGetValue((kind, target), out var id)) return id;
        _relations.Add((kind, target, outside));
        return _known[(kind, target)] = $"rId{_relations.Count}";
    }

    public ReadOnlySpan<byte> Finish()
    {
        Xml.WriteEndDocument();
        Xml.Flush();
        if (_others.Count == 0) return _bytes.Written;
        var made = new ByteWriter(_bytes.Length);
        var at = 0;
        foreach (var (from, to, other) in _others.OrderBy(one => one.From))
        {
            made.Bytes(_bytes.Written[at..from]).Bytes(other);
            at = to;
        }
        return made.Bytes(_bytes.Written[at..]).Written;
    }

    private readonly List<(int From, int To, byte[] Text)> _others = [];

    /// <summary>What has been written, up to the last <see cref="Here"/>.</summary>
    public ReadOnlySpan<byte> Written => _bytes.Written;

    /// <summary>How many bytes stand before what is written next, when that is an element.</summary>
    public int Here()
    {
        Xml.Flush();
        return _bytes.Written is [.., (byte)'>'] ? _bytes.Length : _bytes.Length + 1; // the start of an element is closed only when something comes into it
    }

    /// <summary>Writes something else where these bytes are. No byte may be changed twice.</summary>
    public void Put(int from, int to, byte[] text)
    {
        _allowance.Take(text.Length);
        _others.Add((from, to, text));
    }

    // Short ways to write the vocabulary of Word, in which nearly everything is an element with one attribute.

    public void Root(string name, params ReadOnlySpan<(string Prefix, string Name)> others)
    {
        Xml.WriteStartElement("w", name, Names.Word);
        foreach (var (prefix, space) in others) Xml.WriteAttributeString("xmlns", prefix, null, space);
        Xml.WriteAttributeString("xmlns", "w", null, Names.Word); // it would come by itself, but only after Here has counted
    }

    public void Start(string name) => Xml.WriteStartElement("w", name, Names.Word);

    public void End() => Xml.WriteEndElement();

    public Part With(string attribute, string value)
    {
        Xml.WriteAttributeString("w", attribute, Names.Word, value);
        return this;
    }

    public Part With(string attribute, long value) => With(attribute, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Empty(string name)
    {
        Start(name);
        End();
    }

    public void Value(string name, string value)
    {
        Start(name);
        With("val", value);
        End();
    }

    public void Value(string name, long value) => Value(name, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Something that is on or off. On is what the element means when it says nothing.</summary>
    public void Switch(string name, bool on)
    {
        Start(name);
        if (!on) With("val", "0");
        End();
    }

    private sealed class Sink(ByteWriter bytes, Allowance allowance) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            allowance.Take(buffer.Length);
            bytes.Bytes(buffer);
        }
    }
}

/// <summary>
/// A ZIP file (PKWARE's APPNOTE) written with Druk's own compression and without the time, so that it is the same on every machine.
/// </summary>
internal sealed class ZipFile
{
    private const int LocalHeader = 0x04034B50, Entry = 0x02014B50, Ending = 0x06054B50, Version = 20, NewYear1980 = 0x0021;

    private readonly ByteWriter _file = new(64 * 1024), _list = new();
    private int _count;

    public void Add(string name, ReadOnlySpan<byte> data, bool pack = true)
    {
        ReadOnlySpan<byte> packed = data;
        if (pack) packed = Deflate.Zlib(data).AsSpan()[2..^4]; // ZIP has a sum of its own instead of the frame around the packed data
        if (++_count > 65_000) throw new RefusedException(DocumentRejection.TooLarge, "The document has over 65,000 pictures.");
        var (start, check) = (_file.Length, PngFile.Check(data));
        About(_file.Int32(LocalHeader), packed.Length, data.Length);
        _file.Int16(name.Length).Int16(0).Text(name).Bytes(packed);
        About(_list.Int32(Entry).Int16(Version), packed.Length, data.Length);
        _list.Int16(name.Length).Int16(0).Int16(0).Int16(0).Int16(0).Int32(0).Int32(start).Text(name);

        void About(ByteWriter to, int size, int whole) =>
            to.Int16(Version).Int16(0).Int16(pack ? 8 : 0).Int16(0).Int16(NewYear1980).Int32((int)check).Int32(size).Int32(whole);
    }

    public byte[] Finish()
    {
        var start = _file.Length;
        _file.Bytes(_list.Written);
        return _file.Int32(Ending).Int16(0).Int16(0).Int16(_count).Int16(_count).Int32(_list.Length).Int32(start).Int16(0).ToArray();
    }
}

internal static class LittleEndian
{
    extension(ByteWriter to)
    {
        public ByteWriter Int16(int value) => to.Byte((byte)value).Byte((byte)(value >> 8));

        public ByteWriter Int32(int value) => to.Int16(value).Int16(value >> 16);
    }
}
