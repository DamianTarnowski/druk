using System.Runtime.CompilerServices;
using System.Xml;

namespace Druk;

/// <summary>
/// Files of KSeF, the Polish national system of electronic invoices. <see cref="Read"/> takes the XML of a structured invoice, FA(3) or FA(2), or of the official receipt for
/// invoices that were sent (UPO), and the result makes a <see cref="Document"/> of it. Nothing is sent anywhere and no XML is made.
/// </summary>
public static class KsefFile
{
    /// <summary>The longest file that is read, in bytes. KSeF itself takes invoices of up to 3 MB.</summary>
    public static int MaxBytes => 10_000_000;

    private const int MaxDepth = 32, MaxNodes = 1_000_000; // an invoice with an annex is 10 deep

    private const string Fa3 = "http://crd.gov.pl/wzor/2025/06/25/13775/", Fa2 = "http://crd.gov.pl/wzor/2023/06/29/12648/", FaRr = "http://crd.gov.pl/wzor/2026/03/06/14189/";
    private const string Upo = "http://upo.schematy.mf.gov.pl/KSeF/v4-", Ubl = "urn:oasis:names:specification:ubl:schema:xsd:";

    private static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true, MaxCharactersInDocument = MaxBytes };

    /// <summary>Reads an invoice or a receipt. A damaged, hostile or unknown file is refused and never causes an exception.</summary>
    /// <param name="xml">
    /// The file as it is, byte by byte, as KSeF has it. The link in the QR code holds a hash of these bytes, so a file that was read as text and written again, even
    /// with other line ends only, gives a link that KSeF does not know.
    /// </param>
    public static KsefResult Read(ReadOnlySpan<byte> xml)
    {
        if (xml.Length > MaxBytes) return new KsefResult.Rejected(KsefRejection.TooLarge, $"The file has {xml.Length} bytes, and more than {MaxBytes} are not read.");
        var bytes = xml.ToArray();
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes, false), Settings);
            reader.MoveToContent();
            var space = reader.NamespaceURI;
            string? schema = (reader.LocalName, space) switch
            {
                ("Faktura", Fa3) => "FA (3)",
                ("Faktura", Fa2) => "FA (2)",
                ("Potwierdzenie", Upo + "3") => "UPO 4-3",
                ("Potwierdzenie", Upo + "2") => "UPO 4-2",
                _ => null,
            };
            if (schema is null) return Unknown(reader.LocalName, space);
            var root = Tree(reader, space, out var count);
            if (root is null) return new KsefResult.Rejected(KsefRejection.TooLarge, $"Elements stand more than {MaxDepth} deep in one another, or there are more than {MaxNodes} of them.");
            return schema[0] == 'F' ? InvoiceReader.Read(root, count, schema, bytes) : ReceiptReader.Read(root, count, schema, bytes);
        }
        catch (XmlException wrong)
        {
            var where = wrong.LineNumber > 0 ? $"line {wrong.LineNumber}, character {wrong.LinePosition}" : null;
            return bytes.AsSpan().IndexOf("<!DOCTYPE"u8) >= 0
                ? new KsefResult.Rejected(KsefRejection.NotAllowed, "The file has a document type definition (DOCTYPE). No file of KSeF has one, and it can be used to attack a program, so it is not read.") { Where = where }
                : new KsefResult.Rejected(KsefRejection.NotXml, "The file is damaged or it is not XML.") { Where = where };
        }
    }

    private static KsefResult.Rejected Unknown(string name, string space) => new(KsefRejection.UnknownKind, (name, space) switch
    {
        ("Faktura", FaRr) => "This is an invoice of a flat-rate farmer, FA_RR. Only FA(3), FA(2) and receipts (UPO) are read.",
        (_, _) when space.StartsWith(Ubl, StringComparison.Ordinal) => "This is an invoice in UBL, as Peppol and PEF use it. Only FA(3), FA(2) and receipts (UPO) are read.",
        ("Faktura", _) => $"This is a structured invoice of a version that is not known, {Short(space)}. Only FA(3), FA(2) and receipts (UPO) are read.",
        ("Potwierdzenie", _) => $"This is a receipt of a version that is not known, {Short(space)}. Only those of KSeF 2.0, 4-3 and 4-2, are read.",
        _ => $"This is no file of KSeF: it begins with {Short(name)}{(space.Length > 0 ? $" in {Short(space)}" : "")}.",
    });

    private static string Short(string text) => text.Length <= 100 ? $"'{text}'" : $"'{text[..100]}…'";

    /// <summary>The whole file as a tree, or nothing when it goes too deep or has too much in it.</summary>
    private static Node? Tree(XmlReader reader, string space, out int count)
    {
        var made = 0;
        count = 0;
        var open = new Stack<Node>();
        var names = new Names();
        Node? root = null;
        do
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    if (open.Count == MaxDepth || made >= MaxNodes) return null;
                    var node = new Node(reader.NamespaceURI == space ? reader.LocalName : names[reader], made++);
                    if (open.TryPeek(out var parent)) parent.Add(node);
                    root ??= node;
                    var closed = reader.IsEmptyElement;
                    while (reader.MoveToNextAttribute())
                    {
                        // These speak of the schema, not of the invoice.
                        if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/" || reader.NamespaceURI == "http://www.w3.org/2001/XMLSchema-instance" && reader.LocalName is "schemaLocation" or "noNamespaceSchemaLocation" or "type" or "nil") continue;
                        if (made >= MaxNodes) return null;
                        var attribute = new Node("@" + (reader.NamespaceURI.Length == 0 ? reader.LocalName : names[reader]), made++);
                        attribute.Write(reader.Value);
                        node.Add(attribute);
                    }
                    if (!closed) open.Push(node);
                    break;
                case XmlNodeType.EndElement:
                    open.Pop().Close();
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA:
                    open.Peek().Write(reader.Value);
                    break;
                case XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    if (open.TryPeek(out var around)) around.Space(reader.Value);
                    break;
            }
        }
        while (reader.Read());
        count = made;
        return root;
    }

    /// <summary>
    /// The names of elements and attributes of foreign namespaces, each made once: a namespace may be very long, and it stands in the file once for any number of elements.
    /// The reader gives the same object for the same name, so nothing long is ever compared.
    /// </summary>
    private sealed class Names : IEqualityComparer<(string Space, string Name)>
    {
        private readonly Dictionary<(string Space, string Name), string> _made;

        public Names() => _made = new(this);

        public string this[XmlReader reader]
        {
            get
            {
                var key = (reader.NamespaceURI, reader.LocalName);
                if (!_made.TryGetValue(key, out var name)) _made[key] = name = $"{{{(key.NamespaceURI.Length > 100 ? key.NamespaceURI[..100] + "…" : key.NamespaceURI)}}}{key.LocalName}";
                return name;
            }
        }

        public bool Equals((string Space, string Name) one, (string Space, string Name) other) => ReferenceEquals(one.Space, other.Space) && ReferenceEquals(one.Name, other.Name);

        public int GetHashCode((string Space, string Name) one) => HashCode.Combine(RuntimeHelpers.GetHashCode(one.Space), RuntimeHelpers.GetHashCode(one.Name));
    }
}
