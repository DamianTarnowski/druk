namespace Druk.Pages;

/// <summary>What the contents of one part of a <see cref="Bundle"/> have to say. All parts list all enclosures.</summary>
public sealed record BundleContents
{
    private const double Side = 14, Edge = 12; // from the label to the edge of the paper

    internal BundleContents(Bundle bundle, IReadOnlyList<BundleEntry> entries, int part, int parts, int pages) => (Bundle, Entries, Part, Parts, Pages) = (bundle, entries, part, parts, pages);

    private Bundle Bundle { get; }

    /// <summary>All enclosures of the bundle.</summary>
    public IReadOnlyList<BundleEntry> Entries { get; }

    /// <summary>Which part this is, from 1.</summary>
    public int Part { get; }

    /// <summary>How many parts there are.</summary>
    public int Parts { get; }

    /// <summary>How many pages the bundle has, with the contents of the first part.</summary>
    public int Pages { get; }

    /// <summary>The contents as they look unless you say otherwise. Change them as any other document: <c>contents.ToDocument() with { Body = [ … ] }</c>.</summary>
    public Document ToDocument()
    {
        var (words, grey, line) = (Bundle.Words, Colour.Grey(110), new Line(0.5, Colour.Grey(205)));
        var several = Parts > 1;
        var page = new PageSetup { Margins = new(Units.Mm(22), Units.Mm(20)) };
        var number = Label("", new PageNumber());
        return new()
        {
            Font = Bundle.Font,
            Fallback = Bundle.Fallback,
            Title = Bundle.Title,
            Language = Bundle.Language,
            Gap = 4,
            // Its pages are numbered where the stamps are on all others.
            Page = page with { Background = Bundle.StampAtFoot ? new Row(new RowItem(new Spacer(page.Height - Edge), 1), number) { Align = VerticalAlign.Bottom } : new Column(new Spacer(Edge), number) },
            Body =
            [
                new Heading(1, string.IsNullOrWhiteSpace(Bundle.Title) ? words.Contents ?? "" : Bundle.Title) { Bookmark = false },
                .. several ? [new Paragraph(words.PartOf(Part, Parts)) { Style = new() { Colour = grey } }] : Array.Empty<Block>(),
                new Table([new(Width.Auto, Align.Right), Width.Share(), .. several ? [new(Width.Auto, Align.Right)] : Array.Empty<TableColumn>(), new(Width.Auto, Align.Right)])
                {
                    SpaceBefore = 10,
                    Padding = new(6, 4.5),
                    Header = [Row(words.Number, words.Name, words.Part, words.Pages)],
                    HeaderStyle = new() { Size = 8.5, Colour = grey },
                    HeaderLine = new(0.8, Colour.Grey(90)),
                    RowLine = line,
                    BottomLine = line,
                    Rows = [.. Entries.Select(entry => Row($"{entry.Number}", Lead(entry, entry.Name), Range(entry.FirstPart, entry.LastPart), Lead(entry, Range(entry.FirstPage, entry.LastPage))) with { Style = entry.Address is null ? new() { Colour = grey } : null })], // what is in this file is black
                },
            ],
        };

        TableRow Row(Cell number, Cell name, Cell part, Cell pages) => new([number, name, .. several ? [part] : Array.Empty<Cell>(), pages]);
        static string Range(int first, int last) => first == last ? $"{first}" : $"{first}–{last}";
        static Paragraph Lead(BundleEntry entry, string text) => entry.Address is { } address && text.Length > 0 ? new(new Link(address, text)) : new(text);
    }

    /// <summary>A small label at the right edge, with a number set apart from the words. It covers what is under it: anything that lets it show through would make some programs mix the colours of the whole page in another way.</summary>
    internal static Block Label(string words, Inline number)
    {
        var line = new Line(0.5, Colour.Grey(140));
        Block last = new Paragraph(number) { Style = TextStyle.Strong };
        var inside = words.Length == 0 ? last : new Row(new RowItem(words, Width.Auto), new RowItem(new Frame(last) { LeftBar = line, Padding = new(5, 0, 0, 0) }, Width.Auto)) { Gap = 5 };
        var label = new Frame(inside) { Padding = new(5, 2.5), CornerRadius = 2.5, Background = Colour.White, Border = line, Style = new() { Size = 8.5 } };
        return new Row(new RowItem(new Spacer(0), Width.Share()), new RowItem(label, Width.Auto), new RowItem(new Spacer(0), Side)) { Gap = 0 };
    }

    internal static PageSetup Paper(double width, double height, Block stamp, bool atFoot) => new()
    {
        Width = width,
        Height = height,
        Margins = new(0, Edge),
        Gap = 0,
        Header = atFoot ? null : stamp,
        Footer = atFoot ? stamp : null,
    };
}
