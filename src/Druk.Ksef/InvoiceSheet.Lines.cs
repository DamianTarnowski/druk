namespace Druk;

internal sealed partial class InvoiceSheet
{
    /// <summary>What the seller wrote beside the lines: that of one line, by its number, and the rest.</summary>
    private sealed record Described(Dictionary<string, List<string>> OfLines, List<(string? Line, string Key, string Value)> Rest);

    private Described Notes(Node fa, bool twoTables)
    {
        // Its number may be that of a line of the invoice or of the order. With both on the page nobody can tell, so all of it goes below.
        var numbers = twoTables ? [] : fa.All("FaWiersz").Select(line => line.Say("NrWierszaFa")).Concat((fa["Zamowienie"]?.All("ZamowienieWiersz") ?? []).Select(line => line.Say("NrWierszaZam"))).OfType<string>().ToHashSet();
        var said = new Described([], []);
        foreach (var one in All(fa, "DodatkowyOpis"))
        {
            var (line, key, value) = (Take(one, "NrWiersza"), Take(one, "Klucz") ?? "", Take(one, "Wartosc") ?? "");
            if (line is null || !numbers.Contains(line)) said.Rest.Add((line, key, value));
            else if (said.OfLines.TryGetValue(line, out var list)) list.Add($"{key}: {value}");
            else said.OfLines[line] = [$"{key}: {value}"];
        }
        return said;
    }

    private void Lines(List<Block> body, List<Node> lines, LineNames names, string id, string? worth, Described notes)
    {
        var isOrder = names == LineNames.Order;
        var parts = new List<Block>();
        if (isOrder) parts.Add(Section(Say("Zamówienie lub umowa", "Order or contract")));
        if (lines.Count > 0) parts.Add(Table(lines, names, id, notes));
        if (worth is not null)
            parts.Add(new Paragraph(new Text(Say("Wartość zamówienia lub umowy z podatkiem", "Value of the order or contract with VAT") + ": "), new Text(Money(worth, _invoice.Currency), new() { Bold = true, Unbroken = true })) { Align = Align.Right, LinesBefore = lines.Count > 0 ? 2 : 0 });
        body.AddRange(parts.Count > 0 && isOrder ? [new Column(parts) { Gap = 4 }] : parts);
    }

    private Block Table(List<Node> lines, LineNames names, string id, Described notes)
    {
        var used = new HashSet<string>();
        foreach (var line in lines)
            foreach (var part in line.Parts) used.Add(part.Name);
        bool Has(string name) => name.Length > 0 && used.Contains(name);
        var states = Has(names.Before);

        var columns = new List<TableColumn>();
        var header = new List<Cell>();
        void Column(bool there, string title, TableColumn column)
        {
            if (!there) return;
            columns.Add(column);
            header.Add(title);
        }
        TableColumn number = new(Width.Auto, Align.Right) { LineUpAt = Mark, Style = new() { Unbroken = true } }, plain = new(Width.Auto, Align.Right) { Style = new() { Unbroken = true } };
        Column(true, Head("Lp.", "No."), plain);
        Column(states, Head("Stan", "State"), Width.Auto);
        Column(true, Head("Nazwa towaru lub usługi", "Goods or service"), new(Width.Share().AtLeast(120)) { NamesRows = true });
        Column(Has(names.Quantity), Head("Ilość", "Quantity"), number);
        Column(Has(names.Unit), Head("J.m.", "Unit"), Width.Auto);
        Column(Has(names.NetPrice), Head("Cena netto", "Net price"), number);
        Column(Has(names.GrossPrice), Head("Cena brutto", "Gross price"), number);
        Column(Has(names.Discount), Head("Rabat", "Discount"), number);
        Column(Has(names.Rate) || Has(names.ForeignRate), Head("VAT", "VAT"), plain);
        var first = columns.Count;
        Column(Has(names.Net), Head("Wartość netto", "Net"), number);
        Column(Has(names.Tax), Head("Kwota VAT", "VAT amount"), number);
        Column(Has(names.Gross), Head("Wartość brutto", "Gross"), number);
        string[] summed = [.. new[] { names.Net, names.Tax, names.Gross }.Where(Has)];

        // Kept as sums from the first line down to each, because the bottom of a page is asked for more than once.
        var soFar = summed.Select(_ => new decimal[lines.Count + 1]).ToArray();
        var before = summed.Select(_ => new decimal[lines.Count + 1]).ToArray();
        var rows = new List<TableRow>(lines.Count);
        // What is told about a line belongs to how it is now, when it is there before and after a correction.
        var now = lines.Where(line => line.Say(names.Before) != "1").Select(line => line.Say(names.Number)).OfType<string>().ToHashSet();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var old = Marked(line, names.Before);
            for (var j = 0; j < summed.Length; j++)
            {
                var worth = line.Say(summed[j]) is { } said ? Values.Try(said) ?? 0 : 0;
                soFar[j][i + 1] = soFar[j][i] + (old ? 0 : worth);
                before[j][i + 1] = before[j][i] + (old ? worth : 0);
            }
            var cells = new List<Cell>(columns.Count);
            void Put(bool there, Func<Cell> cell)
            {
                if (there) cells.Add(cell());
            }
            Cell Amount(string name, int places) => Take(line, name) is { } said ? Written(said, places) : "";
            var place = Take(line, names.Number);
            cells.Add(place);
            Put(states, () => old ? Short(("przed", "before")) : Short(("po", "after")));
            cells.Add(Item(line, names, place is not null && (!old || !now.Contains(place)) && notes.OfLines.Remove(place, out var own) ? own : null));
            Put(Has(names.Quantity), () => Amount(names.Quantity, 0));
            Put(Has(names.Unit), () => Take(line, names.Unit));
            Put(Has(names.NetPrice), () => Amount(names.NetPrice, 2));
            Put(Has(names.GrossPrice), () => Amount(names.GrossPrice, 2));
            Put(Has(names.Discount), () => Amount(names.Discount, 2));
            Put(Has(names.Rate) || Has(names.ForeignRate), () => Rate(line, names));
            foreach (var name in summed) cells.Add(Amount(name, 2));
            rows.Add(new(cells) { Background = old ? Pale : null, Style = old ? new() { Colour = Grey } : null });
        }

        TableRow Sum(string label, Func<int, decimal> sum) => new([new Cell(label) { Columns = first, Align = Align.Right }, .. summed.Select((_, i) => (Cell)Written(sum(i)))]);
        IReadOnlyList<TableRow> Foot(TablePart part)
        {
            if (summed.Length == 0 || lines.Count < 2) return [];
            if (!states) return [Sum(part.IsLast ? Say("Suma pozycji", "Sum of the lines") : Say("Do przeniesienia", "Carried forward"), i => soFar[i][part.End])];
            return part.IsLast
                ? [Sum(Say("Razem przed korektą", "Before the correction"), i => before[i][part.End]), Sum(Say("Razem po korekcie", "After the correction"), i => soFar[i][part.End]),
                   Sum(Say("Różnica", "Difference"), i => soFar[i][part.End] - before[i][part.End])]
                : [];
        }

        var table = new Table(columns)
        {
            Id = id, Header = [new(header)], Rows = rows, HeaderStyle = new() { Bold = true, Size = 8 }, HeaderLine = new(1, Look.Accent), RowLine = new(0.5, Thin), BottomLine = new(1, Look.Accent), FooterLine = new(1, Look.Accent),
            Padding = new(4, 3.5), Footer = Foot, Style = new() { Size = 8.5 },
        };
        // Many columns or long amounts need smaller letters rather than a name in a column of three letters.
        return new FirstThatFits(table, table with { Style = new() { Size = 7.5 }, HeaderStyle = new() { Bold = true, Size = 7 }, Padding = new(3, 3) }, table with { Style = new() { Size = 6.5 }, HeaderStyle = new() { Bold = true, Size = 6 }, Padding = new(2, 3) });
    }

    /// <summary>The name with all that is known about it in small letters below.</summary>
    private Block Item(Node line, LineNames names, List<string>? own)
    {
        var small = new List<string>();
        void Tell(string label, string? value)
        {
            if (value is not null) small.Add(label.Length > 0 ? $"{label}{Nbsp}{value}" : value);
        }
        var name = Take(line, names.Name);
        Tell(Say("Indeks", "Item no."), Take(line, names.Item));
        Tell("GTIN", Take(line, names.Gtin));
        Tell("PKWiU", Take(line, names.Pkwiu));
        Tell("CN", Take(line, names.Cn));
        Tell("PKOB", Take(line, names.Pkob));
        if (Take(line, names.Gtu) is { } gtu)
        {
            Tell("", gtu);
            Explain(gtu, KsefCodes.Gtu);
        }
        if (Take(line, names.Procedure) is { } procedure)
        {
            Tell("", procedure);
            Explain(procedure, KsefCodes.Procedure);
        }
        if (Marked(line, names.Annex15)) Tell("", Say("towar lub usługa z załącznika nr 15", "listed in Annex 15 (split payment)"));
        Tell(Say("data", "date"), Take(line, names.Day) is { } day ? Day(day) : null);
        Tell(Say("kurs", "rate"), Take(line, names.Exchange) is { } rate ? Written(rate, 0) : null);
        Tell(Say("w tym akcyza", "excise included"), Take(line, names.Excise) is { } excise ? Money(excise, _invoice.Currency) : null);
        Tell("ID", Take(line, names.Id));
        if (small.Count == 0 && own is null) return new Paragraph(name ?? "–");
        List<Block> all = [new Paragraph(name ?? "–")];
        if (small.Count > 0) all.Add(new Paragraph(string.Join(" · ", small)) { Style = Fine });
        if (own is not null) all.AddRange(own.Select(one => new Paragraph(one) { Style = Fine }));
        return new Column(all) { Gap = 1 };
    }

    private void Explain(string code, System.Collections.Frozen.FrozenDictionary<string, (string Polish, string English)> words, string? shown = null)
    {
        shown ??= code;
        if (words.TryGetValue(code, out var said) && !_notes.Exists(note => note.Code == shown)) _notes.Add((shown, Say(said)));
    }

    private string Rate(Node line, LineNames names)
    {
        var rate = Take(line, names.Rate);
        var foreign = Take(line, names.ForeignRate) is { } other ? Written(other, 0) + "%" : null;
        return rate is null ? foreign ?? "" : foreign is null ? Rate(rate) : $"{Rate(rate)} / {foreign}";
    }

    private string Rate(string code)
    {
        if (!KsefCodes.Rate.TryGetValue(code, out var words)) return code.All(char.IsAsciiDigit) ? code + "%" : code;
        Explain(code, KsefCodes.RateNote, Short(words));
        return Short(words).Replace(' ', Nbsp);
    }
}
