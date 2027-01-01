using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Invoices from the package Druk.Invoices. Mustang judges their XML in eng/judge.py; here are the sums, the refusals and what stands on the pages.</summary>
public class InvoiceTests
{
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    internal static Druk.Invoice Plain { get; } = new()
    {
        Number = "7", Currency = "EUR", Issued = new(2026, 3, 1), Due = new(2026, 3, 15),
        Seller = new("Signpost GmbH", new("Mühlenweg 12", "10115", "Berlin", "DE")) { VatNumber = "DE123456789" },
        Buyer = new("Upper Springs Council", new("Kirchplatz 1", "20095", "Hamburg", "DE")),
        Lines = [new("Sign", 2, 10, new Vat.Standard(19))],
        Payment = new InvoicePayment.Transfer("DE89 3704 0044 0532 0130 00"),
    };

    /// <summary>All that XRechnung wants on top.</summary>
    internal static Druk.Invoice German { get; } = Plain with
    {
        BuyerReference = "04011000-12345-34",
        Seller = Plain.Seller with { Contact = new("Rosa Klein", "+49 30 5550147", "rosa@signpost.example"), ElectronicAddress = new("rosa@signpost.example") },
        Buyer = Plain.Buyer with { ElectronicAddress = new("04011000-12345-34", "0204") },
    };

    /// <summary>In zlotys, to a Polish account.</summary>
    internal static Druk.Invoice Polish { get; } = Plain with
    {
        Number = "FV 1234/34/2012", Currency = "PLN",
        Seller = new("Zakład Znaków „Żółw” Spółka z o.o.", new("Młyńska 12", "60-001", "Poznań", "PL")) { VatNumber = "PL1234567890" },
        Payment = new InvoicePayment.Transfer("PL61 1090 1014 0000 0712 1981 2874"),
    };

    internal static InvoiceResult.Done Fine(Druk.Invoice invoice, FacturXProfile profile = FacturXProfile.EN16931)
    {
        var result = invoice.Check(profile);
        return result as InvoiceResult.Done ?? throw new Xunit.Sdk.XunitException($"Refused:\n{result}");
    }

    private static string[] Refused(Druk.Invoice invoice, FacturXProfile profile = FacturXProfile.EN16931) => [.. Assert.IsType<InvoiceResult.Rejected>(invoice.Check(profile)).Problems.Select(one => one.Where)];

    private static XElement Tree(InvoiceResult.Done done) => XDocument.Parse(Encoding.UTF8.GetString(done.Xml)).Root!;

    private static string[] Values(XElement tree, string name) => [.. tree.Descendants(Ram + name).Select(one => one.Value.Trim())];

    [Fact]
    public void Sums_are_those_worked_out_by_hand()
    {
        var totals = Fine(Plain with
        {
            Lines =
            [
                new("a", 3, 33.335m, new Vat.Standard(19)), // 100.005 -> 100.01
                new("b", 1, 0.125m, new Vat.Standard(19)), // 0.125 -> 0.13
                new("c", 250, 7.5m, new Vat.Standard(7)) { PriceFor = 100, Discounts = [InvoiceAdjustment.OfPercent("Loyal", 10, 18.75m)], Surcharges = [new("Box", 0.5m)] }, // 18.75 - 1.88 + 0.50 = 17.37
                new("d", -2, 5, new Vat.Standard(7)), // -10.00
            ],
            Discounts = [new("Voucher", 10) { Vat = new Vat.Standard(19) }],
            Surcharges = [new("Freight", 4.9m) { Vat = new Vat.Standard(7) }],
            Paid = 50,
        }).Totals;

        Assert.Equal([100.01m, 0.13m, 17.37m, -10], totals.LineNets);
        Assert.Equal((107.51m, 10m, 4.9m, 102.41m), (totals.Lines, totals.Discounts, totals.Surcharges, totals.Net));
        // 19%: 100.14 - 10 = 90.14, and 17.1266 of it. 7%: 7.37 + 4.90 = 12.27, and 0.8589 of it.
        Assert.Equal([new VatTotal(new Vat.Standard(19), 90.14m, 17.13m), new VatTotal(new Vat.Standard(7), 12.27m, 0.86m)], totals.Vat);
        Assert.Equal((17.99m, 120.40m, 50m, 70.40m), (totals.Tax, totals.Gross, totals.Paid, totals.ToPay));
    }

    [Fact]
    public void Halves_go_away_from_zero_on_both_sides()
    {
        var up = Fine(Plain with { Lines = [new("a", 1, 2.345m, new Vat.Zero())] }).Totals;
        var down = Fine(Plain with { Lines = [new("a", -1, 2.345m, new Vat.Zero())] }).Totals;
        Assert.Equal((2.35m, -2.35m), (up.ToPay, down.ToPay));
    }

    [Fact]
    public void The_VAT_is_counted_from_the_sum_and_not_line_by_line()
    {
        var totals = Fine(Plain with { Lines = [.. Enumerable.Repeat(new InvoiceLine("a", 1, 0.03m, new Vat.Standard(19)), 10)] }).Totals;
        Assert.Equal(0.06m, totals.Tax); // line by line it would be 0.10
    }

    [Fact]
    public void The_data_say_what_the_invoice_says()
    {
        var tree = Tree(Fine(German with
        {
            Kind = InvoiceKind.Correction, Earlier = [new("6", new(2026, 2, 1))], Notes = ["Fish & chips <hot>", " "], OrderNumber = "O-1", ContractNumber = "C-1", Paid = 1,
            Terms = "By transfer", EarlyPayments = [new(14, 2), new(7, 2.5m)], Period = new(new(2026, 2, 1), new(2026, 2, 28)),
        }, FacturXProfile.XRechnung));
        Assert.Equal(["384"], tree.Descendants().First(one => one.Name.LocalName == "ExchangedDocument").Elements(Ram + "TypeCode").Select(one => one.Value));
        Assert.Equal(["Fish & chips <hot>"], Values(tree, "Content"));
        Assert.Equal(["O-1", "C-1", "6"], Values(tree, "IssuerAssignedID"));
        Assert.Equal(["DE89370400440532013000"], Values(tree, "IBANID"));
        Assert.Equal(["22.80"], Values(tree, "DuePayableAmount"));
        Assert.Equal("By transfer\n#SKONTO#TAGE=14#PROZENT=2.00#\n#SKONTO#TAGE=7#PROZENT=2.50#\n", tree.Descendants(Ram + "SpecifiedTradePaymentTerms").Single().Element(Ram + "Description")!.Value);
        Assert.Contains("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0", Values(tree, "ID"));
        Assert.DoesNotContain(tree.Descendants(), one => one.IsEmpty && one.Name.LocalName != "ApplicableHeaderTradeDelivery");
    }

    [Fact]
    public void All_mistakes_come_at_once_and_with_their_places()
    {
        var wrong = new Druk.Invoice
        {
            Number = " ", Issued = default, Currency = "Euro", BuyerReference = "\u0001",
            Seller = new("", new("", "", "", "UK")) { VatNumber = "123" },
            Buyer = new("B", null!) { TaxNumber = "5" },
            Lines = [new("", 1, -1, new Vat.Standard(0)) { Unit = "hours", Gtin = "4006381333932" }, null!, new("c", 1, 1, null!) { Period = new(new(2026, 2, 1), new(2026, 1, 1)) }],
            Payment = new InvoicePayment.Transfer("DE89 3704 0044 0532 0130 01") { Bic = "x" },
            Paid = 0.001m,
        };
        Assert.Equal(
            ["Number", "Currency", "Seller.Name", "Seller.Address.Country", "Seller.VatNumber", "Buyer.Address", "Buyer.TaxNumber", "BuyerReference", "Payment.Iban", "Payment.Bic", "Paid",
             "Lines[0].Name", "Lines[0].Price", "Lines[0].Unit", "Lines[0].Gtin", "Lines[0].Vat", "Lines[1]", "Lines[2].Period", "Lines[2].Vat"], Refused(wrong));
        var first = Assert.IsType<InvoiceResult.Rejected>(wrong.Check()).Problems[0];
        Assert.Equal("Number: An invoice needs a number. (BR-02)", first.ToString());
    }

    [Fact]
    public void XRechnung_wants_more()
    {
        Assert.Equal(["Seller.Contact", "Seller.ElectronicAddress", "Buyer.ElectronicAddress", "BuyerReference", "Payment"], Refused(Plain with { Payment = null }, FacturXProfile.XRechnung));
        Assert.Equal(["Seller.Address.PostCode", "Seller.Contact.Phone", "Seller.Contact.Email", "Buyer.Address.City", "Terms"], Refused(German with
        {
            Seller = German.Seller with { Contact = new("x", "12", "a@b"), Address = new("x", "", "Berlin", "DE") }, Buyer = German.Buyer with { Address = new("x", "1", "", "DE") }, Terms = "#SKONTO#",
        }, FacturXProfile.XRechnung));
        Fine(German, FacturXProfile.XRechnung);
        var early = German with { Period = new(new(2026, 2, 1), new(2026, 2, 28)), Lines = [German.Lines[0] with { Period = new(new(2026, 1, 31), new(2026, 2, 5)) }] };
        Assert.Equal(["Lines[0].Period"], Refused(early, FacturXProfile.XRechnung));
        Fine(early);
    }

    [Fact]
    public void Basic_has_no_place_for_some_things_and_says_so()
    {
        Assert.Equal(["Seller.Contact", "Payment.Bic", "Lines[0].Description", "Lines[0].ItemNumber", "Lines[0].Discounts[0].Percent"], Refused(German with
        {
            Payment = new InvoicePayment.Transfer("DE89370400440532013000") { Bic = "COBADEFFXXX" }, Lines = [new("a", 1, 1, new Vat.Zero()) { Description = "x", ItemNumber = "y", Discounts = [InvoiceAdjustment.OfPercent("z", 1, 1)] }],
        }, FacturXProfile.Basic));
        Assert.Equal("Profile", Assert.IsType<InvoiceResult.Rejected>(Plain.Check(FacturXProfile.Extended)).Problems.Single().Where);
    }

    [Fact]
    public void Each_kind_of_VAT_wants_its_own()
    {
        Druk.Invoice With(Vat vat) => Plain with { Lines = [new("a", 1, 1, vat)] };
        var known = Plain.Seller with { VatNumber = null, Number = "9" };
        Assert.Equal(["Seller.VatNumber"], Refused(With(new Vat.Zero()) with { Seller = known }));
        Assert.Equal(["Lines[0].Vat.Reason"], Refused(With(new Vat.Exempt(""))));
        Assert.Equal(["Buyer.VatNumber"], Refused(With(new Vat.ReverseCharge())));
        Assert.Equal(["Buyer.VatNumber", "Delivered", "DeliveredTo"], Refused(With(new Vat.WithinEU())));
        Assert.Equal(["Seller.VatNumber"], Refused(With(new Vat.Export()) with { Seller = known }));
        Assert.Equal(["Seller.VatNumber"], Refused(With(new Vat.OutOfScope())));
        Fine(With(new Vat.OutOfScope()) with { Seller = known });
        Assert.Equal(["Lines[1].Vat"], Refused(Plain with { Lines = [new("a", 1, 1, new Vat.Exempt("x")), new("b", 1, 1, new Vat.Exempt("y"))] }));
        Assert.Equal(["Lines[1].Vat"], Refused(Plain with { Seller = known with { TaxNumber = "1" }, Lines = [new("a", 1, 1, new Vat.Zero()), new("b", 1, 1, new Vat.OutOfScope())] }));
        Assert.Equal(["Discounts[0].Vat"], Refused(Plain with { Lines = [new("a", 1, 1, new Vat.Standard(19)), new("b", 1, 1, new Vat.Standard(7))], Discounts = [new("x", 1)] }));
    }

    [Fact]
    public void Something_to_pay_needs_a_day_or_words()
    {
        Assert.Equal(["Due"], Refused(Plain with { Due = null }));
        Fine(Plain with { Due = null, Terms = "At once" });
        Fine(Plain with { Due = null, Paid = 23.8m });
    }

    [Fact]
    public void Numbers_without_sense_are_refused_and_never_thrown()
    {
        decimal[] odd = [decimal.MaxValue, decimal.MinValue, 1e20m, 0.0000001m, -1, 0, 1e12m];
        foreach (var a in odd)
            foreach (var b in odd)
            {
                var one = InvoiceAdjustment.OfPercent("x", a, b);
                _ = (Plain with { Lines = [new("a", a, b, new Vat.Standard(a)) { PriceFor = b, Discounts = [one, new("y", b)] }], Discounts = [one], Paid = b, EarlyPayments = [new(int.MaxValue, a)] }).Check();
                _ = (Plain with { Lines = [.. Enumerable.Repeat(new InvoiceLine("a", a, 1, new Vat.Standard(100)), 500)] }).Check();
                _ = (Plain with { Lines = [new("a", 1e12m, 1e12m, new Vat.Standard(100)) { PriceFor = a }] }).Check();
            }
    }

    [Fact]
    public void Broken_invoices_are_refused_or_make_a_sound_file_but_never_throw()
    {
        var random = new Random(41);
        int fine = 0, refused = 0;
        for (var i = 0; i < 3000; i++)
        {
            var good = Random(random, i % 2 == 0 ? FacturXProfile.EN16931 : FacturXProfile.XRechnung);
            var bad = Broken(random, good);
            if (bad.Check((FacturXProfile)random.Next(2, 6)) is not InvoiceResult.Done done) { refused++; continue; }
            fine++;
            Tree(done);
            if (fine % 10 == 0) done.ToDocument(Liberation.Sans, new() { ShowPaymentCode = true }).ToPdf(new() { Standard = PdfStandard.PdfA3b });
        }
        Assert.True(fine > 100 && refused > 1000, $"{fine} fine, {refused} refused");
    }

    [Fact]
    public void Random_invoices_add_up_and_can_be_printed()
    {
        var random = new Random(2026);
        for (var i = 0; i < 300; i++)
        {
            var profile = new[] { FacturXProfile.EN16931, FacturXProfile.XRechnung, FacturXProfile.Basic }[i % 3];
            var invoice = Random(random, profile);
            var done = Fine(invoice, profile);
            var totals = done.Totals;
            Assert.Equal(totals.Lines, totals.LineNets.Sum());
            Assert.Equal(totals.Net, totals.Vat.Sum(one => one.Net));
            Assert.Equal(totals.Gross, totals.Net + totals.Vat.Sum(one => one.Tax));
            foreach (var one in totals.Vat) Assert.True(Math.Abs(one.Tax - one.Net * one.Vat.Rate / 100) <= 0.005m);
            Assert.Equal(done.Xml, Fine(invoice with { }, profile).Xml);
            Assert.Equal([totals.ToPay.ToString("0.00", CultureInfo.InvariantCulture)], Values(Tree(done), "DuePayableAmount"));
            var page = Said(done.ToBlocks()).ToHashSet(); // the paper says what the data say
            foreach (var amount in (decimal[])[.. totals.LineNets, totals.Net, totals.Tax, totals.Gross]) Assert.Contains(amount.ToString("#,##0.00", CultureInfo.InvariantCulture).Replace('-', '\u2212'), page);
            Assert.Contains(page, one => one.EndsWith(Math.Abs(totals.ToPay).ToString("#,##0.00", CultureInfo.InvariantCulture) + (invoice.Currency == "PLN" ? "\u00A0zł" : ""), StringComparison.Ordinal));
            if (i % 10 == 0) done.ToDocument(Liberation.Sans, new() { Labels = Languages[i / 10 % 4], ShowPaymentCode = true }).Print(new() { Standard = PdfStandard.PdfA3a });
        }
    }

    [Fact]
    public void The_culture_of_the_machine_changes_nothing()
    {
        var before = CultureInfo.CurrentCulture;
        var expected = Fine(Samples.ElectronicInvoice.Data).Xml;
        try
        {
            foreach (var name in (string[])["ar-SA", "th-TH", "pl-PL", "tr-TR", "fa-IR"])
            {
                CultureInfo.CurrentCulture = new(name);
                Assert.Equal(expected, Fine(Samples.ElectronicInvoice.Data).Xml);
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void The_pages_say_the_same_in_four_languages()
    {
        var invoice = Plain with { Lines = [new("Sign", 1234.5m, 10, new Vat.Standard(19)) { Unit = InvoiceUnit.Hour }] };
        foreach (var (labels, words) in new[]
        {
            (InvoiceLabels.English, new[] { "Invoice", "1,234.5", "h", "€14,690.55", "15 March 2026" }), (InvoiceLabels.German, ["Rechnung", "1.234,5", "Std.", "14.690,55\u00A0€", "15.03.2026"]),
            (InvoiceLabels.Polish, ["Faktura", "1\u00A0234,5", "godz.", "14\u00A0690,55\u00A0€", "15.03.2026"]), (InvoiceLabels.French, ["Facture", "1\u00A0234,5", "h", "14\u00A0690,55\u00A0€", "15/03/2026"]),
        })
        {
            var text = string.Join('\n', Said(Fine(invoice).ToBlocks(new() { Labels = labels })));
            foreach (var word in words) Assert.Contains(word, text);
        }
    }

    [Fact]
    public void A_long_invoice_carries_its_sum_forward_and_keeps_the_total_with_lines()
    {
        for (var count = 20; count < 60; count += 3)
        {
            var done = Fine(Long(count)).ToDocument(Liberation.Sans).Print(new() { Standard = PdfStandard.PdfA3b });
            Assert.Equal(done.Areas["invoice-lines"][^1].Page, done.Areas["invoice-sums"][0].Page);
            Assert.Single(done.Areas["invoice-sums"]);
            Assert.Equal(done.Areas["invoice-sums"][0].Page, Assert.Single(done.Areas["invoice-payment"]).Page);
        }
    }

    [Fact]
    public void The_code_for_the_transfer_is_that_of_the_banks()
    {
        Assert.Equal("BCD\n002\n1\nSCT\n\nSignpost GmbH\nDE89370400440532013000\nEUR23.80\n\n\n7", Fine(Plain).PaymentCode);
        Assert.Null(Fine(Plain with { Currency = "PLN" }).PaymentCode);
        Assert.Null(Fine(Plain with { Paid = 23.8m }).PaymentCode);
        Assert.Null(Fine(Plain with { Kind = InvoiceKind.CreditNote }).PaymentCode);
        Assert.Contains("\nEUR6.20\n", Fine(Plain with { Kind = InvoiceKind.CreditNote, Paid = 30 }).PaymentCode); // here it is the buyer who still pays
        Assert.Null(Fine(Plain with { Paid = 30 }).PaymentCode);
        var wide = Fine(Plain with { Seller = Plain.Seller with { Name = string.Concat(Enumerable.Repeat("𝄞", 80)) }, Payment = new InvoicePayment.Transfer("DE89370400440532013000") { Reference = new string('ż', 130) } }).PaymentCode!;
        Assert.True(Encoding.UTF8.GetByteCount(wide) is > 327 and <= 331 && wide.EndsWith("\n" + new string('ż', 130), StringComparison.Ordinal), wide);
    }

    [Theory]
    [InlineData("CH93 0076 2011 6238 5295 7", null, "58", false)] // in SEPA, but outside the European Economic Area it takes the code of the bank
    [InlineData("CH93 0076 2011 6238 5295 7", "UBSWCHZH80A", "58", true)]
    [InlineData("GB29 NWBK 6016 1331 9268 19", "NWBKGB2L", "58", true)]
    [InlineData("TR33 0006 1005 1978 6457 8413 26", "TGBATRIS", "30", false)]
    public void Accounts_outside_the_union_and_outside_sepa(string iban, string? bic, string kind, bool code)
    {
        var done = Fine(Plain with { Payment = new InvoicePayment.Transfer(iban) { Bic = bic } });
        Assert.Equal(kind, Tree(done).Descendants(Ram + "SpecifiedTradeSettlementPaymentMeans").Single().Element(Ram + "TypeCode")!.Value);
        Assert.Equal(code, done.PaymentCode is not null);
    }

    /// <summary>The form of the examples in the recommendation: 1234567890|PL|92124012340001567890123456|001200|Odbiorca 1|FV 1234/34/2012|||</summary>
    [Fact]
    public void In_zlotys_the_code_is_that_of_the_polish_banks()
    {
        string? Code(Druk.Invoice invoice) => Fine(invoice).PaymentCode;
        Assert.Equal("1234567890|PL|61109010140000071219812874|002380|Zakład Znaków Żółw S|FV 1234/34/2012|||", Code(Polish));
        Assert.Equal("|PL|61109010140000071219812874|002380|Jan Nowak|Przelew ekspress|||", Code(Polish with
        {
            Seller = Polish.Seller with { Name = "Jan Nowak", VatNumber = null, TaxNumber = "27/123/45678", Number = "7" }, Payment = new InvoicePayment.Transfer("PL61109010140000071219812874") { Reference = "Przelew ekspress" },
        }));
        Assert.StartsWith("5260001546|", Code(Polish with { Seller = Polish.Seller with { VatNumber = null, TaxNumber = "526-000-15-46", Number = "7" } }));
        Assert.StartsWith("|PL|", Code(Polish with { Seller = Polish.Seller with { Address = new("Ring 1", "10115", "Berlin", "DE"), VatNumber = "DE123456789", TaxNumber = "2712345678" } })); // no number of a Polish company
        Assert.Contains("|1234567|", Code(Polish with { Lines = [new("Bridge", 1, 12_345.67m, new Vat.Zero())] }));
        Assert.Null(Code(Polish with { Number = "Faktura (końcowa) 12" })); // brackets are not among the characters
        Assert.Null(Code(Polish with { Number = new string('7', 33) }));
        Assert.Null(Code(Polish with { Payment = new InvoicePayment.Transfer("DE89370400440532013000") }));
        Assert.Null(Code(Polish with { Currency = "CZK" }));
        Assert.Null(Code(Polish with { Seller = Polish.Seller with { Name = "東京" } }));
    }

    /// <summary>For invoices and letters that somebody else sets.</summary>
    [Fact]
    public void Codes_for_transfers_without_an_invoice()
    {
        Assert.Equal("1234567890|PL|61109010140000071219812874|001200|Odbiorca 1|FV 1234/34/2012|||", TransferCode.InZlotys("Odbiorca 1", "61 1090 1014 0000 0712 1981 2874", 12, "FV 1234/34/2012", "PL 123-456-78-90"));
        Assert.Equal("BCD\n002\n1\nSCT\nBICXDEFF\nWikimedia\nDE89370400440532013000\nEUR0.01\n\n\nGift", TransferCode.InEuros(" Wikimedia ", "DE89 3704 0044 0532 0130 00", 0.01m, "Gift", "BICX DE FF"));
        foreach (var amount in new[] { 0, -1, 0.001m, 1.234m, 1_000_000_000m, decimal.MaxValue, decimal.MinValue })
        {
            Assert.Null(TransferCode.InZlotys("Jan", "PL61109010140000071219812874", amount, "x"));
            Assert.Null(TransferCode.InEuros("Jan", "PL61109010140000071219812874", amount, "x"));
        }
        Assert.EndsWith("|Kraków|stół|||", TransferCode.InZlotys("Krako\u0301w", "PL61109010140000071219812874", 1, "sto\u0301ł")); // accents typed apart from their letters
        Assert.NotNull(TransferCode.InEuros("Jan", "GI75 NWBK 0000 0000 7099 453", 1, "x", "NWBKGIGI"));
        Assert.Null(TransferCode.InZlotys("Jan", "PL62109010140000071219812874", 1, "x")); // wrong check digits
        Assert.Null(TransferCode.InZlotys("Jan", "PL61109010140000071219812874", 1, "x", "123"));
        Assert.Null(TransferCode.InZlotys("Jan", "PL61109010140000071219812874", 1, "a|b"));
        Assert.Null(TransferCode.InZlotys("Jan", "PL61109010140000071219812874", 1, " "));
        Assert.Null(TransferCode.InEuros("Jan", "DE89370400440532013000", 1, "x", "nonsense"));
        Assert.Null(TransferCode.InEuros("Jan\u0001", "DE89370400440532013000", 1, "x"));
        Assert.Throws<ArgumentNullException>(() => TransferCode.InEuros(null!, "DE89370400440532013000", 1, "x"));

        var random = new Random(20);
        string Odd() => string.Concat(Enumerable.Range(0, random.Next(60)).Select(_ => random.Next(8) switch { 0 => "\uD83D", 1 => "𝄞", 2 => "|", 3 => "\n", 4 => "Ż", 5 => " ", 6 => ((char)random.Next(0x3000)).ToString(), _ => "a" }));
        for (var i = 0; i < 20_000; i++)
        {
            var (polish, euros) = (TransferCode.InZlotys(Odd(), i % 3 == 0 ? Odd() : "PL61109010140000071219812874", 1, i % 2 == 0 ? "x" : Odd(), i % 5 == 0 ? Odd() : null), TransferCode.InEuros(Odd(), i % 3 == 0 ? Odd() : "DE89370400440532013000", 1, Odd()));
            if (polish is not null) Assert.True(polish.Count(ch => ch == '|') == 8 && polish.Length <= 160, polish);
            if (euros is not null) Assert.True(euros.Count(ch => ch == '\n') == 10 && Encoding.UTF8.GetByteCount(euros) <= 331, euros);
        }
    }

    [Fact]
    public void A_code_for_the_transfer_never_loses_what_the_bank_or_the_seller_needs()
    {
        // 140 characters of three bytes would leave a name no room, and one of four bytes needs more than is left.
        for (var length = 120; length <= 140; length++)
            for (var more = 0; more < 3; more++)
            {
                var code = Fine(Plain with { Seller = Plain.Seller with { Name = "𝄞 Notes" }, Payment = new InvoicePayment.Transfer("DE89370400440532013000") { Reference = new string('ż', length - more) + new string('a', more) } }).PaymentCode;
                Assert.True(code is null || code.Split('\n')[5].Length > 0, code);
            }
        Assert.Null(Fine(Plain with { Number = new string('7', 141) }).PaymentCode);
        Assert.NotNull(Fine(Plain with { Number = new string('7', 140) }).PaymentCode);
    }

    /// <summary>What the buyer gets back is a refund on a credit note, and what they still owe on one is not.</summary>
    [Theory]
    [InlineData(InvoiceKind.CreditNote, 0, "To be refunded", "€23.80")]
    [InlineData(InvoiceKind.CreditNote, 30, "To pay", "€6.20")]
    [InlineData(InvoiceKind.Invoice, 0, "To pay", "€23.80")]
    [InlineData(InvoiceKind.Invoice, 30, "To be refunded", "€6.20")]
    public void Which_way_the_money_goes(InvoiceKind kind, int paid, string label, string amount)
    {
        var labels = InvoiceLabels.English with { ToRefund = "To be refunded", ToPay = "To pay" };
        var said = Said(Fine(Plain with { Kind = kind, Paid = paid }).ToBlocks(new() { Labels = labels })).ToArray();
        Assert.Contains(label, said);
        Assert.DoesNotContain(label == "To pay" ? "To be refunded" : "To pay", said);
        Assert.Contains(amount, said);
    }

    [Fact]
    public void Codes_are_those_of_the_lists()
    {
        foreach (var unit in typeof(InvoiceUnit).GetFields().Select(field => (string)field.GetRawConstantValue()!).Append("XBX")) Fine(Plain with { Lines = [new("Sign", 1, 1, new Vat.Standard(19)) { Unit = unit }] });
        foreach (var unit in (string[])["PCS", "KG", "HR", "h87", "", " H87"]) Assert.Equal(["Lines[0].Unit"], Refused(Plain with { Lines = [new("Sign", 1, 1, new Vat.Standard(19)) { Unit = unit }] }));
        Fine(Plain with { Lines = [new("Course", 1, 1, new Vat.Exempt("§ 4 Nr. 21 UStG", " VATEX-EU-132-1I"))] });
        Assert.Equal(["Lines[0].Vat.Code"], Refused(Plain with { Lines = [new("Course", 1, 1, new Vat.Exempt("§ 4 Nr. 21 UStG", "VATEX-NONSENSE"))] }));
        InvoiceResult With(string address) => (German with { Seller = German.Seller with { Contact = new("Rosa Klein", "+49 30 5550147", address), ElectronicAddress = new(address) } }).Check(FacturXProfile.XRechnung);
        foreach (var address in (string[])["o'connor@signpost.example", "a+b@c.d.example", "käthe@müller.example"]) Assert.IsType<InvoiceResult.Done>(With(address));
        foreach (var address in (string[])["@", "a b@c.example", "a@", "a@b", "a@@b.example", "a@b..example", "a@.example"]) Assert.Equal(2, Assert.IsType<InvoiceResult.Rejected>(With(address)).Problems.Count);
    }

    [Fact]
    public void A_price_for_a_million_leaves_room_for_a_great_many()
    {
        Assert.Equal(2_000_000_000m, Fine(Plain with { Lines = [new("Screws", 1_000_000_000_000m, 2_000, new Vat.Zero()) { PriceFor = 1_000_000 }] }).Totals.Net);
    }

    [Fact]
    public void Two_that_say_the_same_are_equal()
    {
        Assert.Equal(Plain with { Lines = [new("Sign", 2, 10, new Vat.Standard(19.0m))] }, Plain with { Lines = [new("Sign", 2.0m, 10, new Vat.Standard(19))] });
    }

    private static readonly InvoiceLabels[] Languages = [InvoiceLabels.English, InvoiceLabels.German, InvoiceLabels.Polish, InvoiceLabels.French];

    internal static Druk.Invoice Long(int lines) => Plain with
    {
        Lines = [.. Enumerable.Range(1, lines).Select(i => new InvoiceLine(i % 7 == 0 ? $"A thing with a very long name, made to order after drawing {i} and brought to the third floor of the building behind the station" : $"Thing {i}", i % 5 + 0.5m * (i % 2), 12.5m + i, new Vat.Standard(i % 4 == 0 ? 7 : 19)) { Unit = i % 3 == 0 ? InvoiceUnit.Hour : InvoiceUnit.Piece, ItemNumber = i % 2 == 0 ? $"T-{i}" : null })],
    };

    /// <summary>One with everything that can stand on an invoice, and long names.</summary>
    internal static Druk.Invoice Full { get; } = German with
    {
        Kind = InvoiceKind.Correction, Number = "KOR/2026/03/000147-B", Currency = "PLN", Delivered = new(2026, 2, 27), Period = new(new(2026, 2, 1), new(2026, 2, 28)), OrderNumber = "4500012345/2026-02-28/ZAM", ContractNumber = "UM-77/2025",
        Earlier = [new("FV/2026/02/000101", new(2026, 2, 12)), new("FV/2026/02/000102")],
        Seller = German.Seller with { Name = "Przedsiębiorstwo Produkcyjno-Usługowo-Handlowe „Drogowskaz” Spółka z ograniczoną odpowiedzialnością", TaxNumber = "27/123/45678", RegistrationNumber = "HRB 123456 B", Number = "K-900", LegalNotice = "Directors: Rosa Klein, Jan Nowak. Registered at the court of Berlin, HRB 123456 B." },
        Buyer = German.Buyer with { Name = "Donaudampfschifffahrtselektrizitätenhauptbetriebswerkbauunterbeamtengesellschaft", VatNumber = "PL1234567890", Number = "10023", Contact = new("Accounts payable", null, "a.very.long.address.of.somebody@subsidiary.council.example") },
        DeliveredTo = new(new("Industriestraße 200", "20095", "Hamburg", "DE") { SecondLine = "Gate 4, ask for the yard master", Region = "Hamburg" }, "The yard"),
        Lines =
        [
            new("Steel girder HEB 300, cut to length and drilled after drawing 17-B, revision 4, with primer", 1234567.891m, 98765.4321m, new Vat.Standard(23)) { Unit = InvoiceUnit.Kilogram, PriceFor = 1000, Gtin = "4006381333931", ItemNumber = "HEB-300", BuyerItemNumber = "ST/77", Description = "Yield strength 355 MPa. Delivered on three lorries.", Note = "Replaces position 4 of the wrong invoice", Period = new(new(2026, 2, 1), new(2026, 2, 14)) },
            new("Donaudampfschifffahrtselektrizitätenhauptbetriebswerkbauunterbeamtengesellschaftsmitgliedsausweise", -3, 12.5m, new Vat.Standard(8)) { Discounts = [new("Old stock", 2)], Surcharges = [InvoiceAdjustment.OfPercent("Small quantity", 10, 37.5m)], Unit = InvoiceUnit.Piece },
            new("Course on reading drawings", 2, 400, new Vat.Exempt("Art. 43 sec. 1 no. 29 of the VAT act")) { Unit = InvoiceUnit.Day },
            new("Design", 1, 5000, new Vat.ReverseCharge()) { Unit = InvoiceUnit.LumpSum },
            new("Book", 1, 20, new Vat.Zero()) { Unit = "NMP" },
        ],
        Discounts = [InvoiceAdjustment.OfPercent("For a long acquaintance and many orders", 1.5m, 100000) with { Vat = new Vat.Standard(23) }], Surcharges = [new("Freight", 250) { Vat = new Vat.Standard(23) }],
        Payment = new InvoicePayment.Transfer("PL61 1090 1014 0000 0712 1981 2874") { Bic = "WBKPPLPP", Holder = "Drogowskaz", Reference = "KOR/2026/03/000147-B, customer 10023" },
        Terms = "Interest is charged from the day after the invoice is due.", EarlyPayments = [new(7, 2), new(10, 1)], Paid = 1000.5m, Notes = ["This invoice corrects the quantity in line 1.", "Keep it for ten years."],
    };

    private static IEnumerable<string> Said(object? thing) => thing switch
    {
        string text => [text],
        Text text => [text.Value],
        Paragraph paragraph => paragraph.Content.SelectMany(Said),
        Heading heading => heading.Content.SelectMany(Said),
        Column column => column.Blocks.SelectMany(Said),
        Row row => row.Items.SelectMany(one => Said(one.Content)),
        Frame frame => Said(frame.Content),
        Table table => table.Header.Concat(table.Rows).SelectMany(row => row.Cells).SelectMany(cell => Said(cell.Content)),
        IReadOnlyList<Block> blocks => blocks.SelectMany(Said),
        _ => [],
    };

    /// <summary>The same invoice with something odd in it, which may be a mistake or not.</summary>
    internal static Druk.Invoice Broken(Random random, Druk.Invoice good)
    {
        string?[] texts = [null, "", " ", "a", "\u0000", "\uD800", "\uFFFF", "ż\r\nł", "]]>", "&<>\"'", new string('W', 300), "日", "#x", "DE", "12"];
        string? Any() => texts[random.Next(texts.Length)];
        return random.Next(16) switch
        {
            0 => good with { Number = Any()! },
            1 => good with { Currency = Any()! },
            2 => good with { Seller = good.Seller with { Name = Any()!, VatNumber = Any() } },
            3 => good with { Buyer = good.Buyer with { Address = new(Any()!, Any()!, Any()!, Any()!) } },
            4 => good with { Notes = [Any()!, Any()!] },
            5 => good with { Payment = new InvoicePayment.Transfer(Any()!) { Bic = Any(), Holder = Any(), Reference = Any() } },
            6 => good with { Lines = [.. good.Lines, new(Any()!, random.Next(-5, 5), random.Next(-2, 9), new Vat.Exempt(Any()!, Any()))] },
            7 => good with { Discounts = [new(Any()!, random.Next(-3, 100)) { Vat = new Vat.Standard(random.Next(-3, 120)) }] },
            8 => good with { Payment = new InvoicePayment.DirectDebit(Any()!, Any()!, Any()!) },
            9 => good with { Payment = new InvoicePayment.Card(Any()!) },
            10 => good with { Seller = good.Seller with { ElectronicAddress = new(Any()!, Any()!), Contact = new(Any(), Any(), Any()), TaxNumber = Any(), LegalNotice = Any() } },
            11 => good with { Kind = (InvoiceKind)random.Next(5), Earlier = [new(Any()!)] },
            12 => good with { Lines = [good.Lines[0] with { Unit = Any()!, Gtin = Any(), Note = Any(), Description = Any(), ItemNumber = Any() }] },
            13 => good with { DeliveredTo = new(new(Any()!, Any()!, Any()!, "DE"), Any()) },
            14 => good with { Terms = Any(), EarlyPayments = [new(random.Next(-9, 2000), random.Next(-1, 120))], Issued = DateOnly.MaxValue },
            _ => good with { Seller = null!, Buyer = random.Next(2) == 0 ? null! : good.Buyer },
        };
    }

    /// <summary>A valid invoice of any kind: rates, discounts, ways to pay and all that may be left out.</summary>
    internal static Druk.Invoice Random(Random random, FacturXProfile profile)
    {
        bool Some(double chance = 0.5) => random.NextDouble() < chance;
        decimal Money(int most) => random.Next(0, most * 100) / 100m;
        T One<T>(params T[] from) => from[random.Next(from.Length)];
        string Name() => string.Join(' ', Enumerable.Range(0, random.Next(1, 6)).Select(_ => One("Znak", "Größe", "l’été", "R&D", "<b>", "„Ustąp”", "sign", "\"quoted\"", "12 mm", "Straße")));
        DateOnly Day() => new DateOnly(2026, 1, 1).AddDays(random.Next(0, 700));
        InvoicePeriod Time() { var from = Day(); return new(from, from.AddDays(random.Next(0, 60))); }

        Vat[] rates = random.Next(5) switch
        {
            0 => [One<Vat>(new Vat.OutOfScope(), new Vat.OutOfScope("Not taxed here"))],
            1 => [One<Vat>(new Vat.ReverseCharge(), new Vat.WithinEU(), new Vat.Export())],
            2 => [new Vat.Standard(One(5.5m, 7, 8.1m, 19, 20, 23))],
            _ => [new Vat.Standard(19), new Vat.Standard(7), new Vat.Zero(), new Vat.Exempt("§ 4 Nr. 21 UStG", One(null, "VATEX-EU-132-1I")), new Vat.ReverseCharge()],
        };
        var outside = rates[0] is Vat.OutOfScope;
        bool german = profile == FacturXProfile.XRechnung, more = profile != FacturXProfile.Basic;
        InvoiceAdjustment Adjusted(bool ofLine) => (Some() || ofLine && !more ? new(Name(), Money(20)) : InvoiceAdjustment.OfPercent(Name(), random.Next(0, 5000) / 100m, Money(300))) with { Vat = ofLine ? null : One(rates) };
        InvoiceAdjustment[] Few(bool ofLine) => Some(0.7) ? [] : [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => Adjusted(ofLine))];
        InvoiceAddress Address() => new(Some(0.9) ? "Kirchplatz 1" : german ? "x" : "", "20095", One("Hamburg", "Łódź"), One("DE", "PL", "FR", "AT")) { SecondLine = Some(0.2) ? "2nd floor" : null, Region = Some(0.1) ? "North" : null };

        InvoicePeriod? whole = Some(0.3) ? Time() : null;
        return new()
        {
            Kind = One(InvoiceKind.Invoice, InvoiceKind.Invoice, InvoiceKind.Correction, InvoiceKind.CreditNote),
            Number = $"{random.Next(1, 999)}/2026",
            Issued = Day(),
            Delivered = Some() || rates[0] is Vat.WithinEU ? Day() : null,
            Period = whole,
            Currency = One("EUR", "EUR", "PLN", "CHF"),
            Seller = new(Name(), Address())
            {
                VatNumber = outside ? null : "DE 123 456 789", TaxNumber = Some(0.3) ? "27/123/45678" : null, RegistrationNumber = outside || Some(0.3) ? "HRB 12345" : null, LegalNotice = more && Some(0.2) ? "Directors: R. Klein" : null, Number = Some(0.3) ? "77" : null,
                Contact = german || more && Some(0.3) ? new("Rosa Klein", "+49 30 5550147", "rosa@signpost.example") : null, ElectronicAddress = german || Some(0.3) ? new("rosa@signpost.example") : null,
            },
            Buyer = new(Name(), Address())
            {
                VatNumber = outside ? null : One("PL1234567890", "FR12345678901"), Number = Some(0.3) ? "10023" : null, RegistrationNumber = Some(0.2) ? "552 100 554" : null,
                Contact = more && Some(0.2) ? new("Jan", null, "jan@council.example") : null, ElectronicAddress = german || Some(0.3) ? One(new ElectronicAddress("04011000-12345-34", "0204"), new("in@council.example")) : null,
            },
            DeliveredTo = rates[0] is Vat.WithinEU || Some(0.2) ? new(Address(), Some() ? "The yard" : null) : null,
            Lines =
            [
                .. Enumerable.Range(0, random.Next(1, Some(0.1) ? 60 : 8)).Select(_ => new InvoiceLine(Name(), random.Next(-300, 9000) / One(1m, 10, 100, 1000), random.Next(0, 90000) / One(1m, 100, 1000, 10000), One(rates))
                {
                    Unit = One(InvoiceUnit.One, InvoiceUnit.Piece, InvoiceUnit.Hour, InvoiceUnit.Kilogram, InvoiceUnit.KilowattHour), PriceFor = One(1m, 1, 1, 100, 0.5m), Description = more && Some(0.3) ? Name() : null, ItemNumber = more && Some(0.3) ? "A-1" : null,
                    BuyerItemNumber = more && Some(0.1) ? "B-1" : null, Gtin = Some(0.2) ? "4006381333931" : null, Note = Some(0.1) ? Name() : null, Period = Some(0.1) ? whole ?? Time() : null, Discounts = Few(true), Surcharges = Few(true),
                }),
            ],
            Discounts = Few(false),
            Surcharges = Few(false),
            BuyerReference = german || Some(0.3) ? "04011000-12345-34" : null,
            OrderNumber = Some(0.3) ? "O-1" : null,
            ContractNumber = Some(0.2) ? "C-1" : null,
            Earlier = [new("1/2026", Some() ? Day() : null)],
            Payment = random.Next(6) switch
            {
                0 => new InvoicePayment.Cash(),
                1 when more => new InvoicePayment.Card("1234"),
                2 => new InvoicePayment.DirectDebit("M-1", "DE98ZZZ09999999999", "PL61 1090 1014 0000 0712 1981 2874"),
                3 when !german => null,
                _ => new InvoicePayment.Transfer(One("DE89 3704 0044 0532 0130 00", "PL61109010140000071219812874")) { Bic = more && Some() ? "COBADEFFXXX" : null, Holder = more && Some(0.3) ? Name() : null, Reference = Some(0.3) ? "RF 1" : null },
            },
            Due = Day(),
            Terms = Some(0.2) ? "Within a fortnight\nby transfer" : null,
            EarlyPayments = Some(0.2) ? [new(14, 2), new(7, 3.5m)] : [],
            Paid = Some(0.2) ? Money(100) : 0,
            Notes = Some(0.3) ? [Name(), "Two\nlines"] : [],
        };
    }

    [Fact]
    public void Half_a_cent_goes_where_all_digits_say()
    {
        // 100000000000.004999999999999999949999 has more digits than a decimal holds.
        Assert.Equal([100_000_000_000.00m], Fine(Plain with { Lines = [new("a", 99_999_999_999.999999m, 100_000_000_000.005001m, new Vat.Standard(1)) { PriceFor = 100_000_000_000 }], Paid = 0 }).Totals.LineNets);
        Assert.Equal([-0.03m, 0.01m, -0.01m, 33.33m], Fine(Plain with
        {
            Lines =
            [
                new("a", 1, 0.005m, new Vat.Standard(19)) { Discounts = [new("b", 0.03m)] }, // -0.025 goes away from zero
                new("c", 1, 0.005m, new Vat.Standard(19)), new("d", -1, 0.005m, new Vat.Standard(19)), new("e", 1, 100, new Vat.Standard(19)) { PriceFor = 3 },
            ],
        }).Totals.LineNets);
        Assert.Contains("Lines[0]", Refused(Plain with { Lines = [new("a", 1_000_000_000_000, 1_000_000_000_000, new Vat.Standard(19))] }));
    }

    [Fact]
    public void An_early_payment_has_a_day_in_the_calendar()
    {
        var late = Plain with { Issued = new(9999, 12, 30), Due = null, Terms = "At once", EarlyPayments = [new(7, 2)] };
        Assert.Equal(["EarlyPayments[0].Days"], Refused(late));
        Fine(late with { EarlyPayments = [new(1, 2)] });
    }
}
