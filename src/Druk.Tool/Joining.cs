using System.Globalization;
using System.Text;
using Druk.Fonts;
using Druk.Pages;

namespace Druk.Tool;

/// <summary>A file and which of its pages are wanted.</summary>
/// <param name="File">Its name.</param>
/// <param name="Pages">Such as <c>1-3,7,9-</c>, or null for all.</param>
/// <param name="Turn">By how many degrees they are turned to the right.</param>
/// <param name="Password">What opens it, if it is locked.</param>
/// <param name="Name">What the contents of a bundle call it, if not by the name of the file.</param>
internal sealed record Piece(string File, string? Pages = null, int Turn = 0, string? Password = null, string? Name = null);

/// <summary>Makes files of the pages of others, and says what is in a file.</summary>
internal static class Joining
{
    public const long MostBytes = 512L * 1024 * 1024; // of all files of one command

    public static Outcome Join(Files files, IReadOnlyList<Piece> pieces, string output, IReadOnlyDictionary<string, string> settings, bool replace)
    {
        if (pieces.Count == 0) return new(false, "There are no files to take pages from.");
        if (!output.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return new(false, $"The name of the new file must end with .pdf, and '{output}' does not.");
        if (files.Refuses(output, replace) is { } refusal) return new(false, refusal);
        var limit = 0.0;
        if (settings.TryGetValue("max-size", out var size) && !(double.TryParse(size, CultureInfo.InvariantCulture, out limit) && limit is >= 0.1 and <= 2000)) return new(false, $"The largest size of a file is a number of MB from 0.1 to 2000, not '{size}'.");
        var isBundle = settings.ContainsKey("contents");
        if (!isBundle && (limit > 0 || settings.ContainsKey("language"))) return new(false, "Only a bundle has a language and a largest size. Say contents to make one.");
        var starts = new List<int>();
        var all = new List<PdfPage>();
        var losses = new List<string>();
        long read = 0;
        var opened = new Dictionary<(string, string?), PdfPages>();
        string problem;
        foreach (var piece in pieces)
        {
            var key = (files.Key(piece.File), piece.Password);
            if (!opened.TryGetValue(key, out var pages))
            {
                if (Open(files, piece.File, piece.Password, losses, out problem, size => (read += size) <= MostBytes) is not { } found) return new(false, problem);
                opened[key] = pages = found;
            }
            if (piece.Turn % 90 != 0 || Math.Abs(piece.Turn) > 270) return new(false, $"Pages are turned by 90, 180 or 270 degrees, not by {piece.Turn}.");
            if (Pick(piece.Pages, pages.Count) is not { } picked) return new(false, $"'{piece.Pages}' does not say which pages of '{piece.File}' are wanted. It has {pages.Count}, and they are written as in 1-3,7,9-. One file may give up to 100,000.");
            starts.Add(all.Count);
            foreach (var index in picked) all.Add(piece.Turn == 0 ? pages[index] : pages[index].Turned(piece.Turn));
            if (all.Count > 100_000) return new(false, "That would be more than 100,000 pages.");
        }
        PdfPages made = [.. all];
        PdfPages? over = null, under = null;
        if (settings.TryGetValue("stamp", out var stamp) && (over = Open(files, stamp, null, losses, out problem)) is null) return new(false, problem);
        if (settings.TryGetValue("letterhead", out var paper) && (under = Open(files, paper, null, losses, out problem)) is null) return new(false, problem);
        if (over is not null || under is not null) made = made.With(over, under);
        if (isBundle) return Bundle([.. pieces.Select((piece, i) => new Enclosure(piece.Name ?? Path.GetFileNameWithoutExtension(piece.File), made[starts[i]..(i + 1 < starts.Count ? starts[i + 1] : made.Count)]))]);
        switch (made.ToPdf(new() { Title = settings.GetValueOrDefault("title") }))
        {
            case PagesResult.Done done:
                if (files.Write(output, done.Bytes, replace) is { } wrong) return new(false, wrong);
                var said = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{output}: {Count(done.Pages)}, {done.Bytes.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes.");
                foreach (var loss in losses.Concat(done.Lost.Select(About))) said.Append("\n- ").Append(loss);
                return new(true, said.ToString());
            case PagesResult.Rejected rejected: return new(false, rejected.Message);
            default: return new(false, "The file cannot be written.");
        }

        Outcome Bundle(IReadOnlyList<Enclosure> enclosures)
        {
            var isPolish = settings.TryGetValue("language", out var language) && language is "pl" or "pl-PL";
            if (language is not (null or "en" or "en-GB" or "en-US") && !isPolish) return new(false, $"A bundle has its words in en or pl, not in '{language}'.");
            var bundle = new Bundle
            {
                Font = Liberation.Sans, Fallback = [Noto.Emoji], Replacement = new('▪'), Enclosures = enclosures, Title = settings.GetValueOrDefault("title"), Language = language ?? "en",
                Words = isPolish ? BundleWords.Polish : new(), MaxBytes = limit > 0 ? (long)(limit * 1_000_000) : null, // offices count a million bytes or a little more
            };
            var result = bundle.ToPdf();
            if (result is not BundleResult.Done done) return new(false, ((BundleResult.Rejected)result).Message);
            string Name(int part) => done.Parts.Count == 1 ? output : FormattableString.Invariant($"{output[..^4]}-{part + 1}{output[^4..]}");
            for (var i = 0; i < done.Parts.Count; i++) if (files.Refuses(Name(i), replace) is { } refusal) return new(false, refusal); // all of them or none
            for (var i = 0; i < done.Parts.Count; i++) if (files.Write(Name(i), done.Parts[i].Bytes, replace) is { } wrong) return new(false, wrong);
            var said = new StringBuilder().AppendJoin('\n', done.Parts.Select((part, i) => FormattableString.Invariant($"{Name(i)}: {Count(part.Pages)}, {part.Bytes.Length:N0} bytes.{(part.TooLarge ? " This is one page that alone is larger than was asked for." : "")}")));
            foreach (var one in done.Entries.Take(100)) said.Append(CultureInfo.InvariantCulture, $"\n- {one.Number}. {one.Name}: {(one.FirstPage == one.LastPage ? $"page {one.FirstPage}" : $"pages {one.FirstPage}-{one.LastPage}")}");
            foreach (var loss in losses.Concat(done.Lost.OrderBy(one => one.Key).SelectMany(one => one.Value.Select(loss => (Loss: loss, one.Key))).GroupBy(one => one.Loss, one => one.Key).Select(one => $"{(one.Count() == enclosures.Count ? "All enclosures" : $"Enclosures {string.Join(", ", one)}")}: {About(one.Key)}"))) said.Append("\n- ").Append(loss);
            return new(true, said.ToString());
        }
    }

    /// <summary>What a file is: how many pages of which size, and what is special about it.</summary>
    public static Outcome Describe(Files files, string name, string? password)
    {
        if (files.Read(name, out var problem) is not { } bytes) return new(false, problem);
        switch (PdfPages.Open(bytes, new() { Password = password }))
        {
            case OpenResult.Opened { Pages: var pages } opened:
                var said = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{name}: {Count(pages.Count)}, {bytes.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes.");
                var from = 0;
                for (int i = 1, kinds = 0; i <= pages.Count; i++)
                {
                    if (i < pages.Count && Same(pages[i].Size, pages[from].Size)) continue;
                    if (++kinds > 20)
                    {
                        said.Append("\n- and more sizes");
                        break;
                    }
                    var size = pages[from].Size;
                    said.Append(CultureInfo.InvariantCulture, $"\n- {(i - from == 1 ? $"page {from + 1}" : $"pages {from + 1}-{i}")}: {size.Width / 72 * 25.4:0} × {size.Height / 72 * 25.4:0} mm{Paper(size)}");
                    from = i;
                }
                if (opened.Encrypted) said.Append("\n- It is locked with a password, perhaps an empty one.");
                if (opened.Restricted) said.Append("\n- ").Append(Asked);
                if (opened.Repaired) said.Append("\n- ").Append(Damaged);
                return new(true, said.ToString());
            case OpenResult.Rejected rejected: return new(false, $"'{name}' cannot be opened: {rejected.Message}");
            default: return new(false, $"'{name}' cannot be opened.");
        }
    }

    private const string Asked = "Its author asked those without the password of the owner not to change it or take it apart.", Damaged = "It is damaged. What could be found is there, but something may be missing.";

    /// <summary>Opens a file, and adds what should be known about it.</summary>
    public static PdfPages? Open(Files files, string name, string? password, List<string> losses, out string problem, Func<long, bool>? fits = null)
    {
        if (files.Read(name, out problem) is not { } bytes) return null;
        if (fits?.Invoke(bytes.Length) == false)
        {
            problem = "The files take more than 512 MB together.";
            return null;
        }
        var result = PdfPages.Open(bytes, new() { Password = password });
        if (result is OpenResult.Opened opened)
        {
            if (opened.Repaired) losses.Add($"'{name}': {Damaged}");
            if (opened.Restricted) losses.Add($"'{name}': {Asked}");
            return opened.Pages;
        }
        problem = $"'{name}' cannot be opened: {(result as OpenResult.Rejected)?.Message}";
        return null;
    }

    /// <summary>Which pages are wanted, counted from 0. A range may go backwards, and a page may come twice.</summary>
    internal static List<int>? Pick(string? pages, int count)
    {
        if (string.IsNullOrWhiteSpace(pages)) return [.. Enumerable.Range(0, count)];
        var picked = new List<int>();
        foreach (var part in pages.Split(','))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || Number(ends[0], 1) is not { } first || (ends.Length == 1 ? first : Number(ends[1], count)) is not { } last || ends is [""] or ["", ""]) return null;
            if (picked.Count + Math.Abs(last - first) >= 100_000) return null;
            for (var page = first; ; page += Math.Sign(last - first))
            {
                picked.Add(page - 1);
                if (page == last) break;
            }
        }
        return picked;

        int? Number(string text, int missing) => text.Length == 0 ? missing : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= count ? number : null;
    }

    private static string Count(int pages) => pages == 1 ? "1 page" : FormattableString.Invariant($"{pages} pages");

    private static bool Same(PageSize one, PageSize other) => Math.Abs(one.Width - other.Width) < 1 && Math.Abs(one.Height - other.Height) < 1;

    private static string Paper(PageSize size)
    {
        foreach (var (name, setup) in new[] { ("A4", PageSetup.A4), ("A5", PageSetup.A5), ("Letter", PageSetup.Letter) })
            if (Same(size, new(setup.Width, setup.Height))) return $" ({name})";
            else if (Same(size, new(setup.Height, setup.Width))) return $" ({name}, on its side)";
        return "";
    }

    public static string About(PagesLoss loss) => loss switch
    {
        PagesLoss.Signatures => "A signature is still to be seen, but proves nothing any more.",
        PagesLoss.Fields => "Fields to fill in became part of the page, with what stood in them.",
        PagesLoss.UnseenFields => "The file did not say how some fields look, so they are not on the page.",
        PagesLoss.UnseenNotes => "The file did not say how some notes look, so they are not on the page.",
        PagesLoss.Attachments => "Files that were attached did not come along.",
        PagesLoss.Structure => "The file can no longer be read aloud: what is a heading or a table did not come along.",
        PagesLoss.Standard => "The file no longer claims to follow PDF/A or another standard.",
        PagesLoss.Actions => "Scripts did not come along.",
        PagesLoss.Links => "Links to pages that are not in the new file do nothing.",
        PagesLoss.Bookmarks => "Bookmarks to pages that are not in the new file did not come along.",
        _ => $"This did not come along: {loss}.",
    };
}
