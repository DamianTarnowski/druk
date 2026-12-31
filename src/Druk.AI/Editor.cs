using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Druk.AI;

/// <summary>Changes the JSON of a document as a model says, and reads it anew. One is used for one answer.</summary>
internal sealed class Editor(DocumentLook look)
{
    private const int MostEdits = 1000;

    private const long MostWork = 200_000_000; // bytes that are written, over and over again for many changes in one block

    private static readonly string[] Heads = ["title", "subtitle", "language", "author", "date"];

    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, SkipValidation = true };

    private readonly Findings _findings = new();
    private long _work;

    /// <summary>A block of the new document.</summary>
    /// <param name="Json">What it says.</param>
    /// <param name="Path">Where the model has written it, or where it stood before.</param>
    /// <param name="Whole">Whether paths go on from there. The words of a change are only one text.</param>
    private sealed record Piece(byte[] Json, string Path, bool Whole = true);

    /// <summary>Rows or blocks that are taken out and put in.</summary>
    private sealed record Splice(int First, int Remove, IReadOnlyList<Piece> Pieces, string Path);

    public DocumentJsonResult Edit(string json, string edits)
    {
        try
        {
            return Made(json, edits);
        }
        catch (InvalidOperationException) // a text or a name with half of a character in it
        {
            return new DocumentJsonResult.Rejected([new("$", "There is half of a character in the document or in the changes: a \\u escape of a surrogate without its other half.")]) { Edits = true };
        }
    }

    private DocumentJsonResult Made(string json, string edits)
    {
        using var old = AnswerReader.Open(json, "blocks", new(), out var refused);
        if (old is null) return refused!;
        if (old.RootElement is not { ValueKind: JsonValueKind.Object } document || !document.TryGetProperty("blocks", out var before) || before.ValueKind != JsonValueKind.Array)
            return new DocumentJsonResult.Rejected([new("$", "There is no document that could be changed.")]) { Edits = true };
        using var said = AnswerReader.Open(edits, "edits", _findings, out refused);
        if (said is null) return refused! with { Edits = true };

        var blocks = before.EnumerateArray().Select((block, i) => new Piece(Bytes(block), At("$.blocks", i))).ToArray();
        var (count, was, lengths) = (blocks.Length, blocks.ToArray(), new Dictionary<int, int?>());
        var heads = new Dictionary<string, (string Value, string Path)>(StringComparer.Ordinal);
        var notes = new Dictionary<string, (string Text, string Path)>(StringComparer.OrdinalIgnoreCase);
        var (splices, rows) = (new List<Splice>(), new SortedDictionary<int, List<Splice>>());
        if (Fields.Of(said.RootElement, "$", _findings, ["edits"]) is { } fields)
            foreach (var (edit, path) in fields.List("edits"))
            {
                if (_findings.Full) break;
                if (path.EndsWith(At("", MostEdits), StringComparison.Ordinal))
                {
                    _findings.Wrong(path, $"There are more than {MostEdits} changes. Write whole blocks anew instead.");
                    break;
                }
                if (Fields.Of(edit, path, _findings, ["type", "block", "old", "new", "first", "remove", "rows", "blocks", "name", "value", "id", "text"]) is not { } one) continue;
                switch (one.Choice("type", "", "words", "rows", "blocks", "field", "note"))
                {
                    case "words":
                        if (Number(one, "block", count - 1) is { } which) blocks[which] = Words(blocks[which], one, which);
                        break;
                    case "rows":
                        if (Number(one, "block", count - 1) is not { } table) break;
                        if (!lengths.TryGetValue(table, out var length)) lengths[table] = length = Rows(was[table]);
                        if (length is not { } there)
                        {
                            _findings.Wrong(path + ".block", $"Block {table} is not a table.");
                            break;
                        }
                        if (Taken(one, "rows", "blocks", there) is not var (first, remove)) break;
                        if (!rows.TryGetValue(table, out var all)) rows[table] = all = [];
                        Add(all, new(first, remove, [.. one.List("rows").Select(row => new Piece(Cells(row.Value), row.Path))], path), "row");
                        break;
                    case "blocks":
                        if (Taken(one, "blocks", "rows", count) is not var (from, gone)) break;
                        Add(splices, new(from, gone, [.. one.List("blocks").Select(block => new Piece(Numberless(block.Value), block.Path))], path), "block");
                        break;
                    case "field":
                        var name = one.Choice("name", "", Heads);
                        if (name.Length == 0 && one.Text("name").Length == 0) _findings.Wrong(path + ".name", $"Say which field it is: {string.Join(", ", Heads)}.");
                        else if (name.Length > 0 && !heads.TryAdd(name, (one.Text("value"), path + ".value"))) _findings.Wrong(path, $"There are two changes of the {name}. Keep one.");
                        break;
                    case "note":
                        if (AnswerReader.Bare(one.Line("id")) is not { Length: > 0 } id) _findings.Wrong(path + ".id", "Say which note it is, or give the new one a short name, such as n1.");
                        else if (!notes.TryAdd(id, (one.Needed("text"), path))) _findings.Wrong(path, $"There are two changes of the note '{Fields.Cut(id)}'. Keep one.");
                        break;
                    default:
                        if (!one.Has("type")) _findings.Wrong(path + ".type", "Say what kind of change it is: words, rows, blocks, field or note.");
                        break;
                }
            }
        foreach (var (table, all) in rows)
        {
            if (_findings.Full || _findings.Problems.Count > 0) break;
            if (!blocks[table].Whole) Unspoilt(was[table], blocks[table], all);
            blocks[table] = Woven(blocks[table], all);
        }
        foreach (var splice in splices)
            for (var i = splice.First; i < splice.First + splice.Remove; i++)
                if (!blocks[i].Whole || rows.ContainsKey(i)) _findings.Wrong(splice.Path, $"Block {i} is taken out here, and another change alters it. Keep one of the two.");
        if (_findings.Problems.Count > 0) return new DocumentJsonResult.Rejected(_findings.Problems) { Edits = true };

        var made = Joined(blocks, splices);
        var (text, noted) = Whole(document, made, heads, notes);
        var result = new AnswerReader(look, path => Named(path, made, heads, noted)).Read(text);
        return result switch
        {
            DocumentJsonResult.Rejected wrong => wrong with { Edits = true },
            DocumentJsonResult.Done done when _findings.Notices.Count > 0 => done with { Notices = [.. _findings.Notices, .. done.Notices] },
            _ => result,
        };
    }

    private static string At(string path, int index) => string.Create(CultureInfo.InvariantCulture, $"{path}[{index}]");

    private int? Number(Fields fields, string name, int most)
    {
        if (most < 0)
        {
            _findings.Wrong($"{fields.Path}.{name}", "There is nothing yet that has a number.");
            return null;
        }
        if (!fields.Has(name))
        {
            _findings.Wrong($"{fields.Path}.{name}", $"There has to be a whole number from 0 to {most}.");
            return null;
        }
        var wrong = _findings.Problems.Count;
        var number = fields.Whole(name, 0, 0, most);
        return _findings.Problems.Count == wrong ? number : null;
    }

    /// <summary>What a change takes out of a list with so many entries.</summary>
    /// <param name="fields">The change.</param>
    /// <param name="name">Where it says what comes instead.</param>
    /// <param name="other">Where another kind of change says that. What stands there would be lost.</param>
    /// <param name="count">How many entries there are.</param>
    private (int First, int Remove)? Taken(Fields fields, string name, string other, int count)
    {
        if (Number(fields, "first", count) is not { } first) return null;
        var wrong = _findings.Problems.Count;
        var remove = fields.Whole("remove", 0, 0, count - first);
        if (fields.List(other).Any()) _findings.Wrong($"{fields.Path}.{other}", $"A change of the type {name} has no {other}. Put what comes into {name}, or make it a change of the type {other}.");
        else if (_findings.Problems.Count == wrong && remove == 0 && !fields.List(name).Any()) _findings.Wrong(fields.Path, $"This change takes nothing out and puts nothing in. Say in remove how many {name} go, or in {name} what comes, or leave the change out.");
        return _findings.Problems.Count == wrong ? (first, remove) : null;
    }

    /// <summary>Tells of words that were changed in a row that goes, because then nobody would see them.</summary>
    private void Unspoilt(Piece before, Piece now, List<Splice> splices)
    {
        using var old = JsonDocument.Parse(before.Json);
        using var made = JsonDocument.Parse(now.Json);
        var (rows, others) = (old.RootElement.GetProperty("rows").EnumerateArray().ToArray(), made.RootElement.GetProperty("rows").EnumerateArray().ToArray());
        foreach (var splice in splices)
            for (var i = splice.First; i < splice.First + splice.Remove; i++)
                if (rows[i].GetRawText() != others[i].GetRawText()) _findings.Wrong(splice.Path, $"Row {i} is taken out here, and {now.Path[..^4]} changes words in it. Keep one of the two.");
    }

    private void Add(List<Splice> all, Splice one, string what)
    {
        foreach (var other in all)
            if (one.Remove > 0 && other.Remove > 0 && one.First < other.First + other.Remove && other.First < one.First + one.Remove
                || one.Remove > 0 && other.Remove == 0 && other.First > one.First && other.First < one.First + one.Remove || other.Remove > 0 && one.Remove == 0 && one.First > other.First && one.First < other.First + other.Remove)
            {
                _findings.Wrong(one.Path, $"This change and {other.Path} are about the same {what}s. Make one of the two.");
                return;
            }
        all.Add(one);
    }

    private byte[] Bytes(JsonElement element) => Written(json => element.WriteTo(json));

    private byte[] Written(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, Plain)) write(json);
        _work += buffer.WrittenCount;
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>A block as a model writes it. Some copy its number too, which says nothing in the new document.</summary>
    private byte[] Numberless(JsonElement block) => block.ValueKind != JsonValueKind.Object ? Bytes(block) : Written(json =>
    {
        json.WriteStartObject();
        foreach (var property in block.EnumerateObject())
        {
            if (property.NameEquals("block")) continue;
            if (property.NameEquals("rows") && property.Value.ValueKind == JsonValueKind.Array)
            {
                json.WriteStartArray("rows");
                foreach (var row in property.Value.EnumerateArray()) json.WriteRawValue(Cells(row), true);
                json.WriteEndArray();
            }
            else property.WriteTo(json);
        }
        json.WriteEndObject();
    });

    /// <summary>The cells of a row, which <see cref="Numbered"/> gives its number.</summary>
    private byte[] Cells(JsonElement row) => Bytes(row.ValueKind == JsonValueKind.Object && row.TryGetProperty("cells", out var cells) ? cells : row);

    /// <summary>Puts some words of a block into other ones.</summary>
    private Piece Words(Piece piece, Fields fields, int number)
    {
        var (old, now) = (fields.Needed("old"), fields.Text("new"));
        if (old.Length == 0) return piece;
        if (_work > MostWork)
        {
            _findings.Wrong(fields.Path, "There are too many changes in long blocks. Write the block anew instead.");
            return piece;
        }
        using var block = JsonDocument.Parse(piece.Json);
        var times = 0;
        var made = Written(json => Copy(json, block.RootElement, ""));
        if (times == 1) return new(made, fields.Path + ".new", Whole: false);
        _findings.Wrong(fields.Path + ".old", times == 0 ? $"These words do not stand in one text or cell of block {number}. Copy them exactly as they stand there now, or take another block."
            : $"These words stand in block {number} {(times < 100 ? times.ToString(CultureInfo.InvariantCulture) : "more than 100")} times. Take more of the words around them, so that only one place is meant, or write the block anew.");
        return piece;

        void Copy(Utf8JsonWriter json, JsonElement element, string name)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    json.WriteStartObject();
                    foreach (var property in element.EnumerateObject())
                    {
                        json.WritePropertyName(property.Name);
                        Copy(json, property.Value, property.Name);
                    }
                    json.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    json.WriteStartArray();
                    foreach (var one in element.EnumerateArray()) Copy(json, one, name);
                    json.WriteEndArray();
                    break;
                case JsonValueKind.String or JsonValueKind.Number when name is not ("type" or "kind" or "style" or "tone" or "align" or "id" or "level"):
                    var text = element.ValueKind == JsonValueKind.Number ? element.GetRawText() : element.GetString()!;
                    var before = times;
                    for (var at = 0; times < 100 && (at = text.IndexOf(old, at, StringComparison.Ordinal)) >= 0; at += old.Length) times++;
                    if (times != 1 || before == 1) element.WriteTo(json); // what stands there several times is not changed at all
                    else if (element.ValueKind == JsonValueKind.Number && decimal.TryParse(text.Replace(old, now, StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) json.WriteNumberValue(number);
                    else json.WriteStringValue(text.Replace(old, now, StringComparison.Ordinal));
                    break;
                default:
                    element.WriteTo(json);
                    break;
            }
        }
    }

    /// <summary>How many rows a table has. Nothing when it is no table.</summary>
    private static int? Rows(Piece block)
    {
        using var json = JsonDocument.Parse(block.Json);
        return json.RootElement is { ValueKind: JsonValueKind.Object } table && table.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array ? rows.GetArrayLength() : null;
    }

    /// <summary>A table with some of its rows taken out and others put in.</summary>
    private Piece Woven(Piece block, List<Splice> splices)
    {
        using var table = JsonDocument.Parse(block.Json);
        var made = Written(json =>
        {
            json.WriteStartObject();
            foreach (var property in table.RootElement.EnumerateObject())
            {
                if (!property.NameEquals("rows"))
                {
                    property.WriteTo(json);
                    continue;
                }
                json.WriteStartArray("rows");
                foreach (var row in Joined([.. property.Value.EnumerateArray().Select(row => new Piece(Encoding.UTF8.GetBytes(row.GetRawText()), ""))], splices)) json.WriteRawValue(row.Json, true);
                json.WriteEndArray();
            }
            json.WriteEndObject();
        });
        return new(made, splices[0].Path, Whole: false);
    }

    private static List<Piece> Joined(Piece[] old, List<Splice> splices)
    {
        var made = new List<Piece>();
        var gone = new bool[old.Length];
        foreach (var splice in splices) gone.AsSpan(splice.First, splice.Remove).Fill(true);
        var coming = splices.ToLookup(splice => splice.First);
        for (var i = 0; i <= old.Length; i++)
        {
            foreach (var splice in coming[i]) made.AddRange(splice.Pieces);
            if (i < old.Length && !gone[i]) made.Add(old[i]);
        }
        return made;
    }

    /// <summary>The JSON of the new document, and where each of its notes comes from.</summary>
    private (string Json, List<string> Notes) Whole(JsonElement document, List<Piece> blocks, Dictionary<string, (string Value, string Path)> heads, Dictionary<string, (string Text, string Path)> notes)
    {
        var paths = new List<string>();
        var made = Written(json =>
        {
            json.WriteStartObject();
            foreach (var name in Heads)
                if (heads.TryGetValue(name, out var head)) json.WriteString(name, head.Value);
                else if (document.TryGetProperty(name, out var value))
                {
                    json.WritePropertyName(name);
                    value.WriteTo(json);
                }
            json.WriteStartArray("blocks");
            foreach (var block in blocks) json.WriteRawValue(block.Json, true);
            json.WriteEndArray();
            json.WriteStartArray("notes");
            var left = new Dictionary<string, (string Text, string Path)>(notes, StringComparer.OrdinalIgnoreCase);
            var before = document.TryGetProperty("notes", out var all) && all.ValueKind == JsonValueKind.Array ? all.EnumerateArray().ToArray() : [];
            var named = before.Length > 0 ? References(blocks) : [];
            foreach (var (i, note) in before.Index())
            {
                var id = note.ValueKind == JsonValueKind.Object && note.TryGetProperty("id", out var said) && said.ValueKind == JsonValueKind.String ? AnswerReader.Bare(said.GetString()!) : "";
                if (left.Remove(id, out var other)) Note(id, other.Text, other.Path);
                else if (id.Length == 0 || named.Contains(id))
                {
                    note.WriteTo(json);
                    paths.Add(At("$.notes", i));
                }
            }
            foreach (var (id, note) in left) Note(id, note.Text, note.Path);
            json.WriteEndArray();
            json.WriteEndObject();

            void Note(string id, string text, string path)
            {
                json.WriteStartObject();
                json.WriteString("id", id);
                json.WriteString("text", text);
                json.WriteEndObject();
                paths.Add(path);
            }
        });
        return (Encoding.UTF8.GetString(made), paths);
    }

    /// <summary>The ids of all notes and sources that the texts of the blocks refer to.</summary>
    private static HashSet<string> References(List<Piece> blocks)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var block in blocks)
        {
            using var json = JsonDocument.Parse(block.Json);
            Look(json.RootElement);
        }
        return found;

        void Look(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object) foreach (var property in element.EnumerateObject()) Look(property.Value);
            else if (element.ValueKind == JsonValueKind.Array) foreach (var one in element.EnumerateArray()) Look(one);
            else if (element.ValueKind == JsonValueKind.String && element.GetString() is { } text)
                for (var at = 0; (at = text.IndexOf("[^", at, StringComparison.Ordinal)) >= 0; at += 2)
                    if (text.IndexOf(']', at) is > 0 and var end && end - at < 400) found.Add(AnswerReader.Bare(text[at..(end + 1)]));
        }
    }

    /// <summary>Where the model has written what stands at a path of the new document.</summary>
    private static string Named(string path, List<Piece> blocks, Dictionary<string, (string Value, string Path)> heads, List<string> notes)
    {
        if (Index("$.blocks[") is var (block, rest) && block < blocks.Count) return blocks[block].Whole ? blocks[block].Path + rest : blocks[block].Path;
        if (Index("$.notes[") is var (note, after) && note < notes.Count) return notes[note] + after;
        return path.StartsWith("$.", StringComparison.Ordinal) && heads.TryGetValue(path[2..], out var head) ? head.Path : path;

        (int Index, string After)? Index(string list)
        {
            if (!path.StartsWith(list, StringComparison.Ordinal) || path.IndexOf(']', list.Length) is not (>= 0 and var end)) return null;
            return int.TryParse(path.AsSpan(list.Length, end - list.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? (index, path[(end + 1)..]) : null;
        }
    }

    /// <summary>The JSON of a document with the numbers of its blocks and of the rows of its tables.</summary>
    public static string? Numbered(string text)
    {
        try
        {
            return Counted(text);
        }
        catch (InvalidOperationException) // half of a character, as above
        {
            return null;
        }
    }

    private static string? Counted(string text)
    {
        using var document = AnswerReader.Open(text, "blocks", new(), out _);
        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("blocks", out var blocks) || blocks.ValueKind != JsonValueKind.Array) return null;
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, Plain))
        {
            json.WriteStartObject();
            foreach (var property in root.EnumerateObject())
            {
                if (!property.NameEquals("blocks"))
                {
                    property.WriteTo(json);
                    continue;
                }
                json.WriteStartArray("blocks");
                foreach (var (i, block) in blocks.EnumerateArray().Index())
                {
                    if (block.ValueKind != JsonValueKind.Object)
                    {
                        block.WriteTo(json);
                        continue;
                    }
                    json.WriteStartObject();
                    json.WriteNumber("block", i);
                    foreach (var part in block.EnumerateObject())
                    {
                        if (!part.NameEquals("rows") || part.Value.ValueKind != JsonValueKind.Array)
                        {
                            part.WriteTo(json);
                            continue;
                        }
                        json.WriteStartArray("rows");
                        foreach (var (at, row) in part.Value.EnumerateArray().Index())
                        {
                            json.WriteStartObject();
                            json.WriteNumber("row", at);
                            json.WritePropertyName("cells");
                            row.WriteTo(json);
                            json.WriteEndObject();
                        }
                        json.WriteEndArray();
                    }
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
