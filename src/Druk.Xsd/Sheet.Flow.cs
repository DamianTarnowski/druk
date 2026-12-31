namespace Druk;

internal sealed partial class Sheet
{
    /// <summary>A line of a list of fields: a name with its value, or a title over the next ones.</summary>
    private sealed record Line_(int Indent, string? Code, string Label, string? Value, bool IsTitle, bool IsRight, bool IsStrong)
    {
        public bool IsWordy => IsStrong || Value is not null && !IsRight && (Value.Length > 34 || Value.Contains('\n'));
    }

    /// <summary>Blocks one below the other. Fields that follow one another become one table.</summary>
    private sealed class Flow(Sheet sheet, double widest = 210)
    {
        private readonly List<Block> _blocks = [];
        private readonly List<Line_> _lines = [];

        public bool HasLines => _lines.Count > 0;

        public void Add(Block block)
        {
            Flush();
            _blocks.Add(block);
        }

        public void Tell(Line_ line) => _lines.Add(line);

        public List<Block> Blocks()
        {
            Flush();
            return _blocks;
        }

        private void Flush()
        {
            if (_lines.Count == 0) return;
            // Who and where stands on the left like a letter, and amounts stand below one another on the right. So a list may be two tables: before its last long text above the amounts, and after it.
            var from = _lines.FindIndex(line => line.IsRight);
            for (from = Math.Max(from, 0); from > 0 && !_lines[from - 1].IsWordy;) from--;
            while (from > 0 && _lines[from - 1].IsTitle) from--;
            var end = _lines.Count; // titles over a table of its own
            while (end > 0 && _lines[end - 1].IsTitle) end--;
            if (from > 0) _blocks.Add(sheet.Fields(_lines[..from], widest));
            if (end > from) _blocks.Add(sheet.Fields(_lines[from..end], widest));
            foreach (var title in _lines[Math.Max(from, end)..]) _blocks.Add(new Paragraph(title.Label) { Style = new() { Bold = true, Size = 8.5 }, KeepWithNext = true, SpaceBefore = 4 });
            _lines.Clear();
        }
    }

    private Table Fields(List<Line_> lines, double widest)
    {
        // Amounts want to stand below one another at the right edge, and then what is among them does too. Words alone stand beside their names.
        var hasAmounts = lines.Exists(line => line.IsRight);
        // The numbers of fields have a column where most have one, and otherwise stand behind the name.
        var hasCodes = lines.Count(line => line.Code is not null) * 2 > lines.Count(line => !line.IsTitle);
        var rows = new List<TableRow>(lines.Count);
        foreach (var line in lines)
        {
            var left = 9.0 * Math.Min(line.Indent, DeepestIndent);
            if (hasAmounts && line.IsWordy)
            {
                rows.Add(new(new Cell(new Column(new Paragraph(line.Label, new Text(line.Code is null ? "" : $"  {line.Code}", Tiny)) { Style = new() { Size = 8.5 } }, new Paragraph(line.Value!) { Style = line.IsStrong ? TextStyle.Strong : null }) { Gap = 1 }) { Columns = hasCodes ? 3 : 2, Padding = new(left + (hasCodes ? 30 : 0), 2, 0, 2) }));
                continue;
            }
            var cells = new List<Cell>(3);
            if (hasCodes && !line.IsTitle) cells.Add(new Paragraph(line.Code ?? "") { Style = Tiny with { LineHeight = 1.7 } });
            if (line.IsTitle)
            {
                rows.Add(new(new Cell(new Paragraph(line.Label) { Style = new() { Bold = true, Size = 8.5 } }) { Columns = hasCodes ? 3 : 2, Padding = new(left, hasAmounts ? 4 : 3, 6, 2) }) { KeepWithNext = true, Background = hasAmounts ? Pale : null });
                continue;
            }
            cells.Add(new Cell(new Paragraph(line.Label, new Text(hasCodes || line.Code is null ? "" : $"  {line.Code}", Tiny)) { Style = hasAmounts ? new() { Size = 8.5 } : new() { Size = 8, Colour = Grey, LineHeight = 1.37 } }) { Padding = new(left, 2, 8, 2) });
            cells.Add(new Cell(new Paragraph(line.Value ?? "") { Style = line.IsStrong ? TextStyle.Strong : null }) { Align = hasAmounts ? Align.Right : Align.Left });
            rows.Add(new(cells));
        }
        var label = new TableColumn(hasAmounts ? Width.Share() : Width.Auto.AtMost(widest)) { NamesRows = true };
        TableColumn value = hasAmounts ? Width.Auto.AtMost(190) : Width.Share();
        return new(hasCodes ? [30, label, value] : [label, value]) { Rows = rows, Padding = new(0, 2, 0, 2), RowLine = hasAmounts ? new(0.5, Thin) : null };
    }

    private void Fact(Flow flow, Node node, int indent, string value, string? label = null)
    {
        label ??= Named(node, LongestLabel);
        flow.Tell(new(indent, CodeOf(node) is { } code && code != label ? code : null, label, value.Length > 0 ? value : "–", false, IsAmount(node), node.Local is "PelnaNazwa" or "NazwaFirmy"));
    }

    // ---- going through the tree ----

    private void Contents(Node node, Flow flow, int level, int indent, List<Node>? parts = null)
    {
        parts ??= Parts(node);
        foreach (var attribute in node.Attributes)
            if (FieldOf(attribute) is not { Hidden: true } && !IsMark(attribute)) Fact(flow, attribute, indent, Value(attribute));
        _shown[node.Number] = true;
        if (node.HasText)
        {
            if (node.IsLeaf) Fact(flow, node, indent, Written(node, node.Said!));
            else Long(flow, Say("Tekst", "Text"), node.Text);
        }

        Section? within = null;
        for (var i = 0; i < parts.Count;)
        {
            var part = parts[i];
            if (part.Within != within)
            {
                if (part.Within is { } next && TryMatrix(parts, ref i, flow, within, indent, out within)) continue;
                Enter(flow, part.Within, within, indent);
                within = part.Within;
            }
            var inside = indent + (within is null ? 0 : 1);
            i = part.IsLeaf ? Leaf(parts, i, flow, inside) : Branch(parts, i, flow, level, inside);
        }
    }

    /// <summary>The titles of the sections that begin here.</summary>
    private void Enter(Flow flow, Section? section, Section? from, int indent)
    {
        if (section is null) return;
        for (var at = from; at is not null; at = at.Above)
            if (at == section) return;
        Enter(flow, section.Above, from, indent);
        flow.Tell(new Line_(indent, null, Noted(TextOf(section), "", LongestLabel), null, true, false, false));
    }

    private string TextOf(Section section) => Label.Calm(Label.Of(section.Words.In(IsPolish ? "pl" : "en"), "", null).Text);

    private int Leaf(List<Node> parts, int i, Flow flow, int indent)
    {
        var node = parts[i];
        if (!node.HasText && node.Kind is { Slots.Length: > 0 } && IsEmpty(node))
        {
            Sweep(node); // a box with nothing in it
            return i + 1;
        }
        if (Ministry.Split(LabelOf(node).Text) is not null && IsNumber(node) && Grid(parts, i, flow) is > 0 and var end) return end;
        if (IsFile(node))
        {
            Fact(flow, node, indent, File(node));
            return i + 1;
        }
        // One name with several values is one field.
        var last = i + 1;
        while (last < parts.Count && parts[last].IsLeaf && parts[last].Name == node.Name && ReferenceEquals(parts[last].Known, node.Known) && parts[last].Within == node.Within && !IsFile(parts[last])) last++;
        if (last - i == 1 && node.Text.Length <= LongText && !node.Text.AsSpan().Trim().Contains('\n'))
        {
            Fact(flow, node, indent, Value(node));
            return last;
        }
        if (last - i > 1 && parts.GetRange(i, last - i) is var all && all.Sum(one => one.Text.Length) <= LongText)
        {
            Fact(flow, node, indent, string.Join(IsNumber(node) ? "; " : "\n", all.Select(Value).ToList()));
            return last;
        }
        for (var start = i; i < last; i++)
        {
            var one = parts[i];
            var value = Value(one);
            var isPlain = one.Kind is null or { Values: null, Basis: Basis.Text };
            Long(flow, i > start ? null : (CodeOf(one) is { } code ? $"{code}  " : "") + Named(one, LongestLabel), isPlain ? Lines(one.Text) + Behind(one) : value);
        }
        return last;
    }

    /// <summary>A text that is too long to stand beside its name.</summary>
    private void Long(Flow flow, string? label, string text)
    {
        var body = new Paragraph(text);
        flow.Add(label is null ? body : new Column(new Paragraph(label) { Style = new() { Size = 8, Colour = Grey }, KeepWithNext = true }, body) { Gap = 1.5 });
    }

    private int Branch(List<Node> parts, int i, Flow flow, int level, int indent)
    {
        var node = parts[i];
        if (IsEmpty(node))
        {
            Sweep(node);
            return i + 1;
        }
        if (Ministry.IsWrapper(node.Local))
        {
            if (OneLine(node) is { } said) Fact(flow, node, indent, said);
            else Contents(node, flow, level, indent);
            return i + 1;
        }
        if (IsPosition(node)) return Statement(parts, i, flow);
        if (Beside(parts, i, flow)) return i + 2;

        var last = i + 1;
        while (last < parts.Count && parts[last].Name == node.Name && ReferenceEquals(parts[last].Known, node.Known) && !parts[last].IsLeaf) last++;
        if ((last - i > 1 || node.Known is { IsMany: true }) && Records(parts[i..last], flow, level)) return last;
        for (var number = 1; i < last; i++, number++) One(parts[i], last - i > 1 || number > 1 ? number : 0, flow, level, indent);
        return last;
    }

    /// <summary>Marks what says nothing as seen.</summary>
    private void Sweep(Node node)
    {
        _shown[node.Number] = true;
        foreach (var part in node.Elements) Sweep(part);
    }

    private void One(Node node, int number, Flow flow, int level, int indent)
    {
        // Some have one thing in them that is called the same, and that is one field.
        if (node.Elements is [{ IsLeaf: true } only] && !node.HasText && !IsFile(only) && only.Text.Length <= LongText && node.Attributes.TrueForAll(IsMark) && FieldOf(only) is null && (Words(only) is null || LabelOf(only).Text == LabelOf(node).Text))
        {
            _shown[node.Number] = true;
            flow.Tell(new(indent, CodeOf(node) ?? CodeOf(only), Named(node, LongestLabel), Value(only), false, IsAmount(only), false));
            return;
        }
        if (OneLine(node) is { } said)
        {
            Fact(flow, node, indent, said);
            return;
        }
        if (number == 0 && IsBare(node))
        {
            Contents(node, flow, level, indent);
            return;
        }
        var role = node.Attribute("rola");
        var title = role ?? LabelOf(node).Text;
        title = Label.Calm(title);
        if (role is null) title = Noted(title, CodeOf(node) ?? node.Local, LongestTitle);
        if (number > 0) title += $" ({number})";
        if (level > 2 || IsSmall(node) && (level > 1 || flow.HasLines))
        {
            flow.Tell(new Line_(indent, null, title, null, true, false, false));
            Contents(node, flow, level + 1, indent + 1);
            return;
        }
        flow.Add(Section(title, level + 1));
        Contents(node, flow, level + 1, 0);
    }

    /// <summary>Whether a few short fields are all that is in it.</summary>
    private static bool IsSmall(Node node)
    {
        var left = 8;
        return Fits(node, 3);

        bool Fits(Node at, int depth)
        {
            foreach (var part in at.Elements)
                if (!part.IsLeaf ? depth == 0 || IsPosition(part) || part.Known is { IsMany: true } || !Fits(part, depth - 1) : --left < 0 || part.Text.Length > LongText) return false;
            return true;
        }
    }

    // ---- who it is about ----

    /// <summary>Two parties, such as who pays and who is paid, side by side.</summary>
    private bool Beside(List<Node> parts, int i, Flow flow)
    {
        if (i + 1 >= parts.Count || !IsParty(parts[i]) || !IsParty(parts[i + 1]) || parts[i].Name == parts[i + 1].Name) return false;
        flow.Add(new Row(Party(parts[i]), Party(parts[i + 1])) { Gap = 22 });
        return true;

        static bool IsParty(Node node) => node.Local.StartsWith("Podmiot", StringComparison.Ordinal) && node.Local.Length == 8 && !node.IsLeaf;

        Column Party(Node node)
        {
            var inside = new Flow(this, 122);
            Contents(node, inside, 3, 0);
            return new([Section(node.Attribute("rola") ?? Named(node, LongestTitle), 2), .. inside.Blocks()]) { Gap = 3 };
        }
    }
}
