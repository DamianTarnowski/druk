using Druk.Pdf;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Druk.Typography;

namespace Druk.Layout;

internal enum GlyphKind : byte
{
    /// <summary>Drawn.</summary>
    Visible,

    /// <summary>A space, which grows in justified lines. A line may end here unless <see cref="Held"/>.</summary>
    Space,

    /// <summary>A space that grows as well, but holds the words around it together.</summary>
    Held,

    /// <summary>Nothing to see, but a line may end here.</summary>
    MayBreak,

    /// <summary>A word may be divided here, with a hyphen.</summary>
    SoftHyphen,

    /// <summary>The line ends here.</summary>
    NewLine,

    /// <summary>A character that comes again and again until the line is full.</summary>
    Leader,
}

/// <param name="Slot">The number of the character in its font in this document, 0 when nothing is drawn.</param>
/// <param name="Run">Which run it belongs to.</param>
/// <param name="Kind">What it does to the line.</param>
/// <param name="Advance">Width in points.</param>
/// <param name="Kern">How much further the next glyph of the run stands, in points.</param>
/// <param name="Seam">Whether a line is better ended here than inside a word, when it has to be one of them: after a mark in a long address, or at a space that is
/// held only by the custom of a language. A soft hyphen that has it was put there by <see cref="Hyphenation"/>.</param>
[StructLayout(LayoutKind.Auto)] // a long report has a million of them, and left as written each would have ten bytes of nothing
internal readonly record struct Glyph(ushort Slot, ushort Run, GlyphKind Kind, double Advance, double Kern, bool Seam = false);

/// <summary>Text with one font and one look.</summary>
internal sealed record Run(FontUse Font, double Size, Colour Colour, double Rise, bool Underline, bool Strike, Lead? Lead, double Above, double Below, bool IsLeader, string? Language)
{
    /// <summary>What stands there instead of letters.</summary>
    public Within? Drawing { get; init; }

    /// <summary>The colour behind it.</summary>
    public Colour? Highlight { get; init; }

    /// <summary>What somebody has to say about it.</summary>
    public Comment? Comment { get; init; }

    /// <summary>Whether it came or went, for those who hear it. Nothing when the file has no tags.</summary>
    public ChangeKind? Change { get; init; }
}

/// <summary>A paragraph as glyphs, not yet broken into lines.</summary>
/// <param name="glyphs">The glyphs.</param>
/// <param name="runs">What they look like.</param>
/// <param name="hyphens">The hyphen of every run, or nothing when no word may be divided.</param>
/// <param name="ellipses">What every run puts where text is left out, and how many times, or nothing when all of it is to be printed.</param>
/// <param name="emptyAbove">Room above the baseline of a line with nothing in it.</param>
/// <param name="emptyBelow">Room below it.</param>
internal sealed class TextShape(Glyph[] glyphs, Run[] runs, Glyph?[] hyphens, (Glyph Glyph, int Count)[]? ellipses, double emptyAbove, double emptyBelow)
{
    /// <summary>A justified line whose spaces would have to grow by more than this many times stays ragged; a river of white looks worse than an uneven edge.</summary>
    private const double MostGrowth = 2;

    /// <summary>What a line may stick out by because of rounding, in points.</summary>
    private const double Tolerance = 0.01;

    /// <summary>Whether numbers of notes stand in it.</summary>
    public bool HasNotes { get; init; }

    /// <summary>Finds the notes whose numbers stand in a line.</summary>
    public void FindNotes(in Line line, List<int> found, HashSet<int> known)
    {
        for (var i = line.Start; i < line.End; i++)
            if (runs[glyphs[i].Run].Lead is { Note: > 0 and var note } && known.Add(note)) found.Add(note);
    }

    private readonly bool _hasLeaders = Array.Exists(runs, run => run.IsLeader), _hasColours = Array.Exists(runs, run => run.Highlight is not null);

    public ReadOnlySpan<Glyph> Glyphs => glyphs;

    public ReadOnlySpan<Run> Runs => runs;

    /// <summary>Whether there is anything in it to see.</summary>
    public bool HasInk => Array.Exists(glyphs, glyph => glyph.Kind == GlyphKind.Visible);

    /// <summary>One line: which glyphs, how wide they are and how much room the line takes.</summary>
    /// <param name="Start">The first glyph.</param>
    /// <param name="End">After the last glyph that is seen.</param>
    /// <param name="Hyphen">Whether a word is divided at the end.</param>
    /// <param name="Ellipsis">Whether the rest of the paragraph is left out.</param>
    /// <param name="Last">Whether the paragraph or a forced line ends here, so it is not justified.</param>
    /// <param name="Width">Width in points.</param>
    /// <param name="Indent">Where it starts.</param>
    /// <param name="Above">Room above the baseline.</param>
    /// <param name="Below">Room below it.</param>
    [StructLayout(LayoutKind.Auto)]
    public readonly record struct Line(int Start, int End, bool Hyphen, bool Last, double Width, double Indent, double Above, double Below, bool Ellipsis = false)
    {
        public double Height => Above + Below;
    }

    /// <summary>Breaks the paragraph into lines.</summary>
    /// <param name="width">Room for a line.</param>
    /// <param name="firstIndent">How much of it the first line leaves empty.</param>
    /// <param name="even">For justified text: choose the breaks so that spaces are of similar width in the whole paragraph. It never takes more lines.</param>
    /// <param name="lines">A list to put them into, whatever is in it. Without one there is a new one.</param>
    public List<Line> Break(double width, double firstIndent, bool even, List<Line>? lines = null)
    {
        lines ??= [];
        lines.Clear();
        Fill(lines, width, firstIndent);
        if (!even) return lines;
        for (int first = 0, last; first < lines.Count; first = last + 1)
        {
            last = first;
            while (!lines[last].Last) last++;
            if (last > first) Even(lines, first, last, width);
        }
        return lines;
    }

    /// <summary>Leaves out all lines after this many, and says so at the end of the last.</summary>
    public void Limit(List<Line> lines, int most, double width)
    {
        if (lines.Count <= most) return;
        var line = lines[most - 1];
        lines.RemoveRange(most, lines.Count - most);
        double used = 0, room = width - line.Indent;
        for (var i = line.Start; i < line.End; i++) used += glyphs[i].Advance + glyphs[i].Kern;
        var from = line.End;
        // The line ends after a word. When the next one is so long that half of the line would stay empty, such as an address, there is as much of it as fits.
        if (used < room / 2) for (; from < glyphs.Length && glyphs[from].Kind != GlyphKind.NewLine && used <= room; from++) used += glyphs[from].Advance + glyphs[from].Kern;
        for (var end = from; end > line.Start; end--)
        {
            ref readonly var last = ref glyphs[end - 1];
            used -= last.Advance + last.Kern;
            if (last.Kind is not (GlyphKind.Visible or GlyphKind.Leader)) continue;
            var (dot, count) = ellipses![last.Run];
            var whole = used + last.Advance + dot.Advance * count;
            if (whole > room + Tolerance)
            {
                if (end - 1 > line.Start) continue;
                throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"A line {room:0.##} points wide has no room for a letter and an ellipsis after it."));
            }
            lines[^1] = Measure(line.Start, end, false, true, whole, line.Indent) with { Ellipsis = count > 0 };
            return;
        }
    }

    /// <summary>A place where a line may end: after which glyph, where the next line starts, and the hyphen it takes.</summary>
    private readonly record struct Place(int End, int Next, double Hyphen);

    /// <summary>
    /// Chooses the ends of lines anew, looking at all the lines up to a forced break together, after the idea of Knuth and Plass. The number of lines stays,
    /// so pages end where they would anyway.
    /// </summary>
    private void Even(List<Line> lines, int first, int last, double width)
    {
        int start = lines[first].Start, end = lines[last].End, count = last - first + 1;
        var offset = new double[end - start + 1]; // where each glyph starts when all stand in one line
        var white = new double[end - start + 1];  // and how much of that is spaces
        var places = new List<Place> { new(start, start, 0) };
        int seen = start, after = start;
        for (var i = start; i < end; i++)
        {
            ref readonly var glyph = ref glyphs[i];
            offset[i - start + 1] = offset[i - start] + glyph.Advance + glyph.Kern;
            white[i - start + 1] = white[i - start] + (glyph.Kind is GlyphKind.Space or GlyphKind.Held ? glyph.Advance : 0);
            if (glyph.Kind is GlyphKind.Visible or GlyphKind.Held or GlyphKind.Leader) seen = i + 1;
            if (seen == start || glyph.Kind is not (GlyphKind.Space or GlyphKind.MayBreak or GlyphKind.SoftHyphen)) continue;
            var hyphen = glyph.Kind == GlyphKind.SoftHyphen ? HyphenAt(i, start) : null;
            if (glyph.Kind == GlyphKind.SoftHyphen && hyphen is null) continue;
            if (i >= after) after = Skip(i + 1, end); // the same for all the spaces that stand together
            var next = after;
            var place = new Place(seen, next, hyphen?.Advance ?? 0);
            if (places[^1].Next == next || places[^1].End == seen) places[^1] = place; // several spaces are one place
            else places.Add(place);
        }
        places.Add(new(end, end, 0));

        // The latest place each line can end at is where it ends now. The earliest is found from the other end.
        int[] latest = new int[count + 1], earliest = new int[count + 1];
        for (int line = 1, at = 0; line <= count; line++)
        {
            var next = line == count ? end : lines[first + line].Start;
            while (at < places.Count && places[at].Next < next) at++;
            if (at == places.Count || places[at].Next != next) return; // a word was cut here, and there is nothing to choose from
            latest[line] = at;
        }
        earliest[count] = places.Count - 1;
        long work = 0;
        for (var line = count - 1; line > 0; line--)
        {
            var at = Math.Min(latest[line], earliest[line + 1] - 1);
            while (at > line && Free(at - 1, earliest[line + 1], line + 1) >= 0) at--;
            earliest[line] = at;
            work += (long)(latest[line] - at + 1) * (latest[line + 1] - earliest[line + 1] + 1);
        }
        if (work > 400L * (end - start) + 10_000) return;

        var costs = new double[] { 0 };
        var from = new int[count + 1][];
        for (var line = 1; line <= count; line++)
        {
            var next = new double[latest[line] - earliest[line] + 1];
            from[line] = new int[next.Length];
            for (var i = 0; i < next.Length; i++)
            {
                next[i] = double.PositiveInfinity;
                for (var j = 0; j < costs.Length; j++)
                {
                    var before = earliest[line - 1] + j;
                    if (before >= earliest[line] + i) break;
                    var cost = costs[j] + Cost(before, earliest[line] + i, line);
                    if (cost < next[i]) (next[i], from[line][i]) = (cost, before);
                }
            }
            costs = next;
        }
        if (double.IsInfinity(costs[0])) return;
        for (int line = count, at = places.Count - 1; line > 0; line--)
        {
            var before = from[line][at - earliest[line]];
            var place = places[at];
            lines[first + line - 1] = Measure(places[before].Next, place.End, place.Hyphen > 0, line == count, Room(line) - Free(before, at, line), lines[first + line - 1].Indent);
            at = before;
        }

        double Room(int line) => width - lines[first + line - 1].Indent;

        double Free(int before, int at, int line)
        {
            var place = places[at];
            return Room(line) - (offset[place.End - start] - offset[places[before].Next - start] - glyphs[place.End - 1].Kern + place.Hyphen);
        }

        double Cost(int before, int at, int line)
        {
            var free = Free(before, at, line);
            if (free < -Tolerance) return double.PositiveInfinity;
            if (line == count) return free > Room(line) * 0.85 ? 1 : 0; // a word alone in the last line is not nice, but only just
            var spaces = white[places[at].End - start] - white[places[before].Next - start];
            var growth = free < Tolerance ? 0 : spaces > 0 ? free / spaces : MostGrowth + 1;
            if (growth > MostGrowth) return 10_000 + free * free; // it stays ragged, so it had better be nearly full
            var badness = 0.1 + 8 * growth * growth * growth;
            return badness * badness + (places[at].Hyphen > 0 ? 0.25 : 0);
        }
    }

    /// <summary>Puts as much as fits in every line.</summary>
    private void Fill(List<Line> lines, double width, double firstIndent)
    {
        var start = 0;
        while (true)
        {
            var indent = lines.Count == 0 ? firstIndent : 0;
            var room = width - indent + Tolerance;
            double used = 0, seen = 0; // seen leaves out spaces at the end
            int end = start, next = -1, at = start;
            (int End, int Next, double Width, bool Hyphen)? last = null;
            (int End, double Width) seam = default;
            (int End, int Next, double Width) tie = default; // the last space that only custom holds
            var forced = false;
            for (; at < glyphs.Length; at++)
            {
                ref readonly var glyph = ref glyphs[at];
                if (glyph.Kind == GlyphKind.NewLine)
                {
                    (next, forced) = (at + 1, true);
                    break;
                }
                if (glyph.Kind is GlyphKind.Space or GlyphKind.MayBreak) last = (end, at + 1, seen, false);
                if (glyph.Kind == GlyphKind.SoftHyphen && HyphenAt(at, start) is { } hyphen && seen + hyphen.Advance <= room && !(glyph.Seam && last is { } better && Spares(lines, better.Hyphen, room - better.Width, room))) last = (at, at + 1, seen + hyphen.Advance, true);
                if (IsTie(at) && end > start && !IsTie(at - 1)) tie = (end, at + 1, seen);
                if (glyph.Kind is GlyphKind.Visible or GlyphKind.Held or GlyphKind.Leader)
                {
                    if (used + glyph.Advance > room)
                    {
                        if (end > start) break;
                        throw new RefusedException(DocumentRejection.TooLarge, FormattableString.Invariant($"A line {width - indent:0.##} points wide has no room for a {(runs[glyph.Run].Drawing is not { } shown ? "letter" : shown.Form is null ? "picture" : "drawing")} of {glyph.Advance:0.##}."));
                    }
                    end = at + 1;
                    seen = used + glyph.Advance;
                    if (glyph.Seam && glyph.Kind == GlyphKind.Visible) seam = (end, seen);
                }
                used += glyph.Advance + glyph.Kern;
            }
            if (forced || at == glyphs.Length)
            {
                lines.Add(Measure(start, end, false, true, seen, indent));
                if (!forced) return;
                start = next;
                continue;
            }
            if (last is { } place && place.End > start) lines.Add(Measure(start, place.End, place.Hyphen, false, place.Width, indent));
            else if (tie.End > start && Fits(Skip(tie.Next, glyphs.Length), width))
            {
                last = (tie.End, tie.Next, tie.Width, false);
                lines.Add(Measure(start, tie.End, false, false, tie.Width, indent));
            }
            else
            {
                // One word is wider than the line, such as an address in a narrow column: it is cut after a mark in it, or else where the line ends.
                var (cut, wide) = seam.Width > room / 2 ? seam : (at, seen);
                last = (cut, cut, wide, false);
                lines.Add(Measure(start, cut, false, false, wide, indent));
            }
            start = Skip(last.Value.Next, glyphs.Length);
        }
    }

    /// <summary>Whether a line does better to end where a word ends than to divide the next one by the rules: little room is left, or the two lines above are divided already.</summary>
    private static bool Spares(List<Line> lines, bool hyphen, double left, double room) => !hyphen && (left < room * 0.08 || lines.Count > 1 && lines[^1].Hyphen && lines[^2].Hyphen);

    /// <summary>Spaces where a line ended are not carried over to the next one.</summary>
    private int Skip(int at, int end)
    {
        while (at < end && (glyphs[at].Kind is GlyphKind.Space or GlyphKind.MayBreak || IsTie(at))) at++;
        return at;
    }

    private bool IsTie(int at) => glyphs[at].Seam && glyphs[at].Kind == GlyphKind.Held;

    /// <summary>Whether the word that starts here has room in a line of its own.</summary>
    private bool Fits(int at, double width)
    {
        for (double used = 0; at < glyphs.Length && glyphs[at].Kind is GlyphKind.Visible or GlyphKind.Held or GlyphKind.Leader && !IsTie(at); at++)
        {
            if (used + glyphs[at].Advance > width + Tolerance) return false;
            used += glyphs[at].Advance + glyphs[at].Kern;
        }
        return true;
    }

    /// <summary>The hyphen a soft one turns into at the end of a line, in the font of the letter before it. None after a space.</summary>
    private Glyph? HyphenAt(int at, int start) => at > start && glyphs[at - 1].Kind == GlyphKind.Visible ? hyphens[glyphs[at - 1].Run] : null;

    private Line Measure(int start, int end, bool hyphen, bool last, double width, double indent)
    {
        if (end <= start) return new(start, end, hyphen, last, width, indent, emptyAbove, emptyBelow);
        double above = double.NegativeInfinity, below = double.NegativeInfinity;
        for (int i = start, run = -1; i < end; i++)
        {
            if (glyphs[i].Run == run) continue;
            run = glyphs[i].Run;
            above = Math.Max(above, runs[run].Above + runs[run].Rise);
            below = Math.Max(below, runs[run].Below - runs[run].Rise);
        }
        return new(start, end, hyphen, last, width, indent, above, below);
    }

    /// <summary>The same for a text of which no more than this many lines are printed.</summary>
    public Need Widths(double firstIndent, int most)
    {
        var end = 0; // of the lines that may be printed, if none of them is broken
        for (var lines = 0; end < glyphs.Length && (glyphs[end].Kind != GlyphKind.NewLine || ++lines < most); end++) { }
        var printed = glyphs.AsSpan(0, end);
        var need = Widths(firstIndent, printed);
        double dots = 0, first = firstIndent;
        foreach (var (dot, count) in ellipses!) dots = Math.Max(dots, dot.Advance * count);
        var seen = 0;
        foreach (ref readonly var glyph in printed)
        {
            if (glyph.Kind is GlyphKind.Visible or GlyphKind.Leader && seen == 0) seen = 1;
            else if (seen == 1 && glyph.Kind is GlyphKind.Space or GlyphKind.MayBreak or GlyphKind.SoftHyphen or GlyphKind.NewLine) seen = 2;
            if (seen < 2) first += glyph.Advance + glyph.Kern;
        }
        var whole = need.Most + (end < glyphs.Length ? dots : 0); // with lines that are left out for certain
        // One line may end anywhere, and the first word with the ellipsis is enough to show what it is about.
        return new(Math.Min(whole, need.Must + dots), most == 1 ? Math.Min(need.Least, first + dots) : need.Least, whole);
    }

    /// <summary>The widest letter, the widest thing that cannot be broken, and the width with no breaks but forced ones.</summary>
    public Need Widths(double firstIndent) => Widths(firstIndent, glyphs);

    private Need Widths(double firstIndent, ReadOnlySpan<Glyph> glyphs)
    {
        var must = firstIndent;
        var starts = true; // nothing is seen on the line yet, and what stands before the first letter stays with it
        double least = 0, most = 0, word = 0, wordSeen = 0, line = firstIndent, seen = 0; // seen: without what stands between the last glyph and the next
        foreach (ref readonly var glyph in glyphs)
        {
            switch (glyph.Kind)
            {
                case GlyphKind.NewLine:
                    (least, most) = (Math.Max(least, wordSeen), Math.Max(most, seen));
                    (word, wordSeen, line, seen, starts) = (0, 0, 0, 0, true);
                    break;
                case GlyphKind.Space or GlyphKind.MayBreak or GlyphKind.SoftHyphen:
                    least = Math.Max(least, wordSeen + (glyph.Kind == GlyphKind.SoftHyphen ? hyphens[glyph.Run]?.Advance ?? 0 : 0));
                    (word, wordSeen) = (0, 0);
                    line += glyph.Advance + glyph.Kern;
                    break;
                default:
                    must = Math.Max(must, (starts ? line : 0) + glyph.Advance);
                    starts = false;
                    wordSeen = word + glyph.Advance;
                    seen = line + glyph.Advance;
                    word += glyph.Advance + glyph.Kern;
                    line += glyph.Advance + glyph.Kern;
                    break;
            }
        }
        return new(must, Math.Max(least, wordSeen), Math.Max(most, seen));
    }

    public void Draw(Painter painter, Line line, Align align, double x, double y, double width)
    {
        var baseline = y + line.Above;
        double perSpace = 0, perLeader = 0;
        var leaders = 0;
        for (var i = line.Start; _hasLeaders && i < line.End; i++) if (glyphs[i].Kind == GlyphKind.Leader) leaders++;
        if (leaders > 0)
        {
            perLeader = Math.Max(0, width - line.Indent - line.Width) / leaders;
            align = Align.Left;
        }
        else if (align == Align.Justify && !line.Last)
        {
            int spaces = 0;
            double normal = 0;
            for (var i = line.Start; i < line.End; i++)
                if (glyphs[i].Kind is GlyphKind.Space or GlyphKind.Held)
                {
                    spaces++;
                    normal += glyphs[i].Advance;
                }
            var free = width - line.Indent - line.Width;
            if (spaces > 0 && free > 0 && free <= normal * MostGrowth) perSpace = free / spaces;
        }
        x += align switch
        {
            Align.Right => width - line.Width,
            Align.Centre => (width - line.Width + line.Indent) / 2,
            _ => line.Indent,
        };
        // The colours lie under all letters of the line, because a letter may reach over the edge of its own.
        var edge = x;
        for (var step = _hasColours ? 0 : 1; step < 2; step++, x = edge)
        for (int from = line.Start, to; from < line.End; from = to)
        {
            var run = runs[glyphs[from].Run];
            var start = x;
            for (to = from; to < line.End && glyphs[to].Run == glyphs[from].Run; to++)
                x += glyphs[to].Advance + glyphs[to].Kern + glyphs[to].Kind switch { GlyphKind.Space or GlyphKind.Held => perSpace, GlyphKind.Leader => perLeader, _ => 0 };
            ReadOnlySpan<Glyph> glyphsOfRun = glyphs.AsSpan(from, to - from);
            var end = x - glyphs[to - 1].Kern;
            if (to == line.End && line.Hyphen && hyphens[glyphs[from].Run] is { } hyphen)
            {
                glyphsOfRun = (Glyph[])[.. glyphsOfRun[..^1], glyphsOfRun[^1] with { Kern = 0 }, hyphen];
                end += hyphen.Advance;
            }
            else if (to == line.End && line.Ellipsis)
            {
                var (dot, count) = ellipses![glyphs[from].Run];
                glyphsOfRun = (Glyph[])[.. glyphsOfRun[..^1], glyphsOfRun[^1] with { Kern = 0 }, .. Enumerable.Repeat(dot, count)];
                end += dot.Advance * count;
            }
            else if (to == line.End && painter.IsRead && to < glyphs.Length && glyphs[to].Kind is GlyphKind.Space or GlyphKind.Held or GlyphKind.NewLine && run.Font.Slot(' ') is var space and not 0)
                glyphsOfRun = (Glyph[])[.. glyphsOfRun, new(space, glyphs[from].Run, GlyphKind.Space, 0, 0)]; // read aloud, two lines are one, and words need the space that the end of a line took
            if (step == 0)
            {
                if (run.Highlight is { } behind) painter.Rectangle(start, y, end - start, line.Height, behind);
                continue;
            }
            if (run.Comment is { } comment) painter.Remark(comment, new(start, y, end, y + line.Height));
            var around = run.Lead is { } lead ? painter.StartLink(lead, new(start, y, end, y + line.Height)) : null;
            var apart = run.Language is not null || run.Change is not null;
            var speaking = apart ? painter.StartSpan(run.Language, run.Change) : null;
            if (run.Drawing is { } drawing)
            {
                painter.Drawing(drawing, start, baseline - run.Above - run.Rise);
                if (glyphsOfRun.Length > 1) painter.Glyphs(run.Font, run.Size, run.Colour, start + drawing.Width, baseline - run.Rise, glyphsOfRun[1..], perSpace);
            }
            else if (glyphs[from].Kind == GlyphKind.Leader) Lead(painter, run, glyphs[from], start, x, baseline - run.Rise, from > line.Start, to < line.End);
            else painter.Glyphs(run.Font, run.Size, run.Colour, start, baseline - run.Rise, glyphsOfRun, perSpace);
            var font = run.Font.Font;
            var thickness = run.Size * font.UnderlineThickness / font.UnitsPerEm;
            if (run.Underline) painter.Rectangle(start, baseline - run.Rise - run.Size * font.UnderlinePosition / font.UnitsPerEm, end - start, thickness, run.Colour, ofText: true);
            if (run.Strike) painter.Rectangle(start, baseline - run.Rise - run.Size * font.CapHeight * 0.38 / font.UnitsPerEm, end - start, thickness, run.Colour, ofText: true);
            if (apart) painter.End(speaking);
            if (run.Lead is not null) painter.End(around);
        }
    }

    /// <summary>Fills a part of a line with one character. The places are counted from the edge of the paper, so that dots of one line stand under those of another.</summary>
    private static void Lead(Painter painter, Run run, Glyph mark, double from, double to, double baseline, bool after, bool before)
    {
        const int Most = 5000;
        var step = run.Font.Width(mark.Slot) * run.Size / 1000;
        if (step > 0 && run.Font.Character(mark.Slot) is var sign && !Rune.IsWhiteSpace(sign))
        {
            if (sign.Value == '.')
            {
                // A dot must not look like one of the words or the number beside it.
                if (after) from += run.Size * 0.15;
                if (before) to -= run.Size * 0.15;
            }
            double first = Math.Ceiling(from / step - 0.01), count = Math.Min(Most, Math.Floor(to / step + 0.01) - first);
            if (count > 0)
            {
                var marks = new Glyph[(int)count];
                Array.Fill(marks, new(mark.Slot, mark.Run, GlyphKind.Visible, step, 0));
                painter.Aside(Painter.Looks, () => painter.Glyphs(run.Font, run.Size, run.Colour, first * step, baseline, marks, 0));
            }
        }
        // Whoever hears the line hears no dots, but the words on both sides must not run together.
        if (painter.IsRead && run.Font.Slot(' ') is var space and not 0) painter.Glyphs(run.Font, run.Size, run.Colour, from, baseline, [new(space, mark.Run, GlyphKind.Space, 0, 0)], 0);
    }
}

/// <summary>What a header or a footer may say of its page.</summary>
/// <param name="number">Its number, as it is written.</param>
/// <param name="count">How many pages there are.</param>
/// <param name="titles">The headings that the page is about: the first of each level, level 1 first, and then the last of each.</param>
internal sealed class OnPage(string number, int count, string?[] titles)
{
    /// <summary>How many levels of headings there are.</summary>
    public const int Levels = 6;

    public string Number => number;

    public int Count => count;

    public string?[] Titles => titles;
}

/// <summary>Turns the contents of a paragraph into glyphs.</summary>
internal sealed class Shaper(Document document, Resources resources, PdfOptions options, Effort effort, bool tagged)
{
    /// <summary>How deep links may stand in one another.</summary>
    public const int Deepest = 32;

    /// <summary>Characters printed as something else because no font had them.</summary>
    public SortedSet<Rune> Replaced { get; } = [];

    public Resources Resources => resources;

    private readonly record struct Piece(string Text, TextStyle Style, Lead? Lead, bool IsLeader = false, Run? Drawing = null);

    /// <summary>What Unicode has for something in a line of text that is no text.</summary>
    private const string Object = "\uFFFC";

    // Kept from one paragraph to the next, so that a table of ten thousand cells does not make ten thousand of each.
    private readonly List<Glyph> _glyphs = [];
    private readonly List<Run> _runs = [];
    private readonly List<Glyph?> _hyphens = [];
    private readonly List<Piece> _pieces = [];
    private readonly Dictionary<(FontFamily, bool, bool), FontUse[]> _fonts = [];
    private bool[] _held = [], _words = [];
    private Func<Drawing, Form>? _drawn; // makes emoji
    private Sketcher? _sketcher;
    private readonly (TextStyle Look, Run Run)[] _lastRuns = new (TextStyle, Run)[16];
    private readonly Run[]?[] _only = new Run[]?[16];

    /// <summary>What <see cref="PageNumber"/>, <see cref="PageCount"/> and <see cref="RunningTitle"/> say here, or nothing outside headers and footers.</summary>
    public OnPage? Page { get; set; }

    /// <summary>Where in the document the block is that is laid out now.</summary>
    public Way Way { get; } = new();

    /// <summary>Makes the drawings, each once.</summary>
    public Sketcher Sketcher => _sketcher ??= new(this, effort, Way);

    /// <summary>The headings of the document.</summary>
    public Chapters Chapters => field ??= new(document, effort, all: Plainly);

    /// <summary>Whether the number of the page has been printed since this was last cleared.</summary>
    public bool SaidNumber { get; set; }

    /// <summary>Whether the number of all pages has been printed since this was last cleared.</summary>
    public bool SaidCount { get; set; }

    /// <summary>Whether <see cref="TextStyle.Features"/> count for nothing, because another program will choose the shapes.</summary>
    public bool Plainly { get; init; }

    /// <summary>Whether the text laid out now is that of a note.</summary>
    public bool InNote { get; set; }

    /// <summary>Whether some text has the number of a note in it.</summary>
    public bool HasNotes { get; private set; }

    /// <summary>The notes that the text laid out last speaks of.</summary>
    public List<int> Notes { get; } = [];

    /// <summary>Whether the title of a section has been printed since this was last cleared.</summary>
    public bool SaidTitle { get; set; }

    /// <summary>A target known to lead nowhere, to be refused where it stands.</summary>
    public string? Lost { get; init; }

    /// <summary>For measuring what another program will print: a font or a character that is missing is passed over instead of refused.</summary>
    public bool Lenient { get; init; }

    /// <summary>The pages that <see cref="PageOf"/> asks about, as far as they are known, and the fewest characters to say each with.</summary>
    public Dictionary<string, (int Page, string Number, int Length)> Places { get; } = new(StringComparer.Ordinal);

    // Short texts said lately, because tables say the same things over and over. A new one takes the place of another.
    private readonly (string Text, TextStyle Style, TextShape Shape, int Effort)[] _said = new (string, TextStyle, TextShape, int)[128];

    /// <param name="content">What it says.</param>
    /// <param name="style">The look of the paragraph, complete.</param>
    /// <param name="limited">Whether some of it may be left out.</param>
    public TextShape Shape(IReadOnlyList<Inline> content, TextStyle style, bool limited = false)
    {
        if (limited || content.Count != 1 || content[0] is not Text { Value: { Length: > 0 and <= 24 } text, Style: null }) return New(content, style, limited);
        ref var said = ref _said[(text.GetHashCode() ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(style)) & 127];
        if (said.Style == (object)style && said.Text == text) effort.Add(said.Effort); // as much as if it were done again: what is remembered differs from one run to another
        else
        {
            var left = effort.Left;
            said = (text, style, New(content, style, limited), (int)(left - effort.Left));
        }
        return said.Shape;
    }

    private TextShape New(IReadOnlyList<Inline> content, TextStyle style, bool limited)
    {
        var (glyphs, runs, hyphens, pieces) = (_glyphs, _runs, _hyphens, _pieces);
        glyphs.Clear();
        runs.Clear();
        hyphens.Clear();
        pieces.Clear();
        Notes.Clear();
        Flatten(content, style, null, pieces, 0);
        if (!Plainly) Show(pieces);
        var all = pieces.Count == 1 ? pieces[0].Text : string.Concat(pieces.Select(piece => piece.Text));
        if (_held.Length < all.Length) _held = new bool[Math.Max(256, all.Length)];
        var held = _held.AsSpan(0, all.Length);
        held.Clear();
        if (!pieces.Exists(piece => piece.Style.Change is not null)) LineRules.Hold(all, document.Language, held);
        else LineRules.Hold(all, document.Language, held, pieces.Select(piece => (piece.Text.Length, piece.Style.Change?.Kind)));

        var place = 0;
        var words = Divided(all, pieces); // empty when no word is divided by the rules
        var divided = !words.IsEmpty || all.Contains('\u00AD');
        bool seen = false, empty = false; // on the line so far; whether some line has nothing on it
        (int Start, int End, bool IsAddress) word = default;
        FontUse? current = null;
        TextStyle? currentLook = null; // of the last thing printed: a piece in which nothing is has no say
        Lead? currentLead = null;
        ChangeKind? last = null; // whether the piece before went or came
        ushort lastGlyph = 0;
        ulong taken = 0;
        Script? script = null;
        foreach (var (text, look, lead, leads, drawing) in pieces)
        {
            if (drawing is not null)
            {
                var number = Number(runs);
                runs.Add(drawing);
                if (divided) hyphens.Add(null);
                glyphs.Add(new(0, number, GlyphKind.Visible, drawing.Drawing!.Width, look.LetterSpacing!.Value));
                (current, lastGlyph, seen, place) = (null, 0, true, place + text.Length);
                continue;
            }
            var fonts = Fonts(look);
            // Two pieces next to each other are kerned as one word, whatever their colours, as long as the letters are of one font and size.
            var changed = lead != currentLead || look != currentLook || leads || runs.Count > 0 && runs[^1].IsLeader;
            var unbroken = look.Unbroken == true;
            var features = Plainly ? FontFeatures.None : look.Features ?? FontFeatures.None;
            var ligatures = (features & FontFeatures.Ligatures) != 0 && look.LetterSpacing == 0 && !leads;
            if (text.Length > 0)
            {
                // Between what went and what came in its place there is nothing, and yet they are two words.
                if (look.Change is { } change && last is { } other && other != change.Kind && !unbroken && glyphs is [.., { Kind: GlyphKind.Visible }]) glyphs.Add(new(0, (ushort)(runs.Count - 1), GlyphKind.MayBreak, 0, 0));
                last = look.Change?.Kind;
            }
            var (offset, skip) = (place, 0); // of the piece in all the text; how many more characters are in the last ligature
            var pictures = Array.Exists(fonts, static use => use.Font.IsColoured);
            foreach (var rune in text.EnumerateRunes())
            {
                var here = place;
                place += rune.Utf16SequenceLength;
                if (skip > 0)
                {
                    skip--;
                    continue;
                }
                if (!words.IsEmpty && words[here] && !unbroken && glyphs.Count > 0 && glyphs[^1].Kind == GlyphKind.Visible) glyphs.Add(new(0, (ushort)(runs.Count - 1), GlyphKind.SoftHyphen, 0, 0, Seam: true));
                if (rune.Value is '\r' or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF) || Scripts.IsSilent(rune.Value)) continue; // the ones in the middle ask for another shape of the character before
                var holds = held[here] || unbroken;
                FontUse font;
                ushort slot;
                GlyphKind kind;
                // A digit may begin a key with that digit on it, and nothing else before 0xA9 begins a picture.
                if (pictures && rune.Value is '#' or '*' or (>= '0' and <= '9') or >= 0xA9 && Together(fonts, text.AsSpan(here - offset)) is var (use, picture, characters)) (font, slot, kind, skip) = (use, picture, GlyphKind.Visible, characters - 1);
                else
                {
                    (font, slot, kind) = Find(fonts, rune, holds, half: rune == Rune.ReplacementChar && all[here] != 0xFFFD, features);
                    if (ligatures && kind == GlyphKind.Visible && slot != 0 && font.Ligature(Together(text.AsSpan(here - offset), words.IsEmpty ? default : words[here..]), features) is var (joined, count)) (slot, skip) = (joined, count - 1);
                }
                if (font.Font.IsColoured && slot != 0 && !Plainly) font.Colour(slot, look.Colour!.Value, _drawn ??= Drawer(style));
                if (unbroken && kind is GlyphKind.MayBreak or GlyphKind.SoftHyphen) continue;
                if (font != current || changed)
                {
                    if (font != current || look.Size != currentLook?.Size || look.Rise != currentLook?.Rise) lastGlyph = 0;
                    (current, currentLook, currentLead, changed) = (font, look, lead, false);
                    var number = Number(runs);
                    runs.Add(MakeRun(font, look, lead, leads));
                    if (divided) hyphens.Add(font.Hyphen(tagged) is var hyphen and not 0 ? new(hyphen, number, GlyphKind.Visible, Advance(font, hyphen, look), 0) : null);
                }
                if (leads)
                {
                    if (slot != 0) glyphs.Add(new(slot, (ushort)(runs.Count - 1), GlyphKind.Leader, 2 * Advance(font, slot, look), 0));
                    (seen, lastGlyph) = (true, 0);
                    continue;
                }
                seen |= kind is GlyphKind.Visible or GlyphKind.Held;
                if (kind == GlyphKind.NewLine) (empty, seen) = (empty || !seen, false);
                if (slot == 0)
                {
                    glyphs.Add(new(0, (ushort)(runs.Count - 1), kind, 0, 0));
                    if (kind != GlyphKind.SoftHyphen) lastGlyph = 0;
                    continue;
                }
                var glyph = font.Glyph(slot);
                if (ScriptOf(rune, script) is var spoken && spoken != script)
                {
                    if (script is not null) lastGlyph = 0;
                    script = spoken;
                }
                if (lastGlyph == 0) taken = 0;
                var (kern, own) = lastGlyph == 0 ? default : font.Kern(script ?? Script.Latin, lastGlyph, glyph, ref taken);
                if (kern != 0)
                {
                    var before = glyphs.Count - 1;
                    while (glyphs[before].Slot == 0) before--; // over soft hyphens
                    glyphs[before] = glyphs[before] with { Kern = glyphs[before].Kern + kern * look.Size!.Value / font.Font.UnitsPerEm };
                }
                glyphs.Add(new(slot, (ushort)(runs.Count - 1), kind, Advance(font, slot, look), look.LetterSpacing!.Value + own * look.Size!.Value / font.Font.UnitsPerEm, holds || LineRules.IsSeam(all, here)));
                lastGlyph = glyph;
                if (unbroken || rune.Value is not ('-' or 0x2010) || !LineRules.IsBetweenWords(all, here)) continue;
                if (here >= word.End) word = LineRules.WordAt(all, here); // once for every word, however many hyphens it has
                if (!word.IsAddress) glyphs.Add(new(0, (ushort)(runs.Count - 1), GlyphKind.MayBreak, 0, 0));
            }
        }
        // Only a line with nothing in it is as high as the style of the paragraph says.
        var (above, below) = !seen || empty ? Heights(Fonts(style)[0].Font, style) : default;
        return new([.. glyphs], runs.Count == 1 ? Only(runs[0]) : [.. runs], [.. hyphens], limited ? Ellipses() : null, above, below) { HasNotes = Notes.Count > 0 };
    }

    /// <summary>Gives what was changed, and what somebody has to say something about, the look the document has for it.</summary>
    private void Show(List<Piece> pieces)
    {
        for (var i = 0; i < pieces.Count; i++)
        {
            if (pieces[i] is not { Style: { } style, Drawing: var drawing } piece || (style.Change ?? (object?)style.Comment) is null) continue;
            if (options.Final) throw NotFinal(style.Change is null ? "Somebody still has something to say about this text. Take the comment away" : "The text is still marked as new or as gone. Accept or reject the changes");
            if (_shown.From != (object)style)
            {
                var look = style;
                if (style.Comment is not null) look = Checked(document.Markup.Comment, look);
                if (style.Change is { } change) look = Checked(change.Kind == ChangeKind.Deleted ? document.Markup.Deleted : document.Markup.Inserted, look);
                _shown = (style, look);
            }
            piece = piece with { Style = _shown.To };
            pieces[i] = drawing is null ? piece : piece with
            {
                Drawing = drawing with { Colour = _shown.To.Colour!.Value, Underline = style.Change is not null && _shown.To.Underline == true, Strike = style.Change is not null && _shown.To.Strike == true, Highlight = _shown.To.Highlight, Comment = style.Comment },
            };
        }
    }

    private (TextStyle? From, TextStyle To) _shown;

    /// <summary>A picture that came or went, with the signs of that.</summary>
    public Box Changed(Box picture, ChangeKind kind, TextStyle around)
    {
        if (options.Final) throw NotFinal("The picture is still marked as new or as gone. Accept or reject the changes");
        var look = Checked(kind == ChangeKind.Deleted ? document.Markup.Deleted : document.Markup.Inserted, around);
        return new ChangedBox(picture, look.Colour!.Value, kind == ChangeKind.Deleted);
    }

    public static RefusedException NotFinal(string what) => new(DocumentRejection.NotFinal, $"{what}, or leave out {nameof(PdfOptions)}.{nameof(PdfOptions.Final)}.");

    /// <summary>Makes emoji. It stands apart because it takes the style along, and where it is written every text would have to make room for that.</summary>
    private Func<Drawing, Form> Drawer(TextStyle style) => drawing => new Sketcher(this, effort, new()).Make(drawing, style);

    /// <summary>The beginning of a text in which no word may be divided.</summary>
    private static ReadOnlySpan<char> Together(ReadOnlySpan<char> text, ReadOnlySpan<bool> words)
    {
        text = text[..Math.Min(text.Length, 8)];
        for (var i = 1; i < text.Length; i++) if (!words.IsEmpty && words[i]) return text[..i];
        return text;
    }

    /// <summary>The array for a text of one look, which is what most texts are. The next text mostly has the same.</summary>
    private Run[] Only(Run run)
    {
        ref var only = ref _only[(run.Font.Index * 4 + (int)(run.Size * 4)) & 15];
        return only is not null && ReferenceEquals(only[0], run) ? only : only = [run];
    }

    /// <summary>The letters that may start a new line by the rules of <see cref="TextStyle.Hyphenation"/>, or nothing when the text has none.</summary>
    private ReadOnlySpan<bool> Divided(string all, List<Piece> pieces)
    {
        var any = false;
        foreach (var piece in pieces) any |= piece.Style.Hyphenation is not null;
        if (!any) return default;
        if (_words.Length < all.Length) _words = new bool[Math.Max(256, all.Length)];
        var words = _words.AsSpan(0, all.Length);
        words.Clear();
        var last = (0, false);
        for (int i = 0, from = 0, to = 0; i < pieces.Count; i++)
        {
            to += pieces[i].Text.Length;
            var rules = pieces[i].Style.Hyphenation;
            if (i + 1 < pieces.Count && pieces[i + 1].Style.Hyphenation == rules) continue; // a word may go on in the next piece
            if (rules is not null) Typography.LineRules.Divide(all, from, to, rules, words, ref last);
            effort.Add(to - from);
            from = to;
        }
        return words;
    }

    /// <summary>The ellipsis of every run: one character, or three dots when the font does not have it, or nothing when it has no dot either.</summary>
    private (Glyph, int)[] Ellipses()
    {
        var found = new (Glyph, int)[_runs.Count];
        for (var i = 0; i < found.Length; i++)
        {
            var run = _runs[i];
            var (slot, count) = run.Font.Slot(0x2026) is var one and not 0 ? (one, 1) : (run.Font.Slot('.'), 3);
            found[i] = slot == 0 ? default : (new(slot, (ushort)i, GlyphKind.Visible, run.Font.Width(slot) * run.Size / 1000, 0), count);
        }
        return found;
    }

    /// <summary>The script after this character. Digits, spaces and the like belong to whatever stands before them.</summary>
    private static Script? ScriptOf(Rune rune, Script? before) => rune.Value switch
    {
        < 0x370 => before is not Script.Latin && Rune.IsLetter(rune) ? Script.Latin : before,
        < 0x400 or >= 0x1F00 and < 0x2000 => Script.Greek,
        < 0x530 or >= 0x1C80 and < 0x1C90 or >= 0xA640 and < 0xA6A0 => Script.Cyrillic,
        _ => before is not Script.Latin && Rune.IsLetter(rune) ? Script.Latin : before,
    };

    private static double Advance(FontUse font, ushort slot, TextStyle look) => font.Font.Advance(font.Glyph(slot)) * look.Size!.Value / font.Font.UnitsPerEm;

    private static ushort Number(List<Run> runs) =>
        runs.Count < ushort.MaxValue ? (ushort)runs.Count : throw new RefusedException(DocumentRejection.TooLarge, "A paragraph changes its look over 65,000 times.");

    private Run MakeRun(FontUse font, TextStyle look, Lead? lead, bool leads)
    {
        if (lead is not null || leads) return NewRun(font, look, lead, leads);
        ref var last = ref _lastRuns[System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(look) & 15];
        if (last.Look != (object)look || last.Run.Font != font) last = (look, NewRun(font, look, null, false));
        return last.Run;
    }

    /// <summary>The picture that several characters make together, in the first font that has it.</summary>
    private static (FontUse Font, ushort Slot, int Count)? Together(FontUse[] fonts, ReadOnlySpan<char> text)
    {
        foreach (var font in fonts) if (font.Font.IsColoured && font.Sequence(text) is var (slot, count)) return (font, slot, count);
        return null;
    }

    private Run NewRun(FontUse font, TextStyle look, Lead? lead, bool leads)
    {
        var language = tagged && look.Language is { Length: > 0 } own && !string.Equals(own, document.Language, StringComparison.OrdinalIgnoreCase) ? own : null;
        if (language is not null && !LineRules.IsLanguage(language)) throw new RefusedException(DocumentRejection.NotAccessible, $"The text is in '{language}', which is not a language, such as pl or en-GB.");
        var (above, below) = Heights(font.Font, look);
        return new(font, look.Size!.Value, look.Colour!.Value, look.Rise!.Value, look.Underline!.Value, look.Strike!.Value, lead, above, below, leads, language) { Highlight = look.Highlight, Comment = look.Comment, Change = tagged ? look.Change?.Kind : null };
    }

    /// <summary>Room for a line above and below its baseline.</summary>
    private static (double Above, double Below) Heights(Font face, TextStyle look)
    {
        var size = look.Size!.Value;
        double ascent = size * face.Ascender / face.UnitsPerEm, descent = -size * face.Descender / face.UnitsPerEm, gap = size * face.LineGap / face.UnitsPerEm;
        var spare = ((ascent + descent + gap) * look.LineHeight!.Value - ascent - descent) / 2; // shared out above and below the letters
        return (ascent + spare, descent + spare);
    }

    private void Flatten(IReadOnlyList<Inline> content, TextStyle style, Lead? lead, List<Piece> pieces, int depth)
    {
        if (depth > Deepest) throw new RefusedException(DocumentRejection.Misplaced, $"Links stand inside links over {Deepest} deep.");
        for (var i = 0; i < content.Count; i++)
        {
            var inline = content[i];
            effort.Add(Effort.Inline + ((inline as Text)?.Value?.Length ?? 0));
            switch (inline)
            {
                case Text text:
                    if (!string.IsNullOrEmpty(text.Value)) pieces.Add(new(Accents.Compose(text.Value), Checked(text.Style, style), lead));
                    break;
                case Link link:
                    var (look, to) = (Checked(link.Style, style), CheckTarget(link.Target));
                    Way.Enter(nameof(Link.Content), i);
                    Flatten(link.Content, look, new(to, tagged ? Builder.Plain(link.Content, number: Chapters.Find) : ""), pieces, depth + 1);
                    Way.Back(Way.Length - 1);
                    break;
                case InlineDrawing drawing:
                    Way.Enter(nameof(Link.Content), i);
                    pieces.Add(new(Object, Marked(drawing.Change, style), lead, Drawing: Stand(drawing, style, lead)));
                    Way.Back(Way.Length - 1);
                    break;
                case InlineImage image:
                    Way.Enter(nameof(Link.Content), i);
                    pieces.Add(new(Object, Marked(image.Change, style), lead, Drawing: Stand(image, style, lead)));
                    Way.Back(Way.Length - 1);
                    break;
                case PageNumber here:
                    SaidNumber = true;
                    pieces.Add(new(Numbers().Number, Checked(here.Style, style), lead));
                    break;
                case PageCount count:
                    SaidCount = true;
                    pieces.Add(new(Numbers().Count.ToString(CultureInfo.InvariantCulture), Checked(count.Style, style), lead));
                    break;
                case PageOf place:
                    if (string.IsNullOrEmpty(place.Id) || "#" + place.Id == Lost) throw LeadsNowhere("#" + place.Id);
                    if (!Places.TryGetValue(place.Id, out var known)) Places[place.Id] = known = (0, "0", 1);
                    // Room for more digits is made of spaces as wide as one.
                    pieces.Add(new(known.Number.PadLeft(known.Length, '\u2007'), Checked(place.Style, style), lead));
                    break;
                case Blank blank:
                    if (options.Final) throw NotFinal($"'{blank.Name}' is still to be filled in. Fill it in");
                    pieces.Add(new(Accents.Compose(blank.Shown), Checked(blank.Style, Checked(document.Markup.Blank, style)), lead));
                    break;
                case NumberOf number:
                    pieces.Add(new(Chapters.Number(number), Checked(number.Style, style), lead));
                    break;
                case Footnote note:
                    if (InNote) throw new RefusedException(DocumentRejection.Misplaced, "A note stands in another note.");
                    if (Page is not null || Chapters.Place(note) is not (> 0 and var its)) throw NoPlaceForNote();
                    Notes.Add(its);
                    HasNotes = true;
                    pieces.Add(new(Accents.Compose(Chapters.Note(its).Mark), Raised(Marked(note.Change, style)), new("#" + Builder.NameOfNote(its), tagged ? Builder.Plain(note.Content, number: Chapters.Find) : "", its)));
                    break;
                case RunningTitle title:
                    CheckTitle(title, Page is not null);
                    SaidTitle = true;
                    if (Page!.Titles[title.Level - 1 + (title.Last ? OnPage.Levels : 0)] is { Length: > 0 } words) pieces.Add(new(Accents.Compose(words), Checked(title.Style, style), lead));
                    break;
                case Leader leader:
                    effort.Add(Effort.Block); // it can fill a line with more than it says
                    pieces.Add(new(char.IsWhiteSpace(leader.Mark) || char.IsControl(leader.Mark) ? " " : leader.Mark.ToString(), Checked(leader.Style, style), lead, IsLeader: true));
                    break;
                case null:
                    break;
                default:
                    throw new RefusedException(DocumentRejection.Misplaced, $"Druk does not know {inline.GetType().Name}.");
            }
        }
    }

    /// <summary>A style with a change of its own.</summary>
    public static TextStyle Marked(TextChange? change, TextStyle style) => change is null || change == style.Change ? style : style with { Change = change };

    /// <summary>Has a drawing stand in a line of text.</summary>
    private Run Stand(InlineDrawing shown, TextStyle style, Lead? lead)
    {
        var drawing = shown.Drawing ?? throw new RefusedException(DocumentRejection.Misplaced, "A drawing in a line of text is missing.");
        if (tagged && Page is null) Builder.CheckDescription(drawing.Description);
        effort.Add(Effort.Block);
        var form = Sketcher.Make(drawing, style);
        var (width, height) = Builder.DrawingSize(drawing, double.PositiveInfinity);
        RefusedException.Check(shown.Depth, "How far a drawing reaches below its line", -2000, 2000);
        var (larger, depth) = (Larger(shown.TextSize, style), shown.Depth);
        (width, height, depth) = (width * larger, height * larger, depth * larger);
        RefusedException.Check(height, "The height of a drawing");
        return Stand(new(form, null, width / drawing.CanvasWidth, width, height, drawing.Description), depth, style, lead);
    }

    /// <summary>Has a picture stand in a line of text.</summary>
    private Run Stand(InlineImage shown, TextStyle style, Lead? lead)
    {
        var (width, height, depth) = Measure(shown, style);
        if (tagged && Page is null) Builder.CheckDescription(shown.Description);
        effort.Add(Effort.Block);
        return Stand(new(null, shown.Picture, 1, width, height, shown.Description), depth, style, lead);
    }

    private Run Stand(Within shown, double depth, TextStyle style, Lead? lead) =>
        new(Fonts(style)[0], style.Size!.Value, style.Colour!.Value, style.Rise!.Value, false, false, lead, shown.Height - depth, depth, false, null) { Drawing = shown };

    /// <summary>How large a picture in a line of text is, and how far it reaches below the line.</summary>
    public static (double Width, double Height, double Depth) Measure(InlineImage shown, TextStyle style)
    {
        var (width, height) = Builder.PictureSize(shown.Alone, double.PositiveInfinity);
        RefusedException.Check(shown.Depth, "How far a picture reaches below its line", -2000, 2000);
        var larger = Larger(shown.TextSize, style);
        return (RefusedException.Check(width * larger, "The width of a picture"), RefusedException.Check(height * larger, "The height of a picture"), shown.Depth * larger);
    }

    /// <summary>How many times larger than it was made something in a line of text is.</summary>
    public static double Larger(double? size, TextStyle style) => size is { } made ? style.Size!.Value / RefusedException.Check(made, "The size of the text that something in a line was made for", 0.5, 2000) : 1;

    public static RefusedException NoPlaceForNote() => new(DocumentRejection.Misplaced, "Notes work only in the body of the document, and not in what comes back on other pages.");

    public static void CheckTitle(RunningTitle title, bool edge)
    {
        if (title.Level is < 1 or > 6) throw new RefusedException(DocumentRejection.WrongNumber, $"There are no headings of level {title.Level}. The levels are 1 to 6.");
        if (!edge) throw new RefusedException(DocumentRejection.Misplaced, "Titles of sections work only in headers and footers.");
    }

    private const double Smaller = 0.65, Higher = 0.35;

    /// <summary>The look of the number of a note.</summary>
    public static TextStyle Raised(TextStyle style) => Checked(new() { Size = Math.Max(0.5, style.Size!.Value * Smaller), Rise = style.Rise + style.Size * Higher, Underline = false, Strike = false, LetterSpacing = 0, Unbroken = true }, style);

    private OnPage Numbers() => Page ?? throw new RefusedException(DocumentRejection.Misplaced, "Page numbers work only in headers and footers.");

    private static TextStyle Checked(TextStyle? style, TextStyle under)
    {
        if (style is null) return under;
        var full = style.Over(under);
        if (full.Script is { } script)
        {
            // Turned into numbers at once, so that text in it does not become smaller again.
            var whole = full.Size!.Value;
            full = script switch
            {
                TextScript.Normal => full with { Script = null },
                TextScript.Superscript => full with { Script = null, Size = Math.Max(Math.Min(whole, 0.5), whole * Smaller), Rise = full.Rise + whole * Higher },
                TextScript.Subscript => full with { Script = null, Size = Math.Max(Math.Min(whole, 0.5), whole * Smaller), Rise = full.Rise - whole * 0.15 },
                _ => throw new RefusedException(DocumentRejection.WrongNumber, $"There is no script {script}."),
            };
        }
        RefusedException.Check(full.Size!.Value, "A font size", 0.5, 2000);
        RefusedException.Check(full.LineHeight!.Value, "A line height", 0.1, 20);
        RefusedException.Check(full.LetterSpacing!.Value, "Letter spacing", -100, 1000);
        RefusedException.Check(full.Rise!.Value, "The rise of text", -2000, 2000);
        // The file has two decimals, and text measured with more of them would run away from its place.
        var size = Rounding.To(full.Size!.Value, 2);
        return size == full.Size ? full : full with { Size = size };
    }

    public static TextStyle Combine(TextStyle? style, TextStyle under) => Checked(style, under);

    public static RefusedException LeadsNowhere(string target) => new(DocumentRejection.WrongLink, $"The text points to '{target}', and no block has the Id '{target[1..]}'.");

    public string CheckTarget(string target)
    {
        if (target == Lost) throw LeadsNowhere(target);
        if (target.StartsWith('#') && target.Length > 1) return target;
        return Pdf.Address.Clean(target) ?? throw new RefusedException(DocumentRejection.WrongLink, $"'{target}' is not an address to link to. Use http, https, mailto, tel or # and the Id of a block.");
    }

    /// <summary>The font a style asks for, and the ones to look in after it.</summary>
    private FontUse[] Fonts(TextStyle look)
    {
        return _fonts.TryGetValue((look.Font!, look.Bold!.Value, look.Italic!.Value), out var known) ? known : NewFonts(look, look.Bold.Value, look.Italic.Value);
    }

    private FontUse[] NewFonts(TextStyle look, bool bold, bool italic)
    {
        if (look.Font!.Regular is null) throw new RefusedException(DocumentRejection.MissingFont, "A typeface has no upright font.");
        var first = look.Font.Pick(bold, italic) ?? (Lenient ? look.Font.Regular : null)
            ?? throw new RefusedException(DocumentRejection.MissingFont, $"The typeface of {look.Font.Regular.Name} has no {(bold, italic) switch { (true, false) => "bold", (false, true) => "italic", _ => "bold italic" }} font, and the document uses it.");
        return _fonts[(look.Font!, bold, italic)] = [resources.Use(first), .. document.Fallback.Select((family, i) =>
            resources.Use(family?.Pick(bold, italic) ?? family?.Regular ?? throw new RefusedException(DocumentRejection.MissingFont, $"{nameof(Document.Fallback)}[{i}] has no upright font.")))];
    }

    private (FontUse Font, ushort Slot, GlyphKind Kind) Find(FontUse[] fonts, Rune rune, bool held, bool half, FontFeatures features)
    {
        var first = fonts[0];
        switch (rune.Value)
        {
            case '\n' or 0x2028 or 0x2029:
                return (first, 0, GlyphKind.NewLine);
            case 0xAD:
                return (first, 0, GlyphKind.SoftHyphen);
            case 0x200B:
                return (first, 0, GlyphKind.MayBreak);
            case '\t':
                rune = new(' ');
                break;
        }
        if (tagged && Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse)
            throw new RefusedException(DocumentRejection.NotAccessible, $"U+{rune.Value:X4} means something in one font only, and nobody can read it aloud. Show it as a picture with a {nameof(Image.Description)}.");
        var kind = rune.Value switch
        {
            ' ' => held ? GlyphKind.Held : GlyphKind.Space,
            0xA0 => GlyphKind.Held,
            0x2007 or 0x202F => GlyphKind.Visible, // these hold words together as well, and stay as wide as they are
            _ => Rune.GetUnicodeCategory(rune) == UnicodeCategory.SpaceSeparator ? GlyphKind.Space : GlyphKind.Visible,
        };
        // Some fonts have an empty glyph for these, but nobody means to print one.
        var strange = !half && !Lenient && Scripts.NeedMore(rune.Value);
        if (!half && !strange && !Rune.IsControl(rune) && rune.Value != 0xFFFE) foreach (var use in fonts) if (use.Slot(rune.Value, features) is var slot and not 0) return (use, slot, kind);
        if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.SpaceSeparator && first.Font.Glyph(' ') is var space and not 0) return (first, first.Slot(rune.Value, space), kind);
        if (Lenient) return (first, 0, kind);
        if (options.Replacement is { } replacement && !Rune.IsControl(replacement))
        {
            Replaced.Add(rune);
            foreach (var use in fonts) if (use.Slot(replacement.Value) is var slot and not 0) return (use, slot, GlyphKind.Visible);
        }
        if (strange)
            throw new RefusedException(DocumentRejection.UnknownScript, Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format
                ? $"The text has the character U+{rune.Value:X4}, which nobody sees. It makes what stands by it run from right to left, and Druk cannot do that. Leave it out, or set {nameof(PdfOptions)}.{nameof(PdfOptions.Replacement)}."
                : $"Druk cannot set the character U+{rune.Value:X4} ({rune}). Its script runs from right to left, or its letters change beside one another. Show such text as a picture with a {nameof(Image.Description)}, or set {nameof(PdfOptions)}.{nameof(PdfOptions.Replacement)}.");
        if (half) throw new RefusedException(DocumentRejection.MissingCharacter, $"The text has half of a character in it: one of two UTF-16 surrogates. Mend the text, or set {nameof(PdfOptions)}.{nameof(PdfOptions.Replacement)}.");
        throw new RefusedException(DocumentRejection.MissingCharacter,
            $"No font has the character U+{rune.Value:X4}{(Rune.IsControl(rune) ? "" : $" ({rune})")}. Add a typeface that has it to {nameof(Document)}.{nameof(Document.Fallback)}, or set {nameof(PdfOptions)}.{nameof(PdfOptions.Replacement)}.");
    }
}
