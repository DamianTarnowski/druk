using System.Diagnostics;
using Druk;
using Druk.Pages;
using Druk.Samples;
using Invoice = Druk.Samples.Invoice; // and not the one of Druk.Invoices

// Shows one of the samples in the browser and follows the changes in its code: dotnet watch --project samples/Druk.Samples -f net11.0 -- --preview [invoice]
if (args is ["--preview", .. var wanted])
{
    await Preview.ShowAsync(() => (wanted is [var one, ..] ? one : "") switch
    {
        "letter" => Letter.Make(), "agreement" => Agreement.Make(), "report" => Report.Make(), "specimen" => Specimen.Make([]), "handbook" => Handbook.Make(), "statement" => Statement.Make(),
        "graphics" => Graphics.Make(), "charts" => Charts.Make(), "inspection" => Inspection.Make(), "proposal" => Proposal.Make(), "formulas" => Formulas.Make(), "electronic" => ElectronicInvoice.Make(), "structured" => StructuredInvoice.Make(), "official" => OfficialForm.Make(), _ => Invoice.Make(),
    });
    return 0;
}

// Writes the sample documents to a folder: dotnet run -c Release --project samples/Druk.Samples -- folder [pictures...]
var folder = args.Length > 0 ? args[0] : "artifacts/samples";
Directory.CreateDirectory(folder);
var pictures = args.Skip(1).Select(path => Picture.Load(File.ReadAllBytes(path))).ToArray();
(string Name, Func<Document> Make)[] samples = [("invoice", () => Invoice.Make()), ("invoice-long", () => Invoice.Make(90)), ("letter", Letter.Make), ("agreement", Agreement.Make), ("report", () => Report.Make()), ("specimen", () => Specimen.Make(pictures)), ("electronic", ElectronicInvoice.Make), ("handbook", Handbook.Make), ("statement", Statement.Make), ("graphics", Graphics.Make), ("charts", Charts.Make), ("inspection", Inspection.Make), ("proposal", Proposal.Make), ("formulas", Formulas.Make), ("structured", StructuredInvoice.Make), ("official", OfficialForm.Make),
    ("answer-report", () => Answers.Make(Answers.Report)), ("answer-offer", () => Answers.Make(Answers.Offer)), ("answer-note", () => Answers.Make(Answers.Note)), ("answer-comparison", () => Answers.Make(Answers.Comparison))];
var failed = 0;
foreach (var (name, make) in samples)
    foreach (var standard in name == "electronic" ? new[] { PdfStandard.PdfA3b, PdfStandard.PdfA3u, PdfStandard.PdfA3a } : [PdfStandard.Pdf17, PdfStandard.PdfA2b, PdfStandard.PdfA2u, PdfStandard.PdfA2a])
    {
        var clock = Stopwatch.GetTimestamp();
        switch (make().ToPdf(new() { Standard = standard }))
        {
            case PdfResult.Done done:
                var time = Stopwatch.GetElapsedTime(clock);
                File.WriteAllBytes(Path.Combine(folder, $"{name}-{standard}.pdf"), done.Bytes);
                Console.WriteLine($"{name}-{standard}: {done.Pages} pages, {done.Bytes.Length:N0} bytes, {time.TotalMilliseconds:0} ms");
                break;
            case PdfResult.Rejected rejected:
                failed++;
                Console.WriteLine($"{name}-{standard}: {rejected.Reason}: {rejected.Message}");
                break;
        }
        if (standard is not (PdfStandard.Pdf17 or PdfStandard.PdfA3b)) continue;
        clock = Stopwatch.GetTimestamp();
        switch (make().ToSvg())
        {
            case SvgResult.Done done:
                Console.WriteLine($"{name} as SVG: {done.Pages.Count} pages, {done.Pages.Sum(page => (long)page.Bytes.Length):N0} bytes, {Stopwatch.GetElapsedTime(clock).TotalMilliseconds:0} ms");
                foreach (var page in done.Pages.Take(3)) File.WriteAllBytes(Path.Combine(folder, $"{name}-{page.Number}.svg"), page.Bytes);
                break;
            case SvgResult.Rejected rejected:
                failed++;
                Console.WriteLine($"{name} as SVG: {rejected.Reason}: {rejected.Message}");
                break;
        }
        clock = Stopwatch.GetTimestamp();
        switch (make().ToDocx())
        {
            case DocxResult.Done done:
                File.WriteAllBytes(Path.Combine(folder, $"{name}.docx"), done.Bytes);
                Console.WriteLine($"{name}.docx: {done.Bytes.Length:N0} bytes, {Stopwatch.GetElapsedTime(clock).TotalMilliseconds:0} ms");
                foreach (var change in done.Changes) Console.WriteLine($"    {change.Where}: {change.Message}");
                break;
            case DocxResult.Rejected rejected:
                failed++;
                Console.WriteLine($"{name}.docx: {rejected.Reason}: {rejected.Message}");
                break;
        }
    }
foreach (var (name, make) in new (string, Func<PagesResult>)[] { ("letterhead", Together.Letterhead), ("stamped", Together.Stamped) })
{
    var clock = Stopwatch.GetTimestamp();
    if (make() is PagesResult.Done done)
    {
        var time = Stopwatch.GetElapsedTime(clock);
        File.WriteAllBytes(Path.Combine(folder, $"{name}.pdf"), done.Bytes);
        Console.WriteLine($"{name}: {done.Pages} pages, {done.Bytes.Length:N0} bytes, {time.TotalMilliseconds:0} ms");
    }
    else failed++;
}
foreach (var (name, most) in new (string, long?)[] { ("enclosures", null), ("enclosures-divided", 60_000) })
{
    var clock = Stopwatch.GetTimestamp();
    if (Together.Enclosures(most) is BundleResult.Done done)
    {
        var time = Stopwatch.GetElapsedTime(clock);
        foreach (var (i, part) in done.Parts.Index())
        {
            File.WriteAllBytes(Path.Combine(folder, done.Parts.Count == 1 ? $"{name}.pdf" : $"{name}-{i + 1}.pdf"), part.Bytes);
            Console.WriteLine($"{name}, part {i + 1}: {part.Pages} pages, {part.Bytes.Length:N0} bytes{(part.TooLarge ? ", too large" : "")}, {time.TotalMilliseconds:0} ms for all");
        }
    }
    else failed++;
}
return failed;
