using System.Text;

namespace Druk;

/// <summary>A file that travels inside the PDF, such as the data of an invoice. Readers list it beside the pages, and programs can take it out.</summary>
public sealed record Attachment
{
    private readonly Fixed<byte> _content;

    /// <summary>Attaches a file.</summary>
    /// <param name="fileName">Its name, without a folder.</param>
    /// <param name="mediaType">What it is, such as <c>text/xml</c> or <c>text/csv</c>.</param>
    /// <param name="content">What is in it. The bytes are copied.</param>
    public Attachment(string fileName, string mediaType, ReadOnlySpan<byte> content)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(mediaType);
        (FileName, MediaType, _content) = (fileName, mediaType, Fixed<byte>.Of(content));
    }

    /// <summary>Its name, without a folder.</summary>
    public string FileName { get; }

    /// <summary>What it is.</summary>
    public string MediaType { get; }

    /// <summary>What is in it.</summary>
    public ReadOnlySpan<byte> Content => _content.Items;

    /// <summary>What it has to do with the document.</summary>
    public AttachmentRole Role { get; init; }

    /// <summary>What it is, in words.</summary>
    public string? Description { get; init; }

    /// <summary>When it was last changed. <see cref="Document.Created"/> unless set.</summary>
    public DateTimeOffset? Modified { get; init; }

    internal FacturXProfile? Profile { get; private init; }

    /// <summary>
    /// The data of an invoice as Factur-X, which is also ZUGFeRD 2: the same invoice once for people and once for programs. The document has to be written as
    /// PDF/A-3. Druk puts the XML in and says in the file what it is; whether the XML is right and agrees with the pages is up to you.
    /// </summary>
    /// <param name="xml">The invoice in the Cross Industry Invoice syntax.</param>
    /// <param name="profile">How much it says, the same as inside the XML.</param>
    public static Attachment FacturX(ReadOnlySpan<byte> xml, FacturXProfile profile) =>
        new(profile == FacturXProfile.XRechnung ? "xrechnung.xml" : "factur-x.xml", "text/xml", xml)
        {
            Profile = profile,
            // The two smallest profiles are not enough for an invoice on their own.
            Role = profile is FacturXProfile.Minimum or FacturXProfile.BasicWithoutLines ? AttachmentRole.Data : AttachmentRole.Alternative,
        };

    /// <summary>All but the contents, of which only the length is told.</summary>
    private bool PrintMembers(StringBuilder text)
    {
        text.Append($"{nameof(FileName)} = {FileName}, {nameof(MediaType)} = {MediaType}, {nameof(Role)} = {Role}, {Content.Length} bytes");
        return true;
    }
}

/// <summary>What an <see cref="Attachment"/> has to do with the document.</summary>
public enum AttachmentRole
{
    /// <summary>Nothing is said about it.</summary>
    Unspecified,

    /// <summary>The document was made from it.</summary>
    Source,

    /// <summary>Data behind the document, such as the numbers of a chart.</summary>
    Data,

    /// <summary>The same contents in another form.</summary>
    Alternative,

    /// <summary>Something more.</summary>
    Supplement,
}

/// <summary>How much an invoice in Factur-X says.</summary>
public enum FacturXProfile
{
    /// <summary>MINIMUM: the parties and the sums.</summary>
    Minimum,

    /// <summary>BASIC WL: everything but the lines.</summary>
    BasicWithoutLines,

    /// <summary>BASIC: with lines.</summary>
    Basic,

    /// <summary>EN 16931: all that the European standard for invoices knows.</summary>
    EN16931,

    /// <summary>EXTENDED: more than the standard.</summary>
    Extended,

    /// <summary>XRECHNUNG: EN 16931 with the rules of the German administration.</summary>
    XRechnung,
}
