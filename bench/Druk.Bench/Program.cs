using System.Diagnostics;
using System.Globalization;
using Bench;

// dotnet run -c Release --project bench/Druk.Bench [folder for the files]
// Every measurement is a process of its own, so none of them warms the others up and the memory is that of one library.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
(string Name, Func<byte[]> Make)[] makers =
[
    ("Druk invoice", DrukFiles.Invoice), ("QuestPDF invoice", QuestFiles.Invoice), ("MigraDoc invoice", MigraFiles.Invoice),
    ("Druk report", DrukFiles.Report), ("QuestPDF report", QuestFiles.Report), ("MigraDoc report", MigraFiles.Report),
    ("Druk.Docx invoice", DrukFiles.InvoiceInWord), ("Druk.Docx report", DrukFiles.ReportInWord),
];

if (args is ["run", var wanted, .. var rest])
{
    var make = makers.Single(maker => maker.Name == wanted).Make;
    var clock = Stopwatch.StartNew();
    var file = make();
    var first = clock.Elapsed.TotalMilliseconds;
    var peak = Peak();
    var (times, allocated) = (new List<double>(), new List<long>());
    for (var total = Stopwatch.StartNew(); times.Count < 200 && total.Elapsed < TimeSpan.FromSeconds(6);)
    {
        var before = GC.GetTotalAllocatedBytes(precise: true);
        clock.Restart();
        make();
        times.Add(clock.Elapsed.TotalMilliseconds);
        allocated.Add(GC.GetTotalAllocatedBytes(precise: true) - before);
    }
    times.Sort();
    allocated.Sort();
    if (rest is [var folder]) File.WriteAllBytes(Path.Combine(folder, wanted.Replace(' ', '-') + (wanted.Contains("Docx") ? ".docx" : ".pdf")), file);
    Console.WriteLine($"| {wanted} | {first:0} | {times[times.Count / 2]:0.0} | {file.Length / 1024.0:0} | {allocated[allocated.Count / 2] / 1048576.0:0.0} | {peak / 1048576.0:0} |");
    return;
}

if (args is [var target]) Directory.CreateDirectory(target);
Console.WriteLine("| | First, ms | Next (median), ms | File, KB | Allocated by .NET (median), MB | Peak memory of the process after the first, MB |\n|---|---|---|---|---|---|");
foreach (var (name, _) in makers)
{
    using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [.. Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet" ? [typeof(DrukFiles).Assembly.Location] : Array.Empty<string>(), "run", name, .. args]))!;
    process.WaitForExit();
}

static long Peak()
{
    using var self = Process.GetCurrentProcess();
    return self.PeakWorkingSet64;
}
