# Roadmap and measurements

Goal: invoices, letters and reports that look right on paper and stay readable in an archive, from a library with nothing underneath.

| Part | State |
|---|---|
| TrueType fonts: reading, checking, kerning from `GPOS` and `kern`, cutting down to what is used | done |
| Text: line breaks for a whole paragraph, justification, fallback fonts, rules for Polish, Czech and Slovak | done |
| Layout: columns, rows, frames, lists, tables, headers and footers, watermarks, keeping things together | done |
| Pictures: JPEG as it is, PNG, raw pixels, colour profiles; QR codes of every size | done |
| PDF 1.7, PDF/A-2b, PDF/A-2u, bookmarks, links, metadata | done |
| PDF/A-3 with attached files, invoices with their data as XML (Factur-X, ZUGFeRD 2) | done |
| Own compression, so that files are the same everywhere | done |
| Package on NuGet | previews |
| Use in real programs | under way |

## Order

1. First users: letters and invoices of real programs move over, and what they miss comes first.
2. Tagged PDF (PDF/UA), so that a screen reader knows a heading from a table. Much of what it needs is in the model; what an image or a merged cell means is not.
3. Text cut to a number of lines, hyphenation, fonts with PostScript outlines, digital signatures.

## Who checks the files

Tests compare Druk with what we think is right. `eng/judge.py` shows its output to programs that have nothing to do with us. The last run, on Linux:

| Judge | What it looked at | Result |
|---|---|---|
| veraPDF 1.30 | 181 files as PDF/A-2b, 9 as 2u, 8 as 3b, 6 as 3u | all pass |
| qpdf 11.9, Poppler | structure and drawing of 389 files | no error and no warning |
| Poppler | text of 4 documents, taken out again, in prose with every space | the text that went in |
| Poppler | 41 attached files in 2 documents, taken out again | the bytes that went in |
| Mustang 2.27 | an invoice as Factur-X with the EN 16931 profile: the file, the XML and what the file says about it | valid |
| HarfBuzz | kerning of pairs of Latin, Cyrillic and Greek letters in 20 fonts | the same |
| fontTools | outlines and widths in the cut-down fonts, 20 fonts | the same |
| zxing-cpp | 160 QR codes: versions 1 to 40, four levels each, as modules and from a page drawn by PDFium | all read |
| PDFium | 176 pictures: PngSuite and JPEG files of every kind | at most 3 of 255 per channel from what Pillow shows |
| Little CMS | the sRGB profile we put into PDF/A | agrees with its own |

For the other profiles of Factur-X we compared what the file says about its attachment with what Mustang writes itself: the same words in all six. We did not check whole invoices in them.

What goes in broken is tested as well: 1500 random documents, 1500 damaged fonts and over a thousand damaged pictures in every run of the tests, fonts made to ask for endless work, a document in which every property and every entry of a list is null in turn, 1500 documents full of empty room whose last page must not be empty, and tables whose long words must not get in the way of what can be printed with short ones. All end in a file or a refusal. In the random documents that print, no letter is missing or doubled, nothing lies on anything else and nothing leaves the page.

Names of servers in links with letters outside ASCII were compared with `IdnMapping` of .NET on Windows, one character after another from U+0080 to U+2FFFF: the same address in all 136,092 cases in which both give one. Druk refuses some 4,000 characters that `IdnMapping` turns into others, such as ligatures and letters in circles.

QR codes hold text as UTF-8 without the mark that ISO/IEC 18004 has for it, on purpose: phones recognise UTF-8 without it, and some readers stumble over the mark.

## The same bytes everywhere

.NET hands compression over to the zlib it was built with. The same text packed with `ZLibStream` took 33,851 bytes on Windows x64 and macOS ARM64 and 33,619 on Ubuntu x64, so files could not be compared between machines. Druk has its own compression instead, about 3% behind zlib on text. The tests hold sums of whole files, and they are the same on Windows x64, Linux x64 and macOS ARM64, on .NET 10 and 11 (macOS: 11 only). Accents typed apart from their letters are put together by Druk as well, because the answer of .NET depends on how a program was set up.

## Speed and size

An invoice of two pages with 30 items, and a report of about 200 pages with 20 tables of 330 rows. The rows of both are the same in all three, in the same font, Liberation Sans. The rest is close but not equal: paddings differ, so the report has 201 pages with Druk, 231 with QuestPDF and 181 with MigraDoc, and only the invoice of Druk has a QR code and a summary of tax. We wrote all three (`bench/Druk.Bench`), and somebody who knows the others better might get more out of them.

Apple M2, macOS, .NET 11, every row in a process of its own:

| Druk 0.1 / QuestPDF 2026.9.2 / MigraDoc 6.2.4 | Invoice | Report |
|---|---|---|
| First document, ms | 102 / 622 / 119 | 513 / 867 / 1638 |
| Next ones, median, ms | 5.0 / 6.8 / 12.1 | 138 / 523 / 733 |
| File, KB | 18 / 36 / 48 | 461 / 873 / 870 |
| Memory allocated by .NET, median, MB | 1.0 / 0.4 / 5.1 | 58 / 26 / 618 |

The first document is timed inside the process, after .NET has started; that of QuestPDF took between 0.5 and 1 second from one run to another. QuestPDF does its work in native code, whose memory .NET does not count. On Windows the whole process took at most 98 / 133 / 209 MB for the report.

A program compiled with NativeAOT that prints the invoice (`bench/Native`), Windows x64:

| | Druk | QuestPDF | MigraDoc |
|---|---|---|---|
| Everything it needs on disk, MB | 7.0, of which 4.4 are fonts | 24.5 | 8.3 |
| First invoice, ms | 7 | 71 to 119 | stops with a `KeyNotFoundException` |
| Second one, ms | 10 | 9 | |

Where there is work left:

- Druk allocates twice as much .NET memory as QuestPDF for a long report, and keeps the whole document in memory until it is written.
- Without NativeAOT, most of the time of the first document is .NET compiling the library.
- There was no quiet Linux or Windows machine for the comparison of speed, so it stands on one processor.
