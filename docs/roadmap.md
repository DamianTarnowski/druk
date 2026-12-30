# Roadmap and measurements

Goal: invoices, letters and reports that look right on paper and stay readable in an archive, from a library with nothing underneath.

| Part | State |
|---|---|
| TrueType fonts: reading, checking, kerning from `GPOS` and `kern`, cutting down to what is used | done |
| Text: line breaks for a whole paragraph, justification, fallback fonts, rules for Polish, Czech and Slovak | done |
| Layout: columns, rows, frames, lists, tables, headers and footers, watermarks, keeping things together | done |
| Pictures: JPEG as it is, PNG, raw pixels, colour profiles; QR codes of every size | done |
| PDF 1.7, PDF/A-2b, PDF/A-2u, bookmarks, links, metadata | done |
| Own compression, so that files are the same everywhere | done |
| Use in real programs | under way |

## Order

1. First users: letters and invoices of real programs move over, and what they miss comes first.
2. First package on NuGet.
3. PDF/A-3 with an attached file, for invoices that carry their own data as XML (Factur-X, ZUGFeRD).
4. Tagged PDF (PDF/UA), so that a screen reader knows a heading from a table. The model already says what everything is.
5. Hyphenation, fonts with PostScript outlines, digital signatures.

## Who checks the files

Tests compare Druk with what we think is right. `eng/judge.py` shows its output to programs that have nothing to do with us. The last run, on Linux:

| Judge | What it looked at | Result |
|---|---|---|
| veraPDF 1.30 | 181 files as PDF/A-2b, 8 as PDF/A-2u | all pass |
| qpdf 11.9, Poppler | structure and drawing of 214 files | no error and no warning |
| Poppler | text of 3 documents, taken out again | the text that went in |
| HarfBuzz | kerning of pairs of letters in 20 fonts | the same |
| fontTools | outlines and widths in the cut-down fonts, 20 fonts | the same |
| zxing-cpp | 160 QR codes: versions 1 to 40, four levels each | all read |
| PDFium | 176 pictures: PngSuite and JPEG files of every kind | at most 3 of 255 per channel from what Pillow shows |
| Little CMS | the sRGB profile we put into PDF/A | agrees with its own |

What goes in broken is tested as well: 1500 random documents, 1500 damaged fonts and thousands of damaged pictures in every run of the tests, and fonts made to ask for endless work. All end in a file or a refusal.

QR codes hold text as UTF-8 without the mark that ISO/IEC 18004 has for it, on purpose: phones recognise UTF-8 without it, and some readers stumble over the mark.

## The same bytes everywhere

.NET hands compression over to the zlib it was built with. The same text packed with `ZLibStream` took 33,851 bytes on Windows x64 and macOS ARM64 and 33,619 on Ubuntu x64, so files could not be compared between machines. Druk has its own compression instead, about 3% behind zlib on text. The tests hold sums of whole files, and they are the same on Windows x64, Linux x64 and macOS ARM64, on .NET 10 and 11 (macOS: 11 only).

## Speed and size

An invoice of two pages with 30 items, and a report of about 200 pages with 20 tables of 330 rows. The three libraries print the same contents in the same font, Liberation Sans, but paddings differ a little, so the report has 201 pages with Druk, 231 with QuestPDF and 181 with MigraDoc. The invoice of Druk also has a QR code and a summary of tax. We wrote all three (`bench/Druk.Bench`), and somebody who knows the others better might get more out of them.

Apple M2, macOS, .NET 11, every row in a process of its own:

| Druk 0.1 / QuestPDF 2026.9.2 / MigraDoc 6.2.4 | Invoice | Report |
|---|---|---|
| First document in a new process, ms | 93 / 977 / 126 | 480 / 844 / 1623 |
| Next ones, median, ms | 5.0 / 6.8 / 11.3 | 142 / 520 / 722 |
| File, KB | 18 / 36 / 48 | 463 / 873 / 870 |
| Memory allocated by .NET, MB | 1.1 / 0.4 / 5.1 | 80 / 26 / 618 |

QuestPDF does its work in native code, whose memory .NET does not count. On Windows the whole process took at most 107 / 132 / 210 MB for the report.

A program compiled with NativeAOT that prints the invoice, Windows x64:

| | Druk | QuestPDF | MigraDoc |
|---|---|---|---|
| Everything it needs on disk, MB | 6.9, of which 4.4 are fonts | 24.5 | 8.3 |
| First invoice, ms | 16 | 104 to 112 | stops with an exception |

Where there is work left:

- Druk allocates three times as much .NET memory as QuestPDF for a long report, and keeps the whole document in memory until it is written.
- Without NativeAOT, most of the time of the first document is .NET compiling the library.
- There was no quiet Linux or Windows machine for the comparison of speed, so it stands on one processor.
