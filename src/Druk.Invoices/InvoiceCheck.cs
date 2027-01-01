using System.Globalization;

namespace Druk;

/// <summary>Looks at an invoice with the eyes of EN 16931 and of the profile, and says all that is wrong at once.</summary>
internal sealed class InvoiceCheck(Invoice invoice, FacturXProfile profile)
{
    private const int MostProblems = 100, MostLines = 100_000, MostAdjustments = 1_000;

    private readonly List<InvoiceProblem> _problems = [];
    private bool _countable = true; // whether every number that goes into the sums makes sense

    private bool IsBasic => profile == FacturXProfile.Basic;

    private bool IsGerman => profile == FacturXProfile.XRechnung;

    public InvoiceResult Look()
    {
        if (profile is not (FacturXProfile.EN16931 or FacturXProfile.XRechnung or FacturXProfile.Basic))
            return new InvoiceResult.Rejected([new("Profile", $"An invoice is written in the profile {nameof(FacturXProfile.EN16931)}, {nameof(FacturXProfile.XRechnung)} or {nameof(FacturXProfile.Basic)}, not in {profile}.")]);

        if (!Enum.IsDefined(invoice.Kind)) Wrong(nameof(Invoice.Kind), $"There is no kind {(int)invoice.Kind} of an invoice.", "BR-04");
        Text(nameof(Invoice.Number), invoice.Number, "An invoice needs a number.", "BR-02");
        if (invoice.Period is { } period) Period(nameof(Invoice.Period), period, "BR-29");
        if (invoice.Currency is null || !InvoiceCodes.Currencies.Contains(invoice.Currency)) Wrong(nameof(Invoice.Currency), $"'{invoice.Currency}' is not a currency. Write the three letters of ISO 4217, such as EUR.", "BR-05");
        Party(nameof(Invoice.Seller), invoice.Seller, true);
        Party(nameof(Invoice.Buyer), invoice.Buyer, false);
        if (invoice.DeliveredTo is { } place)
        {
            Text($"{nameof(Invoice.DeliveredTo)}.{nameof(place.Name)}", place.Name);
            Address($"{nameof(Invoice.DeliveredTo)}.{nameof(place.Address)}", place.Address, "BR-57", "BR-DE-10", "BR-DE-11");
        }
        Text(nameof(Invoice.BuyerReference), invoice.BuyerReference, IsGerman ? "XRechnung needs what the buyer wants the invoice to be found by. For a German administration it is the Leitweg-ID." : null, "BR-DE-15");
        Text(nameof(Invoice.OrderNumber), invoice.OrderNumber);
        Text(nameof(Invoice.ContractNumber), invoice.ContractNumber);
        Each(nameof(Invoice.Notes), invoice.Notes, MostAdjustments, (where, note) => Text(where, note));
        Each(nameof(Invoice.Earlier), invoice.Earlier, MostAdjustments, (where, one) => Text($"{where}.{nameof(one.Number)}", one.Number, "An earlier invoice needs its number.", "BR-55"));
        if (invoice.Kind == InvoiceKind.Correction && invoice.Earlier.Count == 0) Wrong(nameof(Invoice.Earlier), "A corrected invoice has to name the one it corrects.", "BR-DE-26");
        Payment();
        Amount(nameof(Invoice.Paid), invoice.Paid);

        var common = Lines();
        Each(nameof(Invoice.Discounts), invoice.Discounts, MostAdjustments, (where, one) => Adjustment(where, one, false, common));
        Each(nameof(Invoice.Surcharges), invoice.Surcharges, MostAdjustments, (where, one) => Adjustment(where, one, false, common));
        Taxes();

        InvoiceTotals? totals = null;
        if (_countable && Nets() is { } nets)
        {
            totals = Sums.Of(invoice, nets, common);
            if (totals.ToPay > 0 && invoice.Due is null && Words.Clean(invoice.Terms) is null && invoice.EarlyPayments.Count == 0)
                Wrong(nameof(Invoice.Due), $"There is something to pay, so say by when, or how in {nameof(Invoice.Terms)}.", "BR-CO-25");
        }
        return _problems.Count > 0 || totals is null ? new InvoiceResult.Rejected(_problems) : new InvoiceResult.Done(invoice, profile, totals, new InvoiceXml(invoice, profile, totals, common).Write());
    }

    private void Wrong(string where, string message, string? rule = null)
    {
        if (_problems.Count < MostProblems) _problems.Add(new(where, message, rule));
    }

    /// <summary>Goes through a list and stops when there are more problems than anybody reads.</summary>
    private void Each<T>(string where, IReadOnlyList<T> items, int most, Action<string, T> look)
    {
        if (items.Count > most)
        {
            Wrong(where, $"There are {items.Count} of them, and an invoice may have {most}.");
            _countable = false;
            return;
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (_problems.Count >= MostProblems) { _countable = false; return; }
            if (items[i] is { } item) look($"{where}[{i}]", item);
            else
            {
                Wrong($"{where}[{i}]", "It is null.");
                _countable = false;
            }
        }
    }

    /// <summary>Text that may have to be there, without characters that XML cannot hold.</summary>
    private bool Text(string where, string? text, string? missing = null, string? rule = null)
    {
        if (Words.Clean(text) is null)
        {
            if (missing is null) return false;
            Wrong(where, missing, rule);
            return false;
        }
        if (Words.Forbidden(text!) is >= 0 and var at)
        {
            Wrong(where, $"The character U+{(int)text![at]:X4} at place {at + 1} cannot stand in XML. Take it out.");
            return false;
        }
        return true;
    }

    /// <summary>What Basic has no place for is refused, because leaving it out would make the data say less than the page.</summary>
    private void NotInBasic(string where, bool given)
    {
        if (IsBasic && given) Wrong(where, $"The profile {nameof(FacturXProfile.Basic)} has no place for this. Leave it out or write {nameof(FacturXProfile.EN16931)}.");
    }

    private void Period(string where, InvoicePeriod period, string rule)
    {
        if (period.To < period.From) Wrong(where, "It ends before it starts.", rule);
    }

    private void Party(string where, InvoiceParty? party, bool sells)
    {
        if (party is null)
        {
            Wrong(where, sells ? "An invoice needs a seller." : "An invoice needs a buyer.", sells ? "BR-06" : "BR-07");
            return;
        }
        Text($"{where}.{nameof(party.Name)}", party.Name, sells ? "The seller needs a name." : "The buyer needs a name.", sells ? "BR-06" : "BR-07");
        Address($"{where}.{nameof(party.Address)}", party.Address, sells ? "BR-09" : "BR-11", sells ? "BR-DE-3" : "BR-DE-8", sells ? "BR-DE-4" : "BR-DE-9");
        if (Text($"{where}.{nameof(party.VatNumber)}", party.VatNumber) && !InvoiceCodes.IsVatNumber(InvoiceCodes.Tight(party.VatNumber!)))
            Wrong($"{where}.{nameof(party.VatNumber)}", $"'{party.VatNumber}' is not a number for VAT. It starts with the two letters of the country, such as DE123456789.", "BR-CO-09");
        if (Text($"{where}.{nameof(party.TaxNumber)}", party.TaxNumber) && !sells) Wrong($"{where}.{nameof(party.TaxNumber)}", $"An invoice has no place for the tax number of a buyer. A number for VAT goes into {nameof(party.VatNumber)}.");
        Text($"{where}.{nameof(party.RegistrationNumber)}", party.RegistrationNumber);
        Text($"{where}.{nameof(party.Number)}", party.Number);
        if (Text($"{where}.{nameof(party.LegalNotice)}", party.LegalNotice))
            if (sells) NotInBasic($"{where}.{nameof(party.LegalNotice)}", true);
            else Wrong($"{where}.{nameof(party.LegalNotice)}", "An invoice has no place for this about a buyer.");
        if (sells && Words.Clean(party.VatNumber) is null && Words.Clean(party.RegistrationNumber) is null && Words.Clean(party.Number) is null)
            Wrong(where, $"The seller needs a number to be known by: {nameof(party.VatNumber)}, {nameof(party.RegistrationNumber)} or {nameof(party.Number)}.", "BR-CO-26");

        var contact = $"{where}.{nameof(party.Contact)}";
        NotInBasic(contact, party.Contact is not null);
        var german = IsGerman && sells;
        if (party.Contact is { } person)
        {
            Text($"{contact}.{nameof(person.Name)}", person.Name, german ? "XRechnung needs a person or a department to ask." : null, "BR-DE-5");
            if (Text($"{contact}.{nameof(person.Phone)}", person.Phone, german ? "XRechnung needs a telephone number of the seller." : null, "BR-DE-6") && german && person.Phone!.Count(char.IsAsciiDigit) < 3)
                Wrong($"{contact}.{nameof(person.Phone)}", $"'{person.Phone}' is not a telephone number.", "BR-DE-27");
            if (Text($"{contact}.{nameof(person.Email)}", person.Email, german ? "XRechnung needs an e-mail address of the seller." : null, "BR-DE-7") && german && !InvoiceCodes.IsEmail(person.Email!.Trim()))
                Wrong($"{contact}.{nameof(person.Email)}", $"'{person.Email}' is not an e-mail address.", "BR-DE-28");
        }
        else if (german) Wrong(contact, "XRechnung needs somebody to ask about the invoice, with a telephone number and an e-mail address.", "BR-DE-2");

        var address = $"{where}.{nameof(party.ElectronicAddress)}";
        if (party.ElectronicAddress is { } electronic)
        {
            if (electronic.Scheme is null || !InvoiceCodes.Addresses.Contains(electronic.Scheme)) Wrong($"{address}.{nameof(electronic.Scheme)}", $"'{electronic.Scheme}' is not a kind of electronic address. Write EM for e-mail, or another code of the list EAS.", sells ? "BR-62" : "BR-63");
            else if (Text($"{address}.{nameof(electronic.Value)}", electronic.Value, "An electronic address is empty.") && electronic.Scheme == "EM" && !InvoiceCodes.IsEmail(electronic.Value.Trim()))
                Wrong($"{address}.{nameof(electronic.Value)}", $"'{electronic.Value}' is not an e-mail address.");
        }
        else if (IsGerman) Wrong(address, sells ? "XRechnung needs the electronic address of the seller, such as an e-mail address." : "XRechnung needs the electronic address of the buyer, such as an e-mail address or the Leitweg-ID.", sells ? "PEPPOL-EN16931-R020" : "PEPPOL-EN16931-R010");
    }

    private void Address(string where, InvoiceAddress? address, string rule, string city, string postCode)
    {
        if (address is null)
        {
            Wrong(where, "An address is needed, at least the country.", rule);
            return;
        }
        Text($"{where}.{nameof(address.Street)}", address.Street);
        Text($"{where}.{nameof(address.SecondLine)}", address.SecondLine);
        Text($"{where}.{nameof(address.Region)}", address.Region);
        Text($"{where}.{nameof(address.City)}", address.City, IsGerman ? "XRechnung needs the city." : null, city);
        Text($"{where}.{nameof(address.PostCode)}", address.PostCode, IsGerman ? "XRechnung needs the post code." : null, postCode);
        if (address.Country is null || !InvoiceCodes.Countries.Contains(address.Country))
            Wrong($"{where}.{nameof(address.Country)}", $"'{address.Country}' is not a country. Write the two letters of ISO 3166, such as DE; Great Britain is GB and Greece GR.", rule);
    }

    private void Payment()
    {
        if (Text(nameof(Invoice.Terms), invoice.Terms) && IsGerman && Words.Clean(invoice.Terms)!.Split('\n').Any(line => line.TrimStart().StartsWith('#')))
            Wrong(nameof(Invoice.Terms), $"In XRechnung a line that starts with # is for programs. Use {nameof(Invoice.EarlyPayments)}.", "BR-DE-18");
        Each(nameof(Invoice.EarlyPayments), invoice.EarlyPayments, 10, (where, one) =>
        {
            if (one.Days is < 0 or > 999) Wrong($"{where}.{nameof(one.Days)}", $"{one.Days} is not a number of days from 0 to 999.", "BR-DE-18");
            else if (one.Days > DateOnly.MaxValue.DayNumber - invoice.Issued.DayNumber) Wrong($"{where}.{nameof(one.Days)}", "There is no such day any more in the calendar of computers, which ends with the year 9999.");
            if (!Sums.IsPercent(one.Percent) || one.Percent is 0 or > 100) Wrong($"{where}.{nameof(one.Percent)}", $"{Say(one.Percent)} is not a percentage above 0 and up to 100 with at most two decimal places.", "BR-DE-18");
        });

        const string where = nameof(Invoice.Payment);
        switch (invoice.Payment)
        {
            case null:
                if (IsGerman) Wrong(where, "XRechnung needs to know how the invoice is paid.", "BR-DE-1");
                break;
            case InvoicePayment.Transfer transfer:
                Iban($"{where}.{nameof(transfer.Iban)}", transfer.Iban, "BR-50");
                if (Text($"{where}.{nameof(transfer.Bic)}", transfer.Bic) && !InvoiceCodes.IsBic(InvoiceCodes.Tight(transfer.Bic!))) Wrong($"{where}.{nameof(transfer.Bic)}", $"'{transfer.Bic}' is not the code of a bank, which has 8 or 11 capital letters and digits.");
                Text($"{where}.{nameof(transfer.Holder)}", transfer.Holder);
                if (Text($"{where}.{nameof(transfer.Reference)}", transfer.Reference) && Words.Clean(transfer.Reference)!.Length > 140) Wrong($"{where}.{nameof(transfer.Reference)}", "A transfer has room for 140 characters.");
                NotInBasic($"{where}.{nameof(transfer.Bic)}", Words.Clean(transfer.Bic) is not null);
                NotInBasic($"{where}.{nameof(transfer.Holder)}", Words.Clean(transfer.Holder) is not null);
                break;
            case InvoicePayment.DirectDebit debit:
                Text($"{where}.{nameof(debit.Mandate)}", debit.Mandate, "A direct debit needs the number of its mandate.", "BR-DE-29");
                Text($"{where}.{nameof(debit.CreditorId)}", debit.CreditorId, "A direct debit needs the number that the bank gave to the seller.", "BR-DE-30");
                Iban($"{where}.{nameof(debit.Iban)}", debit.Iban, "BR-DE-31");
                break;
            case InvoicePayment.Card card:
                if (card.LastDigits is null || card.LastDigits.Length is < 4 or > 6 || !card.LastDigits.All(char.IsAsciiDigit)) Wrong($"{where}.{nameof(card.LastDigits)}", "Give the last four to six digits of the card, and never the whole number.", "BR-51");
                NotInBasic(where, true);
                break;
        }
    }

    private void Iban(string where, string? iban, string rule)
    {
        if (Text(where, iban, "An account is needed.", rule) && !InvoiceCodes.IsIban(InvoiceCodes.Tight(iban!))) Wrong(where, $"'{iban}' is not an IBAN: it is too short or its check digits are wrong.", "BR-DE-19");
    }

    /// <summary>Looks at the lines, and gives the VAT they have in common, if they do.</summary>
    private Vat? Lines()
    {
        if (invoice.Lines is null || invoice.Lines.Count == 0)
        {
            Wrong(nameof(Invoice.Lines), "An invoice needs at least one line.", "BR-16");
            _countable = false;
            return null;
        }
        Each(nameof(Invoice.Lines), invoice.Lines, MostLines, (where, line) =>
        {
            Text($"{where}.{nameof(line.Name)}", line.Name, "A line has to say what is sold.", "BR-25");
            Number($"{where}.{nameof(line.Quantity)}", line.Quantity);
            if (Number($"{where}.{nameof(line.Price)}", line.Price) && line.Price < 0) Wrong($"{where}.{nameof(line.Price)}", "A price is never negative. For what is taken back, make the quantity negative.", "BR-27");
            if (Number($"{where}.{nameof(line.PriceFor)}", line.PriceFor) && line.PriceFor <= 0)
            {
                Wrong($"{where}.{nameof(line.PriceFor)}", "A price is for a quantity above zero.", "PEPPOL-EN16931-R121");
                _countable = false;
            }
            if (line.Unit is null || !LongCodes.Units.Contains(line.Unit))
                Wrong($"{where}.{nameof(line.Unit)}", $"'{line.Unit}' is not a code of a unit. Take one from {nameof(InvoiceUnit)}, such as {nameof(InvoiceUnit)}.{nameof(InvoiceUnit.Hour)}, or from UN/ECE Recommendation 20.", line.Unit is null ? "BR-23" : "BR-CL-23");
            Text($"{where}.{nameof(line.Description)}", line.Description);
            Text($"{where}.{nameof(line.ItemNumber)}", line.ItemNumber);
            Text($"{where}.{nameof(line.BuyerItemNumber)}", line.BuyerItemNumber);
            Text($"{where}.{nameof(line.Note)}", line.Note);
            if (Text($"{where}.{nameof(line.Gtin)}", line.Gtin) && !InvoiceCodes.IsGtin(InvoiceCodes.Tight(line.Gtin!))) Wrong($"{where}.{nameof(line.Gtin)}", $"'{line.Gtin}' is not a GTIN: it has 8, 12, 13 or 14 digits, and the last one is a check digit.", "BR-64");
            NotInBasic($"{where}.{nameof(line.Description)}", Words.Clean(line.Description) is not null);
            NotInBasic($"{where}.{nameof(line.ItemNumber)}", Words.Clean(line.ItemNumber) is not null);
            NotInBasic($"{where}.{nameof(line.BuyerItemNumber)}", Words.Clean(line.BuyerItemNumber) is not null);
            if (line.Period is { } period)
            {
                Period($"{where}.{nameof(line.Period)}", period, "BR-30");
                if (IsGerman && invoice.Period is { } whole && (period.From < whole.From || period.To > whole.To)) Wrong($"{where}.{nameof(line.Period)}", $"In XRechnung the time of a line lies within {nameof(Invoice.Period)}.", "PEPPOL-EN16931-R110");
            }
            Tax($"{where}.{nameof(line.Vat)}", line.Vat);
            Each($"{where}.{nameof(line.Discounts)}", line.Discounts, MostAdjustments, (at, one) => Adjustment(at, one, true, null));
            Each($"{where}.{nameof(line.Surcharges)}", line.Surcharges, MostAdjustments, (at, one) => Adjustment(at, one, true, null));
        });
        var first = invoice.Lines[0]?.Vat;
        return first is not null && invoice.Lines.All(line => line?.Vat is { } vat && vat.Category == first.Category && vat.Rate == first.Rate) ? first : null;
    }

    private void Adjustment(string where, InvoiceAdjustment one, bool ofLine, Vat? common)
    {
        Text($"{where}.{nameof(one.Reason)}", one.Reason, "A discount or a surcharge needs a reason.", "BR-33");
        if (one.Percent is { } percent && !Sums.IsPercent(percent))
        {
            Wrong($"{where}.{nameof(one.Percent)}", $"{Say(percent)} is not a percentage from 0 to 1000 with at most two decimal places.");
            _countable = false;
        }
        if (one.Base is { } from) Amount($"{where}.{nameof(one.Base)}", from);
        if (one.Percent is null || one.Base is not < 0) Amount($"{where}.{nameof(one.Amount)}", one.Amount);
        if (ofLine)
        {
            NotInBasic($"{where}.{nameof(one.Percent)}", one.Percent is not null);
            if (one.Vat is not null) Wrong($"{where}.{nameof(one.Vat)}", "What belongs to a line has the VAT of the line. Leave this out.");
        }
        else if (one.Vat is not null) Tax($"{where}.{nameof(one.Vat)}", one.Vat);
        else if (common is null)
        {
            if (invoice.Lines is { Count: > 0 }) Wrong($"{where}.{nameof(one.Vat)}", "The lines have different VAT, so say which this falls under, and divide it when it is for more than one.", "BR-32");
            _countable = false;
        }
    }

    private void Tax(string where, Vat? vat)
    {
        switch (vat)
        {
            case null:
                Wrong(where, "Say what the VAT is, such as new Vat.Standard(19).", "BR-CO-04");
                _countable = false;
                break;
            case Vat.Standard standard when !(standard.Percent is > 0 and <= 100 && Math.Round(standard.Percent, 2) == standard.Percent):
                Wrong(where, $"{Say(standard.Percent)} is not a rate above 0 and up to 100 with at most two decimal places. For no VAT take another case, such as new Vat.Zero().", "BR-S-05");
                _countable = false;
                break;
            case Vat.Exempt exempt:
                Text($"{where}.{nameof(exempt.Reason)}", exempt.Reason, "An exemption needs its reason, usually the article of the law.", "BR-E-10");
                if (Text($"{where}.{nameof(exempt.Code)}", exempt.Code) && !ExemptionCodes.All.Contains(Words.Clean(exempt.Code)!)) Wrong($"{where}.{nameof(exempt.Code)}", $"'{exempt.Code}' is not a code of the list VATEX, such as VATEX-EU-132-1I.", "BR-CL-22");
                break;
            case Vat.OutOfScope outside:
                Text($"{where}.{nameof(outside.Reason)}", outside.Reason);
                break;
        }
    }

    /// <summary>What each kind of VAT asks of the rest of the invoice.</summary>
    private void Taxes()
    {
        var all = (invoice.Lines ?? []).Select((line, i) => (Where: $"{nameof(Invoice.Lines)}[{i}]", line?.Vat))
            .Concat(invoice.Discounts.Select((one, i) => (Where: $"{nameof(Invoice.Discounts)}[{i}]", one?.Vat))).Concat(invoice.Surcharges.Select((one, i) => (Where: $"{nameof(Invoice.Surcharges)}[{i}]", one?.Vat)));
        var first = new Dictionary<string, (string Where, Vat Vat)>();
        foreach (var (where, vat) in all)
        {
            if (vat is null) continue;
            if (first.TryAdd(vat.Category, (where, vat))) continue;
            var before = first[vat.Category];
            if (Reason(vat) != Reason(before.Vat))
            {
                Wrong($"{where}.Vat", $"{before.Where} gives another reason for the same kind of VAT, and an invoice has room for one. Write one that is right for both.", $"BR-{vat.Category}-01");
                break;
            }
        }
        if (invoice.Seller is not { } seller || invoice.Buyer is not { } buyer) return;
        bool sellerVat = Words.Clean(seller.VatNumber) is not null, sellerTax = Words.Clean(seller.TaxNumber) is not null, buyerVat = Words.Clean(buyer.VatNumber) is not null;
        string sellerWhere = $"{nameof(Invoice.Seller)}.{nameof(seller.VatNumber)}", buyerWhere = $"{nameof(Invoice.Buyer)}.{nameof(buyer.VatNumber)}";

        foreach (var kind in (string[])["S", "Z", "E"])
            if (first.ContainsKey(kind) && !sellerVat && !sellerTax)
            {
                Wrong(sellerWhere, $"The seller needs a number for VAT, or a {nameof(seller.TaxNumber)}.", $"BR-{kind}-02");
                break;
            }
        if (first.ContainsKey("AE"))
        {
            if (!sellerVat && !sellerTax) Wrong(sellerWhere, "Where the buyer pays the VAT, the seller needs a number for VAT.", "BR-AE-02");
            if (!buyerVat && Words.Clean(buyer.RegistrationNumber) is null) Wrong(buyerWhere, "A buyer who pays the VAT needs a number for VAT.", "BR-AE-02");
        }
        if (first.ContainsKey("G") && !sellerVat) Wrong(sellerWhere, "For an export the seller needs a number for VAT.", "BR-G-02");
        if (first.ContainsKey("K"))
        {
            if (!sellerVat) Wrong(sellerWhere, "For a sale within the EU the seller needs a number for VAT.", "BR-IC-02");
            if (!buyerVat) Wrong(buyerWhere, "For a sale within the EU the buyer needs a number for VAT.", "BR-IC-02");
            if (invoice.Delivered is null && invoice.Period is null) Wrong(nameof(Invoice.Delivered), $"For a sale within the EU say when it was delivered, here or in {nameof(Invoice.Period)}.", "BR-IC-11");
            if (invoice.DeliveredTo is null) Wrong(nameof(Invoice.DeliveredTo), "For a sale within the EU say where it was delivered to, also when it is the address of the buyer.", "BR-IC-12");
        }
        if (!first.TryGetValue("O", out var outside)) return;
        if (first.Count > 1) Wrong($"{outside.Where}.Vat", "When something on an invoice is out of the scope of VAT, all of it has to be. Make two invoices.", "BR-O-11");
        if (sellerVat) Wrong(sellerWhere, $"An invoice out of the scope of VAT must not have a number for VAT. Give the seller a {nameof(seller.RegistrationNumber)} or a {nameof(seller.Number)}.", "BR-O-02");
        if (buyerVat) Wrong(buyerWhere, "An invoice out of the scope of VAT must not have a number for VAT.", "BR-O-02");
    }

    private static (string?, string?) Reason(Vat vat) => vat switch { Vat.Exempt exempt => (Words.Clean(exempt.Reason), Words.Clean(exempt.Code)), Vat.OutOfScope outside => (Words.Clean(outside.Reason), null), _ => default };

    private decimal[]? Nets()
    {
        var nets = new decimal[invoice.Lines.Count];
        var fine = true;
        for (var i = 0; i < nets.Length; i++)
            if (Sums.Net(invoice.Lines[i]) is { } net) nets[i] = net;
            else
            {
                Wrong($"{nameof(Invoice.Lines)}[{i}]", "The line is worth more than a million millions, which cannot be right.");
                fine = false;
            }
        return fine ? nets : null;
    }

    /// <summary>A quantity or a price.</summary>
    private bool Number(string where, decimal value)
    {
        if (Sums.IsNumber(value)) return true;
        Wrong(where, $"{Say(value)} is larger than a million millions or has more than six decimal places.");
        return _countable = false;
    }

    /// <summary>An amount of money, never negative.</summary>
    private void Amount(string where, decimal value)
    {
        if (!Sums.IsAmount(value))
        {
            Wrong(where, $"{Say(value)} is larger than a million millions or has more than two decimal places.");
            _countable = false;
        }
        else if (value < 0) Wrong(where, $"{Say(value)} is negative. What is taken off is a discount and what is added is a surcharge, both written without a minus.");
    }

    private static string Say(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);
}
