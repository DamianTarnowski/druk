using System.Diagnostics;
using Bench;

#if QUESTPDF
Func<byte[]> make = QuestFiles.Invoice;
#elif MIGRADOC
Func<byte[]> make = MigraFiles.Invoice;
#else
Func<byte[]> make = DrukFiles.Invoice;
#endif

var clock = Stopwatch.StartNew();
try
{
    var file = make();
    var first = clock.Elapsed.TotalMilliseconds;
    clock.Restart();
    make();
    Console.WriteLine($"{file.Length} bytes, first {first:0} ms, next {clock.Elapsed.TotalMilliseconds:0} ms");
}
catch (Exception problem)
{
    for (Exception? one = problem; one is not null; one = one.InnerException) Console.WriteLine($"{one.GetType().Name}: {one.Message}");
}
