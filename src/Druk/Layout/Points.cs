using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Druk.Layout;

/// <summary>What a text says when it refers to a heading or to a point of a list. The points are looked for only when something asks for one.</summary>
internal sealed partial class Chapters
{
    private const string Hole = "{0}";

    /// <summary>A heading with a number or a point of a list, and the one it stands in.</summary>
    /// <param name="Within">What it stands in: a point in a point, and the outermost one under its heading.</param>
    /// <param name="Heading">The number of the heading.</param>
    /// <param name="Place">The heading by its place among all of them, or the point by its place in the list, from 0.</param>
    /// <param name="List">The list of a point.</param>
    /// <param name="Number">The number of a point.</param>
    public sealed record Spot(Spot? Within, string? Heading, int Place, List? List = null, int Number = 0)
    {
        /// <summary>The level of a heading.</summary>
        public int Level { get; init; }
    }

    /// <summary>A piece of a reference.</summary>
    /// <param name="Spot">What it speaks of. Nothing when that is a heading that the text asked for itself.</param>
    /// <param name="Before">What stands before the number.</param>
    /// <param name="Number">The number.</param>
    /// <param name="After">What stands after it.</param>
    public readonly record struct Cited(Spot? Spot, string Before, string Number, string After);

    private readonly Dictionary<string, Spot> _points = new(StringComparer.Ordinal); // by the Id of a block
    private readonly Dictionary<NumberOf, (Spot? From, bool IsSure, bool Under)> _from = new(ReferenceEqualityComparer.Instance); // where the references stand, and whether some place of theirs is under a numbered heading
    private Spot? _section, _sectionBefore; // the second one for what went, which stood under headings that may have gone as well
    private int _at; // of the headings
    private int _lists;
    private bool _sought;

    /// <summary>The numbers of the new version, which is what text has to say that nobody counts anew when changes are accepted. This itself, unless what is gone is counted here.</summary>
    public Chapters Lasting
    {
        get
        {
            if (!all) return this;
            Seek();
            return _moved ? field ??= new(document, effort) : this;
        }
    }

    /// <summary>What a text says that refers to a heading or a point, or nothing when there is no such place.</summary>
    public string? Find(NumberOf asked) => TrySay(asked, out var said) ? Join(said) : null;

    /// <summary>The same, for a text that cannot do without it.</summary>
    public string Number(NumberOf asked) => Join(Say(asked));

    /// <summary>The same, piece by piece.</summary>
    public IReadOnlyList<Cited> Say(NumberOf asked) => TrySay(asked, out var said) ? said
        : throw new RefusedException(DocumentRejection.WrongLink, $"The text asks for the number of '{asked.Id}', and no numbered heading and no point of a list has this Id.");

    private static string Join(IReadOnlyList<Cited> said) => string.Concat(said.Select(one => one.Before + one.Number + one.After));

    private bool TrySay(NumberOf asked, [NotNullWhen(true)] out IReadOnlyList<Cited>? said)
    {
        said = null;
        if (asked.Id is null) return false;
        if (Number(asked.Id) is { } heading)
        {
            said = [new(null, "", Whole(heading), "")];
            return true;
        }
        Seek();
        if (!_points.TryGetValue(asked.Id, out var point)) return false;
        var path = Way(point);
        var (from, isSure, isUnder) = _from.GetValueOrDefault(asked);
        var start = asked.Path == NumberPath.Own ? path.Count - 1 : 0;
        if (asked.Path == NumberPath.FromHere)
        {
            // What both stand in goes without saying, as long as something is left to say.
            var here = isSure ? Way(from) : [];
            while (start < path.Count - 1 && start < here.Count && ReferenceEquals(path[start], here[start])) start++;
            if (isUnder && path[0].Heading is null)
                throw new RefusedException(DocumentRejection.WrongLink, $"The text refers to the point '{asked.Id}', which stands under no numbered heading, and the text does. Whoever reads its number would look for it under the same heading. Give {nameof(NumberOf)} another {nameof(NumberOf.Path)} and say where the point is.");
        }
        var pieces = new List<Cited>();
        for (var i = start; i < path.Count; i++)
        {
            var one = path[i].Heading is { } number ? new Cited(path[i], "", Whole(number.TrimEnd('.', ' ')), "") : Point(path[i], asked.Id, i == path.Count - 1);
            // Where points are counted as 2.1 and 2.2, the number of the section is there already.
            var (so, now) = (Join(pieces), one.Before + one.Number + one.After);
            if (so.Length > 0 && now.Length > so.Length && now.StartsWith(so, StringComparison.Ordinal) && !char.IsLetterOrDigit(now[so.Length]) && HasNumber(now.AsSpan(so.Length))) pieces.Clear();
            if (pieces.Count > 0 && now is not ['.' or '(' or '-' or '/', ..]) one = one with { Before = " " + one.Before };
            pieces.Add(one);
        }
        said = pieces;
        return true;
    }

    private static List<Spot> Way(Spot? spot)
    {
        var way = new List<Spot>();
        for (; spot is not null; spot = spot.Within) way.Add(spot);
        way.Reverse();
        return way;
    }

    private Cited Point(Spot spot, string id, bool isLast)
    {
        var mark = MarkOf(spot);
        var (from, to) = (0, mark.Length);
        while (from < to && !char.IsLetterOrDigit(mark[from])) from++;
        while (to > from && !char.IsLetterOrDigit(mark[to - 1])) to--;
        if (from == to)
            throw new RefusedException(DocumentRejection.WrongLink, isLast ? $"The text asks for the number of '{id}', a point of a list without numbers." : $"The text asks for the number of '{id}', which stands in a point without a number. {nameof(NumberPath)}.{nameof(NumberPath.Own)} says only its own.");
        if (spot.List!.Reference is not { } words) return new(spot, "", Whole(mark.TrimEnd('.', ' ')), "");
        var hole = words.IndexOf(Hole, StringComparison.Ordinal);
        if (hole < 0) throw new RefusedException(DocumentRejection.WrongNumber, $"A list is referred to as '{words}', and there is no {Hole} where the number belongs.");
        return new(spot, Whole(words[..hole]), Whole(mark[from..to]), Whole(words[(hole + Hole.Length)..]));
    }

    private static bool HasNumber(ReadOnlySpan<char> text)
    {
        foreach (var ch in text) if (char.IsLetterOrDigit(ch)) return true;
        return false;
    }

    /// <summary>What stands before a point.</summary>
    public string MarkOf(Spot spot)
    {
        var mark = spot.List!.Marker?.Invoke(spot.Number) ?? "";
        effort.Add(mark.Length);
        return mark;
    }

    /// <summary>A number and its word are not parted at the end of a line.</summary>
    private static string Whole(string text) => text.Replace(' ', '\u00A0');

    private void Seek()
    {
        Find(); // or it is refused once more
        if (_sought) return;
        _sought = true;
        try
        {
            SeekAll();
        }
        catch (RefusedException refused)
        {
            _refused = refused;
            throw;
        }
    }

    private void SeekAll()
    {
        foreach (var block in document.Body) Seek(block, 0, document.Style?.Change, null, true);
        // What stands in a header is under no heading, and says all of it.
        (_section, _sectionBefore) = (null, null);
        var seen = new Dictionary<Block, int>(ReferenceEqualityComparer.Instance); // with how many lists there are in it, because Word may need them anew for every kind of page
        foreach (var setup in document.Body.OfType<PageBreak>().Select(turn => turn.Page).Prepend(document.Page).OfType<PageSetup>())
            foreach (var edge in new[] { setup.Header, setup.FirstHeader, setup.EvenHeader, setup.Footer, setup.FirstFooter, setup.EvenFooter })
                if (edge is null) continue;
                else if (seen.TryGetValue(edge, out var lists)) _lists += lists;
                else
                {
                    var before = _lists;
                    Seek(edge, 0, null, null, false);
                    seen[edge] = _lists - before;
                }
    }

    /// <summary>The section that a text or a point stands in.</summary>
    private Spot? Section(TextChange? change) => change?.Kind == ChangeKind.Deleted ? _sectionBefore : _section;

    /// <summary>Walks through the document in the same order as <see cref="Collect"/>.</summary>
    /// <param name="block">Where to look.</param>
    /// <param name="depth">How deep that is.</param>
    /// <param name="around">What is said around it of whether it came or went.</param>
    /// <param name="point">The point it stands in.</param>
    /// <param name="counts">Whether it is certain to be printed. What is not has no numbers that others could ask for.</param>
    private void Seek(Block? block, int depth, TextChange? around, Spot? point, bool counts)
    {
        if (block is null || depth > Builder.Deepest) return;
        effort.Add(1);
        if (counts && point is not null && block.Id is { } id) _points.TryAdd(id, point);
        switch (block)
        {
            case Paragraph paragraph:
                Seek(paragraph.Content, 0, point ?? Section(Builder.ChangeOf(paragraph) ?? around));
                break;
            case Heading heading:
                var its = Builder.ChangeOf(heading) ?? around;
                if (counts)
                {
                    var next = _entries[_at++].Number is { } number ? new Spot(null, number, _at) { Level = heading.Level } : null;
                    if (its?.Kind != ChangeKind.Deleted) _section = Next(_section);
                    if (its?.Kind != ChangeKind.Inserted) _sectionBefore = Next(_sectionBefore);

                    Spot? Next(Spot? last) => next ?? (last?.Level >= heading.Level ? null : last); // an annex without a number is no part of the last section
                }
                Seek(heading.Content, 0, point ?? Section(its));
                break;
            case PageBreak { StartsAnew: true } when counts:
                (_section, _sectionBefore) = (null, null);
                break;
            case FirstThatFits choice:
                foreach (var variant in choice.Variants) Seek(variant, depth + 1, around, point, false);
                break;
            case List list:
                if (IsNumbered(list)) _lists++;
                if (!counts) goto default;
                around = Builder.ChangeOf(list) ?? around;
                var numbers = Builder.Count(list, around);
                if (all && numbers is not null) (numbers, _moved) = (null, true);
                for (var i = 0; i < list.Items.Count; i++)
                    Seek(list.Items[i], depth + 1, around, new(point ?? Section(Builder.ChangeOf(list.Items[i]) ?? around), null, i, list, unchecked(list.Start + (numbers?[i] ?? i))), true);
                break;
            default:
                foreach (var (inside, change) in Changed(block, around)) Seek(inside, depth + 1, change, point, counts);
                break;
        }
    }

    private void Seek(IReadOnlyList<Inline> content, int depth, Spot? from)
    {
        effort.Add(content.Count);
        foreach (var inline in content)
            if (inline is NumberOf asked) 
            {
                // One that stands in several places says all of it.
                var isUnder = from is not null && Way(from)[0].Heading is not null;
                _from[asked] = _from.TryGetValue(asked, out var other) ? (from, other.IsSure && ReferenceEquals(other.From, from), isUnder || other.Under) : (from, true, isUnder);
            }
            else if (depth < Shaper.Deepest && inline is Link link) Seek(link.Content, depth + 1, from);
            else if (depth < Shaper.Deepest && inline is Footnote note) Seek(note.Content, depth + 1, from);
    }

    // ---- for Word, whose references are fields ----

    private Dictionary<(object, int), int>? _marked;

    /// <summary>A number for a point that something refers to, for the bookmark it needs, or nothing.</summary>
    public int? Bookmark(List list, int index) => Marked.TryGetValue((list, index), out var number) ? number : null;

    /// <summary>The same for a heading, by its place among all of them, that stands in what a text says of a point.</summary>
    public int? Bookmark(int place) => Marked.TryGetValue((this, place), out var number) ? number : null;

    /// <summary>The same for a piece of a reference.</summary>
    public int? Bookmark(Spot spot) => spot.List is { } list ? Bookmark(list, spot.Place) : Bookmark(spot.Place);

    /// <summary>Whether its points have numbers or letters.</summary>
    private bool IsNumbered(List list)
    {
        if (list.Items.Count == 0) return false;
        var mark = list.Marker?.Invoke(list.Start) ?? "";
        effort.Add(mark.Length);
        return HasNumber(mark);
    }

    /// <summary>How many lists with numbers the document has, also those that may not be printed.</summary>
    public int Lists
    {
        get
        {
            Seek();
            return _lists;
        }
    }

    private Dictionary<(object, int), int> Marked
    {
        get
        {
            if (_marked is not null) return _marked;
            _marked = new(Pairs.Same);
            Seek();
            foreach (var asked in _from.Keys)
                try
                {
                    if (TrySay(asked, out var said))
                        foreach (var one in said) if (one.Spot is { } spot) _marked.TryAdd((spot.List ?? (object)this, spot.Place), _marked.Count + 1);
                }
                catch (RefusedException)
                {
                    // It is refused where it stands.
                }
            return _marked;
        }
    }

    /// <summary>The very same object, not one that says the same.</summary>
    private sealed class Pairs : IEqualityComparer<(object, int)>
    {
        public static readonly Pairs Same = new();

        public bool Equals((object, int) one, (object, int) other) => ReferenceEquals(one.Item1, other.Item1) && one.Item2 == other.Item2;

        public int GetHashCode((object, int) one) => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(one.Item1), one.Item2);
    }
}
