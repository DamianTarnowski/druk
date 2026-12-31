namespace Druk;

internal sealed partial class InvoiceSheet
{
    private static readonly decimal[][] Rates = [[23, 22], [8, 7], [5], [4, 3]];

    /// <summary>The rate behind a sum: the one that the lines have, or else the one that the VAT was counted with. The schema has one field for 23% and 22%.</summary>
    private string RateOf(KsefVat sum) => sum.Kind switch
    {
        <= KsefVatKind.Taxi => string.Join(" / ", Likely(Rates[(int)sum.Kind], sum).Select(rate => $"{rate:0}%")) + (sum.Kind == KsefVatKind.Taxi ? $" {Say("ryczałt dla taksówek", "flat rate for taxis")}" : ""),
        KsefVatKind.OneStopShop => Say("procedura OSS", "One Stop Shop"),
        KsefVatKind.Zero => "0%",
        KsefVatKind.ZeroWithinEU => Say("0% WDT", "0% intra-EU"),
        KsefVatKind.ZeroExport => Say("0% eksport", "0% export"),
        KsefVatKind.Exempt => Say("zwolnione", "exempt"),
        KsefVatKind.OutsidePoland => Say("poza terytorium kraju", "outside Poland"),
        KsefVatKind.ServicesWithinEU => Say("usługi z art. 100 ust. 1 pkt 4", "services, Art. 100(1)(4)"),
        KsefVatKind.ReverseCharge => Say("odwrotne obciążenie", "reverse charge"),
        _ => Say("procedura marży", "margin scheme"),
    };

    private decimal[] Likely(decimal[] rates, KsefVat sum)
    {
        if (rates.Length == 1) return rates;
        var used = rates.Where(rate => _invoice.Lines.Concat(_invoice.Order).Any(line => line.Rate == rate.ToString("0", System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        if (used.Length == 1) return used;
        if (sum.Net == 0 || sum.Tax is not { } tax) return rates;
        // Not divided by the net amount, because that may be very small.
        return rates.Where(rate => Math.Abs(sum.Net * rate - tax * 100) < 0.4m * Math.Abs(sum.Net)).ToArray() is { Length: 1 } one ? one : rates;
    }

    /// <summary>The sums for every rate on the left, and the amount on the right.</summary>
    private Row Sums(Node fa)
    {
        var currency = _invoice.Currency;
        var zlotys = _invoice.Vat.Any(one => one.TaxInZloty is not null);
        var rows = new List<TableRow>();
        foreach (var one in _invoice.Vat)
        {
            var (net, tax, zloty) = InvoiceReader.SumNames[(int)one.Kind];
            Take(fa, net);
            if (tax is not null && one.Tax is not null) Take(fa, tax);
            if (zloty is not null && one.TaxInZloty is not null) Take(fa, zloty);
            // Under the margin scheme the amount has the VAT in it, and nobody is told how much.
            rows.Add(new(RateOf(one), one.Kind == KsefVatKind.Margin && !zlotys ? "–" : Written(one.Net), one.Tax is { } vat ? Written(vat) : "–", zlotys ? one.TaxInZloty is { } foreign ? Written(foreign) : "–" : Written(one.Net + (one.Tax ?? 0))));
        }
        if (rows.Count > 1)
            rows.Add(new(Say("Razem", "Total"), Written(zlotys ? _invoice.Net : _invoice.Vat.Sum(one => one.Kind == KsefVatKind.Margin ? 0 : one.Net)), Written(_invoice.Tax), Written(zlotys ? _invoice.Vat.Sum(one => one.TaxInZloty ?? 0) : _invoice.Net + _invoice.Tax)) { Style = TextStyle.Strong, LineAbove = new(0.5, Thin), KeepWithPrevious = true });
        TableColumn amount = new(Width.Auto, Align.Right) { Style = new() { Unbroken = true } };
        Block left = rows.Count == 0 ? new Spacer(0) : new Table(Width.Share(), amount, amount, amount)
        {
            Header = [new(IsCorrection ? Head("Stawka (różnica)", "Rate (difference)") : Head("Stawka VAT", "VAT rate"), Head("Netto", "Net"), Head("VAT", "VAT"), zlotys ? Head("VAT, zł", "VAT, PLN") : Head("Brutto", "Gross"))],
            HeaderStyle = new() { Bold = true }, HeaderLine = new(0.5, Thin), Style = new() { Size = 8 }, Padding = new(4, 2.5), Rows = rows,
        };

        if (_notes.Count > 0)
        {
            var notes = new Paragraph(string.Join(" · ", _notes.Select(note => $"{note.Code.Replace(' ', Nbsp)}{Nbsp}– {note.Meaning}"))) { Style = Fine };
            left = rows.Count == 0 ? notes : new Column(left, notes) { Gap = 5 };
        }

        var sums = new List<TableRow>();
        void Tell(string label, string? value)
        {
            if (value is not null) sums.Add(new(label, Written(value, 2)));
        }
        Tell(_invoice.Kind == KsefInvoiceKind.SettlementCorrection ? Say("Pozostało do zapłaty przed korektą", "Left to pay before the correction") : Say("Kwota zapłaty przed korektą", "Payment before the correction"), Take(fa, "P_15ZK"));
        if (Take(fa, "KursWalutyZK") is { } rate) sums.Add(new(Say("Kurs waluty przed korektą", "Exchange rate before the correction"), Written(rate, 0)));

        Take(fa, "P_15");
        var paid = In(fa, "Platnosc");
        var settled = In(fa, "Rozliczenie");
        var due = Take(settled, "DoZaplaty");
        var over = due is null ? Take(settled, "DoRozliczenia") : null;
        var charges = Charges(settled, "Obciazenia", "SumaObciazen", Say("Suma obciążeń", "Sum of the charges"), Say("Obciążenie", "Charge"));
        var deductions = Charges(settled, "Odliczenia", "SumaOdliczen", Say("Suma odliczeń", "Sum of the deductions"), Say("Odliczenie", "Deduction"), true);
        var isPaid = Marked(paid, "Zaplacono");
        var paidOn = Take(paid, "DataZaplaty") is { } day ? Day(day) : null;
        var name = _invoice.Kind switch
        {
            KsefInvoiceKind.Advance => Say("Otrzymana zapłata", "Payment received"),
            KsefInvoiceKind.Settlement => Say("Pozostało do zapłaty", "Left to pay"),
            _ when IsCorrection => Say("Kwota korekty", "Amount of the correction"),
            _ => Say("Kwota należności ogółem", "Total amount"),
        };
        var total = _invoice.Total;
        if (due is not null || over is not null || charges.Count + deductions.Count > 0)
        {
            if (due is not null || over is not null) sums.Add(new(name, Written(total)));
            sums.AddRange(charges);
            sums.AddRange(deductions);
        }
        if (due is not null) (name, total) = (Say("Do zapłaty", "To pay"), _invoice.ToPay);
        else if (over is not null) (name, total) = (Say("Nadpłata do rozliczenia lub zwrotu", "Overpaid, to be settled or returned"), -_invoice.ToPay);

        var words = new List<Block> { new Paragraph(name) { Style = TextStyle.Strong } };
        if (isPaid) words.Add(new Paragraph(paidOn is null ? Say("Zapłacono", "Paid") : $"{Say("Zapłacono", "Paid")} {paidOn}") { Style = Quiet });
        else if (paidOn is not null) words.Add(new Paragraph($"{Say("Data zapłaty", "Day of payment")} {paidOn}") { Style = Quiet });
        else if (!_invoice.Paid && _invoice.Due.Count == 1) words.Add(new Paragraph($"{Say("Termin", "Due")} {Day(_invoice.Due[0])}") { Style = Quiet });
        _payment = paid;
        var highlight = new Frame(new Row(new Column(words), new RowItem(new Paragraph(new Text(Money(total, currency), new() { Unbroken = true })) { Align = Align.Right, Style = new() { Size = 14, Bold = true, Colour = Look.Accent } }, Width.Auto)) { Gap = 8, Align = VerticalAlign.Middle })
        { Id = "ksef-total", Background = Pale, LeftBar = new(3, Look.Accent), Padding = new(8, 7) };
        // What is to be paid stands below what leads to it. When the file does not say how much that is, the charges and deductions follow the amount they are not in.
        var table = new Table(Width.Share(), amount) { Rows = sums, Padding = new(8, 2.5) };
        Block right = sums.Count == 0 ? highlight : new Column(due is null && over is null && charges.Count + deductions.Count > 0 ? [highlight, table] : [table, highlight]) { Gap = 4 };
        return new(new RowItem(left, Width.Share(1.1)), new RowItem(right, Width.Share())) { Id = "ksef-sums", Gap = 24, KeepTogether = true, LinesBefore = 2 };
    }

    private Node? _payment;

    private List<TableRow> Charges(Node? settled, string name, string sumName, string sumLabel, string label, bool less = false)
    {
        var rows = new List<TableRow>();
        var sum = Take(settled, sumName);
        string Signed(string amount) => Written(!less || Values.Try(amount) is not { } number || number == 0 ? amount : number < 0 ? amount[1..] : "-" + amount.TrimStart('+'), 2);
        var all = All(settled, name).Select(one => (Amount: Take(one, "Kwota"), Reason: Take(one, "Powod"))).ToArray();
        foreach (var (amount, reason) in all) rows.Add(new($"{label}{(reason is null ? "" : $": {reason}")}", amount is null ? "" : Signed(amount)));
        if (sum is not null && (all.Length != 1 || Written(sum, 2) != Written(all[0].Amount ?? "", 2))) rows.Add(new(sumLabel, Signed(sum)));
        return rows;
    }

    /// <summary>A small section of labels and values, or of lines of text.</summary>
    private sealed record Part(string Title, List<TableRow> Facts, List<Block> Lines)
    {
        public bool IsEmpty => Facts.Count + Lines.Count == 0;

        /// <summary>About how many lines it takes, to put sections side by side that are equally high.</summary>
        public int Size { get; } = 2 + Lines.Count + Facts.Sum(fact => High(fact.Cells[1].Content));

        private static int High(Block? block) => block switch { Column column => column.Blocks.Sum(High), Paragraph { Content: [Text text, ..] } => 1 + text.Value.Count(ch => ch == '\n'), _ => 1 };
    }

    /// <summary>Small sections in two columns, each where there is more room, and large ones across the page. A row moves to the next page as a whole, so it is never high.</summary>
    private void Side(List<Block> body, IReadOnlyList<Part> parts)
    {
        const int Most = 22, Stacked = 26;
        Column Set(Part part) => new([Section(part.Title), .. part.Lines, .. part.Facts.Count > 0 ? new Block[] { Facts(part.Facts) } : []]) { Gap = 3 };
        List<Block> left = [], right = [];
        int lefts = 0, rights = 0;
        void End()
        {
            if (right.Count > 0) body.Add(new Row(new Column(left) { Gap = 12 }, new Column(right) { Gap = 12 }) { Gap = 24 });
            else body.AddRange(left);
            (left, right, lefts, rights) = ([], [], 0, 0);
        }
        foreach (var part in parts)
        {
            if (part.IsEmpty) continue;
            if (part.Size > Most || Math.Min(lefts, rights) is > 0 and var above && above + part.Size > Stacked) End();
            if (part.Size > Most) body.Add(Set(part));
            else if (lefts <= rights)
            {
                left.Add(Set(part));
                lefts += part.Size;
            }
            else
            {
                right.Add(Set(part));
                rights += part.Size;
            }
        }
        End();
    }

    private Part Payment(Node fa)
    {
        var (pay, facts, currency) = (_payment, new List<TableRow>(), _invoice.Currency);
        var title = Say("Płatność", "Payment");
        if (Take(pay, "ZnacznikZaplatyCzesciowej") is { } mark)
            Fact(facts, Say("Zapłacono", "Paid"), mark switch { "1" => Say("w części", "in part"), "2" => Say("w całości, w częściach", "in full, in parts"), _ => mark });
        foreach (var one in All(pay, "ZaplataCzesciowa"))
        {
            var how = new[] { Take(one, "DataZaplatyCzesciowej") is { } day ? Day(day) : null, Take(one, "KwotaZaplatyCzesciowej") is { } amount ? Money(amount, currency) : null, Means(one) };
            Fact(facts, Say("Zapłata częściowa", "Part payment"), string.Join(" · ", how.OfType<string>()));
        }
        foreach (var one in All(pay, "TerminPlatnosci"))
        {
            var day = Take(one, "Termin") is { } term ? Day(term) : null;
            var words = Take(one, "TerminOpis"); // in FA(2) it is text
            if (words is null && In(one, "TerminOpis") is { } said)
            {
                var (count, unit, from) = (Take(said, "Ilosc"), Take(said, "Jednostka"), Take(said, "ZdarzeniePoczatkowe"));
                words = string.Join(", ", new[] { count is null && unit is null ? null : string.Join(' ', new[] { count, unit }.OfType<string>()), from is null ? null : $"{Say("od", "from")}: {from}" }.OfType<string>());
            }
            Fact(facts, Say("Termin płatności", "Due"), string.Join(", ", new[] { day, words is "" ? null : words }.OfType<string>()));
        }
        Fact(facts, Say("Forma płatności", "Means of payment"), Means(pay));
        foreach (var (name, label) in new[] { ("RachunekBankowy", Say("Rachunek", "Account")), ("RachunekBankowyFaktora", Say("Rachunek faktora", "Account of the factor")) })
            foreach (var one in All(pay, name))
            {
                List<Block> lines = [];
                if (Take(one, "NrRB") is { } number) lines.Add(new Paragraph(new Text(Spaced(number), new() { Bold = true, Unbroken = true })));
                if (Take(one, "NazwaBanku") is { } bank) lines.Add(new Paragraph(bank));
                if (Take(one, "SWIFT") is { } swift) lines.Add(new Paragraph($"SWIFT{Nbsp}{swift}"));
                if (Take(one, "OpisRachunku") is { } about) lines.Add(new Paragraph(about) { Style = Quiet });
                if (Coded(one, "RachunekWlasnyBanku", KsefCodes.BankAccount) is { } own) lines.Add(new Paragraph(own) { Style = Quiet });
                Fact(facts, label, new Column(lines) { Gap = 1 });
            }
        if (In(pay, "Skonto") is { } early) Fact(facts, Say("Skonto", "Early payment discount"), string.Join(" – ", new[] { Take(early, "WysokoscSkonta"), Take(early, "WarunkiSkonta") }.OfType<string>()));
        if (Take(pay, "LinkDoPlatnosci") is { } link) Fact(facts, Say("Link do płatności", "Link for payment"), Linked(link));
        Fact(facts, Say("ID płatności KSeF", "KSeF payment ID"), Take(pay, "IPKSeF"));
        return new(title, facts, []);
    }

    private static Paragraph Linked(string address, TextStyle? style = null, string before = "") => new(before, Link.IsAddress(address) ? new Link(address) : new Text(address)) { Style = style };

    private string? Means(Node? at)
    {
        var known = Coded(at, "FormaPlatnosci", KsefCodes.Payment);
        Pass(at, "PlatnoscInna", with: "OpisPlatnosci");
        var other = Take(at, "OpisPlatnosci");
        return known is null ? other : other is null ? known : $"{known}, {other}";
    }

    /// <summary>The number of an account in groups of four from the right, so that the two check digits of a Polish one stand first, and an IBAN keeps its country.</summary>
    private static string Spaced(string number)
    {
        if (!number.All(char.IsAsciiLetterOrDigit) || number.Length < 15) return number;
        var first = char.IsAsciiLetter(number[0]) ? 4 : number.Length == 26 ? 2 : 4;
        return number[..first] + Nbsp + string.Join(Nbsp, number[first..].Chunk(4).Select(group => new string(group)));
    }
}
