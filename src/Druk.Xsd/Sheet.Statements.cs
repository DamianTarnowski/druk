namespace Druk;

/// <summary>Tables of a financial statement: a balance sheet and what goes with it, where every line has amounts for this year and the last and may be divided into others.</summary>
internal sealed partial class Sheet
{
    /// <summary>The columns that a statement may have, from the left. Any other amount stands under its line, with its own name.</summary>
    private static readonly string[] AmountColumns = ["KwotaA", "KwotaB", "KwotaB1", "RB/KwotaA", "RB/KwotaB", "RB/KwotaC", "RP/KwotaA", "RP/KwotaB", "RP/KwotaC"];

    private static bool IsAmountName(string name) => name is "KwotaA" or "KwotaB" or "KwotaB1" or "KwotaC";

    private static bool IsHolder(string name) => name is "KwotyPozycji" or "Kwota" or "Kwoty" or "RB" or "RP";

    private static bool IsPosition(Node node)
    {
        if (node.IsLeaf || node.Local is "RB" or "RP") return false;
        foreach (var part in node.Elements)
            if (part.IsLeaf ? part.Local is "KwotaA" or "RB" : part.Local is "KwotyPozycji" or "RB" || part.Local is "Kwota" or "Kwoty" && part["RB"] is not null) return true;
        return false;
    }

    private sealed record Row_(int Level, string Label, string? Code, bool IsOwn, Dictionary<string, Node> Amounts, string? Text, bool HasMore);

    /// <summary>All lines that follow one another as one table. It gives the place after them.</summary>
    private int Statement(List<Node> parts, int i, Flow flow)
    {
        var last = i;
        while (last < parts.Count && !parts[last].IsLeaf && IsPosition(parts[last]) && parts[last].Within == parts[i].Within && (last == i || parts[i].Local is not ("Aktywa" or "Pasywa"))) last++;
        var rows = new List<Row_>();
        foreach (var part in parts[i..last]) Rows(part, 0, null, rows);

        var used = rows.SelectMany(row => row.Amounts.Keys).ToHashSet();
        var columns = AmountColumns.Where(used.Contains).ToList();
        List<TableRow> header = [];
        if (!columns.Exists(one => one.Contains('/')))
        {
            header.Add(new([new Cell(Say("Pozycja", "Line")) { Vertical = VerticalAlign.Bottom }, .. columns.Select(key => Head(Noted(First(key), key, 40), null, Align.Right))]));
        }
        else
        {
            var years = columns.GroupBy(one => one.Contains('/') ? one[..2] : one).ToList(); // a file may have some lines with one amount for a year, and others with several
            var isDivided = columns.Exists(one => one.Contains('/') && !one.EndsWith("KwotaA", StringComparison.Ordinal));
            header.Add(new([new Cell(Say("Pozycja", "Line")) { Rows = isDivided ? 2 : 1, Vertical = VerticalAlign.Bottom }, .. years.Select(year => year.Key is "RB" or "RP"
                ? new Cell(year.Key == "RB" ? Say("Rok bieżący", "This year") : Say("Rok poprzedni", "Last year")) { Columns = year.Count(), Align = isDivided ? Align.Centre : Align.Right }
                : Head(Noted(First(year.Key), year.Key, 40), null, Align.Right) with { Rows = isDivided ? 2 : 1 })]));
            if (isDivided) header.Add(new(columns.Where(key => key.Contains('/')).Select(key => Head(key[^1] switch { 'A' => Say("łącznie", "in all"), 'B' => Say("z zysków kapitałowych", "from capital gains"), _ => Say("z innych źródeł", "from other sources") }, null, Align.Right)).ToList()));
        }

        var body = new List<TableRow>(rows.Count);
        var hasLevels = rows.Exists(row => row is { Level: > 0, IsOwn: false });
        for (var j = 0; j < rows.Count; j++)
        {
            var row = rows[j];
            var isTop = !row.IsOwn && hasLevels && (row.Level == 0 || row.Level == 1 && row.HasMore);
            var style = new TextStyle { Bold = isTop ? true : null, Italic = row.IsOwn ? true : null };
            var label = new Paragraph(row.Code is null ? row.Label : $"{row.Code}{Nbsp}{row.Label}") { Style = style };
            var room = new Sides((columns.Count > 4 ? 3.5 : 6) + 9.0 * Math.Min(row is { Level: 0, IsOwn: true } ? 1 : row.Level, 7), 2.5, 4, 2.5);
            if (row.Text is not null)
                body.Add(new(new Cell(new Paragraph(new Text(row.Label + ": ", new() { Colour = Grey }), row.Text)) { Columns = columns.Count + 1, Padding = room }) { KeepWithPrevious = true });
            else
                body.Add(new([new Cell(label) { Padding = room }, .. columns.Select(key => new Cell(row.Amounts.TryGetValue(key, out var node) ? new Paragraph(Value(node)) { Style = style } : null))])
                {
                    Background = isTop && row.Level == 0 ? Pale : null, KeepWithNext = row.HasMore,
                });
        }
        flow.Add(Fitting(size => Look(new Table([new(Width.Share().AtLeast(columns.Count > 4 ? 170 : 150)) { NamesRows = true }, .. columns.Select(_ => Amounts)]) { Header = header, Rows = body, RowLine = new(0.5, Thin) }, size)));
        return last;

        string First(string key) => rows.First(row => row.Amounts.ContainsKey(key)).Amounts[key] is var node && Words(node) is not null ? LabelOf(node).Text : key switch
        {
            "KwotaA" => Say("Rok bieżący", "This year"), "KwotaB" => Say("Rok poprzedni", "Last year"), _ => Say("Rok poprzedni po przekształceniu", "Last year, restated"),
        };
    }

    private void Rows(Node node, int level, Node? above, List<Row_> into)
    {
        _shown[node.Number] = !node.HasText;
        var behind = Behind(node);
        var amounts = new Dictionary<string, Node>();
        var law = new List<string>();
        Node? name = null;
        var rest = new List<Node>();
        foreach (var part in Parts(node))
            if (IsAmountName(part.Local) || IsHolder(part.Local)) Take(part, "");
            else if (part is { Local: "NazwaPozycji", IsLeaf: true, HasText: true } && name is null) name = part;
            else rest.Add(part);

        var own = node.Local.StartsWith("PozycjaU", StringComparison.Ordinal); // PozycjaUzytkownika, PozycjaUszczegolawiajaca: a line that the law does not know
        var said = LabelOf(node).Text;
        var label = name is null ? Noted(said, node.Local, LongestLabel) : (own ? Say("w tym: ", "of which: ") : "") + Value(name);
        if (law.Count > 0) label += $" ({string.Join(' ', law)})";
        label += behind;
        into.Add(new(level, label, own || name is not null ? null : Ministry.Ordinal(node.Local, (above ?? node.Parent)?.Local, said), own, amounts, null, rest.Exists(one => !one.IsLeaf)));
        foreach (var part in rest)
            if (IsPosition(part)) Rows(part, level + 1, node, into);
            else Plain(part, level + 1);

        void Take(Node part, string key)
        {
            _shown[part.Number] = !part.HasText;
            if (!part.IsLeaf || !part.HasText) behind += Behind(part);
            if (part.IsLeaf)
            {
                if (!part.HasText) return;
                key += part.Local is "RB" or "RP" ? part.Local + "/KwotaA" : IsHolder(part.Local) ? "KwotaA" : part.Local;
                if (!AmountColumns.Contains(key) || !amounts.TryAdd(key, part)) rest.Add(part);
                return;
            }
            foreach (var inner in Parts(part))
                if (IsAmountName(inner.Local) || IsHolder(inner.Local)) Take(inner, part.Local is "RB" or "RP" ? part.Local + "/" : key);
                else if (inner.Local == "PodstawaPrawna" && inner.Elements.TrueForAll(one => one.IsLeaf)) Law(inner);
                else rest.Add(inner);
        }

        void Law(Node basis)
        {
            _shown[basis.Number] = !basis.HasText;
            behind += Behind(basis);
            foreach (var one in Parts(basis))
                if (one.HasText) law.Add($"{one.Local switch { "Art" => "art.", "Ust" => "ust.", "Pkt" => "pkt", "Lit" => "lit.", _ => LabelOf(one).Text }}{Nbsp}{Value(one)}");
        }

        // Something else inside a line, under its own name.
        void Plain(Node part, int deep)
        {
            _shown[part.Number] = !part.HasText;
            if (part.IsLeaf && part.HasText) into.Add(new(deep, Named(part, LongestLabel), null, false, [], IsFile(part) ? File(part) : Value(part), false));
            else if (Behind(part) is { Length: > 0 } more) into.Add(new(deep, Named(part, LongestLabel), null, false, [], more.Trim(), false));
            foreach (var inner in Parts(part))
                if (IsPosition(inner)) Rows(inner, deep, part, into);
                else Plain(inner, deep);
        }
    }
}
