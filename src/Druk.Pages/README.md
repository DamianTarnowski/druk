# Druk.Pages

Whole pages of PDF files for [Druk](https://www.nuget.org/packages/Druk): join files, take them apart, put pages in another order, turn them, draw one on another, or make a bundle of them with contents, numbers and bookmarks. It opens files that other programs made, damaged and encrypted ones too. Plain C#, no native code.

```
dotnet add package Druk.Pages
```

## Joining

```csharp
using Druk.Pages;

if (PdfPages.Open(File.ReadAllBytes("invoice.pdf")) is OpenResult.Opened { Pages: var invoice } &&
    PdfPages.Open(File.ReadAllBytes("scan.pdf"), new() { Password = "secret" }) is OpenResult.Opened { Pages: var scan })
{
    PdfPages all = [.. invoice, .. scan[2..5], scan[0].Turned(90)]; // pages 3 to 5 of the scan, and its first page on its side
    if (all.ToPdf() is PagesResult.Done done) File.WriteAllBytes("all.pdf", done.Bytes);
}
```

`PdfPages` is a list that never changes: it has a `Count`, each page has a `Size`, and parts of lists make new lists. Like every list it counts from 0 and throws when there is no such page. `PdfPages.Join(files)` puts whole files one after another. What `Document.ToPdf()` returns opens like any other file.

## A stamp, page numbers

A stamp is a page that lies over another. Their upper left corners come together and nothing is made larger or smaller, whichever way the page below is turned.

```csharp
// all is the PdfPages from above; using Druk and Druk.Fonts as well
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

## A bundle: contents, stamps, bookmarks, parts

Several files that are handed in as one, such as the enclosures to a claim:

```csharp
var bundle = new Bundle
{
    Font = Liberation.Sans,
    Title = "Enclosures to the claim",
    Enclosures =
    [
        new("Contract of 3 May 2026", File.ReadAllBytes("contract.pdf")),
        new("Photographs of the road", File.ReadAllBytes("scan.pdf")) { Password = "secret" },
        new("Invoice", invoice), // PdfPages that are open already, or some of them, such as invoice[..2]
    ],
    MaxBytes = 10_000_000, // leave it out for one file, however large
};
switch (bundle.ToPdf())
{
    case BundleResult.Done done:
        foreach (var (i, part) in done.Parts.Index()) File.WriteAllBytes($"enclosures-{i + 1}.pdf", part.Bytes);
        break;
    case BundleResult.Rejected no:
        Console.Error.WriteLine($"{no.Reason}: {no.Message}");
        break;
}
```

It begins with a list of all enclosures and their pages, each a link. Every page has a small label in its upper right corner, "Enclosure 3, page 2 of 5" and the number of the page in the bundle, fitted to the size of the page and the way it is turned. Every enclosure has a bookmark with the old ones of its file below it, and the reader shows the numbers that stand on the paper. The contents are counted too, so page 14 of a bundle in one file is the fourteenth in any program.

You say the words, the library the numbers:

```csharp
Words = new() { Name = "Załącznik", Pages = "Strony", Stamp = page => $"Załącznik nr {page.Enclosure}, str. {page.Number} z {page.Count}" },
```

`Bundle.Stamp` takes any block of Druk for a look of your own, `StampAtFoot` moves the stamp down, and `Contents` changes the list or replaces it: `Contents = contents => contents.ToDocument() with { Page = … }`. In a document of your own an entry leads to its enclosure with `Inline name = entry.Address is { } address ? new Link(address, entry.Name) : entry.Name`: with several parts, those in another file have no address.

With `MaxBytes` there are as many files as it takes. A new one starts with an enclosure, and only an enclosure that is too large alone is divided between its pages. Each file opens on its own and has the whole list, which says in which part everything is; links work for what is in the same file. The numbers go on from one part to the next. A single page that is too large does not stop the rest: it gets a part of its own with `TooLarge` set.

A file that does not open, because it is damaged or has a password, is a `Rejected` with all such files in `Unopened`, each with its reason, and you decide. To go on without them:

```csharp
var skipped = no.Unopened.Select(one => one.Number).ToHashSet(); // counted from 1
bundle = bundle with { Enclosures = [.. bundle.Enclosures.Where((_, i) => !skipped.Contains(i + 1))] };
```

`Done.Lost` says for each enclosure what did not come along; most often that is a signature, so send signed files as they are too. The label covers what is under it. A bundle is plain PDF, not PDF/A.

## What stays and what does not

Pages look as they did. Pictures and fonts are copied as they are, once each. Links and bookmarks work when the page they lead to is in the new file, and those that lead to an address stay. Notes, layers and what is hidden in them stay.

`Done.Lost` says what did not come along:

| | |
|---|---|
| `Signatures` | what a signature looks like stays, but it proves nothing any more |
| `Fields` | fields to fill in become part of the page, with what stood in them |
| `UnseenFields`, `UnseenNotes` | the file did not say how these look, so they are not on the page; other programs may have shown something |
| `Attachments` | files attached to the document, such as the data of an electronic invoice |
| `Structure`, `Standard` | tags for screen readers, and the claim to follow PDF/A or PDF/UA |
| `Actions` | scripts and buttons, and what films, sounds and 3D models do: of these the picture stays |
| `Links`, `Bookmarks` | those that led to pages which are not here |
| `PageNumbers` | numbers that the reader showed, such as i, ii and iii; the new pages are counted from 1 |

A file that cannot be used is a `Rejected` with a reason, not an exception: `NotPdf`, `Damaged`, `NeedsPassword`, `UnknownEncryption`, `TooMuchWork`. `Opened.Repaired` says that the file was damaged and something may be missing; `Opened.Restricted` that its author asked not to change it or take it apart. Druk does not enforce that, and the new file is not encrypted.

It opens files of anybody without trust: loops, depth and unpacked data have a bound that depends on the length of the file. The same pages always give the same bytes. The whole file is held in memory.

It does not read text out of files, fill in forms, sign, encrypt or make files smaller.
