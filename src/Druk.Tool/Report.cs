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
    private readonly Colour _accent;
    private readonly string _language;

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
    public static Outcome Make(Files files, Files pictures, string markdown, string output, IReadOnlyDictionary<string, string> settings, bool replace)
    {
        try
        {
            return new Report(files, pictures, settings).Make(markdown, output, replace);
        }
        catch (WrongException wrong)
        {
            return new(false, wrong.Message);
        }
    }

    private Outcome Make(string markdown, string output, bool replace)
    {
        var kind = Path.GetExtension(output).ToLowerInvariant();
        if (kind is not (".pdf" or ".docx")) throw new WrongException($"The name of the new file must end with .pdf or .docx, and '{output}' does not.");
        var document = Document(markdown.Replace("\uFE0F", "")); // which only says that the character before it is in colour
        var (bytes, about) = kind == ".pdf" ? Pdf(document) : Docx(document);
        if (_files.Write(output, bytes, replace) is { } problem) throw new WrongException(problem);
        var said = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{output}: {about}{bytes.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes.");
        foreach (var loss in _losses.Take(40)) said.Append("\n- ").Append(loss);
        if (_losses.Count > 40) said.Append(CultureInfo.InvariantCulture, $"\n- and {_losses.Count - 40} more");
        return new(true, said.ToString());
    }

    private (byte[], string) Pdf(Document document)
    {
        var archive = Is("archive");
        var options = new PdfOptions { Accessible = true, Standard = archive ? PdfStandard.PdfA2a : PdfStandard.Pdf17, Replacement = new(Mark(document)) };
        var result = document.ToPdf(options);
        if (result is PdfResult.Rejected { Reason: PdfRejection.NotAccessible } missing && !archive)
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
            var paper = Joining.Open(_files, letterhead, null, out var problem) ?? throw new WrongException(problem);
            if (PdfPages.Open(bytes) is not OpenResult.Opened { Pages: var pages } || pages.With(under: paper).ToPdf(new() { Title = document.Title }) is not PagesResult.Done printed) throw new WrongException($"The letterhead '{letterhead}' cannot be drawn under the pages.");
            bytes = printed.Bytes;
            _losses.AddRange(printed.Lost.Select(Joining.About));
        }
        return (bytes, done.Pages == 1 ? "1 page, " : FormattableString.Invariant($"{done.Pages} pages, "));
    }

    private (byte[], string) Docx(Document document)
    {
        if (Said("letterhead") is not null) throw new WrongException("Only PDF files can be drawn on a letterhead.");
        if (Is("archive")) throw new WrongException("Only PDF files can be made for archives.");
        switch (document.ToDocx())
        {
            case DocxResult.Rejected rejected: throw new WrongException(rejected.Where is null ? rejected.Message : $"{rejected.Message} ({rejected.Where})");
            case DocxResult.Done done:
                _losses.AddRange(done.Changes.Select(change => "Word shows this differently: " + change.Message));
                return (done.Bytes, "");
            default: throw new WrongException("The Word file cannot be written.");
        }
    }

    /// <summary>What is printed for characters that no font has. Models like pictures of ticks and rockets, and a small square looks better than a question mark.</summary>
    private static char Mark(Document document) => ReferenceEquals(document.Font, Liberation.Sans) || ReferenceEquals(document.Font, Liberation.Serif) ? '▪' : '?';

    private void Missing(IReadOnlyList<Rune> replaced)
    {
        if (replaced.Count > 0) _losses.Add($"No font has these characters, so a mark stands for them: {string.Join(' ', replaced.Take(30))}. A font for them can be given as the fallback.");
    }

    private Document Document(string markdown)
    {
        var size = Said("size") is not { } wanted ? 10.5 : double.TryParse(wanted, CultureInfo.InvariantCulture, out var points) && points is >= 6 and <= 20 ? points : throw new WrongException("The size of the text is a number from 6 to 20.");
        var font = Said("font") switch { null or "sans" => Liberation.Sans, "serif" => Liberation.Serif, "mono" => Liberation.Mono, var file => Family(file) };
        var figures = new Figures(_accent, _language);
        var look = new MarkdownLook
        {
            Code = new() { Font = Liberation.Mono, Size = size - 1.5, Colour = Colour.Grey(50) },
            Link = new() { Colour = _accent },
            Tasks = ("[  ]", "[x]"),
            Gap = 4,
            Table = table => table with { HeaderBackground = Pale(), HeaderLine = new(0.8, _accent), RowLine = new(0.4, Colour.Grey(215)) },
            Picture = Picture,
            Fenced = (language, code) => figures.Make(language, code, _losses),
        };
        var body = Markdown.Read(markdown, look, out var losses).ToList();
        _losses.InsertRange(0, losses);
        if (body.Count == 0) throw new WrongException("There is no text to print.");
        var first = body.FindIndex(block => block is Heading { Level: 1 });
        var title = Said("title") ?? (body.Find(block => block is Heading) is Heading heading ? Plain(heading.Content) : null) ?? "Document";
        var titled = first == 0 && body.Count(block => block is Heading { Level: 1 }) == 1; // the only heading of its level is that of the whole
        for (var i = body.Count - 1; i > 0; i--) if (body[i] is Heading { Level: < 4 }) body.Insert(i, new Spacer(size * 0.5));
        if (Is("contents"))
        {
            if (titled) body[0] = (Heading)body[0] with { Bookmark = false };
            body.Insert(titled ? 1 : 0, new Contents { Levels = 3 });
        }
        var small = new TextStyle { Size = 8.5, Colour = Colour.Grey(110) };
        var paper = Said("page") switch { null or "a4" => PageSetup.A4, "a5" => PageSetup.A5, "letter" => PageSetup.Letter, var other => throw new WrongException($"There is no paper called '{other}'. It is a4, a5 or letter.") };
        if (Is("landscape")) paper = paper.Turned();
        var margin = Units.Mm(paper.Width < 450 ? 15 : 22);
        var footer = new List<RowItem>();
        var foot = Said("footer");
        if (foot is not null) footer.Add(new(new Paragraph(foot), Width.Share()));
        if (!Is("unnumbered")) footer.Add(new(new Paragraph(new PageNumber(), " / ", new PageCount()) { Align = Align.Right }, foot is null ? Width.Share() : Width.Points(60)));
        return new()
        {
            Font = font,
            Fallback = Said("fallback") is { } fallback ? [new(Font(fallback))] : [],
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

    private Block? Picture(string address, string description)
    {
        if (address.Contains("://", StringComparison.Ordinal))
        {
            _losses.Add($"Pictures are not fetched from a network, so of '{address}' there is only its description.");
            return new Paragraph(new Text(description.Length > 0 ? description : address, TextStyle.Emphasis));
        }
        var bytes = _pictures.Read(Uri.UnescapeDataString(address), out var problem);
        if (bytes is null)
        {
            _losses.Add(problem);
            return null;
        }
        var described = description.Length > 0 ? description : null;
        if (Path.GetExtension(address).Equals(".svg", StringComparison.OrdinalIgnoreCase))
        {
            if (Drawing.TryLoadSvg(bytes, out var drawing, out problem)) return drawing with { Description = described };
        }
        else if (Druk.Picture.TryLoad(bytes, out var picture, out problem)) return new Image(picture) { Description = described };
        _losses.Add($"The picture '{address}' cannot be read: {problem}");
        return null;
    }

    private FontFamily Family(string file)
    {
        var regular = Font(file);
        Font? Beside(string kind)
        {
            var name = file.Replace("-Regular", "-" + kind, StringComparison.OrdinalIgnoreCase);
            return name == file || _files.Read(name, out _) is not { } bytes || !Druk.Font.TryLoad(bytes, out var font, out _) ? null : font;
        }
        var (bold, italic, both) = (Beside("Bold"), Beside("Italic"), Beside("BoldItalic"));
        if (bold is null || italic is null) _losses.Add($"Beside the font '{file}' there is no {(bold is null ? italic is null ? "bold or italic" : "bold" : "italic")} one, so such text looks like the rest.");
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
        var digits = text.AsSpan().TrimStart('#');
        return digits.Length == 6 && !digits.ContainsAnyExcept("0123456789abcdefABCDEF") ? Colour.Hex(text) : throw new WrongException($"'{text}' is not a colour. A colour looks like #1B5FAA.");
    }

    private static string? Plain(IReadOnlyList<Inline> content)
    {
        var text = string.Concat(content.Select(inline => inline switch { Text words => words.Value, Link link => Plain(link.Content), _ => "" })).Trim();
        return text.Length == 0 ? null : text;
    }

    private string? Said(string name) => _settings.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    private bool Is(string name) => _settings.ContainsKey(name);
}

/// <summary>Something that was asked for cannot be. Its message is for whoever asked.</summary>
internal sealed class WrongException(string message) : Exception(message);
