# Druk.Xsd

Official XML files as pages that people can read, for [Druk](https://www.nuget.org/packages/Druk). Offices describe their files with schemas (XSD), and good schemas say in words what every field and every code means. This package takes the XML and its schemas, and sets each value under those words: as PDF, PDF/A, Word or SVG. One mechanism for every form, in plain C#, without any other library.

It knows more about the files of the Polish Ministry of Finance: financial statements (SFJINZ, SFJMAZ, SFJMIZ, SFJOPZ), PIT-11, PIT-4R, CIT-8 with its annexes, VAT-UE, PCC-3, JPK_V7M.

```csharp
using Druk;
using Druk.Fonts;

// Once, when the program starts: the schema of the form and all that it imports, in any order.
if (XsdSchemas.Read([.. Directory.GetFiles("schemas/pit-11", "*.xsd").Select(File.ReadAllBytes)]) is not XsdSchemasResult.Done { Schemas: var schemas }) return;

switch (schemas.Open(File.ReadAllBytes("pit-11.xml")))
{
    case XsdResult.Done done:
        if (done.ToDocument(Liberation.Sans).ToPdf() is PdfResult.Done pdf) File.WriteAllBytes("pit-11.pdf", pdf.Bytes);
        foreach (var part in done.Unknown) Console.WriteLine(part); // on the pages, but the schema does not know it
        break;
    case XsdResult.Rejected refused:
        Console.WriteLine($"{refused.Reason}: {refused.Message} {refused.Where}");
        break;
}
```

`Liberation.Sans` is in the package `Druk.Fonts.Liberation`; any `FontFamily` with the letters you need and a bold font will do.

## What it does

- **The words of the schema**: titles from the words of sections, names from the words of fields, codes such as `PL` or `1` in the words of their value. A text too long for its place is cut, and stands whole at the end under the number of the field. A field without words is called by its name: `OrderDate` is "Order date".
- **Shapes of a document**, not of a tree: name and value side by side, elements that repeat as a table, sections with the same fields as a table with a row for each, addresses in one place, periods on one line, amounts below one another at the right.
- **Financial statements**: balance sheet, profit and loss, cash flows and changes in equity as tables with a column for each year and with levels, numbered as the law does it, with the lines that the company added ("w tym").
- **Files inside**, such as notes to a statement in Base64: the page says name and size, `done.Files` has the bytes, and `AttachFiles` puts them into the PDF.
- **Signatures** (XAdES), inside the file or around it, as XML or in Base64, by one person or several: who signed and when, as the file itself has it, on the page and in `done.Signatures`, with the words that nobody has verified it.
- **Loses nothing quietly.** What the schema does not know is shown under its own name and listed in `done.Unknown`. What is not on the pages is in `done.Unshown`. Both are empty for a file that keeps to its schema.
- **Takes files from strangers.** No document type definitions, nothing fetched from anywhere, limits for the size, the depth and the number of elements, and types that hold themselves cost nothing. A damaged schema or file is refused and never causes an exception.

`XsdSchemas` never changes, so one serves all threads. Schemas are not in this package, because offices publish new ones every year. Those of the Polish Ministry of Finance are at [crd.gov.pl](http://crd.gov.pl), [podatki.gov.pl](https://www.podatki.gov.pl) and [gov.pl/kas](https://www.gov.pl/web/kas/struktury-e-sprawozdan). Download a form with everything that its `import` lines name; `schemas.Missing` lists namespaces that you forgot.

## Your own touch

```csharp
var look = new XsdLook
{
    Title = "PIT-11 za 2025 rok",
    Logo = new Image(logo),
    Accent = Colour.Hex("#0f766e"),
    Fields = new Dictionary<string, XsdField>
    {
        ["Podmiot2/OsobaFizyczna/PESEL"] = new() { Label = "Numer PESEL pracownika" }, // the end of a path, where the name alone means several
        ["Pouczenie"] = new() { Hidden = true },
        ["P_11"] = new() { Order = -1 }, // before those beside it
    },
};
```

`Language = XsdLanguage.English` changes the words that are not from the schema and how numbers and days are written, and picks the English words of a schema that has them. `ShowCodes = false` leaves the numbers of fields out. A `Document` is a value, so `with` changes what you like, for example `document with { Page = document.Page with { Footer = new Paragraph(new PageNumber()) } }`, and `done.ToBlocks()` gives the blocks for a document of your own.

## What it does not do

It does not validate: an amount with letters in it stands on the page as it is. It does not check sums or signatures, make XML, or download schemas. The pages are not the official form with its boxes, but the same data to read, print and file. How good they are depends on the schema: where it has no words, there are only names. Of XML Schema 1.0 it reads what says where a value belongs and what it means; keys, patterns and limits are passed over.

Licensed under Apache-2.0.
