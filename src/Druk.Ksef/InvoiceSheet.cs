namespace Druk;

/// <summary>Sets a structured invoice, FA(3) or FA(2).</summary>
internal sealed partial class InvoiceSheet(KsefResult.Done done, KsefLook look) : Sheet(done, look)
{
    private readonly KsefInvoice _invoice = done.Invoice!;

    /// <summary>What the lines and sums use that needs a word of explanation, in the order of its first use.</summary>
    private readonly List<(string Code, string Meaning)> _notes = [];

    protected override string Number => _invoice.Number;

    protected override string? Author => _invoice.Seller.Name;

    protected override string Title => _invoice.Kind switch
    {
        KsefInvoiceKind.Correction => Say("Faktura korygująca", "Corrective invoice"),
        KsefInvoiceKind.Advance => Say("Faktura zaliczkowa", "Advance payment invoice"),
        KsefInvoiceKind.Settlement => Say("Faktura rozliczeniowa", "Settlement invoice"),
        KsefInvoiceKind.Simplified => Say("Faktura uproszczona", "Simplified invoice"),
        KsefInvoiceKind.AdvanceCorrection => Say("Korekta faktury zaliczkowej", "Correction of an advance payment invoice"),
        KsefInvoiceKind.SettlementCorrection => Say("Korekta faktury rozliczeniowej", "Correction of a settlement invoice"),
        _ => Say("Faktura VAT", "VAT invoice"),
    };

    private bool IsCorrection => _invoice.Kind is KsefInvoiceKind.Correction or KsefInvoiceKind.AdvanceCorrection or KsefInvoiceKind.SettlementCorrection;

    protected override void Fill(List<Block> body)
    {
        var fa = In(Root, "Fa")!;
        Take(fa, "RodzajFaktury"); // it is the title
        Take(fa, "KodWaluty"); // it stands with the amounts
        Take(fa, "P_2");
        body.Add(Top(fa));
        Everybody(body);
        if (Correction(fa) is { } correction) body.Add(correction);

        var lines = All(fa, "FaWiersz");
        var order = In(fa, "Zamowienie");
        var orderLines = All(order, "ZamowienieWiersz");
        var notes = Notes(fa, lines.Count > 0 && orderLines.Count > 0);
        if (lines.Count > 0) Lines(body, lines, LineNames.Invoice, "ksef-lines", null, notes);
        if (order is not null) Lines(body, orderLines, LineNames.Order, "ksef-order", Take(order, "WartoscZamowienia"), notes);
        Advances(body, fa);

        body.Add(Sums(fa));
        var more = More(notes, out var wide);
        Side(body, [Payment(fa), Remarks(fa), more, .. Conditions(fa)]);
        if (wide is not null) body.Add(wide);
        End(body);
        Annex(body);
    }

    // ---- who and when ----

    /// <summary>What it is and from when, with the logo and the QR code beside it.</summary>
    private Block Top(Node fa)
    {
        var details = new List<TableRow>();
        if (Look.KsefNumber is { Length: > 0 } number) Fact(details, Say("Numer KSeF", "KSeF number"), (Block)new Paragraph(new Text(number, new() { Unbroken = true })));
        if (Look.Accepted is { } accepted) Fact(details, Say("Przyjęta w KSeF", "Accepted by KSeF"), Day(accepted));
        Fact(details, Say("Data wystawienia", "Date of issue"), Take(fa, "P_1") is { } issued ? Day(issued) : null);
        Fact(details, Say("Miejsce wystawienia", "Place of issue"), Take(fa, "P_1M"));
        Fact(details, _invoice.Kind is KsefInvoiceKind.Advance or KsefInvoiceKind.AdvanceCorrection ? Say("Data otrzymania zapłaty", "Payment received on") : Say("Data dostawy lub usługi", "Date of supply"), Take(fa, "P_6") is { } delivered ? Day(delivered) : null);
        if (In(fa, "OkresFa") is { } period) Fact(details, Say("Okres", "Period"), Between(Take(period, "P_6_Od"), Take(period, "P_6_Do")));
        if (_invoice.Currency != "PLN") Fact(details, Say("Waluta", "Currency"), _invoice.Currency);
        Fact(details, Say("Kurs waluty", "Exchange rate"), Take(fa, "KursWalutyZ") is { } rate ? Written(rate, 0) : CommonRate(fa));
        if (TakeAll(fa, "WZ") is { Count: > 0 } notes) Fact(details, Say("Dokumenty WZ", "Goods issued notes"), string.Join(", ", notes));
        var title = new Column(
            new Heading(1, Title) { Style = new() { Size = Look.Language == KsefLanguage.PolishAndEnglish ? 16 : 20, Colour = Look.Accent } },
            new Paragraph(Number) { Style = new() { Size = 12, Bold = true }, SpaceAfter = 6 }, Facts(details)) { Gap = 2 };
        List<RowItem> items = [title];
        if (Look.Logo is not null) items.Add(new(Look.Logo, Look.LogoWidth));
        if (Look.ShowCodes && Certificate is null) items.Add(new(Code(Done.InvoiceLink(Look.Environment)!, 96), CodeWidth));
        return items.Count == 1 ? title : new Row(items) { Gap = 20 };
    }

    private string? Between(string? from, string? to) => (from, to) switch { (null, null) => null, (null, _) => "– " + Day(to), (_, null) => Day(from) + " –", _ => $"{Day(from)} – {Day(to)}" };

    /// <summary>One exchange rate for all lines is said once, and not in each of them.</summary>
    private string? CommonRate(Node fa)
    {
        string? common = null;
        foreach (var line in fa.All("FaWiersz"))
            if (line.Say("KursWaluty") is not { } rate || rate != (common ??= rate)) return null;
        if (common is null) return null;
        foreach (var line in fa.All("FaWiersz")) Take(line, "KursWaluty");
        return Written(common, 0);
    }

    private List<Block> Party(string role, Node party)
    {
        List<Block> blocks = [Over(role)];
        void Tell(string? label, string? value)
        {
            if (value is not null) blocks.Add(new Paragraph(label is null ? value : $"{label}{Nbsp}{value}") { Style = new() { Size = 8 } });
        }
        var about = In(party, "DaneIdentyfikacyjne");
        if (Take(about, "Nazwa") is { } name) blocks.Add(new Paragraph(name) { Style = TextStyle.Strong });
        var prefix = Take(party, "PrefiksPodatnika");
        if (Take(about, "NIP") is { } nip) blocks.Add(new Paragraph($"NIP{Nbsp}{prefix}{nip}"));
        else Tell("VAT", prefix);
        if (Take(about, "NrVatUE") is { } union) blocks.Add(new Paragraph($"{Say("VAT UE", "EU VAT")}{Nbsp}{Take(about, "KodUE")}{union}"));
        if (Take(about, "NrID") is { } foreign) blocks.Add(new Paragraph($"{Say("Nr podatkowy", "Tax no.")}{(Take(about, "KodKraju") is { } country ? $" ({Say(KsefCodes.Country(country))})" : "")} {foreign}"));
        if (Take(about, "IDWew") is { } inner) blocks.Add(new Paragraph($"{Say("ID wewnętrzny", "Internal ID")}{Nbsp}{inner}"));
        if (Marked(about, "BrakID")) Tell(null, Say("Bez identyfikatora podatkowego", "No tax number"));
        if (Address(In(party, "Adres")) is { } address) blocks.Add(new Paragraph(address));
        if (Address(In(party, "AdresKoresp")) is { } mail)
        {
            blocks.Add(new Paragraph(Say("Adres korespondencyjny", "Mailing address")) { Style = Quiet, SpaceBefore = 3 });
            blocks.Add(new Paragraph(mail) { Style = new() { Size = 8 } });
        }
        foreach (var contact in All(party, "DaneKontaktowe"))
        {
            Tell(null, Take(contact, "Email") ?? Take(contact, "EmailPU"));
            Tell(Say("tel.", "phone"), Take(contact, "Telefon") ?? Take(contact, "TelefonPU"));
        }
        Tell("EORI", Take(party, "NrEORI"));
        Tell(Say("Nr klienta", "Customer no."), Take(party, "NrKlienta"));
        Tell(Say("Udział", "Share"), Take(party, "Udzial") is { } share ? Written(share, 0) + "%" : null);
        Tell(Say("Klucz nabywcy", "Buyer key"), Take(party, "IDNabywcy"));
        if (Coded(party, "StatusInfoPodatnika", KsefCodes.Status) is { } status) Tell(null, char.ToUpperInvariant(status[0]) + status[1..]);
        if (Marked(party, "JST")) Tell(null, Say("Faktura dotyczy jednostki podrzędnej JST", "For a subordinate unit of local government"));
        if (Marked(party, "GV")) Tell(null, Say("Faktura dotyczy członka grupy VAT", "For a member of a VAT group"));
        return blocks;
    }

    private string? Address(Node? address)
    {
        if (address is null) return null;
        var lines = new[] { Take(address, "AdresL1"), Take(address, "AdresL2") }.OfType<string>().ToList();
        if (Take(address, "KodKraju") is { } code)
        {
            var country = Say(KsefCodes.Country(code));
            if (lines.Count == 2) lines[1] += ", " + country;
            else lines.Add(country);
        }
        if (Take(address, "GLN") is { } gln) lines.Add($"GLN{Nbsp}{gln}");
        return lines.Count > 0 ? string.Join('\n', lines) : null;
    }

    /// <summary>The seller, the buyer and whoever else there is, three in a row.</summary>
    private void Everybody(List<Block> body)
    {
        List<Block> all = [new Column(Party(Say("Sprzedawca", "Seller"), In(Root, "Podmiot1")!)) { Gap = 1.5 }, new Column(Party(Say("Nabywca", "Buyer"), In(Root, "Podmiot2")!)) { Gap = 1.5 }];
        foreach (var party in All(Root, "Podmiot3"))
        {
            var role = Coded(party, "Rola", KsefCodes.Role);
            Pass(party, "RolaInna", with: "OpisRoli");
            all.Add(new Column(Party(role ?? Take(party, "OpisRoli") ?? Say("Inny podmiot", "Another party"), party)) { Gap = 1.5 });
        }
        if (In(Root, "PodmiotUpowazniony") is { } entitled) all.Add(new Column(Party(Coded(entitled, "RolaPU", KsefCodes.EntitledRole) ?? Say("Podmiot upoważniony", "Authorised party"), entitled)) { Gap = 1.5 });
        if (all.Count == 2) body.Add(new Row([.. all.Select(one => new RowItem(one, Beside(2)))]) { Gap = 18 });
        else Threes(body, all);
    }

    private static void Threes(List<Block> body, List<Block> all)
    {
        for (var i = 0; i < all.Count; i += 3)
        {
            var row = all.Skip(i).Take(3).Select(one => new RowItem(one, Beside(3))).ToList();
            while (row.Count < 3) row.Add(new RowItem(new Spacer(0), Beside(3)));
            body.Add(new Row(row) { Gap = 18 });
        }
    }

    // ---- what is corrected ----

    private Block? Correction(Node fa)
    {
        var facts = new List<TableRow>();
        Fact(facts, Say("Przyczyna korekty", "Reason"), Take(fa, "PrzyczynaKorekty"));
        Fact(facts, Say("Skutek korekty", "Effect"), Coded(fa, "TypKorekty", KsefCodes.Correction));
        Fact(facts, Say("Okres korekty", "Period corrected"), Take(fa, "OkresFaKorygowanej"));
        var corrected = All(fa, "DaneFaKorygowanej").Select(one =>
        {
            Pass(one, "NrKSeF", with: "NrKSeFFaKorygowanej");
            var ksef = Take(one, "NrKSeFFaKorygowanej");
            return (Number: Take(one, "NrFaKorygowanej") ?? "", Day: Take(one, "DataWystFaKorygowanej") is { } day ? Day(day) : "", Ksef: ksef ?? (Marked(one, "NrKSeFN") ? Say("wystawiona poza KSeF", "issued outside KSeF") : ""));
        }).ToArray();
        List<Block> more = [];
        if (corrected.Length <= 3)
            foreach (var one in corrected)
                Fact(facts, Say("Faktura korygowana", "Corrected invoice"), (Block)new Paragraph(new Text(one.Number, TextStyle.Strong), new Text($" {Say("z dnia", "of")} {one.Day}"), new Text(one.Ksef.Length > 0 ? $"\n{one.Ksef}" : "", new() { Size = 8, Colour = Grey })));
        else
            more.Add(new Table(Width.Share(), Width.Auto, Width.Auto)
            {
                Header = [new(Head("Faktura korygowana", "Corrected invoice"), Head("Data wystawienia", "Date of issue"), Head("Numer KSeF", "KSeF number"))],
                HeaderStyle = new() { Bold = true, Size = 8 }, HeaderLine = new(0.5, Look.Accent), RowLine = new(0.5, Thin), Padding = new(4, 2.5), Style = new() { Size = 8 },
                Rows = [.. corrected.Select(one => new TableRow(one.Number, one.Day, one.Ksef))],
            });
        Fact(facts, Say("Poprawny numer faktury korygowanej", "Right number of the corrected invoice"), Take(fa, "NrFaKorygowany"));

        var before = new List<Block>();
        if (In(fa, "Podmiot1K") is { } seller) before.Add(new Column(Party(Say("Sprzedawca przed korektą", "Seller before the correction"), seller)) { Gap = 1.5 });
        foreach (var buyer in All(fa, "Podmiot2K")) before.Add(new Column(Party(Say("Nabywca przed korektą", "Buyer before the correction"), buyer)) { Gap = 1.5 });
        if (facts.Count == 0 && more.Count == 0 && before.Count == 0) return null;

        List<Block> all = [];
        if (facts.Count > 0) all.Add(Facts(facts));
        all.AddRange(more);
        Threes(all, before);
        // A frame would hold a long list of invoices together with difficulty, and a short one looks better in it.
        return new Frame(new Column(all) { Gap = 8 }) { Background = Pale, LeftBar = new(3, Look.Accent), Padding = new(10, 8) };
    }

    /// <summary>What was paid before the delivery, and the invoices for it.</summary>
    private void Advances(List<Block> body, Node fa)
    {
        var paid = All(fa, "ZaliczkaCzesciowa").Select(one => (Day: Take(one, "P_6Z"), Amount: Take(one, "P_15Z"), Rate: Take(one, "KursWalutyZW"))).ToArray();
        if (paid.Length > 0)
        {
            var rates = paid.Any(one => one.Rate is not null) ? 1 : 0;
            body.Add(new Column(Section(Say("Otrzymane płatności", "Payments received")), new Table([Width.Share(), .. Enumerable.Repeat(new TableColumn(Width.Auto, Align.Right), 1 + rates)])
            {
                Header = [new([Head("Data otrzymania", "Received on"), .. Enumerable.Repeat<Cell>(Head("Kurs waluty", "Exchange rate"), rates), Head("Kwota", "Amount")])],
                HeaderStyle = new() { Bold = true, Size = 8 }, HeaderLine = new(0.5, Look.Accent), RowLine = new(0.5, Thin), Padding = new(4, 2.5),
                Rows = [.. paid.Select(one => new TableRow([one.Day is null ? "" : Day(one.Day), .. Enumerable.Repeat<Cell>(one.Rate is null ? "" : Written(one.Rate, 0), rates), one.Amount is null ? "" : Money(one.Amount, _invoice.Currency)]))],
            }) { Gap = 4 });
        }
        var facts = new List<TableRow>();
        foreach (var one in All(fa, "FakturaZaliczkowa"))
        {
            var outside = one.Say("NrFaZaliczkowej") is not null && Marked(one, "NrKSeFZN");
            Fact(facts, Say("Faktura zaliczkowa", "Advance payment invoice"), Take(one, "NrKSeFFaZaliczkowej"));
            Fact(facts, Say("Faktura zaliczkowa", "Advance payment invoice"), Take(one, "NrFaZaliczkowej") is { } number ? number + (outside ? $" ({Say("wystawiona poza KSeF", "issued outside KSeF")})" : "") : null);
        }
        if (facts.Count > 0) body.Add(new Column(Section(Say("Rozliczone faktury zaliczkowe", "Advance payment invoices settled")), Facts(facts)) { Gap = 4 });
    }
}
