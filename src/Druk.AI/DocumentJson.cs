namespace Druk;

/// <summary>
/// Turns the answer of a language model into a document. Give the model <see cref="Schema"/>, by the way your provider has for structured outputs or simply in the prompt, and
/// give its answer to <see cref="Read"/>. When something is wrong with it, the refusal says what and where in words the model can mend it by. Druk calls no model itself.
/// </summary>
public static class DocumentJson
{
    /// <summary>
    /// The JSON schema of the answer, with descriptions for the model. It keeps to what the strict modes of the large providers have in common: every property is required, no
    /// others are allowed, nothing refers to itself, and there are no limits that some of them do not take.
    /// </summary>
    public static string Schema => AI.Schema.Text;

    /// <summary>The schema for a look that asks for more than the usual one: with <see cref="DocumentLook.Clauses"/>, it has numbered clauses and names to refer to them. Without them it is <see cref="Schema"/>.</summary>
    /// <param name="look">The same as for <see cref="Read"/>.</param>
    public static string SchemaFor(DocumentLook look)
    {
        ArgumentNullException.ThrowIfNull(look);
        return look.Clauses is { } clauses ? AI.Schema.With(Schema, clauses, look.Font) : Schema;
    }

    /// <summary>
    /// Reads an answer. It is lenient where nothing can be misunderstood: JSON between words or fences, a number written as text or the other way round, fields that are left
    /// out because they are empty. Whatever would change or lose what the model said is a problem instead, such as a field nobody knows, a link that leads nowhere or 1,234, which is
    /// one number in English and another in Polish.
    /// </summary>
    /// <param name="json">The answer.</param>
    /// <param name="look">The typeface, and how the document looks.</param>
    /// <returns>The document, or the problems. What the answer says never causes an exception.</returns>
    public static DocumentJsonResult Read(string json, DocumentLook look)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(look);
        return new AI.AnswerReader(look).Read(json);
    }

    /// <summary>
    /// The JSON schema of changes to a document that is there already. The model gets the document as <see cref="Numbered"/> writes it, says only what changes, and the
    /// rest stays as it is, letter by letter. That takes less time and money than the whole document once more, and nothing is lost on the way.
    /// </summary>
    public static string EditSchema => AI.Schema.Edits;

    /// <summary>The schema of changes for a look that asks for more than the usual one, as <see cref="SchemaFor"/> is that of the whole document.</summary>
    /// <param name="look">The same as for <see cref="Edit"/>.</param>
    public static string EditSchemaFor(DocumentLook look)
    {
        ArgumentNullException.ThrowIfNull(look);
        return look.Clauses is { } clauses ? AI.Schema.With(EditSchema, clauses, look.Font) : EditSchema;
    }

    /// <summary>The JSON of a document for a model that is to change it: every block has its number, as <c>block</c>, and every row of a table too, as <c>row</c>.</summary>
    /// <param name="json">The document, as <see cref="DocumentJsonResult.Done.Json"/> has it.</param>
    /// <exception cref="ArgumentException">There is no such document.</exception>
    public static string Numbered(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return AI.Editor.Numbered(json) ?? throw new ArgumentException("This is no JSON of a document.", nameof(json));
    }

    /// <summary>
    /// Changes a document as the model says. To show what has changed, compare the two:
    /// <code>
    /// if (DocumentJson.Read(json, look) is DocumentJsonResult.Done before &amp;&amp; DocumentJson.Edit(json, answer, look) is DocumentJsonResult.Done after)
    ///     return after.Document.ChangesSince(before.Document, author: "AI").Document.ToPdf(); // keep after.Json for the next time
    /// </code>
    /// </summary>
    /// <param name="json">The document as it is, as <see cref="DocumentJsonResult.Done.Json"/> has it.</param>
    /// <param name="edits">The answer of the model, by <see cref="EditSchema"/>.</param>
    /// <param name="look">As for <see cref="Read"/>.</param>
    /// <returns>The document with the changes, or what is wrong with them. Paths lead into the answer, or, for what the model has not touched, into the document.</returns>
    public static DocumentJsonResult Edit(string json, string edits, DocumentLook look)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(look);
        return new AI.Editor(look).Edit(json, edits);
    }

    /// <summary>
    /// What a model has to know about <see cref="DocumentLook.Sources"/> and <see cref="DocumentLook.Blanks"/>, in English, to be put into the instructions: which ones there are
    /// and how they are written. Empty when neither of them is set. What the sources say is for you to give.
    /// </summary>
    /// <param name="look">The same as for <see cref="Read"/>.</param>
    public static string Instructions(DocumentLook look)
    {
        ArgumentNullException.ThrowIfNull(look);
        var text = new System.Text.StringBuilder();
        if (look.Sources is { Count: 0 }) text.Append("There are no sources. Refer to none, give no block of the type sources, and do not claim what would need one.\n");
        else if (look.Sources is { } sources)
        {
            text.Append("Write [^id] right behind everything that you take from a source, with the id of that source. These are all the sources there are. What none of them says, do not claim. The program writes the list of those you refer to, so give a block of the type sources only to say where it stands, with an empty list of items.\n");
            foreach (var source in sources) text.Append("- [^").Append(source.Id).Append("] ").Append(source.Title).Append(source.Details is { Length: > 0 } details ? $" ({details})" : "").Append('\n');
        }
        if (look.Blanks is { Count: > 0 } blanks)
            text.Append("Some things are filled in later by the program. Write their names in double braces where they belong, do not ask for them and never invent them. There are only these: ").AppendJoin(", ", blanks.Select(name => $"{{{{{name}}}}}")).Append(".\n");
        return text.ToString();
    }
}

/// <summary>Something that a document made by a model may refer to: a file of a case, a law, a page on the web.</summary>
/// <param name="Id">A short name, such as <c>s1</c>, by which the model refers to it as <c>[^s1]</c>.</param>
/// <param name="Title">What is printed in the list of sources.</param>
public sealed record DocumentSource(string Id, string Title)
{
    /// <summary>What stands behind the title, such as the page or the date.</summary>
    public string? Details { get; init; }

    /// <summary>Where to find it, as an address that a link may have.</summary>
    public string? Address { get; init; }
}

/// <summary>A text and one of the sources that it refers to.</summary>
/// <param name="Path">Where the text stands in <see cref="DocumentJsonResult.Done.Json"/>, such as <c>$.blocks[3].text</c>.</param>
/// <param name="Source">The source.</param>
public sealed record DocumentCitation(string Path, DocumentSource Source);

/// <summary>How a document made from the answer of a model looks. Only the typeface has to be given; whatever else you want to change, change in the <see cref="Document"/> with <c>with</c>.</summary>
public sealed record DocumentLook
{
    /// <summary>
    /// What the model may refer to, and nothing else: a reference to anything else is a problem that the model has to mend. The document lists the ones that its texts refer to,
    /// with your titles and addresses and not with those the model remembers. Tell the model with <see cref="DocumentJson.Instructions"/>. Null, as it is unless set, lets
    /// the model name sources of its own, which nobody has looked at; an empty list allows none, so a search that finds nothing does not open the door to invented ones.
    /// </summary>
    /// <exception cref="ArgumentException">A source has no id, one that cannot stand in a text, or the same as another; or its address is none.</exception>
    public IReadOnlyList<DocumentSource>? Sources
    {
        get;
        init
        {
            if (value is null)
            {
                field = null;
                return;
            }
            var all = Fixed<DocumentSource>.Of(value);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in all)
            {
                ArgumentNullException.ThrowIfNull(source, nameof(value));
                if (source.Id is not { Length: > 0 and <= 150 } id || id.Trim().Length != id.Length || id.Contains("  ", StringComparison.Ordinal) || id.AsSpan().IndexOfAny("[]\\`^\n\t") >= 0) throw new ArgumentException($"'{source.Id}' cannot be the id of a source.");
                if (!ids.Add(id)) throw new ArgumentException($"There are two sources with the id '{id}'.");
                if (string.IsNullOrWhiteSpace(source.Title)) throw new ArgumentException($"The source '{id}' has no title.");
                if (source.Address is { Length: > 0 } address && !Link.IsAddress(address)) throw new ArgumentException($"'{address}' is not an address.");
            }
            field = all;
        }
    }

    /// <summary>
    /// The names of the <see cref="Blank"/>s that the model may use. It writes <c>{{date of signing}}</c> where something is missing, and <see cref="Document.Fill(IReadOnlyDictionary{string, string})"/> puts
    /// it there, so that names, numbers of identity cards and other private things never have to go to a model. Null, as it is unless set, lets the model name what it misses;
    /// an empty list allows no blanks.
    /// </summary>
    public IReadOnlyList<string>? Blanks { get; init => field = value is null ? null : [.. value]; }

    /// <summary>
    /// How sections and clauses are counted, for contracts, terms and statutes: <see cref="ClauseLook.Polish"/>, <see cref="ClauseLook.English"/> or one of your own. The model
    /// then writes clauses with names and refers to them as <c>[[payment]]</c>, and the numbers are right whatever is put in or taken out later. Give it
    /// <see cref="DocumentJson.SchemaFor"/> instead of <see cref="DocumentJson.Schema"/>. Null, as it is unless set, gives headings no numbers.
    /// </summary>
    public ClauseLook? Clauses { get; init; }

    /// <summary>The typeface. It needs a bold, an italic and a bold italic font, because a model may ask for them.</summary>
    public required FontFamily Font { get; init; }

    /// <summary>Typefaces for characters the first one does not have. Models like emoji, so <c>[Noto.Emoji]</c> from Druk.Fonts.Emoji is a good one.</summary>
    public IReadOnlyList<FontFamily> Fallback { get; init => field = [.. value]; } = [];

    /// <summary>
    /// The look of code, in a line and in blocks. Give it a font with letters of one width, such as <c>new() { Font = Liberation.Mono }</c>: without one, code is set in the typeface of the
    /// text, only a darker grey, and what stood one under the other in it does no longer.
    /// </summary>
    public TextStyle Code { get; init; } = new() { Colour = Colour.Grey(70) };

    /// <summary>The colour of headings, links, lines and charts.</summary>
    public Colour Accent { get; init; } = Colour.Hex("#1B4B80");

    /// <summary>The size of the text, in points. Everything else grows with it.</summary>
    public double Size { get; init; } = 10.5;

    /// <summary>Paper, margins, header and footer. Unless it has a footer, the title and the number of the page stand there. A4 with margins of 22 mm unless set.</summary>
    public PageSetup Page { get; init; } = new() { Margins = Units.Mm(22) };

    /// <summary>What stands to the right of the title: a picture or a drawing with a width of its own.</summary>
    public Block? Logo { get; init; }

    /// <summary>What the file says about the part an AI had in it, see <see cref="Document.Origin"/>.</summary>
    public DocumentOrigin Origin { get; init; } = DocumentOrigin.WrittenByAI;

    /// <summary>The model that wrote it, see <see cref="Document.AISystem"/>.</summary>
    public string? AISystem { get; init; }

    /// <summary>Whether the same is printed under the title for people, see <see cref="AINotice"/>.</summary>
    public bool ShowOrigin { get; init; }
}

/// <summary>Something in the answer of a model that has to be mended, or that it should know.</summary>
/// <param name="Path">Where, as a path in the JSON, such as <c>$.blocks[3].rows[0][2]</c>.</param>
/// <param name="Message">What, in sentences for the model.</param>
public sealed record DocumentProblem(string Path, string Message)
{
    /// <summary>The path and the message in one line.</summary>
    public override string ToString() => $"{Path}: {Message}";
}

/// <summary>The document that an answer stands for, or the reasons why there is none.</summary>
public abstract record DocumentJsonResult
{
    private DocumentJsonResult() { }

    /// <summary>The document.</summary>
    /// <param name="Document">An ordinary document of Druk. Change it, print it, save it as a Word file.</param>
    /// <param name="Notices">What was read otherwise than it was written, such as words around the JSON that are left out. Nothing that has to be mended.</param>
    public sealed record Done(Document Document, IReadOnlyList<DocumentProblem> Notices) : DocumentJsonResult
    {
        /// <summary>The JSON that was read, without the words around it, or with the changes in it. Keep it when the document is to be changed later: see <see cref="DocumentJson.Edit"/>.</summary>
        public string Json { get; init; } = "";

        /// <summary>Which text refers to which of <see cref="DocumentLook.Sources"/>, so that somebody can compare the two. Whether a source says what the text says, nobody has checked.</summary>
        public IReadOnlyList<DocumentCitation> Citations { get; init; } = [];

        /// <summary>Where in <see cref="Json"/> there are paragraphs, points of lists, facts and callouts that refer to no source and to no note. Empty when there are no <see cref="DocumentLook.Sources"/>.</summary>
        public IReadOnlyList<string> Uncited { get; init; } = [];

        internal AI.Places Places { get; init; } = new();

        /// <summary>The title and how much was read, without the texts of the document.</summary>
        public override string ToString() => $"{Document.Title ?? "Done"}, {Document.Body.Count} blocks, {Notices.Count} notices";

        /// <summary>
        /// Says a refusal of <see cref="Document.ToPdf"/> in the words of the answer: a character that no font has, a table or a chart that does not fit. It works as long as the
        /// blocks that were read stand in <see cref="Document.Body"/> where they stood.
        /// </summary>
        /// <param name="refused">Why the document was not printed.</param>
        public Rejected Explain(PdfResult.Rejected refused)
        {
            ArgumentNullException.ThrowIfNull(refused);
            return Places.Explain(refused);
        }

        /// <summary>The path in the JSON for a place in the document, such as <see cref="PdfResult.Rejected.Where"/> or an entry of <see cref="PdfResult.Done.Shortened"/>. <c>$</c> when nothing closer is known.</summary>
        /// <param name="where">The place, such as <c>Body[4].Rows[17].Cells[3]</c>.</param>
        public string PathOf(string? where) => Places.Find(where);
    }

    /// <summary>The answer cannot be printed as it is.</summary>
    /// <param name="Problems">What is wrong, in the order of the answer. At most fifty.</param>
    public sealed record Rejected(IReadOnlyList<DocumentProblem> Problems) : DocumentJsonResult
    {
        internal bool Edits { get; init; }

        /// <summary>All of it as one message for the model, to be sent as the next turn of the conversation.</summary>
        public string Message => (Edits ? "None of the changes has been made yet. Mend what is listed here, keep the others as they are, and answer with the JSON of all changes again.\n"
            : "The document cannot be printed yet. Mend what is listed here, keep the rest as it is, and answer with the whole JSON again.\n") + string.Join('\n', Problems.Select(problem => "- " + problem));
    }
}
