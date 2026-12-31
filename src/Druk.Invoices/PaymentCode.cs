using System.Globalization;
using System.Text;

namespace Druk;

/// <summary>
/// The text of the QR code for a transfer. In euros it is EPC069-12 of the European Payments Council, version 002, which Germans and Austrians know as GiroCode or Stuzza code.
/// In zlotys it is the recommendation of the Polish Bank Association for two-dimensional codes, version 1.0 of December 2013.
/// </summary>
internal static class PaymentCode
{
    private const int MostBytes = 331; // so that the code is of version 13 or smaller

    /// <summary>The text, or nothing when no such transfer is to be made.</summary>
    public static string? Of(Invoice invoice, decimal toPay) =>
        invoice.Kind == InvoiceKind.CreditNote || invoice.Payment is not InvoicePayment.Transfer transfer || toPay is < 0.01m or > 999_999_999.99m ? null
        : invoice.Currency switch { "EUR" => InEuros(invoice, transfer, toPay), "PLN" => InZlotys(invoice, transfer, toPay), _ => null };

    /// <summary>How much of the code may be lost, as the banks want it.</summary>
    public static QrCorrection Correction(string code) => code.StartsWith("BCD\n", StringComparison.Ordinal) ? QrCorrection.Medium : QrCorrection.Low;

    private static string? InZlotys(Invoice invoice, InvoicePayment.Transfer transfer, decimal toPay)
    {
        var iban = InvoiceCodes.Tight(transfer.Iban);
        if (!iban.StartsWith("PL", StringComparison.Ordinal) || iban.Length != 28) return null;
        // A company says its number for tax, ten digits, and somebody who has none leaves the place empty.
        string? Number(string? text) => Words.Clean(text) is { } number && InvoiceCodes.Tight(number).Replace("-", "") is { Length: 10 } digits && digits.All(char.IsAsciiDigit) ? digits : null;
        var seller = (invoice.Seller.VatNumber?.Trim() is ['P', 'L', .. var rest] ? Number(rest) : null) ?? (invoice.Seller.Address.Country == "PL" ? Number(invoice.Seller.TaxNumber) : null);
        var title = OnOneLine(Words.Clean(transfer.Reference) ?? invoice.Number, 140, MostBytes);
        if (title.Length > 32 || !title.All(IsKnown)) return null; // half a number finds nothing, and neither does another one
        var name = string.Join(' ', string.Concat((Words.Clean(transfer.Holder) ?? Words.Clean(invoice.Seller.Name)!).Select(ch => IsKnown(ch) ? ch : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) return null;
        return $"{seller}|PL|{iban[2..]}|{((long)(toPay * 100)).ToString("000000", CultureInfo.InvariantCulture)}|{name[..Math.Min(name.Length, 20)].TrimEnd()}|{title}|||";
    }

    /// <summary>The characters that the recommendation allows.</summary>
    private static bool IsKnown(char ch) => char.IsAsciiLetterOrDigit(ch) || " ,./\\-@#&*_ąćęłńóśźżĄĆĘŁŃÓŚŹŻ".Contains(ch);

    private static string? InEuros(Invoice invoice, InvoicePayment.Transfer transfer, decimal toPay)
    {
        // Outside the European Economic Area a transfer needs the code of the bank, and outside SEPA there is none of this kind.
        var iban = InvoiceCodes.Tight(transfer.Iban);
        if (!InvoiceCodes.IsEconomic(iban) && (!InvoiceCodes.IsSepa(iban) || Words.Clean(transfer.Bic) is null)) return null;
        if (Words.Clean(transfer.Reference) is null && Words.Clean(invoice.Number)!.Length > 140) return null; // half a number finds nothing
        var reference = OnOneLine(Words.Clean(transfer.Reference) ?? invoice.Number, 140, MostBytes);
        string Made(string name) => string.Join('\n', "BCD", "002", "1", "SCT", Words.Clean(transfer.Bic) is { } bic ? InvoiceCodes.Tight(bic) : "", name, iban, "EUR" + toPay.ToString("0.00", CultureInfo.InvariantCulture), "", "", reference);
        // The bank goes by the number of the account, so a very long name may lose its end, but what the seller finds the money by may not.
        var room = MostBytes - Encoding.UTF8.GetByteCount(Made(""));
        var holder = OnOneLine(Words.Clean(transfer.Holder) ?? invoice.Seller.Name, 70, room);
        return holder.Length == 0 ? null : Made(holder);
    }

    private static string OnOneLine(string text, int most, int bytes)
    {
        var made = new StringBuilder();
        foreach (var rune in Words.Clean(text)!.Replace('\n', ' ').EnumerateRunes())
        {
            if (made.Length + rune.Utf16SequenceLength > most || (bytes -= rune.Utf8SequenceLength) < 0) break;
            made.Append(rune);
        }
        return made.ToString();
    }
}
