using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Druk.Tool;

/// <summary>Something that a language model may ask for.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Title">Its name for people.</param>
/// <param name="About">What it does, for the model.</param>
/// <param name="ReadsOnly">Whether it changes nothing.</param>
/// <param name="Inputs">What it wants to know: name, kind, description and choices.</param>
/// <param name="Call">Does it.</param>
internal sealed record Tools(string Name, string Title, string About, bool ReadsOnly, Input[] Inputs, Func<Files, JsonElement, Outcome> Call)
{
    private const string Language = """
        The text is Markdown as on GitHub: headings, lists, things to do, tables, code, quotes, links and pictures (PNG, JPEG or SVG files beside the text). Besides:
        notes at the foot of the page are written [^name] with [^name]: text below; <!-- pagebreak --> begins a new page; formulas are written in LaTeX between $ and $ in a line and
        between $$ and $$ on lines of their own, without commands of your own; a block of code with the language qr or barcode prints its text as a code to scan; a block with the language chart is a chart written in JSON, such as
        {"kind":"bars","names":["May","June"],"series":[{"name":"Sold","values":[12,15.5]}],"unit":"kg","description":"Sales rose in June"}.
        kind is bars, line, area or shares (parts of a whole: names and values, and middle, a text in the middle of the ring). A series may have a kind of its own, such as a
        line over bars. Also: stacked, sideways, labels (key, all, none), highlight (a name), target {"name","value"}, height in points. Colours, sizes and page numbers are chosen well without asking. The answer lists what could not be printed as written.
        """;

    public static readonly Tools[] All =
    [
        new("make_document", "Make a PDF or Word file", "Makes a finished PDF or Word (.docx) file from Markdown, or pictures of its pages. With look you see the pages yourself: use it to check a document with tables, charts, pictures or formulas, and mend the text if something looks wrong. With since you show somebody what you changed in a text.\n" + Language, false,
        [
            new("output", "string", "Name of the new file. It ends with .pdf, .docx or .png; several pages become name-1.png, name-2.png and so on. Only with look may it be left out: then nothing is written."),
            new("markdown", "string", "The text. Give either this or source."),
            new("source", "string", "Name of a file with the text."),
            .. Setting.OfDocuments.Select(Said),
            new("look", "string", "Pages to show you as pictures, such as 1 or 2-4. At most four come at once, and each takes about as much room as 1,500 words."),
            new("replace", "boolean", "Whether a file of that name may be replaced."),
        ], Make),
        new("join_pdf", "Join, split and stamp PDF files", "Makes a PDF file of pages of others: joins whole files, takes pages out, puts them in another order, turns them, draws a stamp over them or a letterhead under them. Pages stay as they are. With contents it makes a bundle, such as the enclosures of a letter to a court or an office, with a list of them and a label on every page.", false,
        [
            new("output", "string", "Name of the new file. It ends with .pdf.") { IsNeeded = true },
            new("files", "array", "The files in their order.") { IsNeeded = true },
            .. Setting.OfPages.Select(Said),
            new("replace", "boolean", "Whether a file of that name may be replaced."),
        ], Join),
        new("describe_pdf", "Describe a PDF file", "Says how many pages a PDF file has, how large they are, and whether it is locked or damaged.", true,
        [
            new("file", "string", "Name of the file.") { IsNeeded = true },
            new("password", "string", "What opens it, if it is locked."),
        ], (files, said) => Unknown(said, "describe_pdf") ?? (Text(said, "file") is { } file ? Joining.Describe(files, file, Text(said, "password")) : new(false, "The name of the file is missing."))),
        new("read_docx", "Read a Word file", "Shows what a Word file says that somebody else has made, such as a contract that has come from the other side, with a number before every paragraph. revise_docx calls the paragraphs by these numbers. A long file comes in parts.\n" + WordJson.Instructions, true,
        [
            new("file", "string", "Name of the file. It ends with .docx.") { IsNeeded = true },
            new("first", "integer", "The number of the first paragraph to show. Left out, 1."),
            new("last", "integer", "The number of the last one. Left out, as many as there is room for."),
        ], (files, said) => Unknown(said, "read_docx") ?? (Text(said, "file") is not { } file ? new(false, "The name of the file is missing.") : Whole(said, "first", out var first) ?? Whole(said, "last", out var last) ?? Wording.Read(files, file, first ?? 1, last, all: false))),
        new("revise_docx", "Change a Word file", "Puts changes and comments into a Word file that somebody else has made. In Word they are tracked changes: everybody sees them, and accepts or refuses each. All else in the file stays as it is. Read it with read_docx first. Either all changes are made or none, and then the answer says what to mend.", false,
        [
            new("file", "string", "Name of the file. It ends with .docx.") { IsNeeded = true },
            new("output", "string", "Name of the new file. It ends with .docx.") { IsNeeded = true },
            new("edits", "array", "The changes.") { IsNeeded = true, Items = Edits },
            new("author", "string", "Whose changes they are, as Word shows it. Left out, Druk."),
            new("replace", "boolean", "Whether a file of that name may be replaced."),
        ], (files, said) => Unknown(said, "revise_docx") ?? (Text(said, "file") is { } file && Text(said, "output") is { } output && said.TryGetProperty("edits", out var edits)
            ? Wording.Revise(files, file, output, $"{{\"edits\":{edits.GetRawText()}}}", Text(said, "author"), Is(said, "replace")) : new(false, "The names of the file and of the new one, output, and the edits are needed."))),
        new("compare_docx", "Compare two Word files", "Compares two versions of a Word file, such as the contract that was sent and the one that came back, and writes the older one with everything that is different as tracked changes. Words are compared, not how they look.", false,
        [
            new("older", "string", "Name of the older file.") { IsNeeded = true },
            new("newer", "string", "Name of the newer file.") { IsNeeded = true },
            new("output", "string", "Name of the file with the changes. It ends with .docx.") { IsNeeded = true },
            new("author", "string", "Whose changes they are, as Word shows it. Left out, Druk."),
            new("replace", "boolean", "Whether a file of that name may be replaced."),
        ], (files, said) => Unknown(said, "compare_docx") ?? (Text(said, "older") is { } older && Text(said, "newer") is { } newer && Text(said, "output") is { } output
            ? Wording.Compare(files, older, newer, output, Text(said, "author"), Is(said, "replace")) : new(false, "The names of the older file, the newer one and the new one, output, are needed."))),
        new("list_files", "List the files", "Lists the files in the folder and below it, with their sizes: pictures, fonts, texts and PDF files that the other tools can use.", true,
        [
            new("folder", "string", "Only what is in this folder. Left out, everything."),
        ], (files, said) => Unknown(said, "list_files") ?? files.List(Text(said, "folder"))),
    ];

    private static Input Said(Setting setting) => new(setting.Name, setting.IsFlag ? "boolean" : setting.Name is "size" or "width" or "max-size" ? "number" : "string", setting.About) { Choices = setting.Choices };

    public void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteString("name", Name);
        json.WriteString("title", Title);
        json.WriteString("description", About);
        json.WriteStartObject("inputSchema");
        json.WriteString("type", "object");
        json.WriteStartObject("properties");
        foreach (var input in Inputs) input.Write(json);
        json.WriteEndObject();
        json.WriteStartArray("required");
        foreach (var input in Inputs) if (input.IsNeeded) json.WriteStringValue(input.Name);
        json.WriteEndArray();
        json.WriteBoolean("additionalProperties", false);
        json.WriteEndObject();
        json.WriteStartObject("annotations");
        json.WriteBoolean("readOnlyHint", ReadsOnly);
        if (!ReadsOnly) json.WriteBoolean("destructiveHint", true); // when told to, it replaces a file
        json.WriteBoolean("idempotentHint", ReadsOnly);
        json.WriteBoolean("openWorldHint", false);
        json.WriteEndObject();
        json.WriteEndObject();
    }

    private static Outcome Make(Files files, JsonElement said)
    {
        var look = said.ValueKind == JsonValueKind.Object && said.TryGetProperty("look", out var pages) && pages.ValueKind == JsonValueKind.Number ? pages.ToString() : Text(said, "look");
        var output = Text(said, "output");
        if (output is null && look is null) return new(false, "The name of the new file, output, is missing.");
        if (Unknown(said, "make_document") is { } unknown) return unknown;
        var (text, source, pictures) = (Text(said, "markdown"), Text(said, "source"), files);
        if (text is null == source is null) return new(false, "Give the text either as markdown or as the name of a file, source.");
        if (source is not null)
        {
            if (files.Read(source, out var problem) is not { } bytes) return new(false, problem);
            (text, pictures) = (Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'), files.Beside(source));
        }
        return Settings(said, Setting.OfDocuments, out var settings) ?? Report.Make(files, pictures, text!, output, settings, Is(said, "replace"), look);
    }

    private static Outcome Join(Files files, JsonElement said)
    {
        if (Text(said, "output") is not { } output) return new(false, "The name of the new file, output, is missing.");
        if (Unknown(said, "join_pdf") is { } unknown) return unknown;
        var pieces = new List<Piece>();
        if (said.TryGetProperty("files", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var one in list.EnumerateArray())
            {
                if (one.ValueKind == JsonValueKind.String) pieces.Add(new(one.GetString()!));
                else if (Text(one, "file") is not { } file) return new(false, "Every one of the files needs a name, file.");
                else
                {
                    foreach (var part in one.EnumerateObject())
                        if (part.Name is not ("file" or "pages" or "turn" or "password" or "name") || part.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) return new(false, $"'{part.Name}' of '{file}' is not understood. A file has file, pages, turn, password and name, all of them texts or numbers.");
                    var degrees = 0;
                    if (one.TryGetProperty("turn", out var turn) && !int.TryParse(turn.ToString(), out degrees)) return new(false, $"'{file}' cannot be turned by '{turn}'. It is 90, 180 or 270 degrees.");
                    pieces.Add(new(file, one.TryGetProperty("pages", out var pages) ? pages.ToString() : null, degrees, Text(one, "password"), Text(one, "name")));
                }
                if (pieces.Count > 10_000) return new(false, "There are more than 10,000 files.");
            }
        return Settings(said, Setting.OfPages, out var settings) ?? Joining.Join(files, pieces, output, settings, Is(said, "replace"));
    }

    /// <summary>A model that makes up a setting should hear about it, or it believes that it worked.</summary>
    private static Outcome? Unknown(JsonElement said, string tool)
    {
        if (said.ValueKind != JsonValueKind.Object) return null;
        var known = Array.Find(All, one => one.Name == tool)!.Inputs;
        foreach (var one in said.EnumerateObject())
            if (!Array.Exists(known, input => input.Name == one.Name)) return new(false, $"There is no setting called '{one.Name}'. There are: {string.Join(", ", known.Select(input => input.Name))}.");
        if (said.TryGetProperty("replace", out var replace) && replace.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return new(false, "'replace' is either true or false.");
        return null;
    }

    private static Outcome? Settings(JsonElement said, Setting[] known, out Dictionary<string, string> settings)
    {
        settings = [];
        foreach (var setting in known)
        {
            if (!said.TryGetProperty(setting.Name, out var value) || value.ValueKind == JsonValueKind.Null) continue;
            if (setting.IsFlag)
            {
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return new(false, $"'{setting.Name}' is either true or false.");
                if (value.ValueKind == JsonValueKind.True) settings[setting.Name] = "";
            }
            else if (value.ValueKind is JsonValueKind.String or JsonValueKind.Number) settings[setting.Name] = value.ToString();
            else return new(false, $"'{setting.Name}' is a text.");
        }
        return null;
    }

    /// <summary>What a list of changes to a Word file holds, from the schema that programs use.</summary>
    private static JsonElement Edits
    {
        get
        {
            using var schema = JsonDocument.Parse(WordJson.Schema);
            return schema.RootElement.GetProperty("properties").GetProperty("edits").GetProperty("items").Clone();
        }
    }

    private static Outcome? Whole(JsonElement said, string name, out int? value)
    {
        value = null;
        if (said.ValueKind != JsonValueKind.Object || !said.TryGetProperty(name, out var its) || its.ValueKind == JsonValueKind.Null) return null;
        if (!int.TryParse(its.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return new(false, $"'{name}' is the number of a paragraph.");
        value = number;
        return null;
    }

    private static string? Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static bool Is(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}

/// <summary>Something that a tool wants to know.</summary>
internal sealed record Input(string Name, string Kind, string About)
{
    public string[]? Choices { get; init; }

    public bool IsNeeded { get; init; }

    /// <summary>The schema of what is in an array, when it is no list of files.</summary>
    public JsonElement? Items { get; init; }

    public void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject(Name);
        json.WriteString("type", Kind);
        json.WriteString("description", About);
        if (Choices is not null)
        {
            json.WriteStartArray("enum");
            foreach (var choice in Choices) json.WriteStringValue(choice);
            json.WriteEndArray();
        }
        if (Items is { } items)
        {
            json.WritePropertyName("items");
            items.WriteTo(json); // without the ends of lines, since every message is one line
        }
        else if (Kind == "array")
        {
            json.WriteStartObject("items");
            json.WriteString("type", "object");
            json.WriteStartObject("properties");
            new Input("file", "string", "Name of the file.").Write(json);
            new Input("pages", "string", "Which pages, such as 1-3,7,9-. Left out, all of them. 5-1 puts them the other way round.").Write(json);
            new Input("turn", "integer", "By how many degrees they are turned to the right: 90, 180 or 270.").Write(json);
            new Input("password", "string", "What opens it, if it is locked.").Write(json);
            new Input("name", "string", "What a bundle calls it, such as Contract of 3 March 2026. Left out, it is the name of the file.").Write(json);
            json.WriteEndObject();
            json.WriteStartArray("required");
            json.WriteStringValue("file");
            json.WriteEndArray();
            json.WriteBoolean("additionalProperties", false);
            json.WriteEndObject();
        }
        json.WriteEndObject();
    }
}
