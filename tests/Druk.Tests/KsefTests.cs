using Druk.Fonts;

namespace Druk.Tests;

/// <summary>Files of KSeF from the package Druk.Ksef.</summary>
public class KsefTests
{
    /// <summary>For looking at pages: DRUK_KSEF names a folder with files, and DRUK_LOOK one to write PDF files to.</summary>
    [Fact]
    public void Look()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("DRUK_LOOK") is null, "DRUK_LOOK is not set.");
        var to = Directory.CreateDirectory(Environment.GetEnvironmentVariable("DRUK_LOOK")!).FullName;
        var said = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Environment.GetEnvironmentVariable("DRUK_KSEF")!, "*.xml", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (KsefFile.Read(File.ReadAllBytes(file)) is not KsefResult.Done done) { said.Add($"{file}: {KsefFile.Read(File.ReadAllBytes(file))}"); continue; }
            said.Add($"{Path.GetFileName(file)}: {string.Join("; ", done.Unshown)}");
            var result = done.ToDocument(Liberation.Sans, new() { KsefNumber = "5265877635-20250826-0100001AF629-AF", Language = Enum.Parse<KsefLanguage>(Environment.GetEnvironmentVariable("DRUK_LANG") ?? "Polish") }).ToPdf();
            if (result is PdfResult.Done pdf) File.WriteAllBytes(Path.Combine(to, Path.GetFileNameWithoutExtension(file) + ".pdf"), pdf.Bytes);
            else said.Add(result.ToString());
        }
        File.WriteAllLines(Path.Combine(to, "said.txt"), said);
    }
}
