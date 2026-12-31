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
    public static List<(int Old, int New)> Paired(List<(int Old, int New)> pairs, WordParagraph[] old, WordParagraph[] now, List<Row> alone)
    {
        if (!Array.Exists(old, one => one.Cell is not null)) return pairs;
        var (before, after) = (Tables(old), Tables(now));
        var same = new List<(int Old, int New)>();
        var alike = new HashSet<(int, int)>(); // cells that go together by their words
        foreach (var pair in pairs)
            if (pair is not (>= 0, >= 0)) { }
            else if (old[pair.Old].Cell is null && now[pair.New].Cell is null) same.Add(pair);
            else alike.Add(pair);

        var partners = Together(pairs, old, now, before, after).ToDictionary(pair => pair.Old, pair => pair.New);
        foreach (var (table, rows) in before)
        {
            var others = partners.TryGetValue(table, out var partner) ? after[partner] : [];
            var (i, j) = (0, 0);
            foreach (var (row, its) in Rows(rows, others, old, now, alike).Order().Append((rows.Count, others.Count)))
            {
                for (; i < row; i++) alone.Add(new(rows[i][0][0], false, 0, null));
                for (; j < its; j++)
                    if (Enumerable.Range(0, rows.Count).Where(one => rows[one].Count == others[j].Count).OrderBy(one => Math.Abs(one - row)).ThenBy(one => one).Select(one => (int?)one).FirstOrDefault() is { } like)
                        alone.Add(new(rows[Math.Max(0, row - 1)][0][0], row == 0, rows[like][0][0], others[j]));
                if (row == rows.Count) break;
                for (var column = 0; column < rows[row].Count; column++) Cells(rows[row][column], others[its][column]);
                (i, j) = (row + 1, its + 1);
            }
        }

        // Tables inside of others may have come in another order. What would go against the order stays alone.
        same.Sort();
        var (made, from, to) = (new List<(int, int)>(pairs.Count), 0, 0);
        foreach (var (one, other) in same)
        {
            if (one < from || other < to) continue;
            Alone(one, other);
            made.Add((one, other));
            (from, to) = (one + 1, other + 1);
        }
        Alone(old.Length, now.Length);
        return made;

        void Alone(int one, int other)
        {
            for (; from < one; from++) made.Add((from, -1));
            for (; to < other; to++) made.Add((-1, to));
        }

        // The paragraphs of a cell: those with the same words, and between them one after another.
        void Cells(List<int> cell, List<int> its)
        {
            var (i, j) = (0, 0);
            foreach (var (one, other) in cell.Count == its.Count ? [] : cell.SelectMany(one => its.Where(other => alike.Contains((one, other))).Select(other => (one, other))).ToList())
            {
                var (x, y) = (cell.IndexOf(one), its.IndexOf(other));
                if (x < i || y < j) continue;
                for (; i < x && j < y; i++, j++) same.Add((cell[i], its[j]));
                same.Add((one, other));
                (i, j) = (x + 1, y + 1);
            }
            for (; i < cell.Count && j < its.Count; i++, j++) same.Add((cell[i], its[j]));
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

    /// <summary>Tables that belong together: those with the most words in common, and those that stand alone at the same place of both files.</summary>
    private static List<(int Old, int New)> Together(List<(int Old, int New)> pairs, WordParagraph[] old, WordParagraph[] now, Dictionary<int, List<List<List<int>>>> before, Dictionary<int, List<List<List<int>>>> after)
    {
        var votes = new Dictionary<(int Old, int New), int>();
        foreach (var (one, other) in pairs)
            if (one >= 0 && other >= 0 && old[one].Cell is { } cell && now[other].Cell is { } its && old[one].Text.Length > 0)
                votes[(cell.Table, its.Table)] = votes.GetValueOrDefault((cell.Table, its.Table)) + 1;
        var (made, taken, given) = (new List<(int Old, int New)>(), new HashSet<int>(), new HashSet<int>());
        foreach (var (pair, _) in votes.OrderByDescending(one => one.Value).ThenBy(one => one.Key.Old).ThenBy(one => one.Key.New))
            if (!taken.Contains(pair.Old) && !given.Contains(pair.New))
            {
                made.Add(pair);
                taken.Add(pair.Old);
                given.Add(pair.New);
            }

        var (ones, others) = (new List<int>(), new List<int>()); // that stand between two paragraphs that belong together
        foreach (var (one, other) in pairs)
        {
            if (one >= 0 && other >= 0 && old[one].Text.Length > 0)
            {
                Close();
                continue;
            }
            if (one >= 0 && old[one].Cell is { } cell && before[cell.Table][0][0][0] == one && taken.Add(cell.Table)) ones.Add(cell.Table);
            if (other >= 0 && now[other].Cell is { } its && after[its.Table][0][0][0] == other && given.Add(its.Table)) others.Add(its.Table);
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

    /// <summary>The rows of two tables that belong together: as many as can be in their order, and of all ways to do that the one with the most cells that say the same.</summary>
    private static List<(int Old, int New)> Rows(List<List<List<int>>> rows, List<List<List<int>>> others, WordParagraph[] old, WordParagraph[] now, HashSet<(int, int)> alike)
    {
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        var (ones, twos) = (Said(rows, old), Said(others, now));
        var made = new List<(int, int)>();
        var (from, end, last) = (0, ones.Length, twos.Length);
        while (from < end && from < last && ones[from].SequenceEqual(twos[from])) made.Add((from, from++));
        while (end > from && last > from && ones[end - 1].SequenceEqual(twos[last - 1])) made.Add((--end, --last));
        var (height, width) = (end - from, last - from);
        if (height == 0 || width == 0) return made;
        if ((long)height * width * Math.Max(1, ones[from].Length) > MostWork)
        {
            for (var i = 0; i < Math.Min(height, width); i++) if (ones[from + i].Length == twos[from + i].Length) made.Add((from + i, from + i));
            return made;
        }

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
            if (its.Length != those.Length) return int.MinValue / 2;
            var weight = 1;
            for (var i = 0; i < its.Length; i++)
                if (its[i].Text != 0 && its[i].Text == those[i].Text) weight += 10 + its[i].Length;
                else if (its[i].Text != 0 && alike.Contains((rows[one][i][0], others[other][i][0]))) weight += 8;
            return weight;
        }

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
