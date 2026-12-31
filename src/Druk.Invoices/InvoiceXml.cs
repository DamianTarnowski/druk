using System.Globalization;
using System.Text;

namespace Druk;

/// <summary>
/// Writes a checked invoice as Cross Industry Invoice D16B, the UN/CEFACT syntax of EN 16931 (CEN/TS 16931-3-3). The order of the elements is that of its schema, and
/// the names BT and BG in the remarks are those of the standard.
/// </summary>
internal sealed class InvoiceXml(Invoice invoice, FacturXProfile profile, InvoiceTotals totals, Vat? common)
{
    private readonly StringBuilder _text = new(4096);
    private readonly Stack<string> _open = [];

    public byte[] Write()
    {
        _text.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"" +
            " xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:qdt=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\"" +
            " xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">\n");
        _open.Push("rsm:CrossIndustryInvoice");

        Open("rsm:ExchangedDocumentContext");
        if (profile == FacturXProfile.XRechnung) Inside("ram:BusinessProcessSpecifiedDocumentContextParameter", "ram:ID", "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"); // BT-23
        Inside("ram:GuidelineSpecifiedDocumentContextParameter", "ram:ID", profile switch // BT-24
        {
            FacturXProfile.XRechnung => "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0",
            FacturXProfile.Basic => "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
            _ => "urn:cen.eu:en16931:2017",
        });
        Close();

        Open("rsm:ExchangedDocument");
        Value("ram:ID", invoice.Number); // BT-1
        Value("ram:TypeCode", invoice.Kind switch { InvoiceKind.Correction => "384", InvoiceKind.CreditNote => "381", _ => "380" }); // BT-3
        Date("ram:IssueDateTime", invoice.Issued); // BT-2
        foreach (var note in invoice.Notes) if (Words.Clean(note) is not null) Inside("ram:IncludedNote", "ram:Content", note); // BT-22
        Close();

        Open("rsm:SupplyChainTradeTransaction");
        for (var i = 0; i < invoice.Lines.Count; i++) Line(i);
        Agreement();
        Delivery();
        Settlement();
        Close();
        Close();
        return Encoding.UTF8.GetBytes(_text.ToString());
    }

    private void Line(int i)
    {
        var line = invoice.Lines[i];
        Open("ram:IncludedSupplyChainTradeLineItem");
        Open("ram:AssociatedDocumentLineDocument");
        Value("ram:LineID", (i + 1).ToString(CultureInfo.InvariantCulture)); // BT-126
        if (Words.Clean(line.Note) is not null) Inside("ram:IncludedNote", "ram:Content", line.Note); // BT-127
        Close();
        Open("ram:SpecifiedTradeProduct");
        if (Words.Clean(line.Gtin) is { } gtin) Value("ram:GlobalID", InvoiceCodes.Tight(gtin), "schemeID", "0160"); // BT-157
        Value("ram:SellerAssignedID", line.ItemNumber); // BT-155
        Value("ram:BuyerAssignedID", line.BuyerItemNumber); // BT-156
        Value("ram:Name", line.Name); // BT-153
        Value("ram:Description", line.Description); // BT-154
        Close();
        Open("ram:SpecifiedLineTradeAgreement");
        Open("ram:NetPriceProductTradePrice");
        Value("ram:ChargeAmount", line.Price.ToString("0.00####", CultureInfo.InvariantCulture)); // BT-146
        if (line.PriceFor != 1) Value("ram:BasisQuantity", Plain(line.PriceFor), "unitCode", line.Unit); // BT-149, BT-150
        Close();
        Close();
        Open("ram:SpecifiedLineTradeDelivery");
        Value("ram:BilledQuantity", Plain(line.Quantity), "unitCode", line.Unit); // BT-129, BT-130
        Close();
        Open("ram:SpecifiedLineTradeSettlement");
        Tax("ram:ApplicableTradeTax", line.Vat); // BT-151, BT-152
        if (line.Period is { } period) Period(period); // BG-26
        foreach (var one in line.Discounts) Adjustment(one, false, null); // BG-27
        foreach (var one in line.Surcharges) Adjustment(one, true, null); // BG-28
        Inside("ram:SpecifiedTradeSettlementLineMonetarySummation", "ram:LineTotalAmount", Money(totals.LineNets[i])); // BT-131
        Close();
        Close();
    }

    private void Agreement()
    {
        Open("ram:ApplicableHeaderTradeAgreement");
        Value("ram:BuyerReference", invoice.BuyerReference); // BT-10
        Party("ram:SellerTradeParty", invoice.Seller);
        Party("ram:BuyerTradeParty", invoice.Buyer);
        if (Words.Clean(invoice.OrderNumber) is not null) Inside("ram:BuyerOrderReferencedDocument", "ram:IssuerAssignedID", invoice.OrderNumber); // BT-13
        if (Words.Clean(invoice.ContractNumber) is not null) Inside("ram:ContractReferencedDocument", "ram:IssuerAssignedID", invoice.ContractNumber); // BT-12
        Close();
    }

    private void Party(string name, InvoiceParty party)
    {
        Open(name);
        Value("ram:ID", party.Number); // BT-29, BT-46
        Value("ram:Name", party.Name); // BT-27, BT-44
        Value("ram:Description", party.LegalNotice); // BT-33
        if (Words.Clean(party.RegistrationNumber) is not null) Inside("ram:SpecifiedLegalOrganization", "ram:ID", party.RegistrationNumber); // BT-30, BT-47
        if (party.Contact is { } contact && (Words.Clean(contact.Name) ?? Words.Clean(contact.Phone) ?? Words.Clean(contact.Email)) is not null)
        {
            Open("ram:DefinedTradeContact");
            Value("ram:PersonName", contact.Name); // BT-41, BT-56
            if (Words.Clean(contact.Phone) is not null) Inside("ram:TelephoneUniversalCommunication", "ram:CompleteNumber", contact.Phone); // BT-42, BT-57
            if (Words.Clean(contact.Email) is not null) Inside("ram:EmailURIUniversalCommunication", "ram:URIID", contact.Email); // BT-43, BT-58
            Close();
        }
        Address(party.Address);
        if (party.ElectronicAddress is { } address) Inside("ram:URIUniversalCommunication", "ram:URIID", address.Value, "schemeID", address.Scheme); // BT-34, BT-49
        if (Words.Clean(party.VatNumber) is { } vat) Inside("ram:SpecifiedTaxRegistration", "ram:ID", InvoiceCodes.Tight(vat), "schemeID", "VA"); // BT-31, BT-48
        if (Words.Clean(party.TaxNumber) is not null) Inside("ram:SpecifiedTaxRegistration", "ram:ID", party.TaxNumber, "schemeID", "FC"); // BT-32
        Close();
    }

    private void Address(InvoiceAddress address)
    {
        Open("ram:PostalTradeAddress");
        Value("ram:PostcodeCode", address.PostCode);
        Value("ram:LineOne", address.Street);
        Value("ram:LineTwo", address.SecondLine);
        Value("ram:CityName", address.City);
        Value("ram:CountryID", address.Country);
        Value("ram:CountrySubDivisionName", address.Region);
        Close();
    }

    private void Delivery()
    {
        if (invoice.DeliveredTo is null && invoice.Delivered is null)
        {
            Line("<ram:ApplicableHeaderTradeDelivery/>"); // the schema wants it even when there is nothing to say
            return;
        }
        Open("ram:ApplicableHeaderTradeDelivery");
        if (invoice.DeliveredTo is { } place)
        {
            Open("ram:ShipToTradeParty");
            Value("ram:Name", place.Name); // BT-70
            Address(place.Address); // BG-15
            Close();
        }
        if (invoice.Delivered is { } day)
        {
            Open("ram:ActualDeliverySupplyChainEvent");
            Date("ram:OccurrenceDateTime", day); // BT-72
            Close();
        }
        Close();
    }

    private void Settlement()
    {
        Open("ram:ApplicableHeaderTradeSettlement");
        if (invoice.Payment is InvoicePayment.DirectDebit creditor) Value("ram:CreditorReferenceID", creditor.CreditorId); // BT-90
        if (invoice.Payment is InvoicePayment.Transfer reference) Value("ram:PaymentReference", Words.Clean(reference.Reference) ?? invoice.Number); // BT-83
        Value("ram:InvoiceCurrencyCode", invoice.Currency); // BT-5
        if (invoice.Payment is { } payment)
        {
            Open("ram:SpecifiedTradeSettlementPaymentMeans");
            Value("ram:TypeCode", payment switch { InvoicePayment.Transfer to => invoice.Currency == "EUR" && InvoiceCodes.IsSepa(InvoiceCodes.Tight(to.Iban)) ? "58" : "30", InvoicePayment.DirectDebit => "59", InvoicePayment.Card => "48", _ => "10" }); // BT-81
            switch (payment)
            {
                case InvoicePayment.Transfer transfer:
                    Open("ram:PayeePartyCreditorFinancialAccount");
                    Value("ram:IBANID", InvoiceCodes.Tight(transfer.Iban)); // BT-84
                    Value("ram:AccountName", transfer.Holder); // BT-85
                    Close();
                    if (Words.Clean(transfer.Bic) is { } bic) Inside("ram:PayeeSpecifiedCreditorFinancialInstitution", "ram:BICID", InvoiceCodes.Tight(bic)); // BT-86
                    break;
                case InvoicePayment.DirectDebit debit:
                    Inside("ram:PayerPartyDebtorFinancialAccount", "ram:IBANID", InvoiceCodes.Tight(debit.Iban)); // BT-91
                    break;
                case InvoicePayment.Card card:
                    Inside("ram:ApplicableTradeSettlementFinancialCard", "ram:ID", card.LastDigits); // BT-87
                    break;
            }
            Close();
        }
        foreach (var one in totals.Vat) Breakdown(one);
        if (invoice.Period is { } period) Period(period); // BG-14
        foreach (var one in invoice.Discounts) Adjustment(one, false, one.Vat ?? common); // BG-20
        foreach (var one in invoice.Surcharges) Adjustment(one, true, one.Vat ?? common); // BG-21
        Terms();

        Open("ram:SpecifiedTradeSettlementHeaderMonetarySummation"); // BG-22
        Value("ram:LineTotalAmount", Money(totals.Lines)); // BT-106
        if (invoice.Surcharges.Count > 0) Value("ram:ChargeTotalAmount", Money(totals.Surcharges)); // BT-108
        if (invoice.Discounts.Count > 0) Value("ram:AllowanceTotalAmount", Money(totals.Discounts)); // BT-107
        Value("ram:TaxBasisTotalAmount", Money(totals.Net)); // BT-109
        Value("ram:TaxTotalAmount", Money(totals.Tax), "currencyID", invoice.Currency); // BT-110
        Value("ram:GrandTotalAmount", Money(totals.Gross)); // BT-112
        if (totals.Paid != 0) Value("ram:TotalPrepaidAmount", Money(totals.Paid)); // BT-113
        Value("ram:DuePayableAmount", Money(totals.ToPay)); // BT-115
        Close();

        foreach (var one in invoice.Earlier)
        {
            Open("ram:InvoiceReferencedDocument"); // BG-3
            Value("ram:IssuerAssignedID", one.Number); // BT-25
            if (one.Issued is { } day) Inside("ram:FormattedIssueDateTime", "qdt:DateTimeString", Day(day), "format", "102"); // BT-26
            Close();
        }
        Close();
    }

    /// <summary>The VAT of one rate or case (BG-23), with the reason where there is none to pay.</summary>
    private void Breakdown(VatTotal one)
    {
        Open("ram:ApplicableTradeTax");
        Value("ram:CalculatedAmount", Money(one.Tax)); // BT-117
        Value("ram:TypeCode", "VAT");
        Value("ram:ExemptionReason", one.Vat switch { Vat.Exempt exempt => exempt.Reason, Vat.OutOfScope outside => outside.Reason, _ => null }); // BT-120
        Value("ram:BasisAmount", Money(one.Net)); // BT-116
        Value("ram:CategoryCode", one.Vat.Category); // BT-118
        Value("ram:ExemptionReasonCode", one.Vat switch { Vat.Exempt exempt => exempt.Code, Vat.ReverseCharge => "VATEX-EU-AE", Vat.WithinEU => "VATEX-EU-IC", Vat.Export => "VATEX-EU-G", Vat.OutOfScope => "VATEX-EU-O", _ => null }); // BT-121
        if (one.Vat is not Vat.OutOfScope || profile == FacturXProfile.XRechnung) Value("ram:RateApplicablePercent", Plain(one.Vat.Rate)); // BT-119, which XRechnung always wants
        Close();
    }

    private void Tax(string name, Vat vat)
    {
        Open(name);
        Value("ram:TypeCode", "VAT");
        Value("ram:CategoryCode", vat.Category);
        if (vat is not Vat.OutOfScope) Value("ram:RateApplicablePercent", Plain(vat.Rate));
        Close();
    }

    private void Adjustment(InvoiceAdjustment one, bool isCharge, Vat? vat)
    {
        Open("ram:SpecifiedTradeAllowanceCharge");
        Inside("ram:ChargeIndicator", "udt:Indicator", isCharge ? "true" : "false");
        if (one is { Percent: { } percent, Base: { } from })
        {
            Value("ram:CalculationPercent", Plain(percent)); // BT-94, BT-101, BT-138, BT-143
            Value("ram:BasisAmount", Money(from)); // BT-93, BT-100, BT-137, BT-142
        }
        Value("ram:ActualAmount", Money(one.Amount)); // BT-92, BT-99, BT-136, BT-141
        Value("ram:Reason", one.Reason); // BT-97, BT-104, BT-139, BT-144
        if (vat is not null) Tax("ram:CategoryTradeTax", vat); // BT-95, BT-102
        Close();
    }

    private void Terms()
    {
        var mandate = (invoice.Payment as InvoicePayment.DirectDebit)?.Mandate;
        var words = Words.Clean(invoice.Terms);
        foreach (var one in invoice.EarlyPayments) words += $"{(words is null ? "" : "\n")}#SKONTO#TAGE={one.Days}#PROZENT={Money(one.Percent)}#";
        if (invoice.EarlyPayments.Count > 0) words += "\n"; // XRechnung wants the end of the line as well
        if (words is null && invoice.Due is null && mandate is null) return;
        Open("ram:SpecifiedTradePaymentTerms");
        if (words is not null) Line($"<ram:Description>{Escaped(words)}</ram:Description>"); // BT-20
        if (invoice.Due is { } due) Date("ram:DueDateDateTime", due); // BT-9
        Value("ram:DirectDebitMandateID", mandate); // BT-89
        Close();
    }

    private void Period(InvoicePeriod period)
    {
        Open("ram:BillingSpecifiedPeriod");
        Date("ram:StartDateTime", period.From);
        Date("ram:EndDateTime", period.To);
        Close();
    }

    private void Date(string name, DateOnly day) => Inside(name, "udt:DateTimeString", Day(day), "format", "102");

    private static string Day(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Plain(decimal value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private void Open(string name)
    {
        Line($"<{name}>");
        _open.Push(name);
    }

    private void Close()
    {
        var name = _open.Pop();
        Line($"</{name}>");
    }

    private void Inside(string outer, string name, string? value, string? attribute = null, string? said = null)
    {
        Open(outer);
        Value(name, value, attribute, said);
        Close();
    }

    /// <summary>An element with text, or nothing at all when there is no text: XRechnung allows no empty ones.</summary>
    private void Value(string name, string? value, string? attribute = null, string? said = null)
    {
        if (Words.Clean(value) is { } text) Line($"<{name}{(attribute is null ? "" : $" {attribute}=\"{said}\"")}>{Escaped(text)}</{name}>"); // what stands in attributes are codes that were checked
    }

    private void Line(string text) => _text.Append(' ', 2 * _open.Count).Append(text).Append('\n');

    private static string Escaped(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
