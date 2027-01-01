namespace Druk;

/// <summary>What <see cref="XsdSchemas.Open"/> found, or why it found nothing. As with <see cref="PdfResult"/>, a bad file is an ordinary outcome and not an exception.</summary>
public abstract record XsdResult
{
    private XsdResult() { }

    internal static string Short(string text) => text.Length <= 100 ? $"'{text}'" : $"'{text[..100]}…'";

    /// <summary>The file was read.</summary>
    public sealed record Done : XsdResult
    {
        private readonly Fixed<byte> _xml;
        private readonly Lazy<Found> _found; // looked for once and only when somebody asks

        internal Done(XsdSchemas schemas, Node root, int count, List<XsdSignature> signatures, byte[] xml)
        {
            (Schemas, Root, Count, Signatures, _xml) = (schemas, root, count, Fixed<XsdSignature>.Of(signatures), Fixed<byte>.Of(xml.AsSpan()));
            _found = new(() => new Sheet(this, new()).Find());
        }

        internal XsdSchemas Schemas { get; }

        internal Node Root { get; }

        /// <summary>How many elements and attributes there are in the file.</summary>
        internal int Count { get; }

        /// <summary>The namespace of the file, which says what it is and in which version.</summary>
        public string Namespace => Root.Name.Space;

        /// <summary>The title that the pages get: the name of the form where the file is one, and otherwise the words of the schema for the whole.</summary>
        public string Title => _found.Value.Title;

        /// <summary>
        /// What the schema has no place for: an element or an attribute that it does not know, or not there. It stands on the pages under its own name. Empty for every file
        /// that keeps to its schema, but no proof of it, because the file is not validated.
        /// </summary>
        public IReadOnlyList<XsdUnshown> Unknown => _found.Value.Unknown;

        /// <summary>
        /// What is in the file and not on the pages. Empty for every file that keeps to its schema. Three things are not listed: marks that the schema itself fixes for the
        /// place of an address and the like and that stand once at the end, the numbers that the fields of an address have on the form, the insides of a signature, of which <see cref="Signatures"/> has what matters, and the bytes of
        /// <see cref="Files"/>.
        /// </summary>
        public IReadOnlyList<XsdUnshown> Unshown => _found.Value.Unshown;

        /// <summary>Files that the XML holds in Base64, such as the notes to a financial statement. The pages say their names and sizes.</summary>
        public IReadOnlyList<XsdFile> Files => _found.Value.Files;

        /// <summary>Electronic signatures in the file, as they say themselves. <b>They were not verified.</b></summary>
        public IReadOnlyList<XsdSignature> Signatures { get; }

        /// <summary>The file, byte by byte.</summary>
        public byte[] Xml => _xml.Items.ToArray();

        /// <summary>
        /// The file for people to read. The document is a value like any other, so <c>with</c> changes what the look does not:
        /// <c>done.ToDocument(Liberation.Sans, new() { Accent = Colour.Black }).ToPdf()</c>.
        /// </summary>
        /// <param name="font">The typeface. It needs a bold font as well.</param>
        /// <param name="look">Title, logo, colour and single fields.</param>
        public Document ToDocument(FontFamily font, XsdLook? look = null)
        {
            ArgumentNullException.ThrowIfNull(font);
            return new Sheet(this, look ?? new()).Document(font);
        }

        /// <summary>The same as blocks, for the body of a document that you make yourself.</summary>
        /// <param name="look">Title, logo, colour and single fields.</param>
        public IReadOnlyList<Block> ToBlocks(XsdLook? look = null) => new Sheet(this, look ?? new()).Blocks();

        /// <summary>Whether both were read from the same bytes by the same schemas.</summary>
        public bool Equals(Done? other) => other is not null && ReferenceEquals(Schemas, other.Schemas) && _xml.Equals(other._xml);

        /// <inheritdoc/>
        public override int GetHashCode() => _xml.GetHashCode();

        /// <summary>What it is, without its contents.</summary>
        public override string ToString() => $"{Title}, {_xml.Count} bytes";
    }

    /// <summary>The file was refused.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(XsdRejection Reason, string Message) : XsdResult
    {
        /// <summary>The line of a file that is no XML.</summary>
        public string? Where { get; init; }
    }

    internal sealed record Found(string Title, IReadOnlyList<XsdUnshown> Unknown, IReadOnlyList<XsdUnshown> Unshown, IReadOnlyList<XsdFile> Files);
}

/// <summary>Why a schema or a file was refused.</summary>
public enum XsdRejection
{
    /// <summary>The file is damaged or no XML at all.</summary>
    NotXml,

    /// <summary>XML with a document type definition, which nobody needs any more and which can be used for an attack.</summary>
    NotAllowed,

    /// <summary>Longer, deeper or with more in it than is read.</summary>
    TooLarge,

    /// <summary>Not a schema, or a file that begins with an element that none of the schemas declares.</summary>
    UnknownKind,
}

/// <summary>Something in the file that the schema does not know or that is not on the pages.</summary>
/// <param name="Where">The element, such as <c>PozycjeSzczegolowe/Grupa1[3]/P_Da</c>, counted from 1. An attribute is <c>@name</c>. Of a way of over a thousand characters it is the end.</param>
/// <param name="Value">What it says, with all that is in it, up to a thousand characters.</param>
public sealed record XsdUnshown(string Where, string Value)
{
    /// <summary>All of it on one line.</summary>
    public override string ToString() => $"{Where}: {Value}";
}

/// <summary>A file that the XML holds.</summary>
public sealed record XsdFile
{
    private readonly Fixed<byte> _content;

    internal XsdFile(string? name, string where, byte[] content) => (Name, Where, _content) = (name, where, Fixed<byte>.Of(content.AsSpan()));

    /// <summary>What the XML calls it, as it stands there. It comes from whoever made the XML, so do not write to a disk by it without a look.</summary>
    public string? Name { get; }

    /// <summary>The element it was in.</summary>
    public string Where { get; }

    /// <summary>How many bytes it has.</summary>
    public int Length => _content.Count;

    /// <summary>The bytes.</summary>
    public byte[] Content => _content.Items.ToArray();

    /// <summary>Its name and its size.</summary>
    public override string ToString() => $"{Name}, {Length} bytes";
}

/// <summary>An electronic signature in the file, as it says itself. Nobody has verified it.</summary>
/// <param name="Signer">Who signed: the name in the certificate, or the one that the Polish trusted profile writes beside it.</param>
/// <param name="Time">When, by the clock of the signer. Without an offset it is taken for UTC.</param>
public sealed record XsdSignature(string? Signer, DateTimeOffset? Time)
{
    /// <summary>The time as the file has it.</summary>
    internal string? Said { get; init; }
}
