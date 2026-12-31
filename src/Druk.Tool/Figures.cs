using System.Globalization;
using System.Text.Json;
using Druk.Charts;

namespace Druk.Tool;

/// <summary>Charts and codes to scan, written between fences in Markdown.</summary>
/// <param name="accent">Colour of the first series.</param>
/// <param name="language">In which numbers are written.</param>
/// <param name="problem">Tries to print a block, and says what is wrong with it.</param>
internal sealed class Figures(Colour accent, string language, Func<Block, string?> problem)
{
    private const int Most = 1000;

    private static readonly string[] Apart = ["cs", "da", "de", "fi", "fr", "nb", "nn", "no", "sk", "sv"]; // languages that write 12 % and not 12%

    private int _charts;

    /// <summary>The block that the text between fences asks for, or null when it is code after all.</summary>
    public Block? Make(string kind, string text, List<string> losses)
    {
        var name = kind.Trim().ToLowerInvariant() switch { "chart" => FormattableString.Invariant($"Chart {++_charts}"), "qr" => $"The QR code of '{text.Trim()}'", "barcode" => $"The barcode of '{text.Trim()}'", _ => null };
        if (name is null) return null;
        try
        {
            Block block = kind.Trim().ToLowerInvariant() switch
            {
                "chart" => Chart(text),
                "qr" => new QrCode(text.Trim()) { Description = "QR code: " + text.Trim() },
                _ => new Barcode(text.Trim()) { Description = "Barcode: " + text.Trim() },
            };
            return problem(block) is { } wrong ? throw new WrongException(wrong) : block;
        }
        catch (Exception wrong) when (wrong is WrongException or JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            losses.Add($"{name} is printed as the text it was written as: {wrong.Message}");
            return null;
        }
    }

    private Block Chart(string text)
    {
        using var json = JsonDocument.Parse(text, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new WrongException("It has to be a JSON object with kind, names and series.");
        var kind = Text(root, "kind")?.ToLowerInvariant() ?? "bars";
        if (kind is not ("bars" or "line" or "area" or "shares")) throw new WrongException($"There is no chart called '{kind}'. It is bars, line, area or shares.");
        Only(root, kind == "shares" ? ["kind", "names", "values", "series", "unit", "middle", "description"] : ["kind", "names", "series", "stacked", "sideways", "labels", "unit", "height", "target", "highlight", "description"]);
        var names = List(root, "names").Select(name => name.ValueKind == JsonValueKind.String ? name.GetString()! : name.GetRawText()).ToArray();
        var unit = Text(root, "unit");
        Func<double, string>? format = unit is null ? null : value => Write(value) + (unit == "%" && !Apart.Contains(language.Split('-')[0].ToLowerInvariant()) ? "" : "\u00A0") + unit;
        var description = Text(root, "description");
        var look = new Look { Colours = [accent, .. new Look().Colours.Where(colour => colour != accent)] };
        if (kind == "shares")
        {
            var values = root.TryGetProperty("values", out _) ? Numbers(root) : root.TryGetProperty("series", out var several) && several.ValueKind == JsonValueKind.Array && several.GetArrayLength() == 1 ? Numbers(several[0]) : throw new WrongException("Shares need names and values.");
            if (values.Length != names.Length) throw new WrongException($"There are {names.Length} names and {values.Length} values.");
            return new Shares([.. names.Zip(values, (name, value) => double.IsNaN(value) ? throw new WrongException($"'{name}' has no value.") : new Part(name, value))]) { Look = look, Format = format, Middle = Text(root, "middle"), Description = description };
        }
        var highlight = Text(root, "highlight") is { } name ? Array.IndexOf(names, name) is >= 0 and var place ? place : throw new WrongException($"'{name}', to be highlighted, is not among the names.") : -1;
        var series = List(root, "series").Select(one => One(one, Text(one, "kind")?.ToLowerInvariant() ?? kind)).ToArray();
        var limits = root.TryGetProperty("target", out var target) ? new[] { new Limit(Text(target, "name") ?? "", (target.ValueKind == JsonValueKind.Object ? Number(target, "value") : null) ?? throw new WrongException("The target needs a value that is a number.")) } : [];
        return new Chart(names, series)
        {
            Stacked = Is(root, "stacked"), Sideways = Is(root, "sideways"), Height = Number(root, "height"), Limits = limits, Look = look, Description = description,
            Labels = Text(root, "labels") switch { "all" => Labels.All, "none" => Labels.None, null or "key" => Labels.Key, var other => throw new WrongException($"The labels are key, all or none, not '{other}'.") },
            Format = format,
        };

        Series One(JsonElement one, string own)
        {
            Only(one, ["name", "values", "kind"]);
            var (said, values) = (Text(one, "name") ?? "", Numbers(one));
            if (values.Length != names.Length) throw new WrongException($"There are {names.Length} names and {values.Length} values of '{said}'.");
            return own switch
            {
                "line" => new Trend(said, values),
                "area" => new Trend(said, values) { Filled = true },
                "bars" => new Bars(said, values) { Highlight = highlight < 0 ? null : highlight },
                _ => throw new WrongException($"A series is bars, line or area, not '{own}'."),
            };
        }
    }

    /// <summary>A number as it is written in the language.</summary>
    private string Write(double value)
    {
        var text = value.ToString(Math.Abs(value) < 10_000 ? "0.##" : "#,0.##", CultureInfo.InvariantCulture); // as the axis does
        return language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? text : text.Replace(",", "\u00A0").Replace('.', ',');
    }

    /// <summary>What is not known is told, or whoever wrote it believes that it worked.</summary>
    private static void Only(JsonElement element, string[] known)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new WrongException("Every series is an object with a name and values.");
        foreach (var one in element.EnumerateObject()) if (!known.Contains(one.Name)) throw new WrongException($"'{one.Name}' is not known here. There may be: {string.Join(", ", known)}.");
    }

    private static string? Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static bool Is(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static JsonElement[] List(JsonElement element, string name) =>
        element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array ? throw new WrongException($"The list '{name}' is missing.")
        : list.GetArrayLength() is 0 or > Most ? throw new WrongException($"The list '{name}' has to have from 1 to {Most} entries.") : [.. list.EnumerateArray()];

    /// <summary>The values of a series. Null is a place without one.</summary>
    private static double[] Numbers(JsonElement element) => [.. List(element, "values").Select(value => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.Null => double.NaN,
        _ => throw new WrongException($"'{value.GetRawText()}' is not a number."),
    })];
}
