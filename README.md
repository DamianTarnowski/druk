# Druk

[![Tests](https://github.com/DamianTarnowski/druk/actions/workflows/tests.yml/badge.svg?branch=main)](https://github.com/DamianTarnowski/druk/actions/workflows/tests.yml) [![NuGet](https://img.shields.io/nuget/v/Druk)](https://www.nuget.org/packages/Druk) [![Downloads](https://img.shields.io/nuget/dt/Druk)](https://www.nuget.org/packages/Druk) [![License](https://img.shields.io/badge/license-Apache--2.0-blue)](https://github.com/DamianTarnowski/druk/blob/main/LICENSE)

Invoices, letters and reports as PDF and PDF/A, for .NET 10 and 11. *Druk* is Polish for "print".

```
dotnet add package Druk
dotnet add package Druk.Fonts.Liberation
```

```csharp
using Druk;
using Druk.Fonts;

var invoice = new Document
{
    Font = Liberation.Sans,
    Title = "Invoice 2026/147",
    Language = "en-GB",
    Page = new() { Footer = new Paragraph("Page ", new PageNumber(), " of ", new PageCount()) { Align = Align.Right } },
    Body =
    [
        new Heading(1, "Invoice 2026/147"),
        new Row("Signpost Ltd\n12 Mill Lane, York", "Upper Springs Council\n1 Church Square"),
        new Table(Width.Share(), Width.Auto, new(Width.Auto, Align.Right))
        {
            Header = [new("Item", "Quantity", "Price")],
            Rows = [new("Road sign", "8", "£1,498.72"), new("Fitting", "22", "£10,164.88")],
            RowLine = new(0.5, Colour.Grey(200)),
        },
        new Paragraph("To pay: ", new Text("£11,663.60", TextStyle.Strong)) { Align = Align.Right },
        new QrCode("https://example.com/pay/147"),
    ],
};

if (invoice.ToPdf(new() { Standard = PdfStandard.PdfA2b }) is PdfResult.Done pdf) File.WriteAllBytes("invoice.pdf", pdf.Bytes);
```

![The cover of an offer, an invoice, a letter, a page of charts, two pages of a handbook, a statement and the report of an inspection](https://raw.githubusercontent.com/DamianTarnowski/druk/main/docs/samples.png)

- **A document is plain data**: a tree of immutable records. Two that are built of the same parts are equal, so you can build, compare and test them like any other value.
- **The same document gives the same bytes** on Windows, Linux and macOS, x64 and ARM. Nothing comes from a clock, a random number or the fonts of the system.
- **Nothing goes wrong quietly.** A character that no font has, a table that does not add up or a link to nowhere is a refusal that says why and where (`Body[2].Rows[17].Cells[3]`), not a question mark on the paper and not an exception.

## What it does

| | |
|---|---|
| Layout | rows, frames, lists, text in several columns, watermarks, a cover or anything else under the page; the first of several variants that fits |
| Tables | merged cells, a header on every page and at its bottom the sum of the page and what is carried forward, headings of groups that come back on the next page, numbers lined up at the decimal mark, rows that stay with the one before, so that no total stands alone on a new page |
| Books and reports | numbered headings, a table of contents, "see page 12" and "see section 2.3" that are always true, notes at the foot of the page, the title of the section in the header, page numbers in Roman numerals or from any number, other headers and margins on left and right pages, chapters that begin on the right |
| Text | TrueType, OpenType and variable fonts (`.ttf`, `.otf`) cut down to what is used, kerning, ligatures, small capitals and old-style figures, fallback fonts, emoji in colours, justified text with line breaks chosen for the whole paragraph, words divided in 12 languages, no single lines left at the end or top of a page |
| Polish, Czech, Slovak | no line ends with a one-letter word; in Polish, amounts, a day with its month and references such as *art. 15* stay in one piece |
| Pictures | JPEG goes in without a loss, PNG with transparency, raw pixels |
| Drawings | shapes, gradients and words; logos, icons and charts from SVG files, words included, also in a line of text; QR codes, Code 128, GS1-128, EAN-13 and EAN-8 |
| Contracts and letters | two versions compared word by word, on the page and as tracked changes of Word; comments; blanks that are filled in later, and a refusal to send out what still has some |
| File | PDF 1.7, PDF/A-2 and 3 (a, b and u), attached files, electronic invoices as Factur-X (ZUGFeRD 2), bookmarks, links, metadata, a password (AES-256) |
| For everybody | PDF/UA-1: with one option the file says what is a heading, a table or a picture, so that it can be read aloud |

## Packages

| | |
|---|---|
| `Druk` | everything above, with nothing underneath |
| [`Druk.Charts`](https://www.nuget.org/packages/Druk.Charts) | bars, lines, shares of a whole and small lines in tables, drawn as shapes |
| [`Druk.Math`](https://www.nuget.org/packages/Druk.Math) | formulas written as in LaTeX, in a line of text or on their own |
| [`Druk.Invoices`](https://www.nuget.org/packages/Druk.Invoices) | electronic invoices (Factur-X, ZUGFeRD, XRechnung): the same data give the XML and the pages |
| [`Druk.Ksef`](https://www.nuget.org/packages/Druk.Ksef) | invoices of KSeF, the Polish national system, as pages that people like to read: FA(3), FA(2) and the official receipt |
| [`Druk.Xsd`](https://www.nuget.org/packages/Druk.Xsd) | official XML files as pages, by the words of their schemas (XSD): Polish financial statements, PIT-11, CIT-8, VAT-UE, JPK, and any other form whose schema has words |
| [`Druk.AI`](https://www.nuget.org/packages/Druk.AI) | a document from the JSON of a language model: a schema for the model, the layout by Druk, and a list of what to mend when something is wrong |
| [`Druk.Images`](https://www.nuget.org/packages/Druk.Images) | pages as PNG: thumbnails, previews, and pictures by which a model can see what it has made |
| [`Druk.Markdown`](https://www.nuget.org/packages/Druk.Markdown) | Markdown, such as the answer of a language model, as blocks of a document |
| [`Druk.Docx`](https://www.nuget.org/packages/Druk.Docx) | the same document as a Word file to go on editing: styles, numbering, notes, tables, headers and footers of Word. And the other way: opens Word files that others have made, compares two of them, and puts changes and comments in as tracked changes |
| [`Druk.Signing`](https://www.nuget.org/packages/Druk.Signing) | electronic signatures, PAdES B-B, B-T, B-LT and B-LTA. PDF/A and PDF/UA stay valid |
| [`Druk.Pages`](https://www.nuget.org/packages/Druk.Pages) | whole pages of PDF files that already exist: joining, splitting, stamps, letterheads, bundles with contents and bookmarks |
| [`Druk.Preview`](https://www.nuget.org/packages/Druk.Preview) | pages as SVG for browsers and thumbnails, and a live preview while you write a template |
| [`Druk.Tool`](https://www.nuget.org/packages/Druk.Tool) | a command that makes PDF, Word and PNG files from Markdown with charts and formulas, reads, changes and compares Word files, and an MCP server that does it for language models and shows them the pages |
| `Druk.Fonts.Liberation`, `Druk.Fonts.Emoji`, `Druk.Hyphenation` | fonts as wide as Arial, Times New Roman and Courier New; emoji; where words are divided in Dutch, English, French, German, Italian, Lithuanian, Polish, Portuguese, Slovak, Spanish and Ukrainian |

All of them are plain C# and depend on nothing but one another. The libraries work with trimming and NativeAOT.

Coming from another library? [From QuestPDF](https://github.com/DamianTarnowski/druk/blob/main/docs/from-questpdf.md) and [from MigraDoc](https://github.com/DamianTarnowski/druk/blob/main/docs/from-migradoc.md) show how the same things are written here, and what is missing.

## Examples

An invoice that carries its own data for the program of the buyer:

```csharp
var electronic = invoice with { Attachments = [Attachment.FacturX(xml, FacturXProfile.EN16931)] };
var result = electronic.ToPdf(new() { Standard = PdfStandard.PdfA3b });
```

You bring the XML; Druk puts it in and says in the file what it is. It does not compare the two, so they have to come from the same data. With `Druk.Invoices` they do: it makes the XML and the pages from one invoice, and lists what the rules of EN 16931 or XRechnung would not accept.

Every page of a long table can end with sums. The function is told which rows stand on the page:

```csharp
new Table(Width.Share(), new(Width.Auto) { LineUpAt = '.' })
{
    Header = [new("Item", "Price")],
    Rows = [.. items.Select(item => new TableRow(item.Name, Money(item.Price)))],
    Footer = part => [new(part.IsLast ? "Total" : "Carried forward", Money(items.Take(part.SoFar).Sum(item => item.Price)))],
}
```

Icons, formulas, small charts and pictures (`InlineImage`) stand in a line like letters, and a chapter can begin its own numbers:

```csharp
new PageBreak(new() { Numbers = NumberStyle.LowerRoman, FirstNumber = 1, Footer = new Paragraph(new PageNumber()) { Align = Align.Centre } }),
new Paragraph(new InlineDrawing(tick with { Height = 9 }, 1), " The brakes work", new Footnote("Tested on 4 May 2026.")),
```

Two versions of a contract, compared word by word:

```csharp
var compared = second.ChangesSince(first, author: "Robin Example");
var page = compared.Document.ToPdf();                              // new words are blue and underlined, old ones red and struck out
var word = compared.Document.ToDocx();                              // tracked changes, to accept or to reject one by one
foreach (var change in compared.Changes) Console.WriteLine($"{change.Section}: {change.Before} -> {change.After}");
```

![A Polish settlement in two versions: amounts and days that are struck out with the new ones beside them, a clause that is gone, the clauses behind it with their new numbers, and a reference that has followed](https://raw.githubusercontent.com/DamianTarnowski/druk/main/docs/comparison.png)

Documents are data, so nothing has to be guessed from pages: tables are compared row by row, numbers and dates stay whole, and headings, points and totals keep the numbers of the version they belong to.

The enclosures to a letter as one file, with a list of contents, "Enclosure 2, page 3 of 7" on every page and a bookmark for each (`Druk.Pages`):

```csharp
var bundle = new Bundle { Font = Liberation.Sans, Title = "Enclosures", Enclosures = [new("Contract", contract), new("Photographs", scan)], MaxBytes = 10_000_000 };
if (bundle.ToPdf() is BundleResult.Done done) foreach (var part in done.Parts) Send(part.Bytes); // several files when one would be too large; part.TooLarge when a single page is
```

The contract that the other side has sent, back to them as the same Word file with changes that everybody can see (`Druk.Docx`):

```csharp
if (WordFile.Open(theirs) is WordOpenResult.Opened(var file))
{
    WordEdit[] edits = [new WordEdit.Replace(12, "14 days") { Old = "30 days", Comment = "As we agreed on the phone." }]; // or compare it with another version: var (edits, notices) = file.ChangesTo(newer), and show the notices too
    if (file.Revise(edits, new() { Author = "A. Lawyer" }) is WordReviseResult.Done done) Send(done.Bytes);
}
```

What such a file says, for people, a search or a language model, with the numbers that Word writes before the clauses, article 417¹ that is not article 4171, and who has changed what:

```csharp
string words = file.ToText();
string all = file.ToText(new() { Markdown = true, Changes = true, Comments = true }); // The rent is {--5,000--}{++5,500++}{>>Ada Lovelace<<} a month.
var passages = file.ToPassages(3000); // for a search by meaning (RAG): cut at headings and clauses, each with the numbers of its paragraphs
```

It does not turn HTML into PDF or make forms. Text that runs from right to left or whose letters join or change places, such as Arabic, Hebrew and Devanagari, is refused rather than set wrong. Variable fonts with PostScript outlines do not work.

## With language models

- **A model that writes C#** gets [llms.txt](https://github.com/DamianTarnowski/druk/blob/main/llms.txt), which is in the package too: how to think of Druk, with tested recipes and the types of all packages, in some 20,000 tokens.
- **A model that writes documents** in your program answers with JSON by the schema of `Druk.AI`, or with Markdown for `Druk.Markdown`. It says what stands in the document. Druk adds up the columns, writes numbers and dates as the language has them and decides how it looks. What cannot be printed comes back as sentences that the model understands, each with its place.
- **A model that changes a document** says only what changes, by a schema of its own, and Druk marks what is new and what is gone, in a PDF or as tracked changes of Word, for somebody to agree to. Give it a list of sources, and it can cite no others. It writes `{{name of the buyer}}` for what it need not know.
- **A model that works on a contract from the other side** gets the Word file as numbered text and answers with changes and comments. Druk puts them into that very file as tracked changes and leaves the rest alone byte by byte, so everybody goes on in Word as they are used to.
- **An assistant**, such as Claude, makes PDF and Word files by itself through the MCP server in `Druk.Tool`, and sees small pictures of the pages to check its work.
- **A model that reads documents** gets them as text: `ToMarkdown()` of `Druk.AI` writes any document of Druk as Markdown, and `WithMarkdown()` puts that text into the PDF beside the pages.
- **What an AI wrote can say so.** `Document.Origin` puts the mark for machines into the metadata, and one option prints a line for people.

```csharp
switch (DocumentJson.Read(answer, new() { Font = Liberation.Sans }))
{
    case DocumentJsonResult.Done done: return done.Document.ToPdf();
    case DocumentJsonResult.Rejected rejected: return await AskAgain(rejected.Message); // "- $.blocks[3].rows[1]: ..."
}
```

## A document that can be tested

A template is code, so it can be tested like code. The result says where every block with an `Id` stands, and a refusal has not only the first mistake but up to twenty more in `Others`:

```csharp
// in the invoice: new Paragraph("Fitting") { Id = "last item" } and new Paragraph("To pay: ", …) { Id = "total" }
var done = (PdfResult.Done)invoice.ToPdf();
Assert.Equal(done.Areas["last item"][^1].Page, done.Areas["total"][0].Page); // the total stands with the last item
Assert.Empty(done.Shortened);                                                // no name was cut off by MaxLines
Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(done.Bytes)));    // the same bytes on every machine
```

`PdfOptions.ShowBlocks` draws a thin line around every block, to see why a page looks as it does.

## Nothing underneath

Plain C#: no packages, no native libraries and no `unsafe`. It runs wherever .NET does and works with trimming and NativeAOT, where a new process has its first invoice after 4 ms on an Apple M2. How it compares with QuestPDF and MigraDoc, for better and for worse, and which programs check its files, is in [docs/roadmap.md](https://github.com/DamianTarnowski/druk/blob/main/docs/roadmap.md).

Fonts, `.ttf` and `.otf`, work through `Font.Load`, unless their licence forbids putting a part of them into a document; from a collection (`.ttc`), `Font.Load(file, "Helvetica-Bold")` takes one. A variable one gives all its weights: `font.At(("wght", 650))`.

## The other way round

[Skan](https://github.com/DamianTarnowski/skan) reads files instead of writing them: the text of PDF, Office, HTML and mail files, for search and for language models, also in plain C#.

## Versions

Druk follows [semantic versioning](https://semver.org). Within 1.x, what compiles goes on compiling and what runs goes on running, and a test watches over every public name. That is a promise about the code that you write and not about age: work on Druk began on 30 December 2026, so it has passed many checks, which the roadmap lists, but it does not have years of use behind it.

- New blocks, properties, reasons and other values of enumerations come in minor versions, so give a `switch` over them a `default`. Of the types of Druk only `Canvas` is for deriving your own from.
- **Pages may change in a minor version** when a mistake in the layout is mended: where a line or a page ends, and with it the bytes. One version always gives the same bytes. Tests that compare whole files will notice, and that is what they are for.
- `Message` is written for people and may be put in better words. Programs look at `Reason`, `Kind` and `Where`.
- All packages have the same version and belong together: update them at once.
- .NET 10 and 11 today, and every version of .NET as long as Microsoft supports it.
- Mistakes are mended in the newest version only, those of security too.

What changed is in [CHANGELOG.md](https://github.com/DamianTarnowski/druk/blob/main/CHANGELOG.md), and what was measured and checked, also where it is weak, in [docs/roadmap.md](https://github.com/DamianTarnowski/druk/blob/main/docs/roadmap.md).
