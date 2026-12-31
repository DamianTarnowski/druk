namespace Druk;

internal sealed partial class Sheet
{
    private const int WidestTable = 126; // letters in a line of the smallest print of a table, more or less

    private TableColumn Amounts => new(Width.Auto.AtMost(100), Align.Right) { LineUpAt = Point, Style = new() { Unbroken = true } };

    /// <summary>The same table in smaller and smaller letters, of which the first that fits is taken.</summary>
    private static Block Fitting(Func<double, Table> table) => new FirstThatFits(table(8), table(7.2), table(6.4), table(5.6));

    private Table Look(Table table, double size) => table with
    {
        Style = new() { Size = size }, HeaderStyle = new() { Bold = true, Size = size - 0.8 }, HeaderLine = new(0.8, _look.Accent), BottomLine = new(0.8, _look.Accent), Padding = new(size <= 7 ? 2 : table.Columns.Count > 5 ? 3.5 : 6, 2.5),
    };

    private Cell Head(string text, string? code, Align align = Align.Left) => new(code is null || code == text ? new Paragraph(text) : new Paragraph(text, new Text("\n" + code, new() { Size = 5.8, Bold = false, Colour = Grey }))) { Align = align, Vertical = VerticalAlign.Bottom };

    // ---- the same fields several times: a table ----

    private sealed record Column_(string Key, Node First)
    {
        public int Count { get; set; }

        public int Longest { get; set; }

        public bool IsRight { get; set; } = true;

        public bool IsMark { get; set; } = true;

        public string Label { get; set; } = "";
    }

    /// <summary>Elements of one name as the rows of a table. It says no when what is in them has more to it than a row can hold.</summary>
    private bool Records(List<Node> records, Flow flow, int level)
    {
        // What is in each, in one line of fields. An element with others in it is taken apart, and an address or a period is one field.
        var rows = new List<List<(string Key, Node Node)>>(records.Count);
        foreach (var record in records)
        {
            var row = new List<(string, Node)>();
            if (record.HasText || !Apart(record, "", row, 0)) return false;
            rows.Add(row);
        }
        var byKey = new Dictionary<string, Column_>();
        var columns = new List<Column_>();
        foreach (var row in rows)
        {
            var at = 0;
            foreach (var (key, node) in row)
            {
                if (!byKey.TryGetValue(key, out var column))
                {
                    if (columns.Count == 300) return false;
                    columns.Insert(at, byKey[key] = column = new(key, node)); // after the one that stands before it in this row
                }
                at = columns.IndexOf(column) + 1;
                column.Count++;
                column.IsRight &= IsNumber(node);
                column.IsMark &= IsMarked(node);
                column.Longest = Math.Max(column.Longest, node.IsLeaf ? node.Text.Length : 40);
            }
        }
        if (columns.Count == 0) return false;
        if (columns.Count(column => !column.IsMark) > (records.Count == 1 ? 12 : 45)) return false; // a whole form that is there twice is no table // one with many fields is easier to read as a list

        // Those that most rows have are columns, as long as there is room, and a few amounts are asked first. The rest goes below the row, each under its code.
        var (room, taken) = (WidestTable, new HashSet<Column_>());
        foreach (var column in columns) column.Label = column.IsMark && CodeOf(column.First) is { } mark ? mark : Heading(column.First);
        foreach (var column in columns.Where(column => column.IsRight && column.First.Kind?.Basis == Basis.Decimal).Take(4).Concat(columns.Where(column => !column.IsMark)).Concat(columns))
        {
            if (taken.Contains(column)) continue;
            var word = column.Label.Split(' ').Max(one => one.Length);
            var need = 2 + Math.Max(column.IsMark ? 3 : column.IsRight ? column.Longest * 4 / 3 : Math.Min(column.Longest, column.Longest > 40 ? 24 : 17), Math.Min(word, 11));
            if (column.Count * 2 < rows.Count || column.IsMark && columns.Count > 9 && column.Label.Length > 9 || need > room) continue;
            room -= need;
            taken.Add(column);
        }
        if (taken.Count == 0) taken.Add(columns[0]);
        var shown = columns.Where(taken.Contains).ToList();
        foreach (var record in records)
        {
            _shown[record.Number] = true;
            foreach (var attribute in record.Attributes) IsMark(attribute);
        }

        var body = new List<TableRow>(rows.Count);
        foreach (var row in rows)
        {
            var values = new Dictionary<string, string>();
            List<string>? more = null;
            foreach (var (key, node) in row)
            {
                var value = node.IsLeaf ? IsFile(node) ? File(node) : Value(node) : OneLine(node) ?? "";
                if (taken.Contains(byKey[key])) values[key] = values.TryGetValue(key, out var there) ? $"{there}\n{value}" : value;
                else (more ??= []).Add(IsMarked(node) ? CodeOrName(node) + Behind(node) : $"{CodeOrName(node)}:{Nbsp}{value}");
            }
            body.Add(new(shown.Select(column => (Cell)values.GetValueOrDefault(column.Key, "")).ToList()) { LineAbove = body.Count > 0 ? new(0.5, Thin) : null, KeepWithNext = more is not null });
            if (more is not null) body.Add(new(new Cell(new Paragraph(string.Join("  ·  ", more)) { Style = new() { Colour = Grey, Unbroken = false } }) { Columns = shown.Count, Align = Align.Left, Padding = new(12, 0, 3.5, 3) }) { KeepWithPrevious = true });
        }

        var first = records[0];
        var title = Noted(Label.Calm(LabelOf(first).Text), CodeOf(first) ?? first.Local, LongestTitle);
        if (!IsBare(first)) flow.Add(level <= 2 ? Section(title, level + 1) : new Paragraph(title) { Style = TextStyle.Strong, KeepWithNext = true, SpaceBefore = 3 });
        var share = shown.Where(column => !column.IsRight && column.Longest > 14).MaxBy(column => Math.Min(column.Longest, 60));
        List<TableColumn> widths = [.. shown.Select(column => column.IsRight ? column.First.Kind?.Basis == Basis.Decimal ? Amounts : new(Width.Auto, Align.Right) { Style = new() { Unbroken = true } }
            : column.Longest <= 14 ? new TableColumn(Width.Auto) { Style = new() { Unbroken = column.Longest <= 12 } } : column == share ? Width.Share(1.5) : Width.Share())];
        List<Cell> header = [.. shown.Select(column => Head(column.Label, CodeOf(column.First), column.IsRight ? Align.Right : Align.Left))];
        flow.Add(Fitting(size => Look(new Table(widths) { Header = [new(header)], Rows = body }, size)));
        Legend(columns.Where(column => column.IsMark || !taken.Contains(column)));
        return true;
    }

    /// <summary>Whether all that is known of it is a number, such as <c>P_D</c>, which is no title.</summary>
    private bool IsBare(Node node) => LabelOf(node).Text == node.Local && node.Local.Contains('_');

    /// <summary>The words for the codes that stand below the rows, in the notes at the end.</summary>
    private void Legend(IEnumerable<Column_> columns)
    {
        foreach (var column in columns)
            if (CodeOf(column.First) is { } code && LabelOf(column.First).Text is var text && text != code && _noted.Add((code, text))) _notes.Add((code, text));
    }

    private string CodeOrName(Node node) => CodeOf(node) ?? Heading(node);

    private string Heading(Node node)
    {
        var whole = LabelOf(node).Text;
        if (FieldOf(node) is { Label: not null } || !IsPolish || Ministry.Head(node.Local, whole) is not { } known) return Named(node, LongestHead);
        var code = CodeOf(node) ?? known;
        if (whole.Length > LongestHead && _noted.Add((code, whole))) _notes.Add((code, whole));
        return known;
    }

    /// <summary>The fields of a record, one after the other. It says no to what is no field: a list, a long text or something that goes deeper.</summary>
    private bool Apart(Node node, string path, List<(string, Node)> into, int depth)
    {
        foreach (var attribute in node.Attributes)
            if (FieldOf(attribute) is not { Hidden: true } && attribute.HasText && (attribute.Known?.Fixed is null || Node.Line(attribute.Known.Fixed) != attribute.Said)) into.Add(($"{path}@{attribute.Local}", attribute));
        HashSet<string>? names = null;
        var parts = Parts(node);
        foreach (var part in parts)
        {
            if (parts.Count > 1 && !(names ??= []).Add(part.Local) && !part.IsLeaf) return false;
            var key = path + part.Local;
            if (part.IsLeaf)
            {
                if (part.Text.Length > 300 && !IsFile(part) || !part.HasText && part.Attributes.Count > 0) return false;
                if (part.HasText) into.Add((key, part));
                else _shown[part.Number] = true;
            }
            else if (IsAddress(part) || IsPeriod(part)) into.Add((key, part));
            else if (depth == 2 || part.HasText || IsPosition(part) || part.Known is { IsMany: true } || !Apart(part, key + "/", into, depth + 1)) return false;
            else _shown[part.Number] = true;
            if (into.Count > 200) return false;
        }
        return true;
    }

    // ---- sections with the same fields: a table with a row for each ----

    /// <summary>"1. Work: income, costs, tax. 2. Pensions: income, tax" and so on is a table on the printed form, and so it is here.</summary>
    private bool TryMatrix(List<Node> parts, ref int i, Flow flow, Section? from, int indent, out Section? within)
    {
        within = from;
        // Few columns may have long names, and many only short ones.
        var (rows, columns, end) = Measure(parts, i, 4, 90);
        if (Measure(parts, i, 6, 40) is var narrow && narrow.Rows.Count > rows.Count) (rows, columns, end) = narrow;
        if (rows.Count < 2 || columns.Count < 2) return false;

        Enter(flow, parts[i].Within!.Above, from, indent);
        var body = new List<TableRow>();
        foreach (var (section, nodes) in rows)
        {
            var cells = new Cell[columns.Count + 1];
            cells[0] = Noted(TextOf(section), "", LongestLabel);
            var more = new List<TableRow>();
            foreach (var node in nodes)
            {
                var column = columns.FindIndex(one => one.Label == LabelOf(node).Text);
                if (column >= 0 && cells[column + 1] is null && IsAmount(node))
                    cells[column + 1] = Coded(node, columns.Count);
                else
                    more.Add(new(new Cell(new Paragraph((CodeOf(node) is { } number ? $"{number}  " : "") + Named(node, LongestLabel)) { Style = new() { Colour = Grey } }) { Columns = columns.Count, Padding = new(12, 1.5, 6, 2.5) }, Value(node)) { KeepWithPrevious = true });
            }
            for (var j = 0; j < cells.Length; j++) cells[j] ??= "";
            body.Add(new(cells) { LineAbove = body.Count > 0 ? new(0.5, Thin) : null, KeepWithNext = more.Count > 0 });
            body.AddRange(more);
        }
        List<Cell> header = [new Cell(""), .. columns.Select(column => Head(column.Label, null, Align.Right))];
        List<TableColumn> widths = [new(Width.Share().AtLeast(120)) { NamesRows = true }, .. columns.Select(_ => new TableColumn(Width.Auto.AtMost(columns.Count > 4 ? 82 : 100), Align.Right))];
        flow.Add(Fitting(size => Look(new Table(widths) { Header = [new(header)], Rows = body }, size)));
        within = parts[i].Within!.Above; // its title stands there now
        i = end;
        return true;
    }

    private (List<(Section Section, List<Node> Nodes)> Rows, List<(string Label, Node First)> Columns, int End) Measure(List<Node> parts, int i, int most, int longest)
    {
        var rows = new List<(Section, List<Node>)>();
        var columns = new List<(string Label, Node First)>();
        var above = parts[i].Within!.Above;
        while (i < parts.Count && parts[i].Within is { } section && section.Above == above && rows.Count < (columns.Count < 2 ? 100 : 2000)) // more go on in another table
        {
            var stop = i;
            while (stop < parts.Count && parts[stop].Within == section) stop++;
            var nodes = parts[i..stop];
            if (nodes.Exists(node => !node.IsLeaf || node.Text.Length > LongText || IsFile(node))) break;
            var labels = nodes.Where(IsAmount).Select(node => LabelOf(node).Text).Where(label => label.Length <= longest && Ministry.Split(label) is null).Distinct().ToList();
            var isNew = labels.Where(label => !columns.Exists(column => column.Label == label)).ToList();
            if (labels.Count == 0 || rows.Count > 0 && isNew.Count == labels.Count || isNew.Count + columns.Count > most) break;
            var at = 0;
            foreach (var node in nodes)
            {
                var label = LabelOf(node).Text;
                if (!IsAmount(node) || !labels.Contains(label)) continue;
                if (columns.FindIndex(column => column.Label == label) is >= 0 and var there) at = there + 1;
                else columns.Insert(at++, (label, node));
            }
            rows.Add((section, nodes));
            i = stop;
        }
        return (rows, columns, i);
    }

    /// <summary>An amount with the number of its field, before it where there is room and below it where there is none.</summary>
    private Cell Coded(Node node, int columns)
    {
        var value = Value(node);
        if (CodeOf(node) is not { } code) return value;
        var tiny = new TextStyle { Size = 5.5, Colour = Grey };
        return columns <= 4 ? new Paragraph(new Text($"{code}{Nbsp}{Nbsp}", tiny), value) { Style = new() { Unbroken = true } } : new Column(value, new Paragraph(code) { Style = tiny }) { Gap = 0.5 };
    }

    // ---- pairs of fields that were one row ----

    /// <summary>Fields that one of the forms has in rows and columns, by their words. It gives the place after them, or 0 when they are no table.</summary>
    private int Grid(List<Node> parts, int i, Flow flow)
    {
        var rows = new List<(string Label, Dictionary<string, Node> Nodes)>();
        var columns = new List<string>();
        var end = i;
        for (; end < parts.Count && rows.Count < 200 && parts[end].Within == parts[i].Within && IsNumber(parts[end]); end++)
        {
            if (Ministry.Split(LabelOf(parts[end]).Text) is not var (label, column)) break;
            var row = rows.FindIndex(one => one.Label == label && !one.Nodes.ContainsKey(column));
            if (row < 0) rows.Add((label, new() { [column] = parts[end] }));
            else rows[row].Nodes[column] = parts[end];
            if (!columns.Contains(column)) columns.Add(column);
        }
        if (columns.Count < 2 || !rows.Exists(row => row.Nodes.Count > 1)) return 0;

        // Twelve months do not fit beside one another.
        foreach (var some in columns.Chunk(6))
        {
            List<TableRow> body =
            [
                .. rows.Where(row => some.Any(row.Nodes.ContainsKey)).Select(row => new TableRow([Noted(row.Label, "", LongestLabel), .. some.Select(column => row.Nodes.TryGetValue(column, out var node)
                    ? Coded(node, some.Length) : "")])),
            ];
            List<Cell> header = [new Cell(""), .. some.Select(column => Head(column, null, Align.Right))];
            List<TableColumn> widths = [new(Width.Share().AtLeast(110)) { NamesRows = true }, .. some.Select(_ => new TableColumn(some.Length > 4 ? Width.Points(58) : Width.Points(92), Align.Right))];
            flow.Add(Fitting(size => Look(new Table(widths) { Header = [new(header)], Rows = body, RowLine = new(0.5, Thin) }, size)));
        }
        return end;
    }
}
