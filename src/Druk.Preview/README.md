# Druk.Preview

Shows documents of [Druk](https://www.nuget.org/packages/Druk) without a PDF viewer: as SVG pictures of their pages, and live while you write a template.

## Pages as SVG

```csharp
using Druk;

switch (invoice.ToSvg())
{
    case SvgResult.Done done:
        foreach (var page in done.Pages) File.WriteAllBytes($"invoice-{page.Number}.svg", page.Bytes);
        break;
    case SvgResult.Rejected no:
        Console.WriteLine($"{no.Where}: {no.Message}");
        break;
}
```

- **It looks as the PDF does**, because it is made from the same pages: text, tables, pictures, drawings with gradients, charts, codes, watermarks. What cannot be laid out is refused here for the same reason as by `ToPdf` and with the same place. What concerns only a PDF file, such as its attachments and the rules of PDF/A, is checked by `ToPdf` alone.
- **It looks the same everywhere.** Letters are shapes from the fonts of the document. The words lie over them unseen, so they can be selected, copied and found.
- **Each page is one SVG 1.1 file** that needs nothing beside it: no fonts, no scripts, no styles. `page.ToString()` goes straight into HTML, and links inside the document lead from page to page there. When pages of several documents stand in one web page, give each its own `Prefix`.
- **The same document gives the same bytes** on every machine.
- A thumbnail is the first page without the words: `new SvgOptions { Pages = ..1, Text = false }`.

Photos are in every page that shows them, so a long document with a picture in its header takes more room than its PDF. `MaxBytes` keeps that within bounds. Put pages into HTML or an `<img>`; a link works only in the first.

## Live preview

```csharp
await Preview.ShowAsync(() => Invoice.Make(LoadOrder()));
```

Start the program with `dotnet watch` and it opens a page in the browser. Change the template, save, and the pages follow, in the same place and at the same size. When a change needs the program to start anew, the page waits for it.

- **Blocks** draws a line around every block. Point at one to see where in the document it is, `Body[3].Rows[2].Cells[0] #total`, and click to copy that.
- When the document is refused, the page lists every mistake with its place over the pages from before. When the template throws an exception, it shows that.
- Light and dark, page numbers, zoom, and the PDF itself one click away.

**It is a tool for the desk, not for a server.** It answers only this computer (`127.0.0.1`), turns away requests under any other name, and shows the text of exceptions to whoever sits at it. Keep it in a small program of its own or behind a switch such as `--preview`.

No dependencies but Druk. .NET 10 and 11; `ToSvg` works with trimming and NativeAOT.
