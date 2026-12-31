# Druk.Docx

Writes the documents of [Druk](https://www.nuget.org/packages/Druk) as Word files that people go on editing. The same `Document` gives the PDF to send and the .docx to work on.

```csharp
using Druk;
using Druk.Fonts;

var contract = new Document
{
    Font = Liberation.Serif,
    Title = "Contract 14/2026",
    Language = "en-GB",
    Gap = 6,
    Page = new() { Footer = new Paragraph("Page ", new PageNumber(), " of ", new PageCount()) { Align = Align.Centre } },
    Body =
    [
        new Heading(1, "Contract 14/2026"),
        "The parties agree on the following:",
        new List("The work starts on 1 March.", "The price is in the table below.") { Marker = List.Numbers },
        new Table(Width.Share(), new(Width.Auto, Align.Right)) { Header = [new("Work", "Price")], Rows = [new("Drawings", "£1,200.00")], RowLine = new(0.5, Colour.Black) },
    ],
};

if (contract.ToDocx() is DocxResult.Done word)
{
    File.WriteAllBytes("contract.docx", word.Bytes);
    foreach (var change in word.Changes) Console.WriteLine($"{change.Where}: {change.Message}");
}
```

- **A real Word document, not a picture of the page.** Headings, paragraphs, lists and cells have named styles, so changing a style changes them all, and Word can make a table of contents. Lists are numbered by Word. Tables have their merged cells and a header that comes back on every page. Page numbers are fields, links lead to bookmarks, and each change of paper is a section with its own headers and footers.
- **Paragraphs can have styles of your own**: all with `StyleName = "Addressee"` have the style of that name, and changing it in Word changes them all.
- **A list of contents is Word's own**, with its lines finished, so Word can make it anew after changes. It and `PageOf` say the pages of the PDF until Word counts them itself: Ctrl+A and F9. When there can be no PDF of the document, Word is told to count as it opens the file, and asks before it does.
- **What fills a line is a tab stop**: dots, hyphens, a line to sign on. Numbers with a comma or a full stop stand one under another by a decimal tab stop; Word takes the decimal sign from the settings of the computer. Long words are divided where the style says so, by the rules Word has for the language.
- **Numbers of headings are Word's own** and change with the text, and so are the places that speak of them (`NumberOf`) and the titles of sections in headers and footers (`RunningTitle`). A format that Word would count or write otherwise, such as 27 in letters, is plain text, and that is told.
- **Notes are Word's own** at the bottom of the page, also when one of them stands in two places or has a mark of its own.
- **Two versions in one** (`newer.ChangesSince(older)`) are tracked changes of Word: accept them all and there is the new version, reject them and there is the old one, with the numbers it had. How things look is always taken from the new version; when a list went from numbers to dots, the list of changes says so. `TextStyle.Comment` is a comment, and a `Blank` a field to type into. When everything is rejected, LibreOffice leaves an empty paragraph where the last one before a table or before the end had come; Word does not.
- **Columns** are a section that goes on on the same page. In a table, a frame or a list there is only one.
- **Of the variants in `FirstThatFits`** the file has the one that Druk would print.
- **Pictures keep their descriptions**, and those that are there only to look nice say so.
- **Drawings, charts and barcodes are pictures in outlines** (SVG), sharp at any size, with the same picture as pixels beside it for programs that know no SVG. Their words are outlines too, so they look the same without the font, and nobody can edit them. The bars of a barcode are whole pixels.
- **Word divides it into pages itself**, so they may end elsewhere than in the PDF.
- **What Word shows otherwise is told**, with its place: square corners instead of round ones, a character no font has, columns made narrower to fit, a barcode with no room for its full width. A document that makes no sense, such as one with a table that does not add up or a link to nowhere, is refused with a reason.
- **The same document gives the same bytes** on every machine. No dependencies but Druk.

Fonts are not in the file, only their names. On a computer without Liberation Sans, Serif or Mono Word shows Arial, Times New Roman or Courier New, whose letters are as wide. To write other names, use `DocxOptions.FontNames`:

```csharp
contract.ToDocx(new() { FontNames = new Dictionary<string, string> { ["Liberation Serif"] = "Times New Roman" } });
```

What stays only in the PDF: attached files, a watermark over the text (it goes under it), more than two lines kept together at the end of a page, `MaxLines` outside headers and footers (all the text is there), the headings of groups in a table on the pages after the first, a note with two places on the page of the second, and the footers of a table on the pages before its last one, because Word does not count what stands on a page.
