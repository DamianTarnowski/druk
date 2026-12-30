# Changelog

## 0.2.0-preview.1

New in Druk:

- Accessible files: `PdfOptions.Accessible` writes a tagged PDF that conforms to PDF/UA-1, and there are PDF/A-2a and 3a. `Description`, `NamesRows` and `TextStyle.Language` say what a page only shows.
- `Contents` makes a table of contents, `PageOf` says on which page a block stands, and `Leader` fills a line with dots or room.
- `Table.Footer`: rows at the bottom of every page of a table, such as the sum of the page and what is carried forward.
- `TableColumn.LineUpAt` puts numbers one under another at their decimal mark; `TableColumn.Style` gives a column a look of its own.
- `FirstThatFits` prints the first of several variants for which there is room.
- `Paragraph.MaxLines`, `TextStyle.Unbroken` and `Block.LinesBefore`, which keeps a signature together with the last lines of the letter.
- Fonts with PostScript outlines (`.otf`), those for Chinese, Japanese and Korean included, work like TrueType ones. Variable ones (`CFF2`) are refused.
- `TextStyle.Hyphenation` divides long words at the ends of lines.
- `PdfOptions.Password` encrypts the file with AES-256.
- A refusal lists all mistakes at once (`Rejected.Others`).
- `Done.Areas` says where on the pages blocks stand, and `PdfOptions.ShowBlocks` draws lines around them.
- A report of 200 pages takes a quarter less time, an invoice a sixth less. Files are packed in a slightly different way, so their bytes differ from those of 0.1.

New packages:

- `Druk.Docx`: `document.ToDocx()` writes the same document as a Word file to go on editing, with styles, numbering, tables, sections and page-number fields, and tells what Word will show otherwise.
- `Druk.Hyphenation`: where words are divided in 12 languages.

## 0.1.0-preview.2 (2026-12-30)

- A table with a header and no rows no longer throws an exception when it ends just where the page does and empty room follows.
- A frame with a `MinHeight` takes the same room whether it has a background or not. Before, the part of it that went to the next page was left out when nobody could see it, and what followed stood too high.

## 0.1.0-preview.1 (2026-12-30)

First package.

- Text broken into lines for a whole paragraph, justified text, fallback fonts, line rules for Polish, Czech and Slovak.
- Columns, rows, frames, lists, tables with repeated headers, page headers and footers, watermarks, bookmarks and links.
- JPEG, PNG and raw pixels, colour profiles, QR codes of every size.
- PDF 1.7, PDF/A-2b, 2u, 3b and 3u; attached files; invoices with their data as XML (Factur-X, ZUGFeRD 2).
- The same document gives the same bytes on every machine.
- No dependencies, no native libraries, no `unsafe`. .NET 10 and 11, trimming and NativeAOT.
- `Druk.Fonts.Liberation`: the Liberation fonts as a separate package.
