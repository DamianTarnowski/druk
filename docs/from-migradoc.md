# Coming from MigraDoc and PDFsharp

In MigraDoc you build a document by calling `Add…` on objects and changing them, and a renderer turns it into a file. **In Druk a document is data**: a tree of immutable records that you write down in one expression, and `ToPdf()` answers with a file or with a refusal that says what is wrong and where, not with an exception.

Three things follow from that:

- There is no `section.AddParagraph()`. A list of blocks goes into `Body`, a list of rows into `Rows`, and what repeats is a `Select`.
- Nothing can be changed later. `document with { Title = "Copy" }` makes another document and shares the rest.
- Nothing comes from the machine: no system fonts, no culture, no clock. You give the font, you format the numbers and dates, and the same document gives the same bytes everywhere.

What is said here about MigraDoc and PDFsharp comes from [their documentation](https://docs.pdfsharp.net/); the examples were compiled with version 6.2.4, the last one under the MIT licence. From 6.5 on MigraDoc and PDFsharp are under the AGPL-3.0 or a commercial licence; Druk is under Apache-2.0. Every example of Druk below is compiled and printed by the tests of this repository.

```
dotnet add package Druk
dotnet add package Druk.Fonts.Liberation
```

<!-- druk: first -->
```csharp
var document = new Document
{
    Font = Liberation.Sans,
    Title = "Hello",
    Body = [new Heading(1, "Hello"), "A plain string is a paragraph."],
};

switch (document.ToPdf())
{
    case PdfResult.Done done:
        File.WriteAllBytes("hello.pdf", done.Bytes);
        break;
    case PdfResult.Rejected refused:
        Console.Error.WriteLine($"{refused.Reason} at {refused.Where}: {refused.Message}");
        break;
}
```

## What is called what

| MigraDoc, PDFsharp | Druk |
|---|---|
| `Document`, `PdfDocumentRenderer.RenderDocument()`, `Save` | `Document`, `ToPdf()`, and you write the bytes where you want them |
| [`Section`](https://docs.pdfsharp.net/MigraDoc/DOM/Document/PageControl.html) | none: blocks stand in `Document.Body`, and `new PageBreak(page)` starts pages with another `PageSetup` |
| [`PageSetup`](https://docs.pdfsharp.net/MigraDoc/DOM/Formats/PageSetup.html) | `PageSetup`; `PageSetup.A5`, `.Turned()` for landscape |
| `Unit.FromCentimeter(2)` | `Cm(2)`, `Mm(20)` with `using static Druk.Units;`. A plain number means points |
| `Paragraph`, `AddFormattedText`, `AddLineBreak` | `Paragraph`, `new Text("…", style)`, `\n` |
| [Styles](https://docs.pdfsharp.net/MigraDoc/DOM/Document/Formatting.html) by name, with a base style | `TextStyle` values; what one leaves out comes from around it |
| `StyleNames.Heading1` to `Heading9`, outline levels | `new Heading(1, "…")`, levels 1 to 6, which are bookmarks by themselves |
| `Superscript`, `Subscript` | `Rise` with a smaller `Size` |
| [Tab stops](https://docs.pdfsharp.net/MigraDoc/DOM/Formats/TabStops.html) | `Leader` for "left … right" and for dots, `Row` for things side by side, `TableColumn.LineUpAt` for decimal tabs |
| [`Table`](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Tables.html), `HeadingFormat`, `MergeRight = 1`, `MergeDown = 1` | `Table`, `Header`, `Columns = 2`, `Rows = 2`: here the cell itself counts |
| `KeepWith` of a row; `KeepWithNext`, `KeepTogether`, `WidowControl` of a paragraph | `KeepWithNext` and `KeepWithPrevious` of a row; `KeepWithNext`, `KeepTogether`, `LinesTogether` |
| `Borders`, `Shading` of a paragraph, [rounded corners](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Tables.html#rounded-corners) made of border cells | `Frame` around any block, with `CornerRadius` |
| [`AddPageField`, `AddNumPagesField`, `AddPageRefField`](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Fields.html) | `new PageNumber()`, `new PageCount()`, `new PageOf("id")` |
| `AddBookmark`, `AddHyperlink` | the `Id` of a block, `new Link("#id", …)`, `new Link("https://…", …)` |
| [`AddImage(path)`](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Images.html), `"base64:…"` | `new Image(Picture.Load(bytes))` |
| [Lists](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Lists.html) through `ListInfo` of a style | `new List(…) { Marker = List.Numbers }`, one in another as deep as you like |
| [Footnotes](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Footnotes.html) made of paragraphs and links by hand | `new Footnote("…")` in the text; it is numbered and stands at the bottom of its page |
| [`AddChart`](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Charts.html) | `Chart`, `Shares` and `Sparkline` from the package `Druk.Charts` |
| `XGraphics`: lines, paths, text at a place | `Drawing` with shapes, or a block of your own made from `Canvas`; `Drawing.LoadSvg` |
| [Font resolvers](https://docs.pdfsharp.net/PDFsharp/Topics/Fonts/Font-Resolving.html) | `new FontFamily(Font.Load(bytes)) { Bold = … }`, or `Liberation.Sans` |
| `PdfReader.Open`, `AddPage` | `PdfPages` from the package `Druk.Pages` |
| [Digital signatures](https://docs.pdfsharp.net/PDFsharp/Topics/PDF-Features/Signatures.html), [encryption](https://docs.pdfsharp.net/PDFsharp/Topics/PDF-Features/Encryption.html) | the package `Druk.Signing`; `PdfOptions.Password` |
| `RtfDocumentRenderer`, for Word | `ToDocx()` from the package `Druk.Docx` |

## A table with a header on every page and a total

Before:

<!-- migradoc -->
```csharp
var table = section.AddTable();
table.AddColumn(Unit.FromCentimeter(10));
table.AddColumn(Unit.FromCentimeter(2.5)).Format.Alignment = ParagraphAlignment.Right;
table.AddColumn(Unit.FromCentimeter(3.5)).Format.Alignment = ParagraphAlignment.Right;

var header = table.AddRow();
header.HeadingFormat = true;
header.Format.Font.Bold = true;
header.Borders.Bottom.Width = 1;
header[0].AddParagraph("Item");
header[1].AddParagraph("Quantity");
header[2].AddParagraph("Price");

foreach (var item in items)
{
    var row = table.AddRow();
    row.Borders.Bottom.Width = 0.5;
    row[0].AddParagraph(item.Name);
    row[1].AddParagraph($"{item.Quantity}");
    row[2].AddParagraph(Money(item.Price));
}

var total = table.AddRow();
total.Format.Font.Bold = true;
total[0].AddParagraph("Total");
total[2].AddParagraph(Money(items.Sum(item => item.Price)));
```

Now:

<!-- druk: table -->
```csharp
var table = new Table(Width.Share(), new(Width.Auto, Align.Right), new(Width.Auto) { LineUpAt = '.' })
{
    Header = [new("Item", "Quantity", new("Price") { Align = Align.Right })],
    HeaderLine = new(1, Colour.Black),
    RowLine = new(0.5, Colour.Grey(200)),
    Rows = [.. items.Select(item => new TableRow(item.Name, $"{item.Quantity}", Money(item.Price)))],
    Footer = part => [new(part.IsLast ? "Total" : "Carried forward", "", Money(items.Take(part.SoFar).Sum(item => item.Price)))],
};
```

Columns take the width of their contents (`Auto`) or share what is left (`Share`), so there are no centimetres to add up. `Footer` stands at the bottom of every page of the table: it is told which rows are on the page and here writes the sum carried forward, and on the last page the total. A total that is wanted only once, at the end, is a last row with `KeepWithPrevious = true`.

## Header, footer, page numbers

Before:

<!-- migradoc -->
```csharp
section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(2.5);
section.PageSetup.DifferentFirstPageHeaderFooter = true;
section.Headers.Primary.AddParagraph("Annual report");

foreach (var footer in new[] { section.Footers.FirstPage, section.Footers.Primary })
{
    var line = footer.AddParagraph("Page ");
    line.Format.Alignment = ParagraphAlignment.Center;
    line.AddPageField();
    line.AddText(" of ");
    line.AddNumPagesField();
}
```

Now:

<!-- druk: page -->
```csharp
var page = new PageSetup
{
    Margins = new(Mm(25), Mm(20)),
    Header = new Paragraph("Annual report", new Leader(' '), new RunningTitle()),
    FirstHeader = new Column(), // nothing on the first page
    Footer = new Paragraph("Page ", new PageNumber(), " of ", new PageCount()) { Align = Align.Centre },
};
```

A `FirstHeader` or `FirstFooter` that is not set is the same as on the other pages. The header and the footer stand inside the margins and take their room from the text, so they never lie over it, however high they are. `RunningTitle` is the heading that the page is about.

## Styles

Before:

<!-- migradoc -->
```csharp
document.Styles[StyleNames.Normal]!.Font.Name = "Times New Roman";
document.Styles[StyleNames.Normal]!.Font.Size = 11;
var heading = document.Styles[StyleNames.Heading1]!;
heading.Font.Size = 20;
heading.Font.Bold = true;
var warning = document.Styles.AddStyle("Warning", StyleNames.Normal);
warning.Font.Bold = true;
warning.Font.Color = new Color(0xB3, 0x26, 0x1E);

section.AddParagraph("The saw", StyleNames.Heading1);
var paragraph = section.AddParagraph("Never ");
paragraph.AddFormattedText("reach over", "Warning");
paragraph.AddText(" a blade that turns.");
section.AddParagraph("Ask before you start.", "Warning");
```

Now:

<!-- druk: styles -->
```csharp
var warning = new TextStyle { Bold = true, Colour = Colour.Hex("#B3261E") };
var document = new Document
{
    Font = Liberation.Serif,
    Style = new() { Size = 11, LineHeight = 1.2 / 1.15 }, // a line of this font is 1.15 times as high as its letters
    Headings = [new() { Size = 20, Bold = true }, new() { Size = 14, Italic = true }],
    Body =
    [
        new Heading(1, "The saw"),
        new Paragraph("Never ", new Text("reach over", warning), " a blade that turns, and see ", new Link("https://example.com/saw", "the film"), "."),
        new Paragraph("Ask before you start.") { Style = warning with { Size = 13 }, SpaceBefore = 6 },
    ],
};
```

A style is a value in a variable, so the compiler finds a misspelt one. It speaks only of letters; alignment and the room above and below belong to the block. For paragraphs that always look the same, write a method that returns a `Block`.

## A table of contents

Before, a line by hand for every chapter:

<!-- migradoc -->
```csharp
foreach (var (id, title) in chapters)
{
    var line = section.AddParagraph();
    line.Format.AddTabStop(Unit.FromCentimeter(16), TabAlignment.Right, TabLeader.Dots);
    var link = line.AddHyperlink(id);
    link.AddText(title + "\t");
    link.AddPageRefField(id);
}

section.AddPageBreak();
foreach (var (id, title) in chapters)
    section.AddParagraph(title, StyleNames.Heading1).AddBookmark(id);
```

Now it comes from the headings, and so do their numbers:

<!-- druk: contents -->
```csharp
var handbook = new Document
{
    Font = Liberation.Sans,
    HeadingNumbers = ["{1}.", "{1}.{2}"],
    Body =
    [
        new Heading(1, "Contents") { Numbered = false, Bookmark = false },
        new Contents { Levels = 2 },
        new PageBreak(),
        new Heading(1, "Machines"),
        new Heading(2, "Spare parts") { Id = "parts" },
        "Prices change every spring.",
        new Heading(1, "Signatures"),
        new Paragraph("I have read section ", new NumberOf("parts"), " on page ", new PageOf("parts"), "."),
    ],
};
```

## A chart

Before:

<!-- migradoc -->
```csharp
var chart = section.AddChart(ChartType.Column2D);
chart.Width = Unit.FromCentimeter(16);
chart.Height = Unit.FromCentimeter(5);
chart.XValues.AddXSeries().Add("Q1", "Q2", "Q3", "Q4");
var sales = chart.SeriesCollection.AddSeries();
sales.Name = "Sales";
sales.Add(310, 298, 342, 356);
var plan = chart.SeriesCollection.AddSeries();
plan.Name = "Plan";
plan.ChartType = ChartType.Line;
plan.Add(300, 310, 320, 330);
chart.XAxis.MajorTickMark = TickMarkType.Outside;
chart.YAxis.MajorTickMark = TickMarkType.Outside;
chart.YAxis.HasMajorGridlines = true;
chart.RightArea.AddLegend();
```

Now, with `using Druk.Charts;`:

<!-- druk: chart -->
```csharp
var chart = new Chart(
    ["Q1", "Q2", "Q3", "Q4"],
    new Bars("Sales", [310, 298, 342, 356]),
    new Trend("Plan", [300, 310, 320, 330]) { Dashed = true })
{
    Height = 140,
};
```

The names of lines stand beside their ends, so there is no legend to place.

## Putting files together

Before, with PDFsharp:

<!-- migradoc -->
```csharp
using var all = new PdfDocument();
using var invoice = PdfReader.Open("invoice.pdf", PdfDocumentOpenMode.Import);
using var terms = PdfReader.Open("terms.pdf", PdfDocumentOpenMode.Import);
foreach (var page in invoice.Pages) all.AddPage(page);
for (var i = 0; i < 2; i++) all.AddPage(terms.Pages[i]);
all.Save("all.pdf");
```

Now, with `using Druk.Pages;`, where a file is a list of pages:

<!-- druk: join -->
```csharp
if (document.ToPdf() is PdfResult.Done made &&
    PdfPages.Open(made.Bytes) is OpenResult.Opened { Pages: var invoice } &&
    PdfPages.Open(File.ReadAllBytes("terms.pdf")) is OpenResult.Opened { Pages: var terms })
{
    PdfPages all = [.. invoice, .. terms[..2]];
    if (all.ToPdf() is PagesResult.Done done) File.WriteAllBytes("all.pdf", done.Bytes);
}
```

`page.With(over: stamp)` and `pages.With(under: letterhead)` lay one page on another. `Done.Lost` says what did not come along, such as a signature or the claim to be PDF/A.

## Smaller things

A list, with another in it:

<!-- druk: list -->
```csharp
var steps = new List(
    "Switch the machine off.",
    new Column("Open the lid:", new List("two screws on the left", "one clip on the right") { Marker = List.Letters }),
    "Take the old belt out.")
{
    Marker = List.Numbers,
};
```

A picture beside an address. It is loaded once and can stand in any number of documents:

<!-- druk: image -->
```csharp
var logo = Picture.Load(File.ReadAllBytes("logo.png"));
var letterhead = new Row(
    new Image(logo) { Width = Mm(40), Description = "Signpost Ltd" },
    new Paragraph("12 Mill Lane\nYork") { Align = Align.Right });
```

A note at the bottom of the page:

<!-- druk: notes -->
```csharp
var paragraph = new Paragraph("The first cut is never deeper than half a millimetre.", new Footnote("On hard steel a quarter is enough."));
```

What lies under the whole page, margins included: a picture or a drawing without a size covers it, anything else starts in its top left corner:

<!-- druk: background -->
```csharp
var fold = new Rule(new(0.5, Colour.Grey(150))) { Width = Mm(6) }; // where to fold the letter for its envelope
var letter = document with
{
    Page = document.Page with { FirstBackground = new Column(new Spacer(Mm(105)), fold, new Spacer(Mm(105)), fold), Background = new Column() },
};
```

A word across every page:

<!-- druk: watermark -->
```csharp
var draft = document with
{
    Page = document.Page with { Watermark = new("DRAFT") { Style = new() { Colour = Colour.Grey(225) } } },
};
```

## What you have there and not here

- **RTF**, and drawing with the same code on the screen or a printer. Druk writes PDF, Word files with `Druk.Docx`, SVG with `Druk.Preview` and PNG with `Druk.Images`.
- **Drawing on the pages of an existing file** at any place. The nearest thing is to make a page with Druk and lay it over the other.
- **The number of pages of a section.** There is one for a part that is a document of its own, such as one of many letters: `new PageBreak { StartsAnew = true }`. A chapter begins on the right with `new PageBreak { Side = PageSide.Right }`.
- **Text frames at a fixed place among the text**, and whole paragraphs or tables turned by 90 degrees. What stands at a fixed place of every page goes into its `Background`. Single lines can be turned in a `Drawing`.
- **Fields with today's date.** Druk never looks at the clock; put the date in as text.
- **Pictures in BMP, and in GIF and TIFF on Windows.** Druk reads JPEG and PNG, and takes pixels from other decoders through `Picture.FromPixels`.
- **Permissions**, such as "no printing". A file has a password or it has none.
- **.NET Framework and .NET Standard.** Druk needs .NET 10 or 11.
- **A name of a font is not enough.** Druk does not look for fonts in the system; you load the file.

And what Druk does not do at all: turn HTML into PDF, make forms to fill in, or set scripts that run from right to left or whose letters join or change places, such as Arabic, Hebrew and Devanagari. Such text is refused (`UnknownScript`) rather than printed wrong.
