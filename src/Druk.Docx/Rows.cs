using System.Xml.Linq;

namespace Druk.Docx;

// Whole rows of tables that come or go (ISO/IEC 29500-1, 17.13.5.12 and 17.13.5.16).
internal sealed partial class Reviser
{
    /// <summary>What is to happen to a row and next to it.</summary>
    private sealed class RowPlan(WordFile.Spot spot, int first)
    {
        public WordFile.Spot Spot { get; } = spot;

        /// <summary>The number of the first paragraph in it.</summary>
        public int First { get; } = first;

        public List<(int Edit, XElement Like)> Before { get; } = [];

        public List<(int Edit, XElement Like)> After { get; } = [];

        public bool IsGone { get; set; }
    }

    private readonly Dictionary<XElement, RowPlan> _rows = [];

    /// <summary>The row in which a paragraph stands, or nothing and a problem.</summary>
    private XElement? RowOf(int edit, int number)
    {
        if (file.Paragraphs[number - 1].Cell is null) Wrong(WordProblemKind.Table, edit, $"Paragraph {number} does not stand in a table.");
        else if (file.Spots[number - 1].Element.Ancestors(_w + "tr").First() is var row && row.Parent!.Name != _w + "tbl") Wrong(WordProblemKind.Locked, edit, $"The row with paragraph {number} stands in a control that holds rows.");
        else return row;
        return null;
    }

    /// <summary>The cells of a row, without those of tables inside of it.</summary>
    private List<XElement> CellsOf(XElement row) => [.. row.Descendants(_w + "tc").Where(cell => cell.Ancestors(_w + "tr").First() == row)];

    private bool GoesOn(XElement cell) => cell.Element(_w + "tcPr")?.Element(_w + "vMerge") is { } merged && (string?)merged.Attribute(_w + "val") != "restart";

    private XElement? RowBehind(XElement row) => row.ElementsAfterSelf(_w + "tr").FirstOrDefault();

    private RowPlan PlanOf(XElement row, int number)
    {
        if (_rows.TryGetValue(row, out var plan)) return plan;
        while (number > 1 && file.Spots[number - 2].Element.Ancestors(_w + "tr").FirstOrDefault() == row) number--;
        return _rows[row] = new(file.Spots[number - 1], number);
    }

    private void Prepare(int index, WordEdit.InsertRow edit)
    {
        if (RowOf(index, edit.Paragraph) is not { } row) return;
        var behind = RowBehind(row);
        var isHeader = row.Element(_w + "trPr")?.Element(_w + "tblHeader") is not null;
        var like = edit.Like is { } number ? RowOf(index, number) : isHeader && behind is not null ? behind : row;
        if (like is null) return;
        if (like.Parent != row.Parent)
        {
            Wrong(WordProblemKind.Table, index, $"Paragraph {edit.Like} stands in another table than paragraph {edit.Paragraph}.");
            return;
        }
        var cells = CellsOf(like);
        if (cells.Count != edit.Cells.Count)
        {
            Wrong(WordProblemKind.Table, index, $"The row that the new one is like has {cells.Count} cells, and the new one {edit.Cells.Count}.");
            return;
        }
        // Between two rows over which one cell reaches, the new row has a part of that cell, and nothing can stand there.
        var next = (edit.Before ? row : behind) is { } its ? CellsOf(its) : [];
        if (next.Exists(GoesOn) && (next.Count != cells.Count || next.Where((cell, i) => GoesOn(cell) && edit.Cells[i].Length > 0).Any()))
        {
            Wrong(WordProblemKind.Table, index, "A cell reaches over both rows between which the new one is to stand, so that cell of the new row has to be empty, and it needs as many cells as they have.");
            return;
        }
        var plan = PlanOf(row, edit.Paragraph);
        (edit.Before ? plan.Before : plan.After).Add((index, like));
    }

    private void Prepare(int index, WordEdit.DeleteRow edit)
    {
        if (RowOf(index, edit.Paragraph) is not { } row) return;
        if (row.Descendants(_w + "tbl").Any()) Wrong(WordProblemKind.Locked, index, $"In the row with paragraph {edit.Paragraph} stands another table.");
        else if (RowBehind(row) is { } behind && CellsOf(behind).Exists(GoesOn) && CellsOf(row).Exists(cell => cell.Element(_w + "tcPr")?.Element(_w + "vMerge") is { } merged && (string?)merged.Attribute(_w + "val") == "restart"))
            Wrong(WordProblemKind.Table, index, $"A cell in the row with paragraph {edit.Paragraph} reaches over the next one, which would lose it.");
        else
        {
            var plan = PlanOf(row, edit.Paragraph);
            if (plan.IsGone) Wrong(WordProblemKind.Clash, index, $"Another edit takes the row with paragraph {edit.Paragraph} out.");
            plan.IsGone = true;
            var speaker = plan.First; // the paragraph that the comment is on
            if (edit.Comment is not null)
                while (speaker <= file.Paragraphs.Count && file.Spots[speaker - 1].Element.Ancestors(_w + "tr").FirstOrDefault() == row && (file.Paragraphs[speaker - 1].Place == WordPlace.TextBox || IsInPlain(speaker))) speaker++;
            if (speaker > file.Paragraphs.Count || file.Spots[speaker - 1].Element.Ancestors(_w + "tr").FirstOrDefault() != row)
                Wrong(WordProblemKind.Locked, index, $"All of the row with paragraph {edit.Paragraph} stands in controls for a plain text, a date or a choice, and Word allows no comment in them. Leave the comment out.");
            for (var number = plan.First; number <= file.Paragraphs.Count && file.Spots[number - 1].Element.Ancestors(_w + "tr").FirstOrDefault() == row; number++)
            {
                if (file.Paragraphs[number - 1].Place == WordPlace.TextBox) continue;
                if (file.Paragraphs[number - 1].Lock is { } reason && reason != WordFile.Covered)
                {
                    Wrong(WordProblemKind.Locked, index, $"Paragraph {number} in that row cannot be changed. {reason}");
                    return;
                }
                if (!_plans.TryGetValue(number, out var its)) _plans[number] = its = new();
                if (its.Gone >= 0 || its.Whole >= 0 || its.Parts.Count > 0 || its.Before.Count > 0 || its.After.Count > 0) Wrong(WordProblemKind.Clash, index, $"Another edit changes paragraph {number}, which goes with its row.");
                (its.Gone, its.IsRow, its.IsQuiet) = (index, true, number != speaker);
            }
        }
    }

    /// <summary>What has to be written for the rows, besides the paragraphs in those that go.</summary>
    private void Rows(Dictionary<OpenPart, List<(int, int, string)>> changed)
    {
        foreach (var (row, plan) in _rows.OrderBy(one => one.Value.First))
        {
            ct.ThrowIfCancellationRequested();
            var part = plan.Spot.Part;
            if (!changed.TryGetValue(part, out var places)) changed[part] = places = [];
            var (from, to) = part.Place(row);
            var moved = part.Moved(row);
            if (plan.Before.Count > 0 && moved.Before > 0 || plan.After.Count > 0 && moved.Behind > 0)
                Wrong(WordProblemKind.Locked, (plan.Before.Count > 0 && moved.Before > 0 ? plan.Before[0] : plan.After[0]).Item1, $"What stood beside the row with paragraph {plan.First} has been moved to another place in this file, and Word takes away all that stands where it was. Put the new row in somewhere else.");
            foreach (var (edit, like) in plan.Before) places.Add((from, from, OpenPart.Write(NewRow(edit, like, row), row.Parent!)));
            if (plan.IsGone)
            {
                var look = row.Element(_w + "trPr") is { } its ? new XElement(its) : new(_w + "trPr");
                if (look.Element(_w + "trPrChange") is { } last) last.AddBeforeSelf(Signed("del"));
                else look.Add(Signed("del"));
                var (start, end) = row.Element(_w + "trPr") is { } old ? part.Place(old) : row.Element(_w + "tblPrEx") is { } more ? (part.Place(more).To, part.Place(more).To) : (part.Inside(row), part.Inside(row));
                places.Add((start, end, OpenPart.Write(look, row)));
            }
            var behind = RowBehind(row);
            foreach (var (edit, like) in plan.After) places.Add((to, to, OpenPart.Write(NewRow(edit, like, behind), row.Parent!)));
        }
    }

    /// <param name="index">The edit that asks for it.</param>
    /// <param name="like">The row whose look it takes.</param>
    /// <param name="next">The row that comes behind it.</param>
    private XElement NewRow(int index, XElement like, XElement? next)
    {
        var edit = (WordEdit.InsertRow)edits[index];
        var made = new XElement(_w + "tr");
        if (like.Element(_w + "tblPrEx") is { } more) made.Add(Without(more, "tblPrExChange"));
        var look = like.Element(_w + "trPr") is { } its ? Without(its, "tblHeader", "cnfStyle", "ins", "del", "trPrChange") : new(_w + "trPr");
        look.Add(Signed("ins"));
        made.Add(look);
        var behind = next is null ? [] : CellsOf(next);
        var cells = CellsOf(like);
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = new XElement(_w + "tc");
            var goes = behind.Count == cells.Count && GoesOn(behind[i]);
            if (cells[i].Element(_w + "tcPr") is var old && (old is not null || goes))
            {
                var frame = old is null ? new(_w + "tcPr") : Without(old, "vMerge", "cellIns", "cellDel", "cellMerge", "tcPrChange");
                if (goes)
                    if (frame.Elements().LastOrDefault(one => one.Name.Namespace == _w && one.Name.LocalName is "cnfStyle" or "tcW" or "gridSpan" or "hMerge") is { } last) last.AddAfterSelf(new XElement(_w + "vMerge"));
                    else frame.AddFirst(new XElement(_w + "vMerge"));
                cell.Add(frame);
            }
            var paragraph = new XElement(_w + "p");
            var text = Clean(edit.Cells[i]);
            XElement? said = null;
            if (cells[i].Descendants(_w + "p").FirstOrDefault() is { } model)
            {
                if (LookOf(model) is { } shape) paragraph.Add(shape);
                if (text.Length > 0) said = Inserted(text, Usual(model), paragraph);
            }
            else if (text.Length > 0) said = Inserted(text, null, paragraph);
            Mark(paragraph, "ins");
            if (said is not null) paragraph.Add(said);
            if (i == 0 && edit.Comment is { } comment) Speak(paragraph, said is null ? [] : [said], comment);
            cell.Add(paragraph);
            made.Add(cell);
        }
        return made;
    }

    private XElement Without(XElement element, params ReadOnlySpan<string> names)
    {
        element = new(element);
        foreach (var name in names) element.Elements(_w + name).Remove();
        return element;
    }
}
