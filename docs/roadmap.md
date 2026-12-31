# Roadmap and measurements

Goal: invoices, letters and reports that look right on paper and stay readable in an archive, from a library with nothing underneath.

| Part | State |
|---|---|
| Fonts: TrueType, OpenType with PostScript outlines, variable ones; reading, checking, cutting down to what is used | done |
| Text: line breaks for a whole paragraph, justification, fallback fonts, kerning, ligatures and other features, words divided in 12 languages, rules for Polish, Czech and Slovak | done |
| Emoji in colours (`COLR` 0 and 1) | done, but for colours around a point, which no emoji of Noto or Twemoji has |
| Layout: rows, frames, lists, columns of text, tables with groups and sums, headers and footers, watermarks, keeping things together, variants | done |
| Books and contracts: contents, references to headings and clauses, numbered headings, notes, running titles, page numbers of every kind, left and right pages, many letters in one file | done |
| Pictures: JPEG as it is, PNG, raw pixels, colour profiles | done |
| Drawings: shapes, gradients, SVG, QR codes, Code 128, GS1-128, EAN; also in a line of text | done; no pictures, masks, patterns and markers in SVG |
| PDF 1.7, PDF/A-2 and 3 in the levels a, b and u, PDF/UA-1, bookmarks, links, metadata, AES-256 | done |
| Two versions in one document, comments, blanks to fill in | done; a paragraph that was moved is gone in one place and new in the other |
| Attached files, invoices with their data as XML (Factur-X, ZUGFeRD 2) | done |
| Electronic invoices from plain data: the XML of EN 16931 and XRechnung, and the pages | done, a package of its own; no UBL and no reading |
| Invoices of the Polish KSeF as pages: FA(3), FA(2) and the official receipt | done, a package of its own; no FA(1), FA_RR and PEF |
| Official XML files as pages by their schemas (XSD), with the shapes of the Polish Ministry of Finance | done, a package of its own; no validation and no check of signatures |
| Documents from the JSON of a language model, documents as Markdown, marks for what an AI wrote | done, `Druk.AI` |
| Pages as PNG | done, a package of its own; no JPEG or WebP |
| Own compression, so that files are the same everywhere | done |
| Charts, formulas, Markdown, Word files, SVG and live preview, a command with an MCP server | done, each a package of its own |
| Signatures: PAdES B-B and B-T | done; B-LT, B-LTA and checking are not |
| Whole pages of existing files: joining, splitting, stamps, letterheads | done; PDF/A and tags are lost on the way |
| Package on NuGet | previews |
| Use in real programs | the first print with it |

## Order

1. First users: letters and invoices of real programs move over, and what they miss comes first.
2. Scripts that run from right to left and those whose letters join. Until then such text is refused.
3. Data for long-term validation in signatures (B-LT), and a try with a qualified certificate.
4. Formulas with macros and numbers at the margin.

## Who checks the files

Tests compare Druk with what we think is right. `eng/judge.py` shows its output to programs that have nothing to do with us. The last run, on Linux on 31 December 2026, found eight things in invoices of KSeF and in what we expected of a Word file; those parts were run again after they had been mended:

| Judge | What it looked at | Result |
|---|---|---|
| veraPDF 1.30 | 1,579 files: 243 as PDF/A-2b, 88 as 2u, 190 as 2a, 58 as 3b, 39 as 3u, 961 as 3a, and the 1,151 of 2a and 3a as PDF/UA-1 too | all pass |
| qpdf 11.9, Poppler, PDFium | structure and drawing of 2,045 files | no error and no warning |
| Poppler | text of 4 documents, taken out again, in prose with every space, and 160 documents read in the order of their structure | the text that went in |
| Poppler | attached files in 2 documents, taken out again | the bytes that went in |
| Mustang 2.27 | electronic invoices: 8 as PDF, 280 as XML, 4 with a mistake | valid, and the mistakes found |
| zxing-cpp | 160 QR codes: versions 1 to 40, four levels each, as modules and from a page drawn by PDFium; four kinds of barcodes; codes for transfers on 7 invoices | all read |
| HarfBuzz, fontTools | kerning, ligatures and other features, outlines and widths in the cut-down fonts, 56 fonts | the same |
| PDFium | 176 pictures: PngSuite and JPEG files of every kind | at most 3 of 255 per channel from what Pillow shows |
| resvg, PDFium, Poppler | 920 SVG files | see below |
| resvg | 1,347 documents as SVG, against PDFium's drawing of the PDF | the same picture |
| PDFium, Poppler | 1,346 documents as PNG, 2,090 pages, against the PDF | the same picture |
| Skia, HarfBuzz, PDFium | every emoji of Unicode in two fonts, 27 files | see below |
| pikepdf, PDFium, Poppler | 34 files with a password. `pdftotext` was asked only up to 32 characters, because it takes no more | they open, and hold what they hold without one |
| pdfsig, OpenSSL, pyHanko, EU DSS 6.5 | 177 signed files | whole, and of the level they claim |
| LibreOffice, python-docx | 172 Word files printed, 18 read | the text of the PDF, the same headings and tables |
| cmark-gfm, Pyphen | 20,000 random texts in Markdown; words divided in 12 languages | see below; the same |
| cmark-gfm, Poppler | 217 documents written as Markdown, against the words in the PDF | the same words |
| Little CMS | the sRGB profile we put into PDF/A | agrees with its own |

Whole invoices were checked in the profiles Basic and EN 16931 and as XRechnung. For the others of Factur-X we compared what the file says about its attachment with what Mustang writes itself: the same words in all six.

What the judges say about one part or another, with its weak sides:

- **Fonts with PostScript outlines.** The size of every letter in 40 fonts is within 2% of the em of what PDFium draws, which is up to 1.5% off itself. 105 letters of Source Sans 3 take 4.5 KB in a file as `.otf` and 5.7 KB as `.ttf`. Shared pieces of outlines are written out where they are used: packed, that is 11 to 21% smaller than keeping them (7 fonts). Hints are left out.
- **Variable fonts.** The instancer of fontTools makes the same outlines and widths, 14 fonts at 56 places and almost 100,000 glyphs, but for one point that is one unit apart. HarfBuzz gives the same kerning in 12 of them at 48 places.
- **Collections.** All 529 fonts that Druk takes from 125 files of macOS (`.ttc`) give the same files as when fontTools had cut them out first.
- **Features.** HarfBuzz agrees on 54,182 ligatures, figures and small capitals and on all pairs with kerning in 25 fonts.
- **Emoji.** 5,244 sequences of Unicode with Noto and 5,121 with Twemoji are one glyph for HarfBuzz, look the same for Skia (0.07% of the picture is off in the median, and under 1% in 99 of 100) and read back the same in PDFium. Of Google's font for testing `COLR`, all 61 glyphs that Druk draws agree; the other 138 are refused with a reason. The first emoji of a program costs 14 ms to load the font, every different one some 0.25 ms and 4 KB in the file.
- **SVG.** resvg, PDFium and Poppler drew 920 files, 22 of them passed over with a reason: PDFium or Poppler agrees with resvg closely, the other within 0.5% of the picture. In 18 of the 22 resvg and Chromium take a larger box around what is turned in a group than the specification asks for; there Druk is where Firefox is. A logo on 200 pages adds 14 KB and about 0.35 ms. Words came later: PDFium shows all 100 files with them just as resvg does, not one letter elsewhere. In three things resvg goes its own way and Druk is where Firefox is, so they are left out there: `dx` in centred words, the room after their last letter, and kerning between two fonts. Of the 425 files with text in resvg's own tests, set in one font, Druk draws 244 and refuses the rest with a reason: half of them words along a path, down the page or turned one by one, others in scripts it cannot set. 205 look the same. We looked at the other 39: lines under words stand where OpenType says, spaces are kept as CSS says, weights such as 650 are bold, raised words are raised by a third of their size, not by what the font says, and kerning that a file switches off stays on. A chart with 14 texts takes 0.14 ms to read.
- **Pages as SVG.** Pages drawn by resvg agree with what PDFium draws from the PDF. The judge finds one missing letter, but not a line of text moved by 1 pt. An invoice takes 1.1 ms and 95 KB (23 KB packed), the report of 201 pages 210 ms and 27.8 MB (3.5 MB packed).
- **Pages as PNG.** The judge finds 30 of 40 letters taken away and 34 of 40 lines moved by 1 pt; what it misses is mostly dots. It found that the colour before the start of a gradient was wrong. On a busy server an invoice 1200 pixels wide takes 32 ms and 52 KB and a thumbnail of 300 pixels 9 ms and 8 KB; PDFium needs 26 and 6 ms without writing a file. 1,500 damaged JPEG files and 300 damaged fonts end in a picture or a refusal, and a page made to cost as much as it can is refused within 3 seconds at 2000 pixels, on an Apple M2. Text stands on whole pixels, so up to half a pixel from its place in the PDF.
- **Documents from a model.** On 31 December 2026 `gpt-6-luna` and `gemini-3.8-flash` wrote six documents each in the strict modes of their providers, from a contract to a table of 12 months: 11 could be printed at once and one after a single round of mending. `jsonschema` takes the schema and 1,000 random answers. The answer behind the sample `answer-report` takes 9 ms to read, or 1.7 ms with NativeAOT, on a busy server. The strict mode of Anthropic has not been called, only read about. Whether what a model writes is true, nobody can tell here, and models like to make up dates.
- **Two versions in one.** Word 16 accepted and rejected all changes in 121 pairs of documents, 120 of them random, and all 242 results have the text of the new and of the old one. What is left: a list that had numbers before and has dashes now keeps its dashes when Word rejects the changes; a point of a list that is all there is before the end of the file leaves its empty number; in seven files one note about the look of a paragraph has to be accepted a second time; and nine have an empty paragraph more, of 6 pt at most, where Word needs one behind a table. LibreOffice has four pairs wrong for reasons of its own, which `eng/judge.py` names, and leaves an empty paragraph where the last one before a table went. All 363 files pass PDF/A-2b, PDF/A-2a or PDF/UA-1. On an Apple M2 it takes 5 ms to compare 10 pages with 55 changes and 111 ms for 500 pages with 3,088, and then 13 and 178 ms for the PDF. Looking for the places where Word is strict found a header that lost its only paragraph, which Word could not open, and a table in a cell that went, which stayed there empty; both are mended, and 20 more pairs of that kind are right. Weak: a blank that was deleted comes back as text when Word rejects the change, and no longer as a field; how things look is taken from the new version, and only the marks of lists are told; text that moved is gone in one place and new in another.
- **Contracts of a model.** `gpt-6-luna` and `gemini-3.8-flash` wrote three contracts each with named clauses, twice: a lease and a settlement in Polish, terms of service in English. In the twelve answers there was not one number of a clause written by hand, and every name led somewhere. Seven were right at once and five after one round of mending. The commonest mistake, a section and its first clause with the same name, has since become a notice. Whether a reference stands where a lawyer would put it was only looked at in four of them, and it did. Word 16 renewed all 717 references in 27 Word files made from these answers, with three ways of counting: 707 say the same as before, and in ten Word adds the bracket behind the number, as in "lit. a)", which the file is told about.
- **Many letters in one file.** 150 random prints of two to four letters each, with notes, headings, tables, choices and pages of random height, have page by page the lines of the same letters printed alone. Word 16 says the same as the PDF on all 11 pages of five letters: first headers, "page 1 of 2", numbers of headings and notes. Two limits: Word counts the pages of a section, so a letter with two kinds of paper or with columns gets the count of one of them, which the file is told about, and LibreOffice knows neither that count nor notes that start anew in a section.
- **Changes made by a model.** `gpt-6-luna` and `gemini-3.8-flash` did seven tasks each: two letters from four given sources with five blanks, and five changes of a contract. All 14 were right at once, nothing but what was asked for changed, and every citation led to a source that was given. A change took 70 to 370 tokens of answer where the whole letter takes 1,000 to 1,500. That is one run of each on small documents, and nobody can tell here whether a source says what the text says.
- **Programs written by a model.** `gpt-6-luna` and `gemini-3.8-flash`, which saw nothing but `llms.txt`, wrote four programs each: an invoice of 60 lines, a contract as PDF and Word, a report with a chart, a sheet of labels. Of seven programs (one answer never came) five ran at once and two after one message of the compiler; a total stood on every page and a sheet of labels went over to a second one. With three hints more in `llms.txt` all eight ran at once, and both mistakes were gone. That is one run of each, so it shows that the page is enough, not how often it fails.
- **Formulas.** HarfBuzz reads the same from the table `MATH` for all 4,433 glyphs. PDFium finds every letter of 106 formulas where it belongs, and ziamath gives simple ones the same height but for 17, for reasons that `eng/judge.py` names. 6,000 broken sources and 400 damaged fonts end in a formula or a refusal. A usual formula takes 5 µs, the first of a program some 40 ms, or 3 ms with NativeAOT. No breaking into lines, no macros.
- **Electronic invoices.** Mustang 2.27 finds no error in 180 random invoices in three profiles, nor in 100 with odd data that Druk let through, and refuses four broken ones by the rule we expected. zxing-cpp reads the codes for transfers in euros and in zlotys. An invoice of 90 lines takes 0.2 ms for the data and 2.75 ms with the PDF (NativeAOT, Mac mini M2). Weak: Mustang warns when an invoice has neither a day nor a place of delivery, and of the length that an IBAN has in its country only the check digits know. There is no payee, no tax representative, no VAT in a second currency, no account without an IBAN and no attachment inside the XML.
- **Invoices of KSeF.** 645 files, among them 26 examples of the ministry and 600 random ones made from the schemas, have every value on their pages, codes in words, and QR codes with the hash that Python counts; all pass PDF/A-3a and PDF/UA-1. The judge noticed seven of eight changed values, and would not notice a word printed although its mark says no. 400,000 damaged files caused no exception. The official generator, run on some 200 of these files, left out 287 of 6,862 values, such as the description of a due day in FA(2). On a busy server an invoice takes 9 to 23 ms and one with 1,000 lines 0.2 s; the official one took 175 to 707 ms. Weak: a row of small sections is not divided between pages, and we had no real certificate for the second code.
- **Official files by their schemas.** 440 random files made from 11 schemas of the Polish Ministry of Finance - four kinds of financial statements, PIT-11, PIT-4R, CIT-8 with its annexes, VAT-UE, PCC-3 and two versions of JPK_V7M - have every value on their pages, as Poppler finds them there and with the words that lxml finds in the schemas; all pass PDF/A-3a and PDF/UA-1. The judge noticed 921 of 1,197 values that had one letter or digit changed; 266 of the 276 it missed have one or two characters, which stand on a page anyway. That a value stands beside the right name was only seen by looking, and for 6,328 of 6,472 amounts by the number of the field near them; the other 144 are in the registers of JPK, where the number stands over the column. 300,000 damaged files and schemas caused no exception, and the files are the same with .NET 10, 11 and NativeAOT. On an Apple M2 schemas take 2 to 35 ms, once; then, as plain PDF, a PIT-11 of 2 pages takes 1.6 ms and 18 KB, a CIT-8 of 4 pages 2.7 ms, a statement of 15 pages 8.7 ms and 53 KB, and one with everything the schema allows, 116 pages from 1 MB, 0.1 s. The first document of a program is slower. A register of 10,000 rows took 3.7 s on a busy laptop, the first of its program. The two examples of the ministry for JPK_V7M (3) have nothing left out, and two files signed by others are read with their signatures; one of them holds what was signed in Base64, which was not understood before. All 70 schemas of the ministry at hand can be read; they have 52 namespaces, and 22 of these only hold types for others. Weak: no return of a real company was tried; the newest CIT-8 and PCC-3 were not among the schemas we found; what the ministry writes into a schema as an instruction, such as "if there are none, write 0", stands on the page as part of the name; the form with its boxes is not redrawn.
- **Markdown.** cmark-gfm turns 20,000 random texts into the same HTML in 99 of 100 cases; the rest are peculiarities of its own.
- **Word files.** Word 16 opened all 187 files that the tests make, samples and random documents, with no error and nothing to repair. Every list has the numbers of the PDF, and 186 files have as many pages; the handbook has one more, because a frame that just fits a page of the PDF does not fit in Word. The look found five mistakes that LibreOffice does not show or that nobody had asked about, among them a line that was missing at the end of a frame and a list whose second item was another 1. LibreOffice shows the same text and numbers as the PDF. Microsoft's Open XML validator finds nothing wrong in the samples and in 1500 random documents. An invoice of 30 lines takes some 4 ms and 9 KB, a file with charts about 100 ms, nearly all of it for pixels. LibreOffice counts a blank page into its numbers where Word and Druk do not, writes "see page 1" where the page says I, moves pictures turned by 90 degrees some 7 points aside, and text that only just fits a column of fixed width may wrap.
- **Signatures.** pdfsig, OpenSSL, pyHanko and the DSS of the European Commission agree on all files, and the first three refuse a changed byte. A signature adds 3.5 KB to an invoice and takes 0.1 ms without RSA. In accessible files pyHanko rejects an earlier signature when a place for another is added later, and DSS warns when a kept place is filled. No qualified certificate has been tried.
- **Pages of other files.** Of 2,114 public test files 2,077 open; the other 37 are damaged, locked or not PDF. qpdf finds nothing wrong in the output that was not wrong in the source, and the output is the same on macOS ARM64 and Linux x64. Joining 100 files of one page takes 23 ms, a stamp on 1203 pages 86 ms. Weak: fields and notes that do not say how they look, and the order of those that become part of the page.
- **Bundles.** 1,776 public test files, 6,063 pages, were put together as 154 bundles in 279 files, every second bundle divided at a third of its size. pikepdf finds every page once and in order, every line of the contents, every bookmark and every number of a page where it belongs, and no file is larger than it may be but the 21 that hold a single large page. qpdf complains only where it does about the files themselves. PDFium reads the right stamp on every page that it can draw, and PDFium and Poppler draw the first four pages of each file as before around the stamp, unless a plain copy already looks different to them. One exception: a page with 32,768 notes in one of the files makes Poppler give up two pages after it as well. It found that a page with a damaged drawing could lose a picture that PDFium still shows, which is mended for all of `Druk.Pages`. The judge noticed a wrong link, a wrong number, a missing bookmark, two pages exchanged and a spot of 30 points. On a Mac mini M2 a bundle of 100 files of one page takes 35 ms, 60 ms in three parts; 1,000 pages in 20 files take 92 ms, 132 ms in four parts; 200 scans of 76 MB take 70 ms, 129 ms in eight parts of up to 10 MB. Weak: the label covers what is under it, and nobody looks for an empty corner; a bundle is not PDF/A; links from one part to another go; all files and all parts are in memory together; and a file is not filled to the last byte, because a new part starts with an enclosure. How portals take the parts has not been tried.
- **The MCP server.** The official inspector lists the tools and calls them without a complaint. A report of two pages takes about 0.3 s with the start of the program.

Before preview 4 another model, Gemini 4 Neon, read the new parts: 57 remarks, of which 53 were true and are mended. The worst were an exception for half of a character in an answer of a model, a header behind a page break whose change was not told, and an element of a schema that was taken for another with the same name.

What goes in broken is tested as well: 1500 random documents, 1500 damaged fonts and over a thousand damaged pictures in every run of the tests, damaged SVG files, signed files and PDF files of others, fonts made to ask for endless work, a document in which every property and every entry of a list is null in turn, 1500 documents full of empty room whose last page must not be empty, and tables whose long words must not get in the way of what can be printed with short ones. All end in a file or a refusal. In the random documents that print, no letter is missing or doubled, nothing lies on anything else and nothing leaves the page.

Names of servers in links with letters outside ASCII were compared with `IdnMapping` of .NET on Windows, one character after another from U+0080 to U+2FFFF: the same address in all 136,092 cases in which both give one. Druk refuses some 4,000 characters that `IdnMapping` turns into others, such as ligatures and letters in circles.

QR codes hold text as UTF-8 without the mark that ISO/IEC 18004 has for it, on purpose: phones recognise UTF-8 without it, and some readers stumble over the mark.

## The same bytes everywhere

.NET hands compression over to the zlib it was built with. The same text packed with `ZLibStream` took 33,851 bytes on Windows x64 and macOS ARM64 and 33,619 on Ubuntu x64, so files could not be compared between machines. Druk has its own compression instead, about 3% behind zlib on text. The tests hold sums of whole files, and they are the same on Windows x64, Linux x64 and macOS ARM64, on .NET 10 and 11. Accents typed apart from their letters are put together by Druk as well, because the answer of .NET depends on how a program was set up. So is rounding: `Math.Round(6.825, 2)` is 6.82 in .NET 10 and 6.83 in .NET 11.

## Speed and size

An invoice of two pages with 30 items, and a report of about 200 pages with 20 tables of 330 rows. The rows of both are the same in all three, in the same font, Liberation Sans. The rest is close but not equal: paddings differ, so the report has 201 pages with Druk, 231 with QuestPDF and 181 with MigraDoc, and only the invoice of Druk has a QR code and a summary of tax. We wrote all three (`bench/Druk.Bench`), and somebody who knows the others better might get more out of them.

Apple M2, macOS, .NET 11, every row in a process of its own:

| Druk 0.2 / QuestPDF 2026.9.2 / MigraDoc 6.2.4 | Invoice | Report |
|---|---|---|
| First document, ms | 122 / 363 / 114 | 498 / 897 / 1782 |
| Next ones, median, ms | 4.9 / 6.9 / 12.7 | 117 / 557 / 793 |
| File, KB | 18 / 36 / 48 | 460 / 873 / 870 |
| Memory allocated by .NET, median, MB | 0.9 / 0.4 / 5.1 | 48 / 26 / 618 |

Each number is the middle one of three runs, on a machine that had other work as well. The first document is timed inside the process, after .NET has started; that of QuestPDF took between 0.5 and 1 second from one run to another. QuestPDF does its work in native code, whose memory .NET does not count. On Windows the whole process took at most 98 / 133 / 209 MB for the report (Druk 0.1).

A program compiled with NativeAOT that prints the invoice (`bench/Native`), Windows x64:

| | Druk | QuestPDF | MigraDoc |
|---|---|---|---|
| Everything it needs on disk, MB | 7.5, of which 4.4 are fonts | 24.5 | 8.3 |
| First invoice, ms | 7 | 71 to 119 | stops with a `KeyNotFoundException` |
| Second one, ms | 10 | 9 | |

Where there is work left:

- Druk allocates almost twice as much .NET memory as QuestPDF for a long report, and keeps the whole document in memory until it is written. Remembering 1024 short texts instead of 128 was tried: 5% less for the report, 3 to 5% more for an invoice and no change in time, so it stays as it is.
- Without NativeAOT, most of the time of the first document is .NET compiling the library.
- There was no quiet Linux or Windows machine for the comparison of speed, so it stands on one processor.
