# Druk.Invoices

Electronic invoices for [Druk](https://www.nuget.org/packages/Druk). The same data give the XML that programs read (Factur-X, ZUGFeRD 2, XRechnung: the European standard EN 16931) and the pages that people read, so the two always say the same. In plain C#, without any other library.

```csharp
using Druk;
using Druk.Fonts;

var invoice = new Invoice
{
    Number = "2026/147", Currency = "EUR", Issued = new(2026, 1, 2), Delivered = new(2026, 1, 2), Due = new(2026, 1, 16),
    Seller = new("Signpost GmbH", new("Mühlenweg 12", "10115", "Berlin", "DE")) { VatNumber = "DE123456789" },
    Buyer = new("Upper Springs Council", new("Kirchplatz 1", "20095", "Hamburg", "DE")),
    Lines =
    [
        new("Road sign, 900 mm", 8, 187.34m, new Vat.Standard(19)) { Unit = InvoiceUnit.Piece, ItemNumber = "S-900" },
        new("Setting up", 6.5m, 58, new Vat.Standard(19)) { Unit = InvoiceUnit.Hour },
    ],
    Payment = new InvoicePayment.Transfer("DE89 3704 0044 0532 0130 00"),
};

switch (invoice.Check())
{
    case InvoiceResult.Done done:
        Console.WriteLine(done.Totals.ToPay);
        var document = done.ToDocument(Liberation.Sans, new() { Labels = InvoiceLabels.German, ShowPaymentCode = true });
        if (document.ToPdf(new() { Standard = PdfStandard.PdfA3b }) is PdfResult.Done pdf) File.WriteAllBytes("invoice.pdf", pdf.Bytes);
        break;
    case InvoiceResult.Rejected refused:
        foreach (var problem in refused.Problems) Console.WriteLine(problem); // Lines[2].Price: A price is never negative. For what is taken back, make the quantity negative. (BR-27)
        break;
}
```

`invoice.Check(FacturXProfile.XRechnung)` asks for what a German administration wants as well, such as the Leitweg-ID in `BuyerReference`. `done.Xml` is then the file to send.

## What it does

- **Adds up** as EN 16931 says: every line rounded, the VAT of a rate from its sum, halves away from zero. `done.Totals` has all of it, to compare with your own program.
- **Looks before it writes.** All mistakes come at once, each with its place, a sentence and the rule behind it: what is missing, sums that need a due date, wrong check digits of an IBAN or a GTIN, countries and currencies that do not exist, what each kind of VAT asks of the seller and the buyer. Whatever the data say, the answer is a file or a refusal, never an exception.
- **Seven kinds of VAT**: `Vat.Standard`, `Zero`, `Exempt`, `ReverseCharge`, `WithinEU`, `Export` and `OutOfScope`. The sentence that the law wants stands on the page.
- Discounts and surcharges on lines and on the whole, prices for 100 pieces, early payment, what was already paid, periods, orders and contracts, corrected invoices (384) and credit notes (381).
- Payment by SEPA transfer, direct debit, card or cash, and a **QR code for the transfer** (EPC069-12, known as GiroCode).
- **Pages** in English, German, Polish and French: a table that carries its sum over to the next page, a total that never stands without lines, small print for the VAT. Every word, colour and way to write a number can be changed: `InvoiceLabels.German with { Invoice = "Honorarnote" }`.

`done.ToDocument` gives a `Document` like any other, so `with { Page = ..., Created = ... }` changes what you like. For pages of your own take `done.ToBlocks()`, or write them yourself and put in `done.Attachment`.

`ShowPaymentCode` prints a QR code that the apps of banks read: in euros the one known as GiroCode, in zlotys to a Polish account the "2D" code of the Polish Bank Association. `TransferCode.InEuros` and `TransferCode.InZlotys` make the same codes for invoices and letters that you set yourself:

```csharp
if (TransferCode.InZlotys("Zakład Znaków", "PL61 1090 1014 0000 0712 1981 2874", 123.45m, "FV 12/2026") is { } code) body.Add(new QrCode(code));
```

Has your program a class called `Invoice` as well? Say which one you mean: `using Invoice = Druk.Invoice;`.

## Profiles

| | |
|---|---|
| `EN16931` | Factur-X and ZUGFeRD 2 with everything below |
| `XRechnung` | version 3.0, in the syntax CII |
| `Basic` | has no place for descriptions, item numbers, contacts, cards, the BIC and some more. An invoice that has them is refused, and nothing is left out quietly |

## What it does not do

It does not read invoices, write UBL or send anything. It knows no tax representatives, no payee other than the seller (as in factoring), no VAT in a second currency, no accounts without an IBAN, no attachments inside the XML and no prices before a discount. An electronic address is where a program sends the invoice, so it is in the XML and not on the page. Whether an invoice is right in the eyes of a tax office, a program cannot promise.

One validator, Mustang, may remark on an empty element `ApplicableHeaderTradeDelivery` when an invoice says neither when nor where it was delivered. Older versions of the schema demand it, so it stays; give `Delivered`, and it is gone.

Licensed under Apache-2.0.
