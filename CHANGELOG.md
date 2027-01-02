# Changelog

## 1.4.0 (2027-01-02)

- **Signatures that last** (`Druk.Signing`). `PdfSigner.AddProofsAsync` adds to a signed file the certificates up to the root and the lists of revoked ones (PAdES B-LT), and with one more time stamp over all of it makes it PAdES B-LTA. Such a signature can still be checked when the certificates have run out and nobody answers for them. The package itself goes on talking to nobody: you give it the function that fetches. `SigningRejection.MissingProof` is new.
- A time stamp whose signature is wrong, or that comes without the very certificate it was made with, is refused (`WrongTimeStamp`). Most services answer without any protection on the way, and until now such a stamp got into the file, where only whoever checked it noticed.

## 1.3.0 (2027-01-02)

- `InlineImage`: a picture in a line of text, such as a logo or a scanned signature. Until now only drawings could stand there. It is in PDF, PNG, SVG and Word files, with its description for those who have a document read out.
- `MarkdownLook.InlinePicture` (`Druk.Markdown`) finds pictures in the middle of a line, which were only their descriptions. `druk` and its server for language models show them, no higher than a few lines.
- `Table.Description`: what a table is about, for those who have it read out. It is in accessible PDF files and in Word files, and it is not printed.
- The server for language models (`Druk.Tool`) no longer tells a model where the folder is: the way to it mostly has the name of a person in it. `list_files` understands the name of the folder itself.

## 1.2.1 (2027-01-02)

- **Update if you open PDF files of strangers** (`Druk.Pages`). In a file made for it, thousands of streams could each have their length in the next one. Following them used up the stack, which ends the whole program and cannot be caught. All versions up to 1.2.0 have this.

## 1.2.0 (2027-01-02)

- **A long Word file in passages** (`Druk.Docx`), for a search by meaning (RAG) or a model that cannot read all of it. `WordFile.ToPassages()` cuts the text of `ToText` at headings and clauses, says under which of them each passage stands and which paragraphs it has, repeats the first row of a table that goes on, keeps the columns of a row that is longer than a passage, and puts notes behind the words that refer to them.
- `Revise` refuses to change a field that Word fills from data in the file also where the newer element of Word 2013 binds it (`w15:dataBinding`). Until now such an edit was made, and Word wrote the old words again when it opened the file, with no trace of the change.
- `ToText` without `Markdown` leaves a column empty where a cell goes over two: `Maintenance |  | 700` and not `Maintenance | 700`, which put the price under the wrong name. A backslash that somebody has typed right before a mark of a change, a comment or a note, as at the end of the name of a folder, gets another one, so nobody takes the mark for typed words.
- **Update if you open Word files of strangers.** A paragraph with some thousands of text boxes made `WordFile.ToText` of 1.1.0 use up the stack, which ends the whole program and cannot be caught. Now they are read one after another.
- Who fills a control by `Revise`, or chooses one of the words that it offers, such as "30 days" in "14 / 30 days", takes the mark of a hint away from it. Until now Word treated what was filled in as a hint still, and took it away as soon as somebody clicked on it.
- Fixed in `ToText`: two readers of one `WordFile` at the same time could put cells under wrong columns, and a note or a ticked box that was all a deleted row had in a cell stayed when the row went. Where somebody has marked the end of a paragraph as deleted, so that two become one, the end of a line between them was lost ("EUR 500" and "2 equal instalments" became "EUR 5002 equal instalments"), and "1" before the formula ½ became "11/2". Words struck out in a row that is deleted as well kept the name of whoever deleted the row, not of whoever struck them out.

## 1.1.0 (2027-01-01)

- **A Word file as one text** (`Druk.Docx`). `WordFile.ToText()` gives what a Word file of others says, plain or as Markdown: with the numbers of clauses that Word writes by itself, tables with their columns, notes, boxes to tick, symbols and formulas. With `Changes` and `Comments` it says who has struck out and added what, and who remarked what on which words. Signs in the text that would mean something in Markdown, or look like somebody's change, get a backslash. Words that Word hides are left out.
- **Article 417¹ is not article 4171.** In a Word file the small digit is an ordinary one with a look, so until now it was read as one. `WordParagraph.Raised` and `RaisedBefore` have the text with such digits as people see them, and so has `WordJson.Numbered` for a model. `Revise` and `WordJson.Read` find words in both ways, and digits above the line stay there unless somebody asks for another one. Where 4171 may be the one article or the other, they say so and change nothing.
- `WordComment.Text` has such digits as well, and no longer the words that Word hides.
- `druk read contract.docx --markdown` and `--text`.
- `Revise` takes what `ToText` says: the words of a formula, a field or the mark of a note that come back in the new text of a paragraph stay where they are and do not come in a second time. Whoever changes them is told that they are no text.
- Fixed: a word put in before a tab brought the tab along, which stood there twice then.
- Fixed: words put in beside a small digit, such as the mark of a remark, were small themselves. And when 10⁻² became 10⁻³, all of it came on the line.
- Fixed: of two places that differ only in the kind of a space, dash or quotation mark, `Revise` took the one with the plain one without a word. Now it says that the words stand there twice.

## 1.0.0 (2027-01-01)

The first version that keeps its promises: within 1.x, what compiles goes on compiling and what runs goes on running. What exactly that means stands in the README under "Versions".

**To change when you come from a preview**, all at once so that it need not happen later:

| Before | Now |
|---|---|
| `PdfRejection`, `DocxRejection` | `DocumentRejection`, one list of reasons for PDF, Word, SVG and PNG |
| `new PdfResult.Done(bytes, pages, places, replaced)` | `new PdfResult.Done(bytes, pages)`; the rest are properties to set. Only tests make one |
| `ImageResult.Done.Count`, `SvgResult.Done.Count` | `TotalPages` |
| `ToThumbnail(options)` | `ToThumbnail(300, options)` |
| `Preview.Show(…)` | `Preview.ShowAsync(…)` |
| `KsefInvoice.Paid` | `IsPaid` |
| `new Invoice { … }` without a `Currency` was in euros | `Currency` has to be given |
| `DocumentLook.Sources` was empty unless set | it is `null` unless set, and the model names its own sources. An empty list now means that there are none it may name |
| `Picture.MaxPixels`, `KsefFile.MaxBytes`, `XsdSchemas.MaxBytes` and `MaxSchemaBytes` as constants | the same names as properties |

`PdfSigner` takes any `ReadOnlyMemory<byte>`, so an array works as before.

New since preview 4:

- **References to clauses.** `NumberOf` says the number of a point of a list as well: give the point an `Id` and the list a `Reference` such as `"ust. {0}"` or `"({0})"`, and a text says "§ 3 ust. 2 pkt 1", or only "ust. 2" in the same section (`NumberOf.Path`). It is right after every change, a comparison shows it as changed when the clause has moved, and in Word it is a field. A reference that would mislead, such as one to a point under a heading without a number, is refused.
- `Druk.AI`: contracts with numbered clauses. With `DocumentLook.Clauses`, for Polish or English contracts or your own way of counting, a model gives clauses names and writes `[[payment]]`; Druk counts them and writes what they are called. `DocumentJson.SchemaFor` and `EditSchemaFor` give the model the schemas for that.
- **Many letters in one file.** After `new PageBreak { StartsAnew = true }` comes a document of its own: its pages are counted from 1, `PageCount` says how many it has, its first page has the first header and footer, and headings and notes start anew. In Word files as well, but Word counts the pages only up to where the paper or the columns change, and the file is told about that.
- **Word files of others** (`Druk.Docx`). `WordFile.Open` opens a `.docx` that somebody else has made, such as the contract that the other side has sent, and gives its paragraphs with the numbers that Word writes before them, the changes that are marked in it and its comments. `Revise` puts new words, paragraphs, rows of tables and comments in as tracked changes, which people accept or refuse in Word; only words that differ are marked, they keep their look, and all that nobody has touched stays byte by byte. `ChangesTo` compares two versions of a file that came back without any marks, tables row by row and cell by cell, and names what differs and is no word.
- `WordJson` in `Druk.AI`: a model reads such a file with a number before every paragraph and answers with changes by a schema. What cannot be done comes back as a message for the model.
- `Druk.Tool`: `druk read`, `druk revise` and `druk compare`, and the tools `read_docx`, `revise_docx` and `compare_docx` for language models.
- In Word files, no line ends between "§" and the number of a heading or a point any more.
- Fixed: in a Word file with the changes between two versions, a number that is plain text there, such as that of a heading, counted what is gone as well. Whoever accepted all the changes read "§ 4" where the new version says "§ 3". Now such numbers are those of the new version.
- `WordEdit` can say which of several equal words it means (`At`), and `WordProblem` tells notes, formulas and damaged parts from pictures.
- `Comparison.IsTruncated` says that there were more changes than the list holds.
- `llms.txt` lists the types of all packages.

Mended:

- `Druk.Pages`: small files that ask for endless work are refused quickly. Spaces and comments, objects in the wrong place, streams that lie in one another, pages named many times and rules for layers are all counted.
- `Druk.Pages`: a file whose encryption contradicts itself, or whose data open up to over 2 GB, is refused instead of causing an exception.
- `Druk.Pages`: only known kinds of notes stay on a page. Of films, sounds and 3D models the picture stays, and their scripts are left out and reported as `PagesLoss.Actions`.
- `Druk.Pages`: bookmarks that lead to an address or another file are kept.
- `Druk.Pages`: `Lost` also tells of scripts of pages and links, files attached with `/AF`, bookmarks over 60 levels deep and, with the new `PagesLoss.PageNumbers`, page numbers of their own.
- `Druk.Pages`: links and bookmarks with only a part of an address, in a file that says from where they are seen, get the whole address. A link that tells where on it somebody clicked still does, unless its page is turned or gets another size, which is told as `PagesLoss.Actions`. A link that nobody sees stays one that nobody sees when its page is laid over another.
- `Druk.Pages`: a thousand pages that share one long list of things to draw with can be taken apart as well.
- `Druk`: after a new beginning of the page numbers, left and right pages follow the sheet of paper and not the number on it.
- `Druk`: in two versions compared, the points of a list in a column of a table that is new or gone have the right numbers, and accepting the changes takes such a column away.
- `Druk`: a reference in a heading has its number in the list of contents and in the running title as well.
- `Druk`: `Blanks()` also names what is empty only in the footer of a table that goes on on another page. It asks the footer about a few parts of the table, and only `PdfOptions.Final` looks at every page.
- `Druk`: the description of a link, which screen readers say, has the number of a reference in it.
- `Druk`: bookmarks leave out headings and every kind of text that are marked as gone, and a space at the beginning of a link in a heading stays.
- `Druk`: what `Document.Fill` has put in stays, whatever becomes of the dictionary, and names are compared as the dictionary compares them. Only a wrapper of your own around one has to stay as it is, because it is asked again for names that a single page brings up.
- `Druk`: SVG drawings that use the same element many times are read faster, and long values used too many times are refused.
- `Druk`: fonts with very many ligatures or composite glyphs no longer take minutes. A font may have up to 500 lists of substitutions for the features in use.
- `Druk`: of several ICC profiles in a PNG file only the first is read.
- `Druk.Invoices`: sums of very large amounts are exact, and an early payment past the year 9999 is refused.
- `Druk.Ksef`: when the rate of a line could be one of several, all of them are named. A value of `KsefSystem` that does not exist leads to the test system, never to the real one.
- `Druk.Xsd`: `XsdUnshown.Where` is cut to its last 1000 characters, with "…" in front.
- `Druk.Signing`: adding hundreds of places for other signatures is fast, and time stamps whose fraction of a second ends in a nought are accepted.
- `Druk.Charts`: two charts with the same numbers are equal, and a list changed afterwards does not change the chart.

## 0.2.0-preview.4 (2026-12-31)

For contracts, letters and everything that goes back and forth:

- `newer.ChangesSince(older)` compares two versions of a document word by word and gives one with both in it, and a list of the changes. Numbers, dates and amounts stay whole, tables are compared row by row, and headings, points of lists, notes and sums keep the numbers of the version they belong to. The page shows what is new and what is gone (`Document.Markup` says how), `ToDocx` writes tracked changes of Word, and `ToMarkdown` writes them in the signs of CriticMarkup. `AcceptChanges()` and `RejectChanges()` give either version back.
- `TextStyle.Comment` puts a remark on some text: a note in the PDF, a comment in Word. `TextStyle.Highlight` is a colour behind the letters.
- `Blank` is a place that is still to be filled in. `Document.Blanks()` lists the ones that are left, `Document.Fill(…)` fills them in, and in a Word file they are fields to type into.
- `PdfOptions.Final` refuses a document that still has changes, comments or blanks, and says where they are.
- `Bundle` in `Druk.Pages` makes one file of many: a list of contents with links, a stamp on every page that says which enclosure it is, which page of how many and which page of the whole, bookmarks for the enclosures with the old ones below them, and page numbers in the reader that are those on the paper. With `MaxBytes` it makes several files, up to 1000, that are no larger than that, each with the whole list. Files that do not open are all named at once.
- New package `Druk.Xsd`: an official XML file and the schemas (XSD) it was made by become pages, with every value under the words that the schema has for it, codes in words, tables for what repeats, and balance sheets with their levels and years. It is made for any schema with words, and knows the shapes of the Polish Ministry of Finance: financial statements, PIT-11, PIT-4R, CIT-8, VAT-UE, PCC-3 and JPK_V7M. Files inside the XML come out as bytes, a signature is told and not verified, and what is not on the pages is listed.

With language models (`Druk.AI`):

- `DocumentJson.EditSchema`, `Numbered` and `Edit`: a model says only what changes in a document, words, rows, blocks, the title or a note, and the rest stays letter by letter. With `ChangesSince` somebody sees the old and the new before agreeing.
- `DocumentLook.Sources`: the model can refer to these and to no others, the list has your titles, `Done.Citations` says which text refers to what, and `Done.Uncited` which to nothing.
- `{{date of signing}}` in an answer becomes a `Blank`, so what is private never has to go to a model. `DocumentLook.Blanks` says which names there are, and `DocumentJson.Instructions` tells the model about both.
- `Done.Json` is the JSON that was read, without the words around it.

In `Druk.Tool`, for people and for language models:

- `druk make new.md changes.docx --since old.md` shows what has changed between two versions of a text, as tracked changes of Word or marked in a PDF file, and lists it.
- `druk join all.pdf one.pdf two.pdf --contents` makes a bundle of enclosures, in several files where `--max-size` asks for it, with words in English or Polish. `BundleWords.Polish` has them for programs.

Besides:

- The files are the same whatever the culture of the machine is, checked with all tests in Swedish, Thai and Persian as well. Nothing that was released had it wrong.
- A page taken from a file whose drawing is damaged keeps all fonts and pictures of its page. Before, some that other programs still find could stay behind.
- `SECURITY.md` says for every package what counts as a security bug, and what does not.
- `Druk.Tool` has what the MCP Registry asks for: its name in the README, the address of the feed and a description that is short enough.
- The tests run on GitHub, on Windows, Linux and macOS, with .NET 10 and 11.

## 0.2.0-preview.3 (2026-12-31)

For rows, tables and text:

- `Width.Auto.AtMost(200)`: as wide as the contents ask for, but no wider than that. It works with shares and together with `AtLeast`.
- On invoices a long address of e-mail is divided in its own column. Since shares make room for long words, it would have left the seller and the buyer beside it a strip.
- A cell over several columns that is wider than they are, such as the words before a sum, takes what it lacks from the column with `Width.Share` among them. Before, narrow columns beside it, such as the numbers of the rows, became wider too.
- `Width.Share` makes room for an amount or a word that does not fit, as long as the other shares have some to give. Before, columns kept their proportions and cut `1 234 567,89` in the middle.
- `VerticalAlign.Stretch`: frames side by side in a row, or in the cells of a table, become equally high, so that cards end on one line.
- `TableRow.Padding` and `Cell.Padding`: other room than in the rest of the table, for a taller header, a total that breathes or a picture that fills its cell.
- A paragraph with `MaxLines = 1` asks for no more room than its first word and the ellipsis need, so a long subject no longer pushes a short name beside it onto three lines. When the first word that does not fit is so long that half of the line would stay empty, such as an address, it is cut inside.
- When what stands below a `MultiColumn` moves to the next page and wants company, only the end of the columns goes along, and no longer all of them.
- `Paragraph.StyleName` names the style of a paragraph for Word files.
- One `Text`, `PageNumber` or other inline works where a block, a cell or a part of a row is wanted, just as a string does.
- `Document.Origin` and `AISystem` say in the file, in the words of IPTC, that an AI wrote it or had a part in it. Nothing is printed unless you ask for it.
- `Markdown.ReadInline` reads the words of a heading or a cell, and `MarkdownLook.Note` says what stands for `[^name]` when the text has no such note.
- `Shares.OnlyAmounts` leaves the percentages out, for amounts that are percentages themselves.

Three new packages:

- `Druk.Ksef` reads structured invoices of KSeF, the Polish national system, FA(3) and FA(2), and the official receipt (UPO), and sets everything in them as a document, with the QR codes that KSeF asks for, in Polish, English or both. What it cannot show is listed in `Unshown`.
- `Druk.AI` makes a document of the answer of a language model. The model says as JSON what stands there, by a schema for the strict modes of OpenAI and Google, both tried, and of Anthropic, by its documentation, and Druk decides how it looks and adds up the columns. Mistakes come back as sentences written for the model, each with its place in the JSON. `ToMarkdown()` writes any document as text, and `WithMarkdown()` puts that text into the PDF. The package calls no model.
- `Druk.Images` draws the pages of a document as PNG pictures that look as the PDF does: text, charts, drawings, photos and emoji, in plain C# and with the same bytes on every machine. `ToThumbnail` draws the first page of a long document without laying out the rest.

In `Druk.Tool`:

- A model can look at what it has made: with `look`, `make_document` answers with pictures of up to four pages, with or without writing a file.
- `druk make report.md report.png` writes every page as a picture.

For language models that write C#:

- `llms.txt`, in the repository and in the package: how to think of Druk, recipes that the tests compile and print, and all types in one line each.

Word files, after a look at 187 of them in Word itself:

- The second item of some numbered lists was another 1. Now each list has a definition of its own.
- The room below a paragraph and the room above the next one are both there. Word took only the larger.
- A line under a row at the end of a frame was missing in Word, and so was empty room there.
- A frame with a `MinHeight` was higher by its padding.
- `MaxLines` cuts text in headers and footers as it does in the PDF. In the body all of it stays.
- A last part of a row that is as wide as its text, such as the number of the page, reaches the right edge.
- Lines and the paragraphs that Word needs after a table took a point each, which could push the end of a page onto the next one. Now they take nothing.
- Joined cells, empty cells and frames in cells (`VerticalAlign.Stretch`) are as high as in the PDF.
- Headings that are not to be listed have styles of their own, `Unlisted Heading 1` to `6`, instead of the one of the title of a list of contents.

In `Druk.Signing` the token of `SignAsync` is called `ct`, as everywhere else. Only calls that name it have to change.

The guide for those who come from QuestPDF said that `LineHeight` is the same there. It is not, and the guide says now how to convert it.

## 0.2.0-preview.2 (2026-12-31)

- `Drawing.LoadSvg` and `TryLoadSvg` read words as well: `text` and `tspan` with places, anchors, base lines, letter spacing, `textLength` and a line around the letters. They are set in the font of the text around the drawing and stay text, which can be found and read aloud. Before, a file with words was refused.
- They read `paint-order`.
- Characters that nobody sees no longer leave a mark or stop a document: U+200E, which Windows adds to what is copied from its windows, U+2066, U+2068, U+2069 and their like. The four that make text run from right to left are refused, because Druk cannot do that.

## 0.2.0-preview.1 (2026-12-31)

New in Druk, for whole books and reports:

- `Contents` makes a table of contents, `PageOf` says on which page a block stands, and `Leader` fills a line with dots or room.
- `Document.HeadingNumbers` numbers headings, `NumberOf` says the number of one, and `RunningTitle` puts the title of the section into a header or a footer.
- `Footnote`: notes at the foot of the page, which go on on the next one when they are long.
- `MultiColumn`: text in columns that end at the same height.
- Page numbers in Roman numerals or letters and from any number (`PageSetup.Numbers`, `FirstNumber`), other headers and footers on even pages (`EvenHeader`, `EvenFooter`) and margins that change sides there (`Mirrored`). `PageBreak.Side` begins a chapter on a right page.
- `PageSetup.Background` and `FirstBackground`: what lies under the whole page, such as a cover, a bar along the edge or marks to fold a letter at.
- `Document.HeadingSpaces` and `Contents.LevelGaps` say once how much room there is around headings and in a table of contents.

For tables:

- `Table.Footer`: rows at the bottom of every page of a table, such as the sum of the page and what is carried forward.
- `TableRow.GroupLevel`: headings of groups that come back when their group goes on on the next page.
- `TableColumn.LineUpAt` puts numbers one under another at their decimal mark; `TableColumn.Style` gives a column a look of its own.

For text:

- Fonts with PostScript outlines (`.otf`), those for Chinese, Japanese and Korean included, and variable fonts (`Font.At`). Variable ones with PostScript outlines (`CFF2`) are refused. `Font.Load(file, name)` takes one font of a collection (`.ttc`), and `Font.NamesIn` says which there are.
- Emoji in colours, from fonts with the tables `COLR` and `CPAL`.
- `TextStyle.Features`: ligatures, small capitals, old-style figures and figures of one width. `TextStyle.Superscript` and `Subscript`.
- `TextStyle.Hyphenation` divides long words at the ends of lines.
- `Paragraph.MaxLines`, `TextStyle.Unbroken` and `Block.LinesBefore`, which keeps a signature together with the last lines of the letter.
- Text that runs from right to left or whose letters join is refused (`UnknownScript`) instead of coming out wrong.

For pictures:

- `Drawing`: shapes, gradients, clips, opacity and words as a block. Used many times, it is in the file once. `InlineDrawing` puts one into a line of text, such as an icon, and with `TextSize` it grows with the text.
- `Drawing.LoadSvg` and `TryLoadSvg` read the drawing part of SVG. What they do not know is refused by name or listed.
- `Barcode`: Code 128 in its shortest form, GS1-128, EAN-13 and EAN-8.
- `Canvas`: blocks that draw themselves once they know their room.

For the file:

- Accessible files: `PdfOptions.Accessible` writes a tagged PDF that conforms to PDF/UA-1, and there are PDF/A-2a and 3a. `Description`, `NamesRows` and `TextStyle.Language` say what a page only shows.
- `PdfOptions.Password` encrypts the file with AES-256.
- `FirstThatFits` prints the first of several variants for which there is room.
- A refusal lists all mistakes at once (`Rejected.Others`).
- `Done.Areas` says where on the pages blocks stand, and `PdfOptions.ShowBlocks` draws lines around them.
- `Done.Shortened` lists the places where text was left out because of `MaxLines`.
- A report of 200 pages takes a quarter less time, an invoice a sixth less. Files are packed in a slightly different way, so their bytes differ from those of 0.1.

New packages:

- `Druk.Charts`: bars, lines, shares of a whole and small lines in tables, drawn as shapes.
- `Druk.Math`: formulas written as in LaTeX, set by the rules that a font for formulas has in its table `MATH`, as drawings whose letters are text. What it does not know is refused by name and place.
- `Druk.Invoices`: one set of data gives both the XML (Factur-X and ZUGFeRD in the profiles EN 16931 and Basic, XRechnung 3.0) and the visible invoice, in English, German, Polish or French, with a QR code for transfers in euros (SEPA) or in zlotys. Mistakes come back all at once, each with its place and its rule. `TransferCode` makes the text of such a code for any document.
- `Druk.Markdown`: CommonMark with the tables, notes and lists of things to do of GitHub as blocks of a document, and formulas between dollars with `Druk.Math`. What could not be printed as written is told in sentences.
- `Druk.Docx`: `document.ToDocx()` writes the same document as a Word file to go on editing, with styles, numbering, notes, tables, sections and fields of Word, and tells what Word will show otherwise.
- `Druk.Signing`: PAdES signatures (B-B, and B-T with your time stamp function), with a certificate or a key kept elsewhere, several signatures in one file, certification, and files with a password.
- `Druk.Pages`: joins, splits, reorders and turns pages of existing PDF files, puts stamps and page numbers on them, prints on a letterhead. Opens damaged and encrypted files.
- `Druk.Preview`: `document.ToSvg()` draws every page as an SVG picture that needs nothing beside it, and `Preview.Show` shows a document in the browser and follows changes under `dotnet watch`.
- `Druk.Tool`: the command `druk` makes PDF and Word files from Markdown and joins PDF files, and `druk mcp` does it for language models.
- `Druk.Hyphenation`: where words are divided in 12 languages. `Druk.Fonts.Emoji`: Noto Color Emoji.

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
