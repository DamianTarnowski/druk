using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Druk.Tool;

/// <summary>
/// Serves language models over standard input and output, one message of the Model Context Protocol on every line. Speaks its version of 2026-07-28, in which every
/// message stands by itself, and the ones before it, which begin with a greeting.
/// </summary>
internal sealed class Server(Files files, string version)
{
    private const string Newest = "2026-07-28", Meta = "io.modelcontextprotocol/";
    private const int Longest = 32 * 1024 * 1024;

    private static readonly string[] Older = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    private bool _greeted; // by a client of an older version

    private const string Instructions = "Makes PDF, Word and PNG files from Markdown, shows how their pages look, works on the pages of PDF files, and reads, changes and compares Word files that others have made. All files are in one folder; list_files says their names, and the other tools take them as they stand there. Nothing is fetched from a network.";

    /// <summary>Answers until the input ends.</summary>
    public void Run(Stream input, Stream output)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false), false, 65536);
        var line = new StringBuilder();
        var buffer = new char[65536];
        var tooLong = false;
        for (int count; (count = reader.Read(buffer)) > 0;)
            for (var rest = buffer.AsSpan(0, count); rest.Length > 0;)
            {
                var end = rest.IndexOf('\n');
                if (!tooLong) line.Append(end < 0 ? rest : rest[..end]);
                if (line.Length > Longest) (tooLong, line) = (true, new());
                if (end < 0) break;
                rest = rest[(end + 1)..];
                var answer = tooLong ? Wrong(null, -32600, "The message is too long.") : line.ToString().Trim() is { Length: > 0 } message ? Answer(message) : null;
                if (line.Capacity > 1 << 20) line = new();
                line.Clear();
                tooLong = false;
                Send(answer);
            }
        if (!tooLong && line.ToString().Trim() is { Length: > 0 } last) Send(Answer(last)); // without an end of the line

        void Send(byte[]? answer)
        {
            if (answer is null) return;
            output.Write(answer);
            output.WriteByte((byte)'\n');
            output.Flush();
        }
    }

    /// <summary>The answer to a message, or null when it wants none.</summary>
    internal byte[]? Answer(string message)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(message);
        }
        catch (JsonException)
        {
            return Wrong(null, -32700, "The message is not JSON.");
        }
        using (json)
        {
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Wrong(null, -32600, "The message is not a request.");
            JsonElement? id = root.TryGetProperty("id", out var number) && number.ValueKind is JsonValueKind.String or JsonValueKind.Number ? number : null;
            if (!root.TryGetProperty("method", out var said) || said.ValueKind != JsonValueKind.String) return root.TryGetProperty("result", out _) || root.TryGetProperty("error", out _) ? null : Wrong(id, -32600, "The message has no method.");
            if (id is null) return number.ValueKind == JsonValueKind.Undefined ? null : Wrong(null, -32600, "The id of a request is a text or a number."); // without one it only tells something
            var parameters = root.TryGetProperty("params", out var given) && given.ValueKind == JsonValueKind.Object ? given : default;
            try
            {
                return Answer(id.Value, said.GetString()!, parameters);
            }
            catch (Exception failed) when (failed is not OutOfMemoryException)
            {
                return Wrong(id, -32603, $"Something went wrong inside: {failed.Message}");
            }
        }
    }

    private byte[] Answer(JsonElement id, string method, JsonElement parameters)
    {
        if (method == "initialize")
        {
            _greeted = true;
            var wanted = Text(parameters, "protocolVersion");
            return Right(id, false, json =>
            {
                json.WriteString("protocolVersion", Older.Contains(wanted) ? wanted : Older[0]);
                Capabilities(json);
                json.WritePropertyName("serverInfo");
                Who(json);
                json.WriteString("instructions", Instructions);
            });
        }
        var meta = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("_meta", out var about) && about.ValueKind == JsonValueKind.Object ? about : default;
        var spoken = Text(meta, Meta + "protocolVersion");
        if (method == "ping" && spoken is null) return Right(id, false, _ => { });
        if (spoken is null && !_greeted) return Wrong(id, -32602, $"The request has no _meta with {Meta}protocolVersion, and there was no initialize before it.");
        if (spoken is not null && spoken != Newest)
            return Wrong(id, -32022, "Unsupported protocol version", json =>
            {
                json.WriteStartObject("data");
                json.WriteStartArray("supported");
                json.WriteStringValue(Newest);
                foreach (var older in Older) json.WriteStringValue(older);
                json.WriteEndArray();
                json.WriteString("requested", spoken);
                json.WriteEndObject();
            });
        var isNew = spoken is not null;
        if (isNew && (!meta.TryGetProperty(Meta + "clientCapabilities", out var able) || able.ValueKind != JsonValueKind.Object)) return Wrong(id, -32602, $"The request has no _meta with {Meta}clientCapabilities.");
        switch (method)
        {
            case "server/discover" when isNew:
                return Right(id, true, json =>
                {
                    json.WriteStartArray("supportedVersions");
                    json.WriteStringValue(Newest);
                    foreach (var older in Older) json.WriteStringValue(older);
                    json.WriteEndArray();
                    Capabilities(json);
                    json.WriteString("instructions", Instructions);
                    Fresh(json, "public");
                });
            case "tools/list":
                return Right(id, isNew, json =>
                {
                    json.WriteStartArray("tools");
                    foreach (var tool in Tools.All) tool.Write(json);
                    json.WriteEndArray();
                    if (isNew) Fresh(json, "public");
                });
            case "tools/call":
                var name = Text(parameters, "name");
                if (Array.Find(Tools.All, one => one.Name == name) is not { } wanted) return Wrong(id, -32602, $"There is no tool called '{name}'.");
                var arguments = parameters.TryGetProperty("arguments", out var said) && said.ValueKind == JsonValueKind.Object ? said : default;
                var outcome = wanted.Call(files, arguments);
                return Right(id, isNew, json =>
                {
                    json.WriteStartArray("content");
                    json.WriteStartObject();
                    json.WriteString("type", "text");
                    json.WriteString("text", outcome.Text);
                    json.WriteEndObject();
                    foreach (var picture in outcome.Pictures)
                    {
                        json.WriteStartObject();
                        json.WriteString("type", "image");
                        json.WriteBase64String("data", picture);
                        json.WriteString("mimeType", "image/png");
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    json.WriteBoolean("isError", !outcome.Done);
                });
            default: return Wrong(id, -32601, $"There is no method called '{method}'.");
        }
    }

    private static string? Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void Capabilities(Utf8JsonWriter json)
    {
        json.WriteStartObject("capabilities");
        json.WriteStartObject("tools");
        json.WriteEndObject();
        json.WriteEndObject();
    }

    /// <summary>For how long an answer stays true. What this server can do never changes while it runs.</summary>
    private static void Fresh(Utf8JsonWriter json, string scope)
    {
        json.WriteNumber("ttlMs", 3_600_000);
        json.WriteString("cacheScope", scope);
    }

    private void Who(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteString("name", "druk");
        json.WriteString("title", "Druk");
        json.WriteString("version", version);
        json.WriteEndObject();
    }

    private byte[] Right(JsonElement id, bool isNew, Action<Utf8JsonWriter> result) => Message(id, json =>
    {
        json.WriteStartObject("result");
        if (isNew) json.WriteString("resultType", "complete");
        result(json);
        if (isNew)
        {
            json.WriteStartObject("_meta");
            json.WritePropertyName(Meta + "serverInfo");
            Who(json);
            json.WriteEndObject();
        }
        json.WriteEndObject();
    });

    private static byte[] Wrong(JsonElement? id, int code, string message, Action<Utf8JsonWriter>? data = null) => Message(id, json =>
    {
        json.WriteStartObject("error");
        json.WriteNumber("code", code);
        json.WriteString("message", message);
        data?.Invoke(json);
        json.WriteEndObject();
    });

    private static byte[] Message(JsonElement? id, Action<Utf8JsonWriter> content)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("jsonrpc", "2.0");
            json.WritePropertyName("id");
            if (id is { } given) given.WriteTo(json);
            else json.WriteNullValue();
            content(json);
            json.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }
}
