namespace Druk;

/// <summary>
/// What a program usually wants to know from a structured invoice. The pages show all that is in the file; this is only the most important part of it. Amounts are in
/// <see cref="Currency"/>, and in a correction they are what it changes, as KSeF has them.
/// </summary>
public sealed record KsefInvoice
{
    internal KsefInvoice() { }

    /// <summary>What kind of invoice it is (RodzajFaktury).</summary>
    public KsefInvoiceKind Kind { get; internal init; }

    /// <summary>The number that the seller gave to it (P_2).</summary>
    public string Number { get; internal init; } = "";

    /// <summary>The day of issue (P_1).</summary>
    public DateOnly Issued { get; internal init; }

    /// <summary>The day of delivery, or of the payment for an advance invoice, where the whole invoice has one (P_6).</summary>
    public DateOnly? Delivered { get; internal init; }

    /// <summary>The first day of the time the invoice is for (P_6_Od).</summary>
    public DateOnly? PeriodFrom { get; internal init; }

    /// <summary>The last day of the time the invoice is for (P_6_Do).</summary>
    public DateOnly? PeriodTo { get; internal init; }

    /// <summary>The currency, such as <c>PLN</c>.</summary>
    public string Currency { get; internal init; } = "";

    /// <summary>The seller (Podmiot1).</summary>
    public KsefParty Seller { get; internal init; } = new();

    /// <summary>The buyer (Podmiot2).</summary>
    public KsefParty Buyer { get; internal init; } = new();

    /// <summary>Everybody else on the invoice, such as a factor or a second buyer (Podmiot3, PodmiotUpowazniony).</summary>
    public IReadOnlyList<KsefParty> Others { get; internal init; } = Fixed<KsefParty>.Empty;

    /// <summary>The sums for every rate and case of VAT (P_13 and P_14).</summary>
    public IReadOnlyList<KsefVat> Vat { get; internal init; } = Fixed<KsefVat>.Empty;

    /// <summary>All without VAT: the sum of <see cref="Vat"/>. What is sold under the margin scheme counts with its whole price.</summary>
    public decimal Net => Vat.Sum(one => one.Net);

    /// <summary>All the VAT.</summary>
    public decimal Tax => Vat.Sum(one => one.Tax ?? 0);

    /// <summary>The amount of the invoice (P_15): with VAT; for an advance invoice what was paid, for a settlement what is left to pay, for a correction the difference.</summary>
    public decimal Total { get; internal init; }

    /// <summary>What is to be paid after the charges and deductions beside the invoice (DoZaplaty, or DoRozliczenia below zero), and without any the same as <see cref="Total"/>. It is what the invoice asks for, also when <see cref="IsPaid"/> says that it was paid already.</summary>
    public decimal ToPay { get; internal init; }

    /// <summary>Whether the invoice says that all of it was paid already.</summary>
    public bool IsPaid { get; internal init; }

    /// <summary>The days by which to pay.</summary>
    public IReadOnlyList<DateOnly> Due { get; internal init; } = Fixed<DateOnly>.Empty;

    /// <summary>The accounts to pay to, those of a factor first, because there is where the money goes.</summary>
    public IReadOnlyList<KsefAccount> Accounts { get; internal init; } = Fixed<KsefAccount>.Empty;

    /// <summary>Whether the VAT has to go to the separate account, "mechanizm podzielonej płatności" (P_18A).</summary>
    public bool SplitPayment { get; internal init; }

    /// <summary>What was sold (FaWiersz).</summary>
    public IReadOnlyList<KsefLine> Lines { get; internal init; } = Fixed<KsefLine>.Empty;

    /// <summary>What was ordered, on an invoice for an advance (ZamowienieWiersz).</summary>
    public IReadOnlyList<KsefLine> Order { get; internal init; } = Fixed<KsefLine>.Empty;

    /// <summary>The invoices that this one corrects.</summary>
    public IReadOnlyList<KsefReference> Corrects { get; internal init; } = Fixed<KsefReference>.Empty;

    /// <summary>Why it was corrected.</summary>
    public string? CorrectionReason { get; internal init; }
}

/// <summary>What kind of invoice it is.</summary>
public enum KsefInvoiceKind
{
    /// <summary>VAT: an ordinary one.</summary>
    Basic,

    /// <summary>KOR: corrects another.</summary>
    Correction,

    /// <summary>ZAL: for an advance.</summary>
    Advance,

    /// <summary>ROZ: settles advances.</summary>
    Settlement,

    /// <summary>UPR: a simplified one, for small amounts.</summary>
    Simplified,

    /// <summary>KOR_ZAL: corrects one for an advance.</summary>
    AdvanceCorrection,

    /// <summary>KOR_ROZ: corrects one that settles advances.</summary>
    SettlementCorrection,
}

/// <summary>Somebody on the invoice.</summary>
public sealed record KsefParty
{
    internal KsefParty() { }

    /// <summary>What part they have in it.</summary>
    public KsefRole Role { get; internal init; }

    /// <summary>What part they have in it when it is <see cref="KsefRole.Other"/>, in the words of the invoice.</summary>
    public string? OtherRole { get; internal init; }

    /// <summary>The Polish tax number. The seller always has one.</summary>
    public string? Nip { get; internal init; }

    /// <summary>A number of another kind: for VAT within the EU with the letters of the country, of another country, or the internal one of KSeF.</summary>
    public string? OtherNumber { get; internal init; }

    /// <summary>The name. A simplified invoice may leave out that of the buyer.</summary>
    public string? Name { get; internal init; }

    /// <summary>The address as one or two lines, without the country.</summary>
    public string? Address { get; internal init; }

    /// <summary>The country as a code of two letters.</summary>
    public string? Country { get; internal init; }

    /// <summary>The first address for mail.</summary>
    public string? Email { get; internal init; }

    /// <summary>The first number to ring.</summary>
    public string? Phone { get; internal init; }
}

/// <summary>What part somebody has in an invoice.</summary>
public enum KsefRole
{
    /// <summary>The seller.</summary>
    Seller,

    /// <summary>The buyer.</summary>
    Buyer,

    /// <summary>A factor, who the money goes to.</summary>
    Factor,

    /// <summary>A part of the buyer that receives the goods.</summary>
    Recipient,

    /// <summary>The company that the seller was made from.</summary>
    Predecessor,

    /// <summary>One more buyer.</summary>
    AdditionalBuyer,

    /// <summary>Who issues the invoice for the seller.</summary>
    Issuer,

    /// <summary>Who pays for the buyer.</summary>
    Payer,

    /// <summary>A unit of local government that issues.</summary>
    LocalGovernmentIssuer,

    /// <summary>A unit of local government that receives.</summary>
    LocalGovernmentRecipient,

    /// <summary>A member of a VAT group that issues.</summary>
    VatGroupIssuer,

    /// <summary>A member of a VAT group that receives.</summary>
    VatGroupRecipient,

    /// <summary>An employee.</summary>
    Employee,

    /// <summary>An authority that enforces debts.</summary>
    EnforcementAuthority,

    /// <summary>A bailiff.</summary>
    Bailiff,

    /// <summary>A tax representative.</summary>
    TaxRepresentative,

    /// <summary>Another one, see <see cref="KsefParty.OtherRole"/>.</summary>
    Other,
}

/// <summary>The sums for one rate or case of VAT.</summary>
/// <param name="Kind">Which.</param>
/// <param name="Net">Without VAT (P_13), but for <see cref="KsefVatKind.Margin"/> the whole price.</param>
/// <param name="Tax">The VAT (P_14), where there is any.</param>
/// <param name="TaxInZloty">The same in zlotys, on an invoice in another currency.</param>
public sealed record KsefVat(KsefVatKind Kind, decimal Net, decimal? Tax, decimal? TaxInZloty);

/// <summary>The rates and cases of VAT that an invoice has sums for. The number behind each is the end of the name of its field.</summary>
public enum KsefVatKind
{
    /// <summary>The basic rate, 23% or 22% (1).</summary>
    Standard,

    /// <summary>The first reduced rate, 8% or 7% (2).</summary>
    Reduced,

    /// <summary>The second reduced rate, 5% (3).</summary>
    SecondReduced,

    /// <summary>The flat rate of taxis (4).</summary>
    Taxi,

    /// <summary>VAT of another country by way of the One Stop Shop (5).</summary>
    OneStopShop,

    /// <summary>0% within Poland (6_1).</summary>
    Zero,

    /// <summary>0% for goods that go to another country of the EU (6_2).</summary>
    ZeroWithinEU,

    /// <summary>0% for exports (6_3).</summary>
    ZeroExport,

    /// <summary>Exempt (7).</summary>
    Exempt,

    /// <summary>Sold outside Poland (8).</summary>
    OutsidePoland,

    /// <summary>Services for which the buyer in another country of the EU pays the VAT (9).</summary>
    ServicesWithinEU,

    /// <summary>Reverse charge within Poland (10).</summary>
    ReverseCharge,

    /// <summary>The margin scheme (11).</summary>
    Margin,
}

/// <summary>A line of an invoice or an order.</summary>
public sealed record KsefLine
{
    internal KsefLine() { }

    /// <summary>Its number, as the invoice counts.</summary>
    public long Number { get; internal init; }

    /// <summary>Whether it says how things were before the correction.</summary>
    public bool Before { get; internal init; }

    /// <summary>What it is (P_7).</summary>
    public string? Name { get; internal init; }

    /// <summary>The number that the seller has for it (Indeks).</summary>
    public string? ItemNumber { get; internal init; }

    /// <summary>The number for trade (GTIN).</summary>
    public string? Gtin { get; internal init; }

    /// <summary>How much (P_8B).</summary>
    public decimal? Quantity { get; internal init; }

    /// <summary>Of what (P_8A).</summary>
    public string? Unit { get; internal init; }

    /// <summary>The price of one without VAT (P_9A).</summary>
    public decimal? NetPrice { get; internal init; }

    /// <summary>The price of one with VAT (P_9B).</summary>
    public decimal? GrossPrice { get; internal init; }

    /// <summary>What was taken off (P_10).</summary>
    public decimal? Discount { get; internal init; }

    /// <summary>The rate of VAT as the schema writes it: <c>23</c>, <c>0 WDT</c>, <c>zw</c>, <c>oo</c> and so on (P_12).</summary>
    public string? Rate { get; internal init; }

    /// <summary>The worth without VAT (P_11).</summary>
    public decimal? Net { get; internal init; }

    /// <summary>The VAT (P_11Vat).</summary>
    public decimal? Tax { get; internal init; }

    /// <summary>The worth with VAT (P_11A).</summary>
    public decimal? Gross { get; internal init; }
}

/// <summary>An account to pay to.</summary>
/// <param name="Number">Its number, as the invoice writes it.</param>
/// <param name="Bank">The name of the bank.</param>
/// <param name="Swift">The code of the bank.</param>
/// <param name="IsFactor">Whether it is the account of a factor.</param>
public sealed record KsefAccount(string Number, string? Bank, string? Swift, bool IsFactor);

/// <summary>Another invoice that this one speaks of.</summary>
/// <param name="Number">Its number.</param>
/// <param name="Issued">The day of its issue.</param>
/// <param name="KsefNumber">The number that KSeF gave to it. Null when it was issued outside KSeF.</param>
public sealed record KsefReference(string Number, DateOnly Issued, string? KsefNumber);

/// <summary>The official receipt for invoices that were sent to KSeF in one session (UPO).</summary>
public sealed record KsefReceipt
{
    internal KsefReceipt() { }

    /// <summary>The number of the session.</summary>
    public string Session { get; internal init; } = "";

    /// <summary>The invoices.</summary>
    public IReadOnlyList<KsefReceived> Invoices { get; internal init; } = Fixed<KsefReceived>.Empty;
}

/// <summary>One invoice on a <see cref="KsefReceipt"/>.</summary>
/// <param name="KsefNumber">The number that KSeF gave to it.</param>
/// <param name="Number">The number that the seller gave to it.</param>
/// <param name="SellerNip">The tax number of the seller.</param>
/// <param name="Issued">The day of issue.</param>
/// <param name="Sent">When it reached KSeF.</param>
/// <param name="Accepted">When it was given its number.</param>
/// <param name="Hash">The SHA-256 of the file in Base64, as the receipt has it. In Base64URL it is <see cref="KsefResult.Done.Hash"/> of the invoice.</param>
public sealed record KsefReceived(string KsefNumber, string Number, string SellerNip, DateOnly Issued, DateTimeOffset Sent, DateTimeOffset Accepted, string Hash);
