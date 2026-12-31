using System.Collections.Frozen;
using System.Globalization;

namespace Druk;

/// <summary>How the pages of an <see cref="Invoice"/> look.</summary>
public sealed record InvoiceLook
{
    /// <summary>The language, with the way numbers and days are written. English unless set.</summary>
    public InvoiceLabels Labels { get; init => field = value ?? InvoiceLabels.English; } = InvoiceLabels.English;

    /// <summary>The colour of the title, the lines and the amount to pay.</summary>
    public Colour Accent { get; init; } = Colour.Hex("#1f5fa8");

    /// <summary>What stands at the top right, such as an <see cref="Image"/> with the logo.</summary>
    public Block? Logo { get; init; }

    /// <summary>How wide the logo is, in points.</summary>
    public double LogoWidth { get; init; } = 140;

    /// <summary>Prints <see cref="InvoiceResult.Done.PaymentCode"/> as a QR code, for the banks' apps on telephones. An invoice that has none is printed without it.</summary>
    public bool ShowPaymentCode { get; init; }
}

/// <summary>
/// The words on the pages of an <see cref="Invoice"/>, and how numbers and days are written. Take one of the four that are ready and change what you like:
/// <c>InvoiceLabels.German with { Invoice = "Honorarnote" }</c>.
/// </summary>
public sealed record InvoiceLabels
{
    private const string Space = "\u00A0"; // between groups of digits and before a unit, so that no line ends there

    /// <summary>The language as a tag, such as <c>de</c>, for people who have the file read to them.</summary>
    public string Language { get; init; } = "en";

    /// <summary>The mark before decimal places.</summary>
    public char DecimalMark { get; init; } = '.';

    /// <summary>What stands between groups of three digits.</summary>
    public string GroupMark { get; init; } = ",";

    /// <summary>What stands after the number of a percentage.</summary>
    public string PercentSign { get; init; } = "%";

    /// <summary>Whether the currency stands before the amount.</summary>
    public bool CurrencyFirst { get; init; } = true;

    /// <summary>Writes a day. An exception thrown here comes out of <see cref="InvoiceResult.Done.ToDocument"/>.</summary>
    public Func<DateOnly, string> Date { get; init; } = day => day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>Names of units by their codes. A unit without a name is printed as its code.</summary>
    public IReadOnlyDictionary<string, string> Units { get; init; } = Named("pcs", "lump sum", "set", "min", "h", "days", "weeks", "months", "years");

    /// <summary>The title of an invoice.</summary>
    public string Invoice { get; init; } = "Invoice";

    /// <summary>The title of a corrected invoice.</summary>
    public string Correction { get; init; } = "Corrected invoice";

    /// <summary>The title of a credit note.</summary>
    public string CreditNote { get; init; } = "Credit note";

    /// <summary>Above the seller.</summary>
    public string Seller { get; init; } = "Seller";

    /// <summary>Above the buyer.</summary>
    public string Buyer { get; init; } = "Buyer";

    /// <summary>Above the place that goods went to.</summary>
    public string DeliveredTo { get; init; } = "Delivered to";

    /// <summary>Before a number for VAT.</summary>
    public string VatNumber { get; init; } = "VAT no.";

    /// <summary>Before the number of the tax office.</summary>
    public string TaxNumber { get; init; } = "Tax no.";

    /// <summary>Before the number in a register of companies.</summary>
    public string RegistrationNumber { get; init; } = "Company no.";

    /// <summary>Before the number that the buyer gave to the seller.</summary>
    public string SupplierNumber { get; init; } = "Supplier no.";

    /// <summary>Before the number that the seller gave to the buyer.</summary>
    public string CustomerNumber { get; init; } = "Customer no.";

    /// <summary>Before the day of issue.</summary>
    public string Issued { get; init; } = "Issued";

    /// <summary>Before the day of delivery.</summary>
    public string Delivered { get; init; } = "Delivered";

    /// <summary>Before the time the invoice is for.</summary>
    public string Period { get; init; } = "Period";

    /// <summary>Before the day by which to pay.</summary>
    public string Due { get; init; } = "Due";

    /// <summary>Before what the buyer wants the invoice to be found by.</summary>
    public string BuyerReference { get; init; } = "Your reference";

    /// <summary>Before the number of the order.</summary>
    public string Order { get; init; } = "Order";

    /// <summary>Before the number of the contract.</summary>
    public string Contract { get; init; } = "Contract";

    /// <summary>Before the number of the invoice that this one speaks of.</summary>
    public string Earlier { get; init; } = "For invoice";

    /// <summary>Above the names of what is sold.</summary>
    public string Item { get; init; } = "Item";

    /// <summary>Above quantities.</summary>
    public string Quantity { get; init; } = "Quantity";

    /// <summary>Above prices.</summary>
    public string Price { get; init; } = "Price";

    /// <summary>Above rates of VAT, and before the VAT.</summary>
    public string Vat { get; init; } = "VAT";

    /// <summary>Above the rates of VAT beside the sums.</summary>
    public string Rate { get; init; } = "VAT rate";

    /// <summary>Above amounts without VAT, and before their sum.</summary>
    public string Net { get; init; } = "Net";

    /// <summary>Before the number of an item.</summary>
    public string ItemNumber { get; init; } = "Item no.";

    /// <summary>Before the number that the buyer has for an item.</summary>
    public string BuyerItemNumber { get; init; } = "Your item no.";

    /// <summary>At the bottom of a page, before the sum of the lines down to there.</summary>
    public string CarriedForward { get; init; } = "Carried forward";

    /// <summary>Before the sum of the lines.</summary>
    public string Sum { get; init; } = "Sum of the lines";

    /// <summary>Before the sum with VAT.</summary>
    public string Gross { get; init; } = "Total with VAT";

    /// <summary>Before what was already paid.</summary>
    public string Paid { get; init; } = "Already paid";

    /// <summary>Before the amount to pay.</summary>
    public string ToPay { get; init; } = "To pay";

    /// <summary>Before the amount of a credit note, or one below zero.</summary>
    public string ToRefund { get; init; } = "In your favour";

    /// <summary>For a rate where something is exempt.</summary>
    public string Exempt { get; init; } = "exempt";

    /// <summary>For a rate where the buyer pays the VAT.</summary>
    public string ReverseCharge { get; init; } = "reverse charge";

    /// <summary>The sentence that the law wants when the buyer pays the VAT.</summary>
    public string ReverseChargeNote { get; init; } = "Reverse charge: the buyer has to account for the VAT.";

    /// <summary>The sentence for a sale within the EU.</summary>
    public string WithinEUNote { get; init; } = "Intra-Community supply, exempt from VAT.";

    /// <summary>The sentence for an export.</summary>
    public string ExportNote { get; init; } = "Export outside the EU, exempt from VAT.";

    /// <summary>The sentence for what is not subject to VAT, when the invoice gives no reason.</summary>
    public string OutOfScopeNote { get; init; } = "Not subject to VAT.";

    /// <summary>Above what is said about paying.</summary>
    public string Payment { get; init; } = "Payment";

    /// <summary>Before the holder of the account.</summary>
    public string Holder { get; init; } = "Account holder";

    /// <summary>Before what to write into the transfer.</summary>
    public string Reference { get; init; } = "Reference";

    /// <summary>What is said about a direct debit. <c>{iban}</c>, <c>{mandate}</c> and <c>{creditor}</c> are filled in.</summary>
    public string DirectDebit { get; init; } = "The amount will be taken from the account {iban} by SEPA direct debit, mandate {mandate}, creditor {creditor}.";

    /// <summary>What is said about a card. <c>{digits}</c> are filled in.</summary>
    public string Card { get; init; } = "By card ending in {digits}";

    /// <summary>What is said about cash.</summary>
    public string Cash { get; init; } = "In cash";

    /// <summary>What is said about paying early. <c>{percent}</c> and <c>{date}</c> are filled in.</summary>
    public string EarlyPayment { get; init; } = "{percent} off when paid by {date}";

    /// <summary>What the QR code is, for people who cannot see it.</summary>
    public string PaymentCode { get; init; } = "QR code for the transfer";

    /// <summary>What the attached XML is.</summary>
    public string Data { get; init; } = "The data of this invoice";

    /// <summary>At the bottom of a page, before its number.</summary>
    public string Page { get; init; } = "Page";

    /// <summary>English: 1,234.50 and 2 January 2026.</summary>
    public static InvoiceLabels English { get; } = new();

    /// <summary>German: 1.234,50 and 02.01.2026.</summary>
    public static InvoiceLabels German { get; } = new()
    {
        Language = "de", DecimalMark = ',', GroupMark = ".", PercentSign = Space + "%", CurrencyFirst = false, Date = Dotted,
        Units = Named("Stk.", "pauschal", "Satz", "Min.", "Std.", "Tage", "Wochen", "Monate", "Jahre"),
        Invoice = "Rechnung", Correction = "Rechnungskorrektur", CreditNote = "Gutschrift", Seller = "Verkäufer", Buyer = "Käufer", DeliveredTo = "Lieferadresse",
        VatNumber = "USt-IdNr.", TaxNumber = "Steuernummer", RegistrationNumber = "Registernr.", SupplierNumber = "Lieferantennr.", CustomerNumber = "Kundennr.",
        Issued = "Datum", Delivered = "Lieferdatum", Period = "Zeitraum", Due = "Fällig am", BuyerReference = "Ihre Referenz", Order = "Bestellung", Contract = "Vertrag", Earlier = "Zur Rechnung",
        Item = "Bezeichnung", Quantity = "Menge", Price = "Einzelpreis", Vat = "USt.", Rate = "Steuersatz", Net = "Netto", ItemNumber = "Art.-Nr.", BuyerItemNumber = "Ihre Art.-Nr.",
        CarriedForward = "Übertrag", Sum = "Summe der Positionen", Gross = "Gesamt mit USt.", Paid = "Bereits gezahlt", ToPay = "Zu zahlen", ToRefund = "Zu Ihren Gunsten",
        Exempt = "steuerfrei", ReverseCharge = "§" + Space + "13b" + Space + "UStG", ReverseChargeNote = "Steuerschuldnerschaft des Leistungsempfängers.", WithinEUNote = "Steuerfreie innergemeinschaftliche Lieferung.",
        ExportNote = "Steuerfreie Ausfuhrlieferung.", OutOfScopeNote = "Nicht steuerbar.",
        Payment = "Zahlung", Holder = "Kontoinhaber", Reference = "Verwendungszweck", Card = "Mit Karte, Endziffern {digits}", Cash = "In bar", EarlyPayment = "{percent} Skonto bei Zahlung bis {date}",
        DirectDebit = "Der Betrag wird per SEPA-Lastschrift vom Konto {iban} eingezogen. Mandat {mandate}, Gläubiger-ID {creditor}.",
        PaymentCode = "QR-Code für die Überweisung", Data = "Die Daten dieser Rechnung", Page = "Seite",
    };

    /// <summary>Polish: 1 234,50 and 02.01.2026.</summary>
    public static InvoiceLabels Polish { get; } = new()
    {
        Language = "pl", DecimalMark = ',', GroupMark = Space, CurrencyFirst = false, Date = Dotted,
        Units = Named("szt.", "ryczałt", "kpl.", "min", "godz.", "dni", "tyg.", "mies.", "lat"),
        Invoice = "Faktura", Correction = "Faktura korygująca", CreditNote = "Nota kredytowa", Seller = "Sprzedawca", Buyer = "Nabywca", DeliveredTo = "Miejsce dostawy",
        VatNumber = "NIP", TaxNumber = "Numer podatkowy", RegistrationNumber = "Nr rejestrowy", SupplierNumber = "Nr dostawcy", CustomerNumber = "Nr klienta",
        Issued = "Data wystawienia", Delivered = "Data dostawy", Period = "Okres", Due = "Termin płatności", BuyerReference = "Państwa numer", Order = "Zamówienie", Contract = "Umowa", Earlier = "Do faktury",
        Item = "Nazwa towaru lub usługi", Quantity = "Ilość", Price = "Cena netto", Vat = "VAT", Rate = "Stawka", Net = "Netto", ItemNumber = "Nr art.", BuyerItemNumber = "Państwa nr art.",
        CarriedForward = "Do przeniesienia", Sum = "Suma pozycji", Gross = "Razem z VAT", Paid = "Już zapłacono", ToPay = "Do zapłaty", ToRefund = "Na Państwa korzyść",
        Exempt = "zw.", ReverseCharge = "odwr. obc.", ReverseChargeNote = "Odwrotne obciążenie.", WithinEUNote = "Wewnątrzwspólnotowa dostawa towarów, stawka 0%.",
        ExportNote = "Eksport towarów, stawka 0%.", OutOfScopeNote = "Nie podlega opodatkowaniu VAT.",
        Payment = "Płatność", Holder = "Właściciel rachunku", Reference = "Tytuł przelewu", Card = "Kartą o końcówce {digits}", Cash = "Gotówką", EarlyPayment = "{percent} rabatu przy zapłacie do {date}",
        DirectDebit = "Kwota zostanie pobrana z rachunku {iban} poleceniem zapłaty SEPA, mandat {mandate}, wierzyciel {creditor}.",
        PaymentCode = "Kod QR do przelewu", Data = "Dane tej faktury", Page = "Strona",
    };

    /// <summary>French: 1 234,50 and 02/01/2026.</summary>
    public static InvoiceLabels French { get; } = new()
    {
        Language = "fr", DecimalMark = ',', GroupMark = Space, PercentSign = Space + "%", CurrencyFirst = false, Date = day => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        Units = Named("pce", "forfait", "jeu", "min", "h", "jours", "semaines", "mois", "ans"),
        Invoice = "Facture", Correction = "Facture rectificative", CreditNote = "Avoir", Seller = "Vendeur", Buyer = "Acheteur", DeliveredTo = "Lieu de livraison",
        VatNumber = "N° TVA", TaxNumber = "N° fiscal", RegistrationNumber = "SIREN", SupplierNumber = "N° fournisseur", CustomerNumber = "N° client",
        Issued = "Date d’émission", Delivered = "Date de livraison", Period = "Période", Due = "Échéance", BuyerReference = "Votre référence", Order = "Commande", Contract = "Contrat", Earlier = "Pour la facture",
        Item = "Désignation", Quantity = "Quantité", Price = "Prix unitaire", Vat = "TVA", Rate = "Taux", Net = "Montant HT", ItemNumber = "Réf.", BuyerItemNumber = "Votre réf.",
        CarriedForward = "À reporter", Sum = "Total des lignes", Gross = "Total TTC", Paid = "Déjà payé", ToPay = "Net à payer", ToRefund = "En votre faveur",
        Exempt = "exonéré", ReverseCharge = "autoliquidation", ReverseChargeNote = "Autoliquidation.", WithinEUNote = "Livraison intracommunautaire exonérée de TVA.",
        ExportNote = "Exportation exonérée de TVA.", OutOfScopeNote = "Non soumis à la TVA.",
        Payment = "Paiement", Holder = "Titulaire du compte", Reference = "Référence", Card = "Par carte se terminant par {digits}", Cash = "En espèces", EarlyPayment = "{percent} d’escompte pour paiement avant le {date} inclus",
        DirectDebit = "Le montant sera prélevé sur le compte {iban} par prélèvement SEPA, mandat {mandate}, créancier {creditor}.",
        PaymentCode = "Code QR pour le virement", Data = "Les données de cette facture", Page = "Page",
    };

    private static string Dotted(DateOnly day) => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static FrozenDictionary<string, string> Named(string piece, string lumpSum, string set, string minute, string hour, string day, string week, string month, string year) => new Dictionary<string, string>
    {
        [InvoiceUnit.One] = "", [InvoiceUnit.Piece] = piece, [InvoiceUnit.LumpSum] = lumpSum, [InvoiceUnit.Set] = set, [InvoiceUnit.Minute] = minute, [InvoiceUnit.Hour] = hour, [InvoiceUnit.Day] = day,
        [InvoiceUnit.Week] = week, [InvoiceUnit.Month] = month, [InvoiceUnit.Year] = year, [InvoiceUnit.Gram] = "g", [InvoiceUnit.Kilogram] = "kg", [InvoiceUnit.Tonne] = "t", [InvoiceUnit.Metre] = "m",
        [InvoiceUnit.Kilometre] = "km", [InvoiceUnit.SquareMetre] = "m²", [InvoiceUnit.CubicMetre] = "m³", [InvoiceUnit.Litre] = "l", [InvoiceUnit.KilowattHour] = "kWh",
    }.ToFrozenDictionary();

    /// <summary>A number with at least so many decimal places and at most six.</summary>
    internal string Number(decimal value, int places)
    {
        var plain = Math.Abs(value).ToString(places == 0 ? "#,##0.######" : "#,##0.00####", CultureInfo.InvariantCulture);
        var text = string.Concat(plain.Select(ch => ch switch { ',' => GroupMark, '.' => DecimalMark.ToString(), _ => ch.ToString() }));
        return value < 0 ? "\u2212" + text : text;
    }

    internal string Money(decimal value, string currency)
    {
        var sign = currency switch { "EUR" => "€", "USD" => "$", "GBP" => "£", "PLN" => "zł", _ => currency };
        var number = Number(Math.Abs(value), 2);
        return (value < 0 ? "\u2212" : "") + (CurrencyFirst && sign != "zł" ? sign + (sign.Length == 1 ? "" : Space) + number : number + Space + sign);
    }

    internal string Percent(decimal value) => Number(value, 0) + PercentSign;

    internal string UnitName(string unit) => Units.TryGetValue(unit, out var name) ? name ?? "" : unit;
}
