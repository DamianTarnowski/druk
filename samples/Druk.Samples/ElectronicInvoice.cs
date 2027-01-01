using Druk.Fonts;

namespace Druk.Samples;

/// <summary>An invoice that carries its own data, as Factur-X (ZUGFeRD) with the EN 16931 profile. The page and the data come from the same record. The companies do not exist.</summary>
public static class ElectronicInvoice
{
    public static Druk.Invoice Data { get; } = new()
    {
        Number = "2026/147",
        Currency = "EUR",
        Issued = new(2026, 1, 2),
        Delivered = new(2026, 1, 2),
        Due = new(2026, 1, 16),
        OrderNumber = "USC-4711",
        Seller = new("Signpost GmbH", new("Mühlenweg 12", "10115", "Berlin", "DE")) { VatNumber = "DE123456789", Contact = new("Rosa Klein", "+49 30 5550147", "invoices@signpost.example") },
        Buyer = new("Upper Springs Council", new("Kirchplatz 1", "20095", "Hamburg", "DE")) { Number = "10023" },
        Lines =
        [
            new("Road sign, 900 mm", 8, 187.34m, new Vat.Standard(19)) { Unit = InvoiceUnit.Piece, ItemNumber = "S-900", Description = "Aluminium, reflective foil of class 2" },
            new("Post, galvanised", 8, 41.5m, new Vat.Standard(19)) { Unit = InvoiceUnit.Piece, ItemNumber = "P-60" },
            new("Fitting", 22, 12.05m, new Vat.Standard(19)) { Unit = InvoiceUnit.Piece, Discounts = [InvoiceAdjustment.OfPercent("Old stock", 10, 265.1m)] },
            new("Setting up", 6.5m, 58, new Vat.Standard(19)) { Unit = InvoiceUnit.Hour },
            new("Road signs explained, a book for schools", 40, 4.9m, new Vat.Standard(7)) { Unit = InvoiceUnit.Piece },
        ],
        Surcharges = [new("Freight", 45) { Vat = new Vat.Standard(19) }],
        Payment = new InvoicePayment.Transfer("DE89 3704 0044 0532 0130 00"),
        EarlyPayments = [new(7, 2)],
        Notes = ["Thank you for your order."],
    };

    public static Document Make() => Data.Check() switch
    {
        InvoiceResult.Done done => done.ToDocument(Liberation.Sans, new() { ShowPaymentCode = true }) with { Created = new(2026, 1, 2, 9, 0, 0, TimeSpan.Zero) },
        var refused => throw new InvalidOperationException(refused.ToString()),
    };
}
