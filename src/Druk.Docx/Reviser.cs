using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Druk.Versions;

namespace Druk.Docx;

/// <summary>
/// Puts edits into somebody else's Word file as changes that Word shows (ISO/IEC 29500-1, 17.13). Only paragraphs that change are written anew. Whoever refuses all the changes has
/// the words from before, and whoever takes them has those of the edits; every paragraph is read once more to see that this is so.
/// </summary>
internal sealed partial class Reviser(WordFile file, IReadOnlyList<WordEdit> edits, WordReviseOptions options, CancellationToken ct)
{
    /// <summary>Words that go and others that come in their place, by where they stand in the paragraph.</summary>
    private sealed class Hunk(int from, int to, string text, List<int> edits)
    {
        public int From { get; } = from;

        public int To { get; } = to;

        public string Text { get; } = text;

        /// <summary>Whose they are.</summary>
        public List<int> Edits { get; } = edits;

        /// <summary>The marks for them.</summary>
        public List<XElement> Made { get; } = [];

        /// <summary>Whether digits above or below the line are written as such in the text, so that all others stand on it.</summary>
        public bool IsSeen { get; init; }

        /// <summary>Which of the things that stand at its place and are no text it comes behind, counted from 0, or -1 when it comes before the first one. Nothing when nobody knows.</summary>
        public int? Behind { get; init; }
    }

    /// <summary>A run, or what is left of one, all of which has the same fate.</summary>
    private readonly record struct Atom(XElement Run, int From, int To, Bit Kind, int Field, int Hunk);

    /// <summary>What is to happen to one paragraph.</summary>
    private sealed class Plan
    {
        public int Whole { get; set; } = -1;

        public int Gone { get; set; } = -1;

        public List<(int Edit, int From, int To, string Text)> Parts { get; } = [];

        public List<(int Edit, int From, int To)> Remarks { get; } = [];

        public List<int> Before { get; } = [];

        public List<int> After { get; } = [];

        /// <summary>Whether it goes with the whole row of a table, so that nothing has to stay in its cell.</summary>
        public bool IsRow { get; set; }

        /// <summary>Whether what the edit says is written elsewhere.</summary>
        public bool IsQuiet { get; set; }
    }

    private const int LongestText = 1_000_000;

    private readonly XNamespace _w = file.Document.Root.Name.Namespace;
    private readonly Comparer _comparer = new();
    private readonly SortedDictionary<int, Plan> _plans = [];
    private readonly List<WordProblem> _problems = [], _notices = [];
    private readonly List<(int Id, string Text)> _said = [];
    private readonly HashSet<int> _ids = [];
    private readonly List<XElement> _lists = [], _kinds = []; // that are new
    private readonly Dictionary<int, (int First, int Last)> _groups = [];
    private readonly Dictionary<OpenPart, Dictionary<string, string>> _targets = []; // of links
    private OpenPart? _numbering;
    private WordText? _reader;
    private int _next, _hints;

    /// <param name="only">Whether nobody wants the file, only what is wrong.</param>
    /// <param name="always">Whether the file may be one that allows no changes, because nobody gets the new one.</param>
    public WordReviseResult Revise(bool only = false, bool always = false)
    {
        if (!always && file.Lock is { } closed && edits.Count > 0 && !(!file.IsSigned && file.Guard == "comments" && edits.All(edit => edit is WordEdit.Remark)))
            return new WordReviseResult.Rejected(Fixed<WordProblem>.Of([new(WordProblemKind.Protected, -1, closed)]));
        for (var i = 0; i < edits.Count; i++) Prepare(i);
        if (_problems.Count > 0) return Rejected();

        foreach (var part in file.Spots.Select(spot => spot.Part).Distinct())
            foreach (var one in part.Root.Descendants())
                Know(one);
        var comments = file.Related(file.MainPath, "comments").Select(path => file.Part(path)).FirstOrDefault();
        if (comments is not null) foreach (var one in comments.Root.Descendants()) Know(one);

        var (changed, filled) = (new Dictionary<OpenPart, List<(int, int, string)>>(), new HashSet<XElement>());
        foreach (var (number, plan) in _plans)
        {
            ct.ThrowIfCancellationRequested();
            var spot = file.Spots[number - 1];
            _isFilled = false;
            if (Write(number, plan, spot) is not { } text) continue;
            var (from, to) = spot.Part.Place(spot.Element);
            if (!changed.TryGetValue(spot.Part, out var places)) changed[spot.Part] = places = [];
            places.Add((from, to, text));
            if (!_isFilled) continue;
            foreach (var hint in spot.Element.Ancestors(_w + "sdt").SelectMany(Hints))
                if (filled.Add(hint)) places.Add((spot.Part.Place(hint).From, spot.Part.Place(hint).To, ""));
        }
        Rows(changed);
        if (_problems.Count > 0) return Rejected();
        if (only) return new WordReviseResult.Done([], []);
        var made = changed.ToDictionary(one => one.Key.Path, one => one.Key.With(one.Value), StringComparer.OrdinalIgnoreCase);
        if (_said.Count > 0) Say(comments, made);
        if (_lists.Count > 0) made[_numbering!.Path] = With(_numbering);
        _notices.Sort((one, other) => one.Edit.CompareTo(other.Edit));
        return new WordReviseResult.Done(file.Zip.With(made, ct), Fixed<WordProblem>.Of(_notices));

        void Know(XElement one)
        {
            if (int.TryParse((string?)one.Attribute(_w + "id"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id)) _ids.Add(id);
        }

        WordReviseResult.Rejected Rejected() => new(Fixed<WordProblem>.Of([.. _problems.OrderBy(one => one.Edit)]));
    }

    private bool _isFilled; // whether new words have come into the paragraph, or new ones beside it

    /// <summary>What says of a control that it has only its hint in it, such as Enter amount, which Word takes away as a whole when somebody clicks on it. Who has put something in does not want that.</summary>
    private IEnumerable<XElement> Hints(XElement control) => control.Elements().Where(one => one.Name != _w + "sdtContent").Descendants(_w + "showingPlcHdr");

    /// <summary>Who replaces 14 / 30 days by 30 days has chosen, though nothing new comes into the control. What stays there is no hint any more.</summary>
    private void Choose(XElement paragraph, WordFile.Spot spot, List<Hunk> hunks)
    {
        var cuts = hunks.FindAll(hunk => hunk.From < hunk.To && hunk.Edits.Exists(edit => edits[edit] is WordEdit.Replace one && !string.IsNullOrWhiteSpace(one.Text)));
        if (cuts.Count == 0) return;
        var (phrase, touched, left) = (new Phrase(paragraph, spot.Open), new HashSet<XElement>(), new HashSet<XElement>()); // the controls out of which something goes, and in which something stays
        var (cut, gone) = (0, 0);
        foreach (var piece in phrase.Pieces)
        {
            if (piece.Kind != Bit.Text || piece.From == piece.To) continue;
            while (cut < cuts.Count && cuts[cut].To <= piece.From) cut++;
            while (gone < hunks.Count && hunks[gone].To <= piece.From) gone++;
            var (isTouched, at, stays) = (cut < cuts.Count && cuts[cut].From < piece.To, piece.From, false);
            for (var i = gone; i < hunks.Count && hunks[i].From < piece.To && !stays; at = Math.Max(at, hunks[i++].To)) stays = hunks[i].From > at && !phrase.Text.AsSpan(at..hunks[i].From).IsWhiteSpace();
            stays |= at < piece.To && !phrase.Text.AsSpan(at..piece.To).IsWhiteSpace();
            _isFilled |= stays; // for those around all of it
            if (isTouched || stays)
                foreach (var control in piece.Run.Ancestors(_w + "sdt"))
                {
                    if (isTouched) touched.Add(control);
                    if (stays) left.Add(control);
                }
        }
        touched.IntersectWith(left);
        touched.SelectMany(Hints).ToList().ForEach(hint => hint.Remove());
    }

    /// <summary>Whether all of a paragraph stands in a control that takes no second one and no mark of a comment.</summary>
    private bool IsInPlain(int number) => file.Spots[number - 1].Element.Ancestors(_w + "sdt").Any(Phrase.IsPlain);

    private void Wrong(WordProblemKind kind, int edit, string message) => _problems.Add(new(kind, edit, message));

    private void Note(WordProblemKind kind, int edit, string message)
    {
        if (!_notices.Exists(one => one.Kind == kind && one.Edit == edit && one.Message == message)) _notices.Add(new(kind, edit, message));
    }

    // What each edit wants, and whether that can be.

    private void Prepare(int i)
    {
        var number = edits[i] is { } given ? given.Paragraph : 0;
        if (!Known(number)) return;
        var edit = edits[i];
        var paragraph = file.Paragraphs[number - 1];
        var says = edit is WordEdit.Remark remark ? remark.Text : edit.Comment;
        if (says is not null)
        {
            if (string.IsNullOrWhiteSpace(says)) Wrong(WordProblemKind.Text, i, "The comment is empty.");
            else if (IsText(says) && paragraph.Place != WordPlace.Body) Wrong(WordProblemKind.Locked, i, $"Paragraph {number} stands in a note, a header, a footer or a box, and only the text itself can have comments.");
            else if (edit is WordEdit.Replace or WordEdit.Delete or WordEdit.Remark && IsInPlain(number)) Wrong(WordProblemKind.Locked, i, $"Paragraph {number} stands in a control for a plain text, a date or a choice, and Word allows no comment in it. Leave the comment out, or put it on another paragraph.");
        }
        if (paragraph.Lock is { } reason && edit is not WordEdit.Remark && !(reason == WordFile.Covered && edit is WordEdit.InsertRow or WordEdit.DeleteRow))
        {
            Wrong(WordProblemKind.Locked, i, $"Paragraph {number} cannot be changed. {reason}");
            return;
        }
        if (edit is WordEdit.InsertRow row)
        {
            if (row.Like is { } its && !Known(its) || !row.Cells.All(IsText)) return;
            Prepare(i, row);
            return;
        }
        if (edit is WordEdit.DeleteRow gone)
        {
            Prepare(i, gone);
            return;
        }
        if (!_plans.TryGetValue(number, out var plan)) _plans[number] = plan = new();
        switch (edit)
        {
            case WordEdit.Replace one:
                if (!IsText(one.Text) || IsPlaceAlone(one.Old, one.At)) return;
                if (plan.Gone >= 0 || plan.Whole >= 0 || one.Old is null && plan.Parts.Count > 0)
                {
                    Wrong(WordProblemKind.Clash, i, $"Another edit changes the whole of paragraph {number}, or this one does and another one a part of it.");
                    return;
                }
                if (one.Old is null)
                {
                    if (LabelIn(paragraph.Text, paragraph.Label) is null && HasLabel(one.Text, paragraph.Label)) return;
                    plan.Whole = i;
                    return;
                }
                if (!IsText(one.Old) || Find(one.Old, one.At) is not { } place) return;
                if (plan.Parts.Exists(part => part.From < place.To && place.From < part.To)) Wrong(WordProblemKind.Clash, i, $"Two edits change the same words of paragraph {number}.");
                else plan.Parts.Add((i, place.From, place.To, one.Text));
                return;
            case WordEdit.Delete:
                if (plan.Gone >= 0 || plan.Whole >= 0 || plan.Parts.Count > 0) Wrong(WordProblemKind.Clash, i, $"Another edit changes paragraph {number}, which this one takes out.");
                else plan.Gone = i;
                return;
            case WordEdit.Insert one:
                if (one.Like is { } like && !Known(like) || !IsText(one.Text) || HasLabel(one.Text, file.Paragraphs[(one.Like ?? number) - 1].Label)) return;
                // Where the end of a paragraph is marked as deleted, it and the next one are one, and nothing can stand between them.
                var (first, last) = Group(number);
                var (isFront, side) = (one.Before, number);
                if (first != last)
                {
                    var (front, back) = one.Before ? (first..number, number..(last + 1)) : (first..(number + 1), (number + 1)..(last + 1));
                    isFront = !Says(front) || one.Before && Says(back);
                    side = isFront ? first : last;
                    if (file.Paragraphs[side - 1].Lock is { } closed)
                    {
                        Wrong(WordProblemKind.Locked, i, $"Paragraph {number} is one with paragraph {side}, because the end between them is marked as deleted, and that one cannot be changed. {closed}");
                        return;
                    }
                    if (Says(front) && Says(back)) Note(WordProblemKind.Joined, i, $"Paragraph {number} is one with the next to it, because the end between them is marked as deleted, so the new one stands {(isFront ? "before" : "behind")} both.");
                    if (!_plans.TryGetValue(side, out plan)) _plans[side] = plan = new();
                }
                if (isFront && file.Spots[side - 1].Element.Descendants().Any(its => its.Name == _w + "footnoteRef" || its.Name == _w + "endnoteRef"))
                    Wrong(WordProblemKind.Locked, i, $"Paragraph {number} begins with the number of a note, so nothing can stand before it. Put the text in behind it.");
                else if (IsInPlain(side))
                    Wrong(WordProblemKind.Locked, i, $"Paragraph {number} stands in a control that takes only one paragraph.");
                else if (one.Restarts && file.Counting.ListOf(file.Spots[(one.Like ?? number) - 1].Element) is null)
                    Wrong(WordProblemKind.List, i, $"Paragraph {one.Like ?? number} has no number, so no list can begin with one that is like it.");
                else if (plan.IsRow) Wrong(WordProblemKind.Clash, i, $"Another edit takes out the row in which paragraph {number} stands.");
                else (isFront ? plan.Before : plan.After).Add(i);
                return;
            case WordEdit.Remark one:
                if (IsPlaceAlone(one.Quote, one.At)) return;
                if (one.Quote is null) plan.Remarks.Add((i, 0, paragraph.Text.Length));
                else if (IsText(one.Quote) && Find(one.Quote, one.At) is { } quoted) plan.Remarks.Add((i, quoted.From, quoted.To));
                return;
        }

        bool Says(Range numbers)
        {
            for (var at = numbers.Start.Value; at < numbers.End.Value; at++) if (file.Paragraphs[at - 1] is { Place: not WordPlace.TextBox } one && (one.Text.Length > 0 || one.HasMore)) return true;
            return false;
        }

        bool Known(int number)
        {
            if (number >= 1 && number <= file.Paragraphs.Count) return true;
            Wrong(WordProblemKind.NoParagraph, i, $"There is no paragraph {number}. The file has {file.Paragraphs.Count}, counted from 1.");
            return false;
        }

        bool IsText(string text)
        {
            if (text.Length > LongestText) Wrong(WordProblemKind.Text, i, $"The text is longer than {LongestText:N0} characters.");
            else if (!(edit.IsExact ? Words.IsXml(text) : Words.IsPlain(text))) Wrong(WordProblemKind.Text, i, "The text holds characters that no file can have, such as those that steer old printers.");
            else return true;
            return false;
        }

        // Whoever sees "§ 3" before a paragraph likes to write it there once more.
        bool HasLabel(string text, string? label)
        {
            if (edit.IsExact || LabelIn(text, label) is not { } its) return false;
            Wrong(WordProblemKind.Text, i, $"Word writes '{label}' or the next number before this paragraph by itself, so the text must not begin with '{its}'.");
            return true;
        }

        static string? LabelIn(string text, string? label)
        {
            if (label is null || !label.Any(char.IsLetterOrDigit)) return null;
            var (start, shape) = (text.TrimStart(), Shape(label));
            var end = start.IndexOfAny([' ', '\t', '\u00A0'], Math.Min(label.TrimEnd().Count(one => one is ' ' or '\u00A0') is var spaces and > 0 ? Skip(start, spaces) : 0, start.Length));
            return end > 0 && Shape(start[..end]) == shape ? start[..end] : null;
        }

        static int Skip(string text, int spaces)
        {
            var at = 0;
            for (; at < text.Length && spaces > 0; at++) if (text[at] is ' ' or '\u00A0') spaces--;
            return at;
        }

        // All numbers look the same, and so do all single letters.
        static string Shape(string label)
        {
            var made = new StringBuilder();
            foreach (var one in label.Trim().Replace('\u00A0', ' '))
                if (char.IsAsciiDigit(one)) _ = made.Length > 0 && made[^1] == '0' ? made : made.Append('0');
                else made.Append(one);
            return made.Length == 2 && char.IsAsciiLetter(made[0]) && !char.IsLetterOrDigit(made[1]) ? "a" + made[1] : made.ToString();
        }

        bool IsPlaceAlone(string? words, int? place)
        {
            if (place is null || words is not null) return false;
            Wrong(WordProblemKind.Text, i, "It says where the words begin, but not which words they are.");
            return true;
        }

        (int From, int To)? Find(string words, int? place)
        {
            if (words.Length == 0)
            {
                Wrong(WordProblemKind.Text, i, "The words to look for are empty. Leave them out to mean the whole paragraph.");
                return null;
            }
            words = words.ReplaceLineEndings("\n");
            if (place is { } known)
            {
                if (known >= 0 && known <= paragraph.Text.Length - words.Length && paragraph.Text.AsSpan(known, words.Length) is var there
                    && (there.SequenceEqual(words) || Fold(there.ToString()) == Fold(words) || paragraph.Raised is { } lifted && Fold(lifted.Substring(known, words.Length)) == Fold(words))) return (known, known + words.Length);
                Wrong(WordProblemKind.NotFound, i, $"Paragraph {number} does not say '{Short(words)}' at place {known}, counted from 0. It says: '{Short(paragraph.Text)}'.");
                return null;
            }
            // Whoever writes article 417¹ says what people see, and the file holds the digits of 4171. Without such a digit nobody knows which of the two it is, so both count.
            // With one, it may also be a sign of its own in the file, such as that of a typed m², beside digits that only look so.
            string[] ways = paragraph.Raised is { } raised && words.AsSpan().ContainsAny(RaisedDigits.All) ? [raised, paragraph.Text] : [paragraph.Text];
            // Nobody sees which space, dash or quotation mark it is, and models write the plain ones. So a plain one may mean any, and another one only itself, if that is there.
            var (plain, first, exact, hits) = (Fold(words), -1, -1, 0);
            var (isOne, isOneExact) = (true, true); // whether all that was found is in one place
            foreach (var all in ways)
            {
                var text = Fold(all);
                for (var at = text.IndexOf(plain, StringComparison.Ordinal); at >= 0 && isOneExact && hits <= 10_000; at = text.IndexOf(plain, at + 1, StringComparison.Ordinal)) // in so many there is hardly one alone
                {
                    hits++;
                    (isOne, first) = (isOne && (first < 0 || first == at), at);
                    var its = all.AsSpan(at, words.Length);
                    var same = 0;
                    while (same < words.Length && (words[same] == its[same] || words[same] == plain[same])) same++;
                    if (same == words.Length) (isOneExact, exact) = (exact < 0 || exact == at, at);
                }
            }
            if (hits == 0)
            {
                var other = _hints++ < 50 ? file.Paragraphs.Where(one => one.Text.Contains(words, StringComparison.Ordinal)).Select(one => one.Number).Take(3).ToArray() : [];
                Wrong(WordProblemKind.NotFound, i, $"Paragraph {number} does not say '{Short(words)}'. " + (other.Length > 0 && !other.Contains(number) ? $"That stands in paragraph {string.Join(" and ", other)}." : $"It says: '{Short(ways[0])}'."));
                return null;
            }
            if (hits <= 10_000 && isOneExact && (exact >= 0 || isOne)) return exact >= 0 ? (exact, exact + words.Length) : (first, first + words.Length);
            Wrong(WordProblemKind.FoundTwice, i, $"Paragraph {number} says '{Short(words)}' more than once. Give more of the words around it.");
            return null;
        }
    }

    /// <summary>The same with plain spaces, dashes and quotation marks, sign by sign.</summary>
    private static string Fold(string text) => string.Create(text.Length, text, (to, from) =>
    {
        for (var at = 0; at < from.Length; at++)
            to[at] = from[at] switch
            {
                '\u00A0' or '\u202F' or '\u2009' or '\t' => ' ',
                '\u201C' or '\u201D' or '\u201E' or '\u00AB' or '\u00BB' => '"',
                '\u2018' or '\u2019' or '\u201A' => '\'',
                '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2212' => '-',
                var one => one,
            };
    });

    private static string Short(string text) => Words.Short(text, 300);

    /// <summary>The first and the last one of the paragraphs that are one as soon as what is marked as deleted is gone.</summary>
    private (int First, int Last) Group(int number)
    {
        if (_groups.TryGetValue(number, out var known)) return known;
        var (first, last) = (number, number);
        while (Beside(first, -1) is { } before && file.Paragraphs[before - 1].JoinsNext) first = before;
        while (file.Paragraphs[last - 1].JoinsNext && Beside(last, 1) is { } next) last = next;
        for (var at = first; at <= last; at++) _groups[at] = (first, last);
        return (first, last);

        // The boxes in a paragraph stand between it and the next one.
        int? Beside(int at, int step)
        {
            var place = file.Paragraphs[at - 1].Place;
            for (at += step; at >= 1 && at <= file.Paragraphs.Count; at += step)
                if (file.Paragraphs[at - 1].Place == place) return at;
                else if (file.Paragraphs[at - 1].Place != WordPlace.TextBox) return null;
            return null;
        }
    }

    /// <summary>Whether a paragraph before it, which is one with it, still says something, so that it cannot lose its end.</summary>
    private bool Keeps(int number)
    {
        if (Group(number) is var (first, last) && last != number) return false; // its end is gone already
        for (var at = first; at < number; at++)
            if (file.Paragraphs[at - 1] is { Place: not WordPlace.TextBox } one && (one.Text.Length > 0 || one.HasMore) && !(_plans.TryGetValue(at, out var plan) && plan.Gone >= 0)) return true;
        return false;
    }

    // One paragraph with all that comes before and behind it.

    private string? Write(int number, Plan plan, WordFile.Spot spot)
    {
        var (element, around) = (Phrase.Copy(spot.Element), spot.Element.Parent!);
        var follows = plan.IsRow || IsFollowed(spot.Element);
        var (isWhole, stays, touched, into) = (plan.Gone >= 0, false, false, -1);
        List<int> before = [.. plan.Before.OrderBy(Beside)], after = [.. plan.After.OrderBy(Beside)];
        var phrase = new Phrase(element, spot.Open);
        var hunks = new List<Hunk>();
        var (held, beside) = (new HashSet<XElement>(), new HashSet<XElement>()); // what is no text: what the new words have as well, and what they do not
        (string Text, List<(int From, int To)> Places)? shown = null; // all of it, as people see it
        var things = new Dictionary<bool, List<(int At, int Order, XElement Node, string Words, bool IsNumber)>>(); // with the marks of notes, and without
        if (isWhole)
        {
            if (phrase.HasFormula)
            {
                Wrong(WordProblemKind.Locked, plan.Gone, $"There is a formula in paragraph {number}, and that cannot be taken out as a change.");
                return null;
            }
            var keeps = !plan.IsRow && Keeps(number);
            if (keeps) Note(WordProblemKind.Joined, plan.Gone, $"The end between paragraph {number} and the one before it is marked as deleted, which makes them one, so only the words of paragraph {number} go, and its end stays.");
            // Where a paragraph has to stay, the last one that comes behind it takes its place.
            var last = !follows && !keeps && after.Count > 0 ? (WordEdit.Insert)edits[after[^1]] : null;
            if (last is not null)
            {
                if ((last.Like ?? last.Paragraph) != number || after.Exists(edit => ((WordEdit.Insert)edits[edit]).Restarts)) last = null;
                else
                {
                    into = after[^1];
                    after.RemoveAt(after.Count - 1);
                }
                before.AddRange(after);
                if (last is null) Note(WordProblemKind.Empty, plan.Gone, $"An empty paragraph stays in the place of paragraph {number}.");
                after.Clear();
            }
            stays = keeps || !follows || spot.Element.Element(_w + "pPr")?.Element(_w + "sectPr") is not null;
            if (phrase.Text.Length > 0 || last is not null) hunks.Add(new(0, phrase.Text.Length, last is null ? "" : Clean(last.Text), last is null ? [plan.Gone] : [plan.Gone, into]));
            if (stays && !keeps && plan.After.Count == 0) Note(WordProblemKind.Empty, plan.Gone, $"An empty paragraph stays in the place of paragraph {number}, because " + (follows ? "a new section begins behind it." : "it is the last one there."));
            touched = !stays || hunks.Count > 0 || phrase.Pieces.Exists(piece => piece.Kind is Bit.Thing or Bit.Code);
        }
        else
        {
            if (plan.Whole >= 0) Differ(plan.Whole, 0, phrase.Text.Length, ((WordEdit.Replace)edits[plan.Whole]).Text);
            foreach (var (edit, from, to, text) in plan.Parts.OrderBy(part => part.From)) Differ(edit, from, to, text);
            hunks = Joined(hunks, phrase, number, [.. phrase.Sights.Where(step => held.Contains(step.Node)).Select(step => step.From)]);
        }
        if (IsLocked(phrase, hunks, plan.Gone, number)) return null;
        if (_problems.Count > 0) return null;
        var close = 0; // the first hunk that does not end long before
        var formulas = phrase.Pieces.Where(piece => piece.Run == piece.Node).Select(piece => (piece.From, piece.Node, Words: "", IsFormula: true));
        var others = things.Values.SelectMany(all => all).Where(one => beside.Contains(one.Node)).Select(one => (From: one.At, one.Node, one.Words, IsFormula: false));
        foreach (var (place, node, words, isFormula) in formulas.Concat(others).Where(one => !held.Contains(one.Node)).DistinctBy(one => one.Node).OrderBy(one => one.From))
        {
            while (close < hunks.Count && hunks[close].To < place && !IsNear(hunks[close])) close++;
            if (close == hunks.Count) break;
            if (!IsNear(hunks[close])) continue;
            Note(WordProblemKind.Formula, hunks[close].Edits[0], $"{(isFormula ? "A formula" : "Something")} in paragraph {number}{(isFormula ? "" : " that is no text, such as a field or a picture,")} stays where it was, beside the words that changed.");

            // With nothing but spaces between. A sign such as that of a telephone matters only when another one comes or the words beside it go; a box or a tick always says something.
            bool IsNear(Hunk hunk) => !beside.Contains(node) ? hunk.From < hunk.To && hunk.From <= place && place <= hunk.To : (node.Name.LocalName != "sym" || words.AsSpan().ContainsAny("☐☑☒✓✔✗✘") || string.IsNullOrWhiteSpace(hunk.Text) || hunk.Text.Any(char.IsSymbol)) && IsBeside(phrase.Text, hunk.From, hunk.To, place);
        }
        var remarks = plan.Remarks.ConvertAll(one => (one.Edit, one.From, one.To, ((WordEdit.Remark)edits[one.Edit]).Text));
        foreach (var edit in hunks.SelectMany(hunk => hunk.Edits).Concat(plan.Whole >= 0 ? [plan.Whole] : plan.Parts.Select(part => part.Edit)).Append(plan.Gone).Distinct())
            if (edit >= 0 && !(plan.IsQuiet && edit == plan.Gone) && edits[edit].Comment is { } comment)
            {
                var its = hunks.FindAll(hunk => hunk.Edits.Contains(edit));
                remarks.Add(its.Count > 0 ? (edit, its[0].From, its[^1].To, comment) : (edit, 0, phrase.Text.Length, comment));
            }
        var expected = isWhole && hunks.Count == 0 ? "" : Result(phrase.Text, hunks);
        var was = phrase.Before;
        if (hunks.Count > 0 || remarks.Count > 0 || touched)
        {
            var isGood = true;
            try
            {
                Choose(element, spot, hunks);
                Change(element, spot, hunks, plan.Gone, remarks);
                if (isWhole && !stays) Mark(element, "del");
                var now = new Phrase(element, spot.Open);
                isGood = now.Text == expected && now.Before == was;
                if (isGood && hunks.Count > 0) Misled(number, spot.Part, phrase, now, hunks);
            }
            catch (UnreadableException) // a link more as a field, and there are too many fields in one another
            {
                isGood = false;
            }
            if (!isGood)
            {
                Wrong(WordProblemKind.Locked, hunks.Count > 0 ? hunks[0].Edits[0] : remarks.Count > 0 ? remarks[0].Edit : plan.Gone, $"Paragraph {number} is written in a way that cannot be changed safely.");
                return null;
            }
            if (hunks.Exists(hunk => hunk.Text.Length > 0))
            {
                // What is new must not stand where Word takes all away, whoever wrote it.
                var (away, fields) = (spot.Part.Lost(spot.Element, element).ToHashSet(), Lost(element));
                if (hunks.Find(hunk => hunk.Made.Exists(mark => mark.Name.LocalName == "ins" && (away.Contains(mark) || fields.Contains(mark)))) is { } gone)
                {
                    Wrong(WordProblemKind.Locked, gone.Edits[^1], gone.Made.Exists(away.Contains)
                        ? $"What stood in this place of paragraph {number} has been moved to another one in this file, and Word takes away all that stands where it was. Change it where it stands now."
                        : $"These words of paragraph {number} stand in a field that somebody has marked as deleted, and Word takes away all that stands in it.");
                    return null;
                }
            }
            touched = true;
        }
        var moved = spot.Part.Moved(spot.Element);
        if (before.Count > 0 && moved.Before > 0 || after.Count > 0 && moved.Behind > 0)
        {
            var isFront = before.Count > 0 && moved.Before > 0;
            Wrong(WordProblemKind.Locked, isFront ? before[0] : after[0], $"What stood {(isFront ? "before" : "behind")} paragraph {number} has been moved to another place in this file, and Word takes away all that stands where it was. Put the new paragraph in somewhere else.");
            return null;
        }
        (int Like, int Number, int Level)? list = null; // that has begun with one of the new paragraphs
        var front = before.Select(edit => New(edit, "ins", null, ref list)).ToList();
        list = null;
        var back = new List<XElement>();
        for (var i = 0; i < after.Count; i++)
        {
            // Where no paragraph follows, the end that comes is that of the one before, or refusing it would leave an empty one behind.
            var isLast = !follows && i == after.Count - 1;
            back.Add(New(after[i], isLast ? null : "ins", isLast ? spot.Element : null, ref list));
        }
        if (!follows && back.Count > 0)
        {
            var its = spot.Element.Element(_w + "pPr");
            if (its?.Element(_w + "sectPr") is not null || its?.Element(_w + "pPrChange") is not null || its?.Element(_w + "rPr")?.Elements().Any(IsMark) == true)
            {
                Wrong(WordProblemKind.Locked, after[0], $"Nothing can be put in behind paragraph {number}, because its end is marked as changed or ends a section. Put the text in before it.");
                return null;
            }
            Mark(element, "ins");
            touched = true;
        }
        if (!touched && front.Count == 0 && back.Count == 0) return null;
        _isFilled |= front.Count + back.Count > 0;
        var (at, end) = spot.Part.Place(spot.Element);
        var made = new StringBuilder();
        foreach (var one in front) made.Append(OpenPart.Write(one, around));
        if (touched) made.Append(OpenPart.Write(element, around));
        else made.Append(spot.Part.Text, at, end - at);
        foreach (var one in back) made.Append(OpenPart.Write(one, around));
        return made.ToString();

        void Differ(int edit, int from, int to, string text)
        {
            text = Clean(text);
            var raised = edits[edit].IsExact || file.Paragraphs[number - 1].Raised is not { } its || its.Length != phrase.Text.Length ? phrase.Text : its;
            List<(int From, int To, string Text, int? First, int? Last)> parts = edits[edit].IsExact ? [(from, to, text, null, null)] : Around(edit, raised, from, to, text);
            if (!edits[edit].IsExact && edits[edit] is WordEdit.Replace { Old: { } named } quoted)
            {
                if (quoted.At is null && IsElsewhere(named)) Note(WordProblemKind.Formula, edit, $"People see '{Short(named)}' in paragraph {number} at another place as well, where not all of it is text but something like a field or a formula. What has changed is the one that is text.");
                // What is no text and stands right before or behind the words that somebody has named stays outside of the new ones.
                var near = Between(false);
                if (near.FindLast(one => one.At == from) is { Node: not null } ahead) parts[0] = parts[0] with { First = parts[0].First ?? ahead.Order };
                if (near.Find(one => one.At == to) is { Node: not null } next) parts[^1] = parts[^1] with { Last = parts[^1].Last ?? next.Order - 1 };
            }
            var (seen, isPlain) = (phrase.Text, false);
            if (raised[from..to] != seen[from..to])
                // Whoever writes article 417¹ says what people see, unless the new words are nearer to what the file holds: then such a digit is new, and all others stay as they are.
                if (IsSeen(edits[edit] is WordEdit.Replace { Old: { } old } ? old : null)) seen = raised;
                else isPlain = true;
            if (parts.TrueForAll(part => seen[part.From..part.To] == part.Text))
            {
                if (isPlain) Stay();
                Note(WordProblemKind.Same, edit, $"Paragraph {number} says that already.");
                return;
            }
            var before = hunks.Count;
            foreach (var part in parts) Compare(edit, seen, part.From, part.To, part.Text, part.First, part.Last);
            if (isPlain)
                if (hunks.Skip(before).FirstOrDefault(hunk => IsPartly(hunk.From, hunk.To)) is { } other) Note(WordProblemKind.Same, edit, $"'{Short(phrase.Text[other.From..other.To])}' in paragraph {number}, of which something stood above or below the line, has changed, and all of '{Short(other.Text)}' stands on the line. To have it otherwise, write such digits as people see them, such as 417¹.");
                else Stay();

            void Stay() => Note(WordProblemKind.Same, edit, $"Digits above or below the line in paragraph {number} stay as they are, although the new text has them as ordinary ones. To change that, say in {nameof(WordEdit.Replace.Old)} what people see there, such as 417¹.");

            bool IsPartly(int at, int end)
            {
                var small = 0;
                for (var i = at; i < end; i++) if (raised[i] != phrase.Text[i]) small++;
                return small > 0 && small < end - at;
            }

            bool IsSeen(string? old)
            {
                if (old is not null && IsRaised(old) && Fold(old) != Fold(phrase.Text[from..to])) return true;
                if (!parts.Exists(part => IsRaised(part.Text))) return false;
                long Sum(string all) => parts.Sum(part => Far(_comparer.Texts(Fold(all[part.From..part.To]), Fold(part.Text), verbatim: true, all: true)));
                var (held, shown) = (Sum(phrase.Text), Sum(raised));
                return shown < held || shown == held && parts.Sum(part => Count(part.Text)) > Count(phrase.Text.AsSpan(from, to - from));
            }

            static int Count(ReadOnlySpan<char> text)
            {
                var count = 0;
                foreach (var one in text) if (RaisedDigits.All.Contains(one)) count++;
                return count;
            }
        }

        // A digit that stands above the line as such in the file as well, like the one in a typed m², says nothing of where the words come from. What is nearer to them does.
        static bool IsRaised(string text) => text.AsSpan().ContainsAny(RaisedDigits.All);

        // Whether nothing but spaces stands between a change and a place.
        static bool IsBeside(string text, int from, int to, int place) => (from > place ? text.AsSpan(place, from - place) : place > to ? text.AsSpan(to, place - to) : []).IsWhiteSpace();

        static long Far(List<(bool Same, int Old, int OldEnd, int New, int NewEnd)> runs) => runs.Sum(run => run.Same ? 0L : run.OldEnd - run.Old + run.NewEnd - run.New);

        // First and last say behind which of the things at its beginning and at its end the words stand.
        void Compare(int edit, string seen, int from, int to, string text, int? first, int? last)
        {
            var old = seen[from..to];
            if (old == text) return;
            var runs = _comparer.Texts(old, text);
            if (runs.TrueForAll(run => run.Same)) runs = _comparer.Texts(old, text, verbatim: true); // only the spaces differ, so they are what it is about
            for (var i = 0; i < runs.Count; i++)
            {
                if (runs[i].Same)
                {
                    Spaces(edit, seen, from + runs[i].Old, from + runs[i].OldEnd, text.AsSpan(runs[i].New..runs[i].NewEnd));
                    continue;
                }
                var begin = i;
                while (i + 1 < runs.Count && !runs[i + 1].Same) i++;
                var (at, end) = (from + runs[begin].Old, from + runs[i].OldEnd);
                var came = text[runs[begin].New..runs[i].NewEnd];
                if (seen == phrase.Text && Exponent(at, end, came) is { } small) (at, end, came) = small;
                hunks.Add(new(at, end, came, [edit]) { IsSeen = seen != phrase.Text, Behind = at != end ? null : at == from && first is not null ? first : at == to ? last : null });
            }
        }

        // 10⁻² is one word for whom the file holds 10-2. When it becomes 10-3, only what is above the line changes, and stays there.
        (int From, int To, string Text)? Exponent(int at, int end, string came)
        {
            if (file.Paragraphs[number - 1].Raised is not { } raised || raised.Length != phrase.Text.Length) return null;
            var (first, last) = (at, end);
            while (first < end && raised[first] == phrase.Text[first]) first++;
            while (last > first && raised[last - 1] == phrase.Text[last - 1]) last--;
            if (first == at || first == end || raised[first] is not ('⁻' or '⁺' or '₋' or '₊') || came.Length <= first - at + end - last || came[first - at] is not ('-' or '+' or '\u2010' or '\u2011' or '\u2212' or '\u2013')) return null;
            var (front, back) = (phrase.Text[at..first], phrase.Text[last..end]);
            return came.StartsWith(front, StringComparison.Ordinal) && came.EndsWith(back, StringComparison.Ordinal) ? (first, last, came[front.Length..^back.Length]) : null;
        }

        // What ToText says and is no text here, such as a formula, comes back in the new words of whoever has worked on that, and would stand there twice. So the words are cut where it is.
        List<(int From, int To, string Text, int? First, int? Last)> Around(int edit, string seen, int from, int to, string text)
        {
            var things = Between(text.Contains("[^", StringComparison.Ordinal));
            // For a backslash right before the mark of a note ToText writes two.
            foreach (var one in things)
            {
                var count = 0;
                while (one.At - count > from && one.At <= to && seen[one.At - count - 1] == '\\') count++;
                if (count == 0 || !one.Words.StartsWith("[^", StringComparison.Ordinal)) continue;
                var twice = text.IndexOf(new string('\\', 2 * count) + one.Words, StringComparison.Ordinal);
                if (twice >= 0 && (twice == 0 || text[twice - 1] != '\\')) text = text.Remove(twice, count);
            }
            List<(int, int, string, int?, int?)> whole = [(from, to, text, null, null)];
            if (things.Count == 0) return whole;
            // Those at its ends count only when all of the paragraph is new.
            var isAll = edits[edit] is WordEdit.Replace { Old: null };
            var (start, end) = (At(isAll ? from : from + 1), At(isAll ? to + 1 : to));
            if (end <= start || end - start > 1000) return whole;
            things = things[start..end];
            var (now, old) = (Fold(text), Fold(seen[from..to]));
            var (all, places) = Whole(things, old, from);
            var runs = _comparer.Texts(all, now, verbatim: true, all: true);
            // Or the new words come from the text alone, and say the same as one of the things by chance. What is nearer to them decides, and then whether a longer one stays where it is.
            var nearer = Far(_comparer.Texts(old, now, verbatim: true, all: true)) - Far(runs);
            if (nearer < 0 || nearer == 0 && !things.Index().Any(one => one.Item.Words.Length > 2 && Stays(one.Index, out _)))
            {
                // The new words may have it all the same. Where they change beside it, that makes another text of it: € and 500, or the 500 of those words.
                var changed = _comparer.Texts(old, now).FindAll(run => !run.Same);
                var twice = things.Index().FirstOrDefault(one => Stays(one.Index, out _) && changed.Exists(run => IsBeside(old, run.Old, run.OldEnd, one.Item.At - from))).Item;
                if (twice.Node is not null)
                {
                    Wrong(WordProblemKind.FoundTwice, edit, $"Nobody can tell whether '{Short(twice.Words)}' in the new text of paragraph {number} is what stands there without being text, such as a field, or words beside it. Say in {nameof(WordEdit.Replace.Old)} which words are to change.");
                    return whole;
                }
                // Nobody writes a box that is ticked beside one that is not: it is to be the other one.
                if (things.Find(one => one.Words is "☐" or "☒") is { Words: { } box } && Boxes(now) > Boxes(old)) Fixed(box);
                else beside.UnionWith(things.Where(one => !one.Words.StartsWith('[') || !one.Words.StartsWith("[^", StringComparison.Ordinal) && now.AsSpan().Count('[') > old.AsSpan().Count('[')).Select(one => one.Node));
                return whole;
            }
            var (made, next, place, last) = (new List<(int, int, string, int?, int?)>(), 0, from, default(int?));
            foreach (var (i, one) in things.Index())
            {
                var (begin, behind) = places[i];
                if (!Stays(i, out var run))
                {
                    if (one.Node.Name.LocalName is "footnoteReference" or "endnoteReference" || !runs.Exists(its => !its.Same && its.Old < behind && begin < its.OldEnd && its.New < its.NewEnd))
                        Note(WordProblemKind.Formula, edit, $"'{Short(one.Words)}' in paragraph {number} is no text but something like a formula or the mark of a note. It stays where it was, although the new text does not have it.");
                    else
                    {
                        Fixed(one.Words);
                        return whole;
                    }
                    continue;
                }
                made.Add((place, one.At, text[next..(begin - run.Old + run.New)], last, one.Order - 1));
                (next, place, last) = (behind - run.Old + run.New, one.At, one.Order);
                held.Add(one.Node);
            }
            made.Add((place, to, text[next..], last, null));
            return made;

            // The first one that stands there or behind it.
            int At(int place)
            {
                var (low, high) = (0, things.Count);
                while (low < high) if (things[(low + high) / 2].At < place) low = (low + high) / 2 + 1; else high = (low + high) / 2;
                return low;
            }

            bool Stays(int i, out (bool Same, int Old, int OldEnd, int New, int NewEnd) run) => (run = runs.Find(run => run.Same && run.Old <= places[i].From && places[i].To <= run.OldEnd)).Same;

            void Fixed(string words) => Wrong(WordProblemKind.Locked, edit, $"'{Short(words)}' in paragraph {number} is no text but something like a formula, a picture or a box to tick, so it cannot be changed. Leave it as it is, or change only the words beside it.");

            static int Boxes(ReadOnlySpan<char> text) => text.Count('☐') + text.Count('☒');
        }

        // The paragraph as ToText has it, and where in it that stands which is no text.
        static (string Text, List<(int From, int To)> Places) Whole(List<(int At, int Order, XElement Node, string Words, bool IsNumber)> things, string old, int from)
        {
            var (all, places, done) = (new StringBuilder(), new List<(int From, int To)>(), 0);
            foreach (var (i, one) in things.Index())
            {
                var at = one.At - from;
                all.Append(old, done, at - done);
                done = at;
                var (begin, words) = (all.Length, Fold(one.Words));
                if ((one.IsNumber || i > 0 && things[i - 1].At == one.At && things[i - 1].IsNumber) && Things.IsOneNumber(all, words)) all.Append(' ');
                all.Append(words);
                if (one.IsNumber && done < old.Length && (i + 1 == things.Count || things[i + 1].At > one.At) && Things.IsOneNumber(all, old.AsSpan(done))) all.Append(' ');
                places.Add((begin, all.Length));
            }
            return (all.Append(old, done, old.Length - done).ToString(), places);
        }

        // Whether people see these words at another place as well, where not all of them are text: 500 EUR, and the 500 is a field.
        bool IsElsewhere(string words)
        {
            if (Between(false) is not { Count: > 0 } things) return false;
            var (all, places) = shown ??= Whole(things, Fold(file.Paragraphs[number - 1].Raised is { } raised && raised.Length == phrase.Text.Length ? raised : phrase.Text), 0);
            words = Fold(words);
            var (next, hits) = (0, 0);
            for (var at = all.IndexOf(words, StringComparison.Ordinal); at >= 0 && hits < 10_000; at = all.IndexOf(words, at + 1, StringComparison.Ordinal), hits++)
            {
                while (next < places.Count && places[next].To <= at) next++;
                if (next < places.Count && places[next].From < at + words.Length) return true;
            }
            return false;
        }

        // All that is no text in this paragraph but not in the middle of a field, which is written anew as a whole, and which one it is at its place.
        List<(int At, int Order, XElement Node, string Words, bool IsNumber)> Between(bool hasNotes)
        {
            if (things.TryGetValue(hasNotes, out var known)) return known;
            things[hasNotes] = known = [];
            if (!phrase.Sights.Exists(step => step.From == step.To && step.Gone is null)) return known;
            var orders = new Dictionary<XElement, int>();
            foreach (var place in Standing(phrase)) foreach (var (order, step) in place.Index()) orders.TryAdd(step.Node, order);
            var field = 0;
            foreach (var (at, node, words, isNumber) in (_reader ??= new(file, new(), ct)).Between(phrase, element.Element(_w + "pPr"), hasNotes))
            {
                while (field < phrase.Fields.Count && phrase.Fields[field].To <= at) field++;
                if ((field == phrase.Fields.Count || phrase.Fields[field].From >= at) && orders.TryGetValue(node, out var order)) known.Add((at, order, node, words, isNumber));
            }
            return known;
        }

        // Tabs, ends of lines and spaces of another kind between words that are the same. A plain space for one that holds words together is no wish of anybody: models write only those.
        void Spaces(int edit, string seen, int at, int end, ReadOnlySpan<char> text)
        {
            var old = seen.AsSpan();
            for (var its = 0; at < end && its < text.Length;)
                if (char.IsWhiteSpace(old[at]) || char.IsWhiteSpace(text[its]))
                {
                    var (last, next) = (at, its);
                    while (last < end && char.IsWhiteSpace(old[last])) last++;
                    while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
                    var went = old[at..last];
                    var came = text[its..next];
                    if (!came.SequenceEqual(went) && came.Length > 0 && (came is not " " || went.Contains('\n') || edits[edit].IsExact && went.Contains('\t')) && !(edits[edit].IsExact && Tokens.Plain(came.ToString()) == Tokens.Plain(went.ToString()) && !came.ContainsAny('\n', '\t') && !went.ContainsAny('\n', '\t')))
                        hunks.Add(new(at, last, came.ToString(), [edit]));
                    (at, its) = (last, next);
                }
                else if (old[at] == text[its]) (at, its) = (at + 1, its + 1);
                else if (old[at] == '\u00AD') at++;
                else if (text[its] == '\u00AD') its++;
                else return;
        }

        (int, bool) Beside(int edit) => edits[edit] is WordEdit.Insert one ? (one.Paragraph, !one.Before) : default;
    }

    private static string Clean(string text) => text.ReplaceLineEndings("\n");

    /// <summary>Tells of links whose words were the address to which they lead, and are not any more.</summary>
    private void Misled(int number, OpenPart part, Phrase old, Phrase now, List<Hunk> hunks)
    {
        if (!old.HasLink) return;
        var (after, used, told) = (file.Links(part, now), new HashSet<int>(), new HashSet<(Hunk, string)>());
        var (at, first, shift) = (0, 0, 0); // shift says how much longer the text has become by the changes before this place
        foreach (var (target, goal, from, to, _) in file.Links(part, old))
        {
            for (; at < hunks.Count && hunks[at].To < from; at++) shift += hunks[at].Text.Length - (hunks[at].To - hunks[at].From);
            if (at == hunks.Count) break;
            if (goal != WordFile.Goal.Outside || from == to || hunks[at].From > to) continue;
            // Where it is now: new words at its beginning or its end may be in it or beside it.
            var (start, end) = (Math.Min(from, hunks[at].From) + shift, to + shift);
            for (var i = at; i < hunks.Count && hunks[i].From <= to; i++) end = hunks[i].To <= to ? end + hunks[i].Text.Length - (hunks[i].To - hunks[i].From) : end - (to - hunks[i].From) + hunks[i].Text.Length;
            while (first < after.Count && after[first].To <= start) first++;
            for (var i = first; i < after.Count && after[i].From < end; i++)
                if (after[i] is (var its, WordFile.Goal.Outside, var begins, var ends, _) && its == target && begins < ends && used.Add(i))
                {
                    if (Address(old.Text[from..to]) == Address(target) && Address(now.Text[begins..ends]) != Address(target) && told.Add((hunks[at], target)))
                        Note(WordProblemKind.Link, hunks[at].Edits[0], $"The link in paragraph {number} still leads to '{Short(target)}', although its words have changed.");
                    break;
                }
        }
    }

    /// <summary>An address as people write it.</summary>
    private static string Address(string text)
    {
        text = text.Trim().TrimEnd('/');
        foreach (var start in (ReadOnlySpan<string>)["https://", "http://", "mailto:", "tel:", "www."]) if (text.StartsWith(start, StringComparison.OrdinalIgnoreCase)) text = text[start.Length..];
        return text;
    }

    private static string Result(string text, List<Hunk> hunks)
    {
        var (made, at) = (new StringBuilder(), 0);
        foreach (var hunk in hunks)
        {
            made.Append(text, at, hunk.From - at).Append(hunk.Text);
            at = hunk.To;
        }
        return made.Append(text, at, text.Length - at).ToString();
    }

    /// <summary>In their order. What touches a field takes all of it, since Word would write its text anew, and what stands side by side is one.</summary>
    private List<Hunk> Joined(List<Hunk> hunks, Phrase phrase, int number, HashSet<int> held)
    {
        hunks = [.. hunks.OrderBy(hunk => hunk.From).ThenBy(hunk => hunk.To)]; // what comes to one place stays in its order
        foreach (var field in phrase.Fields)
        {
            if (!field.IsWhole || field.From == field.To) continue;
            var its = hunks.FindAll(hunk => hunk.From < field.To && hunk.To > field.From || hunk.From == hunk.To && field.From < hunk.From && hunk.From < field.To);
            if (its.Count == 0) continue;
            var (from, to) = (Math.Min(field.From, its[0].From), Math.Max(field.To, its.Max(hunk => hunk.To)));
            var (text, at) = (new StringBuilder(), from);
            foreach (var hunk in its)
            {
                text.Append(phrase.Text, at, hunk.From - at).Append(hunk.Text);
                at = hunk.To;
            }
            text.Append(phrase.Text, at, to - at);
            if (text.Length > 0) Note(WordProblemKind.Field, its[0].Edits[0], $"'{Short(phrase.Text[field.From..field.To])}' in paragraph {number} was written by Word itself, for example as a reference or a date. What stands there now is plain text.");
            hunks[hunks.IndexOf(its[0])] = new(from, to, text.ToString(), [.. its.SelectMany(hunk => hunk.Edits).Distinct()]) { IsSeen = its.Exists(hunk => hunk.IsSeen) };
            hunks.RemoveAll(its.Contains);
        }
        for (var i = 1; i < hunks.Count; i++)
        {
            var (one, other) = (hunks[i - 1], hunks[i]);
            if (one.To < other.From || held.Contains(other.From)) continue;
            hunks[i - 1] = new(one.From, other.To, one.Text + other.Text, [.. one.Edits.Concat(other.Edits).Distinct()]) { IsSeen = one.IsSeen || other.IsSeen };
            hunks.RemoveAt(i--);
        }
        return hunks;
    }

    // Gone is the edit that takes all of it out, or -1.
    private bool IsLocked(Phrase phrase, List<Hunk> hunks, int gone, int number)
    {
        if (hunks.Count == 0 && gone < 0) return false;
        Piece? last = null; // the text before
        foreach (var piece in phrase.Pieces)
        {
            var isText = piece.Kind == Bit.Text && piece.From < piece.To;
            var before = last;
            if (isText) last = piece;
            if (piece.Lock is not { } reason || piece.Kind == Bit.Mark) continue;
            var edit = gone;
            if (gone < 0)
            {
                // The first one that does not end before it.
                var (low, high) = (0, hunks.Count);
                while (low < high) if (hunks[(low + high) / 2] is var middle && (middle.From == middle.To ? middle.To < piece.From : middle.To <= piece.From)) low = (low + high) / 2 + 1; else high = (low + high) / 2;
                for (; edit < 0 && low < hunks.Count && hunks[low] is var its && its.From < piece.To; low++)
                    if (its.From < its.To ? its.To > piece.From : isText && (its.From > piece.From || before is { Lock: not null } one && one.To == piece.From)) edit = its.Edits[0];
            }
            if (edit < 0) continue;
            Wrong(WordProblemKind.Locked, edit, (piece.From < piece.To ? $"'{Short(phrase.Text[piece.From..piece.To])}' in paragraph {number}" : $"Something in paragraph {number} that is no text") + $" cannot be changed. {reason}");
            return true;
        }
        return false;
    }

    /// <summary>Whether another paragraph stands directly behind it, with which it becomes one when its end goes.</summary>
    private static bool IsFollowed(XElement paragraph) => WordFile.Follows(paragraph) is not null;

    // The marks in one paragraph.

    // Plan is the edit that takes all of it out, or -1.
    private void Change(XElement paragraph, WordFile.Spot spot, List<Hunk> hunks, int plan, List<(int Edit, int From, int To, string Text)> remarks)
    {
        var isWhole = plan >= 0;
        var phrase = new Phrase(paragraph, spot.Open);
        // A field that is one element cannot be marked as deleted, but it can be written as several, which can.
        var gone = Going(phrase, hunks, isWhole);
        Open(phrase.Fields.Where((_, i) => gone[i]).Select(field => field.Element!).Where(simple => simple is not null));
        Open(Links(phrase, hunks, gone, isWhole));

        var atoms = Split(phrase, hunks, gone, plan, remarks);
        // Before anything goes, because that has no place in the text then.
        var cut = hunks.Exists(hunk => hunk.Behind is not null) ? Standing(new(paragraph, spot.Open)) : null;
        var ends = new Dictionary<int, (XElement First, XElement Last)>();
        var starts = new Dictionary<XElement, int>(); // which field begins with a run
        if (cut is not null)
            foreach (var atom in atoms.Where(atom => atom.Field >= 0))
            {
                starts.TryAdd(atom.Run, atom.Field);
                ends[atom.Field] = (ends.TryGetValue(atom.Field, out var known) ? known.First : atom.Run, atom.Run);
            }
        var sides = hunks.ConvertAll(hunk => hunk.Behind is { } order && cut![hunk.From].ElementAtOrDefault(Math.Max(order, 0)) is { Node: not null } there ? Side(there, order >= 0) : default((XElement At, bool IsBehind)?));
        var end = 0;
        var marks = new Dictionary<XElement, XElement>(); // for every run that goes
        for (var i = 0; i < atoms.Count; i = end)
        {
            end = i + 1;
            if (atoms[i].Hunk < 0) continue;
            while (end < atoms.Count && atoms[end].Hunk == atoms[i].Hunk && atoms[end - 1].Run.NextNode == atoms[end].Run) end++;
            var mark = Signed("del");
            for (var at = i; at < end; at++)
            {
                var run = atoms[at].Run;
                // Words with their reading above them are runs within a run.
                foreach (var text in run.Elements(_w + "t").Concat(run.Elements(_w + "ruby").Descendants(_w + "t")).ToList()) text.Name = _w + "delText";
                foreach (var text in run.Elements(_w + "instrText")) text.Name = _w + "delInstrText";
                marks.Add(run, mark);
            }
            if (atoms[i].Hunk < hunks.Count) hunks[atoms[i].Hunk].Made.Add(mark);
        }
        // To take thousands of runs out one after another would mean to look for each of them from the beginning.
        foreach (var home in marks.Keys.Select(run => run.Parent!).Distinct().ToList())
        {
            var (nodes, left) = (home.Nodes().ToList(), new List<XNode>());
            home.RemoveNodes();
            foreach (var node in nodes)
            {
                if (node is not XElement run || !marks.TryGetValue(run, out var mark))
                {
                    left.Add(node);
                    continue;
                }
                if (!mark.HasElements) left.Add(mark);
                mark.Add(run);
            }
            home.Add(left);
        }
        var texts = atoms.FindAll(atom => atom.Kind == Bit.Text);
        var firsts = new Dictionary<int, XElement>(); // the first words that go
        var looks = new Dictionary<int, XElement?>(); // and how new ones look: not like a link that goes, if there are others
        foreach (var atom in texts) if (atom.Hunk >= 0) firsts.TryAdd(atom.Hunk, atom.Run);
        foreach (var atom in texts.Where(atom => atom.Field < 0).Concat(texts)) if (atom.Hunk >= 0) looks.TryAdd(atom.Hunk, atom.Run.Element(_w + "rPr"));
        for (var (i, at) = (0, 0); i < hunks.Count; i++)
        {
            while (at < texts.Count && texts[at].From < hunks[i].From) at++; // the first one behind it
            if (hunks[i].Text.Length > 0) Put(paragraph, hunks[i], atoms, at > 0 ? texts[at - 1] : null, at < texts.Count ? texts[at] : null, firsts.GetValueOrDefault(i), looks.GetValueOrDefault(i), sides[i]);
        }
        foreach (var (edit, from, to, text) in remarks)
        {
            // Word writes the result of a field anew, and what stands inside goes with the old one. So a comment is about all of it.
            var fields = atoms.Where(atom => atom.Field >= 0 && atom.From < to && atom.To > from).Select(atom => atom.Field).ToHashSet();
            var its = atoms.Where(atom => atom.From < to && atom.To > from || isWhole || fields.Contains(atom.Field)).Select(atom => atom.Run).Concat(hunks.Where(hunk => hunk.From >= from && hunk.To <= to).SelectMany(hunk => hunk.Made)).ToHashSet();
            Speak(paragraph, its, text);
        }

        // The first or the last element of something that is no text.
        (XElement, bool) Side(Sight thing, bool isBehind)
        {
            if (thing.Node.Name.LocalName != "fldChar") return (thing.Run is { } run && thing.Node.Ancestors().Contains(run) ? run : thing.Node, isBehind);
            return (!starts.TryGetValue(thing.Run!, out var field) ? thing.Run! : isBehind ? ends[field].Last : ends[field].First, isBehind);
        }

        void Open(IEnumerable<XElement> elements)
        {
            if (!Unfold(elements, spot.Part)) return;
            phrase = new(paragraph, spot.Open);
            gone = Going(phrase, hunks, isWhole);
        }
    }

    /// <summary>What stands between the signs of a text and is none itself, by its place.</summary>
    private static ILookup<int, Sight> Standing(Phrase phrase) => phrase.Sights.Where(step => step.From == step.To && step.Gone is null && step.Node.Name.LocalName is not ("commentRangeStart" or "commentRangeEnd" or "commentReference")).ToLookup(step => step.From);

    /// <summary>The links of which nothing stays. An empty one is not seen in Word, but when it renews its fields, its address is written there. So Word itself turns one that goes into a field.</summary>
    private List<XElement> Links(Phrase phrase, List<Hunk> hunks, List<bool> gone, bool isWhole)
    {
        // Those in a field that goes, such as the lines of a table of contents, go with it.
        var around = phrase.Pieces.Where(piece => piece.Field >= 0 && gone[piece.Field] && !piece.Run.Ancestors(_w + "hyperlink").Any()).Select(piece => piece.Field).ToHashSet();
        var (links, at) = (new List<XElement>(), 0);
        XElement? link = null;
        Hunk? its = null; // that takes the first words of the link, and has to take all of them
        var (from, to, isLive, isKept, isInside) = (0, 0, false, false, false);
        foreach (var piece in phrase.Pieces)
        {
            if (piece.Run.Ancestors(_w + "hyperlink").LastOrDefault() is var home && home != link)
            {
                Close();
                (link, its, isLive, isKept, isInside) = (home, null, false, false, home is not null && around.Contains(piece.Field));
            }
            if (link is null || isWhole || isKept) continue;
            if (piece.Field >= 0 && !gone[piece.Field]) isKept = true;
            if (isKept || piece.Kind is Bit.Mark or Bit.Code || piece.Kind == Bit.Text && piece.From == piece.To) continue;
            while (at < hunks.Count && hunks[at].To < piece.To) at++;
            var hunk = at < hunks.Count ? hunks[at] : null;
            if (hunk is null || its is not null && its != hunk || !(piece.Kind == Bit.Thing ? hunk.From < piece.From && piece.To < hunk.To : hunk.From <= piece.From)) isKept = true;
            (from, to, isLive, its) = (isLive ? from : piece.From, piece.To, true, hunk);
        }
        Close();
        return links;

        // Words that come in the place of only those in the link are in the link. Where only the beginning or the end of a field stands in it, it cannot be one itself.
        void Close()
        {
            if (link is null || isKept || !isWhole && !(isLive && (isInside || its!.Text.Length == 0 || its.From < from || its.To > to)) || !Phrase.IsEven(link)) return;
            links.Add(link);
        }
    }

    private List<bool> Going(Phrase phrase, List<Hunk> hunks, bool isWhole) => phrase.Fields.ConvertAll(field =>
    {
        if (isWhole) return true;
        var (low, high) = (0, hunks.Count); // the last one that begins before it or with it, or the one before that
        while (low < high)
            if (hunks[(low + high) / 2].From <= field.From) low = (low + high) / 2 + 1;
            else high = (low + high) / 2;
        return low > 0 && Takes(hunks[low - 1], field) || low > 1 && Takes(hunks[low - 2], field);
    });

    private static bool Takes(Hunk hunk, Field field) => field.From == field.To ? hunk.From < field.From && field.To < hunk.To
        : hunk.From <= field.From && hunk.To >= field.To && (field.IsWhole || hunk.Text.Length == 0 || hunk.From < field.From || hunk.To > field.To);

    /// <summary>The elements that stand in a field that goes when somebody accepts the changes, and go with it.</summary>
    private HashSet<XElement> Lost(XElement paragraph)
    {
        var (open, pairs) = (new Stack<XElement>(), new Dictionary<XElement, int>());
        foreach (var (mark, begins) in Signs())
            if (begins) open.Push(mark);
            else if (open.TryPop(out var first) && first.Ancestors().Any(one => one.Name == _w + "del" || one.Name == _w + "moveFrom")) (pairs[first], pairs[mark]) = (1, -1);
        var (lost, depth) = (new HashSet<XElement>(), 0);
        if (pairs.Count == 0) return lost;
        foreach (var one in paragraph.Descendants())
        {
            depth += pairs.GetValueOrDefault(one);
            if (depth > 0) lost.Add(one);
        }
        return lost;

        IEnumerable<(XElement, bool)> Signs() => paragraph.Descendants(_w + "fldChar").Where(one => (string?)one.Attribute(_w + "fldCharType") is "begin" or "end" && !one.Ancestors().TakeWhile(up => up != paragraph).Any(up => up.Name.LocalName == "txbxContent"))
            .Select(one => (one, (string?)one.Attribute(_w + "fldCharType") == "begin"));
    }

    /// <summary>Cuts the runs so that every one of them either goes or stays, and begins or ends where something is put in.</summary>
    private List<Atom> Split(Phrase phrase, List<Hunk> hunks, List<bool> gone, int plan, List<(int Edit, int From, int To, string Text)> remarks)
    {
        var isWhole = plan >= 0;
        var cuts = new SortedSet<int>(hunks.SelectMany(hunk => (int[])[hunk.From, hunk.To]).Concat(remarks.SelectMany(remark => (int[])[remark.From, remark.To])));
        var atoms = new List<Atom>();
        var (pieces, end, hunk) = (phrase.Pieces, 0, 0);
        for (var i = 0; i < pieces.Count; i = end)
        {
            end = i + 1;
            while (end < pieces.Count && pieces[end].Run == pieces[i].Run) end++;
            var parts = new List<(Piece Piece, int From, int To, int Hunk)>();
            for (var at = i; at < end; at++)
            {
                var piece = pieces[at];
                var from = piece.From;
                if (piece.To > piece.From + 1)
                    foreach (var cut in cuts.GetViewBetween(piece.From + 1, piece.To - 1))
                    {
                        parts.Add((piece, from, cut, Fate(piece, from, cut)));
                        from = cut;
                    }
                parts.Add((piece, from, piece.To, Fate(piece, from, piece.To)));
            }
            var groups = new List<List<(Piece Piece, int From, int To, int Hunk)>> { new() { parts[0] } };
            for (var at = 1; at < parts.Count; at++)
                if (parts[at].Hunk != parts[at - 1].Hunk || cuts.Contains(parts[at].From)) groups.Add([parts[at]]);
                else groups[^1].Add(parts[at]);
            var run = pieces[i].Run;
            if (groups.Count == 1)
            {
                atoms.Add(Of(run, groups[0]));
                continue;
            }
            var look = run.Element(_w + "rPr");
            var made = new List<XElement>();
            foreach (var group in groups)
            {
                var part = new XElement(run.Name, run.Attributes());
                if (look is not null) part.Add(made.Count == 0 ? new XElement(look) : Fresh(new(look)));
                foreach (var (piece, from, to, _) in group)
                    part.Add(from == piece.From && to == piece.To ? new XElement(piece.Node) : new XElement(piece.Node.Name, new XAttribute(XNamespace.Xml + "space", "preserve"), phrase.Text[from..to]));
                made.Add(part);
                atoms.Add(Of(part, group));
            }
            run.ReplaceWith(made);
        }
        return atoms;

        static Atom Of(XElement run, List<(Piece Piece, int From, int To, int Hunk)> group) =>
            new(run, group[0].From, group[^1].To, group.Exists(one => one.Piece.Kind == Bit.Text && one.From < one.To) ? Bit.Text : group[0].Piece.Kind, group[0].Piece.Field, group[0].Hunk);

        int Fate(Piece piece, int from, int to)
        {
            if (piece.Kind == Bit.Mark) return -1;
            if (isWhole && piece.Kind == Bit.Thing) Took(piece, plan);
            while (hunk < hunks.Count - 1 && hunks[hunk].To < from) hunk++;
            for (var at = hunk; at < hunks.Count && hunks[at].From <= to; at++)
            {
                var its = hunks[at];
                if (isWhole || piece.Field >= 0 && gone[piece.Field] && Takes(its, phrase.Fields[piece.Field])) return at;
                if (piece.Kind == Bit.Code || its.From == its.To) continue;
                if (from < to ? its.From <= from && to <= its.To : piece.Kind == Bit.Thing && its.From < from && to < its.To)
                {
                    if (piece.Kind == Bit.Thing) Took(piece, its.Edits[0]);
                    return at;
                }
            }
            return isWhole ? hunks.Count : -1; // a paragraph without text may still hold a picture
        }

        void Took(Piece piece, int edit)
        {
            if (piece.Node.Name.LocalName is "footnoteReference" or "endnoteReference") Note(WordProblemKind.Note, edit, "The mark of a note went with the words around it, and the note with it.");
            else Note(WordProblemKind.Thing, edit, "A picture or something else that is no text went with the words around it.");
        }
    }

    /// <summary>Puts new words in.</summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <param name="hunk">The words, and those that go.</param>
    /// <param name="atoms">All runs.</param>
    /// <param name="before">The text before that place.</param>
    /// <param name="next">The text behind it.</param>
    /// <param name="gone">The first words that go.</param>
    /// <param name="look">How words look that go.</param>
    /// <param name="side">Beside what they stand, if that is known.</param>
    private void Put(XElement paragraph, Hunk hunk, List<Atom> atoms, Atom? before, Atom? next, XElement? gone, XElement? look, (XElement At, bool IsBehind)? side)
    {
        XElement at;
        XElement? like; // the run whose look they get
        var behind = true;
        if (hunk.Made.Count > 0)
        {
            var first = gone ?? hunk.Made[0].Elements().First();
            if (gone is null) look = first.Element(_w + "rPr");
            like = first;
            var home = first.Parent!.Parent;
            at = hunk.Made.FindLast(mark => mark.Parent == home)!;
            // Word takes away all that stands in a field that goes, so they come behind its end.
            var (last, depth) = (hunk.Made.IndexOf(at), 0);
            for (var i = 0; i < hunk.Made.Count && (i <= last || depth > 0); i++)
            {
                foreach (var sign in hunk.Made[i].Elements(_w + "r").Elements(_w + "fldChar")) depth += (string?)sign.Attribute(_w + "fldCharType") switch { "begin" => 1, "end" => -1, _ => 0 };
                if (i > last) at = hunk.Made[i];
            }
            while (at.Parent is { } parent && IsMark(parent)) at = Halve(at, ref behind);
            // Words in a link or a control that go together with some beside it make room for new ones outside.
            while (at.Parent is { } box && box != paragraph && hunk.Made.Find(mark => !mark.Ancestors().Contains(box)) is { } beside)
            {
                look = beside.Elements().First().Element(_w + "rPr");
                if (IsMark(box)) at = Halve(at, ref behind);
                else (at, behind) = (box, true);
            }
        }
        else if (side is { } known)
        {
            (at, behind) = known;
            while (at.Parent is { } parent && parent != paragraph)
                if (IsMark(parent)) at = Halve(at, ref behind);
                else if (parent.Name.LocalName is not ("sdt" or "fldSimple") && (behind ? at.ElementsAfterSelf() : at.ElementsBeforeSelf()).Any(one => one.Name.LocalName is not ("rPr" or "smartTagPr" or "customXmlPr"))) break;
                else at = parent;
            var mine = (behind ? next ?? before : before ?? next)?.Run;
            like = mine;
            look = mine is null ? paragraph.Element(_w + "pPr")?.Element(_w + "rPr") : mine.Ancestors(_w + "hyperlink").FirstOrDefault() is { } link && !at.Ancestors().Contains(link) ? null : mine.Element(_w + "rPr");
        }
        else
        {
            if (before is null && next is null)
            {
                look = paragraph.Element(_w + "pPr")?.Element(_w + "rPr");
                hunk.Made.Add(Inserted(hunk.Text, look, paragraph));
                paragraph.Add(hunk.Made[0]);
                _isFilled = true;
                return;
            }
            behind = before is not null && (next is null || !Prefers(before.Value, next.Value));
            var (mine, other) = behind ? (before!.Value, next) : (next!.Value, before);
            like = mine.Run;
            look = mine.Run.Element(_w + "rPr");
            if (other is null && mine.Run.Ancestors(_w + "hyperlink").Any()) look = null;
            // Behind all of a field, or before all of it.
            if (mine.Field >= 0 && other?.Field != mine.Field) mine = behind ? atoms.FindLast(atom => atom.Field == mine.Field) : atoms.Find(atom => atom.Field == mine.Field);
            at = mine.Run;
            while (at.Parent is { } parent && parent != paragraph)
                if (IsMark(parent)) at = Halve(at, ref behind);
                else if (other is { } its && its.Run.Ancestors().Contains(parent)) break;
                else at = parent;
        }
        // Words beside a small digit, or in its place, are no small ones. What comes for nothing but such a digit may be another one: −3 for −2, or 2, 3 for the mark of a remark.
        var isLine = like is not null && !(Said(hunk.Made) is var went && IsSmall(went) && IsSmall(went.Length > 0 ? hunk.Text.Replace(", ", ",", StringComparison.Ordinal) : hunk.Text)) && Said([like]) is { Length: > 0 } says && !says.Any(char.IsLetter);
        var made = Inserted(hunk.Text, look, paragraph, isLine || hunk.IsSeen && (hunk.Text.AsSpan().ContainsAnyInRange('0', '9') || hunk.Text.AsSpan().ContainsAny(RaisedDigits.All)));
        if (behind) at.AddAfterSelf(made);
        else at.AddBeforeSelf(made);
        hunk.Made.Add(made);
        made.Ancestors(_w + "sdt").SelectMany(Hints).ToList().ForEach(hint => hint.Remove());
        _isFilled = true;

        static bool IsSmall(string text) => text.All(one => char.IsAsciiDigit(one) || "+-\u2010\u2011\u2212\u2013,;()*".Contains(one, StringComparison.Ordinal));

        static string Said(IEnumerable<XElement> nodes) => string.Concat(nodes.DescendantsAndSelf().Where(one => one.Name.LocalName is "t" or "delText").Select(one => one.Value));

        // New words look like those before them, unless they belong to those behind them.
        bool Prefers(Atom before, Atom next)
        {
            var (its, other) = (Depth(before.Run), Depth(next.Run));
            if (its != other) return its > other;
            if (before.Field != next.Field) return before.Field >= 0 && next.Field < 0;
            if (before.Run.Element(_w + "rPr")?.Element(_w + "vertAlign") is not null && next.Run.Element(_w + "rPr")?.Element(_w + "vertAlign") is null) return true;
            return hunk.Text.EndsWith(' ') && !hunk.Text.StartsWith(' ');
        }

        int Depth(XElement run) => run.Ancestors().TakeWhile(one => one != paragraph).Count(one => !IsMark(one));
    }

    private bool IsMark(XElement one) => one.Name.Namespace == _w && one.Name.LocalName is "ins" or "del" or "moveTo" or "moveFrom";

    /// <summary>Goes out of what somebody else has put in: that is cut in two here, so that each has marks of their own.</summary>
    private XElement Halve(XElement at, ref bool behind)
    {
        var parent = at.Parent!;
        List<XNode> all = [.. parent.Nodes()];
        var cut = all.IndexOf(at) + (behind ? 1 : 0);
        if (cut == 0 || cut == all.Count) return parent;
        var rest = all[cut..];
        parent.RemoveNodes();
        parent.Add(all[..cut]);
        var other = new XElement(parent.Name, parent.Attributes(), rest);
        other.SetAttributeValue(_w + "id", Next());
        parent.AddAfterSelf(other);
        behind = true;
        return parent;
    }

    /// <summary>Writes fields that are one element, and links, as the several elements that can be marked as deleted. A link of which nobody knows where it leads stays as it is.</summary>
    private bool Unfold(IEnumerable<XElement> elements, OpenPart part)
    {
        // All in one parent at once: to put one after another in its place would mean to look for it from the beginning each time. And those inside of others first.
        var homes = elements.Distinct().GroupBy(one => one.Parent!).Select(group => (Home: group.Key, All: group.ToHashSet(), Depth: group.Key.Ancestors().Count())).OrderByDescending(one => one.Depth).ToList();
        var changed = false;
        foreach (var (home, all, _) in homes)
        {
            var (nodes, made) = (home.Nodes().ToList(), new List<XNode>());
            home.RemoveNodes();
            foreach (var node in nodes)
                if (node is XElement element && all.Contains(element) && (element.Name.LocalName == "hyperlink" ? Address(element, part) : (string?)element.Attribute(_w + "instr") ?? "") is { } code)
                {
                    made.AddRange(AsField(element, code));
                    changed = true;
                }
                else made.Add(node);
            home.Add(made);
        }
        return changed;
    }

    /// <summary>The code of the field that is the same as a link, or nothing if nobody knows where it leads.</summary>
    private string? Address(XElement link, OpenPart part)
    {
        var code = new StringBuilder("HYPERLINK");
        if (link.Attributes().FirstOrDefault(one => one.Name.LocalName == "id" && one.Name.NamespaceName.EndsWith("/relationships", StringComparison.Ordinal))?.Value is { } id)
        {
            if (!_targets.TryGetValue(part, out var targets))
            {
                _targets[part] = targets = [];
                foreach (var one in file.Relations(part.Path)?.Root.Elements() ?? [])
                    if (((string?)one.Attribute("Type"))?.EndsWith("/hyperlink", StringComparison.Ordinal) == true && (string?)one.Attribute("Id") is { } its && (string?)one.Attribute("Target") is { } there) targets.TryAdd(its, there);
            }
            if (!targets.TryGetValue(id, out var target)) return null;
            Say("", target);
        }
        foreach (var (name, sign) in (ReadOnlySpan<(string, string)>)[("anchor", "\\l "), ("tooltip", "\\o "), ("tgtFrame", "\\t ")]) if ((string?)link.Attribute(_w + name) is { Length: > 0 } said) Say(sign, said);
        return code.ToString();

        void Say(string sign, string text) => code.Append(' ').Append(sign).Append('"').Append(text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).Append('"');
    }

    private List<XNode> AsField(XElement element, string code)
    {
        var look = element.Descendants(_w + "r").FirstOrDefault()?.Element(_w + "rPr");
        var begin = Sign("begin");
        foreach (var name in (string[])["fldLock", "dirty"]) if (element.Attribute(_w + name) is { } said) begin.Add(new XAttribute(said));
        if (element.Element(_w + "fldData") is { } data) begin.Add(new XElement(data));
        List<XNode> inside = [.. element.Nodes().Where(node => node is not XElement { Name.LocalName: "fldData" })];
        element.RemoveNodes();
        return [Run(begin), Run(new XElement(_w + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), code)), Run(Sign("separate")), .. inside, Run(Sign("end"))];

        XElement Sign(string kind) => new(_w + "fldChar", new XAttribute(_w + "fldCharType", kind));
        XElement Run(XElement node) => new(_w + "r", look is null ? null : Plain(look), node);
    }

    // What is written.

    private int Next()
    {
        while (!_ids.Add(_next)) _next++;
        return _next;
    }

    private XElement Signed(string name)
    {
        var mark = new XElement(_w + name, new XAttribute(_w + "id", Next()), new XAttribute(_w + "author", options.Author));
        if (options.Time is { } time) mark.Add(new XAttribute(_w + "date", time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        return mark;
    }

    /// <param name="text">The words.</param>
    /// <param name="look">How they look.</param>
    /// <param name="paragraph">Where they come.</param>
    /// <param name="isLine">Whether they stand on the line, also where the look is that of a digit above or below it.</param>
    private XElement Inserted(string text, XElement? look, XElement paragraph, bool isLine = false)
    {
        var mark = Signed("ins");
        var run = Spoken(text, look);
        mark.Add(run);
        if (isLine && file.Counting.ScriptOf(run, paragraph.Element(_w + "pPr")) != 0)
        {
            if (run.Element(_w + "rPr") is not { } own) run.AddFirst(own = new(_w + "rPr"));
            own.Elements(_w + "vertAlign").Remove();
            var level = new XElement(_w + "vertAlign", new XAttribute(_w + "val", "baseline"));
            if (own.Elements().FirstOrDefault(one => one.Name.Namespace != _w || one.Name.LocalName is "rtl" or "cs" or "em" or "lang" or "eastAsianLayout" or "specVanish" or "oMath" or "rPrChange") is { } behind) behind.AddBeforeSelf(level);
            else own.Add(level);
        }
        // Nobody would learn of new words that are hidden like those beside them.
        if (!file.Counting.IsHidden(run, paragraph.Element(_w + "pPr"))) return mark;
        if (run.Element(_w + "rPr") is not { } its) run.AddFirst(its = new(_w + "rPr"));
        var seen = Value("vanish", 0);
        if (its.Elements().LastOrDefault(one => one.Name.Namespace == _w && one.Name.LocalName is "rStyle" or "rFonts" or "b" or "bCs" or "i" or "iCs" or "caps" or "smallCaps" or "strike" or "dstrike" or "outline" or "shadow" or "emboss" or "imprint" or "noProof" or "snapToGrid") is { } last) last.AddAfterSelf(seen);
        else its.AddFirst(seen);
        return mark;
    }

    private XElement Spoken(string text, XElement? look)
    {
        var run = new XElement(_w + "r", look is null ? null : Plain(look));
        for (int from = 0, at = 0; at <= text.Length; at++)
        {
            var name = at == text.Length ? "" : text[at] switch { '\t' => "tab", '\n' => "br", '\u2011' => "noBreakHyphen", '\u00AD' => "softHyphen", _ => null };
            if (name is null) continue;
            if (at > from) run.Add(new XElement(_w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text[from..at]));
            if (name.Length > 0) run.Add(new XElement(_w + name));
            from = at + 1;
        }
        return run;
    }

    /// <summary>A look without what says that it has changed, and without what hides it.</summary>
    private XElement Plain(XElement look)
    {
        look = new(look);
        look.Elements().Where(one => one.Name.Namespace == _w && one.Name.LocalName is "rPrChange" or "ins" or "del" or "moveFrom" or "moveTo" or "vanish" or "specVanish" or "webHidden").Remove();
        return look;
    }

    /// <summary>The same with other numbers for its changes, because every number is there once.</summary>
    private XElement Fresh(XElement look)
    {
        foreach (var change in look.Elements(_w + "rPrChange")) change.SetAttributeValue(_w + "id", Next());
        return look;
    }

    /// <summary>Says that the end of the paragraph has come or gone.</summary>
    private void Mark(XElement paragraph, string name)
    {
        var look = paragraph.Element(_w + "pPr");
        if (look is null) paragraph.AddFirst(look = new(_w + "pPr"));
        var end = look.Element(_w + "rPr");
        if (end is null)
        {
            end = new(_w + "rPr");
            if (look.Elements().FirstOrDefault(one => one.Name == _w + "sectPr" || one.Name == _w + "pPrChange") is { } last) last.AddBeforeSelf(end);
            else look.Add(end);
        }
        if (end.Element(_w + name) is not null || name == "del" && end.Element(_w + "moveFrom") is not null) return;
        // That it came stands before that it went.
        if (name == "del" && end.Element(_w + "ins") is { } came) came.AddAfterSelf(Signed(name));
        else end.AddFirst(Signed(name));
    }

    /// <summary>A new paragraph.</summary>
    /// <param name="index">The edit that asks for it.</param>
    /// <param name="mark">The mark on its end, if there is one.</param>
    /// <param name="instead">The paragraph whose look comes back when the changes are refused, if that is not its own.</param>
    /// <param name="list">The list that has begun with one of those before it.</param>
    private XElement New(int index, string? mark, XElement? instead, ref (int Like, int Number, int Level)? list)
    {
        var edit = (WordEdit.Insert)edits[index];
        var like = edit.Like ?? edit.Paragraph;
        var model = file.Spots[like - 1].Element;
        var made = new XElement(_w + "p");
        var look = LookOf(model);
        if (edit.Restarts) list = (like, Begin(model, index, out var level), level);
        if (list is { } one && one.Like == like)
        {
            look ??= new(_w + "pPr");
            look.Elements(_w + "numPr").Remove();
            var order = look.Elements().LastOrDefault(part => part.Name.Namespace == _w && part.Name.LocalName is "pStyle" or "keepNext" or "keepLines" or "pageBreakBefore" or "framePr" or "widowControl");
            var numbers = new XElement(_w + "numPr", Value("ilvl", one.Level), Value("numId", one.Number));
            if (order is null) look.AddFirst(numbers);
            else order.AddAfterSelf(numbers);
        }
        if (look is not null) made.Add(look);
        if (mark is not null) Mark(made, mark);
        if (instead is not null)
        {
            var old = instead.Element(_w + "pPr") is { } its ? new XElement(its) : null;
            old?.Elements(_w + "pPrChange").Remove();
            var isSame = XNode.DeepEquals(Bare(look), Bare(old));
            if (look is null) made.AddFirst(look = new(_w + "pPr"));
            look.Elements(_w + "rPr").Remove();
            if (old?.Element(_w + "rPr") is { } end) look.Add(Fresh(new(end)));
            if (!isSame)
            {
                var change = Signed("pPrChange");
                change.Add(Bare(old));
                look.Add(change);
            }
        }
        var said = Inserted(Clean(edit.Text), Usual(model), made);
        if (edit.Text.Length > 0) made.Add(said);
        if (edit.Comment is { } comment) Speak(made, edit.Text.Length > 0 ? [said] : [], comment);
        return made;

        XElement Bare(XElement? look)
        {
            look = look is null ? new(_w + "pPr") : new(look);
            look.Elements(_w + "rPr").Remove();
            return look;
        }
    }

    /// <summary>How a paragraph looks, without what belongs only to its place.</summary>
    private XElement? LookOf(XElement paragraph)
    {
        if (paragraph.Element(_w + "pPr") is not { } its) return null;
        its = new(its);
        its.Elements().Where(one => one.Name.Namespace == _w && (one.Name.LocalName is "sectPr" or "pPrChange" or "pageBreakBefore" || one.Name.LocalName == "framePr" && one.Attribute(_w + "dropCap") is not null)).Remove();
        its.Elements(_w + "numPr").Elements().Where(one => one.Name.LocalName is "ins" or "numberingChange").Remove();
        if (its.Element(_w + "rPr") is { } end) end.ReplaceWith(Plain(end));
        return its;
    }

    private XElement Value(string name, int value) => new(_w + name, new XAttribute(_w + "val", value));

    /// <summary>A list like that of a paragraph, which counts from the beginning.</summary>
    private int Begin(XElement model, int edit, out int level)
    {
        (var number, level, var start, var isAlone) = file.Counting.ListOf(model)!.Value;
        _numbering ??= file.Numbering()!;
        var all = _numbering.Root.Elements(_w + "num").Concat(_lists).ToList();
        int Id(XElement one) => int.TryParse((string?)one.Attribute(_w + "numId"), out var id) ? id : 0;
        var made = new XElement(all.First(one => Id(one) == number));
        var next = 1;
        for (var taken = all.Select(Id).ToHashSet(); taken.Contains(next); next++) { }
        made.Attributes().Where(one => one.Name != _w + "numId" && !one.IsNamespaceDeclaration).Remove();
        made.SetAttributeValue(_w + "numId", next);
        // All lists of one kind count together, so with only a number of its own it would take the ones behind it along. Where the number says those of the levels above, as in 2.1, it has to stay with them.
        var kinds = _numbering.Root.Elements(_w + "abstractNum").Concat(_kinds).ToList();
        int Which(XElement one) => int.TryParse((string?)one.Attribute(_w + "abstractNumId"), out var id) ? id : -1;
        if (isAlone && int.TryParse((string?)made.Element(_w + "abstractNumId")?.Attribute(_w + "val"), out var its) && kinds.Find(one => Which(one) == its) is { } kind)
        {
            var other = 0;
            for (var taken = kinds.Select(Which).ToHashSet(); taken.Contains(other); other++) { }
            kind = new(kind);
            kind.SetAttributeValue(_w + "abstractNumId", other);
            kind.Elements().Where(one => one.Name.Namespace == _w && one.Name.LocalName is "nsid" or "name" or "styleLink").Remove();
            kind.Descendants(_w + "pStyle").Remove();
            made.Element(_w + "abstractNumId")!.SetAttributeValue(_w + "val", other);
            _kinds.Add(kind);
        }
        else Note(WordProblemKind.List, edit, "The paragraphs behind it that are numbered in the same way go on counting from the new list, so look whether other parts of the file speak of their numbers.");
        var at = $"{level}";
        var says = made.Elements(_w + "lvlOverride").FirstOrDefault(one => (string?)one.Attribute(_w + "ilvl") == at);
        if (says is null) made.Add(says = new(_w + "lvlOverride", new XAttribute(_w + "ilvl", at)));
        says.Elements(_w + "startOverride").Remove();
        says.AddFirst(Value("startOverride", start));
        _lists.Add(made);
        return next;
    }

    /// <summary>The part with the lists and the new ones behind the others, where Word looks for them.</summary>
    private byte[] With(OpenPart part)
    {
        return part.With([.. new[] { ("abstractNum", _kinds), ("num", _lists) }.Where(one => one.Item2.Count > 0).Select(one =>
        {
            var at = part.Place(part.Root.Elements(_w + one.Item1).Last()).To;
            return (at, at, string.Concat(one.Item2.Select(made => OpenPart.Write(made, part.Root))));
        })]);
    }

    /// <summary>How most of a paragraph looks, so that a new one is not bold all over because the other begins with a bold word.</summary>
    private XElement? Usual(XElement model)
    {
        var looks = new Dictionary<string, (int Length, XElement? Look)>(StringComparer.Ordinal);
        var phrase = new Phrase(model, []);
        foreach (var piece in phrase.Pieces)
        {
            if (piece.Kind != Bit.Text || piece.Field >= 0 || piece.Run.Ancestors(_w + "hyperlink").Any()) continue;
            var look = piece.Run.Element(_w + "rPr") is { } its ? Plain(its) : null;
            var key = look?.ToString(SaveOptions.DisableFormatting) ?? "";
            looks[key] = (looks.GetValueOrDefault(key).Length + piece.To - piece.From, look);
        }
        if (looks.Count == 0) return model.Element(_w + "pPr")?.Element(_w + "rPr");
        return looks.OrderByDescending(one => one.Value.Length).ThenBy(one => one.Key, StringComparer.Ordinal).First().Value.Look;
    }

    // Comments.

    private void Speak(XElement paragraph, HashSet<XElement> about, string text)
    {
        var id = Next();
        _said.Add((id, text));
        XElement Edge(string name) => new(_w + name, new XAttribute(_w + "id", id));
        var mark = new XElement(_w + "r", Edge("commentReference"));
        XElement? first = null, last = null;
        if (about.Count > 0)
            foreach (var one in paragraph.Descendants())
                if (about.Contains(one)) (first, last) = (first ?? one, one);
        if (first is null || last is null)
        {
            paragraph.Add(Edge("commentRangeStart"), Edge("commentRangeEnd"), mark);
            return;
        }
        Outside(first, isFirst: true).AddBeforeSelf(Edge("commentRangeStart"));
        var end = Edge("commentRangeEnd");
        Outside(last, isFirst: false).AddAfterSelf(end);
        // Word opens no file in which the mark stands in a control for a plain text, a date or a choice, but the words it is about may.
        (end.Ancestors(_w + "sdt").LastOrDefault(Phrase.IsPlain) is { } control ? Outside(control, isFirst: false) : end).AddAfterSelf(mark);

        // What somebody has put in or taken out is cut in two where the words begin or end, so that the comment is not about all of it.
        XElement Outside(XElement one, bool isFirst)
        {
            for (; one.Parent is { } parent && (IsMark(parent) || parent.Name == _w + "fldSimple"); one = one.Parent)
            {
                var behind = !isFirst;
                if (IsMark(parent)) Halve(one, ref behind);
            }
            return one;
        }
    }

    private void Say(OpenPart? there, Dictionary<string, byte[]> made)
    {
        const string Type = "application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml";
        var root = there?.Root ?? new XElement(_w + "comments", new XAttribute(XNamespace.Xmlns + "w", _w.NamespaceName));
        var all = new List<XElement>();
        var initials = options.Initials ?? string.Concat(options.Author.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3).Select(one => one[0]).Where(char.IsLetterOrDigit));
        foreach (var (id, text) in _said)
        {
            var comment = Signed("comment");
            comment.SetAttributeValue(_w + "id", id);
            if (initials.Length > 0) comment.Add(new XAttribute(_w + "initials", initials));
            foreach (var line in Clean(text).Split('\n'))
            {
                var paragraph = new XElement(_w + "p");
                if (!comment.HasElements) paragraph.Add(new XElement(_w + "r", new XElement(_w + "annotationRef")));
                paragraph.Add(Spoken(line, null));
                comment.Add(paragraph);
            }
            all.Add(comment);
        }
        if (there is not null)
        {
            made[there.Path] = Add(there, all);
            return;
        }
        foreach (var one in all) root.Add(one);
        var folder = file.MainPath[..(file.MainPath.LastIndexOf('/') + 1)];
        var name = "comments.xml";
        var types = file.Types;
        var told = types.Root.Elements().Select(one => (string?)one.Attribute("PartName")).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase); // also of files that are not there
        for (var i = 1; file.Zip.Find(folder + name) is not null || told.Contains("/" + folder + name); i++) name = $"comments{i}.xml";
        made[folder + name] = Whole(root);

        // Whoever opens the file finds it through the list of what the text refers to, and hears of what kind it is.
        const string Links = "http://schemas.openxmlformats.org/package/2006/relationships";
        var links = file.Relations(file.MainPath);
        var known = links?.Root.Elements().Select(one => (string?)one.Attribute("Id")).ToHashSet() ?? [];
        var number = 1;
        while (known.Contains($"rId{number}")) number++;
        var link = new XElement(XName.Get("Relationship", Links), new XAttribute("Id", $"rId{number}"), new XAttribute("Type", file.Kinds + "comments"), new XAttribute("Target", name));
        made[WordFile.RelationsOf(file.MainPath)] = links is null ? Whole(new(XName.Get("Relationships", Links), link)) : Add(links, [link]);
        made[types.Path] = Add(types, [new(types.Root.Name.Namespace + "Override", new XAttribute("PartName", "/" + folder + name), new XAttribute("ContentType", Type))]);
    }

    /// <summary>A file with more elements at its end.</summary>
    private static byte[] Add(OpenPart part, List<XElement> more)
    {
        var end = part.Text.LastIndexOf("</", StringComparison.Ordinal);
        var name = end < 0 ? "" : part.Text[(end + 2)..].TrimEnd().TrimEnd('>').TrimEnd();
        if (name[(name.IndexOf(':') + 1)..] == part.Root.Name.LocalName) return part.With([(end, end, string.Concat(more.Select(one => OpenPart.Write(one, part.Root))))]);
        // It is empty, or something stands behind it.
        var root = new XElement(part.Root);
        root.Add(more);
        return Whole(root);
    }

    private static byte[] Whole(XElement root) => Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + root.ToString(SaveOptions.DisableFormatting));
}
