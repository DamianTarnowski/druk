using Druk.Pdf;

namespace Druk.Layout;

/// <summary>Where a link leads and what it says. Two that are alike and stand side by side are one link.</summary>
/// <param name="Target">The address, or # and the Id of a block.</param>
/// <param name="Text">Its words, for those who hear them. Empty when the file has no tags.</param>
/// <param name="Note">The note at the bottom of the page that it leads to, or 0.</param>
internal sealed record Lead(string Target, string Text, int Note = 0);

/// <summary>
/// An element of the structure: what a part of the document is, whatever pages it stands on (ISO 32000-1, 14.7). The tree is made while blocks are laid out, so
/// it has the order of the document; what is printed is added when pages are drawn.
/// </summary>
internal sealed class Tag
{
    /// <summary>One thing in an element: another element, a piece of a page by its number there, or an annotation by the number of its object.</summary>
    public readonly record struct Kid(Tag? Element, int Page, int Number, bool IsObject);

    /// <summary>For what is only there to look nice.</summary>
    public static readonly Tag Decoration = new("Artifact", null);

    private readonly List<Kid> _kids = new(1); // most have one: the text of a cell
    private Dictionary<Lead, Tag>? _links; // of a place that comes back on many pages

    public Tag(string kind, Tag? parent, string about = "")
    {
        (Kind, Parent, About) = (kind, parent, about);
        parent?._kids.Add(new(this, 0, 0, false));
    }

    public string Kind { get; }

    public Tag? Parent { get; private set; }

    /// <summary>The rest of its dictionary, ready for the file.</summary>
    public string About { get; set; }

    /// <summary>Whether text may stand right in it, without a paragraph between.</summary>
    public bool TakesText { get; init; }

    /// <summary>The link it is, when it is one.</summary>
    public Lead? Lead { get; private init; }

    /// <summary>The language of its words and what happened to them, when it is there to say that.</summary>
    public (string? Language, ChangeKind? Change)? Said { get; private init; }

    /// <summary>The number of its object, once it has one.</summary>
    public int Number { get; set; }

    public IReadOnlyList<Kid> Kids => _kids;

    /// <summary>Whether there is nothing to read in it. Rows and cells of a table stay all the same, or the others would move to the wrong columns.</summary>
    public bool IsEmpty => Kind is not ("TR" or "TD" or "TH") && _kids.TrueForAll(kid => kid.Element is { IsEmpty: true });

    public void Add(int page, int number, bool isObject) => _kids.Add(new(null, page, number, isObject));

    /// <summary>Takes an element that was made on its own, because nobody knew yet whether it would be printed.</summary>
    public void Adopt(Tag child)
    {
        child.Parent = this;
        _kids.Add(new(child, 0, 0, false));
    }

    /// <summary>Drops the elements after the first so many, because what they were made for is not going to be printed.</summary>
    public void Forget(int from) => _kids.RemoveRange(from, _kids.Count - from);

    /// <summary>The element of a link in this one: the last one when that is the same link, going on in the next line.</summary>
    public Tag Link(Lead lead) => _kids.Count > 0 && _kids[^1].Element is { Lead: { } last } link && last == lead ? link : new("Link", this) { Lead = lead };

    /// <summary>The element of words in another language, or of some that came or went: the last one when that says the same.</summary>
    public Tag Span(string? language, ChangeKind? change) => _kids.Count > 0 && _kids[^1].Element is { Kind: "Span", Said: { } last } span && last == (language, change) ? span
        : new("Span", this, (language is null ? "" : " /Lang " + PdfFile.TextString(language)) +
            (change is null ? "" : $" /A <</O /Layout /TextDecorationType /{(change == ChangeKind.Deleted ? "LineThrough" : "Underline")}>>")) { Said = (language, change) };

    /// <summary>The element of a link that has been printed before, for a place where it comes back.</summary>
    public Tag Again(Lead lead)
    {
        if (_links is null)
        {
            _links = [];
            foreach (var kid in _kids) if (kid.Element is { Lead: { } own } link) _links.TryAdd(own, link);
        }
        if (!_links.TryGetValue(lead, out var found)) _links[lead] = found = Link(lead);
        return found;
    }
}

/// <summary>The tags of a document: what holds them together and how they get into the file.</summary>
internal sealed class Structure
{
    private readonly List<List<Tag>> _pages = []; // whose the marked pieces of every page are, in their order
    private readonly List<Tag> _annotations = []; // whose the annotations are
    private readonly SortedDictionary<int, Tag> _notes = [];
    private Tag? _edges;

    /// <summary>The whole document.</summary>
    public Tag Root { get; private set; } = new("Document", null);

    /// <summary>Forgets the elements, because the document is laid out anew.</summary>
    public Tag Restart() => Root = new("Document", null);

    /// <summary>The element of a note. It stands where its number is met first, and what it says is drawn later, at the bottom of the page.</summary>
    public void StartNote(int note, Tag inside)
    {
        if (!_notes.ContainsKey(note)) _notes[note] = new("Note", inside, $" /ID ({NoteId(note)})");
    }

    public Tag? Note(int note) => _notes.GetValueOrDefault(note);

    /// <summary>Its name in the file. In the list of names they have to stand in the order of letters.</summary>
    private static string NoteId(int note) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"note{note:D8}");

    public int Page => _pages.Count - 1;

    public void StartPage() => _pages.Add([]);

    /// <summary>Gives a piece of the page to an element, and the piece its number.</summary>
    public int Mark(Tag tag)
    {
        var pieces = _pages[^1];
        pieces.Add(tag);
        tag.Add(Page, pieces.Count - 1, false);
        return pieces.Count - 1;
    }

    /// <summary>
    /// The element of a link in a header or a footer. Those are not read, but somebody without a mouse has to get to the link, once and not on every page: so it
    /// stands at the end of the document.
    /// </summary>
    public Tag Edge(Lead lead) => (_edges ??= new("P", Root)).Again(lead);

    /// <summary>Gives an annotation to an element, and says what the annotation has to say about that. Pages come first in the common list.</summary>
    public string Annotate(Tag tag, int page, int number)
    {
        tag.Add(page, number, true);
        _annotations.Add(tag);
        return $" /StructParent {_pages.Count + _annotations.Count - 1}";
    }

    /// <summary>Writes the elements, and returns what the catalogue says about them.</summary>
    public string Write(PdfFile file, int[] pages, CancellationToken ct)
    {
        var self = file.Reserve();
        var parents = file.Reserve();
        Number(file, Root);
        var text = new ByteWriter(256);
        Write(file, pages, Root, self, text, ct);
        text.Clear();
        text.Text("<</Nums [");
        var one = new ByteWriter(1024);
        for (var i = 0; i < _pages.Count; i++)
        {
            one.Clear();
            one.Byte((byte)'[');
            foreach (var tag in _pages[i]) one.Int(tag.Number).Text(" 0 R ");
            var number = file.Reserve();
            file.Set(number, one.Byte((byte)']').ToArray());
            text.Int(i).Byte((byte)' ').Int(number).Text(" 0 R ");
        }
        for (var i = 0; i < _annotations.Count; i++) text.Int(_pages.Count + i).Byte((byte)' ').Int(_annotations[i].Number).Text(" 0 R ");
        file.Set(parents, text.Text("]>>").ToArray());
        var named = "";
        if (_notes.Count > 0)
        {
            text.Clear();
            text.Text("<</Names [");
            foreach (var (note, tag) in _notes) if (tag.Number > 0) text.Text($"({NoteId(note)}) ").Int(tag.Number).Text(" 0 R ");
            var names = file.Reserve();
            file.Set(names, text.Text("]>>").ToArray());
            named = $" /IDTree {names} 0 R";
        }
        file.Set(self, $"<</Type /StructTreeRoot{named} /K {Root.Number} 0 R /ParentTree {parents} 0 R /ParentTreeNextKey {_pages.Count + _annotations.Count}>>");
        return $" /MarkInfo <</Marked true>> /StructTreeRoot {self} 0 R";
    }

    private static void Number(PdfFile file, Tag tag)
    {
        tag.Number = file.Reserve();
        foreach (var kid in tag.Kids) if (kid.Element is { IsEmpty: false } element) Number(file, element);
    }

    /// <summary>One element and all in it. They stand no deeper than blocks may, times the few levels of a table.</summary>
    private static void Write(PdfFile file, int[] pages, Tag tag, int parent, ByteWriter text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var page = -1; // of its first piece
        foreach (var kid in tag.Kids)
            if (kid.Element is null)
            {
                page = kid.Page;
                break;
            }
        text.Clear();
        text.Text("<</S /").Text(tag.Kind).Text(" /P ").Int(parent).Text(" 0 R");
        if (page >= 0) text.Text(" /Pg ").Int(pages[page]).Text(" 0 R");
        text.Text(tag.About);
        var count = 0;
        foreach (var kid in tag.Kids)
        {
            if (kid.Element is { Number: 0 }) continue; // nothing in it
            text.Text(count++ == 0 ? tag.Kids.Count > 1 ? " /K [" : " /K " : " ");
            if (kid.Element is { } element) text.Int(element.Number).Text(" 0 R");
            else if (kid.IsObject) text.Text("<</Type /OBJR /Pg ").Int(pages[kid.Page]).Text(" 0 R /Obj ").Int(kid.Number).Text(" 0 R>>");
            else if (kid.Page == page) text.Int(kid.Number);
            else text.Text("<</Type /MCR /Pg ").Int(pages[kid.Page]).Text(" 0 R /MCID ").Int(kid.Number).Text(">>");
        }
        if (count > 0 && tag.Kids.Count > 1) text.Byte((byte)']');
        file.Set(tag.Number, text.Text(">>").ToArray());
        foreach (var kid in tag.Kids) if (kid.Element is { Number: > 0 } element) Write(file, pages, element, tag.Number, text, ct);
    }
}
