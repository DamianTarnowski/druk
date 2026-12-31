# Druk.Pages

Whole pages of PDF files for [Druk](https://www.nuget.org/packages/Druk): join files, take them apart, put pages in another order, turn them, draw one on another. It opens files that other programs made, damaged and encrypted ones too. Plain C#, no native code.

```
dotnet add package Druk.Pages --prerelease
```

## Joining

```csharp
using Druk.Pages;

if (PdfPages.Open(File.ReadAllBytes("invoice.pdf")) is OpenResult.Opened { Pages: var invoice } &&
    PdfPages.Open(File.ReadAllBytes("scan.pdf"), new() { Password = "secret" }) is OpenResult.Opened { Pages: var scan })
{
    PdfPages all = [.. invoice, .. scan[2..5], scan[0].Turned(90)];
    if (all.ToPdf() is PagesResult.Done done) File.WriteAllBytes("all.pdf", done.Bytes);
}
```

`PdfPages` is a list that never changes: it has a `Count`, each page has a `Size`, and parts of lists make new lists. `PdfPages.Join(files)` puts whole files one after another. What `Document.ToPdf()` returns opens like any other file.

## A stamp, page numbers

A stamp is a page that lies over another. Their upper left corners come together and nothing is made larger or smaller, whichever way the page below is turned.

```csharp
PdfPage Number(int number, PageSize size) => Pages(new Document
{
    Font = Liberation.Sans,
    Page = new() { Width = size.Width, Height = size.Height, Margins = 20, Footer = new Paragraph($"{number} / {all.Count}") { Align = Align.Right } },
    Body = [new Spacer(1)],
})[0];

PdfPages numbered = [.. all.Select((page, i) => page.With(over: Number(i + 1, page.Size)))];

static PdfPages Pages(Document document) => document.ToPdf() is PdfResult.Done made && PdfPages.Open(made.Bytes) is OpenResult.Opened opened ? opened.Pages : throw new InvalidOperationException();
```

## A letterhead

```csharp
var printed = Pages(letter).With(under: letterhead);
```

The first page of the letterhead goes under the first page of the letter, the second under the second, and the last one serves for all that remain. A scan or a page with a white background hides what lies under it.

## What stays and what does not

Pages look as they did. Pictures and fonts are copied as they are, once each. Links and bookmarks work when the page they lead to is in the new file. Notes, layers and what is hidden in them stay.

`Done.Lost` says what did not come along:

| | |
|---|---|
| `Signatures` | what a signature looks like stays, but it proves nothing any more |
| `Fields` | fields to fill in become part of the page, with what stood in them |
| `UnseenFields`, `UnseenNotes` | the file did not say how these look, so they are not on the page; other programs may have shown something |
| `Attachments` | files attached to the document, such as the data of an electronic invoice |
| `Structure`, `Standard` | tags for screen readers, and the claim to follow PDF/A or PDF/UA |
| `Actions` | scripts and buttons |
| `Links`, `Bookmarks` | those that led to pages which are not here |

A file that cannot be used is a `Rejected` with a reason, not an exception: `NotPdf`, `Damaged`, `NeedsPassword`, `UnknownEncryption`, `TooMuchWork`. `Opened.Repaired` says that the file was damaged and something may be missing; `Opened.Restricted` that its author asked not to change it or take it apart. Druk does not enforce that, and the new file is not encrypted.

It opens files of anybody without trust: loops, depth and unpacked data have a bound that depends on the length of the file. The same pages always give the same bytes. The whole file is held in memory.

It does not read text out of files, fill in forms, sign, encrypt or make files smaller.
