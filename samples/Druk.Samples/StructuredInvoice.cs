using Druk.Fonts;

namespace Druk.Samples;

/// <summary>An invoice in the XML of KSeF, the Polish national system of e-invoices, as pages. The companies do not exist.</summary>
public static class StructuredInvoice
{
    public static Document Make()
    {
        using var file = typeof(StructuredInvoice).Assembly.GetManifestResourceStream("structured-invoice.xml")!;
        var xml = new byte[file.Length];
        file.ReadExactly(xml);
        return KsefFile.Read(xml) is KsefResult.Done done
            ? done.ToDocument(Liberation.Sans, new() { KsefNumber = "1234563218-20260216-0A1B2C3D4E5F-6A", Accepted = new(2026, 2, 16), Environment = KsefEnvironment.Test, Accent = Colour.Hex("#0f766e") })
            : throw new InvalidDataException("The sample is no invoice.");
    }
}
