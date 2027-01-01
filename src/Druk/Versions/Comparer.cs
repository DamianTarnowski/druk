using System.Text;
using Druk.Layout;

namespace Druk.Versions;

/// <summary>
/// Puts two versions of a document into one that shows what came and what went. Blocks are matched first, by how many words they share, and then the words inside
/// those that match. What takes too much work to match in detail is shown as gone and new as a whole, which is right as well, only less helpful.
/// </summary>
internal sealed class Comparer
{
    /// <summary>How much of 1000 two blocks have to have in common to be versions of one another.</summary>
    public const int Alike = 400;

    private const int MostPairs = 4_000_000;

    private readonly Document _older, _newer;
    private readonly TextChange _came, _went;
    private readonly Prints _before, _after;
    private readonly Eraser _eraser;
    private readonly List<DocumentChange> _changes = [];
    private bool _isTruncated;
    private readonly List<string> _path = [];
    private long _left = 400_000_000; // about two seconds
    private string? _section;
    private int _quiet, _depth;
    private PageSetup _was = new(), _is = new(); // the pages that both versions have at this place

    public Comparer(Document older, Document newer, string? author, DateTimeOffset? time)
    {
        var settler = new Settler(ChangeKind.Deleted);
        (_older, _newer) = (settler.Write(older), settler.Write(newer));
        (_came, _went) = (new(ChangeKind.Inserted) { Author = author, Time = time }, new(ChangeKind.Deleted) { Author = author, Time = time });
        var same = new Dictionary<object, int>();
        (_before, _after) = (new(_older, same), new(_newer, same));
        _eraser = new(_before);
    }

    public Comparison Compare()
    {
        (_was, _is) = (_older.Page ?? new(), _newer.Page ?? new());
        var page = Setup(_was, _is, nameof(Document.Page));
        _section = null;
        var body = Blocks(_older.Body, _newer.Body, nameof(Document.Body));
        return new(_newer with { Page = page, Body = body }, Fixed<DocumentChange>.Of(_changes)) { IsTruncated = _isTruncated };
    }

    /// <summary>New pages with the headers and footers of both versions. The same object when nothing has changed in those.</summary>
    private PageSetup Setup(PageSetup before, PageSetup after, string name)
    {
        if (ReferenceEquals(before, after)) return after;
        var same = true;
        _path.Add(name);
        var made = after with
        {
            Header = Edge(before.Header, after.Header, nameof(PageSetup.Header)),
            Footer = Edge(before.Footer, after.Footer, nameof(PageSetup.Footer)),
            FirstHeader = Edge(before.FirstHeader, after.FirstHeader, nameof(PageSetup.FirstHeader)),
            FirstFooter = Edge(before.FirstFooter, after.FirstFooter, nameof(PageSetup.FirstFooter)),
            EvenHeader = Edge(before.EvenHeader, after.EvenHeader, nameof(PageSetup.EvenHeader)),
            EvenFooter = Edge(before.EvenFooter, after.EvenFooter, nameof(PageSetup.EvenFooter)),
        };
        _path.RemoveAt(_path.Count - 1);
        return same ? after : made;

        Block? Edge(Block? one, Block? other, string where)
        {
            var both = Content(one, other, where);
            same &= ReferenceEquals(both, other);
            return both;
        }
    }

    /// <summary>
    /// A break with new pages behind it in one of the versions. The other one goes on with those it has, or has others there, and what differs in their headers and footers
    /// is shown on the new pages.
    /// </summary>
    private PageBreak? Turn(PageBreak? before, PageBreak? after)
    {
        if ((before?.Page ?? after?.Page) is null) return after;
        (_was, _is) = (before?.Page ?? _was, after?.Page ?? _is);
        var page = Setup(_was, _is, nameof(PageBreak.Page));
        return after is null || ReferenceEquals(page, _is) ? after : after with { Page = page };
    }

    /// <summary>One block after another, in both versions.</summary>
    private List<Block> Blocks(IReadOnlyList<Block> before, IReadOnlyList<Block> after, string name)
    {
        var (old, now) = (before.Where(block => block is not null).ToArray(), after.Where(block => block is not null).ToArray());
        var made = new List<Block>(now.Length);
        foreach (var (i, j) in Match(Array.ConvertAll(old, _before.Of), Array.ConvertAll(now, _after.Of)))
        {
            _path.Add($"{name}[{made.Count}]");
            if (i < 0) made.Add(Came(now[j]));
            else if (j < 0) { if (Went(old[i]) is { } gone) made.Add(gone); }
            else made.Add(Merge(old[i], now[j]));
            _path.RemoveAt(_path.Count - 1);
        }
        return made;
    }

    /// <summary>What stands alone in its place, such as in a cell. There one text is always another version of the other.</summary>
    private Block? Content(Block? before, Block? after, string name)
    {
        if (before is null && after is null || ReferenceEquals(before, after)) return after;
        _path.Add(name);
        Block? made;
        if (before is null) made = Came(after!);
        else if (after is null) made = Went(before);
        else if (_before.Of(before).Kind == _after.Of(after).Kind && (after is not (Image or QrCode or Barcode or Drawing or Canvas) || _before.Of(before).Sum == _after.Of(after).Sum)) made = Merge(before, after);
        else made = Went(before) is { } gone ? new Column(gone, Came(after)) : Came(after);
        _path.RemoveAt(_path.Count - 1);
        return made;
    }

    private Block Came(Block block)
    {
        if (block is Heading heading) _section = _after.Title(heading);
        if (block is PageBreak turn) return Turn(null, turn)!;
        if (block is Contents or Spacer or Rule) return block;
        Tell("", _after, block);
        return Signed(block, _came);
    }

    private Block? Went(Block block)
    {
        if (block is PageBreak turn) return Turn(turn, null);
        if (_eraser.Block(block) is not { } gone) return null;
        if (block is Heading heading) _section = _before.Title(heading);
        if (block is Spacer or Rule) return null;
        Tell(null, _before, block);
        return Signed(gone, _went);
    }

    /// <summary>Marks a whole block. One that has no style of its own gets something around it that has.</summary>
    private static Block Signed(Block block, TextChange change)
    {
        return block switch
        {
            Paragraph one => one with { Style = On(one.Style) },
            Heading one => one with { Style = On(one.Style) },
            Column one => one with { Style = On(one.Style) },
            MultiColumn one => one with { Style = On(one.Style) },
            List one => one with { Style = On(one.Style) },
            Frame one => one with { Style = On(one.Style) },
            Table one => one with { Style = On(one.Style) },
            _ => new Column(block with { SpaceBefore = 0, SpaceAfter = 0, KeepWithNext = false })
            {
                Style = On(null),
                SpaceBefore = block.SpaceBefore,
                SpaceAfter = block.SpaceAfter,
                KeepWithNext = block.KeepWithNext,
            },
        };

        TextStyle On(TextStyle? style) => (style ?? new()) with { Change = change };
    }

    /// <summary>Two versions of one block.</summary>
    private Block Merge(Block before, Block after)
    {
        if (after is Heading title) _section = _after.Title(title);
        if (after is PageBreak turn) return Turn((PageBreak)before, turn)!;
        if (ReferenceEquals(before, after) || _before.Of(before).Sum == _after.Of(after).Sum)
        {
            Pass(after);
            return after;
        }
        if (++_depth > Builder.Deepest)
        {
            _depth--;
            return after;
        }
        var made = after switch
        {
            Paragraph one => one with { Content = Text(Said(before), one.Content) },
            Heading one => one with { Content = Text(Said(before), one.Content) },
            Column one => one with { Blocks = Blocks(((Column)before).Blocks, one.Blocks, nameof(Column.Blocks)) },
            MultiColumn one => one with { Blocks = Blocks(((MultiColumn)before).Blocks, one.Blocks, nameof(MultiColumn.Blocks)) },
            List one => Points((List)before, one),
            Frame one => one with { Content = Content(((Frame)before).Content, one.Content, nameof(Frame.Content)) ?? new Column() },
            Row one => one with { Items = [.. one.Items.Select((item, i) => Part(((Row)before).Items[i], item, $"{nameof(Row.Items)}[{i}]"))] },
            FirstThatFits one => Variants((FirstThatFits)before, one),
            Table one => Rows((Table)before, one),
            _ => after,
        };
        _depth--;
        return made;

        RowItem Part(RowItem? one, RowItem? other, string name) => Content(one?.Content, other?.Content, name) is var content && (other ?? one) is { } item ? item with { Content = content ?? new Column() } : null!;

        static IReadOnlyList<Inline> Said(Block block) => block is Heading heading ? heading.Content : ((Paragraph)block).Content;
    }

    /// <summary>Marks of another kind are told of, since other places may speak of point 2, although they cannot be shown beside each other.</summary>
    private List Points(List before, List after)
    {
        if (Prints.Shape(before) != Prints.Shape(after))
        {
            _path.Add(nameof(List.Marker));
            Tell(Prints.Mark(before), Prints.Mark(after));
            _path.RemoveAt(_path.Count - 1);
        }
        return after with { Items = Blocks(before.Items, after.Items, nameof(List.Items)) };
    }

    /// <summary>Only one of them is printed, so only the first is told of.</summary>
    private FirstThatFits Variants(FirstThatFits before, FirstThatFits after)
    {
        var made = new Block[after.Variants.Count];
        for (var i = 0; i < made.Length; i++)
        {
            if (i > 0) _quiet++;
            made[i] = Content(before.Variants[i], after.Variants[i], $"{nameof(FirstThatFits.Variants)}[{i}]") ?? new Column();
            if (i > 0) _quiet--;
        }
        return after with { Variants = made };
    }

    /// <summary>Remembers the last heading in a block in which nothing changed.</summary>
    private void Pass(Block block)
    {
        if (block is Column or MultiColumn or Frame && block is var outer)
            foreach (var inside in Chapters.Inside(outer))
                if (inside is Heading heading) _section = _after.Title(heading);
    }

    private Table Rows(Table before, Table after)
    {
        var (header, _, _) = Rows(before.Header, after.Header, nameof(Table.Header));
        var (rows, old, now) = Rows(before.Rows, after.Rows, nameof(Table.Rows));
        var made = after with { Header = header, Rows = rows };
        if ((before.Footer ?? after.Footer) is null) return made;
        // It is told of once, for the whole table. On the pages it may speak of a part, and then both versions speak of the rows that are there.
        Foot(new(0, rows.Count, true));
        return made with
        {
            Footer = part =>
            {
                lock (_path)
                {
                    (_quiet, _left) = (_quiet + 1, 10_000_000); // as much every time, so that the same part always gets the same
                    var foot = Foot(part);
                    _quiet--;
                    return foot;
                }
            },
        };

        IReadOnlyList<TableRow> Foot(TablePart part) => Rows(
            before.Footer?.Invoke(new(old[part.First], old[part.End], part.IsLast)) ?? [], after.Footer?.Invoke(new(now[part.First], now[part.End], part.IsLast)) ?? [], nameof(Table.Footer)).Rows;
    }

    /// <summary>The rows of both versions, and how many of each stand before every one of them.</summary>
    private (IReadOnlyList<TableRow> Rows, int[] Old, int[] Now) Rows(IReadOnlyList<TableRow> before, IReadOnlyList<TableRow> after, string name)
    {
        // Rows that a cell holds together come and go together.
        var (groups, others) = (Groups(before), Groups(after));
        var made = new List<TableRow>(after.Count);
        var (old, now) = (new List<int> { 0 }, new List<int> { 0 });
        foreach (var (i, j) in Match(Of(_before, before, groups), Of(_after, after, others)))
        {
            var (from, to) = i < 0 ? (0, 0) : groups[i];
            var (start, end) = j < 0 ? (0, 0) : others[j];
            for (var k = 0; k < Math.Max(to - from, end - start); k++)
            {
                _path.Add($"{name}[{made.Count}]");
                var row = i < 0 ? Came(after[start + k]) : j < 0 ? Went(before[from + k]) : Merge(before[from + k], after[start + k]);
                _path.RemoveAt(_path.Count - 1);
                made.Add(row);
                old.Add(old[^1] + (i < 0 ? 0 : 1));
                now.Add(now[^1] + (j < 0 ? 0 : 1));
            }
        }
        return (made, [.. old], [.. now]);

        static Print[] Of(Prints prints, IReadOnlyList<TableRow> rows, List<(int From, int To)> groups)
        {
            var all = prints.Rows(rows).ToArray();
            return [.. groups.Select(group => group.To == group.From + 1 ? all[group.From] : Prints.Join(string.Join(';', all[group.From..group.To].Select(one => one.Kind)), null, all[group.From..group.To]))];
        }

        static List<(int From, int To)> Groups(IReadOnlyList<TableRow> rows)
        {
            var groups = new List<(int, int)>();
            for (int from = 0, to; from < rows.Count; from = to)
            {
                to = from + 1;
                for (var row = from; row < to; row++)
                    foreach (var cell in rows[row]?.Cells ?? []) if (cell is { Rows: > 1 }) to = (int)Math.Min(rows.Count, Math.Max(to, (long)row + cell.Rows));
                groups.Add((from, to));
            }
            return groups;
        }
    }

    private TableRow Came(TableRow row)
    {
        if (row is null) return row!;
        Tell("", string.Join(" | ", row.Cells.Select(cell => Words(_after, cell?.Content))));
        return row with { Style = (row.Style ?? new()) with { Change = _came } };
    }

    private TableRow Went(TableRow row)
    {
        if (row is null) return row!;
        Tell(string.Join(" | ", row.Cells.Select(cell => Words(_before, cell?.Content))), "");
        var gone = _eraser.Erase(row);
        return gone with { Style = (gone.Style ?? new()) with { Change = _went }, GroupLevel = 0 };
    }

    private TableRow Merge(TableRow before, TableRow after)
    {
        if (before is null || after is null || ReferenceEquals(before, after)) return after!;
        Cell[]? cells = null;
        for (var i = 0; i < after.Cells.Count; i++)
        {
            var (one, other) = (before.Cells[i], after.Cells[i]);
            if (one is null || other is null || Content(one.Content, other.Content, $"{nameof(TableRow.Cells)}[{i}]") is var content && ReferenceEquals(content, other.Content)) continue;
            cells ??= [.. after.Cells];
            cells[i] = other with { Content = content };
        }
        return cells is null ? after : after with { Cells = cells };
    }

    /// <summary>Which of the old goes with which of the new, in the order they are shown in. One without a counterpart has -1 on the other side.</summary>
    private List<(int Old, int New)> Match(Print[] old, Print[] now)
    {
        var pairs = new List<(int, int)>(Math.Max(old.Length, now.Length));
        Match(0, old.Length, 0, now.Length, 0);
        // What came stands behind what went, so that a new text follows the one it replaces.
        for (int from = 0, to; from < pairs.Count; from = to)
        {
            to = from + 1;
            if (pairs[from] is var (i, j) && i >= 0 && j >= 0) continue;
            while (to < pairs.Count && (pairs[to].Item1 < 0 || pairs[to].Item2 < 0)) to++;
            var run = pairs[from..to];
            var at = from;
            foreach (var one in run) if (one.Item2 < 0) pairs[at++] = one;
            foreach (var one in run) if (one.Item1 < 0) pairs[at++] = one;
        }
        return pairs;

        void Match(int i, int iEnd, int j, int jEnd, int depth)
        {
            for (; i < iEnd && j < jEnd && Equal(i, j); i++, j++) pairs.Add((i, j));
            var tail = 0;
            while (i < iEnd && j < jEnd && Equal(iEnd - 1, jEnd - 1)) (iEnd, jEnd, tail) = (iEnd - 1, jEnd - 1, tail + 1);
            var (rows, columns) = (iEnd - i, jEnd - j);
            if (rows == 0 || columns == 0 || depth > 0 || !Anchor(i, iEnd, j, jEnd)) Between(i, iEnd, j, jEnd);
            for (var k = 0; k < tail; k++) pairs.Add((iEnd + k, jEnd + k));
        }

        bool Equal(int i, int j) => old[i].Kind == now[j].Kind && old[i].Sum == now[j].Sum;

        // Divides at blocks that stand once in both versions and are the same, in the longest row of them that keeps its order.
        bool Anchor(int i, int iEnd, int j, int jEnd)
        {
            var places = new Dictionary<(string, (UInt128, UInt128)), (int Old, int New, int Olds, int News)>();
            for (var k = i; k < iEnd; k++) places[Key(old[k])] = places.GetValueOrDefault(Key(old[k])) is var place ? (k, place.New, place.Olds + 1, place.News) : default;
            for (var k = j; k < jEnd; k++) if (places.TryGetValue(Key(now[k]), out var place)) places[Key(now[k])] = (place.Old, k, place.Olds, place.News + 1);
            var once = places.Values.Where(place => place is { Olds: 1, News: 1 }).OrderBy(place => place.Old).ToArray();
            if (once.Length == 0) return false;
            var (ends, before) = (new List<int>(), new int[once.Length]); // the last of the best row of each length, and what stands before each
            for (var k = 0; k < once.Length; k++)
            {
                int low = 0, high = ends.Count;
                while (low < high && (low + high) / 2 is var middle) if (once[ends[middle]].New < once[k].New) low = middle + 1; else high = middle;
                before[k] = low == 0 ? -1 : ends[low - 1];
                if (low == ends.Count) ends.Add(k);
                else ends[low] = k;
            }
            var chosen = new Stack<int>();
            for (var k = ends[^1]; k >= 0; k = before[k]) chosen.Push(k);
            foreach (var k in chosen)
            {
                Match(i, once[k].Old, j, once[k].New, 1);
                pairs.Add((once[k].Old, once[k].New));
                (i, j) = (once[k].Old + 1, once[k].New + 1);
            }
            Match(i, iEnd, j, jEnd, 1);
            return true;

            static (string, (UInt128, UInt128)) Key(Print print) => (print.Kind, print.Sum);
        }

        // The best way to pair the rest: as much in common as there can be, in one order.
        void Between(int i, int iEnd, int j, int jEnd)
        {
            var (rows, columns) = (iEnd - i, jEnd - j);
            if (rows == 0 || columns == 0 || (long)rows * columns > MostPairs || _left < (long)rows * columns)
            {
                for (var k = 0; k < rows; k++) pairs.Add((i + k, -1));
                for (var k = 0; k < columns; k++) pairs.Add((-1, j + k));
                return;
            }
            var ways = new byte[rows * columns];
            var (above, here) = (new long[columns + 1], new long[columns + 1]);
            for (var row = 1; row <= rows; row++)
            {
                for (var column = 1; column <= columns; column++)
                {
                    var (one, other) = (old[i + row - 1], now[j + column - 1]);
                    _left -= 2 + (one.Kind == other.Kind ? Math.Min(one.Words.Length, other.Words.Length) : 0);
                    var alike = _left < 0 ? one.Kind == other.Kind && one.Sum == other.Sum ? 1000 : 0 : Weight(one, other);
                    var (best, way) = above[column] >= here[column - 1] ? (above[column], (byte)1) : (here[column - 1], (byte)2);
                    if (alike > 0 && above[column - 1] + alike > best) (best, way) = (above[column - 1] + alike, 3);
                    here[column] = best;
                    ways[(row - 1) * columns + column - 1] = way;
                }
                (above, here) = (here, above);
            }
            var found = new Stack<(int, int)>();
            while (rows > 0 || columns > 0)
                switch (rows == 0 ? 2 : columns == 0 ? 1 : ways[(rows - 1) * (jEnd - j) + columns - 1])
                {
                    case 1:
                        found.Push((i + --rows, -1));
                        break;
                    case 2:
                        found.Push((-1, j + --columns));
                        break;
                    default:
                        found.Push((i + --rows, j + --columns));
                        break;
                }
            pairs.AddRange(found);
        }

        static int Weight(Print one, Print other)
        {
            if (one.Kind != other.Kind) return 0;
            if (one.Kind is nameof(Contents) or nameof(Spacer) or nameof(Rule) or nameof(PageBreak)) return 1;
            if (one.Id is not null && one.Id == other.Id && one.Words.Length + other.Words.Length > 0) return 2000; // whoever named them says that they are one
            return one.Likeness(other) is >= Alike and var alike ? alike : 0;
        }
    }

    /// <summary>The words of both versions of a text.</summary>
    private List<Inline> Text(IReadOnlyList<Inline> before, IReadOnlyList<Inline> after)
    {
        var (old, now) = (_before.Atoms(before), _after.Atoms(after));
        var writer = new TextWriter(_eraser, _came, _went);
        foreach (var (same, i, iEnd, j, jEnd) in Tidy(old, now, Runs(old, now)))
        {
            if (same)
            {
                for (var k = j; k < jEnd; k++) writer.Add(now[k], null);
                continue;
            }
            // A note whose words changed is still one note.
            var note = Enumerable.Range(i, iEnd - i).Where(k => old[k].Source is Footnote).ToArray() is [var mine] && Enumerable.Range(j, jEnd - j).Where(k => now[k].Source is Footnote).ToArray() is [var its]
                && AreOne((Footnote)old[mine].Source, (Footnote)now[its].Source) ? (Old: mine, New: its) : ((int Old, int New)?)null;
            Tell(string.Concat(Range(old, i, iEnd, _before)), string.Concat(Range(now, j, jEnd, _after)), string.Concat(Range(now, 0, now.Count, _after)));
            Changed(i, note?.Old ?? iEnd, j, note?.New ?? jEnd);
            if (note is not var (one, other)) continue;
            writer.Add(now[other] with { Source = Note((Footnote)old[one].Source, (Footnote)now[other].Source) }, null);
            Changed(one + 1, iEnd, other + 1, jEnd);
        }
        return writer.Finish();

        void Changed(int i, int iEnd, int j, int jEnd)
        {
            for (; i < iEnd; i++) writer.Add(old[i], ChangeKind.Deleted);
            for (; j < jEnd; j++) writer.Add(now[j], ChangeKind.Inserted);
        }

        bool AreOne(Footnote one, Footnote other) => one.Mark == other.Mark && _before.Of(new Paragraph(one.Content)).Likeness(_after.Of(new Paragraph(other.Content))) >= Alike;

        static IEnumerable<string> Range(List<Atom> atoms, int from, int to, Prints prints) => atoms.GetRange(from, to - from).Select(atom => Words(prints, atom));
    }

    private readonly Dictionary<Footnote, Footnote> _notes = new(ReferenceEqualityComparer.Instance);

    private Footnote Note(Footnote before, Footnote after)
    {
        if (_notes.TryGetValue(after, out var known)) return known;
        _quiet++;
        var made = after with { Content = Text(before.Content, after.Content) };
        _quiet--;
        return _notes[after] = made;
    }

    /// <summary>For texts that are not in a document of Druk.</summary>
    public Comparer() : this(new() { Font = null!, Body = [] }, new() { Font = null!, Body = [] }, null, null)
    {
    }

    /// <summary>What two texts have in common and what not, by their characters.</summary>
    /// <param name="before">The old one.</param>
    /// <param name="after">The new one.</param>
    /// <param name="verbatim">Whether it matters which space, dash or quotation mark it is.</param>
    /// <param name="all">Whether also little that they have in common counts, which would make changes hard to read.</param>
    public List<(bool Same, int Old, int OldEnd, int New, int NewEnd)> Texts(string before, string after, bool verbatim = false, bool all = false)
    {
        var (old, now) = (Atoms(before, verbatim, out var olds), Atoms(after, verbatim, out var news));
        var runs = Runs(old, now, prefersSame: !verbatim);
        return (all ? runs : Tidy(old, now, runs, prefersSame: !verbatim)).ConvertAll(run => (run.Same, olds[run.Old], olds[run.OldEnd], news[run.New], news[run.NewEnd]));

        // Every token, and where it begins; at the end also where the last one ends.
        static List<Atom> Atoms(string text, bool verbatim, out List<int> starts)
        {
            var (atoms, source) = (new List<Atom>(), new Text(""));
            starts = [0];
            for (var from = 0; from < text.Length; from = starts[^1])
            {
                starts.Add(Tokens.End(text, from));
                var said = text[from..starts[^1]];
                atoms.Add(new(verbatim ? said : Tokens.Plain(said), source, said, null));
            }
            return atoms;
        }
    }

    /// <summary>Which of the old texts goes with which of the new, in the order they are shown in. One without a counterpart has -1 on the other side.</summary>
    public List<(int Old, int New)> Texts(IReadOnlyList<(string Kind, string Text)> before, IReadOnlyList<(string Kind, string Text)> after)
    {
        return Match(Read(before, _before), Read(after, _after));

        static Print[] Read(IReadOnlyList<(string Kind, string Text)> texts, Prints prints) => [.. texts.Select(text => prints.Of(new Paragraph(text.Text)) with { Kind = text.Kind })];
    }

    /// <summary>What two texts have in common, as long as it can be: words count for more than what stands between them.</summary>
    /// <param name="old">The old one.</param>
    /// <param name="now">The new one.</param>
    /// <param name="prefersSame">Whether, of two that mean the same, the one counts for more that is the very same: a tab goes with a tab where there is also a space.</param>
    private List<(bool Same, int Old, int OldEnd, int New, int NewEnd)> Runs(List<Atom> old, List<Atom> now, bool prefersSame = false)
    {
        var runs = new List<(bool, int, int, int, int)>();
        int head = 0, iEnd = old.Count, jEnd = now.Count;
        // What is the very same at both ends, in a long text also what looks so, and only then a tab for which there is a space now, if the words beside them are the same as well.
        if (prefersSame) Trim((i, j, _) => old[i].Text == now[j].Text);
        if (prefersSame && IsLong()) Trim((i, j, _) => old[i].Text == now[j].Text || IsNear(old[i], now[j]));
        if (!prefersSame) Trim((_, _, _) => true);
        else if (IsLong()) Trim((i, j, step) => old[i].Text == now[j].Text || IsNear(old[i], now[j]) || i + step >= head && i + step < iEnd && j + step >= head && j + step < jEnd && old[i + step].Key == now[j + step].Key);
        if (head > 0) runs.Add((true, 0, head, 0, head));
        var (rows, columns) = (iEnd - head, jEnd - head);
        if (rows > 0 && columns > 0 && (long)rows * columns <= MostPairs && (_left -= (long)rows * columns) > 0)
        {
            // As numbers they are compared at once.
            var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            int[] Numbered(List<Atom> atoms, int count) => [.. atoms.GetRange(head, count).Select(atom => numbers.TryGetValue(atom.Key, out var number) ? number : numbers[atom.Key] = numbers.Count)];
            var (mine, its) = (Numbered(old, rows), Numbered(now, columns));
            var factor = prefersSame ? 2 : 1;
            var ways = new byte[rows * columns];
            // From the end, so that the way back goes forward.
            var (below, here) = (new int[columns + 1], new int[columns + 1]);
            for (var row = rows - 1; row >= 0; row--)
            {
                var worth = factor * (old[head + row] is var atom && atom.IsWord ? 2 + 2 * Math.Min(atom.Key.Length, 12) : 1);
                for (var column = columns - 1; column >= 0; column--)
                {
                    var (best, way) = below[column] >= here[column + 1] ? (below[column], (byte)1) : (here[column + 1], (byte)2);
                    if (mine[row] == its[column] && below[column + 1] + (!prefersSame ? worth : atom.Text == now[head + column].Text ? worth + 1 : IsNear(atom, now[head + column]) ? worth : 0) is var all && all >= best) (best, way) = (all, 3);
                    here[column] = best;
                    ways[row * columns + column] = way;
                }
                (below, here) = (here, below);
                here[columns] = 0;
            }
            for (int row = 0, column = 0; row < rows || column < columns;)
            {
                var (i, j) = (row, column);
                while (row < rows && column < columns && ways[row * columns + column] == 3) (row, column) = (row + 1, column + 1);
                if (row > i) runs.Add((true, head + i, head + row, head + j, head + column));
                (i, j) = (row, column);
                while ((row < rows || column < columns) && !(row < rows && column < columns && ways[row * columns + column] == 3))
                    if (column == columns || row < rows && ways[row * columns + column] == 1) row++;
                    else column++;
                if (row > i || column > j) runs.Add((false, head + i, head + row, head + j, head + column));
            }
        }
        else if (rows > 0 || columns > 0) runs.Add((false, head, iEnd, head, jEnd));
        if (iEnd < old.Count) runs.Add((true, iEnd, old.Count, jEnd, now.Count));
        return runs;

        bool IsLong() => (long)(iEnd - head) * (jEnd - head) > MostPairs;

        void Trim(Func<int, int, int, bool> isLike)
        {
            bool Fit(int i, int j, int step) => old[i].Key == now[j].Key && isLike(i, j, step);
            while (head < iEnd && head < jEnd && Fit(head, head, 1)) head++;
            while (iEnd > head && jEnd > head && Fit(iEnd - 1, jEnd - 1, -1)) (iEnd, jEnd) = (iEnd - 1, jEnd - 1);
        }
    }

    /// <summary>Whether two that mean the same also look nearly the same. A tab, the end of a line and a row of spaces are not like one space.</summary>
    private static bool IsNear(Atom one, Atom other) => IsPlain(one.Text) && IsPlain(other.Text);

    private static bool IsPlain(string? text) => text is null or [not ('\t' or '\n')] || !string.IsNullOrWhiteSpace(text);

    /// <summary>
    /// Takes away what two texts have in common only by chance. Between two places where something was replaced, a comma or a short word that stayed tells nobody
    /// anything, and with it a reader has to put two sentences together out of scraps.
    /// </summary>
    private static List<(bool Same, int Old, int OldEnd, int New, int NewEnd)> Tidy(List<Atom> old, List<Atom> now, List<(bool Same, int Old, int OldEnd, int New, int NewEnd)> runs, bool prefersSame = false)
    {
        var tidy = new List<(bool Same, int Old, int OldEnd, int New, int NewEnd)>(runs.Count);
        foreach (var run in runs)
        {
            tidy.Add(run);
            while (tidy.Count >= 3 && !tidy[^1].Same && tidy[^2] is { Same: true } middle && !tidy[^3].Same)
            {
                var (left, right) = (tidy[^3], tidy[^1]);
                var kept = Letters(now, middle.New, middle.NewEnd);
                int leftOld = Letters(old, left.Old, left.OldEnd), leftNew = Letters(now, left.New, left.NewEnd), rightOld = Letters(old, right.Old, right.OldEnd), rightNew = Letters(now, right.New, right.NewEnd);
                if (leftOld + rightOld == 0 || leftNew + rightNew == 0) break; // only new words, or only old ones, on both sides
                if (2 * kept > Math.Min(Math.Max(leftOld, leftNew), Math.Max(rightOld, rightNew)) || kept > 24) break;
                tidy.RemoveRange(tidy.Count - 3, 3);
                tidy.Add((false, left.Old, right.OldEnd, left.New, right.NewEnd));
            }
        }
        // Put together, two pieces may begin or end with the same space.
        var made = new List<(bool Same, int Old, int OldEnd, int New, int NewEnd)>(tidy.Count);
        foreach (var run in tidy)
        {
            var (same, i, iEnd, j, jEnd) = run;
            if (same)
            {
                Keep(i, iEnd, j, jEnd);
                continue;
            }
            int head = 0, tail = 0;
            while (i + head < iEnd && j + head < jEnd && Fit(old[i + head], now[j + head])) head++;
            while (iEnd - tail > i + head && jEnd - tail > j + head && Fit(old[iEnd - tail - 1], now[jEnd - tail - 1])) tail++;
            if (head > 0) Keep(i, i + head, j, j + head);
            if (iEnd - tail > i + head || jEnd - tail > j + head) made.Add((false, i + head, iEnd - tail, j + head, jEnd - tail));
            if (tail > 0) Keep(iEnd - tail, iEnd, jEnd - tail, jEnd);
        }
        return made;

        // A space at the end of new words is not the tab before the old ones, which they have as well.
        bool Fit(Atom one, Atom other) => one.Key == other.Key && (!prefersSame || one.Text == other.Text || IsNear(one, other));

        void Keep(int i, int iEnd, int j, int jEnd)
        {
            if (made.Count > 0 && made[^1] is { Same: true } last) made[^1] = (true, last.Old, iEnd, last.New, jEnd);
            else made.Add((true, i, iEnd, j, jEnd));
        }

        static int Letters(List<Atom> atoms, int from, int to)
        {
            var count = 0;
            for (var i = from; i < to; i++) if (atoms[i].IsWord) count += atoms[i].Text?.Length ?? 1;
            return count;
        }
    }

    private void Tell(string? before, Prints prints, Block block)
    {
        if (before is null) Tell(Words(prints, block), "");
        else Tell(before, Words(prints, block));
    }

    private void Tell(string before, string after, string? text = null)
    {
        const int Most = 10_000;
        if (_quiet > 0) return;
        if (_changes.Count >= Most)
        {
            _isTruncated = true;
            return;
        }
        _changes.Add(new(before, after) { Where = string.Join('.', _path), Section = _section, Text = text });
    }

    /// <summary>All that a block says, a line for each paragraph.</summary>
    private static string Words(Prints prints, Block? block)
    {
        var text = new StringBuilder();
        Collect(block, 0);
        return text.ToString();

        void Collect(Block? block, int depth)
        {
            const int Most = 100_000;
            if (block is null || depth > Builder.Deepest || text.Length > Most) return;
            var content = block switch { Paragraph paragraph => paragraph.Content, Heading heading => heading.Content, _ => null };
            if (content is null)
            {
                if (block is Image or Drawing or Canvas or QrCode or Barcode) Line(prints.Name(block));
                foreach (var inside in Chapters.Inside(block)) Collect(inside, depth + 1);
                if (block is FirstThatFits { Variants: [var first, ..] }) Collect(first, depth + 1);
                return;
            }
            Line(string.Concat(prints.Atoms(content).Select(atom => Words(prints, atom))));
        }

        void Line(string line)
        {
            if (line.Length == 0) return;
            if (text.Length > 0) text.Append('\n');
            text.Append(line);
        }
    }

    private static string Words(Prints prints, Atom atom) => atom.Text ?? atom.Source switch
    {
        Blank blank => blank.Shown,
        NumberOf number => prints.Number(number) ?? "",
        PageOf => "…",
        InlineDrawing drawing => drawing.Drawing?.Description ?? "",
        InlineImage image => image.Description ?? "",
        Footnote note => $"[{string.Concat(prints.Atoms(note.Content).Select(one => one.Source is Footnote ? "" : Words(prints, one)))}]",
        Leader => " ",
        _ => "",
    };
}

/// <summary>Puts pieces of text together again, with their links and the marks of what happened to them.</summary>
internal sealed class TextWriter(Eraser eraser, TextChange came, TextChange went)
{
    private readonly List<Inline> _made = [], _inside = [];
    private readonly StringBuilder _text = new();
    private TextStyle? _style;
    private Within? _within;

    public void Add(Atom atom, ChangeKind? kind)
    {
        var mark = kind switch { ChangeKind.Inserted => came, ChangeKind.Deleted => went, _ => null };
        var within = atom.Within;
        var source = atom.Source;
        if (kind == ChangeKind.Deleted)
        {
            source = atom.Text is null ? eraser.Erase(source) : source;
            if (within is { Target: ['#', ..] }) // what is gone points to nothing in the new version
            {
                if (within.Style is { } around && source is Text gone) source = gone with { Style = gone.Style?.Over(around) ?? around };
                within = null;
            }
        }
        if (within != _within)
        {
            CloseLink();
            _within = within;
        }
        if (source is Text text)
        {
            var style = kind == ChangeKind.Deleted && text.Style?.Comment is not null ? text.Style with { Comment = null } : text.Style;
            if (mark is not null) style = (style ?? new()) with { Change = mark };
            if (style != _style) CloseText();
            _style = style;
            _text.Append(atom.Text ?? text.Value);
            return;
        }
        CloseText();
        _inside.Add(mark is null ? source : source switch
        {
            Footnote one => one with { Change = mark },
            InlineDrawing one => one with { Change = mark },
            InlineImage one => one with { Change = mark },
            PageNumber one => one with { Style = On(one.Style) },
            PageCount one => one with { Style = On(one.Style) },
            PageOf one => one with { Style = On(one.Style) },
            NumberOf one => one with { Style = On(one.Style) },
            RunningTitle one => one with { Style = On(one.Style) },
            Leader one => one with { Style = On(one.Style) },
            Blank one => one with { Style = On(one.Style) },
            _ => source,
        });

        TextStyle On(TextStyle? style) => (style ?? new()) with { Change = mark };
    }

    private void CloseText()
    {
        if (_text.Length > 0) _inside.Add(new Text(_text.ToString(), _style));
        _text.Clear();
    }

    private void CloseLink()
    {
        CloseText();
        if (_inside.Count == 0) return;
        if (_within is null) _made.AddRange(_inside);
        else _made.Add(new Link(_within.Target, [.. _inside]) { Style = _within.Style });
        _inside.Clear();
    }

    public List<Inline> Finish()
    {
        CloseLink();
        return _made;
    }
}

/// <summary>
/// Makes what is gone fit to stand in the new version: nothing in it has a name, points to another place in the document, is listed or is to be filled in, because
/// all that belongs to a document that is no more.
/// </summary>
/// <param name="prints">What the old version said.</param>
internal sealed class Eraser(Prints prints) : Rewriter
{
    protected override Rewriter Anew() => new Eraser(prints);

    public override Block? Block(Block? block)
    {
        if (block is Contents or PageBreak) return null;
        return base.Block(block) switch
        {
            null => null,
            Heading heading => heading with { Id = null, Bookmark = false },
            { Id: not null } named => named with { Id = null },
            var other => other,
        };
    }

    public TableRow Erase(TableRow row) => Row(row);

    /// <summary>One piece of text that is not a link.</summary>
    public Inline Erase(Inline inline)
    {
        var made = new List<Inline>(1);
        Add(inline, made);
        return made is [var one] ? one : new Text("");
    }

    protected override TextStyle? Style(TextStyle? style) => style?.Comment is null ? style : style with { Comment = null };

    protected override void Add(Inline inline, List<Inline> to)
    {
        switch (inline)
        {
            case Link { Target: ['#', ..] } link:
                foreach (var one in Inlines(link.Content))
                    to.Add(link.Style is not { } style ? one : one switch { Text text => text with { Style = text.Style?.Over(style) ?? style }, _ => one });
                break;
            case Blank blank:
                to.Add(new Text(blank.Shown, Style(blank.Style)));
                break;
            case NumberOf number:
                to.Add(new Text(prints.Number(number) ?? "", Style(number.Style)));
                break;
            case PageOf place:
                to.Add(new Text("…", Style(place.Style)));
                break;
            default:
                base.Add(inline, to);
                break;
        }
    }
}
