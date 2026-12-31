using System.Globalization;
using System.Text;

namespace Druk.Formulas;

/// <summary>Reads the part of LaTeX that formulas in reports are written in. What it does not know it refuses by name and place; nothing is left out quietly.</summary>
internal sealed class Reader
{
    public const int Longest = 20_000, Deepest = 40, MostNodes = 10_000, MostColumns = 64;

    /// <summary>What ends the row that is being read.</summary>
    private enum End { Text, Brace, Bracket, Fence, Cell, Dollar }

    private readonly string _text;
    private readonly double _points; // the size of the letters, for lengths in points
    private int _at, _depth, _nodes;
    private Alphabet _alphabet;
    private bool _inWord;
    private Colour? _colour;

    private Reader(string text, double points) => (_text, _points) = (text, points);

    /// <summary>Reads a formula. Several lines without an environment around them are one under another.</summary>
    /// <param name="text">The source.</param>
    /// <param name="points">Size of its letters.</param>
    public static Row Read(string text, double points)
    {
        if (text.Length > Longest) throw new WrongFormulaException($"The formula has {text.Length} characters; at most {Longest} can be read.");
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i])) continue;
            if (i + 1 == text.Length || !char.IsSurrogatePair(text[i], text[i + 1])) throw new WrongFormulaException($"The formula has half a character (character {i + 1}).");
            i++;
        }
        var reader = new Reader(text, points);
        var row = reader.ReadRow(End.Text);
        if (reader._at == text.Length) return row;
        reader = new(text, points); // it has & or \\, so it is read anew as a grid
        var grid = reader.ReadGrid(GridLook.Aligned, "rl", default, null, 0);
        var whole = new Row();
        whole.Nodes.Add(grid.Rows.TrueForAll(cells => cells.Count == 1) ? new Grid(grid.Rows, GridLook.Gathered) { Gaps = grid.Gaps } : grid);
        return whole;
    }

    private WrongFormulaException Wrong(string what, int at) => new($"{what} (character {at + 1}).");

    private bool More => _at < _text.Length;

    private void SkipSpaces()
    {
        while (More && char.IsWhiteSpace(_text[_at])) _at++;
    }

    /// <summary>Whether the text goes on with this.</summary>
    private bool Next(string what) => string.CompareOrdinal(_text, _at, what, 0, what.Length) == 0;

    private bool Take(char what)
    {
        SkipSpaces();
        if (!More || _text[_at] != what) return false;
        _at++;
        return true;
    }

    /// <summary>The name of the command that comes next, without the backslash, or nothing. It is not taken.</summary>
    private string? Command(out int end)
    {
        end = _at;
        if (!More || _text[_at] != '\\') return null;
        end = _at + 1;
        while (end < _text.Length && char.IsAsciiLetter(_text[end])) end++;
        if (end == _at + 1 && end < _text.Length) end += char.IsHighSurrogate(_text[end]) && end + 1 < _text.Length ? 2 : 1;
        return _text[(_at + 1)..end];
    }

    private string TakeCommand()
    {
        var name = Command(out var end)!;
        _at = end;
        return name;
    }

    private int TakeCharacter()
    {
        Rune.DecodeFromUtf16(_text.AsSpan(_at), out var rune, out var length); // which has no halves, as was seen at the start
        _at += length;
        return rune.Value;
    }

    private T Count<T>(T node) where T : Node => ++_nodes <= MostNodes ? node : throw new WrongFormulaException($"The formula has over {MostNodes} parts.");

    private Row ReadRow(End end, bool isBelow = false)
    {
        if (++_depth > Deepest) throw Wrong($"The formula has groups inside groups over {Deepest} deep", _at);
        var (row, colour) = (Count(new Row { At = _at }), _colour);
        while (true)
        {
            SkipSpaces();
            if (!More)
            {
                if (end == End.Text) break;
                throw Wrong(end switch { End.Fence => @"A \left has no \right", End.Bracket => "A [ has no ]", End.Cell => @"A \begin has no \end", End.Dollar => "A $ has no other", _ => "A { has no }" }, Math.Max(0, row.At - 1));
            }
            if (IsOver(end)) break;
            var command = Command(out var after);
            if (command is "over" or "atop" or "choose")
            {
                if (isBelow) throw Wrong($@"\{command} comes after another; put braces around one of them", _at);
                _at = after;
                var above = Count(new Row { At = row.At });
                above.Nodes.AddRange(row.Nodes);
                row.Nodes.Clear();
                var below = ReadRow(end, isBelow: true);
                row.Nodes.Add(new Fraction(above, below) { Kind = Kind.Inner, At = row.At, Colour = _colour, HasLine = command == "over", Brackets = command == "choose" ? ('(', ')') : default });
                break;
            }
            ReadOne(row.Nodes);
        }
        _depth--;
        _colour = colour;
        return row;
    }

    /// <summary>Whether the row ends here. What ends it is not taken.</summary>
    private bool IsOver(End end)
    {
        switch (_text[_at])
        {
            case '}':
                return end == End.Brace ? true : throw Wrong("A } has no { before it", _at);
            case ']' when end == End.Bracket:
            case '$' when end == End.Dollar:
                return true;
            case '&':
                return end is End.Cell or End.Text ? true : throw Wrong("A & stands where no new column can begin", _at);
        }
        return Command(out _) switch
        {
            "\\" or "cr" or "newline" => end is End.Cell or End.Text ? true : throw Wrong(@"A \\ stands where no new line can begin", _at),
            "right" or "middle" => end == End.Fence ? true : throw Wrong(@"A \right or \middle has no \left before it", _at),
            "end" => end == End.Cell ? true : throw Wrong(@"An \end has no \begin before it", _at),
            _ => false,
        };
    }

    /// <summary>Reads one thing with everything that belongs to it, but not the scripts after it.</summary>
    private void ReadOne(List<Node> row)
    {
        var at = _at;
        var character = _text[_at];
        if (character == '\\')
        {
            ReadCommand(row);
            return;
        }
        if (Raised.Contains(character) || Lowered.Contains(character))
        {
            AddSmall(row, at);
            return;
        }
        var sign = TakeCharacter();
        switch (sign)
        {
            case '{':
                var group = ReadRow(End.Brace);
                _at++;
                row.Add(group);
                return;
            case '^' or '_' or '\'' or 0x2032 or 0x2033 or 0x2034:
                AddScript(row, sign, at);
                return;
            case '~':
                row.Add(Count(new Space(1 / 3.0) { At = at }));
                return;
            case '%':
                throw Wrong(@"A % begins a comment in LaTeX. Write \% for the sign", at);
            case '$':
                throw Wrong(@"A $ stands inside the formula. Write \$ for the sign", at);
            case '#':
                throw Wrong(@"A # stands inside the formula. Write \# for the sign", at);
            case ',' when at > 0 && _at < _text.Length && char.IsAsciiDigit(_text[at - 1]) && char.IsAsciiDigit(_text[_at]):
                row.Add(Count(new Letter(',') { At = at, Colour = _colour })); // 3,14 and 1,000 are numbers, and not two of them
                return;
        }
        if (Rune.IsControl(new(sign)) || Typography.Scripts.NeedMore(sign) || CharUnicodeInfo.GetUnicodeCategory(sign) is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned)
            throw Wrong($"The formula has a character that cannot be set, U+{sign:X4}", at);
        row.Add(Sign(sign, at));
    }

    /// <summary>A character typed as it is.</summary>
    private Letter Sign(int sign, int at)
    {
        sign = sign switch { '-' when !_inWord => 0x2212, '-' => 0x2010, '*' => 0x2217, '`' => 0x2018, 0x00B7 => 0x22C5, _ => sign };
        var kind = Symbols.KindOf(sign);
        return Count(new Letter(InAlphabet(sign, at)) { Kind = Symbols.IsLarge(sign, out _) ? Kind.Operator : kind, At = at, Colour = _colour, InWord = _alphabet is not (Alphabet.Usual or Alphabet.Double or Alphabet.Script or Alphabet.Fraktur) });
    }

    private int InAlphabet(int character, int at)
    {
        if (Symbols.In(_alphabet, character) is var found and not 0) return found;
        // LaTeX leaves Greek as it is, and script and black letter have no digits.
        var hasOne = character is >= '0' and <= '9' ? _alphabet is not (Alphabet.Script or Alphabet.Fraktur) : character is < 0x370 or > 0x3FF and < 0x2000 && char.IsLetter((char)character);
        if (!hasOne || _alphabet == Alphabet.Usual) return Symbols.In(_alphabet == Alphabet.BoldItalic ? Alphabet.BoldItalic : Alphabet.Usual, character) is var usual and not 0 ? usual : character; // signs have only one look
        throw Wrong($"There is no '{(char)character}' in that alphabet", at);
    }

    // Characters that are scripts by themselves, as in x² and a₁, and what they are otherwise.
    private const string Raised = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾ⁿⁱᵀᵃᵇᶜᵈᵉᵍʰʲᵏˡᵐᵒᵖʳˢᵗᵘᵛʷˣʸᶻ", RaisedAre = "0123456789+-=()niTabcdeghjklmoprstuvwxyz";
    private const string Lowered = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎ₐₑₒₓₕₖₗₘₙₚₛₜᵢᵣᵤᵥⱼ", LoweredAre = "0123456789+-=()aeoxhklmnpstiruvj";

    /// <summary>Reads scripts that are characters of their own, as many as stand together.</summary>
    private void AddSmall(List<Node> row, int at)
    {
        var isRaised = Raised.Contains(_text[_at]);
        var (small, are) = isRaised ? (Raised, RaisedAre) : (Lowered, LoweredAre);
        var script = Count(new Row { At = at });
        while (More && small.IndexOf(_text[_at]) is >= 0 and var i) script.Nodes.Add(Sign(are[i], _at++));
        AddScript(row, isRaised ? '^' : '_', at, script);
    }

    private void AddScript(List<Node> row, int sign, int at, Row? given = null)
    {
        if (row.Count == 0 || row[^1] is Space or Resize) row.Add(Count(new Row { At = at }));
        if (row[^1] is not Scripted scripts)
        {
            scripts = Count(new Scripted(row[^1]) { Kind = row[^1].Kind, At = row[^1].At });
            row[^1] = scripts;
        }
        if (sign is '\'' or 0x2032 or 0x2033 or 0x2034)
        {
            scripts.Above ??= Count(new Row { At = at });
            for (var i = 0; i < (sign == 0x2033 ? 2 : sign == 0x2034 ? 3 : 1); i++) scripts.Above.Nodes.Add(Count(new Letter(0x2032) { At = at, Colour = _colour }));
            return;
        }
        var known = sign == '^' ? scripts.Above : scripts.Below;
        if (known is not null && (sign == '_' || known.Nodes.Exists(node => node is not Letter { Character: 0x2032 }))) throw Wrong(sign == '^' ? "Two superscripts belong to one thing; put braces around the first" : "Two subscripts belong to one thing; put braces around the first", at);
        var script = given ?? ReadArgument(sign == '^' ? "^" : "_", at);
        if (sign == '_') scripts.Below = script;
        else if (known is null) scripts.Above = script;
        else known.Nodes.AddRange(script.Nodes);
    }

    /// <summary>What a command is about: a group in braces, or the one thing that comes next.</summary>
    private Row ReadArgument(string of, int at)
    {
        SkipSpaces();
        if (!More || _text[_at] is '}' or '&' or '^' or '_' || Command(out _) is "right" or "middle" or "end" or "\\") throw Wrong($"Something is missing after {of}", at);
        if (Take('{'))
        {
            var group = ReadRow(End.Brace);
            _at++;
            return group;
        }
        if (++_depth > Deepest) throw Wrong($"The formula has groups inside groups over {Deepest} deep", _at);
        var row = Count(new Row { At = _at });
        ReadOne(row.Nodes);
        _depth--;
        return row;
    }

    /// <summary>What stands in brackets after a command, if there is anything.</summary>
    private Row? ReadOption()
    {
        if (!Take('[')) return null;
        var row = ReadRow(End.Bracket);
        _at++;
        return row;
    }

    /// <summary>The characters between two braces or brackets as they are.</summary>
    private string ReadName(string of, char open = '{', char close = '}')
    {
        var at = _at;
        if (!Take(open)) throw Wrong($"There is no {open} after {of}", at);
        var end = _text.IndexOf(close, _at);
        if (end < 0 || end - _at > 100) throw Wrong($"A {open} has no {close}", _at - 1);
        var name = _text[_at..end].Trim();
        _at = end + 1;
        return name;
    }

    private Row Within(Alphabet alphabet, bool word, string of, int at)
    {
        var before = (_alphabet, _inWord);
        (_alphabet, _inWord) = (alphabet, word);
        var row = ReadArgument(of, at);
        (_alphabet, _inWord) = before;
        return row;
    }

    private void ReadCommand(List<Node> row)
    {
        var at = _at;
        var name = TakeCommand();
        var said = "\\" + name;
        if (name.Length == 0) throw Wrong("The formula ends with a backslash", at);
        switch (name)
        {
            case "," or "thinspace":
                Add(new Space(3 / 18.0));
                return;
            case ":" or ">" or "medspace":
                Add(new Space(4 / 18.0));
                return;
            case ";" or "thickspace":
                Add(new Space(5 / 18.0));
                return;
            case "!" or "negthinspace":
                Add(new Space(-3 / 18.0));
                return;
            case " " or "\n" or "\r" or "\t" or "nobreakspace" or "space":
                Add(new Space(1 / 3.0));
                return;
            case "enspace" or "enskip":
                Add(new Space(0.5));
                return;
            case "quad":
                Add(new Space(1));
                return;
            case "qquad":
                Add(new Space(2));
                return;
            case "hspace" or "mspace" or "hskip" or "mskip" or "kern" or "mkern":
                if (name is "hspace") Take('*');
                Add(new Space(Length(name is "hspace" or "mspace" ? ReadName(said) : ReadLength(said), at)));
                return;
            case "displaystyle":
                Add(new Resize(Size.Display));
                return;
            case "textstyle":
                Add(new Resize(Size.Text));
                return;
            case "scriptstyle":
                Add(new Resize(Size.Script));
                return;
            case "scriptscriptstyle":
                Add(new Resize(Size.Smallest));
                return;
            case "nonumber" or "notag" or "relax" or "allowbreak" or "nobreak" or "strut" or "mathstrut":
                return; // they print nothing, and formulas have no numbers here that could be left out
            case "label":
                ReadName(said);
                return;
            case "tag":
                var starred = Take('*');
                Add(new Space(2));
                Add(new Words(starred ? ReadName(said) : $"({ReadName(said)})") { At = at, Colour = _colour });
                return;
            case "{" or "}" or "%" or "$" or "#" or "&" or "_":
                Add(new Letter(name[0]) { Kind = Symbols.KindOf(name[0]), At = at, Colour = _colour });
                return;
            case "|":
                Add(new Letter(0x2016) { At = at, Colour = _colour });
                return;
            case "frac" or "dfrac" or "tfrac" or "cfrac":
                Add(new Fraction(ReadArgument(said, at), ReadArgument(said, at)) { Kind = Kind.Inner, At = at, Colour = _colour, IsContinued = name == "cfrac", Size = name switch { "dfrac" or "cfrac" => Size.Display, "tfrac" => Size.Text, _ => null } });
                return;
            case "binom" or "dbinom" or "tbinom":
                Add(new Fraction(ReadArgument(said, at), ReadArgument(said, at)) { Kind = Kind.Inner, At = at, Colour = _colour, HasLine = false, Brackets = ('(', ')'), Size = name switch { "dbinom" => Size.Display, "tbinom" => Size.Text, _ => null } });
                return;
            case "sqrt":
                var degree = ReadOption();
                Add(new Root(ReadArgument(said, at), degree) { At = at, Colour = _colour });
                return;
            case "left":
                Add(ReadFence(at));
                return;
            case "big" or "Big" or "bigg" or "Bigg" or "bigl" or "Bigl" or "biggl" or "Biggl" or "bigr" or "Bigr" or "biggr" or "Biggr" or "bigm" or "Bigm" or "biggm" or "Biggm":
                var level = name.StartsWith("bigg", StringComparison.Ordinal) ? 3 : name.StartsWith("Bigg", StringComparison.Ordinal) ? 4 : name[0] == 'b' ? 1 : 2;
                Add(new Big(ReadBracket(said, at), level) { At = at, Colour = _colour, Kind = name[^1] switch { 'l' => Kind.Opening, 'r' => Kind.Closing, 'm' => Kind.Relation, _ => Kind.Ordinary } });
                return;
            case "overline" or "underline" or "boxed" or "fbox" or "cancel" or "bcancel" or "xcancel":
                Add(new Ruled(name == "fbox" ? TextArgument(said, at) : ReadArgument(said, at), name switch { "overline" => Ruling.Over, "underline" => Ruling.Under, "cancel" => Ruling.Rising, "bcancel" => Ruling.Falling, "xcancel" => Ruling.Cross, _ => Ruling.Box }) { At = at, Colour = _colour });
                return;
            case "not":
                AddNegated(row, at);
                return;
            case "overset" or "underset" or "stackrel":
                var small = ReadArgument(said, at);
                var body = Alone(ReadArgument(said, at));
                Add(new Stack(body) { At = at, Kind = name == "stackrel" ? Kind.Relation : body.Kind, Above = name == "underset" ? null : small, Below = name == "underset" ? small : null });
                return;
            case "xrightarrow" or "xleftarrow" or "xleftrightarrow" or "xRightarrow" or "xLeftarrow" or "xLeftrightarrow" or "xmapsto":
                var below = ReadOption();
                var arrow = Count(new Letter(name switch { "xrightarrow" => 0x2192, "xleftarrow" => 0x2190, "xleftrightarrow" => 0x2194, "xRightarrow" => 0x21D2, "xLeftarrow" => 0x21D0, "xmapsto" => 0x21A6, _ => 0x21D4 }) { At = at, Colour = _colour });
                Add(new Stack(arrow) { At = at, Kind = Kind.Relation, Above = ReadArgument(said, at), Below = below, Grows = true });
                return;
            case "phantom" or "hphantom" or "vphantom":
                Add(new Phantom(ReadArgument(said, at), name != "vphantom", name != "hphantom") { At = at });
                return;
            case "smash" or "mathrlap" or "rlap":
                Add(new Phantom(ReadArgument(said, at), name == "smash", name != "smash") { At = at, IsSeen = true });
                return;
            case "limits" or "nolimits" or "displaylimits":
                SetLimits(row, name switch { "limits" => Limits.Always, "nolimits" => Limits.None, _ => Limits.InDisplay }, said, at);
                return;
            case "text" or "textrm" or "textnormal" or "textup" or "mbox" or "hbox" or "textbf" or "textit" or "emph" or "textsf" or "texttt":
                Add(TextArgument(said, at));
                return;
            case "mathrm" or "rm" or "mathup":
                Letters(Alphabet.Upright);
                return;
            case "mathbf" or "bf" or "mathbfup":
                Letters(Alphabet.Bold);
                return;
            case "mathit" or "it":
                Letters(Alphabet.Italic);
                return;
            case "mathnormal":
                Letters(Alphabet.Usual);
                return;
            case "boldsymbol" or "bm" or "pmb" or "mathbfit":
                Letters(Alphabet.BoldItalic);
                return;
            case "mathbb" or "Bbb":
                Letters(Alphabet.Double);
                return;
            case "mathcal" or "mathscr" or "cal":
                Letters(Alphabet.Script);
                return;
            case "mathfrak" or "frak":
                Letters(Alphabet.Fraktur);
                return;
            case "mathsf" or "sf":
                Letters(Alphabet.Sans);
                return;
            case "mathtt" or "tt":
                Letters(Alphabet.Mono);
                return;
            case "operatorname" or "operatornamewithlimits":
                var limits = Take('*') || name.Length > 12;
                Add(new Operator(Within(Alphabet.Upright, true, said, at)) { At = at, Kind = Kind.Operator, Limits = limits ? Limits.InDisplay : Limits.None });
                return;
            case "mathop":
                Add(new Operator(ReadArgument(said, at)) { At = at, Kind = Kind.Operator, Limits = Limits.InDisplay });
                return;
            case "mathord" or "mathbin" or "mathrel" or "mathopen" or "mathclose" or "mathpunct" or "mathinner":
                var whole = Count(new Row { At = at, Kind = name switch { "mathbin" => Kind.Binary, "mathrel" => Kind.Relation, "mathopen" => Kind.Opening, "mathclose" => Kind.Closing, "mathpunct" => Kind.Punctuation, "mathinner" => Kind.Inner, _ => Kind.Ordinary } });
                whole.Nodes.AddRange(ReadArgument(said, at).Nodes);
                row.Add(whole);
                return;
            case "bmod":
                Add(new Words("mod") { At = at, Kind = Kind.Binary, IsName = true, Colour = _colour });
                return;
            case "mod":
                Add(new Space(1));
                Add(new Words("mod") { At = at, IsName = true, Colour = _colour });
                Add(new Space(1 / 3.0));
                return;
            case "pmod":
                Add(new Space(1));
                Add(new Letter('(') { Kind = Kind.Opening, At = at, Colour = _colour });
                Add(new Words("mod") { At = at, IsName = true, Colour = _colour });
                Add(new Space(1 / 3.0));
                row.Add(ReadArgument(said, at));
                Add(new Letter(')') { Kind = Kind.Closing, At = at, Colour = _colour });
                return;
            case "color" or "textcolor":
                ReadColour(row, name == "textcolor", said, at);
                return;
            case "substack":
                if (!Take('{')) throw Wrong(@"There is no { after \substack", at);
                Add(ReadGrid(GridLook.Lines, "c", default, null, at));
                return;
            case "begin":
                ReadEnvironment(row, at);
                return;
        }
        if (Symbols.TryFindMark(name, out var mark))
        {
            var (under, grows) = (name.StartsWith("under", StringComparison.Ordinal), name.Length > 8 || name is "widehat");
            Add(new Accent(mark, ReadArgument(said, at)) { At = at, Colour = _colour, IsUnder = under, Kind = mark is >= 0x23B4 and <= 0x23DF ? Kind.Operator : Kind.Ordinary, Width = (grows, grows && !name.StartsWith("wide", StringComparison.Ordinal)) });
        }
        else if (Symbols.IsFunction(name, out var withLimits))
        {
            var text = name switch { "liminf" => "lim inf", "limsup" => "lim sup", "injlim" => "inj lim", "projlim" => "proj lim", _ => name };
            Add(new Operator(new Words(text) { At = at, IsName = true, Colour = _colour }) { At = at, Kind = Kind.Operator, Limits = withLimits ? Limits.InDisplay : Limits.None });
        }
        else if (Symbols.TryFind(name, out var character, out var kind)) Add(new Letter(kind == Kind.Ordinary && name.Length > 1 && Symbols.KindOf(character) == Kind.Ordinary && char.IsLetter(char.ConvertFromUtf32(character), 0) || character == 0x2202 ? InAlphabet(character, at) : character) { Kind = kind, At = at, Colour = _colour });
        else throw Wrong($"Druk does not know {said}", at);

        void Add(Node node) => row.Add(Count(node));

        void Letters(Alphabet alphabet)
        {
            var letters = Within(alphabet, _inWord, said, at);
            if (letters.Nodes.Count == 1) row.Add(letters.Nodes[0]);
            else row.Add(letters);
        }
    }

    /// <summary>The one thing in a group, or else the group.</summary>
    public static Node Alone(Row row) => row.Nodes.Count == 1 && row.Nodes[0] is not (Space or Resize) ? row.Nodes[0] is Row { Kind: Kind.Ordinary, IsInText: false } inner ? Alone(inner) : row.Nodes[0] : row;

    private void AddNegated(List<Node> row, int at)
    {
        SkipSpaces();
        var next = ReadArgument(@"\not", at);
        if (Alone(next) is Letter { Character: var character } letter && Symbols.Not(character) is var other and not 0) row.Add(Count(new Letter(other) { Kind = letter.Kind == Kind.Ordinary && other != 0x2204 ? Kind.Relation : letter.Kind, At = at, Colour = _colour }));
        else row.Add(Count(new Ruled(next, Ruling.Not) { Kind = Alone(next).Kind, At = at, Colour = _colour }));
    }

    private void SetLimits(List<Node> row, Limits limits, string said, int at)
    {
        if (row.Count == 0 || row[^1].Kind != Kind.Operator || row[^1] is not (Letter or Operator)) throw Wrong($"{said} has to follow a sum, an integral or another operator", at);
        if (row[^1] is Letter letter) row[^1] = Count(new Operator(letter) { Kind = Kind.Operator, At = letter.At, Limits = limits });
        else if (row[^1] is Operator known) known.Limits = limits;
    }

    private void ReadColour(List<Node> row, bool oneArgument, string said, int at)
    {
        SkipSpaces();
        var model = More && _text[_at] == '[' ? ReadName(said, '[', ']') : null;
        var name = ReadName(said);
        var before = _colour;
        _colour = FindColour(model, name) ?? throw Wrong($"Druk does not know the colour '{name}'. Write it as #rrggbb", at);
        // In LaTeX \color holds until the group ends. With braces after it, everybody means only what is in them, as on web pages.
        SkipSpaces();
        if (!oneArgument && !(More && _text[_at] == '{')) return;
        // What is coloured keeps the room that it has without a colour. Only a change of size must not get out of the braces.
        var inside = ReadArgument(said, at);
        if (inside.Nodes.Exists(node => node is Resize)) row.Add(inside);
        else row.AddRange(inside.Nodes);
        _colour = before;
    }

    private static Colour? FindColour(string? model, string name)
    {
        if (model is null or "HTML" && name.TrimStart('#') is { Length: 6 or 3 } digits && (model is not null || name.StartsWith('#')) && digits.All(char.IsAsciiHexDigit)) return Colour.Hex(digits);
        if (model is "rgb" or "RGB" && name.Split(',') is { Length: 3 } parts)
        {
            Span<byte> values = stackalloc byte[3];
            for (var i = 0; i < 3; i++)
            {
                if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var value) || !(value <= (model == "rgb" ? 1 : 255))) return null;
                values[i] = (byte)Math.Round(model == "rgb" ? value * 255 : value);
            }
            return new(values[0], values[1], values[2]);
        }
        return model is not null ? null : name switch
        {
            "black" => Colour.Black,
            "white" => Colour.White,
            "red" => Colour.Hex("d0021b"),
            "green" => Colour.Hex("1b7f2a"),
            "blue" => Colour.Hex("1f4fd8"),
            "cyan" => Colour.Hex("008fb3"),
            "magenta" => Colour.Hex("c2187a"),
            "yellow" => Colour.Hex("d9a400"),
            "orange" => Colour.Hex("d96b00"),
            "purple" or "violet" => Colour.Hex("7b2fbe"),
            "brown" => Colour.Hex("8b5a2b"),
            "teal" => Colour.Hex("00807a"),
            "gray" or "grey" => Colour.Grey(128),
            "darkgray" => Colour.Grey(64),
            "lightgray" => Colour.Grey(191),
            _ => null,
        };
    }

    /// <summary>A length as TeX writes it after a command without braces: <c>\kern 3mu</c>.</summary>
    private string ReadLength(string said)
    {
        SkipSpaces();
        var start = _at;
        while (More && (char.IsAsciiDigit(_text[_at]) || _text[_at] is '.' or '-' or '+')) _at++;
        SkipSpaces();
        var end = Math.Min(_at + 2, _text.Length);
        if (start == _at || end - _at < 2) throw Wrong($"There is no length after {said}", start);
        _at = end;
        return _text[start..end];
    }

    /// <summary>A length in sizes of the letters.</summary>
    private double Length(string text, int at)
    {
        var digits = text.TrimEnd();
        if (digits.Length > 2 && double.TryParse(digits.AsSpan(0, digits.Length - 2).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && Math.Abs(number) <= 10_000)
        {
            var width = number * digits[^2..] switch { "em" => 1, "ex" => 0.45, "mu" => 1 / 18.0, "pt" => 1 / _points, "mm" => 72 / 25.4 / _points, "cm" => 72 / 2.54 / _points, "in" => 72 / _points, _ => double.NaN };
            if (Math.Abs(width) <= 100) return width;
        }
        throw Wrong($"'{text}' is no length that can be used here", at);
    }

    private int ReadBracket(string said, int at)
    {
        SkipSpaces();
        if (!More) throw Wrong($"There is no bracket after {said}", at);
        var start = _at;
        int character;
        if (Command(out var end) is { } name)
        {
            _at = end;
            if (name is "{" or "}") return name[0];
            if (name == "|") return 0x2016;
            if (Symbols.TryFind(name, out character, out _) && Symbols.Bracket(character) is var known and not 0) return known;
        }
        else
        {
            character = TakeCharacter();
            if (character == '.') return 0;
            if (Symbols.Bracket(character) is var known and not 0) return known;
        }
        throw Wrong($"'{_text[start.._at]}' is no bracket that can stand after {said}", start);
    }

    private Fence ReadFence(int at)
    {
        List<int> marks = [ReadBracket(@"\left", at)];
        var parts = new List<Row>();
        while (true)
        {
            parts.Add(ReadRow(End.Fence));
            var command = TakeCommand();
            marks.Add(ReadBracket("\\" + command, _at));
            if (command == "right") return new(parts, marks) { Kind = Kind.Inner, At = at, Colour = _colour };
        }
    }

    /// <summary>Words, with formulas between dollars among them.</summary>
    private Row TextArgument(string said, int at)
    {
        if (!Take('{')) throw Wrong($"There is no {{ after {said}", at);
        if (++_depth > Deepest) throw Wrong($"The formula has groups inside groups over {Deepest} deep", at);
        var row = Count(new Row { At = at });
        var words = new StringBuilder();
        var (braces, start) = (0, _at);
        while (true)
        {
            if (!More) throw Wrong("A { has no }", start - 1);
            var character = _text[_at];
            if (character == '\\')
            {
                var place = _at;
                var name = TakeCommand();
                if (name is "%" or "$" or "#" or "&" or "_" or "{" or "}") words.Append(name);
                else if (name is " " or "," or ";" or ":" or "\n" or "space" or "quad") words.Append(name == "quad" ? "\u2003" : " ");
                else if (name is "text" or "textrm" or "textbf" or "textit" or "emph" or "mathrm" or "textnormal" or "textup" or "textsf" or "texttt")
                {
                    Finish();
                    row.Nodes.Add(TextArgument("\\" + name, place));
                }
                else if (name is "ldots" or "dots" or "textellipsis") words.Append('…');
                else if (Symbols.TryFind(name, out var sign, out _)) words.Append(char.ConvertFromUtf32(sign));
                else throw Wrong($"Druk does not know \\{name} in text", place);
                continue;
            }
            _at++;
            switch (character)
            {
                case '{':
                    braces++;
                    break;
                case '}' when braces-- == 0:
                    Finish();
                    _depth--;
                    return row;
                case '}':
                    break;
                case '$':
                    Finish();
                    var formula = ReadRow(End.Dollar);
                    formula.IsInText = true;
                    row.Nodes.Add(formula);
                    _at++;
                    break;
                case '~':
                    words.Append('\u00A0');
                    break;
                case '`' or '\'':
                    var twice = More && _text[_at] == character;
                    if (twice) _at++;
                    words.Append(character == '`' ? twice ? '“' : '‘' : twice ? '”' : '’');
                    break;
                case '-' when More && _text[_at] == '-':
                    _at++;
                    if (More && _text[_at] == '-')
                    {
                        _at++;
                        words.Append('—');
                    }
                    else words.Append('–');
                    break;
                default:
                    if (!char.IsWhiteSpace(character) || character == '\u00A0') words.Append(character);
                    else if (words.Length == 0 || words[^1] != ' ') words.Append(' ');
                    break;
            }
        }

        void Finish()
        {
            if (words.Length > 0) row.Nodes.Add(Count(new Words(words.ToString()) { At = start, Colour = _colour, Bold = said == @"\textbf", Italic = said is @"\textit" or @"\emph", Alphabet = said switch { @"\textsf" => Alphabet.Sans, @"\texttt" => Alphabet.Mono, _ => Alphabet.Usual } }));
            words.Clear();
            start = _at;
        }
    }

    private void ReadEnvironment(List<Node> row, int at)
    {
        var name = ReadName(@"\begin");
        var plain = name.TrimEnd('*');
        (GridLook Look, string Columns, int Open, int Close)? known = plain switch
        {
            "matrix" => (GridLook.Matrix, "c", 0, 0),
            "pmatrix" => (GridLook.Matrix, "c", '(', ')'),
            "bmatrix" => (GridLook.Matrix, "c", '[', ']'),
            "Bmatrix" => (GridLook.Matrix, "c", '{', '}'),
            "vmatrix" => (GridLook.Matrix, "c", '|', '|'),
            "Vmatrix" => (GridLook.Matrix, "c", 0x2016, 0x2016),
            "smallmatrix" => (GridLook.Small, "c", 0, 0),
            "cases" => (GridLook.Cases, "l", '{', 0),
            "dcases" => (GridLook.DisplayCases, "l", '{', 0),
            "rcases" => (GridLook.Cases, "l", 0, '}'),
            "aligned" or "align" or "split" or "alignedat" or "alignat" or "eqnarray" => (GridLook.Aligned, plain == "eqnarray" ? "rcl" : "rl", 0, 0),
            "gathered" or "gather" or "multline" or "equation" or "displaymath" or "math" => (GridLook.Gathered, "c", 0, 0),
            "array" => (GridLook.Array, "c", 0, 0),
            _ => null,
        };
        if (known is not var (look, columns, open, close)) throw Wrong($"Druk does not know the environment '{name}'", at);
        SkipSpaces();
        // Whether the top or the bottom stands on the line. Other brackets here are a part of the formula: [a, b] &= ab - ba.
        if (plain is "array" or "aligned" or "alignedat" or "gathered" && More && _text[_at] == '[' && _text.IndexOf(']', _at) is > 0 and var ended && ended - _at < 6 && _text[(_at + 1)..ended].Trim() is "t" or "b" or "c") _at = ended + 1;
        if (plain is "alignedat" or "alignat") ReadName(@"\begin{" + name + "}"); // how many pairs there are, which the rows show
        var uprights = new List<int>();
        if (look == GridLook.Array)
        {
            var asked = new StringBuilder();
            var place = _at;
            foreach (var ch in ReadName(@"\begin{array}"))
            {
                if (ch is 'l' or 'c' or 'r') asked.Append(ch);
                else if (ch == '|') uprights.Add(asked.Length);
                else if (ch != ' ') throw Wrong($"Druk does not know the column '{ch}' of an array, only l, c, r and |", place);
            }
            columns = asked.Length > 0 ? asked.ToString() : "c";
        }
        var grid = ReadGrid(look, columns, (open, close), name, at, uprights);
        if (look == GridLook.Array && grid.Rows.Exists(cells => cells.Count > columns.Length)) throw Wrong($"The array has more columns than the {columns.Length} it says", at);
        row.Add(Count(grid));
    }

    /// <summary>Reads rows of cells to the end of an environment, to a brace when it has no name, or to the end of the text when it does not begin anywhere.</summary>
    private Grid ReadGrid(GridLook look, string columns, (int Open, int Close) brackets, string? name, int at, List<int>? uprights = null)
    {
        var end = name is not null ? End.Cell : look == GridLook.Lines ? End.Cell : End.Text;
        var rows = new List<List<Row>> { new() };
        var (lines, gaps) = (new List<int>(), new Dictionary<int, double>());
        while (true)
        {
            var isNew = rows[^1].Count == 0;
            SkipSpaces();
            while (isNew && Command(out var after) == "hline")
            {
                _at = after;
                lines.Add(rows.Count - 1);
                SkipSpaces();
            }
            var isLast = !More || Command(out _) == "end" || end == End.Cell && name is null && _text[_at] == '}';
            var cell = isLast ? Count(new Row { At = _at }) : ReadCell(end, name is null);
            rows[^1].Add(cell);
            if (rows[^1].Count > MostColumns) throw Wrong($"There are over {MostColumns} columns", at);
            if (!More && end == End.Text) break;
            if (!More) throw Wrong(name is null ? "A { has no }" : $@"A \begin{{{name}}} has no \end", at);
            if (_text[_at] == '&') _at++;
            else if (_text[_at] == '}')
            {
                _at++;
                break;
            }
            else if (Command(out var next) == "end")
            {
                var place = _at;
                _at = next;
                var other = ReadName(@"\end");
                if (other != name) throw Wrong($@"\begin{{{name}}} ends with \end{{{other}}}", place);
                break;
            }
            else
            {
                _at = next;
                Take('*');
                var place = _at;
                SkipSpaces();
                if (More && _text[_at] == '[' && _text.IndexOf(']', _at) is > 0 and var close && close - _at < 12 && IsLength(_text.AsSpan(_at + 1, close - _at - 1))) gaps[rows.Count - 1] = Math.Clamp(Length(ReadName(@"\\", '[', ']'), place), -2, 20);
                rows.Add([]);
            }
        }
        if (rows.Count > 1 && rows[^1] is [{ Nodes.Count: 0 }]) rows.RemoveAt(rows.Count - 1); // the last line ended with \\, or has only a line under it
        lines.RemoveAll(line => line > rows.Count);
        return new(rows, look) { Kind = brackets == default ? Kind.Ordinary : Kind.Inner, At = at, Colour = _colour, Columns = columns, Brackets = brackets, Lines = lines, Gaps = gaps, Uprights = uprights ?? [] };

        static bool IsLength(ReadOnlySpan<char> text) => text.Trim() is { Length: > 2 } length && length[^2..] is "em" or "ex" or "pt" or "mm" or "cm" or "mu" or "in" && double.TryParse(length[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    private Row ReadCell(End end, bool inBraces)
    {
        if (!inBraces || end != End.Cell) return ReadRow(end);
        // In the braces of \substack a row may end with the brace, which otherwise is a mistake.
        if (++_depth > Deepest) throw Wrong($"The formula has groups inside groups over {Deepest} deep", _at);
        var row = Count(new Row { At = _at });
        for (SkipSpaces(); More && _text[_at] != '}' && !IsOver(End.Cell); SkipSpaces()) ReadOne(row.Nodes);
        _depth--;
        return row;
    }
}
