using System.Buffers.Text;
using System.Security.Cryptography;

namespace Druk;

/// <summary>What <see cref="KsefFile.Read"/> found, or why it found nothing. As with <see cref="PdfResult"/>, a bad file is an ordinary outcome and not an exception.</summary>
public abstract record KsefResult
{
    private KsefResult() { }

    /// <summary>The file was read. It holds an <see cref="Invoice"/> or a <see cref="Receipt"/>.</summary>
    public sealed record Done : KsefResult
    {
        private readonly Fixed<byte> _xml;
        private IReadOnlyList<KsefUnshown>? _unshown; // looked for once and only when somebody asks

        internal Done(Node root, int count, string schema, byte[] xml) => (Root, Count, Schema, _xml, Hash) = (root, count, schema, Fixed<byte>.Of(xml.AsSpan()), Base64Url.EncodeToString(SHA256.HashData(xml)));

        internal Node Root { get; }

        /// <summary>How many elements and attributes there are under <see cref="Root"/>, itself included.</summary>
        internal int Count { get; }

        /// <summary>What kind of file it is: <c>FA (3)</c>, <c>FA (2)</c>, <c>UPO 4-3</c> or <c>UPO 4-2</c>.</summary>
        public string Schema { get; }

        /// <summary>The invoice, unless the file is a receipt.</summary>
        public KsefInvoice? Invoice { get; internal init; }

        /// <summary>The official receipt for invoices that were sent, unless the file is an invoice.</summary>
        public KsefReceipt? Receipt { get; internal init; }

        /// <summary>The file, byte by byte.</summary>
        public byte[] Xml => _xml.Items.ToArray();

        /// <summary>The SHA-256 of the file in Base64URL, as it stands in the links of KSeF.</summary>
        public string Hash { get; }

        /// <summary>
        /// What is in the file and not on the pages: elements that the schema does not know, a second one where there may be only one, a mark with a value that means
        /// nothing, and signatures. Empty for every file that keeps to its schema. Marks that say no, such as <c>P_16</c> with the value 2, are not listed: they are
        /// "said" by not being printed.
        /// </summary>
        public IReadOnlyList<KsefUnshown> Unshown => _unshown ??= Sheet.Of(this, new()).Unshown();

        /// <summary>
        /// The link of KOD I, under which KSeF shows whether it has this invoice, or null for a receipt: the NIP of the seller, the day of issue and <see cref="Hash"/>.
        /// </summary>
        /// <param name="environment">Which KSeF the invoice was sent to.</param>
        public string? InvoiceLink(KsefEnvironment environment = KsefEnvironment.Production) =>
            Invoice is null ? null : FormattableString.Invariant($"https://{KsefLook.Host(environment)}/invoice/{Invoice.Seller.Nip}/{Invoice.Issued:dd-MM-yyyy}/{Hash}");

        /// <summary>
        /// The invoice or the receipt for people to read. The document is a value like any other, so <c>with</c> changes what the look does not:
        /// <c>done.ToDocument(Liberation.Sans, new() { KsefNumber = number }).ToPdf()</c>.
        /// </summary>
        /// <param name="font">The typeface. It needs a bold font as well.</param>
        /// <param name="look">What the file does not know, such as the number given by KSeF, and language and colours.</param>
        public Document ToDocument(FontFamily font, KsefLook? look = null)
        {
            ArgumentNullException.ThrowIfNull(font);
            return Sheet.Of(this, look ?? new()).Document(font);
        }

        /// <summary>The same as blocks, for the body of a document that you make yourself.</summary>
        /// <param name="look">What the file does not know, and language and colours.</param>
        public IReadOnlyList<Block> ToBlocks(KsefLook? look = null) => Sheet.Of(this, look ?? new()).Blocks();

        /// <summary>Whether both were read from the same bytes.</summary>
        public bool Equals(Done? other) => other is not null && _xml.Equals(other._xml);

        /// <inheritdoc/>
        public override int GetHashCode() => _xml.GetHashCode();

        /// <summary>What it is, without its contents.</summary>
        public override string ToString() => $"{Schema} {Invoice?.Number ?? Receipt?.Session}, {_xml.Count} bytes";
    }

    /// <summary>The file was refused.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(KsefRejection Reason, string Message) : KsefResult
    {
        /// <summary>Where in the file: an element such as <c>Fa/FaWiersz[3]/P_11</c>, counted from 1, or a line of a file that is no XML.</summary>
        public string? Where { get; init; }
    }
}

/// <summary>Why a file was refused.</summary>
public enum KsefRejection
{
    /// <summary>The file is damaged or no XML at all.</summary>
    NotXml,

    /// <summary>XML with a document type definition, which no file of KSeF has.</summary>
    NotAllowed,

    /// <summary>Longer than <see cref="KsefFile.MaxBytes"/>, or with more elements or deeper ones than any invoice.</summary>
    TooLarge,

    /// <summary>XML of another kind, such as an invoice in UBL or a version of the structured invoice that is not read.</summary>
    UnknownKind,

    /// <summary>Something is missing without which it is no invoice, such as its number.</summary>
    Missing,

    /// <summary>A number, a day or a code that is none.</summary>
    WrongValue,
}

/// <summary>Something in the file that is not on the pages.</summary>
/// <param name="Where">The element, such as <c>Fa/FaWiersz[3]/Nowe</c>, counted from 1. One of a foreign namespace is written <c>{namespace}name</c>, and an attribute <c>@name</c>.</param>
/// <param name="Value">What it says, with all that is in it, up to a thousand characters.</param>
public sealed record KsefUnshown(string Where, string Value)
{
    /// <summary>All of it on one line.</summary>
    public override string ToString() => $"{Where}: {Value}";
}
