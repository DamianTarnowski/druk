using System.Globalization;

namespace Druk;

/// <summary>
/// An invoice as plain data. <see cref="Check"/> adds it up, looks for mistakes and gives both the XML that programs read and the pages that people read, so the two
/// cannot differ. The words BT-1, BG-14 and so on in the descriptions are the names that the standard EN 16931 has for the same things.
/// <code>
/// var invoice = new Invoice
/// {
///     Number = "2026/147", Currency = "EUR", Issued = new(2026, 1, 2), Due = new(2026, 1, 16),
///     Seller = new("Signpost GmbH", new("Mühlenweg 12", "10115", "Berlin", "DE")) { VatNumber = "DE123456789" },
///     Buyer = new("Upper Springs Council", new("Kirchplatz 1", "20095", "Hamburg", "DE")),
///     Lines = [new("Road sign, 900 mm", 8, 187.34m, new Vat.Standard(19)) { Unit = InvoiceUnit.Piece }],
///     Payment = new InvoicePayment.Transfer("DE89 3704 0044 0532 0130 00"),
/// };
/// if (invoice.Check() is InvoiceResult.Done done) File.WriteAllBytes("factur-x.xml", done.Xml);
/// </code>
/// </summary>
public sealed record Invoice
{
    /// <summary>What it is: an invoice, a corrected invoice or a credit note (BT-3).</summary>
    public InvoiceKind Kind { get; init; }

    /// <summary>Its number (BT-1).</summary>
    public required string Number { get; init; }

    /// <summary>The day it was issued (BT-2).</summary>
    public required DateOnly Issued { get; init; }

    /// <summary>The day the goods or services were delivered (BT-72).</summary>
    public DateOnly? Delivered { get; init; }

    /// <summary>The time it is for, as with a rent or a subscription (BG-14).</summary>
    public InvoicePeriod? Period { get; init; }

    /// <summary>Its currency, as the three letters of ISO 4217 (BT-5).</summary>
    public required string Currency { get; init; }

    /// <summary>Who sells (BG-4).</summary>
    public required InvoiceParty Seller { get; init; }

    /// <summary>Who buys (BG-7).</summary>
    public required InvoiceParty Buyer { get; init; }

    /// <summary>Where the goods went, if not to the address of the buyer (BG-13). A sale within the EU without VAT always needs it.</summary>
    public InvoicePlace? DeliveredTo { get; init; }

    /// <summary>What is sold, at least one line (BG-25).</summary>
    public required IReadOnlyList<InvoiceLine> Lines { get; init => field = Fixed<InvoiceLine>.Of(value); }

    /// <summary>What is taken off the sum of the lines (BG-20).</summary>
    public IReadOnlyList<InvoiceAdjustment> Discounts { get; init => field = Fixed<InvoiceAdjustment>.Of(value); } = Fixed<InvoiceAdjustment>.Empty;

    /// <summary>What is added to the sum of the lines, such as freight (BG-21).</summary>
    public IReadOnlyList<InvoiceAdjustment> Surcharges { get; init => field = Fixed<InvoiceAdjustment>.Of(value); } = Fixed<InvoiceAdjustment>.Empty;

    /// <summary>What the buyer asked to have on the invoice, to find who it is for (BT-10). For a German administration it is the Leitweg-ID, and XRechnung demands it.</summary>
    public string? BuyerReference { get; init; }

    /// <summary>The number the buyer gave to the order (BT-13).</summary>
    public string? OrderNumber { get; init; }

    /// <summary>The number of the contract (BT-12).</summary>
    public string? ContractNumber { get; init; }

    /// <summary>The invoices this one corrects or belongs to (BG-3). A correction has to name one.</summary>
    public IReadOnlyList<EarlierInvoice> Earlier { get; init => field = Fixed<EarlierInvoice>.Of(value); } = Fixed<EarlierInvoice>.Empty;

    /// <summary>How it is to be paid (BG-16). XRechnung demands it.</summary>
    public InvoicePayment? Payment { get; init; }

    /// <summary>The day by which it is to be paid (BT-9). As long as something is to be paid, this or <see cref="Terms"/> is needed.</summary>
    public DateOnly? Due { get; init; }

    /// <summary>When and how to pay, in words (BT-20).</summary>
    public string? Terms { get; init; }

    /// <summary>
    /// What is taken off for paying early. In the XML they stand below <see cref="Terms"/> in BT-20, the way XRechnung writes them (<c>#SKONTO#TAGE=14#PROZENT=2.00#</c>),
    /// which programs for ZUGFeRD know as well.
    /// </summary>
    public IReadOnlyList<EarlyPayment> EarlyPayments { get; init => field = Fixed<EarlyPayment>.Of(value); } = Fixed<EarlyPayment>.Empty;

    /// <summary>What has already been paid (BT-113).</summary>
    public decimal Paid { get; init; }

    /// <summary>Anything else to say (BT-22).</summary>
    public IReadOnlyList<string> Notes { get; init => field = Fixed<string>.Of(value); } = Fixed<string>.Empty;

    /// <summary>
    /// Adds the invoice up and looks at everything the standard and the profile ask for. All mistakes come at once. What passes here has its XML ready, and
    /// <see cref="InvoiceResult.Done.ToDocument"/> makes the pages.
    /// </summary>
    /// <param name="profile">
    /// <see cref="FacturXProfile.EN16931"/> unless said otherwise, <see cref="FacturXProfile.XRechnung"/> for a German administration, or
    /// <see cref="FacturXProfile.Basic"/>, which has no place for some things and is refused when the invoice has them. The other profiles are always refused.
    /// </param>
    public InvoiceResult Check(FacturXProfile profile = FacturXProfile.EN16931) => new InvoiceCheck(this, profile).Look();

    /// <summary>What it is, its number and its day, without the names and the amounts.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Kind} {Number}, {Issued:yyyy-MM-dd}");
}

/// <summary>What an <see cref="Invoice"/> is.</summary>
public enum InvoiceKind
{
    /// <summary>An invoice (380).</summary>
    Invoice,

    /// <summary>A corrected invoice, which names the wrong one in <see cref="Invoice.Earlier"/> (384). What it takes back has a negative quantity.</summary>
    Correction,

    /// <summary>A credit note (381). Its amounts are positive and mean what the buyer gets back.</summary>
    CreditNote,
}

/// <summary>Who sells or buys.</summary>
/// <param name="Name">The full name (BT-27, BT-44).</param>
/// <param name="Address">Where it is (BG-5, BG-8).</param>
public sealed record InvoiceParty(string Name, InvoiceAddress Address)
{
    /// <summary>The number for VAT with the letters of the country first, such as <c>DE123456789</c> (BT-31, BT-48). Spaces in it do not matter.</summary>
    public string? VatNumber { get; init; }

    /// <summary>The number the tax office gave to the seller, where it is not the one for VAT, as the German <i>Steuernummer</i> (BT-32). A buyer has none.</summary>
    public string? TaxNumber { get; init; }

    /// <summary>The number in a register of companies (BT-30, BT-47).</summary>
    public string? RegistrationNumber { get; init; }

    /// <summary>The number that the other side knows it by: that of the supplier, or that of the customer (BT-29, BT-46).</summary>
    public string? Number { get; init; }

    /// <summary>What else the law asks a company to say about itself, such as its directors and the court of its register (BT-33). Of a buyer it cannot be said.</summary>
    public string? LegalNotice { get; init; }

    /// <summary>Whom to ask (BG-6, BG-9). XRechnung demands it of the seller.</summary>
    public InvoiceContact? Contact { get; init; }

    /// <summary>Where electronic invoices go to and come from (BT-34, BT-49). XRechnung demands it of both.</summary>
    public ElectronicAddress? ElectronicAddress { get; init; }
}

/// <summary>An address.</summary>
/// <param name="Street">The street with the number of the house, or a post box. May be empty.</param>
/// <param name="PostCode">The post code. May be empty where there is none.</param>
/// <param name="City">The city.</param>
/// <param name="Country">The two letters of ISO 3166, such as <c>DE</c>. Great Britain is <c>GB</c> and Greece <c>GR</c>.</param>
public sealed record InvoiceAddress(string Street, string PostCode, string City, string Country)
{
    /// <summary>A second line, such as the floor.</summary>
    public string? SecondLine { get; init; }

    /// <summary>The state or province, where addresses name it.</summary>
    public string? Region { get; init; }
}

/// <summary>Whom to ask.</summary>
/// <param name="Name">A person or a department.</param>
/// <param name="Phone">The telephone number.</param>
/// <param name="Email">The address for e-mail.</param>
public sealed record InvoiceContact(string? Name, string? Phone, string? Email);

/// <summary>Where a program sends electronic invoices.</summary>
/// <param name="Value">The address: an e-mail address, or a number in a network such as Peppol.</param>
/// <param name="Scheme">What kind it is, from the list EAS: <c>EM</c> for e-mail, <c>0204</c> for a Leitweg-ID, <c>9930</c> for a German VAT number.</param>
public sealed record ElectronicAddress(string Value, string Scheme = "EM");

/// <summary>Where goods went.</summary>
/// <param name="Address">The address (BG-15).</param>
/// <param name="Name">Who took them (BT-70).</param>
public sealed record InvoicePlace(InvoiceAddress Address, string? Name = null);

/// <summary>From one day to another, both counted in.</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
public readonly record struct InvoicePeriod(DateOnly From, DateOnly To);

/// <summary>An invoice that this one speaks of.</summary>
/// <param name="Number">Its number (BT-25).</param>
/// <param name="Issued">The day it was issued (BT-26).</param>
public sealed record EarlierInvoice(string Number, DateOnly? Issued = null);

/// <summary>What is taken off for paying early.</summary>
/// <param name="Days">Within how many days, counted from <see cref="Invoice.Issued"/>.</param>
/// <param name="Percent">How much is taken off, in percent of the whole invoice.</param>
public sealed record EarlyPayment(int Days, decimal Percent);

/// <summary>One line of an <see cref="Invoice"/>. Its net is quantity times price, less its discounts and with its surcharges, rounded to two places (BT-131).</summary>
/// <param name="Name">What is sold (BT-153).</param>
/// <param name="Quantity">How much of it (BT-129). Negative for what is taken back.</param>
/// <param name="Price">The price of one without VAT, never negative (BT-146).</param>
/// <param name="Vat">The VAT on it (BG-30).</param>
public sealed record InvoiceLine(string Name, decimal Quantity, decimal Price, Vat Vat)
{
    /// <summary>What it is counted in, as a code of UN/ECE Recommendation 20 (BT-130). <see cref="InvoiceUnit"/> has the common ones.</summary>
    public string Unit { get; init; } = InvoiceUnit.One;

    /// <summary>How many the price is for, as with a price for 100 screws (BT-149).</summary>
    public decimal PriceFor { get; init; } = 1;

    /// <summary>More about what is sold (BT-154).</summary>
    public string? Description { get; init; }

    /// <summary>The number the seller has for it (BT-155).</summary>
    public string? ItemNumber { get; init; }

    /// <summary>The number the buyer has for it (BT-156).</summary>
    public string? BuyerItemNumber { get; init; }

    /// <summary>The number under its barcode, a GTIN of 8, 12, 13 or 14 digits (BT-157).</summary>
    public string? Gtin { get; init; }

    /// <summary>A note about the line (BT-127).</summary>
    public string? Note { get; init; }

    /// <summary>The time the line is for (BG-26).</summary>
    public InvoicePeriod? Period { get; init; }

    /// <summary>What is taken off the line (BG-27).</summary>
    public IReadOnlyList<InvoiceAdjustment> Discounts { get; init => field = Fixed<InvoiceAdjustment>.Of(value); } = Fixed<InvoiceAdjustment>.Empty;

    /// <summary>What is added to the line (BG-28).</summary>
    public IReadOnlyList<InvoiceAdjustment> Surcharges { get; init => field = Fixed<InvoiceAdjustment>.Of(value); } = Fixed<InvoiceAdjustment>.Empty;
}

/// <summary>A discount or a surcharge. Which of the two it is, the list says in which it stands.</summary>
public sealed record InvoiceAdjustment
{
    /// <summary>A discount or a surcharge of a known amount.</summary>
    /// <param name="reason">What it is for, such as "Freight" (BT-97, BT-104, BT-139, BT-144).</param>
    /// <param name="amount">How much without VAT, never negative (BT-92, BT-99, BT-136, BT-141).</param>
    public InvoiceAdjustment(string reason, decimal amount)
    {
        (Reason, Amount) = (reason, amount);
    }

    /// <summary>A discount or a surcharge in percent of something. The amount is rounded to two places.</summary>
    /// <param name="reason">What it is for.</param>
    /// <param name="percent">How many percent (BT-94, BT-101).</param>
    /// <param name="of">Of what amount (BT-93, BT-100).</param>
    public static InvoiceAdjustment OfPercent(string reason, decimal percent, decimal of) =>
        // Numbers without any sense would not fit into the product. They are refused later, with their place in the invoice.
        new(reason, Sums.IsAmount(of) && Sums.IsPercent(percent) ? Sums.Round(of * percent / 100) : 0) { Percent = percent, Base = of };

    /// <summary>What it is for.</summary>
    public string Reason { get; }

    /// <summary>How much, without VAT.</summary>
    public decimal Amount { get; }

    /// <summary>How many percent, when it was made with <see cref="OfPercent"/>.</summary>
    public decimal? Percent { get; private init; }

    /// <summary>What the percent are of.</summary>
    public decimal? Base { get; private init; }

    /// <summary>
    /// The VAT it falls under (BT-95, BT-102). It may be left out when all lines have the same. One that is for lines with different VAT has to be divided between them.
    /// Discounts and surcharges of a line go with the VAT of the line and leave this out.
    /// </summary>
    public Vat? Vat { get; init; }
}

/// <summary>
/// What the VAT on something is: one of the seven cases nested here.
/// <code>
/// new Vat.Standard(19)
/// new Vat.Exempt("§ 4 Nr. 21 UStG")
/// new Vat.ReverseCharge()
/// </code>
/// </summary>
public abstract record Vat
{
    private Vat() { }

    /// <summary>A rate above zero, whether it is the normal one or a reduced one (category S).</summary>
    /// <param name="Percent">The rate, such as 19 or 5.5.</param>
    public sealed record Standard(decimal Percent) : Vat;

    /// <summary>Taxed with a rate of zero (category Z).</summary>
    public sealed record Zero : Vat;

    /// <summary>Exempt from VAT (category E).</summary>
    /// <param name="Reason">Why, usually the article of the law (BT-120). All exempt lines of an invoice need the same.</param>
    /// <param name="Code">The same as a code of the list VATEX, such as <c>VATEX-EU-132-1I</c> (BT-121).</param>
    public sealed record Exempt(string Reason, string? Code = null) : Vat;

    /// <summary>The buyer pays the VAT (category AE). Both sides need a number for VAT.</summary>
    public sealed record ReverseCharge : Vat;

    /// <summary>Goods sold to a company in another country of the EU (category K). It needs both numbers for VAT, <see cref="Invoice.DeliveredTo"/>, and the day of delivery or the period.</summary>
    public sealed record WithinEU : Vat;

    /// <summary>Goods sold to a country outside the EU (category G).</summary>
    public sealed record Export : Vat;

    /// <summary>Not subject to VAT at all (category O). Then nothing on the invoice is, and neither side may give its number for VAT.</summary>
    /// <param name="Reason">Why (BT-120). It may be left out.</param>
    public sealed record OutOfScope(string? Reason = null) : Vat;

    /// <summary>The rate in percent, zero for all but <see cref="Standard"/>.</summary>
    public decimal Rate => this is Standard standard ? standard.Percent : 0;

    /// <summary>The code of the case in the list UNTDID 5305 (BT-118, BT-151).</summary>
    internal string Category => this switch { Standard => "S", Zero => "Z", Exempt => "E", ReverseCharge => "AE", WithinEU => "K", Export => "G", _ => "O" };
}

/// <summary>How an <see cref="Invoice"/> is paid: one of the cases nested here.</summary>
public abstract record InvoicePayment
{
    private InvoicePayment() { }

    /// <summary>A transfer to an account of the seller (BG-17): 58, a SEPA transfer, in euros to a country that has it, and otherwise 30.</summary>
    /// <param name="Iban">The number of the account (BT-84). Spaces in it do not matter, and its check digits have to be right.</param>
    public sealed record Transfer(string Iban) : InvoicePayment
    {
        /// <summary>The code of the bank, SWIFT or BIC (BT-86).</summary>
        public string? Bic { get; init; }

        /// <summary>Whose account it is, if not that of the seller by the same name (BT-85).</summary>
        public string? Holder { get; init; }

        /// <summary>What the buyer should write into the transfer, up to 140 characters (BT-83). The number of the invoice unless set.</summary>
        public string? Reference { get; init; }
    }

    /// <summary>The seller takes the money from the account of the buyer by SEPA direct debit, 59 (BG-19).</summary>
    /// <param name="Mandate">The number of the mandate (BT-89).</param>
    /// <param name="CreditorId">The number that the bank gave to the seller for it (BT-90).</param>
    /// <param name="Iban">The account of the buyer (BT-91).</param>
    public sealed record DirectDebit(string Mandate, string CreditorId, string Iban) : InvoicePayment;

    /// <summary>By card, 48 (BG-18).</summary>
    /// <param name="LastDigits">The last four to six digits of its number (BT-87). More than that must never be on an invoice.</param>
    public sealed record Card(string LastDigits) : InvoicePayment;

    /// <summary>In cash, 10.</summary>
    public sealed record Cash : InvoicePayment;
}

/// <summary>Common units for <see cref="InvoiceLine.Unit"/>. Any other code of UN/ECE Recommendation 20 works as well.</summary>
public static class InvoiceUnit
{
    /// <summary>One, for what is not counted in anything. Nothing is printed for it.</summary>
    public const string One = "C62";

    /// <summary>A piece.</summary>
    public const string Piece = "H87";

    /// <summary>A lump sum.</summary>
    public const string LumpSum = "LS";

    /// <summary>A set.</summary>
    public const string Set = "SET";

    /// <summary>A minute.</summary>
    public const string Minute = "MIN";

    /// <summary>An hour.</summary>
    public const string Hour = "HUR";

    /// <summary>A day.</summary>
    public const string Day = "DAY";

    /// <summary>A week.</summary>
    public const string Week = "WEE";

    /// <summary>A month.</summary>
    public const string Month = "MON";

    /// <summary>A year.</summary>
    public const string Year = "ANN";

    /// <summary>A gram.</summary>
    public const string Gram = "GRM";

    /// <summary>A kilogram.</summary>
    public const string Kilogram = "KGM";

    /// <summary>A tonne, 1000 kg.</summary>
    public const string Tonne = "TNE";

    /// <summary>A metre.</summary>
    public const string Metre = "MTR";

    /// <summary>A kilometre.</summary>
    public const string Kilometre = "KMT";

    /// <summary>A square metre.</summary>
    public const string SquareMetre = "MTK";

    /// <summary>A cubic metre.</summary>
    public const string CubicMetre = "MTQ";

    /// <summary>A litre.</summary>
    public const string Litre = "LTR";

    /// <summary>A kilowatt hour.</summary>
    public const string KilowattHour = "KWH";
}
