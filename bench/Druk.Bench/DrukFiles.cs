using Druk;

namespace Bench;

internal static class DrukFiles
{
    public static byte[] Invoice() => Print(Druk.Samples.Invoice.Make(30));

    public static byte[] Report() => Print(Druk.Samples.Report.Make());

    public static byte[] InvoiceInWord() => Write(Druk.Samples.Invoice.Make(30));

    public static byte[] ReportInWord() => Write(Druk.Samples.Report.Make());

    private static byte[] Write(Document document) => ((DocxResult.Done)document.ToDocx()).Bytes;

    private static byte[] Print(Document document) => ((PdfResult.Done)document.ToPdf()).Bytes;

    public static Stream Font(string name) => typeof(Druk.Fonts.Liberation).Assembly.GetManifestResourceStream(name)!;
}
