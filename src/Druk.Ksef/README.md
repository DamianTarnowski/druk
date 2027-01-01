# Druk.Ksef

Structured invoices of [KSeF](https://ksef.podatki.gov.pl), the Polish national system of e-invoices, as documents for [Druk](https://www.nuget.org/packages/Druk). The XML goes in, and pages that people like to read come out: PDF, PDF/A, Word or SVG. In plain C#, without any other library, a browser or Node.

```csharp
using Druk;
using Druk.Fonts;

switch (KsefFile.Read(File.ReadAllBytes("invoice.xml")))
{
    case KsefResult.Done done:
        var document = done.ToDocument(Liberation.Sans, new() { KsefNumber = "1234563218-20260216-0A1B2C3D4E5F-6A" });
        if (document.ToPdf() is PdfResult.Done pdf) File.WriteAllBytes("invoice.pdf", pdf.Bytes);
        foreach (var part in done.Unshown) Console.WriteLine(part); // Fa/Nowe: something that the schema does not know
        break;
    case KsefResult.Rejected refused:
        Console.WriteLine($"{refused.Reason}: {refused.Message} {refused.Where}"); // Missing: ... Fa/P_2
        break;
}
```

`Liberation.Sans` is in the package `Druk.Fonts.Liberation`; any `FontFamily` with the Polish letters and a bold font will do.

## What it reads

| | |
|---|---|
| FA(3) | the invoice of KSeF 2.0, with its annex |
| FA(2) | the invoice of KSeF 1.0 |
| UPO 4-3 and 4-2 | the official receipt for invoices that were sent |

All seven kinds: VAT, KOR, ZAL, ROZ, UPR, KOR_ZAL and KOR_ROZ. Anything else, such as FA(1), FA_RR or an invoice in UBL, is refused with a sentence that says what it is.

## What it does

- **Shows everything that is in the file**: parties, lines with their codes and discounts, the sums for every rate with the VAT in złoty, what was before a correction and after it, settled advances, charges and deductions, payment, factoring, transport, new vehicles, orders, registers, the texts and tables of the annex. Codes are written in the words of the schema. Sections with nothing in them are not there.
- **Loses nothing quietly.** What it does not know is in `done.Unshown`, each with its place and value. For a file that keeps to its schema this list is empty. Marks that say no, like `P_16` with the value 2, are not printed and not listed.
- **QR codes** as the rules of KSeF want them. The link to look the invoice up is made from the NIP, the day of issue and the hash of the file, with its number or the word OFFLINE below. For an invoice issued offline give the signed link as `CertificateLink`, and the second code stands beside the first.
- **What comes from a test system says so.** With `Environment = KsefSystem.Test` or `Demo` the links lead to that system, and a line at the top says that the document has no legal effect.
- **Polish, English or both**: `Language = KsefLanguage.PolishAndEnglish`.
- Your own logo, colour and font, and with `AttachXml` the XML itself inside the PDF: `document.ToPdf(new() { Standard = PdfStandard.PdfA3b })`.
- **Takes files from strangers.** No document type definitions, nothing fetched from anywhere, limits for the size, the depth and the number of elements. A damaged file is refused and never causes an exception.

Read the file as bytes and give it as it is. The link in the QR code holds the hash of exactly these bytes, so an XML that was read as text and written again gives a link that KSeF does not know.

## The data alone

`done.Invoice` has the fields that programs ask for, as plain records: number, day, currency, seller and buyer, lines, sums for every rate, the amount to pay, due days and accounts. `done.Receipt` has those of a receipt.

```csharp
if (KsefFile.Read(bytes) is KsefResult.Done { Invoice: { } invoice })
    Console.WriteLine($"{invoice.Seller.Name}, {invoice.Number}: {invoice.ToPay} {invoice.Currency}");
```

A `Document` is a value, so `with` changes what you like, for example `document with { Page = document.Page with { Footer = new Paragraph(new PageNumber()) } }`, and `done.ToBlocks()` gives the blocks for a document of your own.

## What it does not do

It does not talk to KSeF, make XML or sign links. It does not check the invoice against the schema, nor whether its sums are right: the amounts on the page are those of the file. What it adds up itself is only the sum of the lines, the line "Razem" below the rates and the gross amounts beside them. It does not check the signature of a receipt. The pages are a picture of the invoice for people; the invoice is the XML.

Licensed under Apache-2.0.
