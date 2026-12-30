using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Druk.Fonts;

namespace Druk.Samples;

/// <summary>An invoice that carries its own data, as Factur-X (ZUGFeRD) with the EN 16931 profile. The companies do not exist.</summary>
public static class ElectronicInvoice
{
    private sealed record Item(string Name, decimal Quantity, decimal Price)
    {
        public decimal Net => Math.Round(Quantity * Price, 2);
    }

    private static readonly Item[] Items = [new("Road sign, 900 mm", 8, 187.34m), new("Post, galvanised", 8, 41.5m), new("Fitting", 22, 12.05m)];

    private const int Rate = 19;

    private static readonly DateTimeOffset Issued = new(2026, 1, 2, 9, 0, 0, TimeSpan.Zero);

    public static Document Make()
    {
        decimal net = Items.Sum(item => item.Net), tax = Math.Round(net * Rate / 100, 2);
        TextStyle quiet = new() { Colour = Colour.Grey(105) };
        return new()
        {
            Font = Liberation.Sans,
            Title = "Invoice 2026/147",
            Author = "Signpost GmbH",
            Language = "en",
            Created = Issued,
            Attachments = [Attachment.FacturX(Xml(net, tax), FacturXProfile.EN16931) with { Description = "The data of this invoice" }],
            Gap = 14,
            Body =
            [
                new Heading(1, "Invoice 2026/147"),
                new Paragraph("Issued and delivered on 2 January 2026, to be paid by 16 January 2026") { Style = quiet },
                new Row(new Column(new Paragraph("Seller") { Style = quiet }, "Signpost GmbH\nMühlenweg 12\n10115 Berlin, Germany\nVAT DE123456789"), new Column(new Paragraph("Buyer") { Style = quiet }, "Upper Springs Council\nKirchplatz 1\n20095 Hamburg, Germany")),
                new Table(Width.Share(), new(Width.Auto, Align.Right), new(Width.Auto, Align.Right), new(Width.Auto, Align.Right))
                {
                    Header = [new("Item", "Quantity", "Price, €", "Net, €")],
                    HeaderLine = new(1, Colour.Black),
                    RowLine = new(0.5, Colour.Grey(200)),
                    BottomLine = new(1, Colour.Black),
                    Rows = [.. Items.Select(item => new TableRow(item.Name, Text(item.Quantity, "0"), Text(item.Price), Text(item.Net)))],
                },
                new Table(Width.Share(), new(Width.Auto, Align.Right), new(Width.Auto, Align.Right))
                {
                    Rows = [new("", "Net", Text(net)), new("", $"VAT {Rate}%", Text(tax)), new("", "To pay", Text(net + tax)) { Style = TextStyle.Strong }],
                },
                "Bank account: DE89 3704 0044 0532 0130 00",
            ],
        };
    }

    private static string Text(decimal value, string format = "0.00") => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>The same invoice in the Cross Industry Invoice syntax.</summary>
    private static byte[] Xml(decimal net, decimal tax)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100", ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100", udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XElement Of(string name, params object[] content) => new(ram + name, content);
        XElement Date(string name, string day) => Of(name, new XElement(udt + "DateTimeString", new XAttribute("format", "102"), day));
        XElement Party(string role, string name, string code, string street, string city, params object[] more) =>
            Of(role, [Of("Name", name), Of("PostalTradeAddress", Of("PostcodeCode", code), Of("LineOne", street), Of("CityName", city), Of("CountryID", "DE")), .. more]);

        var invoice = new XElement(rsm + "CrossIndustryInvoice", new XAttribute(XNamespace.Xmlns + "rsm", rsm), new XAttribute(XNamespace.Xmlns + "ram", ram), new XAttribute(XNamespace.Xmlns + "udt", udt),
            new XElement(rsm + "ExchangedDocumentContext", Of("GuidelineSpecifiedDocumentContextParameter", Of("ID", "urn:cen.eu:en16931:2017"))),
            new XElement(rsm + "ExchangedDocument", Of("ID", "2026/147"), Of("TypeCode", "380"), Date("IssueDateTime", "20260102")),
            new XElement(rsm + "SupplyChainTradeTransaction",
                Items.Select((item, i) => Of("IncludedSupplyChainTradeLineItem",
                    Of("AssociatedDocumentLineDocument", Of("LineID", i + 1)),
                    Of("SpecifiedTradeProduct", Of("Name", item.Name)),
                    Of("SpecifiedLineTradeAgreement", Of("NetPriceProductTradePrice", Of("ChargeAmount", Text(item.Price)))),
                    Of("SpecifiedLineTradeDelivery", Of("BilledQuantity", new XAttribute("unitCode", "H87"), Text(item.Quantity, "0"))),
                    Of("SpecifiedLineTradeSettlement", Of("ApplicableTradeTax", Of("TypeCode", "VAT"), Of("CategoryCode", "S"), Of("RateApplicablePercent", Rate)),
                        Of("SpecifiedTradeSettlementLineMonetarySummation", Of("LineTotalAmount", Text(item.Net)))))),
                Of("ApplicableHeaderTradeAgreement",
                    Party("SellerTradeParty", "Signpost GmbH", "10115", "Mühlenweg 12", "Berlin", Of("SpecifiedTaxRegistration", Of("ID", new XAttribute("schemeID", "VA"), "DE123456789"))),
                    Party("BuyerTradeParty", "Upper Springs Council", "20095", "Kirchplatz 1", "Hamburg")),
                Of("ApplicableHeaderTradeDelivery", Of("ActualDeliverySupplyChainEvent", Date("OccurrenceDateTime", "20260102"))),
                Of("ApplicableHeaderTradeSettlement",
                    Of("InvoiceCurrencyCode", "EUR"),
                    Of("SpecifiedTradeSettlementPaymentMeans", Of("TypeCode", "58"), Of("PayeePartyCreditorFinancialAccount", Of("IBANID", "DE89370400440532013000"))),
                    Of("ApplicableTradeTax", Of("CalculatedAmount", Text(tax)), Of("TypeCode", "VAT"), Of("BasisAmount", Text(net)), Of("CategoryCode", "S"), Of("RateApplicablePercent", Rate)),
                    Of("SpecifiedTradePaymentTerms", Date("DueDateDateTime", "20260116")),
                    Of("SpecifiedTradeSettlementHeaderMonetarySummation", Of("LineTotalAmount", Text(net)), Of("TaxBasisTotalAmount", Text(net)),
                        Of("TaxTotalAmount", new XAttribute("currencyID", "EUR"), Text(tax)), Of("GrandTotalAmount", Text(net + tax)), Of("DuePayableAmount", Text(net + tax))))));

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new() { Encoding = new UTF8Encoding(false), Indent = true, NewLineChars = "\n" })) invoice.Save(writer);
        return stream.ToArray();
    }
}
