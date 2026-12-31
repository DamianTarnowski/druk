namespace Druk;

internal sealed partial class InvoiceSheet
{
    /// <summary>What the law wants said in words.</summary>
    private Part Remarks(Node fa)
    {
        var lines = new List<Block>();
        void Tell(string? text)
        {
            if (text is not null) lines.Add(new Paragraph(text));
        }
        var remarks = In(fa, "Adnotacje");
        if (Marked(remarks, "P_16")) Tell(Say("Metoda kasowa", "Cash accounting"));
        if (Marked(remarks, "P_17")) Tell(Say("Samofakturowanie", "Self-billing"));
        if (Marked(remarks, "P_18")) Tell(Say("Odwrotne obciążenie", "Reverse charge"));
        if (Marked(remarks, "P_18A")) Tell(Say("Mechanizm podzielonej płatności", "Split payment mechanism"));
        if (Marked(remarks, "P_23")) Tell(Say("Wewnątrzwspólnotowa transakcja trójstronna, procedura uproszczona (art. 135–138 ustawy)", "Intra-Community triangular transaction, simplified procedure"));

        var exempt = In(remarks, "Zwolnienie");
        Pass(exempt, "P_19N", without: "P_19");
        if (Marked(exempt, "P_19"))
        {
            var reasons = new[]
            {
                Take(exempt, "P_19A") is { } act ? $"{Say("podstawa", "legal basis")}: {act}" : null,
                Take(exempt, "P_19B") is { } directive ? $"{Say("dyrektywa 2006/112/WE", "Directive 2006/112/EC")}: {directive}" : null,
                Take(exempt, "P_19C") is { } other ? $"{Say("inna podstawa", "other legal basis")}: {other}" : null,
            };
            Tell(string.Join(", ", (string[])[Say("Zwolnienie z VAT", "Exempt from VAT"), .. reasons.OfType<string>()]));
        }

        var margin = In(remarks, "PMarzy");
        Pass(margin, "P_PMarzyN", without: "P_PMarzy");
        var isMargin = Marked(margin, "P_PMarzy");
        var kinds = new[]
        {
            Marked(margin, "P_PMarzy_2") ? Say("Procedura marży dla biur podróży", "Margin scheme for travel agents") : null,
            Marked(margin, "P_PMarzy_3_1") ? Say("Procedura marży – towary używane", "Margin scheme for second-hand goods") : null,
            Marked(margin, "P_PMarzy_3_2") ? Say("Procedura marży – dzieła sztuki", "Margin scheme for works of art") : null,
            Marked(margin, "P_PMarzy_3_3") ? Say("Procedura marży – przedmioty kolekcjonerskie i antyki", "Margin scheme for collectors’ items and antiques") : null,
        }.OfType<string>().ToArray();
        foreach (var kind in kinds) Tell(kind);
        if (isMargin && kinds.Length == 0) Tell(Say("Procedura marży", "Margin scheme"));

        if (Marked(fa, "FP")) Tell(Say("Faktura do paragonu (art. 109 ust. 3d ustawy)", "Invoice for a sale recorded by a cash register (Art. 109(3d) of the VAT Act)"));
        if (Marked(fa, "TP")) Tell(Say("Istniejące powiązania między nabywcą a sprzedawcą (TP)", "The buyer and the seller are related parties (TP)"));
        if (Marked(fa, "ZwrotAkcyzy")) Tell(Say("Zwrot podatku akcyzowego dla rolników (olej napędowy)", "Refund of excise duty for farmers (diesel oil)"));

        var vehicles = In(remarks, "NoweSrodkiTransportu");
        Pass(vehicles, "P_22N", without: "P_22");
        if (Marked(vehicles, "P_22")) Tell(Say("Wewnątrzwspólnotowa dostawa nowych środków transportu", "Intra-Community supply of new means of transport"));
        if (Marked(vehicles, "P_42_5")) Tell(Say("Występuje obowiązek, o którym mowa w art. 42 ust. 5 ustawy", "The duty of Art. 42(5) of the VAT Act applies"));
        foreach (var one in All(vehicles, "NowySrodekTransportu"))
        {
            var about = new List<string>();
            void Add(string label, string? value)
            {
                if (value is not null) about.Add($"{label} {value}");
            }
            Add(Say("marka", "make"), Take(one, "P_22BMK"));
            Add(Say("model", "model"), Take(one, "P_22BMD"));
            Add(Say("typ", "type"), Take(one, "P_22BT"));
            Add(Say("kolor", "colour"), Take(one, "P_22BK"));
            Add(Say("nr rejestracyjny", "registration no."), Take(one, "P_22BNR"));
            Add(Say("rok produkcji", "year"), Take(one, "P_22BRP"));
            Add(Say("dopuszczony do użytku", "first used on"), Take(one, "P_22A") is { } day ? Day(day) : null);
            Add(Say("przebieg", "mileage"), Take(one, "P_22B"));
            Add("VIN", Take(one, "P_22B1"));
            Add(Say("nr nadwozia", "body no."), Take(one, "P_22B2"));
            Add(Say("nr podwozia", "chassis no."), Take(one, "P_22B3"));
            Add(Say("nr ramy", "frame no."), Take(one, "P_22B4"));
            Add(Say("godziny pracy", "hours used"), Take(one, "P_22C"));
            Add(Say("nr kadłuba", "hull no."), Take(one, "P_22C1"));
            Add(Say("godziny pracy", "hours used"), Take(one, "P_22D"));
            Add(Say("nr fabryczny", "factory no."), Take(one, "P_22D1"));
            var line = Take(one, "P_NrWierszaNST") is { } number ? $"{Say("Pozycja", "Line")} {number}: " : "";
            lines.Add(new Paragraph(line + string.Join(", ", about)) { Style = new() { Size = 8 } });
        }
        return new(Say("Adnotacje", "Remarks"), [], lines);
    }

    private Part[] Conditions(Node fa)
    {
        if (In(fa, "WarunkiTransakcji") is not { } terms) return [];
        var facts = new List<TableRow>();
        string? Dated(string? number, string? day) => (number, day) switch { (null, null) => null, (_, null) => number, (null, _) => Day(day), _ => $"{number} {Say("z dnia", "of")} {Day(day)}" };
        foreach (var one in All(terms, "Umowy")) Fact(facts, Say("Umowa", "Contract"), Dated(Take(one, "NrUmowy"), Take(one, "DataUmowy")));
        foreach (var one in All(terms, "Zamowienia")) Fact(facts, Say("Zamówienie", "Order"), Dated(Take(one, "NrZamowienia"), Take(one, "DataZamowienia")));
        if (TakeAll(terms, "NrPartiiTowaru") is { Count: > 0 } batches) Fact(facts, Say("Numery partii towaru", "Batches"), string.Join(", ", batches));
        Fact(facts, Say("Warunki dostawy", "Terms of delivery"), Take(terms, "WarunkiDostawy"));
        if (Take(terms, "KursUmowny") is { } rate) Fact(facts, Say("Kurs umowny", "Agreed exchange rate"), $"{Written(rate, 0)}{(Take(terms, "WalutaUmowna") is { } currency ? $" ({currency})" : "")}");
        if (Marked(terms, "PodmiotPosredniczacy")) Fact(facts, Say("Transakcja łańcuchowa", "Chain transaction"), Say("dostawa dokonana przez podmiot pośredniczący (art. 22 ust. 2d ustawy)", "supplied by the intermediary (Art. 22(2d) of the VAT Act)"));
        var transports = All(terms, "Transport").Select(Transport).Where(part => part.Size > 0).ToArray();
        return [new(Say("Warunki transakcji", "Terms of the transaction"), facts, []), .. transports.Length == 1 ? transports : transports.Select((one, i) => one with { Title = $"{one.Title} {i + 1}" })];
    }

    private Part Transport(Node one)
    {
        var facts = new List<TableRow>();
        Pass(one, "TransportInny", with: "OpisInnegoTransportu");
        Fact(facts, Say("Rodzaj", "Kind"), Joined(Coded(one, "RodzajTransportu", KsefCodes.Transport), Take(one, "OpisInnegoTransportu")));
        Fact(facts, Say("Nr zlecenia", "Order no."), Take(one, "NrZleceniaTransportu"));
        Pass(one, "LadunekInny", with: "OpisInnegoLadunku");
        Fact(facts, Say("Ładunek", "Load"), Joined(Coded(one, "OpisLadunku", KsefCodes.Cargo), Take(one, "OpisInnegoLadunku")));
        Fact(facts, Say("Jednostka opakowania", "Unit of packaging"), Take(one, "JednostkaOpakowania"));
        Fact(facts, Say("Rozpoczęcie", "Start"), Take(one, "DataGodzRozpTransportu") is { } start ? Time(start) : null);
        Fact(facts, Say("Zakończenie", "End"), Take(one, "DataGodzZakTransportu") is { } end ? Time(end) : null);
        Fact(facts, Say("Wysyłka z", "From"), Address(In(one, "WysylkaZ")));
        foreach (var stop in All(one, "WysylkaPrzez")) Fact(facts, Say("Przez", "By way of"), Address(stop));
        Fact(facts, Say("Wysyłka do", "To"), Address(In(one, "WysylkaDo")));
        if (In(one, "Przewoznik") is { } carrier)
        {
            // The same as any other party, but for the name of the address.
            var said = Party("", carrier);
            said.RemoveAt(0);
            if (Address(In(carrier, "AdresPrzewoznika")) is { } address) said.Add(new Paragraph(address));
            if (said.Count > 0) Fact(facts, Say("Przewoźnik", "Carrier"), new Column(said) { Gap = 1 });
        }
        return new(Say("Transport", "Transport"), facts, []);
    }

    private static string? Joined(params string?[] parts) => string.Join(", ", parts.OfType<string>());

    /// <summary>What the seller wrote that belongs to no line on the page. A few short things stand among the other small sections, and long ones across the page.</summary>
    private Part More(Described notes, out Column? wide)
    {
        var rest = notes.Rest.Select(one => (Key: (one.Line is null ? "" : $"{Say("Pozycja", "Line")} {one.Line}: ") + one.Key, one.Value))
            .Concat(notes.OfLines.SelectMany(one => one.Value.Select(text => (Key: $"{Say("Pozycja", "Line")} {one.Key}", Value: text)))).ToArray();
        var title = Say("Dodatkowe informacje", "Additional information");
        wide = null;
        if (rest.Length <= 6 && rest.All(one => one.Key.Length <= 28 && one.Value.Length <= 45))
        {
            var facts = new List<TableRow>();
            foreach (var (key, value) in rest) Fact(facts, key, new Paragraph(value));
            return new(title, facts, []);
        }
        wide = new(Section(title), new Table(Width.Share(0.6), Width.Share())
        {
            Padding = new(4, 2.5), RowLine = new(0.5, Thin), TopLine = new(0.5, Thin), Rows = [.. rest.Select(one => new TableRow(new Cell(new Paragraph(one.Key) { Style = Quiet }), one.Value))],
        }) { Gap = 4 };
        return new(title, [], []);
    }

    /// <summary>
    /// What stands at the end in small print: the numbers of the seller in registers and his own words, the link to look the invoice up, and where the file comes from. The two
    /// codes of an invoice issued offline stand there as well, because beside the title there is room for one.
    /// </summary>
    private void End(List<Block> body)
    {
        if (Look.ShowCodes && Certificate is { } signed)
            body.Add(new Row(
                new(Code(Done.InvoiceLink(Look.Environment)!, signed.Length > 400 ? 135 : 115), 140),
                new(new Column(
                    new QrCode(signed) { Size = signed.Length > 400 ? 135 : 115, QuietZone = 0, Description = Say("Kod QR do sprawdzenia certyfikatu wystawcy", "QR code to check the certificate of the issuer"), Align = Align.Centre },
                    new Paragraph("CERTYFIKAT") { Align = Align.Centre, Style = new() { Size = 8, Bold = true } }) { Gap = 8 }, 140),
                new Column(
                    Over(Say("Sprawdź fakturę w KSeF", "Look this invoice up in KSeF")),
                    new Paragraph(Say("Pierwszy kod prowadzi do faktury w KSeF, a drugi potwierdza, kto wystawił ją w trybie offline.", "The first code leads to the invoice in KSeF, and the second proves who issued it offline.")) { Style = Quiet }) { Gap = 3 })
            { Id = "ksef-codes", Gap = 20, KeepTogether = true });

        var foot = In(Root, "Stopka");
        var words = new List<string>();
        foreach (var one in All(foot, "Rejestry"))
        {
            var said = new List<string>();
            if (Take(one, "PelnaNazwa") is { } name) said.Add(name);
            foreach (var kind in new[] { "KRS", "REGON", "BDO" })
                if (Take(one, kind) is { } number) said.Add($"{kind}{Nbsp}{number}");
            if (said.Count > 0) words.Add(string.Join(" · ", said));
        }
        foreach (var part in All(foot, "Informacje"))
            if (TakeText(part, "StopkaFaktury") is { } text) words.Add(text);
        // What is short stands on one line.
        List<Block> small = words.Sum(one => one.Length + 3) <= 110 && !words.Exists(one => one.Contains('\n')) ? words.Count == 0 ? [] : [new Paragraph(string.Join(" · ", words)) { Style = Quiet }] : [.. words.Select(one => new Paragraph(one) { Style = Quiet })];
        if (Look.ShowCodes) small.Add(Linked(Done.InvoiceLink(Look.Environment)!, Fine, Say("Sprawdź fakturę w KSeF", "Look this invoice up in KSeF") + ": "));
        small.Add(Origin());
        body.Add(new Column([new Rule(new(0.5, Thin)) { SpaceAfter = 3, KeepWithNext = true }, .. small]) { Gap = 3, LinesBefore = Look.ShowCodes && Certificate is not null ? 0 : 2, KeepTogether = true }); // alone on a page it looks forgotten, but the two codes are worth more on the first
    }

    private const double CodeWidth = 124;

    private string? Certificate => string.IsNullOrWhiteSpace(Look.CertificateLink) ? null : Look.CertificateLink.Trim();

    /// <summary>KOD I with what the rules want below it. The paper around it is its quiet zone: four modules are some 9 points.</summary>
    private Column Code(string link, double size)
    {
        var below = Look.KsefNumber is { Length: > 0 } number ? number : "OFFLINE";
        return new(
            new QrCode(link) { Size = size, QuietZone = 0, Description = Say("Kod QR do sprawdzenia faktury w KSeF", "QR code to look the invoice up in KSeF"), Align = Align.Centre },
            new Paragraph(new Text(below, new() { Unbroken = true })) { Align = Align.Centre, Style = new() { Size = below.Length > 30 ? 6 : 8, Bold = true } }) { Gap = 8 };
    }

    private Paragraph Origin()
    {
        var head = In(Root, "Naglowek");
        var said = new List<string>();
        if (head?["KodFormularza"] is { Said: "FA" } form && Take(form) is not null)
            said.Add($"{Say("Faktura ustrukturyzowana", "Structured invoice")} {Take(form, "@kodSystemowy") ?? Done.Schema}{(Take(form, "@wersjaSchemy") is { } version ? $", {Say("wersja", "version")} {version}" : "")}");
        else said.Add($"{Say("Faktura ustrukturyzowana", "Structured invoice")} {Done.Schema}");
        if (head?.Say("WariantFormularza") is { } variant && Done.Schema == $"FA ({variant})") Take(head, "WariantFormularza");
        if (Take(head, "DataWytworzeniaFa") is { } made) said.Add($"{Say("wytworzona", "made on")} {Time(made)}");
        if (Take(head, "SystemInfo") is { } program) said.Add($"{Say("program", "program")}: {program}");
        return new(string.Join(" · ", said)) { Style = Fine };
    }

    // ---- the annex ----

    private void Annex(List<Block> body)
    {
        if (In(Root, "Zalacznik") is not { } annex) return;
        var blocks = All(annex, "BlokDanych");
        if (blocks.Count == 0) return;
        var wide = blocks.SelectMany(block => block.All("Tabela")).Any(table => Math.Max(table["TNaglowek"]?.All("Kol").Count() ?? 0, table["Wiersz"]?.Parts.Count ?? 0) > 11);
        body.Add(new PageBreak(wide ? Page.Turned() : null));
        body.Add(new Heading(1, Say("Załącznik do faktury", "Annex to the invoice") + " " + Number) { Style = new() { Size = 14, Colour = Look.Accent } });
        var number = 0;
        foreach (var block in blocks)
        {
            number++;
            var title = Take(block, "ZNaglowek") ?? (blocks.Count > 1 ? $"{Say("Część", "Part")} {number}" : null);
            if (title is not null) body.Add(Section(title));
            var data = All(block, "MetaDane").Select(one => (Key: Take(one, "ZKlucz") ?? "", Value: Take(one, "ZWartosc") ?? "")).ToArray();
            if (data.Length > 0) body.Add(Pairs(data, wide ? 3 : 2));
            if (In(block, "Tekst") is { } text)
                body.Add(new Column([.. TakeAll(text, "Akapit").Select(one => new Paragraph(one))]) { Gap = 5 });
            foreach (var table in All(block, "Tabela")) body.Add(Given(table));
        }
    }

    /// <summary>Labels with their values below them, several in a row.</summary>
    private static Table Pairs((string Key, string Value)[] data, int across)
    {
        var rows = new List<TableRow>();
        for (var i = 0; i < data.Length; i += across)
            rows.Add(new([.. Enumerable.Range(i, across).Select(at => at < data.Length
                ? (Cell)new Column(new Paragraph(data[at].Key) { Style = Quiet, KeepWithNext = true }, new Paragraph(data[at].Value)) { Gap = 1 }
                : new Cell(null))]));
        return new([.. Enumerable.Repeat(new TableColumn(Beside(across)), across)]) { Rows = rows, Padding = new(0, 2.5, 10, 2.5) };
    }

    private Column Given(Node table)
    {
        const int Most = 20; // as many as the schema allows; cells beyond them are left, and so listed as not shown
        var blocks = new List<Block>();
        if (Take(table, "Opis") is { } about) blocks.Add(new Paragraph(about) { Style = TextStyle.Strong, KeepWithNext = true });
        foreach (var one in All(table, "TMetaDane")) blocks.Add(new Paragraph($"{Take(one, "TKlucz")}: {Take(one, "TWartosc")}") { Style = Quiet, KeepWithNext = true });
        var head = In(table, "TNaglowek");
        var kinds = new List<string>();
        var titles = new List<Cell>();
        foreach (var column in head?.All("Kol").Take(Most) ?? [])
        {
            var there = Open(column);
            kinds.Add((there ? Take(column, "@Typ") : null) ?? "txt");
            titles.Add(there ? Take(column, "NKom") : null);
        }
        var lines = All(table, "Wiersz").Select(line => Cells(line, "WKom")).ToList();
        var sums = In(table, "Suma") is { } sum ? Cells(sum, "SKom") : null;
        var count = Math.Max(Math.Max(titles.Count, 1), Math.Max(lines.Count == 0 ? 0 : lines.Max(line => line.Count), sums?.Count ?? 0));
        while (titles.Count < count) titles.Add(new Cell(null));
        while (kinds.Count < count) kinds.Add("txt");

        TableRow Set(List<string> cells, TextStyle? style, bool last)
        {
            // One cell in a table of many columns is a heading for the rows below it, unless it is a number or a day in a column of those.
            var belongs = kinds[0] is "dec" or "int" && Values.Try(cells.Count > 0 ? cells[0] : "") is not null || kinds[0] is "date" or "datetime" && cells.Count > 0 && cells[0].Length >= 10 && Values.Try(cells[0][..10], out _, out _);
            if (cells.Count == 1 && count > 1 && !belongs) return new(new Cell(cells[0]) { Columns = count }) { Style = TextStyle.Strong, KeepWithNext = !last };
            return new([.. Enumerable.Range(0, count).Select(i => (Cell)(i < cells.Count ? Shaped(cells[i], kinds[i]) : ""))]) { Style = style };
        }
        var rows = lines.Select((line, i) => Set(line, null, i == lines.Count - 1)).ToList();
        if (sums is not null) rows.Add(Set(sums, TextStyle.Strong, true) with { LineAbove = new(1, Look.Accent), KeepWithPrevious = true });
        var set = new Table([.. kinds.Select((kind, i) => new TableColumn(i == 0 && kind == "txt" ? Width.Share().AtLeast(count > 12 ? 60 : 90) : Width.Auto, kind is "dec" or "int" ? Align.Right : Align.Left) { NamesRows = i == 0 && kind == "txt" })])
        {
            Header = [new(titles)], Rows = rows, HeaderStyle = new() { Bold = true, Size = 7.5 }, HeaderLine = new(1, Look.Accent), RowLine = new(0.5, Thin), BottomLine = new(0.5, Thin), Padding = new(4, 3), Style = new() { Size = 8 },
        };
        blocks.Add(new FirstThatFits(set, set with { Style = new() { Size = 7 }, HeaderStyle = new() { Bold = true, Size = 6.5 }, Padding = new(3, 3) }, set with { Style = new() { Size = 6 }, HeaderStyle = new() { Bold = true, Size = 5.5 }, Padding = new(2, 2.5) }));
        return new(blocks) { Gap = 3 };

        List<string> Cells(Node line, string name)
        {
            var cells = new List<string>();
            foreach (var part in line.Parts)
            {
                if (cells.Count == Most) break;
                if (part.Name == name) cells.Add(Take(part) ?? "");
            }
            return cells;
        }
    }

    /// <summary>What the seller put into a cell. Numbers and days are written as elsewhere on the page, but not one digit goes or comes.</summary>
    private string Shaped(string text, string kind) => kind switch
    {
        "dec" or "int" => text.Length > 1 && text[0] == '0' && text[1] != '.' ? text : Written(text, 0, true),
        "date" => Day(text),
        "datetime" => Time(text),
        _ => text,
    };
}
