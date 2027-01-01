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
- **Two versions in one** (`newer.ChangesSince(older)`) are tracked changes of Word: accept them all and there is the new version, reject them and there is the old one, with the numbers it had. Only where a number is plain text, such as that of most headings or of a reference before Word has brought its fields up to date, it is that of the new version in both. How things look is always taken from the new version; when a list went from numbers to dots, the list of changes says so. `TextStyle.Comment` is a comment, and a `Blank` a field to type into. When everything is rejected, LibreOffice leaves an empty paragraph where the last one before a table or before the end had come; Word does not.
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

## Word files that others have made

A contract that comes from the other side is not made by Druk, and it has to go back as the same file with changes that everybody can see. `WordFile` opens it, says what stands there, and puts edits in as tracked changes:

```csharp
if (WordFile.Open(File.ReadAllBytes("theirs.docx")) is WordOpenResult.Opened(var file))
{
    foreach (var one in file.Paragraphs) Console.WriteLine($"[{one.Number}] {one.Label} {one.Text}"); // [12] § 3 Payment is due in 30 days.

    var result = file.Revise(
    [
        new WordEdit.Replace(12, "14 days") { Old = "30 days", Comment = "As we agreed on the phone." },
        new WordEdit.Insert(12, "Later payments bear interest."),
        new WordEdit.InsertRow(40, ["Deposit", "4,000.00"]),
        new WordEdit.Remark(3, "Which annex is this?") { Quote = "Annex 2" },
    ], new() { Author = "A. Lawyer" });
    if (result is WordReviseResult.Done done) File.WriteAllBytes("back.docx", done.Bytes);
}
```

### As one text

```csharp
string words = file.ToText();
string forModel = file.ToText(new() { Markdown = true, Changes = true, Comments = true });
```

What is between the lines of a Word file is often what matters: `§ 3`, `2)` and `•` are not in its text, the small ¹ of article 417¹ is a 1 with a look, and what somebody has struck out stands beside what is new. `ToText` gives the words as people see them, for a search, an index or a language model:

```markdown
§ 4 Payment

1. The rent is {--5,000--}{++5,500++}{>>Ada Lovelace<<} a month[^1], under art. 417¹ of the code.
2. It is due {==within 14 days==}{>>Alan Turing: We asked for 30.<<}.

| Item | Net | VAT |
|---|---|---|
| Rent | 5,500.00 | 1,265.00 |

[^1]: Without electricity.
```

- **Tables** keep their columns, also where cells are merged. Without `Markdown` a row is `Rent | 5,500.00 | 1,265.00`.
- **Lists** keep the numbers of Word. Where Markdown would count otherwise, the number is written as text.
- **Changes** count as accepted, unless `Changes` is set: then old and new words stand there with the name of whoever changed them, in the signs of [CriticMarkup](https://github.com/CriticMarkup/CriticMarkup-toolkit). Nobody can forge them by typing such signs, nor a heading, a link or a table: those get a backslash.
- **Notes** stand at the end, boxes to tick are ☒ and ☐, pictures give their description, formulas stand in one line, such as `I = (K×r×d)/365`, and symbols of Wingdings are signs that everybody can read.
- **Controls** that show data of the file, such as its title or the number that a server has given a contract, say what was saved in the text. Word may show something newer when it opens the file. `Revise` refuses to change them, since Word would take the change back.

### In passages

A search by meaning (RAG) finds passages and not files, and a model with a small memory reads only some of them:

```csharp
foreach (var one in file.ToPassages(3000, new() { Markdown = true }))
    Add(one.Text, heading: string.Join(" > ", one.Above), paragraph: one.First);
```

Each has at most as many characters as you say. It begins at a heading or a clause where one is near, a table that goes on has its first row again, and a note stands with the words that refer to it. `Above` names the headings it stands under, such as `§ 4 Payment`, for whoever reads it, and `First` and `Last` are numbers of paragraphs, so that an answer can lead back to the place, or `Revise` change it.

In a trial with 90 questions about three made-up contracts, the clause with the answer came first for 89% of them, with passages of at most 600 characters and `text-embedding-3-large`. With pieces of 600 characters, cut wherever they end, it came first whole for 44%, and at least half of it for 76%.
- **Words that Word hides** are left out, so that nobody can say something to a machine that no person sees. They are in `Hidden` of each paragraph, and headers and footers in `Paragraphs`.

### Changes and comments

- **Numbers as Word shows them.** `Label` is what Word writes before a paragraph: "§ 3", "2.1.", "a)", also where styles, several lists or changed beginnings have a say in it.
- **Only words that differ are marked**, however the file has cut them into pieces, and new ones look like their neighbours. Refusing everything gives back the text from before, and accepting everything the text you asked for; Druk reads every changed paragraph once more to be sure.
- **What nobody has touched stays byte by byte**: styles, pictures, fields, settings, the changes and comments of others.
- **All or nothing.** Words that are not there, or that stand there twice when `At` does not say which are meant, two edits of one place, a locked field or a signed file are problems with a reason and, where it helps, the place that was probably meant.
- **Two versions compared.** `older.ChangesTo(newer)` gives the edits that make the one say what the other says, for a file that came back without marks. Tables are compared row by row and cell by cell, so a changed amount is a changed amount. What differs and cannot be a change is told in `Notices`, so show those to people as well: a new table, words that one of the files hides, other numbers before the clauses, a ticked box, a picture, a formula, a watermark, a chart, a note, a link that leads elsewhere or has become another word, an amount that stands under another column, another header over the same text. That is what Druk looks for, not everything in which two pages can differ, so somebody still has to read what is signed.
- **Nothing hidden passes unseen.** `Hidden` has the words that Word keeps from the reader, `JoinsNext` says that the end of a paragraph is marked as deleted and it will be one with the next, and `Unread` that the file takes in another one that cannot be read here. New words are never hidden, whatever stands beside them.
- **Nothing new gets lost.** When somebody accepts the changes, Word takes away all that stands where words were moved from, and all that stands in a field that goes. So new words come behind such a field, and an edit that could only stand in the place of moved words is refused with the reason.
- **Files of strangers.** Nothing a file says causes an exception, and size and depth have bounds. Nothing is fetched and no macro is run.

Only words are compared and changed, not how they look. A new table cannot be put in as a change, and neither can a row be taken out over which a merged cell reaches. Numbers in Chinese, Japanese, Hebrew or Arabic letters and in words are written with digits in `Label`, and fields `LISTNUM` are not counted. A plain space where the file has one that holds words together is no change, because nobody sees it and models write only those. Old files (`.doc`) and those locked with a password are refused.
