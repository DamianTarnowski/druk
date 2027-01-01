namespace Druk;

/// <summary>
/// A document: what it says and how it looks. The same document gives the same bytes on every machine, because nothing in the file comes from a clock, a
/// random number or the fonts of the system. It is a plain value: lists are copied when they are set, and two documents that say the same are equal, with fonts
/// and pictures counted as the same when they are one object. Equality does not ask whether a <see cref="Footnote"/> in two places is one note or two.
/// </summary>
public sealed record Document
{
    private readonly Moment? _created;

    /// <summary>The typeface of everything that does not name another.</summary>
    public required FontFamily Font { get; init; }

    /// <summary>What the document says, from the top.</summary>
    public required IReadOnlyList<Block> Body { get; init => field = Fixed<Block>.Of(value); }

    /// <summary>
    /// Typefaces to look in, in this order, for characters the chosen one does not have. One without a bold or an italic font shows such characters in its
    /// upright one.
    /// </summary>
    public IReadOnlyList<FontFamily> Fallback { get; init => field = Fixed<FontFamily>.Of(value); } = Fixed<FontFamily>.Empty;

    /// <summary>The look of text that says nothing itself. Size 10, black and line height 1.15 unless set.</summary>
    public TextStyle Style { get; init; } = new();

    /// <summary>The look of headings, level 1 first. Levels without an entry use the last one.</summary>
    public IReadOnlyList<TextStyle> Headings { get; init => field = Fixed<TextStyle>.Of(value); } = Fixed<TextStyle>.Of([new() { Size = 18, Bold = true }, new() { Size = 14, Bold = true }, new() { Size = 11.5, Bold = true }]);

    /// <summary>
    /// The room above and below headings, level 1 first, on top of <see cref="Gap"/>. Levels without an entry use the last one. A heading whose own
    /// <see cref="Block.SpaceBefore"/> or <see cref="Block.SpaceAfter"/> is not 0 has that instead.
    /// </summary>
    public IReadOnlyList<HeadingSpace> HeadingSpaces { get; init => field = Fixed<HeadingSpace>.Of(value); } = Fixed<HeadingSpace>.Empty;

    /// <summary>
    /// How headings are numbered, level 1 first, such as <c>{1}.</c> and <c>{1}.{2}</c>. Levels without an entry have no numbers, and so has none unless this is set.
    /// The numbers stand in bookmarks and in the list of contents as well, and <see cref="NumberOf"/> says them in the text.
    /// </summary>
    public IReadOnlyList<HeadingNumber> HeadingNumbers { get; init => field = Fixed<HeadingNumber>.Of(value); } = Fixed<HeadingNumber>.Empty;

    /// <summary>The look of every <see cref="Footnote"/> at the bottom of its page. Size 8 unless set.</summary>
    public TextStyle NoteStyle { get; init; } = new() { Size = 8 };

    /// <summary>How pages show changes, remarks and what is still to be filled in.</summary>
    public MarkupStyles Markup { get; init; } = new();

    /// <summary>Room between the blocks of the body, in points.</summary>
    public double Gap { get; init; } = 6;

    /// <summary>Paper, margins, header and footer.</summary>
    public PageSetup Page { get; init; } = new();

    /// <summary>Title, shown in the window of the reader.</summary>
    public string? Title { get; init; }

    /// <summary>Who wrote it.</summary>
    public string? Author { get; init; }

    /// <summary>What it is about.</summary>
    public string? Subject { get; init; }

    /// <summary>Words to find it by.</summary>
    public string? Keywords { get; init; }

    /// <summary>The program that made it: yours.</summary>
    public string? Creator { get; init; }

    /// <summary>
    /// Whether an AI wrote it. The file then says so in words for programs, the property <c>DigitalSourceType</c> of IPTC, which search engines and tools for pictures know
    /// as well. Nothing is printed. It is one layer of marking and easy to take away; the law may ask for more.
    /// </summary>
    public DocumentOrigin Origin { get; init; }

    /// <summary>The AI that had a part in it, such as the name of a model. It stands in the file beside <see cref="Origin"/>, as <c>AISystemUsed</c> of IPTC.</summary>
    public string? AISystem { get; init; }

    /// <summary>When it was made. Left out, the file does not say, because Druk never looks at the clock.</summary>
    public DateTimeOffset? Created { get => _created?.Time; init => _created = Moment.Of(value); }

    /// <summary>Files that travel inside the PDF. PDF/A allows any of them only in its third part, see <see cref="PdfStandard.PdfA3b"/>.</summary>
    public IReadOnlyList<Attachment> Attachments { get; init => field = Fixed<Attachment>.Of(value); } = Fixed<Attachment>.Empty;

    /// <summary>
    /// Language, such as <c>pl-PL</c>, for reading aloud and for line breaks. In Polish, Czech and Slovak a line never ends with a one-letter word, and in
    /// Polish amounts, a day with its month and references such as <c>art. 15</c> are not torn apart either,
    /// as long as no word has to be cut for it.
    /// </summary>
    public string? Language { get; init; }

    /// <summary>Lays the document out and writes it as a PDF.</summary>
    /// <param name="options">Kind of PDF and limits.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>The file, or the reason there is none. What a document says never causes an exception; only what you gave it to call can: a <see cref="List.Marker"/>, a <see cref="Table.Footer"/> or a <see cref="Canvas"/> of yours.</returns>
    public PdfResult ToPdf(PdfOptions? options = null, CancellationToken ct = default) => Layout.Press.Print(this, options ?? new(), ct);

    /// <summary>
    /// Compares this version of a document with an older one and shows in one document what came and what went, word for word. In a PDF that is coloured text, and in a
    /// Word file it is tracked changes, to be accepted or rejected one by one. What only looks different is not shown, and a paragraph that moved is gone in one place
    /// and new in the other. Marks that one of the two has already count as accepted. It works the same for a document made from data, from a template or by an AI.
    /// </summary>
    /// <param name="older">The older version.</param>
    /// <param name="author">Whose changes they are.</param>
    /// <param name="time">When they were made.</param>
    public Comparison ChangesSince(Document older, string? author = null, DateTimeOffset? time = null)
    {
        ArgumentNullException.ThrowIfNull(older);
        return new Versions.Comparer(older, this, author, time).Compare();
    }

    /// <summary>The document without what is marked as gone, and with what is marked as new as if it had always been there. Remarks stay.</summary>
    public Document AcceptChanges() => new Versions.Settler(ChangeKind.Deleted).Write(this);

    /// <summary>The document without what is marked as new, and with what is marked as gone as if nothing had happened.</summary>
    public Document RejectChanges() => new Versions.Settler(ChangeKind.Inserted).Write(this);

    /// <summary>
    /// The names of all <see cref="Blank"/> places that are still to be filled in, in the order of the document and each once. Where the pages end is not known here, so the footer
    /// of a table is asked as if the table stood on one page and as if it went over several, and what it says only for certain rows may be missing.
    /// <see cref="PdfOptions.Final"/> looks at the pages themselves.
    /// </summary>
    public IReadOnlyList<string> Blanks()
    {
        var finder = new Versions.Finder();
        finder.Write(this);
        return finder.Names.AsReadOnly();
    }

    /// <summary>
    /// Fills in the <see cref="Blank"/> places of the document. So a template, or a letter that an AI wrote, never needs to see a name or an amount: it says where they
    /// belong, and they are put there at the end.
    /// </summary>
    /// <param name="values">What to put into the blanks of each name. Those it does not have are left. An empty text counts as filled in, also for <see cref="PdfOptions.Final"/>.
    /// Names are compared as the dictionary compares them, and what becomes of it later does not matter. Only a kind that is not one of .NET's usual ones, such as a wrapper around another, has
    /// to stay as it is: it is asked again when a footer brings up a name on some page that is written otherwise.</param>
    public Document Fill(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        // Footers of tables ask later, when somebody may have changed the values, and each kind has its own way to compare names.
        var isKnown = true;
        IReadOnlyDictionary<string, string> all = values switch
        {
            Dictionary<string, string> own => new Dictionary<string, string>(own, own.Comparer),
            SortedDictionary<string, string> own => new SortedDictionary<string, string>(own, own.Comparer),
            SortedList<string, string> own => new SortedList<string, string>(own, own.Comparer),
            System.Collections.Concurrent.ConcurrentDictionary<string, string> own => new System.Collections.Concurrent.ConcurrentDictionary<string, string>(own, own.Comparer),
            System.Collections.Frozen.FrozenDictionary<string, string> or System.Collections.Immutable.ImmutableDictionary<string, string> or System.Collections.Immutable.ImmutableSortedDictionary<string, string> => values,
            _ => Copied(),
        };
        return Fill(name => all.TryGetValue(name, out var value) || !isKnown && values.TryGetValue(name, out value) ? new Text(value) : null);

        Dictionary<string, string> Copied()
        {
            var made = new Dictionary<string, string>(StringComparer.Ordinal);
            isKnown = false;
            foreach (var (name, value) in values) made.TryAdd(name, value);
            foreach (var name in Blanks()) if (values.TryGetValue(name, out var value)) made[name] = value;
            return made;
        }
    }

    /// <summary>The same, with whatever may stand in a paragraph: a link, bold text or a drawing.</summary>
    /// <param name="value">What to put into the blanks of this name. Null leaves them. It is asked again for the footers of tables whenever the document is printed, so it must give the same every time.</param>
    public Document Fill(Func<string, Inline?> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Versions.Filler(value).Write(this);
    }
}

/// <summary>What part an AI had in a document.</summary>
public enum DocumentOrigin
{
    /// <summary>Nothing is said about it.</summary>
    Unspecified,

    /// <summary>An AI wrote it: <c>trainedAlgorithmicMedia</c> in the words of IPTC.</summary>
    WrittenByAI,

    /// <summary>People wrote it, and an AI changed or added something: <c>compositeWithTrainedAlgorithmicMedia</c> in the words of IPTC.</summary>
    WrittenWithAI,
}

/// <summary>Paper, margins and what repeats on every page.</summary>
public sealed record PageSetup
{
    /// <summary>Width of the paper in points. A4 unless set.</summary>
    public double Width { get; init; } = Units.Mm(210);

    /// <summary>Height of the paper in points. A4 unless set.</summary>
    public double Height { get; init; } = Units.Mm(297);

    /// <summary>Empty edges. Header and footer stand inside them.</summary>
    public Sides Margins { get; init; } = Units.Mm(20);

    /// <summary>At the top of every page.</summary>
    public Block? Header { get; init; }

    /// <summary>At the bottom of every page.</summary>
    public Block? Footer { get; init; }

    /// <summary>At the top of the first page instead of <see cref="Header"/>. Use an empty <see cref="Column"/> for nothing at all.</summary>
    public Block? FirstHeader { get; init; }

    /// <summary>At the bottom of the first page instead of <see cref="Footer"/>.</summary>
    public Block? FirstFooter { get; init; }

    /// <summary>At the top of pages with an even number instead of <see cref="Header"/>, as in a book. The first page of the document has <see cref="FirstHeader"/> if that is set.</summary>
    public Block? EvenHeader { get; init; }

    /// <summary>At the bottom of pages with an even number instead of <see cref="Footer"/>.</summary>
    public Block? EvenFooter { get; init; }

    /// <summary>Whether the left and the right margin change places on pages with an even number. For paper printed on both sides the left one is then where it is bound.</summary>
    public bool Mirrored { get; init; }

    /// <summary>How the numbers of its pages are written.</summary>
    public NumberStyle Numbers { get; init; }

    /// <summary>
    /// The number of its first page, 1 or more. Left out, pages are counted on from those before. An odd number means the right side of an open book, so where the
    /// numbers of a book start again, <see cref="PageBreak.Side"/> keeps them true to the paper.
    /// </summary>
    public int? FirstNumber { get; init; }

    /// <summary>Room between the header, the text and the footer, in points.</summary>
    public double Gap { get; init; } = 12;

    /// <summary>
    /// What lies under everything else on every page. It has the whole paper, margins included. A picture or a drawing without a size of its own covers the paper, and
    /// what is too much on two sides is cut off. Other blocks start in the top left corner, so with a <see cref="Column"/>, a <see cref="Row"/> and a
    /// <see cref="Spacer"/> anything can stand at a certain place: marks to fold a letter at, or a bar along the edge. Like headers, it is not read aloud.
    /// </summary>
    public Block? Background { get; init; }

    /// <summary>What lies under everything on the first page of the document instead of <see cref="Background"/>. Use an empty <see cref="Column"/> for nothing at all.</summary>
    public Block? FirstBackground { get; init; }

    /// <summary>Large text across every page.</summary>
    public Watermark? Watermark { get; init; }

    /// <summary>A4, upright.</summary>
    public static PageSetup A4 { get; } = new();

    /// <summary>A5, upright.</summary>
    public static PageSetup A5 { get; } = new() { Width = Units.Mm(148), Height = Units.Mm(210) };

    /// <summary>US Letter, upright.</summary>
    public static PageSetup Letter { get; } = new() { Width = 612, Height = 792 };

    /// <summary>The same paper on its side.</summary>
    public PageSetup Turned() => this with { Width = Height, Height = Width };
}

/// <summary>How the number of a page is written.</summary>
public enum NumberStyle
{
    /// <summary>1, 2, 3.</summary>
    Arabic,

    /// <summary>i, ii, iii, as before the first chapter of a book. From 4000 on in digits.</summary>
    LowerRoman,

    /// <summary>I, II, III. From 4000 on in digits.</summary>
    UpperRoman,

    /// <summary>a to z, and then aa, bb. From the thousandth on in digits.</summary>
    LowerLetter,

    /// <summary>A to Z, and then AA, BB. From the thousandth on in digits.</summary>
    UpperLetter,
}

/// <summary>Large text across the page, such as DRAFT.</summary>
/// <param name="Text">What it says, in one line.</param>
public sealed record Watermark(string Text)
{
    /// <summary>Its look. Size 60, bold and pale grey unless set.</summary>
    public TextStyle Style { get; init; } = new();

    /// <summary>How far it is turned, in degrees, against the clock.</summary>
    public double Angle { get; init; } = 35;

    /// <summary>Whether it lies over the contents of the page rather than under them. Over them it needs a colour with little opacity.</summary>
    public bool Over { get; init; }
}
