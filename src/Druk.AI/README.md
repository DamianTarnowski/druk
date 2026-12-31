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

## A document as text

`document.ToMarkdown()` writes any document of Druk as Markdown: for a model that has to read it, for a search to index, or to compare what was printed with what was asked for. Headings keep their numbers, tables stay tables, charts become tables of their numbers, and pictures are their descriptions. Headers, footers and the numbers of pages are left out.

`document.WithMarkdown()` attaches that text to the PDF as another form of the same content, so that programs need not guess where a column begins. It needs PDF/A-3 or no standard at all:

```csharp
var result = document.WithMarkdown().ToPdf(new() { Standard = PdfStandard.PdfA3a });
```

What [Druk.Markdown](https://www.nuget.org/packages/Druk.Markdown) read comes out as Markdown that it reads the same. Give `ToMarkdown` the same `MarkdownLook`, and it knows code and formulas again.

## Saying that an AI wrote it

A document made here has `Origin = DocumentOrigin.WrittenByAI`, and the file says so in its metadata with the terms of IPTC, `DigitalSourceType` and, if you give `AISystem`, `AISystemUsed`. `DocumentLook.ShowOrigin` prints a line for people as well, in English or Polish, and `AINotice.For(document)` is the same line as a block. Set `Origin` to `WrittenWithAI` when people did most of it, or to `Unspecified` to say nothing.

This is one layer of marking, not compliance with a law. Article 50 of the EU AI Act asks for marks that machines can read, and the code of practice that goes with it speaks of several layers together. Metadata are lost when somebody prints the file or copies the text. What you have to do depends on your case, and this package gives no legal advice.
