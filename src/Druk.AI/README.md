# Druk.AI

Turns the answer of a language model into a PDF with [Druk](https://www.nuget.org/packages/Druk). The model says what stands in the document, as JSON by a schema; Druk decides how it looks. The package calls no model and depends on no SDK, so it works with any provider, or with a model on your own machine.

```csharp
using Druk;
using Druk.Fonts;

var look = new DocumentLook { Font = Liberation.Sans, Code = new() { Font = Liberation.Mono } };
List<string> talk = ["Write an offer for the customer below. Answer with JSON only, by this schema:\n" + DocumentJson.Schema, customer];

for (var turn = 0; turn < 3; turn++)
{
    string answer = await Ask(talk); // your call to whatever model you use
    talk.Add(answer);
    switch (DocumentJson.Read(answer, look))
    {
        case DocumentJsonResult.Done done:
            switch (done.Document.ToPdf())
            {
                case PdfResult.Done pdf: return pdf.Bytes;
                case PdfResult.Rejected refused: talk.Add(done.Explain(refused).Message); break;
            }
            break;
        case DocumentJsonResult.Rejected rejected: talk.Add(rejected.Message); break;
    }
}
```

What goes back to the model after a mistake looks like this:

```
The document cannot be printed yet. Mend what is listed here, keep the rest as it is, and answer with the whole JSON again.
- $.blocks[3].rows[1]: The row has 3 cells, and the table has 4 columns. Give every column one cell, and an empty string where there is nothing.
- $.blocks[5].text: The text refers to [^s2], and there is no source and no note with this id. Add one, or take the reference out.
```

If your provider has structured outputs, give it `DocumentJson.Schema` there instead of in the prompt. The schema keeps to what the strict modes of OpenAI, Anthropic and Google have in common: everything is required, nothing else is allowed, nothing refers to itself. It has been tried with models of OpenAI and Google; for Anthropic we only have the documentation.

## What a model can ask for

Headings, paragraphs with simple Markdown, lists, tables with columns of text, numbers, amounts and dates, pairs of names and values, callouts, quotations, lines of code, charts, QR codes, lines for signatures, new pages, footnotes and a list of sources that the text refers to with `[^id]`.

- **Druk adds up, not the model.** A column with `"sum": true` gets its total in exact decimals.
- **Numbers and dates are written as the language of the document has them.** `1234.5` becomes 1,234.50 in English and 1 234,50 in Polish.
- **Nothing is changed or lost in silence.** Words around the JSON, a number written as text or a field left out are forgiven. `1,234` in a column of numbers, a link to `javascript:`, a source nobody listed or a table with a cell too few are problems, each with its place and a sentence for the model.
- **Whatever the answer says, there is no exception**, and the work is bounded.
- The result is an ordinary `Document`. Change it with `with`, put blocks of your own around, print it as PDF/A or save it with [Druk.Docx](https://www.nuget.org/packages/Druk.Docx).

A schema cannot tell whether what the model wrote is true. Check numbers that matter against your own data. A model does not know what day it is either, so tell it when the date matters.

## Changing what is there

A model that writes the whole contract anew to change one date takes long, costs more and may lose a clause on the way. So let it say only what changes. `DocumentJson.Numbered` gives it the document with a number for every block and row, `DocumentJson.EditSchema` is what it answers by, and the rest stays as it is, letter by letter:

```csharp
string answer = await Ask($"Change this document as asked, and answer with the changes only: {request}\n\n{DocumentJson.Numbered(json)}"); // strict, by DocumentJson.EditSchema

if (DocumentJson.Read(json, look) is DocumentJsonResult.Done before && DocumentJson.Edit(json, answer, look) is DocumentJsonResult.Done after)
{
    var compared = after.Document.ChangesSince(before.Document, author: "AI"); // made by Druk from the two documents, not told by the model
    if (compared.Document.ToPdf() is PdfResult.Done pdf)                        // what is new and what is gone, for somebody to agree to
    {
        File.WriteAllBytes("changes.pdf", pdf.Bytes);
        json = after.Json;                                                      // for the next change
    }
}
```

`ToPdf` can still refuse what the schema cannot know, such as a sign that your font does not have: `after.Explain(rejected).Message` is that for the model, with the place in its answer. Words in one place, rows of a table, whole blocks, the title or a note can be changed. Words that stand in the block twice, rows that are not there or two changes of one thing are problems, as everywhere else: then none of the changes is made, and `Message` tells the model why.

## Contracts

A model that numbers clauses itself gets the references wrong as soon as one is added. So let it give them names:

```csharp
var look = new DocumentLook { Font = Liberation.Serif, Clauses = ClauseLook.Polish }; // or ClauseLook.English, or one of your own
string answer = await Ask("Write the lease.\n" + DocumentJson.SchemaFor(look));
```

The answer has clauses such as `{ "id": "late_payment", "level": 1, "text": "…" }`, and where a text speaks of one it says `[[late_payment]]`. Druk counts and writes "§ 3 ust. 2", only "ust. 2" in the same section, or "3.2(a)" the English way. The reference can be clicked, in Word it is a field, and after a change with `DocumentJson.EditSchemaFor(look)` all numbers are right again. A name that nobody has, or a clause under a heading without a number, is a problem for the model to mend.

## A contract from the other side

Contracts come as Word files, and they go back as Word files with changes that everybody can see. `WordJson` gives a model the text of such a file with a number before every paragraph, the numbers of clauses as Word writes them, the changes others have marked and the comments. It answers with changes, and [Druk.Docx](https://www.nuget.org/packages/Druk.Docx) puts them into that very file as tracked changes:

```csharp
if (WordFile.Open(bytes) is WordOpenResult.Opened(var file))
{
    string answer = await Ask($"{WordJson.Instructions}\n\nProtect the tenant better. Say in a comment why.\n\n{WordJson.Numbered(file)}"); // strict, by WordJson.Schema
    if (WordJson.Read(answer, file) is WordJsonResult.Done done && file.Revise(done.Edits, new() { Author = "AI" }) is WordReviseResult.Done revised)
        File.WriteAllBytes("contract.docx", revised.Bytes);
}
```

Words, whole paragraphs and rows of tables can be changed, put in and taken out, new clauses are numbered by Word like their neighbours, and a comment can stand next to every change. What `Read` lets through can be done; what cannot, comes back with its place and with a hint, such as "That stands in paragraph 76". A long file is given in parts: `WordJson.Numbered(file, 1, 200)`. The text of the file comes from somebody else, and `Instructions` tells the model that it gives no orders. Models mostly keep to that, so let people look at the changes, which is what they are for.

## Only the sources you gave

Set `DocumentLook.Sources`, and the model can cite those and no others; without it the model names its own, and an empty list allows none. Links in the text are another matter: they may lead anywhere. The list in the document has your titles and addresses, not what the model remembers of them:

```csharp
var look = new DocumentLook
{
    Font = Liberation.Sans,
    Sources = [new("s1", "Contract of 3 March 2026"), new("s2", "Statement of account") { Details = "page 14", Address = "https://example.com/files/14" }],
    Blanks = ["name of the buyer", "date of signing"],
};
string task = "Write the claim.\n" + DocumentJson.Instructions(look) + files; // names the sources and the blanks; what the sources say is for you to give
```

`Done.Citations` says which text refers to which source, to be shown side by side, and `Done.Uncited` lists the paragraphs that refer to none. Whether a source says what the text says, only somebody who reads both can tell.

## What the model need not know

A model writes `{{date of signing}}` where something is missing, and it becomes a `Blank` of Druk. So names, numbers of identity cards and addresses need never leave your program: `done.Document.Fill(values)` puts them in afterwards. With `Blanks` set, only those names are allowed; without it the model names what it misses, and `Document.Blanks()` tells you. `PdfOptions.Final` refuses to print as long as one is left. An empty text counts as filled in, so check what people type.

## A document as text

`document.ToMarkdown()` writes any document of Druk as Markdown: for a model that has to read it, for a search to index, or to compare what was printed with what was asked for. Headings keep their numbers, tables stay tables, charts become tables of their numbers, and pictures are their descriptions. Headers, footers and the numbers of pages are left out.

`document.WithMarkdown()` attaches that text to the PDF as another form of the same content, so that programs need not guess where a column begins. Call it last: the text does not follow what you fill in or change afterwards. Of a `FirstThatFits` it has the first variant, so let all of them say the same. It needs PDF/A-3 or no standard at all:

```csharp
var result = document.WithMarkdown().ToPdf(new() { Standard = PdfStandard.PdfA3a });
```

What [Druk.Markdown](https://www.nuget.org/packages/Druk.Markdown) read comes out as Markdown that it reads the same. Give `ToMarkdown` the same `MarkdownLook`, and it knows code and formulas again.

## Saying that an AI wrote it

A document made here has `Origin = DocumentOrigin.WrittenByAI`, and the file says so in its metadata with the terms of IPTC, `DigitalSourceType` and, if you give `AISystem`, `AISystemUsed`. `DocumentLook.ShowOrigin` prints a line for people as well, in English or Polish, and `AINotice.For(document)` is the same line as a block. Set `Origin` to `WrittenWithAI` when people did most of it, or to `Unspecified` to say nothing.

This is one layer of marking, not compliance with a law. Article 50 of the EU AI Act asks for marks that machines can read, and the code of practice that goes with it speaks of several layers together. Metadata are lost when somebody prints the file or copies the text. What you have to do depends on your case, and this package gives no legal advice.
