using Druk.Pdf;
using System.Text.Json;
using Druk.Layout;
using Druk.Svg;

namespace Druk.Live;

/// <summary>A document as one version of the code makes it: its pages or what stands in their way.</summary>
internal sealed class View
{
    private readonly record struct Look(SvgPress? Press, string? Kind, string? Message, string? Details, PdfResult.Rejected? Refusal);

    private readonly PdfOptions _options;
    private readonly string _version;
    private readonly Document? _document;
    private readonly Look _failed;
    private readonly Look?[] _looks = new Look?[2]; // without lines around the blocks and with them

    private View(PdfOptions options, string version, Document? document, Look failed) => (_options, _version, _document, _failed) = (options, version, document, failed);

    public static View Of(Func<Document> make, PdfOptions options, string version)
    {
        try
        {
            return make() is { } document ? new(options, version, document, default) : new(options, version, null, new(null, "Nothing to show", "The template gave no document.", null, null));
        }
        catch (Exception problem) // whatever it is, the one who writes the template wants to see it
        {
            return new(options, version, null, Threw(problem));
        }
    }

    private static Look Threw(Exception problem) => new(null, problem.GetType().FullName, problem.Message, problem.ToString(), null);

    private Look Seen(bool blocks) => _looks[blocks ? 1 : 0] ??= See(blocks);

    private Look See(bool blocks)
    {
        if (_document is null) return _failed;
        try
        {
            var drawn = new Drawn();
            var result = Press.Print(_document, _options with { ShowBlocks = blocks }, CancellationToken.None, drawn);
            return result is PdfResult.Rejected refusal ? new(null, refusal.Reason.ToString(), refusal.Message, null, refusal) : new(new(drawn, _document, new() { ShowBlocks = blocks }), null, null, null, null);
        }
        catch (Exception problem) // from a marker, a footer or a canvas of the template
        {
            return Threw(problem);
        }
    }

    /// <summary>One page, counted from 1, or nothing when there is none.</summary>
    public byte[]? Page(int page, bool blocks, CancellationToken ct)
    {
        if (Seen(blocks).Press is not { } press || page < 1 || page > press.Count) return null;
        try
        {
            return press.Page(page - 1, press.Options.MaxBytes, ct);
        }
        catch (Exception problem) when (problem is RefusedException or Typography.DamagedFontException)
        {
            _looks[blocks ? 1 : 0] = new(null, problem is RefusedException { Reason: var reason } ? reason.ToString() : nameof(DocumentRejection.DamagedFont), problem.Message, null, null);
            return null;
        }
    }

    public byte[]? Pdf(CancellationToken ct)
    {
        try
        {
            return (_document?.ToPdf(_options, ct) as PdfResult.Done)?.Bytes;
        }
        catch (Exception problem) when (problem is not OperationCanceledException)
        {
            return null; // the page says what is wrong
        }
    }

    /// <summary>What the page in the browser has to know, as JSON.</summary>
    public byte[] Describe(bool blocks)
    {
        var look = Seen(blocks);
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteString("version", _version);
            json.WriteString("title", look.Press?.Title ?? "");
            json.WriteStartArray("pages");
            foreach (var (setup, _, _, _, _) in look.Press?.Sheets ?? [])
            {
                json.WriteStartArray();
                json.WriteNumberValue(Rounding.To(setup.Width, 2));
                json.WriteNumberValue(Rounding.To(setup.Height, 2));
                json.WriteEndArray();
            }
            json.WriteEndArray();
            json.WriteStartArray("problems");
            if (look.Refusal is { } refusal) foreach (var one in refusal.Others.Prepend(refusal)) Problem(one.Reason.ToString(), one.Message, one.Where, null);
            else if (look.Kind is { } kind) Problem(kind, look.Message, null, look.Details);
            json.WriteEndArray();
            json.WriteEndObject();

            void Problem(string kind, string? message, string? where, string? details)
            {
                json.WriteStartObject();
                json.WriteString("kind", kind);
                json.WriteString("message", message);
                json.WriteString("where", where);
                json.WriteString("details", details);
                json.WriteEndObject();
            }
        }
        return stream.ToArray();
    }
}
