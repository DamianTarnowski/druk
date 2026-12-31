using System.Buffers;
using System.Text;

namespace Druk.AI;

/// <summary>What makes some text different from the rest. The order is the one in which marks of equal length stand in one another, from the outside.</summary>
[Flags]
internal enum Marks { None = 0, Strike = 1, Bold = 2, Italic = 4, Raised = 8, Lowered = 16, Code = 32 }

/// <summary>A piece of a line. Of its three kinds it has text, or a link with pieces of its own, or something that is written as it is.</summary>
/// <param name="Text">The words, or what stands for a note, a picture or a formula.</param>
/// <param name="Marks">How they look. Of a link: what all of it has in common.</param>
internal readonly record struct Bit(string Text, Marks Marks)
{
    /// <summary>Where a link leads.</summary>
    public string? Target { get; init; }

    /// <summary>What stands in a link.</summary>
    public List<Bit>? Inside { get; init; }

    /// <summary>What is written for something that is no text, such as <c>[^1]</c>.</summary>
    public string? Written { get; init; }

    /// <summary>Whether it is new or gone since another version. Written in signs of its own before a line is made of it.</summary>
    public ChangeKind? Change { get; init; }

    /// <summary>The remark on it, which is written in signs of its own too.</summary>
    public Comment? About { get; init; }
}

/// <summary>Where a line stands: on the page, where it may be broken and its beginning may make it a list, somewhere in one line, or in the cell of a table, where bars count too.</summary>
internal enum Room { Page, Line, Cell }

/// <summary>
/// Writes the pieces of a line as Markdown. The rules for what is emphasis and what is a star are long and look at both sides, so nothing here tries to foresee them: the line is written in the
/// way that is nicest to read, read again, and written more carefully when something else came out.
/// </summary>
/// <param name="read">Reads a line again. Nothing when it is no line any more.</param>
internal sealed class Lines(Func<string, List<Bit>?> read)
{
    private enum Care { Little, Backslashes, Numbers }

    private static readonly (Care Care, char Slanted, Marks Kept)[] Ways =
    [
        (Care.Little, '*', ~Marks.None), (Care.Backslashes, '*', ~Marks.None), (Care.Little, '_', ~Marks.None), (Care.Backslashes, '_', ~Marks.None), (Care.Numbers, '*', ~Marks.None), (Care.Numbers, '_', ~Marks.None),
        (Care.Backslashes, '*', ~(Marks.Italic | Marks.Strike)), (Care.Little, '*', Marks.Code), (Care.Backslashes, '*', Marks.Code), (Care.Numbers, '*', Marks.Code), (Care.Numbers, '*', Marks.None),
    ];

    private static readonly Marks[] Each = [Marks.Strike, Marks.Bold, Marks.Italic, Marks.Raised, Marks.Lowered];

    private Care _care;
    private char _slanted;
    private Room _room;

    /// <summary>Writes a line.</summary>
    /// <param name="bits">The pieces.</param>
    /// <param name="room">Where it stands.</param>
    /// <param name="before">What stands before it in the same line when it is read again, such as <c># </c>.</param>
    public string Write(List<Bit> bits, Room room, string before = "")
    {
        _room = room;
        bits = Neat(bits);
        if (bits.Count == 0) return "";
        var wanted = Sign(bits);
        if (wanted.Length == 0) return room == Room.Cell ? string.Concat(Enumerable.Repeat("<br>", bits.Sum(bit => bit.Text.Count(c => c == '\n')))) : "";
        var text = "";
        foreach (var (care, slanted, kept) in Ways)
        {
            (_care, _slanted) = (care, slanted);
            var line = new StringBuilder();
            Add(line, kept == ~Marks.None ? bits : Neat(Without(bits, kept)), Marks.None);
            text = line.ToString().TrimEnd(' ');
            if (read(before + text) is { } again && Sign(Neat(kept == ~Marks.None ? again : Without(again, kept))) == (kept == ~Marks.None ? wanted : Sign(Neat(Without(bits, kept))))) break;
        }
        return text;
    }

    /// <summary>Whether something looks the same with a mark and without.</summary>
    private static bool Follows(Bit bit) => bit is { Written: not null, Text: ['^' or '$', ..] };

    private static List<Bit> Without(List<Bit> bits, Marks kept) => bits.ConvertAll(bit => bit with { Marks = bit.Marks & kept, Inside = bit.Inside is null ? null : Without(bit.Inside, kept) });

    /// <summary>Joins neighbours that look alike, and takes the marks from spaces at the edges of marked words, where Markdown does not allow them.</summary>
    private static List<Bit> Neat(List<Bit> bits)
    {
        var parts = new List<Bit>(bits.Count);
        foreach (var bit in bits)
        {
            if (bit.Inside is not null)
            {
                var inside = Neat(bit.Inside);
                if (inside.Count > 0) parts.Add(bit with { Inside = inside, Marks = inside.Aggregate(~Marks.Code, (common, one) => common & one.Marks) });
                continue;
            }
            if (bit.Written is not null || bit.Marks == Marks.None || (bit.Marks & Marks.Code) != 0)
            {
                Put(bit);
                continue;
            }
            var (start, end) = (0, bit.Text.Length);
            while (start < end && char.IsWhiteSpace(bit.Text[start])) start++;
            while (end > start && char.IsWhiteSpace(bit.Text[end - 1])) end--;
            Put(new(bit.Text[..start], Marks.None));
            Put(bit with { Text = bit.Text[start..end] });
            Put(new(bit.Text[end..], Marks.None));
        }
        // Between two words with the same mark a space has it too, and a note or a formula, so that it does not end there.
        for (var i = 0; i < parts.Count; i++)
        {
            var end = i;
            while (end < parts.Count && Between(parts[end])) end++;
            if (end == i) continue;
            var common = i == 0 || end == parts.Count ? Marks.None : parts[i - 1].Marks & parts[end].Marks & ~Marks.Code;
            for (; i < end; i++) parts[i] = parts[i] with { Marks = common };
        }
        var joined = new List<Bit>(parts.Count);
        var words = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            var bit = parts[i];
            if (bit.Inside is not null || bit.Written is not null || i + 1 >= parts.Count || !Alike(bit, parts[i + 1]))
            {
                joined.Add(bit);
                continue;
            }
            words.Clear().Append(bit.Text);
            while (i + 1 < parts.Count && Alike(bit, parts[i + 1])) words.Append(parts[++i].Text);
            joined.Add(bit with { Text = words.ToString() });
        }
        return joined;

        void Put(Bit bit)
        {
            if (bit.Text.Length > 0 || bit.Written is not null) parts.Add(bit);
        }

        static bool Between(Bit bit) => bit.Inside is null && (Follows(bit) || bit is { Marks: Marks.None, Written: null } && string.IsNullOrWhiteSpace(bit.Text));

        static bool Alike(Bit one, Bit other) => other.Inside is null && other.Written is null && one.Marks == other.Marks;
    }

    /// <summary>A line in a form in which two that say the same are the same: spaces count once and have no look.</summary>
    private static string Sign(List<Bit> bits)
    {
        var sign = new StringBuilder();
        var (marks, target) = (Marks.None, "");
        var (breaks, space) = (0, false); // since the last sign
        Walk(bits, "");
        return sign.ToString();

        void Walk(List<Bit> part, string link)
        {
            foreach (var bit in part)
                if (bit.Inside is not null) Walk(bit.Inside, bit.Target!.StartsWith('#') || Same(bit) ? "" : bit.Target); // an address may become a link to itself
                else if (bit.Written is not null) Say(bit.Text, Follows(bit) ? marks : bit.Marks & ~Marks.Code, link);
                else foreach (var c in bit.Text)
                {
                    if (c == '\n') breaks++;
                    else if (c == ' ') space = true;
                    else Say(new(c, 1), bit.Marks, link);
                }
        }

        void Say(string text, Marks now, string link)
        {
            if (breaks > 0) sign.Append('\n', breaks);
            else if (space && sign.Length > 0) sign.Append(' ');
            (breaks, space) = (0, false);
            if (now != marks) sign.Append('\u0002').Append((int)now).Append('\u0003');
            if (link != target) sign.Append('\u0002').Append(link).Append('\u0003'); // once, for an address can be long
            (marks, target) = (now, link);
            sign.Append(text);
        }
    }

    private static string Words(List<Bit> bits) => string.Concat(bits.Select(bit => bit.Text));

    /// <summary>Whether a link shows the address it leads to.</summary>
    private static bool Same(Bit link) => link.Inside!.TrueForAll(bit => bit.Written is null) && Words(link.Inside) is var words && (words == link.Target || link.Target == "mailto:" + words || link.Target == "http://" + words);

    private void Add(StringBuilder line, List<Bit> bits, Marks outside)
    {
        // How far each mark goes on from every piece, so that the one that ends last is opened first.
        var last = new int[Each.Length, bits.Count + 1];
        for (var mark = 0; mark < Each.Length; mark++)
            for (var i = bits.Count - 1; i >= 0; i--) last[mark, i] = (bits[i].Marks & Each[mark]) == 0 ? 0 : last[mark, i + 1] + 1;
        var open = new List<int>();
        for (var i = 0; i < bits.Count; i++)
        {
            var wanted = bits[i].Marks & ~outside;
            while (open.Exists(mark => (wanted & Each[mark]) == 0)) Close();
            var bit = bits[i];
            if (bit is { Inside: null, Written: null } && (bit.Marks & Marks.Code) == 0 && bit.Text.AsSpan().IndexOfAnyExcept(' ', '\n') is not 0 and var spaces)
            {
                // Nothing can open before a space.
                Text(line, spaces < 0 ? bit.Text : bit.Text[..spaces], spaces < 0 && i == bits.Count - 1);
                if (spaces < 0) continue;
                bit = bit with { Text = bit.Text[spaces..] };
            }
            foreach (var mark in Enumerable.Range(0, Each.Length).Where(mark => (wanted & Each[mark]) != 0 && !open.Contains(mark)).OrderByDescending(mark => last[mark, i]).ToArray())
            {
                line.Append(Sign(mark, opens: true));
                open.Add(mark);
            }
            if (bit.Inside is not null) Link(line, bit, outside | wanted);
            else if (bit.Written is not null) line.Append(_room == Room.Cell ? bit.Written.Replace("|", "\\|", StringComparison.Ordinal) : bit.Written);
            else if ((bit.Marks & Marks.Code) != 0) Code(line, bit.Text, i == bits.Count - 1);
            else Text(line, bit.Text, i == bits.Count - 1);
        }
        while (open.Count > 0) Close();

        void Close()
        {
            line.Append(Sign(open[^1], opens: false));
            open.RemoveAt(open.Count - 1);
        }
    }

    private string Sign(int mark, bool opens) => Each[mark] switch
    {
        Marks.Strike => "~~",
        Marks.Bold => "**",
        Marks.Italic => _slanted == '*' ? "*" : "_",
        Marks.Raised => opens ? "<sup>" : "</sup>",
        _ => opens ? "<sub>" : "</sub>",
    };

    private void Link(StringBuilder line, Bit link, Marks outside)
    {
        var target = link.Target!;
        var plain = !target.AsSpan().ContainsAny(" <>|\\`\n") && Same(link) && link.Inside!.TrueForAll(bit => (bit.Marks & ~outside) == 0);
        if (plain && Words(link.Inside!) is var words && (words == target || target.StartsWith("mailto:", StringComparison.Ordinal) && IsMail(words)))
        {
            line.Append('<').Append(words).Append('>');
            return;
        }
        line.Append('[');
        Add(line, link.Inside!, outside);
        line.Append("](");
        var simple = target.Length > 0 && !target.Any(c => c is '(' or ')' or '<' or '>' or '\\' or '&' or '|' || char.IsWhiteSpace(c) || char.IsControl(c));
        if (simple) line.Append(target);
        else
        {
            line.Append('<');
            foreach (var c in target) line.Append(c switch { '<' or '>' or '\\' or '&' when _care != Care.Little || c != '&' => $"\\{c}", '|' when _room == Room.Cell => "\\|", '\n' or '\r' => "", _ => c });
            line.Append('>');
        }
        line.Append(')');
    }

    /// <summary>Whether this is an address of mail that Markdown takes for one, without a subject and the like.</summary>
    private static bool IsMail(string words) =>
        words.IndexOf('@', StringComparison.Ordinal) is > 0 and var at && at < words.Length - 1 && words.AsSpan(0, at).IndexOfAnyExcept(MailSigns) < 0
        && words[(at + 1)..].Split('.').All(part => part.Length is > 0 and < 64 && part[0] != '-' && part[^1] != '-' && part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));

    private static readonly SearchValues<char> MailSigns = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.!#$%&'*+/=?^_{}~-");

    /// <summary>Code between as many backticks as it has none of. A break of the line cannot stand in it.</summary>
    private void Code(StringBuilder line, string code, bool last)
    {
        var parts = code.Split('\n');
        foreach (var (i, part) in parts.Index())
        {
            // At the edges and one after another a backslash would be only that.
            if (i > 0) line.Append(_room != Room.Page || line.Length == 0 || line[^1] == '\n' || part.Length == 0 && (last || i < parts.Length - 1) ? "<br>" : "\\\n");
            if (part.Length == 0) continue;
            var fence = new string('`', Values.Longest(part, '`') + 1);
            var room = part[0] == '`' || part[^1] == '`' || part[0] == ' ' && part[^1] == ' ' && part.AsSpan().Trim(' ').Length > 0 ? " " : "";
            line.Append(fence).Append(room).Append(_room == Room.Cell ? part.Replace("|", "\\|", StringComparison.Ordinal) : part).Append(room).Append(fence);
        }
    }

    private void Text(StringBuilder line, string text, bool last)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var begins = line.Length == 0 || line[^1] == '\n';
            if (c == '\n')
            {
                while (line.Length > 0 && line[^1] == ' ') line.Length--;
                while (i + 1 < text.Length && text[i + 1] == ' ') i++;
                // At the edges and one after another a backslash would be only that.
                line.Append(_room != Room.Page || begins || last && i == text.Length - 1 || i + 1 < text.Length && text[i + 1] == '\n' ? "<br>" : "\\\n");
                continue;
            }
            if (c == ' ' && begins) continue;
            if (begins && _room == Room.Page && Starts(text.AsSpan(i)) is >= 0 and var sign)
            {
                line.Append(text, i, sign).Append(Escaped(text[i + sign]));
                i += sign;
            }
            else if (c == ':' && i == 0 && line.Length > 0 && line[^1] == ']' && Noted(line)) line.Append("\\:"); // or the note itself would begin here
            else if (_care == Care.Little ? Needs(text, i) : Special(c) || c == '|' && _room == Room.Cell || _care == Care.Numbers && Address(text, i)) line.Append(Escaped(c));
            else line.Append(c);
        }
    }

    /// <summary>Whether there is only the mark of a note in the last line.</summary>
    private static bool Noted(StringBuilder line)
    {
        var at = line.Length - 1;
        for (var most = 30; at >= 0 && line[at] is not '[' and not '\n' && most > 0; most--) at--;
        return at >= 0 && line[at] == '[' && line[at + 1] == '^' && (at == 0 || line[at - 1] == '\n');
    }

    private string Escaped(char c) => _care == Care.Numbers && c != '|' ? $"&#{(int)c};" : $"\\{c}";

    private static bool Special(char c) => c is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '&' or '#' or '~' or '!' or '$' or '^';

    /// <summary>Whether a sign makes an address of what stands around it. What is an address cannot have signs with a backslash in it, so it must not be one.</summary>
    private static bool Address(string text, int at) => text[at] == ':' ? text.AsSpan(at).StartsWith("://") : text[at] == '.' && at >= 3 && text.AsSpan(at - 3, 3).Equals("www", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a sign would very likely be read as something else.</summary>
    private bool Needs(string text, int at)
    {
        var (before, after) = (at == 0 ? ' ' : text[at - 1], at + 1 < text.Length ? text[at + 1] : ' ');
        if (before == '\n') before = ' ';
        if (after == '\n') after = ' ';
        return text[at] switch
        {
            '|' => _room == Room.Cell,
            '\\' => char.IsAsciiLetterOrDigit(after) is false && after is > ' ' and < '\u007F',
            '`' => true,
            '*' => before != ' ' || after != ' ',
            '_' => !(char.IsLetterOrDigit(before) && char.IsLetterOrDigit(after)) && (before != ' ' || after != ' '),
            '<' => char.IsAsciiLetter(after) || after is '/' or '!' or '?', // other programs than this one would take a tag for a tag
            '~' => before == '~' || after == '~',
            _ => false,
        };
    }

    /// <summary>Where the sign stands that would make a list, a heading, a quote, a table or a line across the page of a line that begins so, or -1.</summary>
    private static int Starts(ReadOnlySpan<char> text)
    {
        var end = text.IndexOf('\n');
        if (end >= 0) text = text[..end];
        text = text.TrimEnd(' ');
        if (text.Length == 0) return -1;
        var first = text[0];
        if (first is '>' or '|') return 0;
        if (first is '-' or '+' && (text.Length == 1 || text[1] is ' ' or '\t')) return 0;
        if (first is '-' or '=' or '_' && text.TrimStart(first).Trim(' ').Length == 0) return 0;
        if (first is '-' or ':' && text.IndexOfAnyExcept("-: |") < 0) return 0;
        if (first == '#') return text.TrimStart('#') is var rest && (rest.Length == 0 || rest[0] == ' ') ? 0 : -1;
        if (first == '~' && text.StartsWith("~~~")) return 0;
        if (first == '[' && (text.StartsWith("[ ]") || text.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))) return 0;
        var digits = text.IndexOfAnyExceptInRange('0', '9');
        return digits is > 0 and < 10 && text[digits] is '.' or ')' && (digits + 1 == text.Length || text[digits + 1] == ' ') ? digits : -1;
    }
}
