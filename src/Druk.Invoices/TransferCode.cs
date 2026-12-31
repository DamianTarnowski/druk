using System.Globalization;
using System.Text;
using Druk.Typography;

namespace Druk;

/// <summary>
/// The text of a QR code from which the app of a bank fills in a transfer, for invoices and letters of every kind. Null means that there is no such code for what was given.
/// <code>
/// if (TransferCode.InZlotys("Zakład Znaków", "PL61 1090 1014 0000 0712 1981 2874", 123.45m, "FV 12/2026") is { } code) body.Add(new QrCode(code));
/// </code>
/// </summary>
public static class TransferCode
{
    private const int MostBytes = 331; // so that a code in euros is of version 13 or smaller

    /// <summary>
    /// A SEPA transfer: EPC069-12 of the European Payments Council, version 002, which Germans and Austrians know as GiroCode or Stuzza code. It wants the correction
    /// <see cref="QrCorrection.Medium"/>, which a <see cref="QrCode"/> has unless told otherwise.
    /// </summary>
    /// <param name="name">Whose account it is. The end of a long name may be left out: the bank goes by the number.</param>
    /// <param name="iban">The number of the account, with or without spaces.</param>
    /// <param name="amount">How much, from 0.01 to 999,999,999.99 euros.</param>
    /// <param name="reference">What the transfer is for, up to 140 characters, such as the number of the invoice.</param>
    /// <param name="bic">The code of the bank. Accounts in SEPA but outside the European Economic Area, as in Switzerland, have no code without it.</param>
    public static string? InEuros(string name, string iban, decimal amount, string reference, string? bic = null)
    {
        if (Account(iban) is not { } account || !IsAmount(amount) || Line(name) is not { } holder || Line(reference) is not { Length: <= 140 } text) return null;
        var bank = Words.Clean(bic) is { } code ? InvoiceCodes.Tight(code) : "";
        if (bank.Length > 0 && !InvoiceCodes.IsBic(bank) || !InvoiceCodes.IsEconomic(account) && (!InvoiceCodes.IsSepa(account) || bank.Length == 0)) return null;
        string Made(string name) => string.Join('\n', "BCD", "002", "1", "SCT", bank, name, account, "EUR" + amount.ToString("0.00", CultureInfo.InvariantCulture), "", "", text);
        // What the seller finds the money by stays whole, and the name gets the room that is left.
        var begun = Start(holder, 70, MostBytes - Encoding.UTF8.GetByteCount(Made("")));
        return begun.Length == 0 ? null : Made(begun);
    }

    /// <summary>
    /// A transfer in zlotys to a Polish account: the recommendation of the Polish Bank Association for two-dimensional codes, version 1.0 of December 2013. It asks for the
    /// correction <see cref="QrCorrection.Low"/> and a side of at least 1.8 cm.
    /// </summary>
    /// <param name="name">Whose account it is. The code has room for 20 characters, so the end of a long name is left out, and so are characters that the recommendation does not know.</param>
    /// <param name="iban">The number of the account, with or without spaces and with or without PL in front.</param>
    /// <param name="amount">How much, from 0.01 to 999,999,999.99 zlotys.</param>
    /// <param name="title">
    /// What the transfer is for: up to 32 Latin or Polish letters, digits, spaces and <c>, . / \ - @ # &amp; * _</c>. There is no code for a longer one, because nobody finds a payment by half
    /// a number.
    /// </param>
    /// <param name="taxNumber">The NIP of a company, ten digits. Somebody who has none leaves it out.</param>
    public static string? InZlotys(string name, string iban, decimal amount, string title, string? taxNumber = null)
    {
        ArgumentNullException.ThrowIfNull(iban);
        var digits = InvoiceCodes.Tight(iban);
        if (Account(digits.Length == 26 && digits.All(char.IsAsciiDigit) ? "PL" + digits : iban) is not { Length: 28 } account || !account.StartsWith("PL", StringComparison.Ordinal)) return null;
        if (!IsAmount(amount) || Line(title) is not { Length: <= 32 } text || !text.All(IsKnown) || Line(name) is not { } holder) return null;
        var known = string.Join(' ', string.Concat(holder.Select(ch => IsKnown(ch) ? ch : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var company = "";
        if (Words.Clean(taxNumber) is { } number)
        {
            company = InvoiceCodes.Tight(number).Replace("-", "");
            if (company.StartsWith("PL", StringComparison.Ordinal)) company = company[2..];
            if (company.Length != 10 || !company.All(char.IsAsciiDigit)) return null;
        }
        return known.Length == 0 ? null : $"{company}|PL|{account[2..]}|{((long)(amount * 100)).ToString("000000", CultureInfo.InvariantCulture)}|{Start(known, 20, 40).TrimEnd()}|{text}|||";
    }

    /// <summary>The code for what is to pay of an invoice, or nothing when no transfer is to be made.</summary>
    internal static string? Of(Invoice invoice, decimal toPay)
    {
        if (invoice.Payment is not InvoicePayment.Transfer transfer) return null;
        if (invoice.Kind == InvoiceKind.CreditNote) toPay = -toPay; // what is above zero there goes to the buyer
        var seller = invoice.Seller;
        var (name, reference) = (Words.Clean(transfer.Holder) ?? seller.Name, Words.Clean(transfer.Reference) ?? invoice.Number);
        // Only a Polish company has a NIP: ten digits after PL, or alone when it says that it is one.
        string? Company(string? number) => Words.Clean(number) is { } text && InvoiceCodes.Tight(text).Replace("-", "") is { Length: 10 } digits && digits.All(char.IsAsciiDigit) ? digits : null;
        return invoice.Currency switch
        {
            "EUR" => InEuros(name, transfer.Iban, toPay, reference, transfer.Bic),
            "PLN" => InZlotys(name, transfer.Iban, toPay, reference, (seller.VatNumber?.Trim() is ['P', 'L', .. var rest] ? Company(rest) : null) ?? (seller.Address.Country == "PL" ? Company(seller.TaxNumber) : null)),
            _ => null,
        };
    }

    /// <summary>How much of the code may be lost, as the banks want it.</summary>
    internal static QrCorrection Correction(string code) => code.StartsWith("BCD\n", StringComparison.Ordinal) ? QrCorrection.Medium : QrCorrection.Low;

    private static string? Account(string iban)
    {
        ArgumentNullException.ThrowIfNull(iban);
        var tight = InvoiceCodes.Tight(iban);
        return InvoiceCodes.IsIban(tight) ? tight : null;
    }

    private static bool IsAmount(decimal amount) => amount is >= 0.01m and <= 999_999_999.99m && decimal.Round(amount, 2) == amount;

    /// <summary>The characters that the Polish recommendation allows.</summary>
    private static bool IsKnown(char ch) => char.IsAsciiLetterOrDigit(ch) || " ,./\\-@#&*_ąćęłńóśźżĄĆĘŁŃÓŚŹŻ".Contains(ch);

    private static string? Line(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Words.Forbidden(text) < 0 ? Words.Clean(Accents.Compose(text))?.Replace('\n', ' ') : null;
    }

    private static string Start(string text, int most, int bytes)
    {
        var made = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (made.Length + rune.Utf16SequenceLength > most || (bytes -= rune.Utf8SequenceLength) < 0) break;
            made.Append(rune);
        }
        return made.ToString();
    }
}
