using System.Collections.Frozen;
using System.Text;
using Druk.Layout;

namespace Druk.Pdf;

/// <summary>Writes attached files (ISO 32000-1, 7.11, and ISO 19005-3, 6.8).</summary>
internal static class Attachments
{
    /// <summary>Names under which programs look for the data of an invoice: Factur-X and ZUGFeRD in all their versions, and XRechnung.</summary>
    private static readonly FrozenSet<string> Invoices = FrozenSet.ToFrozenSet(["factur-x.xml", "xrechnung.xml", "zugferd-invoice.xml"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Names that Windows keeps for devices, whatever extension they have.</summary>
    private static readonly FrozenSet<string> Devices = FrozenSet.ToFrozenSet(
        ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", .. from port in new[] { "COM", "LPT" } from number in "123456789¹²³" select $"{port}{number}"], StringComparer.OrdinalIgnoreCase);

    /// <summary>What the catalogue says about them, or nothing when there are none.</summary>
    public static string Write(PdfFile file, Document document, PdfStandard standard)
    {
        if (document.Attachments.Count == 0) return "";
        var names = new SortedDictionary<byte[], (string Name, int Number)>(Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))); // a reader looks them up by bytes
        var order = new StringBuilder();
        FacturXProfile? profile = null;
        var invoice = document.Attachments.Any(attachment => attachment?.Profile is not null);
        for (var i = 0; i < document.Attachments.Count; i++)
            try
            {
                var attachment = document.Attachments[i];
                Check(attachment, standard);
                if (attachment.Profile is { } own)
                {
                    if (profile is not null) throw Wrong("A document carries the data of one invoice only.");
                    profile = own;
                    if (!MayBe(own, attachment.Role)) throw Wrong($"Factur-X does not let the data of an invoice in the profile {own} be {attachment.Role}.");
                }
                else if (invoice && Invoices.Contains(attachment.FileName)) throw Wrong($"A program could take '{attachment.FileName}' for the data of the invoice, which the document already carries.");
                var time = attachment.Modified ?? document.Created;
                var about = $"<</Size {attachment.Content.Length}{(time is { } modified ? $" /ModDate {PdfFile.TextString(Metadata.Stamp(modified))}" : "")}>>";
                if (file.IsProtected) about = $"{file.Add(about)} 0 R"; // where its text is encrypted with everything around it
                var content = file.AddStream($"/Type /EmbeddedFile /Subtype /{attachment.MediaType.Replace("/", "#2F")} /Params {about}", attachment.Content);
                var name = PdfFile.TextString(attachment.FileName);
                var number = file.Add($"<</Type /Filespec /F {name} /UF {name} /EF <</F {content} 0 R /UF {content} 0 R>> /AFRelationship /{attachment.Role}" +
                    $"{(string.IsNullOrEmpty(attachment.Description) ? "" : $" /Desc {PdfFile.TextString(attachment.Description)}")}>>");
                if (!names.TryAdd([.. Ascii.IsValid(attachment.FileName) ? [] : new byte[] { 0xFE, 0xFF }, .. (Ascii.IsValid(attachment.FileName) ? Encoding.ASCII : Encoding.BigEndianUnicode).GetBytes(attachment.FileName)], (name, number)))
                    throw Wrong($"Two attached files have the name '{attachment.FileName}'.");
                order.Append(number).Append(" 0 R ");
            }
            catch (RefusedException refused) when (refused.In($"{nameof(Document.Attachments)}[{i}]")) { }
        return $" /AF [{order}] /Names <</EmbeddedFiles <</Names [{string.Join(' ', names.Values.Select(one => $"{one.Name} {one.Number} 0 R"))}]>>>>";
    }

    /// <summary>What the data may be to the pages (Factur-X 1.07.2, 6.2.2). German law wants more than this: <see cref="AttachmentRole.Alternative"/> for every full invoice.</summary>
    private static bool MayBe(FacturXProfile profile, AttachmentRole role) => profile switch
    {
        FacturXProfile.Minimum or FacturXProfile.BasicWithoutLines => role == AttachmentRole.Data,
        FacturXProfile.XRechnung => role == AttachmentRole.Alternative,
        _ => role is AttachmentRole.Data or AttachmentRole.Source or AttachmentRole.Alternative,
    };

    private static void Check(Attachment? attachment, PdfStandard standard)
    {
        if (attachment is null) throw Wrong("An attached file is null.");
        if (standard is PdfStandard.PdfA2b or PdfStandard.PdfA2u or PdfStandard.PdfA2a) throw Wrong($"PDF/A-2 allows no attached files but other PDF/A documents. Write the document as {nameof(PdfStandard.PdfA3b)} or {nameof(PdfStandard.PdfA3u)}.");
        if (attachment.Profile is { } profile && (standard is not (PdfStandard.PdfA3b or PdfStandard.PdfA3u or PdfStandard.PdfA3a) || !Enum.IsDefined(profile))) throw Wrong("Factur-X needs one of its profiles and PDF/A-3.");
        if (!Enum.IsDefined(attachment.Role)) throw Wrong($"There is no role {attachment.Role} of an attached file.");
        var name = attachment.FileName;
        if (name.Length == 0 || Encoding.UTF8.GetByteCount(name) > 255 || name.AsSpan().Trim(" .").Length != name.Length || name.AsSpan().ContainsAny("/\\:*?\"<>|") || name.EnumerateRunes().Any(rune => Rune.IsControl(rune) || rune == Rune.ReplacementChar))
            throw Wrong($"'{name}' is not a name of a file that every system can take.");
        if (Devices.Contains(name.Split('.')[0].TrimEnd())) throw Wrong($"Windows keeps the name '{name}' for a device, so nobody could save the file there.");
        var type = attachment.MediaType;
        var slash = type.IndexOf('/');
        // Fewer marks than RFC 6838 allows, because validators of PDF/A know no more. No type in common use has the others.
        if (slash <= 0 || slash == type.Length - 1 || type.Length > 100 || !char.IsAsciiLetterOrDigit(type[0]) || !char.IsAsciiLetterOrDigit(type[slash + 1]) || type.Where((ch, i) => i != slash && !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_' or '.' or '+')).Any())
            throw Wrong($"'{type}' is not a type of a file, such as text/xml.");
    }

    private static RefusedException Wrong(string message) => new(DocumentRejection.WrongAttachment, message);
}
