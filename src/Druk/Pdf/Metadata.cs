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
            if (Clean(value) is { Length: > 0 } clean) text.Append('/').Append(key).Append(' ').Append(PdfFile.TextString(clean));
        }
        Entry("Title", document.Title);
        Entry("Author", document.Author);
        Entry("Subject", document.Subject);
        Entry("Keywords", document.Keywords);
        Entry("Creator", document.Creator);
        Entry("Producer", Producer);
        if (document.Created is { } created)
        {
            var stamp = Stamp(created);
            Entry("CreationDate", stamp);
            Entry("ModDate", stamp);
        }
        return text.Append(">>").ToString();
    }

    public static string Stamp(DateTimeOffset time) => "D:" + time.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + Offset(time, "'");

    public static byte[] Xmp(Document document, PdfOptions options)
    {
        var standard = options.Standard;
        var text = new StringBuilder();
        text.Append("<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n")
            .Append("<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n<rdf:Description rdf:about=\"\"")
            .Append(" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\"")
            .Append(" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\" xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\">\n");
        if (standard != PdfStandard.Pdf17)
            text.Append("<pdfaid:part>").Append(standard is PdfStandard.PdfA3b or PdfStandard.PdfA3u or PdfStandard.PdfA3a ? 3 : 2).Append("</pdfaid:part>\n<pdfaid:conformance>")
                .Append(standard switch { PdfStandard.PdfA2a or PdfStandard.PdfA3a => 'A', PdfStandard.PdfA2u or PdfStandard.PdfA3u => 'U', _ => 'B' }).Append("</pdfaid:conformance>\n");
        text.Append("<dc:format>application/pdf</dc:format>\n");
        if (Clean(document.Title) is { Length: > 0 } title) text.Append("<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">").Append(Escape(title)).Append("</rdf:li></rdf:Alt></dc:title>\n");
        if (Clean(document.Author) is { Length: > 0 } author) text.Append("<dc:creator><rdf:Seq><rdf:li>").Append(Escape(author)).Append("</rdf:li></rdf:Seq></dc:creator>\n");
        if (Clean(document.Subject) is { Length: > 0 } subject) text.Append("<dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">").Append(Escape(subject)).Append("</rdf:li></rdf:Alt></dc:description>\n");
        if (Clean(document.Language) is { Length: > 0 } language) text.Append("<dc:language><rdf:Bag><rdf:li>").Append(Escape(language)).Append("</rdf:li></rdf:Bag></dc:language>\n");
        if (Clean(document.Keywords) is { Length: > 0 } keywords) text.Append("<pdf:Keywords>").Append(Escape(keywords)).Append("</pdf:Keywords>\n");
        text.Append("<pdf:Producer>").Append(Producer).Append("</pdf:Producer>\n");
        if (Clean(document.Creator) is { Length: > 0 } creator) text.Append("<xmp:CreatorTool>").Append(Escape(creator)).Append("</xmp:CreatorTool>\n");
        if (document.Created is { } created)
        {
            var stamp = created.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + Offset(created, ":");
            text.Append("<xmp:CreateDate>").Append(stamp).Append("</xmp:CreateDate>\n<xmp:ModifyDate>").Append(stamp).Append("</xmp:ModifyDate>\n");
        }
        text.Append("</rdf:Description>\n");
        var schemas = new StringBuilder();
        for (var i = 0; i < document.Attachments.Count; i++) if (document.Attachments[i].Profile is { } profile) Invoice(text, schemas, document.Attachments[i].FileName, profile);
        Made(text, schemas, document);
        if (options.IsAccessible)
        {
            const string Name = "http://www.aiim.org/pdfua/ns/id/";
            text.Append("<rdf:Description rdf:about=\"\" xmlns:pdfuaid=\"").Append(Name).Append("\">\n<pdfuaid:part>1</pdfuaid:part>\n</rdf:Description>\n");
            if (standard != PdfStandard.Pdf17) Schema(schemas, "PDF/UA", Name, "pdfuaid", "internal", [("part", "Integer", "The part of ISO 14289 the file follows")]);
        }
        if (schemas.Length > 0)
            text.Append("<rdf:Description rdf:about=\"\" xmlns:pdfaExtension=\"http://www.aiim.org/pdfa/ns/extension/\"")
                .Append(" xmlns:pdfaSchema=\"http://www.aiim.org/pdfa/ns/schema#\" xmlns:pdfaProperty=\"http://www.aiim.org/pdfa/ns/property#\">\n")
                .Append("<pdfaExtension:schemas><rdf:Bag>").Append(schemas).Append("</rdf:Bag></pdfaExtension:schemas>\n</rdf:Description>\n");
        text.Append("</rdf:RDF>\n</x:xmpmeta>\n<?xpacket end=\"r\"?>");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>What IPTC calls the source of a document in which an AI had a part, or nothing.</summary>
    public static string? SourceType(DocumentOrigin origin) => origin switch
    {
        DocumentOrigin.WrittenByAI => "http://cv.iptc.org/newscodes/digitalsourcetype/trainedAlgorithmicMedia",
        DocumentOrigin.WrittenWithAI => "http://cv.iptc.org/newscodes/digitalsourcetype/compositeWithTrainedAlgorithmicMedia",
        _ => null,
    };

    /// <summary>Says what part an AI had in the document, in the words of the IPTC Photo Metadata Standard 2025.1. They are made for pictures, but no others are as widely read.</summary>
    private static void Made(StringBuilder text, StringBuilder schemas, Document document)
    {
        const string Name = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";
        var (source, system) = (SourceType(document.Origin), Clean(document.AISystem));
        if (source is null && system.Length == 0) return;
        var words = new List<(string, string, string)>(2);
        text.Append("<rdf:Description rdf:about=\"\" xmlns:Iptc4xmpExt=\"").Append(Name).Append("\">\n");
        if (source is not null)
        {
            text.Append("<Iptc4xmpExt:DigitalSourceType>").Append(source).Append("</Iptc4xmpExt:DigitalSourceType>\n");
            words.Add(("DigitalSourceType", "URI", "The type of the source of the document, from the IPTC vocabulary Digital Source Type"));
        }
        if (system.Length > 0)
        {
            text.Append("<Iptc4xmpExt:AISystemUsed>").Append(Escape(system)).Append("</Iptc4xmpExt:AISystemUsed>\n");
            words.Add(("AISystemUsed", "Text", "The AI engine or the model used to make the document"));
        }
        text.Append("</rdf:Description>\n");
        Schema(schemas, "IPTC Extension", Name, "Iptc4xmpExt", "external", System.Runtime.InteropServices.CollectionsMarshal.AsSpan(words));
    }

    /// <summary>Says that the document carries the data of an invoice.</summary>
    private static void Invoice(StringBuilder text, StringBuilder schemas, string fileName, FacturXProfile profile)
    {
        const string Name = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";
        (string Name, string Value, string Meaning)[] entries =
        [
            ("DocumentFileName", fileName, "The name of the attached XML file"), ("DocumentType", "INVOICE", "What the attached file is"), ("Version", "1.0", "The version of the standard for the attached file"),
            ("ConformanceLevel", profile switch
            {
                FacturXProfile.Minimum => "MINIMUM",
                FacturXProfile.BasicWithoutLines => "BASIC WL",
                FacturXProfile.Basic => "BASIC",
                FacturXProfile.EN16931 => "EN 16931",
                FacturXProfile.Extended => "EXTENDED",
                _ => "XRECHNUNG",
            }, "The profile of the attached file"),
        ];
        text.Append("<rdf:Description rdf:about=\"\" xmlns:fx=\"").Append(Name).Append("\">\n");
        foreach (var (name, value, _) in entries) text.Append("<fx:").Append(name).Append('>').Append(value).Append("</fx:").Append(name).Append(">\n");
        text.Append("</rdf:Description>\n");
        Schema(schemas, "Factur-X", Name, "fx", "external", [.. entries.Select(entry => (entry.Name, "Text", entry.Meaning))]);
    }

    /// <summary>Explains words that are not of PDF/A itself, as it asks.</summary>
    private static void Schema(StringBuilder text, string title, string uri, string prefix, string category, ReadOnlySpan<(string Name, string Type, string Meaning)> words)
    {
        text.Append("<rdf:li rdf:parseType=\"Resource\">\n<pdfaSchema:schema>").Append(title).Append("</pdfaSchema:schema>\n<pdfaSchema:namespaceURI>").Append(uri)
            .Append("</pdfaSchema:namespaceURI>\n<pdfaSchema:prefix>").Append(prefix).Append("</pdfaSchema:prefix>\n<pdfaSchema:property><rdf:Seq>\n");
        foreach (var (name, type, meaning) in words)
            text.Append("<rdf:li rdf:parseType=\"Resource\"><pdfaProperty:name>").Append(name).Append("</pdfaProperty:name><pdfaProperty:valueType>").Append(type).Append("</pdfaProperty:valueType>")
                .Append("<pdfaProperty:category>").Append(category).Append("</pdfaProperty:category><pdfaProperty:description>").Append(meaning).Append("</pdfaProperty:description></rdf:li>\n");
        text.Append("</rdf:Seq></pdfaSchema:property>\n</rdf:li>");
    }

    private static string Offset(DateTimeOffset time, string separator)
    {
        if (time.Offset == TimeSpan.Zero) return "Z";
        var offset = time.Offset.Duration();
        return (time.Offset < TimeSpan.Zero ? "-" : "+") + offset.Hours.ToString("00", CultureInfo.InvariantCulture) + separator + offset.Minutes.ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>Text without characters XML has no place for, so that both places can say the same.</summary>
    public static string Clean(string? value)
    {
        if (value is null) return "";
        var text = new StringBuilder(value.Length);
        foreach (var rune in value.ReplaceLineEndings("\n").EnumerateRunes()) if (rune.Value is >= ' ' and not (0xFFFE or 0xFFFF) or '\t' or '\n') text.Append(rune.ToString());
        return text.ToString();
    }

    private static string Escape(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
