using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Druk.Marked;

/// <summary>Finds emphasis, links and code in the text of a paragraph. Every part of the text is read a fixed number of times, whatever it says.</summary>
internal sealed partial class InlineReader
{
    private static readonly SearchValues<char> Special = SearchValues.Create("\n\\`*_[]!<&"), SpecialExtended = SearchValues.Create("\n\\`*_[]!<&~hw"), SpecialFormulas = SearchValues.Create("\n\\`*_[]!<&~hw$");

    private readonly string _text;
    private readonly bool _extended, _formulas;
    private readonly Dictionary<string, (string Target, string? Title)> _links;
    private readonly Dictionary<string, Node>? _notes;
    private readonly Func<string, bool>? _others; // whether a name that no note has stands for something else
    private readonly List<Slot> _slots = [];
    private readonly StringBuilder _plain = new();
    private readonly List<Bracket> _brackets = [];
    private readonly HashSet<string> _missing = []; // ends of HTML that do not come any more
    private readonly Dictionary<string, int> _places = []; // where the ends of formulas are, or -1 when none comes any more
    private int _noServer; // an underscore, before which no address without brackets begins
    private int _dead; // brackets below this one can no longer begin a link
    private Run? _last; // of the runs of asterisks and the like that may still pair
    private Dictionary<int, Queue<int>>? _ticks;

    private InlineReader(string text, Dictionary<string, (string Target, string? Title)> links, Dictionary<string, Node>? notes, bool extended, bool formulas, Func<string, bool>? others) => (_text, _links, _notes, _extended, _formulas, _others) = (text, links, notes, extended, formulas, others);

    public static List<Piece> Read(string text, Dictionary<string, (string Target, string? Title)> links, Dictionary<string, Node>? notes, bool extended, bool formulas = false, Func<string, bool>? others = null)
    {
        var reader = new InlineReader(text, links, notes, extended, formulas, others);
        reader.ReadAll();
        reader.Pair(null);
        return reader.Flat();
    }

    /// <summary>A place in the line that may still turn out to be something else.</summary>
    private sealed class Slot
    {
        public Piece? Piece;
        public Run? Run;
    }

    /// <summary>Characters like <c>***</c>, of which some may open or close something and the others are text.</summary>
    private sealed class Run(int place, char mark, int count, bool opens, bool closes)
    {
        public readonly int Place = place;
        public readonly char Mark = mark;
        public readonly int Length = count;
        public readonly bool MayOpen = opens, MayClose = closes;
        public readonly List<Mark> Closing = [], Opening = []; // from the outside in, seen from the text between them
        public int Count = count;
        public Run? Before, After;
    }

    private readonly record struct Bracket(int Slot, int At, bool IsImage, Run? Last);

    private void ReadAll()
    {
        var special = _formulas ? SpecialFormulas : _extended ? SpecialExtended : Special;
        for (var at = 0; at < _text.Length;)
        {
            var next = _text.AsSpan(at).IndexOfAny(special);
            if (next != 0)
            {
                _plain.Append(_text, at, next < 0 ? _text.Length - at : next);
                if (next < 0) break;
                at += next;
            }
            at = _text[at] switch
            {
                '\n' => Break(at),
                '\\' => Backslash(at),
                '`' => Code(at),
                '*' or '_' or '~' => Delimiters(at),
                '[' => Open(at, 1),
                '!' when at + 1 < _text.Length && _text[at + 1] == '[' => Open(at, 2),
                ']' => Close(at),
                '<' => Angle(at),
                '&' when Characters.Entity(_text, at, out var length) is { } said => Say(said, at + length),
                'h' or 'w' => Address(at),
                '$' => Dollar(at),
                _ => Say(_text[at].ToString(), at + 1),
            };
        }
        Flush();
    }

    private int Say(string text, int next)
    {
        _plain.Append(text);
        return next;
    }

    private void Flush()
    {
        if (_plain.Length == 0) return;
        _slots.Add(new() { Piece = new(Mark.Text, _plain.ToString()) });
        _plain.Clear();
    }

    private void Put(Piece piece)
    {
        Flush();
        _slots.Add(new() { Piece = piece });
    }

    private int Break(int at)
    {
        var spaces = 0;
        while (_plain.Length > 0 && _plain[^1] == ' ')
        {
            _plain.Length--;
            spaces++;
        }
        while (_plain.Length > 0 && _plain[^1] is ' ' or '\t') _plain.Length--;
        Put(new(spaces >= 2 ? Mark.HardBreak : Mark.SoftBreak));
        for (at++; at < _text.Length && _text[at] is ' ' or '\t';) at++;
        return at;
    }

    private int Backslash(int at)
    {
        if (at + 1 == _text.Length) return Say("\\", at + 1);
        if (_formulas && _text[at + 1] == '(' && Find("\\)", at + 2) is > 0 and var end && Formula(at, end)) return end + 2;
        if (_formulas && _text[at + 1] == '[' && _text.AsSpan(0, at).TrimEnd(" \t") is [] or [.., '\n'] && Find("\\]", at + 2) is > 0 and var last && Behind(last + 2) is > 0 and var next && Formula(at, last, next)) return next;
        if (Characters.IsAsciiPunctuation(_text[at + 1])) return Say(_text[at + 1].ToString(), at + 2);
        if (_text[at + 1] != '\n') return Say("\\", at + 1);
        Put(new(Mark.HardBreak));
        return at + 2;
    }

    /// <summary>
    /// A formula between dollars. One dollar is mostly money, so what stands in a formula begins and ends without a space, and neither a letter nor a digit stands right in
    /// front of it or behind it, but for the end of a word such as the one in <c>$n$th</c>.
    /// </summary>
    private int Dollar(int at)
    {
        var count = 1;
        while (at + count < _text.Length && _text[at + count] == '$') count++;
        if (count == 2 && _text.IndexOf("$$", at + 2, StringComparison.Ordinal) is > 0 and var both)
        {
            var next = Math.Max(both + 2, Behind(both + 2));
            return Formula(at, both, next) ? next : Say(_text[at..(both + 2)], both + 2);
        }
        if (count > 1 || at + 1 == _text.Length || char.IsWhiteSpace(_text[at + 1]) || at > 0 && char.IsLetterOrDigit(_text[at - 1])) return Say(_text.Substring(at, count), at + count);
        if (_text[at + 1] == '`' && Find("`$", at + 2) is > 0 and var ticked && Formula(at, ticked)) return ticked + 2;
        var end = at + 1;
        while (end < _text.Length && _text[end] != '$')
        {
            var skip = _text.AsSpan(end).IndexOfAny('$', '\\');
            end = skip < 0 ? _text.Length : _text[end + skip] == '$' ? end + skip : end + skip + 2;
        }
        if (end >= _text.Length || char.IsWhiteSpace(_text[end - 1]) || end + 1 < _text.Length && char.IsLetterOrDigit(_text[end + 1]) && !WordEnd().IsMatch(_text.AsSpan(end + 1, Math.Min(4, _text.Length - end - 1)))) return Say("$", at + 1);
        var said = _text[(at + 1)..end];
        // For $5 or perhaps 6$, from $5 to 10$, and $5 (US$).
        if (!said.Contains('\\') && (Words().IsMatch(said) || Amounts().IsMatch(said) || said.Count(one => one is '(' or '[') > said.Count(one => one is ')' or ']'))) return Say("$", at + 1);
        Put(new(Mark.Formula, said, "$"));
        return end + 1;
    }

    /// <summary>Two words one after another. In a formula they stand in <c>\text</c>.</summary>
    [GeneratedRegex(@"\p{L}{2,}\s+\p{L}{3,}")]
    private static partial Regex Words();

    /// <summary>A number, a word and a number.</summary>
    [GeneratedRegex(@"^\d[\d.,]*\p{L}{0,3}\s+\p{L}+\s+\d")]
    private static partial Regex Amounts();

    [GeneratedRegex(@"^(?:th|st|nd|rd|s|D)(?![\p{L}\d])")]
    private static partial Regex WordEnd();

    /// <summary>What divides everything around it in two, so that not even a full stop may be added to it.</summary>
    [GeneratedRegex(@"\\(?:over|atop|choose)(?![A-Za-z])")]
    private static partial Regex Infix();

    /// <summary>Puts the formula there that stands between two marks of two characters each, unless there is nothing in it.</summary>
    private bool Formula(int at, int end, int next = 0)
    {
        var said = _text.AsSpan(at + 2, end - at - 2).Trim();
        if (said.IsEmpty) return false;
        var mark = _text.Substring(at, 2);
        Put(new(mark is "$$" or "\\[" ? Mark.AloneFormula : Mark.Formula, next == 0 || _text.AsSpan(end + 2, next - end - 2).Trim() is { IsEmpty: true } ? said.ToString() : Infix().IsMatch(said) ? $"{{{said}}}{_text.AsSpan(end + 2, next - end - 2).Trim()}" : string.Concat(said, _text.AsSpan(end + 2, next - end - 2).Trim()), mark));
        return true;
    }

    /// <summary>Where a line goes on behind a formula of its own: after the full stop or comma that belongs to it. 0 when something else stands there.</summary>
    private int Behind(int end)
    {
        var next = end < _text.Length && _text[end] is '.' or ',' or ';' or ':' ? end + 1 : end;
        while (next < _text.Length && _text[next] is ' ' or '\t') next++;
        return next == _text.Length || _text[next] == '\n' ? next : 0;
    }

    /// <summary>The next place of a mark. The text is read forwards, so none is looked for again until it is behind.</summary>
    private int Find(string mark, int from)
    {
        if (_places.TryGetValue(mark, out var known) && (known < 0 || known >= from)) return known;
        return _places[mark] = _text.IndexOf(mark, from, StringComparison.Ordinal);
    }

    private int Code(int at)
    {
        var length = 1;
        while (at + length < _text.Length && _text[at + length] == '`') length++;
        if (_ticks is null)
        {
            // Where the runs of every length are, so that none is looked for twice.
            _ticks = [];
            for (var i = at; i < _text.Length;)
            {
                var from = i;
                while (i < _text.Length && _text[i] == '`') i++;
                if (i == from)
                {
                    var skip = _text.AsSpan(i).IndexOf('`');
                    if (skip < 0) break;
                    i += skip;
                    continue;
                }
                if (!_ticks.TryGetValue(i - from, out var places)) _ticks[i - from] = places = [];
                places.Enqueue(from);
            }
        }
        var ends = _ticks.GetValueOrDefault(length);
        while (ends is { Count: > 0 } && ends.Peek() <= at) ends.Dequeue();
        if (ends is not { Count: > 0 }) return Say(_text.Substring(at, length), at + length);
        var end = ends.Dequeue();
        var code = _text[(at + length)..end].Replace('\n', ' ');
        if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ' && code.AsSpan().ContainsAnyExcept(' ')) code = code[1..^1];
        Put(new(Mark.Code, code));
        return end + length;
    }

    private int Delimiters(int at)
    {
        var (mark, end) = (_text[at], at);
        while (end < _text.Length && _text[end] == mark) end++;
        var count = end - at;
        if (mark == '~' && count > 2) return Say(_text[at..end], end);
        Rune before = new('\n'), after = new('\n');
        if (at > 0) Rune.DecodeLastFromUtf16(_text.AsSpan(0, at), out before, out _);
        if (end < _text.Length) Rune.DecodeFromUtf16(_text.AsSpan(end), out after, out _);
        bool spaceBefore = Characters.IsSpace(before), spaceAfter = Characters.IsSpace(after), markBefore = Characters.IsPunctuation(before), markAfter = Characters.IsPunctuation(after);
        var left = !spaceAfter && (!markAfter || spaceBefore || markBefore);
        var right = !spaceBefore && (!markBefore || spaceAfter || markAfter);
        Flush();
        var run = new Run(_slots.Count, mark, count, left && (mark != '_' || !right || markBefore), right && (mark != '_' || !left || markAfter)) { Before = _last };
        if (_last is not null) _last.After = run;
        _last = run;
        _slots.Add(new() { Run = run });
        return end;
    }

    private int Open(int at, int length)
    {
        Flush();
        _brackets.Add(new(_slots.Count, at + length - 1, length == 2, _last));
        _slots.Add(new() { Piece = new(Mark.Text, length == 2 ? "![" : "[") });
        return at + length;
    }

    private int Close(int at)
    {
        if (_brackets.Count == 0) return Say("]", at + 1);
        var bracket = _brackets[^1];
        _brackets.RemoveAt(_brackets.Count - 1);
        var alive = bracket.IsImage || _brackets.Count >= _dead;
        _dead = Math.Min(_dead, _brackets.Count);
        if (!alive || Leads(bracket, at) is not var (target, title, end)) return Note(bracket, at) ? at + 1 : Say("]", at + 1);
        Flush();
        Pair(bracket.Last);
        if (!bracket.IsImage)
        {
            // Links do not stand in links: brackets further out are only brackets.
            _dead = _brackets.Count;
        }
        _slots[bracket.Slot].Piece = new(bracket.IsImage ? Mark.OpenImage : Mark.OpenLink, target, title);
        Put(new(bracket.IsImage ? Mark.CloseImage : Mark.CloseLink));
        return end;
    }

    /// <summary>Puts the number of a note in the place of the brackets that end here, when there is one of that name.</summary>
    private bool Note(Bracket bracket, int at)
    {
        if (_notes is null || bracket.IsImage || at - bracket.At > 200 || !_text.AsSpan(bracket.At + 1, at - bracket.At - 1).StartsWith("^") || _text[(bracket.At + 2)..at] is var name && !_notes.ContainsKey(LinkRules.Folded(name)) && _others?.Invoke(name) != true) return false;
        _plain.Clear();
        _slots.RemoveRange(bracket.Slot + 1, _slots.Count - bracket.Slot - 1);
        _slots[bracket.Slot].Piece = new(Mark.Note, name);
        _last = bracket.Last;
        if (_last is not null) _last.After = null;
        return true;
    }

    /// <summary>Where the link whose text ends here leads: in parentheses after it, or by a name.</summary>
    private (string Target, string? Title, int End)? Leads(Bracket bracket, int at)
    {
        var after = at + 1;
        if (after < _text.Length && _text[after] == '(')
        {
            var from = LinkRules.Space(_text, after + 1);
            if (LinkRules.Target(_text, from) is var (target, end))
            {
                var next = LinkRules.Space(_text, end);
                string? title = null;
                if (next > end && LinkRules.Title(_text, next) is var (said, close)) (title, next) = (said, LinkRules.Space(_text, close));
                if (next < _text.Length && _text[next] == ')') return (target, title, next + 1);
            }
        }
        var last = after;
        string? name = null;
        if (LinkRules.Name(_text, after) is var (full, stop)) (name, last) = (full, stop);
        if (string.IsNullOrEmpty(name))
        {
            if (LinkRules.Name(_text, bracket.At) is not var (own, until) || until != after) return null;
            name = own;
        }
        return _links.TryGetValue(LinkRules.Folded(name), out var link) ? (link.Target, link.Title, last) : null;
    }

    private int Angle(int at)
    {
        var end = at + 1;
        while (end < _text.Length && _text[end] > ' ' && _text[end] is not ('<' or '>')) end++;
        if (end < _text.Length && _text[end] == '>' && _text[(at + 1)..end] is var inside)
        {
            var colon = inside.IndexOf(':');
            if (colon is >= 2 and <= 32 && char.IsAsciiLetter(inside[0]) && !inside.AsSpan(0, colon).ContainsAnyExcept(Scheme)) return Link(inside, inside, end + 1);
            if (IsMail(inside)) return Link("mailto:" + inside, inside, end + 1);
        }
        var length = Html(at);
        if (length == 0) return Say("<", at + 1);
        Put(new(Mark.Html, _text.Substring(at, length)));
        return at + length;
    }

    private static readonly SearchValues<char> Scheme = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+.-");
    private static readonly SearchValues<char> Letters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789");
    private static readonly SearchValues<char> Mail = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789.!#$%&'*+/=?^_`{|}~-");

    private static bool IsMail(string text)
    {
        var at = text.IndexOf('@');
        if (at < 1 || text.AsSpan(0, at).ContainsAnyExcept(Mail)) return false;
        foreach (var part in text[(at + 1)..].Split('.'))
        {
            if (part.Length is 0 or > 63 || part[0] == '-' || part[^1] == '-') return false;
            foreach (var c in part) if (!char.IsAsciiLetterOrDigit(c) && c != '-') return false;
        }
        return true;
    }

    private int Link(string target, string text, int next)
    {
        Put(new(Mark.OpenLink, target));
        Put(new(Mark.Text, text));
        Put(new(Mark.CloseLink));
        return next;
    }

    /// <summary>The length of the HTML that begins here, or 0.</summary>
    private int Html(int at)
    {
        var text = _text.AsSpan(at);
        if (text.StartsWith("<!-->")) return 5;
        if (text.StartsWith("<!--->")) return 6;
        if (text.StartsWith("<!--")) return Until("-->", 4);
        if (text.StartsWith("<?")) return Until("?>", 2);
        if (text.StartsWith("<![CDATA[")) return Until("]]>", 9);
        if (text.StartsWith("<!")) return text.Length > 2 && char.IsAsciiLetter(text[2]) ? Until(">", 2) : 0;
        return HtmlRules.Tag(_text, at);

        int Until(string end, int from)
        {
            if (_missing.Contains(end)) return 0;
            var found = _text.IndexOf(end, at + from, StringComparison.Ordinal);
            if (found >= 0) return found + end.Length - at;
            _missing.Add(end);
            return 0;
        }
    }

    /// <summary>An address that nobody marked as one, as GitHub finds them: not after a bracket that is still open.</summary>
    private int Address(int at)
    {
        var rest = _text.AsSpan(at);
        var plain = Say(_text[at].ToString(), at + 1);
        var from = rest.StartsWith("www.") ? 0 : rest.StartsWith("https://") ? 8 : rest.StartsWith("http://") ? 7 : -1;
        if (from < 0 || at > 0 && _text[at - 1] is var before && (from > 0 ? char.IsAsciiLetterOrDigit(before) : before is not (' ' or '\t' or '\n' or '*' or '_' or '~' or '('))) return plain;
        if (_brackets.Count > 0 || at <= _noServer && _noServer > 0) return plain;
        // The name of the server: parts with points between, without _ in the last two.
        var host = from;
        while (host < rest.Length && (rest[host] is '.' or '_' or '-' || char.IsLetterOrDigit(rest[host]))) host++;
        while (host > from && rest[host - 1] == '_') host--;
        var name = rest[..host];
        var (line, last) = (name.LastIndexOf('_'), name.LastIndexOf('.'));
        if (last < from) return plain;
        if (line >= from && line > name[..last].LastIndexOf('.'))
        {
            _noServer = at + line; // it would spoil every address that begins before it
            return plain;
        }
        var end = host;
        while (end < rest.Length && rest[end] > ' ' && rest[end] != '<') end++;
        var (opened, closed) = (rest[..end].Count('('), rest[..end].Count(')'));
        while (end > from)
        {
            var mark = rest[end - 1];
            if (mark is '?' or '!' or '.' or ',' or ':' or '*' or '_' or '~' or '\'' or '"') end--;
            else if (mark == ')' && closed > opened) (end, closed) = (end - 1, closed - 1);
            else if (mark == ';' && rest[..(end - 1)].LastIndexOf('&') is >= 0 and var entity && end - entity > 2 && end - entity < 40 && !rest[(entity + 1)..(end - 1)].ContainsAnyExcept(Letters)) end = entity;
            else if (mark == ';') end--;
            else break;
        }
        if (end <= (from == 0 ? 3 : from)) return plain;
        _plain.Length--; // the first letter belongs to it after all
        var text = rest[..end].ToString();
        return Link(from == 0 ? "http://" + text : text, text, at + end);
    }

    private static int Floor(Run closer) => (closer.Mark switch { '*' => 0, '_' => 1, _ => 2 }) * 6 + (closer.MayOpen ? 3 : 0) + closer.Length % 3;

    /// <summary>Finds what opens and closes emphasis among the runs after this one, and forgets them.</summary>
    private void Pair(Run? bottom)
    {
        Span<int> floors = stackalloc int[18]; // up to these places there is nothing for a run like that
        floors.Fill(bottom?.Place ?? -1);
        var closer = _last;
        while (closer is not null && closer.Before != bottom && closer != bottom) closer = closer.Before;
        if (closer == bottom) closer = null;
        while (closer is not null)
        {
            if (!closer.MayClose)
            {
                closer = closer.After;
                continue;
            }
            var floor = floors[Floor(closer)];
            var opener = closer.Before;
            while (opener is not null && opener.Place > floor && !Fit(opener, closer)) opener = opener.Before;
            if (opener is null || opener.Place <= floor)
            {
                floors[Floor(closer)] = closer.Before?.Place ?? -1;
                var next = closer.After;
                if (!closer.MayOpen) Remove(closer);
                closer = next;
                continue;
            }
            var used = closer.Mark == '~' ? closer.Count : Math.Min(2, Math.Min(opener.Count, closer.Count));
            opener.Count -= used;
            closer.Count -= used;
            opener.Opening.Add(closer.Mark == '~' ? Mark.OpenStrike : used == 2 ? Mark.OpenStrong : Mark.OpenEmphasis);
            closer.Closing.Add(closer.Mark == '~' ? Mark.CloseStrike : used == 2 ? Mark.CloseStrong : Mark.CloseEmphasis);
            (opener.After, closer.Before) = (closer, opener); // what stood between them is text
            if (opener.Count == 0) Remove(opener);
            if (closer.Count == 0)
            {
                var next = closer.After;
                Remove(closer);
                closer = next;
            }
        }
        _last = bottom;
        if (bottom is not null) bottom.After = null;

        static bool Fit(Run opener, Run closer) => opener.Mark == closer.Mark && opener.MayOpen && (closer.Mark == '~' ? opener.Count == closer.Count
            : !((opener.MayClose || closer.MayOpen) && (opener.Length + closer.Length) % 3 == 0 && opener.Length % 3 != 0));

        void Remove(Run run)
        {
            if (run.Before is not null) run.Before.After = run.After;
            if (run.After is not null) run.After.Before = run.Before;
            else _last = run.Before;
        }
    }

    private List<Piece> Flat()
    {
        var pieces = new List<Piece>(_slots.Count);
        foreach (var slot in _slots)
        {
            if (slot.Piece is { } piece) pieces.Add(piece);
            if (slot.Run is not { } run) continue;
            foreach (var mark in run.Closing) pieces.Add(new(mark));
            if (run.Count > 0) pieces.Add(new(Mark.Text, new string(run.Mark, run.Count)));
            for (var i = run.Opening.Count - 1; i >= 0; i--) pieces.Add(new(run.Opening[i]));
        }
        return pieces;
    }
}
