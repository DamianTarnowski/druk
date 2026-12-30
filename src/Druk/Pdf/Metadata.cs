using System.Globalization;
using System.Text;

namespace Druk.Pdf;

/// <summary>What the file says about itself, once in the old information dictionary and once in XMP. PDF/A wants the two to agree.</summary>
internal static class Metadata
{
    public const string Producer = "Druk";

    public static string Info(Document document)
    {
        var text = new StringBuilder("<<");
        void Entry(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) text.Append('/').Append(key).Append(' ').Append(PdfFile.TextString(value));
        }
        Entry("Title", document.Title);
        Entry("Author", document.Author);
        Entry("Subject", document.Subject);
        Entry("Keywords", document.Keywords);
        Entry("Creator", document.Creator);
        Entry("Producer", Producer);
        if (document.Created is { } created)
        {
            var stamp = "D:" + created.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + Offset(created, "'") + (created.Offset == TimeSpan.Zero ? "" : "'");
            Entry("CreationDate", stamp);
            Entry("ModDate", stamp);
        }
        return text.Append(">>").ToString();
    }

    public static byte[] Xmp(Document document, PdfStandard standard)
    {
        var text = new StringBuilder();
        text.Append("<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n")
            .Append("<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n<rdf:Description rdf:about=\"\"")
            .Append(" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\"")
            .Append(" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\" xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\">\n");
        if (standard != PdfStandard.Pdf17)
            text.Append("<pdfaid:part>2</pdfaid:part>\n<pdfaid:conformance>").Append(standard == PdfStandard.PdfA2u ? 'U' : 'B').Append("</pdfaid:conformance>\n");
        text.Append("<dc:format>application/pdf</dc:format>\n");
        if (!string.IsNullOrEmpty(document.Title)) text.Append("<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">").Append(Escape(document.Title)).Append("</rdf:li></rdf:Alt></dc:title>\n");
        if (!string.IsNullOrEmpty(document.Author)) text.Append("<dc:creator><rdf:Seq><rdf:li>").Append(Escape(document.Author)).Append("</rdf:li></rdf:Seq></dc:creator>\n");
        if (!string.IsNullOrEmpty(document.Subject)) text.Append("<dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">").Append(Escape(document.Subject)).Append("</rdf:li></rdf:Alt></dc:description>\n");
        if (!string.IsNullOrEmpty(document.Language)) text.Append("<dc:language><rdf:Bag><rdf:li>").Append(Escape(document.Language)).Append("</rdf:li></rdf:Bag></dc:language>\n");
        if (!string.IsNullOrEmpty(document.Keywords)) text.Append("<pdf:Keywords>").Append(Escape(document.Keywords)).Append("</pdf:Keywords>\n");
        text.Append("<pdf:Producer>").Append(Producer).Append("</pdf:Producer>\n");
        if (!string.IsNullOrEmpty(document.Creator)) text.Append("<xmp:CreatorTool>").Append(Escape(document.Creator)).Append("</xmp:CreatorTool>\n");
        if (document.Created is { } created)
        {
            var stamp = created.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + Offset(created, ":");
            text.Append("<xmp:CreateDate>").Append(stamp).Append("</xmp:CreateDate>\n<xmp:ModifyDate>").Append(stamp).Append("</xmp:ModifyDate>\n");
        }
        text.Append("</rdf:Description>\n</rdf:RDF>\n</x:xmpmeta>\n<?xpacket end=\"r\"?>");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static string Offset(DateTimeOffset time, string separator)
    {
        if (time.Offset == TimeSpan.Zero) return "Z";
        var offset = time.Offset.Duration();
        return (time.Offset < TimeSpan.Zero ? "-" : "+") + offset.Hours.ToString("00", CultureInfo.InvariantCulture) + separator + offset.Minutes.ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>Text for XML: markup escaped, characters XML has no place for left out.</summary>
    private static string Escape(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            _ = rune.Value switch
            {
                '<' => text.Append("&lt;"),
                '>' => text.Append("&gt;"),
                '&' => text.Append("&amp;"),
                < ' ' and not '\t' and not '\n' and not '\r' or 0xFFFE or 0xFFFF => text,
                _ => text.Append(rune.ToString()),
            };
        }
        return text.ToString();
    }
}
