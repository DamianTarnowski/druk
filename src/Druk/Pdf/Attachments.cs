using System.Text;
using Druk.Layout;

namespace Druk.Pdf;

/// <summary>Writes attached files (ISO 32000-1, 7.11, and ISO 19005-3, 6.8).</summary>
internal static class Attachments
{
    /// <summary>What the catalogue says about them, or nothing when there are none.</summary>
    public static string Write(PdfFile file, Document document, PdfStandard standard)
    {
        if (document.Attachments.Count == 0) return "";
        var names = new SortedDictionary<byte[], (string Name, int Number)>(Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))); // a reader looks them up by bytes
        var order = new StringBuilder();
        FacturXProfile? profile = null;
        for (var i = 0; i < document.Attachments.Count; i++)
            try
            {
                var attachment = document.Attachments[i];
                Check(attachment, standard);
                if (attachment.Profile is { } own)
                {
                    if (profile is not null) throw Wrong("A document carries the data of one invoice only.");
                    profile = own;
                }
                var time = attachment.Modified ?? document.Created;
                var content = file.AddStream($"/Type /EmbeddedFile /Subtype /{attachment.MediaType.Replace("#", "#23").Replace("/", "#2F")} /Params <</Size {attachment.Content.Length}" +
                    $"{(time is { } modified ? $" /ModDate {PdfFile.TextString(Metadata.Stamp(modified))}" : "")}>>", attachment.Content);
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

    private static void Check(Attachment? attachment, PdfStandard standard)
    {
        if (attachment is null) throw Wrong("An attached file is null.");
        if (standard is PdfStandard.PdfA2b or PdfStandard.PdfA2u) throw Wrong($"PDF/A-2 allows no attached files but other PDF/A documents. Write the document as {nameof(PdfStandard.PdfA3b)} or {nameof(PdfStandard.PdfA3u)}.");
        if (attachment.Profile is { } profile && (standard is not (PdfStandard.PdfA3b or PdfStandard.PdfA3u) || !Enum.IsDefined(profile))) throw Wrong("Factur-X needs one of its profiles and PDF/A-3.");
        if (!Enum.IsDefined(attachment.Role)) throw Wrong($"There is no role {attachment.Role} of an attached file.");
        var name = attachment.FileName;
        if (name.Length is 0 or > 255 || name.AsSpan().Trim(" .").Length != name.Length || name.AsSpan().ContainsAny("/\\:*?\"<>|") || name.EnumerateRunes().Any(rune => Rune.IsControl(rune) || rune == Rune.ReplacementChar))
            throw Wrong($"'{name}' is not a name of a file that every system can take.");
        var type = attachment.MediaType;
        var slash = type.IndexOf('/');
        if (slash <= 0 || slash == type.Length - 1 || type.Length > 100 || type.Where((ch, i) => i != slash && !char.IsAsciiLetterOrDigit(ch) && !"!#$&-^_.+".Contains(ch)).Any())
            throw Wrong($"'{type}' is not a type of a file, such as text/xml.");
    }

    private static RefusedException Wrong(string message) => new(PdfRejection.WrongAttachment, message);
}
