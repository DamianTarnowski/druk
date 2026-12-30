namespace Druk.Pages;

/// <summary>
/// What drawing leaves open at its end (ISO 32000-1, 7.8.2). Something drawn after it has to be drawn as if it had not been there, whatever the program that
/// wrote it forgot to put back.
/// </summary>
internal sealed record Flow(byte[] Data, bool Mended, string Closing, HashSet<string> Names)
{
    public static Flow Read(byte[] data, Work work)
    {
        work.Add(data.Length);
        int depth = 0, marks = 0, at = 0, picture = -1, brackets = 0, bracket = 0;
        var inText = false;
        var end = data.Length;
        var names = new HashSet<string>(); // everything that is called by a name, and some more
        var known = names.GetAlternateLookup<ReadOnlySpan<char>>();
        Span<char> name = stackalloc char[128];
        var loose = new List<int>(); // where more is put back than was kept
        while (at < data.Length)
        {
            var start = at;
            var value = data[at++];
            if (Reader.IsSpace(value)) continue;
            switch (value)
            {
                case (byte)'%':
                    while (at < data.Length && data[at] is not ((byte)'\r' or (byte)'\n')) at++;
                    continue;
                case (byte)'(':
                    var open = 1;
                    for (; at < data.Length && open > 0; at++)
                    {
                        if (data[at] == '\\') at++;
                        else if (data[at] == '(') open++;
                        else if (data[at] == ')') open--;
                    }
                    if (open > 0) end = Math.Min(end, start);
                    continue;
                case (byte)'<' when at < data.Length && data[at] == '<':
                case (byte)'>':
                    if (at < data.Length && data[at] == value) at++;
                    continue;
                case (byte)'<':
                    while (at < data.Length && data[at] != '>') at++;
                    if (at++ == data.Length) end = Math.Min(end, start);
                    continue;
                case (byte)'[':
                    if (brackets++ == 0) bracket = start;
                    continue;
                case (byte)']':
                    if (brackets > 0) brackets--;
                    continue;
                case (byte)'/':
                    while (at < data.Length && !Reader.IsSpace(data[at]) && !Reader.IsDelimiter(data[at])) at++;
                    var called = data.AsSpan(start + 1, at - start - 1);
                    if (called.Length > 128 || called.Contains((byte)'#')) names.Add(new Reader(data, start, work).Next().AsName!);
                    else known.Add(name[..System.Text.Encoding.Latin1.GetChars(called, name)]);
                    continue;
                case (byte)')' or (byte)'{' or (byte)'}':
                    continue;
            }
            while (at < data.Length && !Reader.IsSpace(data[at]) && !Reader.IsDelimiter(data[at])) at++;
            if (value is >= (byte)'A' or (byte)'\'' or (byte)'"') brackets = 0; // an operator ends a list that was left open
            if (at - start > 3) continue;
            var word = data.AsSpan(start, at - start);
            if (word.Length == 1)
            {
                if (word[0] == 'q') depth++;
                else if (word[0] == 'Q' && depth-- == 0)
                {
                    depth = 0;
                    loose.Add(start);
                }
            }
            else if (word.SequenceEqual("BT"u8)) inText = true;
            else if (word.SequenceEqual("ET"u8)) inText = false;
            else if (word.SequenceEqual("BMC"u8) || word.SequenceEqual("BDC"u8)) marks++;
            else if (word.SequenceEqual("EMC"u8)) marks = Math.Max(0, marks - 1);
            else if (word.SequenceEqual("BI"u8)) picture = at;
            else if (word.SequenceEqual("ID"u8) && picture >= 0)
            {
                at = Picture(data, picture, start, at, work);
                if (at < 0) (at, end) = (data.Length, Math.Min(end, picture - 2));
                picture = -1;
            }
        }
        if (brackets > 0) end = Math.Min(end, bracket);
        var closing = new System.Text.StringBuilder();
        if (inText) closing.Append("ET ");
        for (; marks > 0 && closing.Length < 4000; marks--) closing.Append("EMC ");
        for (; depth > 0 && closing.Length < 8000; depth--) closing.Append("Q ");
        if (loose.Count == 0 && end == data.Length) return new(data, false, closing.ToString(), names);
        data = data[..end];
        foreach (var place in loose) if (place < end) data[place] = (byte)' ';
        return new(data, true, closing.ToString(), names);
    }

    /// <summary>The place after a picture that stands among the drawing, or -1 when it does not end.</summary>
    private static int Picture(byte[] data, int start, int end, int at, Work work)
    {
        at++; // one space, and then the picture
        var about = new Entries();
        var reader = new Reader(data.AsSpan(0, end), start, work);
        while (reader.Next().AsName is { } key) about.Set(key, reader.Next());
        Value Either(string brief, string full) => about.Has(brief) ? about[brief] : about[full];
        if (Either("F", "Filter").IsNull && Either("W", "Width").AsInteger is > 0 and < 1 << 24 and var width && Either("H", "Height").AsInteger is > 0 and < 1 << 24 and var height)
        {
            var mask = Either("IM", "ImageMask").AsBool;
            var colours = mask ? 1 : Either("CS", "ColorSpace").AsName switch { "G" or "DeviceGray" => 1, "RGB" or "DeviceRGB" => 3, "CMYK" or "DeviceCMYK" => 4, _ => Either("CS", "ColorSpace").AsArray is not null ? 1 : 0 };
            var size = (width * colours * (mask ? 1 : Either("BPC", "BitsPerComponent").AsInteger ?? 8) + 7) / 8 * height;
            if (size > 0 && size < data.Length - at)
            {
                var after = at + (int)size;
                while (after < data.Length && after < at + size + 4 && Reader.IsSpace(data[after])) after++;
                if (IsWord(data, after)) return after + 2;
            }
        }
        var perhaps = -1;
        for (var from = at; ;)
        {
            var next = data.AsSpan(Math.Min(from, data.Length)).IndexOf("EI"u8);
            work.Add((next < 0 ? data.Length : next) / 8 + 4);
            if (next < 0) return perhaps;
            from += next;
            if (Reader.IsSpace(data[from - 1]) && IsWord(data, from))
            {
                if (IsEnd(data, from)) return from + 2;
                if (perhaps < 0) perhaps = from + 2; // better than none
            }
            from += 2;
        }
    }

    private static bool IsWord(byte[] data, int at) => at + 2 <= data.Length && data[at] == 'E' && data[at + 1] == 'I' && (at + 2 == data.Length || Reader.IsSpace(data[at + 2]));

    /// <summary>Whether what comes after the word for the end of a picture reads as drawing, not as more of the picture.</summary>
    private static bool IsEnd(byte[] data, int at)
    {
        for (var i = at + 2; i < data.Length && i < at + 14; i++) if (data[i] is not (>= 32 and < 127) && !Reader.IsSpace(data[i]) || data[i] == 0) return false;
        return true;
    }
}
