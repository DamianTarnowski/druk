using System.Text;

namespace Druk.Pages;

/// <summary>What a file that is part of a bundle has besides its pages.</summary>
/// <param name="Contents">The file of the contents, whose links are to lead to other files.</param>
/// <param name="Targets">Where they lead: from an address to a page here.</param>
/// <param name="Marks">Its bookmarks.</param>
/// <param name="All">All pages of the bundle, here and in other parts.</param>
internal sealed record BundlePlan(Source? Contents, Dictionary<string, int> Targets, List<BundlePlan.Mark> Marks, HashSet<(Source, int)> All)
{
    /// <summary>What an address inside a bundle starts with. No server will ever have this name (RFC 2606).</summary>
    public const string Address = "https://enclosure.invalid/";

    /// <summary>A bookmark for some pages in a row.</summary>
    public readonly record struct Mark(string Title, int Start, int End);

    /// <summary>How many pages of contents there are, and which number the first page after them has.</summary>
    public (int Contents, int First) Counted { get; init; }

    /// <summary>Whether the file may be only so long.</summary>
    public bool IsLimited { get; init; }

    /// <summary>The numbers of the pages, so that the reader shows those that are printed on them (ISO 32000-1, 12.4.2).</summary>
    public string Numbers() => $" /PageLabels <</Nums [{(Counted.Contents > 0 ? "0 <</S /D>> " : "")}{Counted.Contents} <</S /D /St {Counted.First}>>]>>";
}

/// <summary>
/// Makes a bundle. How many pages the contents take changes the numbers in them, and how the bundle is divided changes them too, so everything is made again until
/// all of it is true. The contents never get shorter from one time to the next, and the room that is kept free never smaller, so this comes to an end.
/// </summary>
internal sealed class Bundler(Bundle bundle, CancellationToken ct)
{
    private const int Rounds = 50, Least = 8192, MostParts = 1000; // the second is room for the table at the end of a file

    private readonly List<PdfPage> _pages = [];
    private readonly List<int> _starts = []; // the first page of each enclosure, and the end
    private readonly List<(bool Repaired, bool Restricted)> _states = [];
    private readonly HashSet<(Source, int)> _all = [];
    private readonly Dictionary<int, HashSet<PagesLoss>> _lost = []; // by enclosure
    private readonly bool _isLimited = bundle.MaxBytes is not null;
    private readonly long _limit = bundle.MaxBytes ?? long.MaxValue;
    private Work _work = null!;
    private long _most, _written; // how many bytes the parts may have together, and how many may still be written on the way to them

    private int Total => _pages.Count;

    private sealed class RefusedBundleException(BundleResult.Rejected rejected) : Exception
    {
        public BundleResult.Rejected Rejected => rejected;
    }

    public BundleResult Make()
    {
        try
        {
            if (bundle.Enclosures.Count == 0) return new BundleResult.Rejected(BundleRejection.NoEnclosures, "There are no enclosures.");
            if (_limit <= 0) return new BundleResult.Rejected(BundleRejection.LimitTooSmall, $"No file has only {_limit} bytes.");
            if (Open() is { Count: > 0 } unopened)
                return new BundleResult.Rejected(BundleRejection.Unopened, string.Join(' ', unopened.Select(one => $"Enclosure {one.Number}, '{one.Enclosure.Name}', does not open: {one.Message}"))) { Unopened = unopened.AsReadOnly() };
            return Settle();
        }
        catch (RefusedBundleException refused)
        {
            return refused.Rejected;
        }
        catch (StoppedException stopped)
        {
            return new BundleResult.Rejected(BundleRejection.TooMuchWork, stopped.Message);
        }
        catch (Layout.RefusedException refused)
        {
            return new BundleResult.Rejected(BundleRejection.TooLarge, refused.Message);
        }
    }

    private List<UnopenedEnclosure> Open()
    {
        var unopened = new List<UnopenedEnclosure>();
        foreach (var (i, enclosure) in bundle.Enclosures.Index())
        {
            _starts.Add(Total);
            var (pages, state) = (enclosure?.Pages, (false, false));
            if (enclosure is null) unopened.Add(new(i + 1, new("", PdfPages.Of()), PagesRejection.NoPages, "There is no enclosure."));
            else if (pages is null)
                switch (PdfPages.Open(enclosure.File, new() { Password = enclosure.Password }, ct))
                {
                    case OpenResult.Opened opened:
                        (pages, state) = (opened.Pages, (opened.Repaired, opened.Restricted));
                        break;
                    case OpenResult.Rejected rejected:
                        unopened.Add(new(i + 1, enclosure, rejected.Reason, rejected.Message));
                        break;
                }
            if (pages is { Count: 0 }) unopened.Add(new(i + 1, enclosure!, PagesRejection.NoPages, "It has no pages."));
            _pages.AddRange(pages ?? []);
            _states.Add(state);
        }
        _starts.Add(Total);
        _all.UnionWith(_pages.Select(page => (page.Source, page.Index)));
        var length = Files(0, Total).Sum(source => (long)source.Length);
        _work = new(16 * Work.For(length) + 400_000L * Work.Pages(_pages), ct);
        _most = 100_000_000 + 4 * length;
        _written = 10 * _most;
        return unopened;
    }

    private BundleResult Settle()
    {
        List<int> cuts = [0, Total]; // the first page of each part, and the end
        var (count, stampedFor, reserve, divide) = (1, -1, Math.Min(Least, _limit / 10), _isLimited);
        PdfPage[] stamped = [];
        var misses = 0; // how often a part became longer than was thought
        for (var round = 1; round <= Rounds; round++)
        {
            var leading = Contents(cuts, 0, count, 0);
            // They may have been longer once, with other numbers, and those numbers stand on the pages now.
            if (round > 1 && leading.Count < count) leading = Contents(cuts, 0, count, count - leading.Count);
            if (leading.Count != count)
            {
                count = leading.Count;
                continue;
            }
            var contents = new PdfPages[cuts.Count - 1];
            contents[0] = leading;
            for (var i = 1; i < contents.Length; i++) contents[i] = Contents(cuts, i, count, 0);
            if (stampedFor != count) (stamped, stampedFor) = (Stamped(count), count);
            if (divide)
            {
                divide = false;
                var found = Divide(contents, stamped, reserve);
                if (!found.SequenceEqual(cuts))
                {
                    cuts = found;
                    continue;
                }
            }
            var (parts, over) = Write(cuts, contents, stamped, count);
            if (over > 0)
            {
                // Bookmarks and the table at the end are not measured. A little room is kept for them everywhere. When one part has very many, or that does not help, only the parts
                // that are too long are halved, until they fit.
                if (++misses <= 4 && over <= _limit / 8) (divide, reserve) = (true, Math.Max(reserve, over) + 2048);
                else cuts = Halved(cuts, parts);
                continue;
            }
            var lost = new Dictionary<int, IReadOnlyList<PagesLoss>>();
            for (var i = 0; i < bundle.Enclosures.Count; i++)
            {
                if (_lost.TryGetValue(i, out var those) && those.Count > 0) lost[i + 1] = Array.AsReadOnly([.. those.Order()]);
            }
            return new BundleResult.Done(parts.AsReadOnly(), Entries(cuts, 0, count), lost.AsReadOnly());
        }
        throw new RefusedBundleException(new(BundleRejection.Contents, "The contents are longer or shorter with every number they say, and the parts with them."));
    }

    /// <summary>Cuts every part that is too long in two, between two enclosures if there are any.</summary>
    private List<int> Halved(List<int> cuts, List<BundlePart> parts)
    {
        List<int> made = [0];
        for (var i = 0; i < parts.Count; i++)
        {
            var (start, end) = (cuts[i], cuts[i + 1]);
            if (parts[i].TooLarge && end - start > 1)
            {
                var middle = start + (end - start) / 2;
                made.Add(_starts.Where(one => one > start && one < end).DefaultIfEmpty(middle).MinBy(one => Math.Abs(one - middle)));
            }
            made.Add(end);
        }
        return Few(made);
    }

    private List<int> Few(List<int> cuts) => cuts.Count <= MostParts + 1 ? cuts : throw new RefusedBundleException(new(BundleRejection.TooMuchWork, $"With {_limit} bytes for a file there would be more than {MostParts} files."));

    /// <summary>What these pages come from.</summary>
    private HashSet<Source> Files(int start, int end)
    {
        var (files, met) = (new HashSet<Source>(), new HashSet<PdfPage>());
        for (var i = start; i < end; i++) _pages[i].Files(files, met);
        return files;
    }

    // Contents and stamps

    private IReadOnlyList<BundleEntry> Entries(List<int> cuts, int part, int count)
    {
        var entries = new BundleEntry[bundle.Enclosures.Count];
        for (var (i, at) = (0, 0); i < entries.Length; i++)
        {
            var (start, end) = (_starts[i], _starts[i + 1]);
            while (cuts[at + 1] <= start) at++;
            var last = at;
            while (cuts[last + 1] < end) last++;
            entries[i] = new()
            {
                Number = i + 1, Name = bundle.Enclosures[i].Name, FirstPage = count + start + 1, LastPage = count + end, FirstPart = at + 1, LastPart = last + 1,
                Address = part >= at && part <= last ? $"{BundlePlan.Address}{i + 1}" : null, Repaired = _states[i].Repaired, Restricted = _states[i].Restricted,
            };
        }
        return Array.AsReadOnly(entries);
    }

    private PdfPages Contents(List<int> cuts, int part, int count, int more)
    {
        var about = new BundleContents(bundle, Entries(cuts, part, count), part + 1, cuts.Count - 1, count + Total);
        var document = bundle.Contents is { } own ? own(about) : about.ToDocument();
        if (document is null) return [];
        if (more > 0) document = document with { Body = [.. document.Body, .. Enumerable.Range(0, more).SelectMany(_ => (Block[])[new PageBreak(), new Spacer(1)])] };
        return Print(document, BundleRejection.Contents, new() { Replacement = bundle.Replacement });
    }

    private PdfPages Print(Document document, BundleRejection reason, PdfOptions options)
    {
        switch (document.ToPdf(options, ct))
        {
            case PdfResult.Done done when PdfPages.Open(done.Bytes, null, ct) is OpenResult.Opened { Pages: var pages } && pages.Count == done.Pages:
                Spend(done.Bytes.Length);
                return pages;
            case PdfResult.Rejected refused:
                throw new RefusedBundleException(new(reason, $"The {(reason == BundleRejection.Stamp ? "stamps" : "contents")} cannot be printed. {refused.Message}") { Document = refused });
            default:
                throw new RefusedBundleException(new(reason, "What Druk printed cannot be opened, which is a mistake in Druk."));
        }
    }

    /// <summary>All pages with their stamps. These are one document, so the font is there once.</summary>
    private PdfPage[] Stamped(int count)
    {
        var stamped = _pages.ToArray();
        var (papers, places) = (new List<PageSetup>(), new List<(int Page, double Scale)>());
        for (var (i, enclosure) = (0, 0); i < stamped.Length; i++)
        {
            if (i == _starts[enclosure + 1]) enclosure++;
            var size = stamped[i].Size;
            var (shorter, longer) = (Math.Min(size.Width, size.Height), Math.Max(size.Width, size.Height));
            // Scans often take a point for every pixel, and large drawings are printed on small paper. On something like a receipt the label is smaller, or it would not fit.
            var scale = Math.Max(shorter > 650 ? shorter / 650 : shorter < 200 ? shorter / 200 : 1, longer / 14_000);
            if (!(shorter / scale >= 100 && double.IsFinite(longer / scale))) continue; // over a hundred times as long as it is wide, or no size at all
            var page = new BundlePage { Enclosure = enclosure + 1, Name = bundle.Enclosures[enclosure].Name, Number = i - _starts[enclosure] + 1, Count = _starts[enclosure + 1] - _starts[enclosure], NumberInBundle = count + i + 1, CountInBundle = count + Total, Size = size };
            var stamp = bundle.Stamp is { } own ? own(page) : BundleContents.Label(bundle.Words.Stamp(page) ?? "", $"{page.NumberInBundle}");
            if (stamp is null) continue;
            papers.Add(BundleContents.Paper(size.Width / scale, size.Height / scale, stamp, bundle.StampAtFoot));
            places.Add((i, scale));
        }
        if (papers.Count == 0) return stamped;
        var document = new Document
        {
            Font = bundle.Font, Fallback = bundle.Fallback, Language = bundle.Language, Page = papers[0],
            Body = [new Spacer(1), .. papers.Skip(1).SelectMany(paper => (Block[])[new PageBreak(paper), new Spacer(1)])],
        };
        var stamps = Print(document, BundleRejection.Stamp, new() { Replacement = bundle.Replacement, MaxPages = papers.Count });
        for (var i = 0; i < places.Count; i++) stamped[places[i].Page] = stamped[places[i].Page].Stamped(stamps[i], places[i].Scale);
        return stamped;
    }

    // Parts

    private List<int> Divide(PdfPages[] contents, PdfPage[] stamped, long reserve)
    {
        List<int> cuts = [0];
        var ahead = 256; // how many pages are looked at; more than one part needs would be in vain
        while (cuts[^1] is var start && start < Total)
        {
            var before = contents[Math.Min(cuts.Count, contents.Length) - 1];
            int fit, stop;
            for (; ; ahead *= 4)
            {
                stop = (int)Math.Min(Total, (long)start + ahead);
                var ends = new Binder([.. before, .. stamped[start..stop]], ct, new(null, [], [], _all) { IsLimited = true }, _work).Measure(_limit - reserve);
                Spend(ends[^1]);
                fit = ends.Count - before.Count - (ends[^1] > _limit - reserve ? 1 : 0);
                if (fit < 0 && ends[^1] > _limit) throw new RefusedBundleException(new(BundleRejection.LimitTooSmall, $"The contents alone need over {ends[^1]} bytes, and a file may have only {_limit}."));
                if (fit < stop - start || stop == Total) break;
            }
            var end = start + Math.Max(1, fit);
            // Back to the last enclosure that ends here, unless there is none.
            if (end < Total && _starts.FindLast(one => one <= end) is var whole && whole > start) end = whole;
            cuts.Add(end);
            Few(cuts);
            ahead = Math.Max(256, 2 * (end - start));
        }
        return cuts;
    }

    private (List<BundlePart> Parts, long Over) Write(List<int> cuts, PdfPages[] contents, PdfPage[] stamped, int count)
    {
        var parts = new List<BundlePart>();
        long over = 0, all = 0;
        _lost.Clear();
        for (var i = 0; i < contents.Length; i++)
        {
            var (start, end, before) = (cuts[i], cuts[i + 1], contents[i].Count);
            var (targets, marks) = (new Dictionary<string, int>(), new List<BundlePlan.Mark>());
            if (before > 0) marks.Add(new(bundle.Words.Contents ?? "", 0, before));
            var first = _starts.BinarySearch(start) is >= 0 and var at ? at : ~_starts.BinarySearch(start) - 1;
            for (var j = first; j < bundle.Enclosures.Count && _starts[j] < end; j++)
            {
                var (from, to) = (Math.Max(_starts[j], start) - start + before, Math.Min(_starts[j + 1], end) - start + before);
                targets[$"{BundlePlan.Address}{j + 1}"] = from;
                marks.Add(new(bundle.Enclosures[j].Bookmark ?? $"{j + 1}. {bundle.Enclosures[j].Name}", from, to));
            }
            var title = contents.Length > 1 && !string.IsNullOrWhiteSpace(bundle.Title) ? $"{bundle.Title} ({i + 1}/{contents.Length})" : bundle.Title;
            PdfPage[] pages = [.. contents[i], .. stamped[start..end]];
            var binder = new Binder(pages, ct, new(before > 0 ? contents[i][0].Source : null, targets, marks, _all) { Counted = (before, count + start + 1), IsLimited = _isLimited }, _work);
            var bytes = binder.Bind(new() { Title = title }).Bytes;
            Spend((all += bytes.Length) > _most ? long.MaxValue : bytes.Length);
            for (var j = first; j < bundle.Enclosures.Count && _starts[j] < end; j++)
            {
                if (!_lost.TryGetValue(j, out var lost)) _lost[j] = lost = [];
                foreach (var source in Files(Math.Max(_starts[j], start), Math.Min(_starts[j + 1], end))) lost.UnionWith(binder.LostOf(source));
            }
            if (bytes.Length > _limit)
            {
                var measured = new Binder(end - start > 1 ? pages : pages[..before], ct, new(null, [], [], _all) { IsLimited = true }, _work).Measure(long.MaxValue) is [.., var length] ? length : 0;
                Spend(measured);
                if (end - start > 1) over = Math.Max(over, Math.Max(1, bytes.Length - measured));
                else if (measured > _limit) throw new RefusedBundleException(new(BundleRejection.LimitTooSmall, $"The contents alone need {measured} bytes, and a file may have only {_limit}."));
            }
            parts.Add(new(bytes, before + end - start, count + start + 1, count + end) { TooLarge = bytes.Length > _limit });
        }
        return (parts, over);
    }

    private void Spend(long bytes)
    {
        if ((_written -= bytes) < 0) throw new StoppedException(PagesRejection.TooMuchWork, "The parts would repeat far more than the files hold. Pages share something large, and a part may be only so long.");
    }
}
