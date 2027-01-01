using System.Globalization;
using System.Text.Json;

namespace Druk.AI;

/// <summary>What was found while an answer was read.</summary>
internal sealed class Findings
{
    private const int Most = 50;

    public List<DocumentProblem> Problems { get; } = [];

    public List<DocumentProblem> Notices { get; } = [];

    /// <summary>Whether there are so many problems that nobody needs to know of more.</summary>
    public bool Full => Problems.Count >= Most;

    public void Wrong(string path, string message)
    {
        if (!Full) Problems.Add(new(path, message));
    }

    public void Notice(string path, string message)
    {
        if (Notices.Count < Most) Notices.Add(new(path, message));
    }
}

/// <summary>The properties of an object in the answer. What is not known and what stands there twice is a problem, because it would be lost.</summary>
internal sealed class Fields
{
    private readonly Findings _findings;
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);

    private Fields(string path, Findings findings) => (Path, _findings) = (path, findings);

    public string Path { get; }

    /// <summary>The properties, or null when it is no object.</summary>
    public static Fields? Of(JsonElement element, string path, Findings findings, ReadOnlySpan<string> known)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            findings.Wrong(path, $"There has to be an object with {string.Join(", ", known)}, and there is {Kind(element)}.");
            return null;
        }
        var fields = new Fields(path, findings);
        foreach (var property in element.EnumerateObject())
        {
            if (findings.Full) break;
            var name = Name(property);
            if (!known.Contains(name)) findings.Wrong(path, $"The field '{Cut(name)}' is not known here, so what it says would be lost. There may be: {string.Join(", ", known)}.");
            else if (!fields._values.TryAdd(name, property.Value)) findings.Wrong($"{path}.{name}", "The field is there twice. Keep one.");
        }
        return fields;
    }

    private static string Name(JsonProperty property)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException) // half of a character
        {
            return "?";
        }
    }

    public static string Cut(string text) => text.Length > 60 ? text[..(char.IsHighSurrogate(text[59]) ? 59 : 60)] + "…" : text;

    public static string Kind(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "an object", JsonValueKind.Array => "a list", JsonValueKind.String => "a text", JsonValueKind.Number => "a number", JsonValueKind.Null => "null", _ => "true or false",
    };

    public bool Has(string name) => _values.TryGetValue(name, out var value) && value.ValueKind != JsonValueKind.Null;

    /// <summary>Whether something is said there that would be lost: more than an empty text or an empty list.</summary>
    public bool Says(string name) => Has(name) && _values[name] is var value && value.ValueKind switch { JsonValueKind.String => Text(name).Length > 0, JsonValueKind.Array => value.GetArrayLength() > 0, _ => true };

    /// <summary>A text, or an empty one when there is none. A number is taken as it was written.</summary>
    public string Text(string name) => _values.TryGetValue(name, out var value) ? Said(value, $"{Path}.{name}", _findings) : "";

    /// <summary>A text in one line without Markdown.</summary>
    public string Line(string name) => string.Join(' ', Text(name).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>A text that has to say something.</summary>
    public string Needed(string name)
    {
        var before = _findings.Problems.Count;
        var text = Text(name);
        if (_findings.Problems.Count == before && string.IsNullOrWhiteSpace(text) && (!Has(name) || _values[name].ValueKind == JsonValueKind.String)) _findings.Wrong($"{Path}.{name}", "This is empty, and it has to say something.");
        return text;
    }

    public static string Said(JsonElement value, string path, Findings findings)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null: return "";
            case JsonValueKind.Number: return value.GetRawText();
            case JsonValueKind.String:
                try
                {
                    return value.GetString()!;
                }
                catch (InvalidOperationException)
                {
                    findings.Wrong(path, "The text has half of a character in it: a \\u escape of a surrogate without its other half.");
                    return "";
                }
            default:
                findings.Wrong(path, $"There has to be a text, and there is {Kind(value)}.");
                return "";
        }
    }

    /// <summary>One of several words. Some models change small letters to capital ones.</summary>
    public string Choice(string name, string usual, params ReadOnlySpan<string> choices)
    {
        var said = Text(name).Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        if (said.Length == 0) return usual;
        if (choices.Contains(said)) return said;
        _findings.Wrong($"{Path}.{name}", $"There is no '{Cut(Text(name))}' here. It is one of: {string.Join(", ", choices)}.");
        return usual;
    }

    public bool Is(string name)
    {
        if (!Has(name)) return false;
        var value = _values[name];
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.ValueKind == JsonValueKind.True;
        if (value.ValueKind == JsonValueKind.String && Text(name).Trim() is var said && (said.Length == 0 || bool.TryParse(said, out _))) return said.Length > 0 && bool.Parse(said);
        _findings.Wrong($"{Path}.{name}", "There has to be true or false.");
        return false;
    }

    /// <summary>A whole number in a range.</summary>
    public int Whole(string name, int usual, int least, int most)
    {
        if (!Has(name)) return usual;
        var value = _values[name];
        var text = value.ValueKind is JsonValueKind.Number or JsonValueKind.String ? Text(name).Trim() : "?";
        if (text.Length == 0) return usual;
        if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most && number == decimal.Truncate(number)) return (int)number;
        _findings.Wrong($"{Path}.{name}", $"There has to be a whole number from {least} to {most}.");
        return usual;
    }

    /// <summary>The entries of a list with their paths. A single thing is taken for a list of one.</summary>
    public IEnumerable<(JsonElement Value, string Path)> List(string name)
    {
        if (!Has(name)) return [];
        var (value, path) = (_values[name], $"{Path}.{name}");
        if (value.ValueKind == JsonValueKind.String && value.ValueEquals("")) return []; // what does not apply is empty
        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select((one, index) => (one, FormattableString.Invariant($"{path}[{index}]"))) : [(value, path)];
    }

    /// <summary>A list that may not be empty.</summary>
    public IEnumerable<(JsonElement Value, string Path)> Some(string name)
    {
        if (!List(name).Any()) _findings.Wrong($"{Path}.{name}", "The list is empty. Put something in it, or leave the whole block out.");
        return List(name);
    }
}
