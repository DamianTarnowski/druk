# Coming from QuestPDF

In QuestPDF you describe a document by calling a chain of methods on containers, inside lambdas that the library runs. **In Druk a document is data**: a tree of immutable records that you write down in one expression, and `ToPdf()` answers with a file or with a refusal that says what is wrong and where, not with an exception.

Three things follow from that:

- There are no containers. What is a call in a chain there, such as `.Padding(8).Background(…)`, is a property of a block here, and the order in which you write properties does not matter.
- A part of a document is a value: a method that returns a `Block`, a `Select` over your data, or `document with { … }`. Two documents that are built of the same parts are equal, which is handy in tests. Functions in them, such as the footer of a table, are equal only when they are the same function, and then comparing the bytes of the files is the better test.
- There are no global settings. The font stands in the document, and the same document gives the same bytes everywhere.

What is said here about QuestPDF comes from [its documentation](https://www.questpdf.com/); the examples were compiled with version 2026.5.0, the last one under the MIT licence for those who need not pay. The licences of the libraries differ, so read both. Every example of Druk below is compiled and printed by the tests of this repository.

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

| QuestPDF | Druk |
|---|---|
| `Document.Create(…).GeneratePdf()`, [`DocumentLayoutException`](https://www.questpdf.com/concepts/generating-output.html) | `new Document { … }.ToPdf()`, `PdfResult.Done` or `PdfResult.Rejected` |
| [`page.Size`, `page.Margin`](https://www.questpdf.com/api-reference/page/settings.html) | `PageSetup`; points unless you write `Mm(20)` with `using static Druk.Units;` |
| Several `document.Page(…)` | `new PageBreak(page)` with another `PageSetup` |
| [`page.Header()`, `page.Footer()`](https://www.questpdf.com/api-reference/page/slots.html), `ShowOnce`, `SkipOnce` | `Header`, `Footer`, `FirstHeader`, `FirstFooter` |
| `page.Background()`, `page.Foreground()` | `Background` and `FirstBackground` of a `PageSetup`; `Watermark` for a word, also over the text |
| `Column`, `Spacing` | `Column`, `Gap`; the body itself is one |
| `Row`, `RelativeItem(2)`, `ConstantItem(80)`, `AutoItem()` | `Row`, `new RowItem(block, Width.Share(2))`, `80`, `Width.Auto`, also with bounds: `Width.Auto.AtMost(200)`. A share is wider than its part when a word in it needs that and the others have room |
| `Background`, `Border` of an item of a `Row`, as high as the row | a `Frame` in a `Row` with `Align = VerticalAlign.Stretch`. Without it each frame ends where its text does |
| `Padding`, `Background`, `Border`, `CornerRadius` | `Frame` around a block. A table has its own `Padding` and lines, and rows and cells may have another |
| `AlignRight()`, `AlignCenter()`, `Justify()` | `Align = Align.Right`, `Align.Centre`, `Align.Justify` |
| `Text(text => { text.Span("…").Bold(); })` | `new Paragraph("…", new Text("…", TextStyle.Strong))` |
| [`DefaultTextStyle`](https://www.questpdf.com/api-reference/default-text-style.html), `TextStyle` | `Style` of the document, a column, a frame, a table, a row, a cell or a paragraph |
| `LineHeight(1.4f)`: times the size of the letters | `LineHeight`: times the line that the font asks for, so 1.4 becomes `1.4 / 1.2` for Lato and `1.4 / 1.15` for the Liberation fonts |
| `LetterSpacing(0.08f)`: a part of the size of the letters | `LetterSpacing`: points, so 0.08 at 10 points becomes 0.8 |
| `SemiBold()`, `Light()` and other weights | a `FontFamily` of its own for each, `Style = new() { Font = semiBold }`; a family has regular, bold and italic |
| `Superscript()`, `Subscript()` | `TextStyle.Superscript`, `TextStyle.Subscript` |
| `ClampLines(2)` | `MaxLines = 2` |
| [`Table`](https://www.questpdf.com/api-reference/table/basics.html), `RowSpan(2)`, `ColumnSpan(2)` | `Table`, `Rows = 2` and `Columns = 2` of a `Cell` |
| [Lists](https://www.questpdf.com/api-reference/lists.html) made of rows | `List` |
| [`MultiColumn`](https://www.questpdf.com/api-reference/multi-column.html), `BalanceHeight` | `MultiColumn`, always balanced |
| [`ShowEntire`](https://www.questpdf.com/api-reference/show-entire.html), [`PreventPageBreak`](https://www.questpdf.com/api-reference/prevent-page-break.html) | `KeepTogether`. What is higher than a page is divided all the same |
| [`EnsureSpace(100)`](https://www.questpdf.com/api-reference/ensure-space.html) | `KeepWithNext`, `LinesTogether`, `LinesBefore`, which count lines instead of points |
| [`Section`, `SectionLink`](https://www.questpdf.com/api-reference/section.html), `BeginPageNumberOfSection` | `Id` of any block, `new Link("#id", …)`, `new PageOf("id")` |
| [`SemanticHeading1`](https://www.questpdf.com/concepts/accessibility.html) and the like, for the outline and for screen readers | `Heading`, `List`, `Table` are that already; `PdfOptions.Accessible` writes it into the file |
| `CurrentPageNumber()`, `TotalPages()` | `new PageNumber()`, `new PageCount()` |
| [`Image`](https://www.questpdf.com/api-reference/image/basics.html), [`Svg`](https://www.questpdf.com/api-reference/image/svg.html) | `new Image(Picture.Load(bytes))`, `Drawing.LoadSvg(bytes)` |
| [Charts](https://www.questpdf.com/api-reference/charts.html) with ScottPlot, [codes](https://www.questpdf.com/api-reference/barcodes.html) with ZXing.Net | the package `Druk.Charts`; `QrCode` and `Barcode` |
| [Components](https://www.questpdf.com/concepts/code-patterns/components.html) | a method that returns a `Block` |
| [Dynamic components](https://www.questpdf.com/concepts/code-patterns/dynamic-components.html), as for sums of each page | `Table.Footer`; `RunningTitle` for the title of the section in a header; there is nothing for the general case |
| [`FontManager`](https://www.questpdf.com/api-reference/text/font-management.html), fonts by name | `new FontFamily(Font.Load(bytes)) { Bold = … }`, or `Liberation.Sans` |
| [`DocumentSettings`](https://www.questpdf.com/concepts/document-settings.html), `PDFA_Conformance` | `PdfOptions`, `Standard = PdfStandard.PdfA2b` |
| [`GenerateImages`](https://www.questpdf.com/concepts/generating-output.html) | `document.ToImages()` and `document.ToThumbnail()` from the package `Druk.Images` |
| [Companion](https://www.questpdf.com/companion/usage.html) | `Preview.ShowAsync` from the package `Druk.Preview` in any browser; `PdfOptions.ShowBlocks` |
| [`DocumentOperation`](https://www.questpdf.com/concepts/document-operations.html) | `PdfPages` from the package `Druk.Pages`; `Document.Attachments`; `PdfOptions.Password` |

## A table with a header on every page and a total

Before:

<!-- questpdf -->
```csharp
container.Table(table =>
{
    table.ColumnsDefinition(columns =>
    {
        columns.RelativeColumn();
        columns.ConstantColumn(60);
        columns.ConstantColumn(90);
    });
    table.Header(header =>
    {
        header.Cell().BorderBottom(1).Padding(4).Text("Item").Bold();
        header.Cell().BorderBottom(1).Padding(4).AlignRight().Text("Quantity").Bold();
        header.Cell().BorderBottom(1).Padding(4).AlignRight().Text("Price").Bold();
    });
    foreach (var item in items)
    {
        table.Cell().Element(Line).Text(item.Name);
        table.Cell().Element(Line).AlignRight().Text($"{item.Quantity}");
        table.Cell().Element(Line).AlignRight().Text(Money(item.Price));
    }
    table.Cell().ColumnSpan(2).Padding(4).Text("Total").Bold();
    table.Cell().Padding(4).AlignRight().Text(Money(items.Sum(item => item.Price))).Bold();

    static IContainer Line(IContainer cell) => cell.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4);
});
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

Alignment belongs to the column and lines to the table, so a row is only its cells. `Footer` stands at the bottom of every page of the table: it is told which rows are on the page and here writes the sum carried forward, and on the last page the total. A total that is wanted only once, at the end, is a last row with `KeepWithPrevious = true`.

## Header, footer, page numbers

Before:

<!-- questpdf -->
```csharp
page.Size(PageSizes.A4);
page.MarginHorizontal(25, Unit.Millimetre);
page.MarginVertical(20, Unit.Millimetre);
page.Header().SkipOnce().Text("Annual report");
page.Footer().AlignCenter().Text(text =>
{
    text.Span("Page ");
    text.CurrentPageNumber();
    text.Span(" of ");
    text.TotalPages();
});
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

`Leader(' ')` pushes what follows it to the right edge, and `RunningTitle` is the heading that the page is about.

## Styles

Before:

<!-- questpdf -->
```csharp
var warning = TextStyle.Default.Bold().FontColor("#B3261E");
page.DefaultTextStyle(style => style.FontFamily("Lato").FontSize(11).LineHeight(1.2f));
page.Content().Column(column =>
{
    column.Item().Text("The saw").FontSize(20).Bold();
    column.Item().Text(text =>
    {
        text.Span("Never ");
        text.Span("reach over").Style(warning);
        text.Span(" a blade that turns, and see ");
        text.Hyperlink("the film", "https://example.com/saw");
        text.Span(".");
    });
    column.Item().PaddingTop(6).Text("Ask before you start.").Style(warning).FontSize(13);
});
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

The look of headings is said once, in `Headings`.

## A table of contents

Before, a line by hand for every chapter:

<!-- questpdf -->
```csharp
container.Column(column =>
{
    foreach (var (id, title) in chapters)
        column.Item().SectionLink(id).Row(row =>
        {
            row.RelativeItem().Text(title);
            row.AutoItem().Text(text => text.BeginPageNumberOfSection(id));
        });

    foreach (var (id, title) in chapters)
    {
        column.Item().PageBreak();
        column.Item().Section(id).Text(title).FontSize(20).Bold();
    }
});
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

## A part of your own

Before, a class:

<!-- questpdf -->
```csharp
public class Party(string role, string name, string address) : IComponent
{
    public void Compose(IContainer container) => container.Column(column =>
    {
        column.Spacing(2);
        column.Item().Text(role).FontSize(8).FontColor(Colors.Grey.Darken1);
        column.Item().Text(name).Bold();
        column.Item().Text(address);
    });
}
```

Now, a function:

<!-- druk: part -->
```csharp
static Block Party(string role, string name, string address) => new Column(
    new Paragraph(role) { Style = new() { Size = 8, Colour = Colour.Grey(110) } },
    new Paragraph(new Text(name, TextStyle.Strong)),
    address) { Gap = 2 };

var parties = new Row(Party("Seller", "Signpost Ltd", "12 Mill Lane, York"), Party("Buyer", "Upper Springs Council", "1 Church Square")) { Gap = 20 };
```

## Putting files together

Before:

<!-- questpdf -->
```csharp
document.GeneratePdf("invoice.pdf");
DocumentOperation
    .LoadFile("invoice.pdf")
    .MergeFile("terms.pdf", "1-2")
    .Save("all.pdf");
```

Now, with `using Druk.Pages;`, where a file is a list of pages and nothing has to be on a disk:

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

`page.With(over: stamp)` and `pages.With(under: letterhead)` are overlays and underlays. `Done.Lost` says what did not come along, such as a signature or the claim to be PDF/A.

## Smaller things

A chart, with `using Druk.Charts;`. It uses the font of the document, and its words can be found and copied:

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

A picture beside an address:

<!-- druk: image -->
```csharp
var logo = Picture.Load(File.ReadAllBytes("logo.png"));
var letterhead = new Row(
    new Image(logo) { Width = Mm(40), Description = "Signpost Ltd" },
    new Paragraph("12 Mill Lane\nYork") { Align = Align.Right });
```

A picture without a size is not stretched over the width there is: it is shown at 96 pixels to an inch, and smaller when there is no room.

A word across every page:

<!-- druk: watermark -->
```csharp
var draft = document with
{
    Page = document.Page with { Watermark = new("DRAFT") { Style = new() { Colour = Colour.Grey(225) } } },
};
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

A note at the bottom of the page:

<!-- druk: notes -->
```csharp
var paragraph = new Paragraph("The first cut is never deeper than half a millimetre.", new Footnote("On hard steel a quarter is enough."));
```

## What you have there and not here

- **Arabic, Hebrew and other scripts from right to left**, and those whose letters join or change places, such as Devanagari. Such text is refused (`UnknownScript`) rather than printed wrong.
- **Pages as JPEG or WebP.** `ToImages` of the package `Druk.Images` makes PNG files, or gives the pixels for another library to pack.
- **Layers, and turning, scaling, flipping or shifting any content.** Shapes and single lines can be turned in a `Drawing`. Other blocks cannot, and nothing lies on anything else but on the `Background` of the page.
- **Gradients and shadows behind blocks.** A `Frame` has one colour. In a `Drawing` there are gradients.
- **Anything that follows from the room left on the page**, as a dynamic component can do. `FirstThatFits` chooses among variants, and `Canvas` is told its width.
- **Pages without an end**, as high as their contents.
- **The number of pages of a section**, unless it is a document of its own after `new PageBreak { StartsAnew = true }`, and page numbers in a format of your own. There are figures, Roman numerals and letters, from any number.
- **Fonts by name** from the system or beside the program. A family has a regular, a bold, an italic and a bold italic font; any other weight is a family of its own.
- **Pictures in WebP and BMP.** Druk reads JPEG and PNG, and takes pixels from other decoders through `Picture.FromPixels`. It does not make pictures smaller either: a JPEG goes in as it is.
- **Permissions**, such as "no printing", files prepared for the web (linearized), and attachments for files that exist already.
- **.NET older than 10, and .NET Framework.**

And what Druk does not do at all: turn HTML into PDF or make forms to fill in.
