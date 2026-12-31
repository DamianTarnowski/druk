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
}

/// <summary>How a document made from the answer of a model looks. Only the typeface has to be given; whatever else you want to change, change in the <see cref="Document"/> with <c>with</c>.</summary>
public sealed record DocumentLook
{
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
        internal AI.Places Places { get; init; } = new();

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
        /// <summary>All of it as one message for the model, to be sent as the next turn of the conversation.</summary>
        public string Message => "The document cannot be printed yet. Mend what is listed here, keep the rest as it is, and answer with the whole JSON again.\n" + string.Join('\n', Problems.Select(problem => "- " + problem));
    }
}
