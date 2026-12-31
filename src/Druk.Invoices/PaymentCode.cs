using System.Globalization;
using System.Text;

namespace Druk;

/// <summary>
/// The text of the QR code for a SEPA transfer, EPC069-12 of the European Payments Council, version 002. Germans and Austrians know it as GiroCode or Stuzza code.
/// </summary>
internal static class PaymentCode
{
    private const int MostBytes = 331; // so that the code is of version 13 or smaller

    /// <summary>The text, or nothing when no transfer in euros is to be made.</summary>
    public static string? Of(Invoice invoice, decimal toPay)
    {
        if (invoice.Kind == InvoiceKind.CreditNote || invoice.Currency != "EUR" || invoice.Payment is not InvoicePayment.Transfer transfer || toPay is < 0.01m or > 999_999_999.99m) return null;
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
