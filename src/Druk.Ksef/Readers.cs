using System.Globalization;

namespace Druk;

/// <summary>Takes values out of the tree and remembers the first that is missing or wrong.</summary>
internal sealed class Values
{
    private const NumberStyles Plain = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
    private const decimal Most = 1_000_000_000_000_000_000; // the schema allows 16 digits before the point; with it no sum of a file is too large for a decimal

    public KsefResult.Rejected? Wrong { get; private set; }

    public void Missing(string where) => Wrong ??= new(KsefRejection.Missing, "Something is missing without which this is no invoice or receipt.") { Where = where };

    public void Bad(string where, string? value, string wanted) =>
        Wrong ??= new(KsefRejection.WrongValue, $"'{(value is { Length: > 60 } ? value[..60] + "…" : value)}' is no {wanted}.") { Where = where };

    public string Need(Node? at, string name, string where)
    {
        if (at?.Say(name) is { } said) return said;
        Missing(where.Length == 0 ? name : $"{where}/{name}");
        return "";
    }

    public decimal? Number(Node at, string name, Func<string> where)
    {
        if (name.Length == 0 || at.Say(name) is not { } said) return null;
        if (Try(said) is { } number) return number;
        Bad($"{where()}/{name}", said, "number");
        return null;
    }

    public static decimal? Try(string text) => decimal.TryParse(text, Plain, CultureInfo.InvariantCulture, out var number) && Math.Abs(number) < Most ? number : null;

    public DateOnly? Day(Node? at, string name, Func<string> where)
    {
        if (at?.Say(name) is not { } said) return null;
        if (Try(said, out var day, out _)) return day;
        Bad($"{where()}/{name}", said, "day");
        return null;
    }

    /// <summary>A day as XML writes it, which may have an offset from UTC behind it.</summary>
    public static bool Try(string text, out DateOnly day, out string offset)
    {
        offset = text.Length > 10 ? text[10..] : "";
        day = default;
        return text.Length >= 10 && IsOffset(offset) && DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    public static bool IsOffset(string text) => text is "" or "Z" || text is ['+' or '-', '0', >= '0' and <= '9', ':', >= '0' and <= '5', >= '0' and <= '9'] or ['+' or '-', '1', >= '0' and <= '3', ':', >= '0' and <= '5', >= '0' and <= '9'] or ['+' or '-', '1', '4', ':', '0', '0'];

    public DateTimeOffset Time(Node at, string name, Func<string> where)
    {
        if (at.Say(name) is not { } said) Missing($"{where()}/{name}");
        else if (DateTimeOffset.TryParseExact(Tenths(said), "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) return time;
        else Bad($"{where()}/{name}", said, "time");
        return default;
    }

    /// <summary>With no more than the seven digits after the point that a time can hold here. XML allows any number.</summary>
    private static string Tenths(string time)
    {
        var first = time.IndexOf('.') + 1;
        var end = first;
        while (first > 0 && end < time.Length && char.IsAsciiDigit(time[end])) end++;
        return end - first > 7 ? time.Remove(first + 7, end - first - 7) : time;
    }
}

/// <summary>The most important values of a structured invoice as plain records.</summary>
internal static class InvoiceReader
{
    private static readonly (string Net, string? Tax, string? Zloty)[] Sums =
    [
        ("P_13_1", "P_14_1", "P_14_1W"), ("P_13_2", "P_14_2", "P_14_2W"), ("P_13_3", "P_14_3", "P_14_3W"), ("P_13_4", "P_14_4", "P_14_4W"), ("P_13_5", "P_14_5", null), ("P_13_6_1", null, null), ("P_13_6_2", null, null),
        ("P_13_6_3", null, null), ("P_13_7", null, null), ("P_13_8", null, null), ("P_13_9", null, null), ("P_13_10", null, null), ("P_13_11", null, null),
    ];

    /// <summary>The names of the sums, in the order of <see cref="KsefVatKind"/>.</summary>
    public static ReadOnlySpan<(string Net, string? Tax, string? Zloty)> SumNames => Sums;

    public static KsefResult Read(Node root, int count, string schema, byte[] xml)
    {
        var values = new Values();
        var fa = root["Fa"];
        if (fa is null) values.Missing("Fa");
        fa ??= new("Fa", 0);

        List<KsefParty> others = [.. root.All("Podmiot3").Select((node, i) => Party(values, node, Role(node), $"Podmiot3[{i + 1}]"))];
        if (root["PodmiotUpowazniony"] is { } entitled)
            others.Add(Party(values, entitled, entitled.Say("RolaPU") switch { "1" => KsefRole.EnforcementAuthority, "2" => KsefRole.Bailiff, "3" => KsefRole.TaxRepresentative, _ => KsefRole.Other }, "PodmiotUpowazniony"));

        var kind = values.Need(fa, "RodzajFaktury", "Fa");
        var pay = fa["Platnosc"];
        var settled = fa["Rozliczenie"];
        var total = Amount(values, fa, "P_15");
        if (fa.Say("P_15") is null) values.Missing("Fa/P_15");
        var vat = new List<KsefVat>();
        for (var i = 0; i < Sums.Length; i++)
        {
            var (net, tax, zloty) = Sums[i];
            if (Amount(values, fa, net) is { } sum) vat.Add(new((KsefVatKind)i, sum, tax is null ? null : Amount(values, fa, tax), zloty is null ? null : Amount(values, fa, zloty)));
        }
        var invoice = new KsefInvoice
        {
            Kind = kind switch
            {
                "VAT" => KsefInvoiceKind.Basic, "KOR" => KsefInvoiceKind.Correction, "ZAL" => KsefInvoiceKind.Advance, "ROZ" => KsefInvoiceKind.Settlement, "UPR" => KsefInvoiceKind.Simplified,
                "KOR_ZAL" => KsefInvoiceKind.AdvanceCorrection, "KOR_ROZ" => KsefInvoiceKind.SettlementCorrection, _ => (KsefInvoiceKind)(-1),
            },
            Number = values.Need(fa, "P_2", "Fa"),
            Currency = values.Need(fa, "KodWaluty", "Fa"),
            Issued = values.Need(fa, "P_1", "Fa").Length > 0 ? values.Day(fa, "P_1", () => "Fa") ?? default : default,
            Delivered = values.Day(fa, "P_6", () => "Fa"),
            PeriodFrom = values.Day(fa["OkresFa"], "P_6_Od", () => "Fa/OkresFa"),
            PeriodTo = values.Day(fa["OkresFa"], "P_6_Do", () => "Fa/OkresFa"),
            Seller = Party(values, root["Podmiot1"], KsefRole.Seller, "Podmiot1"),
            Buyer = Party(values, root["Podmiot2"], KsefRole.Buyer, "Podmiot2"),
            Others = Fixed<KsefParty>.Of(others),
            Vat = Fixed<KsefVat>.Of(vat),
            Total = total ?? 0,
            ToPay = settled is null ? total ?? 0 : values.Number(settled, "DoZaplaty", () => "Fa/Rozliczenie") ?? -values.Number(settled, "DoRozliczenia", () => "Fa/Rozliczenie") ?? total ?? 0,
            IsPaid = pay?.Say("Zaplacono") == "1" || pay?.Say("ZnacznikZaplatyCzesciowej") == "2",
            Due = pay is null ? Fixed<DateOnly>.Empty : Fixed<DateOnly>.Of([.. pay.All("TerminPlatnosci").Select((one, i) => values.Day(one, "Termin", () => $"Fa/Platnosc/TerminPlatnosci[{i + 1}]")).OfType<DateOnly>()]),
            Accounts = pay is null ? Fixed<KsefAccount>.Empty : Fixed<KsefAccount>.Of([.. Accounts(values, pay, "RachunekBankowyFaktora"), .. Accounts(values, pay, "RachunekBankowy")]),
            SplitPayment = fa["Adnotacje"]?.Say("P_18A") == "1",
            Lines = Fixed<KsefLine>.Of([.. fa.All("FaWiersz").Select((line, i) => Line(values, line, LineNames.Invoice, () => $"Fa/FaWiersz[{i + 1}]"))]),
            Order = fa["Zamowienie"] is { } order ? Fixed<KsefLine>.Of([.. order.All("ZamowienieWiersz").Select((line, i) => Line(values, line, LineNames.Order, () => $"Fa/Zamowienie/ZamowienieWiersz[{i + 1}]"))]) : Fixed<KsefLine>.Empty,
            Corrects = Fixed<KsefReference>.Of([.. fa.All("DaneFaKorygowanej").Select((one, i) =>
            {
                var where = $"Fa/DaneFaKorygowanej[{i + 1}]";
                return new KsefReference(values.Need(one, "NrFaKorygowanej", where), values.Need(one, "DataWystFaKorygowanej", where).Length > 0 ? values.Day(one, "DataWystFaKorygowanej", () => where) ?? default : default, one.Say("NrKSeFFaKorygowanej"));
            })]),
            CorrectionReason = fa.Say("PrzyczynaKorekty"),
        };
        if (kind.Length > 0 && (int)invoice.Kind < 0) values.Bad("Fa/RodzajFaktury", kind, "kind of invoice");
        if (invoice.Currency is not [>= 'A' and <= 'Z', >= 'A' and <= 'Z', >= 'A' and <= 'Z']) values.Bad("Fa/KodWaluty", invoice.Currency, "currency");
        // It goes into the link of the QR code, so it has to be a number and nothing else.
        if (invoice.Seller.Nip is not { Length: 10 } nip || !nip.All(char.IsAsciiDigit)) values.Bad("Podmiot1/DaneIdentyfikacyjne/NIP", invoice.Seller.Nip, "tax number of ten digits");
        return values.Wrong ?? (KsefResult)new KsefResult.Done(root, count, schema, xml) { Invoice = invoice };
    }

    private static decimal? Amount(Values values, Node fa, string name) => values.Number(fa, name, () => "Fa");

    private static KsefRole Role(Node party) => party.Say("Rola") is { Length: 1 or 2 } said && said[0] != '0' && int.TryParse(said, NumberStyles.None, CultureInfo.InvariantCulture, out var role) && role is >= 1 and <= 11
        ? KsefRole.Factor + role - 1
        : KsefRole.Other;

    private static KsefParty Party(Values values, Node? party, KsefRole role, string where)
    {
        if (party is null) values.Missing(where);
        if (party?["DaneIdentyfikacyjne"] is not { } about)
        {
            values.Missing($"{where}/DaneIdentyfikacyjne");
            return new();
        }
        if (role == KsefRole.Seller) values.Need(about, "NIP", $"{where}/DaneIdentyfikacyjne");
        var address = party["Adres"];
        return new()
        {
            Role = role,
            OtherRole = party.Say("OpisRoli"),
            Nip = about.Say("NIP"),
            OtherNumber = about.Say("NrVatUE") is { } number ? about.Say("KodUE") + number : about.Say("NrID") ?? about.Say("IDWew"),
            Name = about.Say("Nazwa"),
            Address = string.Join('\n', new[] { address?.Say("AdresL1"), address?.Say("AdresL2") }.OfType<string>()) is { Length: > 0 } lines ? lines : null,
            Country = address?.Say("KodKraju"),
            Email = First(party, "Email") ?? First(party, "EmailPU"),
            Phone = First(party, "Telefon") ?? First(party, "TelefonPU"),
        };
    }

    private static string? First(Node party, string name) => party.All("DaneKontaktowe").Select(one => one.Say(name)).OfType<string>().FirstOrDefault();

    private static IEnumerable<KsefAccount> Accounts(Values values, Node pay, string name) => pay.All(name).Select((one, i) =>
        new KsefAccount(values.Need(one, "NrRB", $"Fa/Platnosc/{name}[{i + 1}]"), one.Say("NazwaBanku"), one.Say("SWIFT"), name == "RachunekBankowyFaktora"));

    private static KsefLine Line(Values values, Node line, LineNames names, Func<string> where)
    {
        var said = line.Say(names.Number);
        if (!long.TryParse(said, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            if (said is null) values.Missing($"{where()}/{names.Number}");
            else values.Bad($"{where()}/{names.Number}", said, "number of a line");
        return new()
        {
            Number = number, Before = line.Say(names.Before) == "1", Name = line.Say(names.Name), ItemNumber = line.Say(names.Item), Gtin = line.Say(names.Gtin), Unit = line.Say(names.Unit), Rate = line.Say(names.Rate),
            Quantity = values.Number(line, names.Quantity, where), NetPrice = values.Number(line, names.NetPrice, where), GrossPrice = values.Number(line, names.GrossPrice, where), Discount = values.Number(line, names.Discount, where),
            Net = values.Number(line, names.Net, where), Tax = values.Number(line, names.Tax, where), Gross = values.Number(line, names.Gross, where),
        };
    }
}

/// <summary>What the parts of a line are called. A line of an order has the same as one of an invoice, under other names, and some it does not have.</summary>
internal sealed record LineNames(string Number, string Id, string Day, string Name, string Item, string Gtin, string Pkwiu, string Cn, string Pkob, string Unit, string Quantity, string NetPrice, string GrossPrice,
    string Discount, string Net, string Tax, string Gross, string Rate, string ForeignRate, string Annex15, string Excise, string Gtu, string Procedure, string Exchange, string Before)
{
    public static LineNames Invoice { get; } = new("NrWierszaFa", "UU_ID", "P_6A", "P_7", "Indeks", "GTIN", "PKWiU", "CN", "PKOB", "P_8A", "P_8B", "P_9A", "P_9B", "P_10", "P_11", "P_11Vat", "P_11A", "P_12", "P_12_XII",
        "P_12_Zal_15", "KwotaAkcyzy", "GTU", "Procedura", "KursWaluty", "StanPrzed");

    public static LineNames Order { get; } = new("NrWierszaZam", "UU_IDZ", "", "P_7Z", "IndeksZ", "GTINZ", "PKWiUZ", "CNZ", "PKOBZ", "P_8AZ", "P_8BZ", "P_9AZ", "", "", "P_11NettoZ", "P_11VatZ", "", "P_12Z", "P_12Z_XII",
        "P_12Z_Zal_15", "KwotaAkcyzyZ", "GTUZ", "ProceduraZ", "", "StanPrzedZ");
}

/// <summary>The most important values of a receipt as plain records.</summary>
internal static class ReceiptReader
{
    public static KsefResult Read(Node root, int count, string schema, byte[] xml)
    {
        var values = new Values();
        var receipt = new KsefReceipt
        {
            Session = values.Need(root, "NumerReferencyjnySesji", ""),
            Invoices = Fixed<KsefReceived>.Of([.. root.All("Dokument").Select((one, i) =>
            {
                var where = $"Dokument[{i + 1}]";
                return new KsefReceived(values.Need(one, "NumerKSeFDokumentu", where), values.Need(one, "NumerFaktury", where), values.Need(one, "NipSprzedawcy", where),
                    values.Need(one, "DataWystawieniaFaktury", where).Length > 0 ? values.Day(one, "DataWystawieniaFaktury", () => where) ?? default : default,
                    values.Time(one, "DataPrzeslaniaDokumentu", () => where), values.Time(one, "DataNadaniaNumeruKSeF", () => where), values.Need(one, "SkrotDokumentu", where));
            })]),
        };
        if (receipt.Invoices.Count == 0) values.Missing("Dokument");
        return values.Wrong ?? (KsefResult)new KsefResult.Done(root, count, schema, xml) { Receipt = receipt };
    }
}
