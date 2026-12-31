namespace Druk;

/// <summary>An invoice that adds up, or what is wrong with it. As with <see cref="PdfResult"/>, wrong data are an ordinary outcome and not an exception.</summary>
public abstract record InvoiceResult
{
    private InvoiceResult() { }

    /// <summary>The invoice is complete.</summary>
    public sealed record Done : InvoiceResult
    {
        private readonly Fixed<byte> _xml;

        internal Done(Invoice invoice, FacturXProfile profile, InvoiceTotals totals, byte[] xml) => (Invoice, Profile, Totals, _xml) = (invoice, profile, totals, Fixed<byte>.Of(xml));

        /// <summary>What was checked.</summary>
        public Invoice Invoice { get; }

        /// <summary>For which profile.</summary>
        public FacturXProfile Profile { get; }

        /// <summary>Its sums, to compare with those of your own program.</summary>
        public InvoiceTotals Totals { get; }

        /// <summary>The invoice for programs: Cross Industry Invoice of UN/CEFACT in UTF-8. On its own it is a valid file as well, for example for a portal that takes XRechnung.</summary>
        public byte[] Xml => _xml.Items.ToArray();

        /// <summary>The XML as a file to put into a document of your own. <see cref="ToDocument"/> does it for you.</summary>
        public Attachment Attachment => Attachment.FacturX(_xml.Items, Profile);

        /// <summary>
        /// What a QR code for the transfer has to say, or null when none is to be made or there is no such code. In euros it is EPC069-12, known as GiroCode, and in zlotys to a
        /// Polish account the code of the Polish Bank Association. <see cref="InvoiceLook.ShowPaymentCode"/> prints it; with this one you can put it elsewhere:
        /// <c>new QrCode(done.PaymentCode)</c>.
        /// </summary>
        public string? PaymentCode => Druk.PaymentCode.Of(Invoice, Totals.ToPay);

        /// <summary>
        /// The invoice for people, with the XML inside. Write it as PDF/A-3: <c>done.ToDocument(Liberation.Sans).ToPdf(new() { Standard = PdfStandard.PdfA3b })</c>.
        /// The document is a value like any other, so <c>with</c> changes what the look does not.
        /// </summary>
        /// <param name="font">The typeface.</param>
        /// <param name="look">Language, colours and so on.</param>
        public Document ToDocument(FontFamily font, InvoiceLook? look = null)
        {
            ArgumentNullException.ThrowIfNull(font);
            return new InvoicePages(this, look ?? new()).Document(font);
        }

        /// <summary>The same as blocks, for the body of a document that you make yourself. Put <see cref="Attachment"/> into it.</summary>
        /// <param name="look">Language, colours and so on.</param>
        public IReadOnlyList<Block> ToBlocks(InvoiceLook? look = null) => new InvoicePages(this, look ?? new()).Blocks();
    }

    /// <summary>The invoice was refused.</summary>
    public sealed record Rejected : InvoiceResult
    {
        internal Rejected(IReadOnlyList<InvoiceProblem> problems) => Problems = Fixed<InvoiceProblem>.Of(problems);

        /// <summary>All that is wrong with it, up to a hundred things.</summary>
        public IReadOnlyList<InvoiceProblem> Problems { get; }

        /// <summary>The problems, one on a line.</summary>
        public override string ToString() => string.Join('\n', Problems);
    }
}

/// <summary>One thing that is wrong with an <see cref="Invoice"/>.</summary>
/// <param name="Where">Where in the invoice, such as <c>Lines[2].Price</c>.</param>
/// <param name="Message">What is wrong and what to do about it.</param>
/// <param name="Rule">The rule of EN 16931 or XRechnung behind it, such as <c>BR-27</c>, if there is one.</param>
public sealed record InvoiceProblem(string Where, string Message, string? Rule = null)
{
    /// <summary>All of it on one line.</summary>
    public override string ToString() => $"{Where}: {Message}{(Rule is null ? "" : $" ({Rule})")}";
}

/// <summary>The sums of an <see cref="Invoice"/>, all with two decimal places. Halves are rounded away from zero.</summary>
public sealed record InvoiceTotals
{
    internal InvoiceTotals(IReadOnlyList<decimal> lineNets, IReadOnlyList<VatTotal> vat) => (LineNets, Vat) = (Fixed<decimal>.Of(lineNets), Fixed<VatTotal>.Of(vat));

    /// <summary>The net of every line, in their order (BT-131).</summary>
    public IReadOnlyList<decimal> LineNets { get; }

    /// <summary>The sum of the lines (BT-106).</summary>
    public decimal Lines { get; internal init; }

    /// <summary>What <see cref="Invoice.Discounts"/> take off (BT-107).</summary>
    public decimal Discounts { get; internal init; }

    /// <summary>What <see cref="Invoice.Surcharges"/> add (BT-108).</summary>
    public decimal Surcharges { get; internal init; }

    /// <summary>All without VAT (BT-109).</summary>
    public decimal Net { get; internal init; }

    /// <summary>The VAT for every rate and case (BG-23), the highest rate first.</summary>
    public IReadOnlyList<VatTotal> Vat { get; }

    /// <summary>All the VAT (BT-110).</summary>
    public decimal Tax { get; internal init; }

    /// <summary>All with VAT (BT-112).</summary>
    public decimal Gross { get; internal init; }

    /// <summary>What was already paid (BT-113).</summary>
    public decimal Paid { get; internal init; }

    /// <summary>What is left to pay (BT-115).</summary>
    public decimal ToPay { get; internal init; }
}

/// <summary>The VAT for one rate or case.</summary>
/// <param name="Vat">Which.</param>
/// <param name="Net">What it is counted from (BT-116).</param>
/// <param name="Tax">The VAT (BT-117): it is counted from the sum, not line by line.</param>
public sealed record VatTotal(Vat Vat, decimal Net, decimal Tax);
