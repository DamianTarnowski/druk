using System.Numerics;

namespace Druk;

/// <summary>The arithmetic of EN 16931: sums of rounded lines, and the VAT of each rate from its sum. Only for numbers that <see cref="InvoiceCheck"/> has looked at.</summary>
internal static class Sums
{
    private const decimal Most = 1_000_000_000_000;
    private const int Parts = 1_000_000; // of a number with six decimal places

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static bool IsNumber(decimal value) => Math.Abs(value) <= Most && Math.Round(value, 6) == value;

    public static bool IsAmount(decimal value) => Math.Abs(value) <= Most && Math.Round(value, 2) == value;

    public static bool IsPercent(decimal value) => value is >= 0 and <= 1000 && Math.Round(value, 2) == value;

    /// <summary>The net of a line, or nothing when it is too large to be true.</summary>
    public static decimal? Net(InvoiceLine line)
    {
        // In whole numbers, because a product may have more digits than a decimal holds, and the last ones decide which way half a cent goes.
        var of = new BigInteger(line.PriceFor * Parts) * (Parts / 100);
        var cents = new BigInteger(line.Quantity * Parts) * new BigInteger(line.Price * Parts) + new BigInteger((line.Surcharges.Sum(one => one.Amount) - line.Discounts.Sum(one => one.Amount)) * 100) * of;
        var net = (2 * BigInteger.Abs(cents) + of) / (2 * of) * cents.Sign;
        return BigInteger.Abs(net) > new BigInteger(Most * 100) ? null : (decimal)net / 100;
    }

    public static InvoiceTotals Of(Invoice invoice, decimal[] nets, Vat? common)
    {
        var groups = new List<(Vat Vat, decimal Net)>();
        var places = new Dictionary<(string, decimal), int>();
        void Add(Vat vat, decimal net)
        {
            if (places.TryAdd((vat.Category, vat.Rate), groups.Count)) groups.Add((vat, net));
            else if (places[(vat.Category, vat.Rate)] is var at) groups[at] = (groups[at].Vat, groups[at].Net + net);
        }
        for (var i = 0; i < nets.Length; i++) Add(invoice.Lines[i].Vat, nets[i]);
        foreach (var one in invoice.Discounts) Add((one.Vat ?? common)!, -one.Amount);
        foreach (var one in invoice.Surcharges) Add((one.Vat ?? common)!, one.Amount);

        var vat = groups.Select(one => new VatTotal(one.Vat, one.Net, Round(one.Net * one.Vat.Rate / 100))).OrderByDescending(one => one.Vat.Rate).ThenBy(one => "SZEAKGO".IndexOf(one.Vat.Category[0])).ToArray();
        decimal lines = nets.Sum(), discounts = invoice.Discounts.Sum(one => one.Amount), surcharges = invoice.Surcharges.Sum(one => one.Amount), net = lines - discounts + surcharges, tax = vat.Sum(one => one.Tax);
        return new(nets, vat) { Lines = lines, Discounts = discounts, Surcharges = surcharges, Net = net, Tax = tax, Gross = net + tax, Paid = invoice.Paid, ToPay = net + tax - invoice.Paid };
    }
}
