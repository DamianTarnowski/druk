using System.Globalization;
using System.Text;
using Druk.Fonts;
using Druk.Pages;

namespace Druk.Tool;

/// <summary>Makes a document of a text in Markdown.</summary>
internal sealed class Report
{
    private readonly Files _files;
    private readonly Files _pictures;
    private readonly IReadOnlyDictionary<string, string> _settings;
    private readonly List<string> _losses = [];
    private readonly Dictionary<string, object?> _known = []; // pictures by their addresses
    private readonly HashSet<string> _small = [];
    private readonly Colour _accent;
    private readonly string _language;
    private long _read;

    private Report(Files files, Files pictures, IReadOnlyDictionary<string, string> settings)
    {
        (_files, _pictures, _settings) = (files, pictures, settings);
        _language = Said("language") ?? "en";
        _accent = Said("accent") is { } accent ? Hex(accent) : Colour.Hex("#1B4B80");
    }

    /// <summary>Reads the text, lays it out and writes the file.</summary>
    /// <param name="files">Where files are.</param>
    /// <param name="pictures">Where the pictures of the text are.</param>
    /// <param name="markdown">The text.</param>
    /// <param name="output">The file to write. How it ends says what it is.</param>
    /// <param name="settings">What was said, by the names of <see cref="Setting.OfDocuments"/>.</param>
    /// <param name="replace">Whether a file of that name may be replaced.</param>
    /// <param name="look">Which pages to show besides, as pictures. Then there may be no file at all.</param>
    public static Outcome Make(Files files, Files pictures, string markdown, string? output, IReadOnlyDictionary<string, string> settings, bool replace, string? look = null)
    {
        try
        {
            return new Report(files, pictures, settings).Make(markdown, output, replace, look);
        }
        catch (WrongException wrong)
        {
            return new(false, wrong.Message);
        }
    }

    private Outcome Make(string markdown, string? output, bool replace, string? look)
    {
        var kind = Path.GetExtension(output)?.ToLowerInvariant();
        if (kind is not (null or ".pdf" or ".docx" or ".png")) throw new WrongException($"The name of the new file must end with .pdf, .docx or .png, and '{output}' does not.");
        if (output is not null && _files.Refuses(output, replace) is { } refusal) throw new WrongException(refusal);
        if (look is not null && Joining.Pick(look, MostPages) is null) throw new WrongException($"'{look}' does not say which pages to look at. They are written like 1-3,7.");
        var document = Document(markdown);
        var said = new StringBuilder();
        IReadOnlyList<DocumentChange>? changes = null;
        if (Said("since") is { } since)
        {
            if (_files.Read(since, out var missing) is not { } bytes) throw new WrongException(missing);
            var older = new Report(_files, _files.Beside(since), _settings).Document(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            (document, changes) = document.ChangesSince(older, Said("author"));
        }
        if (kind == ".png") Pictures(document, output!, replace, said);
        else if (output is not null)
        {
            var (bytes, about) = kind == ".pdf" ? Pdf(document) : Docx(document);
            if (_files.Write(output, bytes, replace) is { } problem) throw new WrongException(problem);
            said.Append(CultureInfo.InvariantCulture, $"{output}: {about}{bytes.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes.");
        }
        IReadOnlyList<byte[]> shown = look is null ? [] : Look(document, look, kind, said);
        if (changes is { Count: 0 }) said.Append(CultureInfo.InvariantCulture, $"\nNothing has changed since '{Said("since")}'.");
        else if (changes is not null)
        {
            said.Append(CultureInfo.InvariantCulture, $"\nChanged since '{Said("since")}', {(changes.Count == 1 ? "1 place" : $"{changes.Count} places")}:");
            foreach (var change in changes.Take(40)) said.Append("\n- ").Append(change.Section is { } section ? Short(section) + ": " : "").Append(change.Before.Length == 0 ? "new: " + Short(change.After) : change.After.Length == 0 ? "gone: " + Short(change.Before) : $"{Short(change.Before)} -> {Short(change.After)}");
            if (changes.Count > 40) said.Append(CultureInfo.InvariantCulture, $"\n- and {changes.Count - 40} more");
        }
        foreach (var loss in _losses.Take(40)) said.Append("\n- ").Append(loss);
        if (_losses.Count > 40) said.Append(CultureInfo.InvariantCulture, $"\n- and {_losses.Count - 40} more");
        return new(true, said.ToString()) { Pictures = shown };

        static string Short(string text) => (text.Length > 120 ? text[..(char.IsHighSurrogate(text[118]) ? 118 : 119)] + "…" : text.Trim()).ReplaceLineEndings(" / ");
    }

    private const int MostPages = 10_000; // of a document, the same as the library allows

    /// <summary>Writes every page as a picture: <c>report.png</c>, or <c>report-1.png</c> and so on when there are more.</summary>
    private void Pictures(Document document, string output, bool replace, StringBuilder said)
    {
        const int Most = 200;
        if (Said("letterhead") is not null) throw new WrongException("Only PDF files can be drawn on a letterhead.");
        if (Is("archive")) throw new WrongException("Only PDF files can be made for archives.");
        var width = Said("width") is not { } wanted ? 1200 : int.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var pixels) && pixels is >= 100 and <= 4000 ? pixels : throw new WrongException("The width of the pictures is a number of pixels from 100 to 4000.");
        var pages = Drawn(document, new() { Width = width, MaxPages = Most, MaxPixels = long.MaxValue }).Pages;
        var name = output[..^4];
        string Name(PageImage page) => pages.Count == 1 ? output : FormattableString.Invariant($"{name}-{page.Number}{output[^4..]}");
        foreach (var page in pages) if (_files.Refuses(Name(page), replace) is { } refusal) throw new WrongException(refusal); // all of them or none
        foreach (var page in pages) if (_files.Write(Name(page), page.Png, replace) is { } problem) throw new WrongException(problem);
        said.Append(pages.Count == 1 ? output : $"{Name(pages[0])} to {Name(pages[^1])}").Append(CultureInfo.InvariantCulture, $": {(pages.Count == 1 ? "1 page" : $"{pages.Count} pages")}, {pages.Sum(page => (long)page.Png.Length).ToString("N0", CultureInfo.InvariantCulture)} bytes.");
    }

    /// <summary>Draws a few pages for a model to look at: as large as it can see, and no more of them than its memory takes without harm.</summary>
    private List<byte[]> Look(Document document, string look, string? kind, StringBuilder said)
    {
        const int Most = 4, Widest = 1000, Highest = 1500, MostBytes = 4_000_000;
        var paper = document.Page ?? new();
        var options = new ImageOptions { Dpi = 72 * Math.Min(Widest / paper.Width, Highest / paper.Height), MaxPages = MostPages };
        var wanted = Joining.Pick(look, MostPages)!.Distinct().Order().ToList();
        var (shown, numbers, count, tooLarge) = (new List<byte[]>(), new List<int>(), 0, false);
        for (var at = 0; at < wanted.Count && shown.Count < Most && !tooLarge;)
        {
            var next = 1; // pages that follow one another are drawn together
            while (at + next < wanted.Count && wanted[at + next] == wanted[at] + next && shown.Count + next < Most) next++;
            var drawn = Drawn(document, options with { Pages = wanted[at]..(wanted[at] + next) });
            count = drawn.TotalPages ?? 0;
            foreach (var page in drawn.Pages)
            {
                if (tooLarge = shown.Count > 0 && shown.Sum(one => (long)one.Length) + page.Png.Length > MostBytes) break;
                shown.Add(page.Png);
                numbers.Add(page.Number);
            }
            at += next;
            if (drawn.Pages.Count < next) break; // there are no more
        }
        if (said.Length > 0) said.Append('\n');
        if (shown.Count == 0)
        {
            said.Append(CultureInfo.InvariantCulture, $"There is nothing to look at: the document has {(count == 1 ? "1 page" : $"{count} pages")}.");
            return shown;
        }
        if (numbers.Count == 1) said.Append(CultureInfo.InvariantCulture, $"A picture of page {numbers[0]} of {count} follows.");
        else said.Append(CultureInfo.InvariantCulture, $"Pictures of pages {string.Join(", ", numbers)} of {count} follow.");
        if (wanted.Any(page => page < count && page > numbers[^1] - 1)) said.Append(CultureInfo.InvariantCulture, $" No more than {Most} are shown at once, and fewer when they are large; ask for the others by their numbers.");
        if (Said("letterhead") is not null) said.Append(" They are without the letterhead.");
        if (kind == ".docx") said.Append(" They show the document as a PDF file has it. Word may divide lines and pages in other places.");
        return shown;
    }

    private ImageResult.Done Drawn(Document document, ImageOptions options)
    {
        var result = document.ToImages(options with { Replacement = new(Mark(document)) });
        if (result is not ImageResult.Done done)
        {
            var rejected = (ImageResult.Rejected)result;
            throw new WrongException(string.Join('\n', rejected.Others.Prepend(rejected).Select(one => one.Where is null ? one.Message : $"{one.Message} ({one.Where})")));
        }
        Missing(done.Replaced);
        return done;
    }

    private (byte[], string) Pdf(Document document)
    {
        var archive = Is("archive");
        var options = new PdfOptions { Accessible = true, Standard = archive ? PdfStandard.PdfA2a : PdfStandard.Pdf17, Replacement = new(Mark(document)) };
        var result = document.ToPdf(options);
        if (result is PdfResult.Rejected { Reason: DocumentRejection.NotAccessible } missing && !archive)
        {
            _losses.Add("The file cannot be read aloud: " + missing.Message);
            result = document.ToPdf(options with { Accessible = false });
        }
        if (result is not PdfResult.Done done)
        {
            var rejected = (PdfResult.Rejected)result;
            throw new WrongException(string.Join('\n', rejected.Others.Prepend(rejected).Select(one => one.Where is null ? one.Message : $"{one.Message} ({one.Where})")));
        }
        Missing(done.Replaced);
        var bytes = done.Bytes;
        if (Said("letterhead") is { } letterhead)
        {
            if (archive) throw new WrongException("A file for archives cannot be drawn on a letterhead: what is in the letterhead may not be fit for archives.");
            var paper = Joining.Open(_files, letterhead, null, _losses, out var problem) ?? throw new WrongException(problem);
            var together = PdfPages.Open(bytes) is OpenResult.Opened { Pages: var pages } ? pages.With(under: paper).ToPdf(new() { Title = document.Title }) : null;
            if (together is not PagesResult.Done printed) throw new WrongException($"The letterhead '{letterhead}' cannot be drawn under the pages. {(together as PagesResult.Rejected)?.Message}".TrimEnd());
            bytes = printed.Bytes;
            _losses.AddRange(printed.Lost.Select(Joining.About));
        }
        return (bytes, done.Pages == 1 ? "1 page, " : FormattableString.Invariant($"{done.Pages} pages, "));
    }

    private (byte[], string) Docx(Document document)
    {
        if (Said("letterhead") is not null) throw new WrongException("Only PDF files can be drawn on a letterhead.");
        if (Is("archive")) throw new WrongException("Only PDF files can be made for archives.");
        switch (document.ToDocx(new() { TrackChanges = Said("since") is not null }))
        {
            case DocxResult.Rejected rejected: throw new WrongException(rejected.Where is null ? rejected.Message : $"{rejected.Message} ({rejected.Where})");
            case DocxResult.Done done:
                _losses.AddRange(done.Changes.Select(change => "Word shows this differently: " + change.Message));
                return (done.Bytes, "");
            default: throw new WrongException("The Word file cannot be written.");
        }
    }

    /// <summary>What is printed for characters that no font has. A small square looks better than a question mark.</summary>
    private static char Mark(Document document) => ReferenceEquals(document.Font, Liberation.Sans) || ReferenceEquals(document.Font, Liberation.Serif) ? '▪' : '?';

    private void Missing(IReadOnlyList<Rune> replaced)
    {
        if (replaced.Count == 0) return;
        var loss = $"No font has these characters, so a mark stands for them: {string.Join(' ', replaced.Take(30))}. A font for them can be given as the fallback.";
        if (!_losses.Contains(loss)) _losses.Add(loss); // the file and the pictures of it say the same
    }

    private Document Document(string markdown)
    {
        var size = Said("size") is not { } wanted ? 10.5 : double.TryParse(wanted, CultureInfo.InvariantCulture, out var points) && points is >= 6 and <= 20 ? points : throw new WrongException("The size of the text is a number from 6 to 20.");
        var font = Said("font") switch { null or "sans" or "Sans" => Liberation.Sans, "serif" or "Serif" => Liberation.Serif, "mono" or "Mono" => Liberation.Mono, var file => Family(file) };
        var paper = Said("page")?.ToLowerInvariant() switch { null or "a4" => PageSetup.A4, "a5" => PageSetup.A5, "letter" => PageSetup.Letter, var other => throw new WrongException($"There is no paper called '{other}'. It is a4, a5 or letter.") };
        if (Is("landscape")) paper = paper.Turned();
        var margin = Units.Mm(paper.Width < 450 ? 15 : 22);
        // One chart that cannot be drawn should not cost the whole document, so each is tried by itself.
        var figures = new Figures(_accent, _language, block => new Document { Font = font, Language = _language, Page = paper with { Margins = margin }, Body = [block] }.ToPdf() is PdfResult.Rejected rejected ? rejected.Message : null);
        var formulas = new FormulaOptions { Size = size, Words = font };
        var room = paper.Width - 2 * margin;
        InlineDrawing? Set(string source, bool alone, out string? problem)
        {
            var formula = formulas.Read(source, alone, out problem);
            if (formula is null || alone || formula.Drawing.CanvasWidth <= room * 0.6) return formula;
            // A line is not broken in a formula, and there may be less room than that of the whole page.
            _losses.Add($"The formula '{(source.Length > 60 ? source[..60] + "…" : source)}' is made smaller, because it is long for a line of text. Between $$ it has a line of its own.");
            return formula with { Drawing = formula.Drawing with { Width = room * 0.6 }, Depth = formula.Depth * room * 0.6 / formula.Drawing.CanvasWidth };
        }
        var look = new MarkdownLook
        {
            Code = new() { Font = Liberation.Mono, Size = size - 1.5, Colour = Colour.Grey(50) },
            Link = new() { Colour = _accent },
            Tasks = ("[  ]", "[x]"),
            Gap = 4,
            Table = table => table with { HeaderBackground = Pale(), HeaderLine = new(0.8, _accent), RowLine = new(0.4, Colour.Grey(215)) },
            Picture = Picture,
            InlinePicture = (address, description) => Small(address, description, size, room),
            Fenced = (language, code) => figures.Make(language, code, _losses),
            Formulas = Set,
        };
        var body = Markdown.Read(markdown, look, out var losses).ToList();
        _losses.InsertRange(0, losses);
        if (body.Count == 0) throw new WrongException("There is no text to print.");
        var first = body.FindIndex(block => block is Heading { Level: 1 });
        var title = Said("title") ?? (body.Find(block => block is Heading) is Heading heading ? Plain(heading.Content) : null) ?? "Document";
        var titled = first == 0 && body.Count(block => block is Heading { Level: 1 }) == 1; // the only heading of its level is that of the whole
        if (Is("contents"))
        {
            if (titled) body[0] = (Heading)body[0] with { Bookmark = false };
            body.Insert(titled ? 1 : 0, new Contents { Levels = titled ? 4 : 3 });
        }
        var small = new TextStyle { Size = 8.5, Colour = Colour.Grey(110) };
        var footer = new List<RowItem>();
        var foot = Said("footer");
        if (foot is not null) footer.Add(new(new Paragraph(foot), Width.Share()));
        if (!Is("unnumbered")) footer.Add(new(new Paragraph(new PageNumber(), " / ", new PageCount()) { Align = Align.Right }, foot is null ? Width.Share() : Width.Points(60)));
        return new()
        {
            Font = font,
            Fallback = Said("fallback") is { } fallback ? [new(Font(fallback)), Noto.Emoji] : [Noto.Emoji],
            Title = title,
            Author = Said("author"),
            Language = _language,
            Creator = "druk",
            Style = new() { Size = size, LineHeight = 1.12, Hyphenation = Is("justify") ? Hyphenations.For(_language) : null },
            Headings =
            [
                new() { Size = size * 2, Bold = true, Colour = _accent }, new() { Size = size * 1.45, Bold = true, Colour = _accent }, new() { Size = size * 1.2, Bold = true, Colour = _accent },
                new() { Size = size * 1.05, Bold = true }, new() { Bold = true }, new() { Bold = true, Colour = Colour.Grey(90) },
            ],
            HeadingSpaces = [new(size * 0.75), new(size * 0.75), new(size * 0.6), new(0)],
            HeadingNumbers = Is("numbered") ? titled ? [new(""), "{2}", "{2}.{3}", "{2}.{3}.{4}"] : ["{1}", "{1}.{2}", "{1}.{2}.{3}", "{1}.{2}.{3}.{4}"] : [],
            Gap = Math.Round(size * 0.75),
            Page = paper with
            {
                Margins = margin,
                Header = Said("header") is { } head ? new Paragraph(head) { Style = small } : null,
                Footer = footer.Count == 0 ? null : new Column(new Row([.. footer]) { Gap = 12 }) { Style = small },
                Watermark = Said("watermark") is { } mark ? new(mark) : null,
            },
            Body = Is("justify") ? [.. body.Select(block => block is Paragraph paragraph ? paragraph with { Align = Align.Justify } : block)] : body,
        };
    }

    /// <summary>A picture in the middle of a line, no larger than a line can bear, also one in a table.</summary>
    private Inline Small(string address, string description, double size, double room)
    {
        var described = description.Length > 0 ? description : null;
        var picture = Known(address);
        var (width, height) = picture switch { Drawing drawing => (drawing.CanvasWidth, drawing.CanvasHeight), Picture one => (one.Width * 0.75, one.Height * 0.75), _ => (1, 1) };
        var scale = Math.Min(1, Math.Min(room / 8 / width, size * 2.5 / height));
        if (scale < 0.5 && _small.Add(address)) _losses.Add($"The picture '{address}' is made much smaller, because it stands in a line of text. In a paragraph of its own it is larger.");
        var (wide, depth) = (Math.Max(0.5, width * scale), height * scale > size ? size * 0.25 : 0);
        return picture switch
        {
            Drawing drawing => new InlineDrawing(drawing with { Width = wide, Height = null, Description = described }, depth),
            Picture one => new InlineImage(one, depth) { Width = wide, Description = described },
            _ => new Text(description.Length > 0 ? description : address, TextStyle.Emphasis),
        };
    }

    private object? Known(string address)
    {
        if (!_known.TryGetValue(address, out var picture)) _known[address] = picture = Load(address);
        return picture;
    }

    private Block? Picture(string address, string description)
    {
        var described = description.Length > 0 ? description : null;
        var picture = Known(address);
        return picture switch
        {
            Drawing drawing => drawing with { Description = described },
            Picture one => new Image(one) { Description = described },
            _ => new Paragraph(new Text(description.Length > 0 ? description : address, TextStyle.Emphasis)),
        };
    }

    /// <summary>A picture beside the text. One is read once, however often it stands there.</summary>
    private object? Load(string address)
    {
        var name = Uri.UnescapeDataString(address);
        // Two slashes in front are another computer on Windows, and asking it for a file tells it who is asking.
        if (name.Contains("://", StringComparison.Ordinal) || name is ['/' or '\\', '/' or '\\', ..] || name.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            _losses.Add($"Pictures are read only from files beside the text, so of '{(address.Length > 80 ? address[..80] + "…" : address)}' there is only its description.");
            return null;
        }
        if (_pictures.Read(name, out var problem) is not { } bytes)
        {
            _losses.Add(problem);
            return null;
        }
        if ((_read += bytes.Length) > Joining.MostBytes) throw new WrongException("The pictures take more than 512 MB together.");
        if (Path.GetExtension(name.TrimEnd()).Equals(".svg", StringComparison.OrdinalIgnoreCase))
        {
            if (Drawing.TryLoadSvg(bytes, out var drawing, out problem)) return drawing;
        }
        else if (Druk.Picture.TryLoad(bytes, out var picture, out problem)) return picture;
        _losses.Add($"The picture '{address}' cannot be read: {problem}");
        return null;
    }

    /// <summary>A typeface from a file with several fonts, such as <c>Helvetica.ttc</c>, or <c>Helvetica.ttc#Helvetica-Light</c> to begin with that one.</summary>
    private FontFamily? Collected(string file)
    {
        // The name may have the same sign in it, where two fonts of the file are called the same.
        var mark = Math.Max(file.LastIndexOf(".ttc#", StringComparison.OrdinalIgnoreCase), file.LastIndexOf(".otc#", StringComparison.OrdinalIgnoreCase)) + 4;
        var (place, wanted) = mark > 4 ? (file[..mark], file[(mark + 1)..]) : (file, null);
        if (!place.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase) && !place.EndsWith(".otc", StringComparison.OrdinalIgnoreCase)) return null;
        var bytes = _files.Read(place, out var problem) ?? throw new WrongException(problem);
        var names = Druk.Font.NamesIn(bytes);
        var fonts = new Dictionary<string, Font>();
        var regular = wanted is null ? names.Select(One).FirstOrDefault(font => font is { IsBold: false, IsItalic: false }) ?? names.Select(One).FirstOrDefault(font => font is not null) : One(wanted);
        if (regular is null) throw new WrongException($"The font '{file}' cannot be used: {problem ?? "there is none in the file."}");
        var kin = names.Where(name => Before(name) == Before(regular.Name)).ToList();
        var (bold, italic, both) = (Kind(true, false), Kind(false, true), Kind(true, true));
        return Complete(file, regular, bold, italic, both);

        Font? One(string name) => fonts.TryGetValue(name, out var known) ? known : Druk.Font.TryLoad(bytes, name, out var font, out problem) ? fonts[name] = font : null;

        Font? Kind(bool heavy, bool slanted) => kin.Select(One).FirstOrDefault(font => font is not null && font.IsBold == heavy && font.IsItalic == slanted);

        static string Before(string name) => name.Split('-', '#')[0];
    }

    private FontFamily Family(string file)
    {
        if (Collected(file) is { } several) return several;
        var regular = Font(file);
        var varies = regular.Axes.Any(axis => axis.Tag == "wght");
        Font? Beside(string kind)
        {
            var (above, own) = (Path.GetDirectoryName(file) ?? "", Path.GetFileName(file));
            // Name-Regular.ttf and Name-Italic.ttf, or Name[wght].ttf and Name-Italic[wght].ttf
            var cut = varies ? own.IndexOf('[') is > 0 and var bracket ? bracket : own.LastIndexOf('.') : own.LastIndexOf("-Regular", StringComparison.OrdinalIgnoreCase);
            if (cut < 0) return null;
            var name = Path.Combine(above, $"{own[..cut]}-{kind}{own[(varies ? cut : cut + "-Regular".Length)..]}");
            if (_files.Read(name, out _) is not { } bytes) return null;
            if (Druk.Font.TryLoad(bytes, out var font, out var problem)) return font;
            _losses.Add($"The font '{name}' cannot be used: {problem}");
            return null;
        }
        Font? bold, italic, both;
        if (varies)
        {
            var slanted = Beside("Italic");
            (regular, bold, italic, both) = (Weight(regular, 400), Weight(regular, 700), slanted is null ? null : Weight(slanted, 400), slanted is null ? null : Weight(slanted, 700));
        }
        else (bold, italic, both) = (Beside("Bold"), Beside("Italic"), Beside("BoldItalic"));
        return Complete(file, regular, bold, italic, both);

        Font Weight(Font font, double weight)
        {
            var axis = font.Axes.FirstOrDefault(axis => axis.Tag == "wght");
            try
            {
                return axis is null ? font : font.At(("wght", Math.Clamp(weight, axis.Least, axis.Most)));
            }
            catch (InvalidDataException damage)
            {
                throw new WrongException($"The font '{file}' cannot be used: {damage.Message}");
            }
        }
    }

    private FontFamily Complete(string file, Font regular, Font? bold, Font? italic, Font? both)
    {
        var missing = new[] { (bold, "bold"), (italic, "italic"), (both, "bold italic") }.Where(one => one.Item1 is null).Select(one => one.Item2).ToList();
        if (missing.Count > 0) _losses.Add($"Beside the font '{file}' there is no {string.Join(" and no ", missing)} one, so such text looks like the rest.");
        return new(regular) { Bold = bold ?? regular, Italic = italic ?? regular, BoldItalic = both ?? bold ?? italic ?? regular };
    }

    private Font Font(string file)
    {
        var bytes = _files.Read(file, out var problem) ?? throw new WrongException(problem);
        return Druk.Font.TryLoad(bytes, out var font, out problem!) ? font : throw new WrongException($"The font '{file}' cannot be used: {problem}");
    }

    private Colour Pale() => new(Mix(_accent.Red), Mix(_accent.Green), Mix(_accent.Blue));

    private static byte Mix(byte part) => (byte)(255 - (255 - part) * 0.1);

    internal static Colour Hex(string text)
    {
        var digits = text.StartsWith('#') ? text[1..] : text;
        return digits.Length == 6 && !digits.AsSpan().ContainsAnyExcept("0123456789abcdefABCDEF") ? Colour.Hex("#" + digits) : throw new WrongException($"'{text}' is not a colour. A colour looks like #1B5FAA.");
    }

    private static string? Plain(IReadOnlyList<Inline> content)
    {
        var text = string.Concat(content.Select(inline => inline switch { Text words => words.Value, Link link => Plain(link.Content), InlineDrawing shown => shown.Drawing.Description, _ => "" })).Trim();
        return text.Length == 0 ? null : text;
    }

    private string? Said(string name) => _settings.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    private bool Is(string name) => _settings.ContainsKey(name);
}

/// <summary>Something that was asked for cannot be. Its message is for whoever asked.</summary>
internal sealed class WrongException(string message) : Exception(message);
