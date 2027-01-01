using System.Buffers;

namespace Druk.Pages;

/// <summary>
/// Reads objects from bytes (ISO 32000-1, 7.2 and 7.3), here a file, an unpacked object stream or the contents of a page. Mistakes are read over as well as
/// possible, because what matters may still be there: the end of the data ends whatever is open.
/// </summary>
internal ref struct Reader(ReadOnlySpan<byte> data, int at, Work work)
{
    private const int Deepest = 100;

    private static readonly SearchValues<byte> Regular = SearchValues.Create([.. Enumerable.Range(0, 256).Select(value => (byte)value).Where(value => !IsSpace(value) && !IsDelimiter(value))]);
    private static readonly SearchValues<byte> InText = SearchValues.Create("()\\\r"u8);
    private static readonly string?[] Known = new string?[1024]; // names met lately; a race only makes a string twice

    private readonly ReadOnlySpan<byte> _data = data;

    public int At { get; set; } = at;

    public readonly bool AtEnd => At >= _data.Length;

    public static bool IsSpace(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;

    public static bool IsDelimiter(byte value) => value is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    public static bool IsDigit(byte value) => value is >= (byte)'0' and <= (byte)'9';

    public void Skip()
    {
        var at = At;
        while (at < _data.Length)
        {
            var value = _data[at];
            if (value == '%')
            {
                var end = _data[at..].IndexOfAny((byte)'\r', (byte)'\n');
                at = end < 0 ? _data.Length : at + end;
            }
            else if (!IsSpace(value)) break;
            else at++;
        }
        Pass(at - At);
        At = at;
    }

    /// <summary>Counts what was passed over. The little that stands between two objects is counted with them.</summary>
    private readonly void Pass(int length)
    {
        if (length > 16) work.Add(length);
    }

    /// <summary>The next object with everything in it. At the end of the data and for a bracket too many it is a <see cref="Kind.Word"/>.</summary>
    public Value Next(int depth = 0)
    {
        var value = Piece(depth);
        if (value.Kind != Kind.Integer || At >= _data.Length || !IsSpace(_data[At])) return value;
        // Two whole numbers and an R make a reference.
        var before = At;
        Skip();
        var digits = At;
        while (At < _data.Length && IsDigit(_data[At])) At++;
        Pass(At - digits);
        if (At > digits)
        {
            Skip();
            if (At < _data.Length && _data[At] == 'R' && (At + 1 == _data.Length || IsSpace(_data[At + 1]) || IsDelimiter(_data[At + 1])))
            {
                At++;
                return Reference(value);
            }
        }
        At = before;
        return value;
    }

    private static Value Reference(Value number) => number.AsInteger is > 0 and <= int.MaxValue and var target ? Value.To((int)target) : default;

    /// <summary>The next object, or only the first number of a reference.</summary>
    private Value Piece(int depth)
    {
        Skip();
        var start = At;
        if (start >= _data.Length) return Value.Word("");
        switch (_data[start])
        {
            case (byte)'/':
                At++;
                return Value.Name(Name());
            case (byte)'(':
                return Value.Of(Text());
            case (byte)'<' when start + 1 < _data.Length && _data[start + 1] == '<':
                At += 2;
                return Dictionary(depth);
            case (byte)'<':
                return Value.Of(Hex());
            case (byte)'[':
                At++;
                return Array(depth);
            case (byte)'>' when start + 1 < _data.Length && _data[start + 1] == '>':
                At += 2;
                return Value.Word(">>");
            case (byte)']':
                At++;
                return Value.Word("]");
            case var other when IsDelimiter(other):
                At++;
                return Value.Word(((char)other).ToString());
            case var digit when IsDigit(digit) || digit is (byte)'-' or (byte)'+' or (byte)'.':
                return Number();
        }
        var length = _data[start..].IndexOfAnyExcept(Regular);
        if (length < 0) length = _data.Length - start;
        At += length;
        work.Add(length + 4);
        var word = _data.Slice(start, length);
        if (word.SequenceEqual("true"u8)) return Value.Of(true);
        if (word.SequenceEqual("false"u8)) return Value.Of(false);
        return word.SequenceEqual("null"u8) ? default : Value.Word(Latin(word[..Math.Min(length, 128)]));
    }

    private Value Dictionary(int depth)
    {
        work.Add(60);
        var entries = new Entries();
        if (depth >= Deepest) return default; // nobody writes such a thing in earnest
        while (true)
        {
            var before = At;
            var key = Piece(depth + 1);
            if (key.AsName is { } name)
            {
                before = At;
                var value = Next(depth + 1);
                if (value.AsWord is not { } said)
                {
                    work.Add(10);
                    entries.Set(name, value);
                    continue;
                }
                if (Ends(said, before)) break;
            }
            else if (key.AsWord is { } said && Ends(said, before)) break;
        }
        return Value.Of(entries);
    }

    private Value Array(int depth)
    {
        work.Add(60);
        if (depth >= Deepest) return default; // nobody writes such a thing in earnest
        var values = new List<Value>();
        while (true)
        {
            var before = At;
            var value = Piece(depth + 1);
            if (value.AsWord is { } said)
            {
                if (said == "R" && values.Count >= 2 && values[^1].Kind == Kind.Integer && values[^2].Kind == Kind.Integer)
                {
                    values.RemoveAt(values.Count - 1);
                    values[^1] = Reference(values[^1]);
                }
                else if (said == "]" || Ends(said, before)) return Value.Of(values);
                continue;
            }
            work.Add(10);
            values.Add(value);
        }
    }

    /// <summary>Whether a dictionary or an array ends here, by its bracket or because the object around it does. What comes next is then left where it is.</summary>
    private bool Ends(string word, int before)
    {
        if (word == ">>") return true;
        if (word is not ("" or "endobj" or "obj" or "stream" or "endstream" or "xref" or "trailer" or "startxref")) return false;
        At = before;
        return true;
    }

    private Value Number()
    {
        var start = At;
        bool negative = false, real = false;
        long whole = 0;
        double value = 0, unit = 1;
        while (At < _data.Length)
        {
            var next = _data[At];
            if (IsDigit(next))
            {
                if (real) value += (next - '0') * (unit /= 10);
                else if (whole < 100_000_000_000_000_000) whole = whole * 10 + (next - '0');
            }
            else if (next == '.' && !real) (real, value) = (true, 0);
            else if (next == '-' && At == start) negative = true;
            else if (next is not ((byte)'-' or (byte)'+' or (byte)'.')) break;
            At++;
        }
        var token = _data[start..At];
        work.Add(token.Length);
        if (!real) return Value.Of(negative ? -whole : whole);
        // .NET rounds as one should; what it does not read, such as 1.2-3, is put together from its digits.
        if (token.Length <= 64 && System.Buffers.Text.Utf8Parser.TryParse(token, out double exact, out var read) && read == token.Length && double.IsFinite(exact)) return Value.Of(exact);
        return Value.Of(negative ? -(whole + value) : whole + value);
    }

    private string Name()
    {
        var rest = _data[At..];
        var length = rest.IndexOfAnyExcept(Regular);
        if (length < 0) length = rest.Length;
        At += length;
        work.Add(length + 4);
        var name = rest[..length];
        if (!name.Contains((byte)'#')) return Latin(name);
        var decoded = new byte[length];
        var count = 0;
        for (var i = 0; i < length; i++)
        {
            if (name[i] == '#' && i + 2 < length && Digit(name[i + 1]) is >= 0 and var high && Digit(name[i + 2]) is >= 0 and var low)
            {
                decoded[count++] = (byte)(high << 4 | low);
                i += 2;
            }
            else decoded[count++] = name[i];
        }
        return Latin(decoded.AsSpan(0, count));
    }

    private static string Latin(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 24) return System.Text.Encoding.Latin1.GetString(bytes);
        uint hash = 17;
        foreach (var value in bytes) hash = hash * 31 + value;
        ref var place = ref Known[(hash ^ hash >> 10) & 1023];
        if (place is { } known && known.Length == bytes.Length)
        {
            var same = true;
            for (var i = 0; i < bytes.Length; i++) same &= known[i] == bytes[i];
            if (same) return known;
        }
        return place = System.Text.Encoding.Latin1.GetString(bytes);
    }

    public static int Digit(byte value) => value switch
    {
        >= (byte)'0' and <= (byte)'9' => value - '0',
        >= (byte)'a' and <= (byte)'f' => value - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => value - 'A' + 10,
        _ => -1,
    };

    private byte[] Hex()
    {
        var rest = _data[(At + 1)..];
        var end = rest.IndexOf((byte)'>');
        if (end < 0) end = rest.Length;
        At = Math.Min(_data.Length, At + end + 2);
        work.Add(end + 20);
        var bytes = new byte[(end + 1) / 2];
        var count = 0;
        foreach (var value in rest[..end])
        {
            if (Digit(value) is not (>= 0 and var digit)) continue;
            bytes[count / 2] |= (byte)(count % 2 == 0 ? digit << 4 : digit);
            count++;
        }
        return count == 2 * bytes.Length || (count + 1) / 2 == bytes.Length ? bytes : bytes[..((count + 1) / 2)];
    }

    private byte[] Text()
    {
        var start = ++At;
        var writer = new ArrayBufferWriter<byte>(32);
        for (var open = 1; At < _data.Length;)
        {
            var plain = _data[At..].IndexOfAny(InText);
            if (plain < 0) plain = _data.Length - At;
            writer.Write(_data.Slice(At, plain));
            At += plain;
            if (At >= _data.Length) break;
            var value = _data[At++];
            if (value == '(') open++;
            else if (value == ')' && --open == 0) break;
            else if (value == '\r')
            {
                if (At < _data.Length && _data[At] == '\n') At++;
                value = (byte)'\n';
            }
            else if (value == '\\')
            {
                if (At >= _data.Length) break;
                value = _data[At++];
                switch (value)
                {
                    case (byte)'n': value = (byte)'\n'; break;
                    case (byte)'r': value = (byte)'\r'; break;
                    case (byte)'t': value = (byte)'\t'; break;
                    case (byte)'b': value = (byte)'\b'; break;
                    case (byte)'f': value = (byte)'\f'; break;
                    case (byte)'\n': continue;
                    case (byte)'\r':
                        if (At < _data.Length && _data[At] == '\n') At++;
                        continue;
                    case >= (byte)'0' and <= (byte)'7':
                        var code = value - '0';
                        for (var i = 0; i < 2 && At < _data.Length && _data[At] is >= (byte)'0' and <= (byte)'7'; i++) code = code * 8 + (_data[At++] - '0');
                        value = (byte)code;
                        break;
                }
            }
            writer.Write([value]);
        }
        work.Add(At - start + 20);
        return writer.WrittenSpan.ToArray();
    }
}
