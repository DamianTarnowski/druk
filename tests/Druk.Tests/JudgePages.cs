using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Druk.Pages;

namespace Druk.Tests;

/// <summary>
/// Opens the PDF files of other people in the folder DRUK_PDFS and writes them anew for eng/judge_pages.py: as they are, with an empty page drawn over each page,
/// and each page drawn on an empty one. All three have to look like the file they came from.
/// </summary>
public class JudgePages
{
    /// <summary>A page of this size with nothing on it.</summary>
    internal static PdfPage Blank(PageSize size) => Assert.IsType<OpenResult.Opened>(PdfPages.Open(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture,
        $"%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Type /Pages /Kids [3 0 R] /Count 1>> endobj\n3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 {size.Width} {size.Height}]>> endobj\ntrailer <</Root 1 0 R>>")))).Pages[0];

    [Fact]
    public void Others()
    {
        var (folder, given) = (Environment.GetEnvironmentVariable("DRUK_JUDGE") ?? "", Environment.GetEnvironmentVariable("DRUK_PDFS") ?? "");
        Assert.SkipWhen(folder.Length == 0 || given.Length == 0, "DRUK_JUDGE or DRUK_PDFS is not set.");
        folder = Directory.CreateDirectory(Path.Combine(folder, "pages")).FullName;
        var said = new ConcurrentBag<string>();
        Parallel.ForEach(Directory.EnumerateFiles(given, "*.pdf"), new ParallelOptions { MaxDegreeOfParallelism = 6 }, path =>
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var clock = Stopwatch.StartNew();
            try
            {
                var password = File.Exists(path + ".password") ? File.ReadAllText(path + ".password") : null;
                if (PdfPages.Open(File.ReadAllBytes(path), new() { Password = password }) is not OpenResult.Opened { Pages: var pages } opened)
                {
                    said.Add($"{name}\t{PdfPages.Open(File.ReadAllBytes(path), new() { Password = password })}");
                    return;
                }
                var open = clock.Elapsed.TotalMilliseconds;
                var lost = Write("copy", pages);
                var copied = clock.Elapsed.TotalMilliseconds - open;
                Write("over", pages.With(over: Blank(new(100, 100))));
                Write("form", [.. pages.Select(page => Blank(page.Size).With(over: page))]);
                said.Add(string.Create(CultureInfo.InvariantCulture, $"{name}\tfine\t{pages.Count}\t{(opened.Repaired ? "repaired " : "")}{(opened.Encrypted ? "encrypted " : "")}{(opened.Restricted ? "restricted" : "")}\t{lost}\t{open:0} {copied:0} {clock.Elapsed.TotalMilliseconds:0}"));
            }
            catch (Exception problem) when (problem is not OutOfMemoryException)
            {
                said.Add($"{name}\tEXCEPTION {problem.ToString().ReplaceLineEndings(" ")}");
            }

            string Write(string kind, PdfPages some)
            {
                var result = some.ToPdf();
                if (result is not PagesResult.Done done) return $"{kind}: {result}";
                File.WriteAllBytes(Path.Combine(folder, $"{name}.{kind}.pdf"), done.Bytes);
                return string.Join(' ', done.Lost);
            }
        });
        File.WriteAllLines(Path.Combine(folder, "said.txt"), said.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(said, line => line.Contains("EXCEPTION", StringComparison.Ordinal));
    }
}
