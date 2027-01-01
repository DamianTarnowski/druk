namespace Druk.Docx;

/// <summary>
/// Says which cell of one file is which cell of another. The words alone do not tell: an amount that has changed has nothing in common with the one before. So tables are found by
/// the words that are the same in both, their rows by the cells that are, and what stands in the same column of the same row belongs together.
/// </summary>
internal static class WordTables
{
    private const long MostWork = 5_000_000;

    /// <summary>A row that only one of the files has.</summary>
    /// <param name="Place">The first paragraph of a row of the old file: the one that goes, or the one next to which the new one comes.</param>
    /// <param name="Before">Whether the new one comes above it.</param>
    /// <param name="Like">The first paragraph of the row that the new one looks like.</param>
    /// <param name="Cells">The paragraphs of the new one, cell by cell, or nothing for one that goes.</param>
    public readonly record struct Row(int Place, bool Before, int Like, List<List<int>>? Cells);

    /// <param name="pairs">What belongs together by its words alone, in the order of both files. Without a partner there is -1.</param>
    /// <param name="old">The paragraphs of the one file.</param>
    /// <param name="now">The paragraphs of the other.</param>
    /// <param name="alone">The rows that only one of the files has.</param>
    /// <param name="here">Where the cell of a paragraph of the one file stands.</param>
    /// <param name="there">The same for the other.</param>
    public static List<(int Old, int New)> Paired(List<(int Old, int New)> pairs, WordParagraph[] old, WordParagraph[] now, List<Row> alone, Func<WordParagraph, WordFile.Seat> here, Func<WordParagraph, WordFile.Seat> there)
    {
        if (!Array.Exists(old, one => one.Cell is not null)) return pairs;
        var (before, after) = (Tables(old), Tables(now));
        var same = new List<(int Old, int New, int Table)>(); // with the table of the old file, or 0
        var alike = new Dictionary<int, int>(); // paragraphs in cells that go together by their words
        foreach (var pair in pairs)
            if (pair is not (>= 0, >= 0)) { }
            else if (old[pair.Old].Cell is null && now[pair.New].Cell is null) same.Add((pair.Old, pair.New, 0));
            else alike[pair.Old] = pair.New;

        var partners = Together(pairs, Array.ConvertAll(old, one => one.Cell?.Table), Array.ConvertAll(now, one => one.Cell?.Table), old).ToDictionary(pair => pair.Old, pair => pair.New);
        foreach (var (table, rows) in before)
        {
            var others = partners.TryGetValue(table, out var partner) ? after[partner] : [];
            var (i, j) = (0, 0);
            var shapes = Enumerable.Range(0, rows.Count).GroupBy(one => rows[one].Count).ToDictionary(its => its.Key, its => its.ToList()); // the rows with as many cells
            foreach (var (row, its) in Rows(rows, others, old, now, alike).Order().Append((rows.Count, others.Count)))
            {
                for (; i < row; i++) alone.Add(new(rows[i][0][0], false, 0, null));
                for (; j < its; j++)
                    if (shapes.TryGetValue(others[j].Count, out var like)) alone.Add(new(rows[Math.Max(0, row - 1)][0][0], row == 0, rows[Nearest(like, row)][0][0], others[j]));
                if (row == rows.Count) break;
                if (rows[row].Count == others[its].Count && !IsDivided(rows[row], others[its])) for (var column = 0; column < rows[row].Count; column++) Cells(rows[row][column], others[its][column], table);
                else foreach (var (cell, other) in rows[row].Where(cell => cell.Exists(at => old[at].Text.Length > 0)).Zip(others[its].Where(cell => cell.Exists(at => now[at].Text.Length > 0)))) Cells(cell, other, table);
                (i, j) = (row + 1, its + 1);
            }
        }

        // Tables inside of others may have come in another order. A table that would go against the order has no partner, and no rows of it come or go.
        var (made, from, to) = (new List<(int, int)>(pairs.Count), 0, 0);
        for (var round = 0; ; round++)
        {
            same.Sort();
            made.Clear();
            (from, to) = (0, 0);
            var crossed = new HashSet<int>();
            foreach (var (one, other, table) in same)
            {
                if (one < from || other < to)
                {
                    if (table != 0) crossed.Add(table);
                    continue;
                }
                Alone(one, other);
                made.Add((one, other));
                (from, to) = (one + 1, other + 1);
            }
            if (crossed.Count == 0) break;
            same.RemoveAll(one => one.Table != 0 && (round > 20 || crossed.Contains(one.Table)));
            alone.RemoveAll(one => round > 20 || crossed.Contains(old[one.Place].Cell!.Value.Table));
        }
        Alone(old.Length, now.Length);
        return made;

        // Whether the cells of a row with the same words have got other widths, of the same grid. Then the words have not gone from one cell to the next.
        bool IsDivided(List<List<int>> row, List<List<int>> other)
        {
            if (row.Count == 0 || !Said(row, old).SequenceEqual(Said(other, now), StringComparer.Ordinal) || !here(old[row[0][0]]).Columns.HasGridOf(there(now[other[0][0]]).Columns)) return false;
            for (var i = 0; i < row.Count; i++) if (here(old[row[i][0]]).Grid != there(now[other[i][0]]).Grid) return true;
            return false;

            static IEnumerable<string> Said(List<List<int>> cells, WordParagraph[] all) => cells.Select(cell => string.Join('\n', cell.Select(at => all[at].Text))).Where(text => text.Length > 0);
        }

        void Alone(int one, int other)
        {
            for (; from < one; from++) made.Add((from, -1));
            for (; to < other; to++) made.Add((-1, to));
        }

        static int Nearest(List<int> rows, int row)
        {
            var at = rows.BinarySearch(row);
            if (at >= 0) return rows[at];
            at = ~at; // the first one behind it
            return at == rows.Count || at > 0 && row - rows[at - 1] <= rows[at] - row ? rows[at - 1] : rows[at];
        }

        // The paragraphs of a cell: those with the same words, and between them one after another.
        void Cells(List<int> cell, List<int> its, int table)
        {
            var (i, j) = (0, 0);
            for (var x = 0; x < cell.Count && cell.Count != its.Count; x++)
            {
                if (!alike.TryGetValue(cell[x], out var other) || its.BinarySearch(other) is not (>= 0 and var y) || x < i || y < j) continue;
                for (; i < x && j < y; i++, j++) same.Add((cell[i], its[j], table));
                same.Add((cell[x], other, table));
                (i, j) = (x + 1, y + 1);
            }
            for (; i < cell.Count && j < its.Count; i++, j++) same.Add((cell[i], its[j], table));
        }
    }

    /// <summary>The places of the paragraphs, by the number of the table, then by rows, by columns and by their order in the cell.</summary>
    private static Dictionary<int, List<List<List<int>>>> Tables(WordParagraph[] all)
    {
        var made = new Dictionary<int, List<List<List<int>>>>();
        var ends = new Dictionary<int, (int Row, int Column)>();
        for (var i = 0; i < all.Length; i++)
        {
            if (all[i].Cell is not { } cell) continue;
            if (!made.TryGetValue(cell.Table, out var table)) made.Add(cell.Table, table = []);
            var isKnown = ends.TryGetValue(cell.Table, out var end);
            if (!isKnown || end.Row != cell.Row) table.Add([]);
            if (!isKnown || end != (cell.Row, cell.Column)) table[^1].Add([]);
            table[^1][^1].Add(i);
            ends[cell.Table] = (cell.Row, cell.Column);
        }
        return made;
    }

    /// <summary>Tables or notes that belong together: those with the most words in common, and those that stand alone at the same place of both files.</summary>
    /// <param name="pairs">The paragraphs that belong together by their words alone.</param>
    /// <param name="olds">For every paragraph of the one file, which table or note it stands in, if it does.</param>
    /// <param name="news">The same for the other.</param>
    /// <param name="old">The paragraphs of the one file.</param>
    public static List<(int Old, int New)> Together(List<(int Old, int New)> pairs, int?[] olds, int?[] news, WordParagraph[] old)
    {
        var votes = new Dictionary<(int Old, int New), int>();
        foreach (var (one, other) in pairs)
            if (one >= 0 && other >= 0 && olds[one] is { } its && news[other] is { } theirs && old[one].Text.Length > 0)
                votes[(its, theirs)] = votes.GetValueOrDefault((its, theirs)) + 1;
        var (made, taken, given) = (new List<(int Old, int New)>(), new HashSet<int>(), new HashSet<int>());
        foreach (var (pair, _) in votes.OrderByDescending(one => one.Value).ThenBy(one => one.Key.Old).ThenBy(one => one.Key.New))
            if (!taken.Contains(pair.Old) && !given.Contains(pair.New))
            {
                made.Add(pair);
                taken.Add(pair.Old);
                given.Add(pair.New);
            }

        var (begun, started) = (new HashSet<int>(), new HashSet<int>());
        var (ones, others) = (new List<int>(), new List<int>()); // that begin between two paragraphs that belong together
        foreach (var (one, other) in pairs)
        {
            var (mine, yours) = (one >= 0 && olds[one] is { } its && begun.Add(its) ? its : (int?)null, other >= 0 && news[other] is { } theirs && started.Add(theirs) ? theirs : (int?)null);
            if (one >= 0 && other >= 0 && old[one].Text.Length > 0)
            {
                Close();
                continue;
            }
            if (mine is { } table && taken.Add(table)) ones.Add(table);
            if (yours is { } another && given.Add(another)) others.Add(another);
        }
        Close();
        return made;

        void Close()
        {
            for (var i = 0; i < Math.Min(ones.Count, others.Count); i++) made.Add((ones[i], others[i]));
            ones.Clear();
            others.Clear();
        }
    }

    /// <summary>The rows of two tables that belong together, those with as many cells or with as many that say something: as many as can be in their order, and of all ways to do that the one with the most cells that say the same.</summary>
    private static List<(int Old, int New)> Rows(List<List<List<int>>> rows, List<List<List<int>>> others, WordParagraph[] old, WordParagraph[] now, Dictionary<int, int> alike)
    {
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        var (ones, twos) = (Said(rows, old), Said(others, now));
        var made = new List<(int, int)>();
        var (from, end, last) = (0, ones.Length, twos.Length);
        while (from < end && from < last && ones[from].SequenceEqual(twos[from])) made.Add((from, from++));
        while (end > from && last > from && ones[end - 1].SequenceEqual(twos[last - 1])) made.Add((--end, --last));
        var (height, width) = (end - from, last - from);
        if (height == 0 || width == 0) return made;
        if (ones[from..end].Sum(row => row.Length + 1L) * width > MostWork)
        {
            for (var i = 0; i < Math.Min(height, width); i++) if (ones[from + i].Length == twos[from + i].Length) made.Add((from + i, from + i));
            return made;
        }

        int[][] words = Words(ones), said = Words(twos);
        var best = new int[height + 1, width + 1];
        for (var i = height - 1; i >= 0; i--)
            for (var j = width - 1; j >= 0; j--)
                best[i, j] = Math.Max(best[i, j + 1], Math.Max(best[i + 1, j], best[i + 1, j + 1] + Alike(from + i, from + j)));
        for (var (i, j) = (0, 0); i < height && j < width;)
            if (best[i, j] == best[i + 1, j + 1] + Alike(from + i, from + j)) made.Add((from + i++, from + j++));
            else if (best[i, j] == best[i + 1, j]) i++;
            else j++;
        return made;

        // A row says the same when its cells do. A number of the row alone, which moves with every new one, weighs less than words.
        int Alike(int one, int other)
        {
            var (its, those) = (ones[one], twos[other]);
            if (its.Length != those.Length)
            {
                // One that is only divided into other cells still says the same.
                var (here, there, same) = (words[one], said[other], 0);
                if (here.Length == there.Length) for (var i = 0; i < here.Length; i++) if (here[i] == there[i]) same++;
                return same > 0 ? 10 * same : here.Length + there.Length == 0 ? 1 : int.MinValue / 2;
            }
            var weight = 1;
            for (var i = 0; i < its.Length; i++)
                if (its[i].Text != 0 && its[i].Text == those[i].Text) weight += 10 + its[i].Length;
                else if (its[i].Text != 0 && alike.GetValueOrDefault(rows[one][i][0], -1) == others[other][i][0]) weight += 8;
            return weight;
        }

        static int[][] Words((int Text, int Length)[][] table) => [.. table.Select(row => row.Where(cell => cell.Text != 0).Select(cell => cell.Text).ToArray())];

        // Every text gets a number, and nothing is 0.
        (int Text, int Length)[][] Said(List<List<List<int>>> table, WordParagraph[] all) => [.. table.Select(row => row.Select(cell =>
        {
            var text = string.Join('\n', cell.Select(at => all[at].Text));
            if (text.Length == 0) return (0, 0);
            if (!known.TryGetValue(text, out var number)) known.Add(text, number = known.Count + 1);
            return (number, Math.Min(30, text.Length));
        }).ToArray())];
    }
}
