using System.Globalization;
using System.Text;
using Druk.Pdf;

namespace Druk.Signing;

/// <summary>
/// Values of PDF (ISO 32000-1, 7.3) as the bytes they are written in. Nothing is taken apart that does not have to change, so all else is copied as it is.
/// </summary>
internal static class Values
{
    private const int Deepest = 100;

    private static bool IsSpace(byte ch) => ch is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t' or (byte)'\f' or 0;

    private static bool IsRegular(byte ch) => !IsSpace(ch) && ch is not ((byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%');

    /// <summary>The next place that is neither room nor a comment, at most the end.</summary>
    public static int Skip(ReadOnlySpan<byte> text, int at)
    {
        for (; at < text.Length; at++)
        {
            if (text[at] == '%') while (at + 1 < text.Length && text[at + 1] is not ((byte)'\n' or (byte)'\r')) at++;
            else if (!IsSpace(text[at])) break;
        }
        return at;
    }

    /// <summary>The place after the value that starts here.</summary>
    public static int End(ReadOnlySpan<byte> text, int at)
    {
        Span<bool> open = stackalloc bool[Deepest]; // whether each thing around is a dictionary
        var depth = 0;
        do
        {
            at = Skip(text, at);
            if (at >= text.Length) throw NotSignedException.Damaged("a value has no end");
            var next = at + 1 < text.Length ? text[at + 1] : (byte)0;
            switch (text[at])
            {
                case (byte)'[':
                case (byte)'<' when next == '<':
                    if (depth == Deepest) throw NotSignedException.Damaged("its values stand in one another too deep");
                    open[depth++] = text[at] == '<';
                    at += text[at] == '<' ? 2 : 1;
                    break;
                case (byte)']' when depth > 0 && !open[depth - 1]:
                    depth--;
                    at++;
                    break;
                case (byte)'>' when next == '>' && depth > 0 && open[depth - 1]:
                    depth--;
                    at += 2;
                    break;
                case (byte)'(':
                    at = AfterText(text, at);
                    break;
                case (byte)'<':
                    var length = text[at..].IndexOf((byte)'>');
                    if (length < 0) throw NotSignedException.Damaged("a text has no end");
                    at += length + 1;
                    break;
                case (byte)'/':
                    at = AfterWord(text, at + 1);
                    break;
                default:
                    var end = AfterWord(text, at);
                    if (end == at) throw NotSignedException.Damaged("there is a mark where a value should be");
                    at = depth == 0 && Reference(text[at..], out var reference) is not null ? at + reference : end;
                    break;
            }
        }
        while (depth > 0);
        return at;
    }

    private static int AfterWord(ReadOnlySpan<byte> text, int at)
    {
        while (at < text.Length && IsRegular(text[at])) at++;
        return at;
    }

    private static int AfterText(ReadOnlySpan<byte> text, int at)
    {
        for (var depth = 0; at < text.Length; at++)
        {
            if (text[at] == '\\') at++;
            else if (text[at] == '(') depth++;
            else if (text[at] == ')' && --depth == 0) return at + 1;
        }
        throw NotSignedException.Damaged("a text has no end");
    }

    /// <summary>A whole number that starts right here, or nothing.</summary>
    public static int? Int(ReadOnlySpan<byte> text, out int end)
    {
        end = AfterWord(text, 0);
        return int.TryParse(text[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>The number of the object that the value here points to, or nothing when it is something else.</summary>
    public static int? Reference(ReadOnlySpan<byte> text, out int end)
    {
        if (Int(text, out end) is not { } number) return null;
        var at = Skip(text, end);
        if (Int(text[at..], out end) is not 0) return null; // a number is used once in files of Druk
        at = Skip(text, at + end);
        end = AfterWord(text, at);
        return text[at..end].SequenceEqual("R"u8) ? number : null;
    }

    public static int? Reference(ReadOnlyMemory<byte>? value) => value is { } known ? Reference(known.Span, out _) : null;

    /// <summary>The values in a list, at most so many.</summary>
    public static List<ReadOnlyMemory<byte>> List(ReadOnlyMemory<byte> value, int most)
    {
        var text = value.Span;
        if (text.Length == 0 || text[0] != '[') throw NotSignedException.Damaged("there is something else where a list should be");
        var items = new List<ReadOnlyMemory<byte>>();
        for (var at = Skip(text, 1); ; at = Skip(text, at))
        {
            if (at >= text.Length) throw NotSignedException.Damaged("a list has no end");
            if (text[at] == ']') return items;
            if (items.Count == most) throw NotSignedException.Unknown($"a list in it has over {most} entries");
            var end = End(text, at);
            items.Add(value[at..end]);
            at = end;
        }
    }

    /// <summary>A list with one more value at its end. It was read before, so it ends where its bytes do.</summary>
    public static byte[] Longer(ReadOnlyMemory<byte> list, string item)
    {
        if (list.Span is not [(byte)'[', .., (byte)']']) throw NotSignedException.Damaged("there is something else where a list should be");
        return [.. list.Span[..^1], (byte)' ', .. Encoding.Latin1.GetBytes(item), (byte)']'];
    }

    public static double Number(ReadOnlyMemory<byte> value) =>
        double.TryParse(value.Span, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && Math.Abs(number) < 1e6 ? number : throw NotSignedException.Damaged("there is something else where a number should be");
}

/// <summary>A dictionary: names and the bytes of their values, in their order.</summary>
internal sealed class Entries
{
    private readonly List<(string Name, ReadOnlyMemory<byte> Value)> _all = [];

    public static Entries Read(ReadOnlyMemory<byte> value, out int end)
    {
        const int Most = 1000;
        var text = value.Span;
        var entries = new Entries();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var at = Values.Skip(text, 0);
        if (!text[at..].StartsWith("<<"u8)) throw NotSignedException.Damaged("there is something else where a dictionary should be");
        for (at = Values.Skip(text, at + 2); ; at = Values.Skip(text, at))
        {
            if (text[at..].StartsWith(">>"u8))
            {
                end = at + 2;
                return entries;
            }
            if (at >= text.Length || text[at] != '/' || entries._all.Count == Most) throw NotSignedException.Damaged("a dictionary is broken");
            var after = Values.End(text, at);
            var name = Encoding.Latin1.GetString(text[(at + 1)..after]);
            if (!names.Add(name)) throw NotSignedException.Damaged($"a dictionary has two entries /{name}, and readers would not agree which one counts");
            at = Values.Skip(text, after);
            after = Values.End(text, at);
            entries._all.Add((name, value[at..after]));
            at = after;
        }
    }

    public ReadOnlyMemory<byte>? this[string name]
    {
        get
        {
            foreach (var (known, value) in _all) if (known == name) return value;
            return null;
        }
    }

    /// <summary>Whether it says something else than when it was read.</summary>
    public bool IsChanged { get; private set; }

    public void Set(string name, ReadOnlyMemory<byte> value)
    {
        IsChanged = true;
        var at = _all.FindIndex(entry => entry.Name == name);
        if (at < 0) _all.Add((name, value));
        else _all[at] = (name, value);
    }

    public void Set(string name, string value) => Set(name, Encoding.Latin1.GetBytes(value));

    public bool Is(string name, string value) => this[name] is { } known && known.Span.SequenceEqual(Encoding.Latin1.GetBytes(value));

    /// <summary>A whole number that has to be there.</summary>
    public int Int(string name) => this[name] is { } value && Values.Int(value.Span, out _) is { } number ? number : throw NotSignedException.Damaged($"/{name} is missing or no number");

    public byte[] Write()
    {
        var text = new ByteWriter(256).Text("<<");
        foreach (var (name, value) in _all) text.Byte((byte)'/').Text(name).Byte((byte)' ').Bytes(value.Span);
        return text.Text(">>").ToArray();
    }
}
