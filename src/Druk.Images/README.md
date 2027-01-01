# Druk.Images

Draws the pages of a [Druk](https://www.nuget.org/packages/Druk) document as PNG pictures, in plain C#: no browser, no native library, the same bytes on every machine.

```csharp
if (document.ToImages(new() { Width = 1200 }) is ImageResult.Done done)
    foreach (var page in done.Pages)
        File.WriteAllBytes($"page-{page.Number}.png", page.Png);

// the first page alone, small, for a list of files
if (document.ToThumbnail(300) is ImageResult.Done { Pages: [var first, ..] })
    return Results.Bytes(first.Png, "image/png");
```

It draws the documents that Druk makes, not PDF files of others.

## What for

- **Thumbnails and previews**: a list of invoices, a chat, a phone. `ToThumbnail` lays out only the beginning of a long document, unless the first page says how many pages there are or on which one something stands.
- **A language model that writes documents** can look at the page and mend what looks wrong. [`Druk.Tool`](https://www.nuget.org/packages/Druk.Tool) does this over MCP.
- **Tests** that notice when a page looks different: the bytes change only when the page does.

## What you get

The pages look as the PDF does: text, tables, charts, drawings, gradients, photos, emoji, watermarks. What cannot be laid out is refused with the same reason as by `ToPdf`, in `ImageResult.Rejected`. What concerns only a PDF file, such as its attachments and the rules of PDF/A, is checked by `ToPdf` alone.

- `Width` in pixels, or `Dpi`. Small print on an A4 page can be read from about 1000 pixels.
- `Pages`, such as `..3` or `^1..`.
- `Paper = null` leaves the background clear.
- `KeepPixels` keeps red, green, blue and opacity as bytes, for writing a JPEG or a WebP file with another library.
- `MaxPixelsPerPage`, `MaxPixels` and `MaxPages` bound the work for documents from strangers.

Text stands on whole rows of pixels and thin lines on whole pixels, as in a browser, so that small print stays sharp. A line may therefore lie up to half a pixel from where the PDF has it.

Colours are sRGB. A photo with a colour profile, as phones take them, is turned into sRGB; only profiles made of large tables, which scanners and printers have, are left aside.
