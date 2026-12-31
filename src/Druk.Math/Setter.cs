using System.Text;
using Druk.Typography;
using static Druk.Formulas.Constant;

namespace Druk.Formulas;

/// <summary>
/// Sets a formula: how large everything is and where it stands. The rules are those of TeX (The TeXbook, appendix G), with the measures that the table <c>MATH</c> of the
/// font gives where TeX has its own.
/// </summary>
/// <param name="table">The font of the formula.</param>
/// <param name="points">Size of the letters.</param>
/// <param name="colour">Their colour, where the formula does not say another.</param>
/// <param name="words">The typeface of words that are not mathematics; unless given, they are in the font of the formula.</param>
internal sealed class Setter(MathTable table, double points, Colour colour, FontFamily? words)
{
    /// <summary>How large things are just here.</summary>
    /// <param name="Size">On a line of its own, in text, or in a script.</param>
    /// <param name="Cramped">Whether superscripts stand lower, because there is something above.</param>
    private readonly record struct Look(Size Size, bool Cramped)
    {
        public bool IsScript => Size >= Size.Script;

        public int Level => Size switch { Size.Script => 1, Size.Smallest => 2, _ => 0 };

        public Look Tight => this with { Cramped = true };

        public Look Above => this with { Size = Size >= Size.Script ? Size.Smallest : Size.Script };

        public Look Below => Above.Tight;

        /// <summary>For the two parts of a fraction.</summary>
        public Look Part => this with { Size = Size switch { Size.Display => Size.Text, Size.Text => Size.Script, _ => Size.Smallest } };
    }

    private const int MostBoxes = 60_000;
    private const double Thin = 3 / 18.0, Medium = 4 / 18.0, Thick = 5 / 18.0;
    private const double Unseen = 0.12; // room where a bracket could be, on both sides of a fraction

    /// <summary>
    /// The room between two neighbours, from Ordinary to Inner: 1 thin, 2 medium, 3 thick, and with a minus not among scripts. A sign for two things never stands beside
    /// what would make it one for one thing.
    /// </summary>
    private static ReadOnlySpan<sbyte> Rooms =>
    [
        0, 1, -2, -3, 0, 0, 0, -1,
        1, 1, 0, -3, 0, 0, 0, -1,
        -2, -2, 0, 0, -2, 0, 0, -2,
        -3, -3, 0, 0, -3, 0, 0, -3,
        0, 0, 0, 0, 0, 0, 0, 0,
        0, 1, -2, -3, 0, 0, 0, -1,
        -1, -1, 0, -1, -1, -1, -1, -1,
        -1, 1, -2, -3, -1, 0, -1, -1,
    ];

    private int _boxes;

    private double Em(Look look) => points * look.Level switch { 0 => 1, 1 => table.ScriptScale, _ => table.SmallestScale };

    private double Of(Constant constant, Look look) => table[constant] * Em(look) / table.Font.UnitsPerEm;

    private Colour Ink(Node node) => node.Colour ?? colour;

    private T Count<T>(T box) where T : Box => ++_boxes <= MostBoxes ? box : throw new WrongFormulaException("The formula has too many parts.");

    public Box Set(Row formula, bool isDisplay) => Set(formula, new Look(isDisplay ? Size.Display : Size.Text, false));

    private Box Set(Row row, Look look, bool afterNothing = false)
    {
        if (row.IsInText && look.Size == Size.Display) look = look with { Size = Size.Text };
        var line = Count(new Box());
        var kinds = Kinds(row.Nodes, afterNothing);
        Kind? before = afterNothing ? Kind.Ordinary : null;
        Box? last = null;
        ulong taken = 0;
        for (var i = 0; i < row.Nodes.Count; i++)
        {
            var node = row.Nodes[i];
            switch (node)
            {
                case Resize resize:
                    look = look with { Size = resize.Size };
                    continue;
                case Space space:
                    Settle(null);
                    line.Width += space.Width * Em(look);
                    continue;
            }
            var box = Set(node, look);
            var neighbour = last as GlyphBox;
            Settle(box);
            if (before is { } left && Rooms[(int)left * 8 + (int)kinds[i]] is not 0 and var room && (room > 0 || !look.IsScript)) line.Width += Math.Abs(room) switch { 1 => Thin, 2 => Medium, _ => Thick } * Em(look);
            else if (node is Letter { InWord: true } && i > 0 && row.Nodes[i - 1] is Letter { InWord: true } && neighbour is { } one && box is GlyphBox two && one.Size == two.Size)
            {
                var (kern, own) = table.Font.Kern(Script.Latin, one.Glyph, two.Glyph, ref taken);
                line.Width += (kern + own) * one.Size / table.Font.UnitsPerEm;
            }
            else taken = 0;
            line.Put(box, line.Width, 0);
            line.Width += box.Width;
            (before, last) = (kinds[i], box);
        }
        Settle(null);
        return line;

        // A leaning letter reaches over its width, which matters only when something upright comes next.
        void Settle(Box? next)
        {
            if (last is { Slant: not 0 } && next is not GlyphBox { Leans: true }) line.Width += last.Slant;
            last = null;
        }
    }

    /// <summary>What every node is to its neighbours, once it is known which signs stand between two things.</summary>
    private static Kind[] Kinds(List<Node> nodes, bool afterNothing)
    {
        var kinds = nodes.ConvertAll(node => node.Kind).ToArray();
        PairLines(nodes, kinds);
        var last = -1;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is Space or Resize) continue;
            var before = last >= 0 ? kinds[last] : (Kind?)null;
            if (kinds[i] == Kind.Binary && (before is null && !afterNothing || before is Kind.Binary or Kind.Operator or Kind.Relation or Kind.Opening or Kind.Punctuation)) kinds[i] = Kind.Ordinary;
            else if (kinds[i] is Kind.Relation or Kind.Closing or Kind.Punctuation && before == Kind.Binary) kinds[last] = Kind.Ordinary;
            last = i;
        }
        if (last >= 0 && kinds[last] == Kind.Binary) kinds[last] = Kind.Ordinary;
        return kinds;
    }

    /// <summary>
    /// Finds the upright lines that are brackets, so that the minus in |-x| belongs to the x and the one in ||x|-|y|| stands between two things. A line closes what the same
    /// line has opened within the same brackets, when there is something that it can end; so the one in P(A|B) is no bracket.
    /// </summary>
    private static void PairLines(List<Node> nodes, Kind[] kinds)
    {
        if (!nodes.Exists(node => Line(node) != 0)) return;
        var open = new List<(int At, int Line)>(); // 0 is a bracket
        var before = Kind.Opening;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is Space or Resize) continue;
            var kind = kinds[i];
            if (Line(nodes[i]) is not 0 and var line)
            {
                if (before is Kind.Ordinary or Kind.Closing or Kind.Inner && open.Count > 0 && open[^1].Line == line)
                {
                    (kinds[open[^1].At], kinds[i], kind) = (Kind.Opening, Kind.Closing, Kind.Closing);
                    open.RemoveAt(open.Count - 1);
                }
                else
                {
                    open.Add((i, line));
                    kind = Kind.Opening;
                }
            }
            else if (kind == Kind.Opening) open.Add((i, 0));
            else if (kind == Kind.Closing && nodes[i] is not Letter { Character: '!' or '?' } && open.FindLastIndex(one => one.Line == 0) is >= 0 and var from) open.RemoveRange(from, open.Count - from);
            before = kind;
        }

        static int Line(Node node) => (node is Scripted { Body: var body } ? body is Row row ? Reader.Alone(row) : body : node) is Letter { Character: '|' or 0x2016, Kind: Kind.Ordinary } line ? line.Character : 0;
    }

    private Box Set(Node node, Look look) => node switch
    {
        Row row => Set(row, look),
        Letter letter => Symbols.IsLarge(letter.Character, out _) ? Large(letter, look) : Glyph(letter.Character, Ink(letter), look, letter.At),
        Words text => Write(text, look),
        Operator name => Set(name.Name, look),
        Scripted scripts => SetScripts(scripts, look),
        Fraction fraction => Set(fraction, look),
        Root root => Set(root, look),
        Fence fence => Set(fence, look),
        Big big => Bracket(big.Character, big.Level switch { 1 => 1.18, 2 => 1.66, 3 => 2.38, _ => 2.86 } * Em(look), Ink(big), look),
        Accent accent => Set(accent, look),
        Ruled ruled => Set(ruled, look),
        Stack stack => Set(stack, look),
        Phantom phantom => Set(phantom, look),
        Grid grid => Set(grid, look),
        _ => throw new WrongFormulaException($"Druk does not know {node.GetType().Name}."),
    };

    /// <summary>A character in the font of the formula.</summary>
    private GlyphBox Glyph(int character, Colour ink, Look look, int at)
    {
        var glyph = table.Font.Glyph(character);
        if (glyph == 0) throw new WrongFormulaException($"The font {table.Font.Name} has no {Name(character)} (character {at + 1}).");
        return Glyph(table.Small(glyph, look.Level), character, ink, look);
    }

    private static string Name(int character) => Rune.IsControl(new(character)) || Rune.IsWhiteSpace(new(character)) ? $"U+{character:X4}" : $"'{char.ConvertFromUtf32(character)}' (U+{character:X4})";

    private GlyphBox Glyph(ushort glyph, int character, Colour ink, Look look)
    {
        double size = Em(look), unit = size / table.Font.UnitsPerEm;
        var reach = table.Reach(glyph);
        return Count(new GlyphBox(table.Font, size, ink, glyph, char.ConvertFromUtf32(character))
        {
            Width = table.Font.Advance(glyph) * unit,
            Height = reach.Top * unit,
            Depth = -reach.Bottom * unit,
            Slant = (table.Slant(glyph) ?? 0) * unit,
            Leans = Symbols.Leans(character),
        });
    }

    /// <summary>A sum or an integral, larger on a line of its own, with its middle at the height of a minus.</summary>
    private Box Large(Letter letter, Look look)
    {
        var plain = Glyph(letter.Character, Ink(letter), look, letter.At);
        if (look.Size == Size.Display)
        {
            foreach (var (glyph, length) in table.Sizes(plain.Glyph, across: false))
            {
                if (length <= plain.Total / Em(look) * table.Font.UnitsPerEm + 1) continue;
                plain = Glyph(glyph, letter.Character, Ink(letter), look);
                if (length >= table.LeastOperator) break;
            }
        }
        return Centred(plain, look);
    }

    /// <summary>Moves a box so that its middle is at the height of a minus.</summary>
    private Box Centred(Box box, Look look)
    {
        var centred = Count(Box.Around(box.Width)).Put(box, 0, Of(AxisHeight, look) - (box.Height - box.Depth) / 2);
        centred.Slant = box.Slant;
        return centred;
    }

    private Box Write(Words text, Look look)
    {
        var isOwn = text.IsName || words is null || text.Alphabet != Alphabet.Usual;
        var font = isOwn ? table.Font : words!.Pick(text.Bold, text.Italic) ?? throw new WrongFormulaException($"The typeface for words has no {(text.Bold ? text.Italic ? "bold italic" : "bold" : "italic")} font (character {text.At + 1}).");
        var (alphabet, outlines) = (text.Alphabet != Alphabet.Usual ? text.Alphabet : text.Bold ? text.Italic ? Alphabet.BoldItalic : Alphabet.Bold : text.Italic ? Alphabet.Italic : Alphabet.Usual, Outlines.Of(font));
        double size = Em(look), unit = size / font.UnitsPerEm;
        var line = Count(new Box());
        ushort before = 0;
        ulong taken = 0;
        foreach (var rune in Accents.Compose(text.Text).EnumerateRunes())
        {
            if (Rune.IsControl(rune) || Scripts.NeedMore(rune.Value)) throw new WrongFormulaException($"The words have a character that cannot be set, U+{rune.Value:X4} (character {text.At + 1}).");
            var character = rune.Value;
            if (ReferenceEquals(font, table.Font) && alphabet != Alphabet.Usual) // a font for formulas has other alphabets instead of other weights
            {
                var other = Symbols.In(alphabet, character);
                if (other == 0 && Rune.IsLetter(rune))
                {
                    var (look1, advice) = alphabet switch { Alphabet.Sans => ("sans serif", ""), Alphabet.Mono => ("monospaced", ""), Alphabet.Italic => ("italic", " Give a typeface for words."), _ => ("bold", " Give a typeface for words.") };
                    throw new WrongFormulaException($"The font {font.Name} has no {look1} {Name(character)} (character {text.At + 1}).{advice}");
                }
                if (other != 0) character = other;
            }
            var glyph = font.Glyph(character);
            if (glyph == 0 && character is 0xA0 or 0x2003) glyph = font.Glyph(' ');
            if (glyph == 0) throw new WrongFormulaException($"The font {font.Name} has no {Name(character)} (character {text.At + 1}).");
            if (ReferenceEquals(font, table.Font)) glyph = table.Small(glyph, look.Level);
            if (before != 0)
            {
                var (kern, own) = font.Kern(Script.Latin, before, glyph, ref taken);
                line.Width += (kern + own) * unit;
            }
            var reach = outlines.Reach(glyph);
            var width = character == 0x2003 ? size : font.Advance(glyph) * unit;
            line.Put(Count(new GlyphBox(font, size, Ink(text), glyph, rune.ToString()) { Width = width, Height = reach.Top * unit, Depth = -reach.Bottom * unit }), line.Width, 0);
            line.Width += width;
            before = glyph;
        }
        return line;
    }

    // Scripts and limits.

    private Box SetScripts(Scripted scripts, Look look)
    {
        var body = scripts.Body is Row row ? Reader.Alone(row) : scripts.Body;
        var integral = false;
        var limits = body switch
        {
            Operator { Limits: var asked } => asked,
            Letter letter when Symbols.IsLarge(letter.Character, out integral) => integral ? Limits.None : Limits.InDisplay,
            Accent { Mark: >= 0x23B4 and <= 0x23DF } or Stack { Grows: true } => Limits.Always,
            _ => Limits.None,
        };
        var box = Set(body, look);
        if (limits == Limits.Always || limits == Limits.InDisplay && look.Size == Size.Display) return WithLimits(box, scripts.Above, scripts.Below, look);

        var isLarge = (body is Operator { Name: var name } ? name : body) is Letter { Character: var character } && Symbols.IsLarge(character, out _);
        var glyph = box as GlyphBox ?? (body is Accent { IsUnder: false } && Reader.Alone(((Accent)body).Body) is Letter ? box : null); // an accent does not lift the scripts of its letter
        var (above, below) = (scripts.Above is { } up ? Set(up, look.Above) : null, scripts.Below is { } down ? Set(down, look.Below) : null);
        double rise = Of(look.Cramped ? SuperscriptShiftUpCramped : SuperscriptShiftUp, look), drop = Of(SubscriptShiftDown, look);
        if (glyph is null) // the font measures this at the size of the letter, where TeX takes that of the scripts
        {
            rise = Math.Max(rise, box.Height - Of(SuperscriptBaselineDropMax, look));
            drop = Math.Max(drop, box.Depth + Of(SubscriptBaselineDropMin, look));
        }
        if (above is not null) rise = Math.Max(rise, above.Depth + Of(SuperscriptBottomMin, look));
        if (below is not null) drop = Math.Max(drop, below.Height - Of(SubscriptTopMax, look));
        if (above is not null && below is not null)
        {
            var gap = rise - above.Depth - (below.Height - drop);
            if (Of(SubSuperscriptGapMin, look) - gap is > 0 and var missing)
            {
                drop += missing;
                if (Of(SuperscriptBottomMaxWithSubscript, look) - (rise - above.Depth) is > 0 and var lift)
                {
                    var both = Math.Min(lift, missing);
                    (rise, drop) = (rise + both, drop - both);
                }
            }
        }
        var whole = Count(new Box()).Put(box, 0, 0);
        whole.Width = box.Width + (isLarge ? 0 : box.Slant);
        var end = 0.0;
        // The sign of an integral has its slant in its width, a letter has not.
        if (above is not null)
        {
            var x = box.Width + (isLarge ? 0 : box.Slant) + Closer(box, above, Corner.TopRight, Corner.BottomLeft, rise - above.Depth, box.Height, rise, look);
            whole.Put(above, x, rise);
            end = x + above.Width;
        }
        if (below is not null)
        {
            var x = box.Width - (isLarge ? box.Slant : 0) + Closer(box, below, Corner.BottomRight, Corner.TopLeft, below.Height - drop, -box.Depth, -drop, look);
            whole.Put(below, x, -drop);
            end = Math.Max(end, x + below.Width);
        }
        whole.Width = Math.Max(whole.Width, end + Of(SpaceAfterScript, look));
        return whole;
    }

    /// <summary>How much closer to its letter a script stands, by the corners of both: as much as they allow at the edge of the script and at the edge of the letter.</summary>
    private double Closer(Box body, Box script, Corner corner, Corner other, double edge, double end, double shift, Look look)
    {
        if (body is not GlyphBox { Glyph: var glyph, Size: var size }) return 0;
        var first = script;
        while (first is not GlyphBox && first is { Parts: [{ X: 0, Y: 0, Box: var inner }, ..] }) first = inner;
        double unit = size / table.Font.UnitsPerEm, small = first is GlyphBox one ? one.Size / table.Font.UnitsPerEm : 1;
        // The specification says to take the smaller of the two, and then a script may lie on its letter. Fonts also ask for more room under W and Y than there is
        // under any letter, and for so little at P and V that small letters touch.
        var kern = Math.Max(At(edge), At(end));
        return corner == Corner.BottomRight ? Math.Clamp(kern, -0.075 * size, 0) : kern;

        double At(double height) => table.Kern(glyph, corner, height / unit) * unit + (first is GlyphBox { Glyph: var own } same && ReferenceEquals(same.Font, table.Font) ? table.Kern(own, other, (height - shift) / small) * small : 0);
    }

    private Box WithLimits(Box box, Row? above, Row? below, Look look)
    {
        var (up, down) = (above is null ? null : Set(above, look.Above), below is null ? null : Set(below, look.Below));
        double width = Math.Max(box.Width, Math.Max(up?.Width ?? 0, down?.Width ?? 0)), lean = box.Slant / 2;
        var whole = Count(Box.Around(width)).Put(box, (width - box.Width) / 2, 0);
        if (up is not null) whole.Put(up, (width - up.Width) / 2 + lean, box.Height + Math.Max(Of(UpperLimitGapMin, look) + up.Depth, Of(UpperLimitBaselineRiseMin, look)));
        if (down is not null) whole.Put(down, (width - down.Width) / 2 - lean, -box.Depth - Math.Max(Of(LowerLimitGapMin, look) + down.Height, Of(LowerLimitBaselineDropMin, look)));
        return whole;
    }

    private Box Set(Stack stack, Look look)
    {
        if (!stack.Grows) return WithLimits(Set(stack.Body, look), stack.Above, stack.Below, look);
        var (up, down) = (stack.Above is null ? null : Set(stack.Above, look.Above), stack.Below is null ? null : Set(stack.Below, look.Below));
        var letter = (Letter)stack.Body;
        double em = Em(look), width = Math.Max(Math.Max(up?.Width ?? 0, down?.Width ?? 0) + 0.7 * em, 1.6 * em);
        var arrow = Grown(Glyph(letter.Character, Ink(letter), look, letter.At), letter.Character, width, Ink(letter), look, covers: true);
        var whole = Count(Box.Around(arrow.Width)).Put(arrow, 0, 0);
        if (up is { Width: > 0 }) whole.Put(up, (arrow.Width - up.Width) / 2, arrow.Height + Of(StretchStackGapAboveMin, look) * 1.5 + up.Depth);
        if (down is { Width: > 0 }) whole.Put(down, (arrow.Width - down.Width) / 2, -arrow.Depth - Of(StretchStackGapBelowMin, look) * 1.5 - down.Height);
        return whole;
    }

    // Fractions and roots.

    private Box Set(Fraction fraction, Look look)
    {
        if (fraction.Size is { } size) look = look with { Size = size };
        var (part, isDisplay) = (fraction.IsContinued ? look : look.Part, look.Size == Size.Display);
        var (above, below) = (Set(fraction.Above, part), Set(fraction.Below, part.Tight));
        double width = Math.Max(above.Width, below.Width), rise, drop;
        double axis = Of(AxisHeight, look), thickness = Of(FractionRuleThickness, look);
        if (fraction.HasLine)
        {
            rise = Math.Max(Of(isDisplay ? FractionNumeratorDisplayStyleShiftUp : FractionNumeratorShiftUp, look), axis + thickness / 2 + Of(isDisplay ? FractionNumDisplayStyleGapMin : FractionNumeratorGapMin, look) + above.Depth);
            drop = Math.Max(Of(isDisplay ? FractionDenominatorDisplayStyleShiftDown : FractionDenominatorShiftDown, look), below.Height - axis + thickness / 2 + Of(isDisplay ? FractionDenomDisplayStyleGapMin : FractionDenominatorGapMin, look));
        }
        else
        {
            (rise, drop) = (Of(isDisplay ? StackTopDisplayStyleShiftUp : StackTopShiftUp, look), Of(isDisplay ? StackBottomDisplayStyleShiftDown : StackBottomShiftDown, look));
            var missing = Of(isDisplay ? StackDisplayStyleGapMin : StackGapMin, look) - (rise - above.Depth - (below.Height - drop));
            if (missing > 0) (rise, drop) = (rise + missing / 2, drop + missing / 2);
        }
        var body = Count(Box.Around(width)).Put(above, (width - above.Width) / 2, rise);
        if (fraction.HasLine) body.Put(Rule(width, thickness, Ink(fraction)), 0, axis - thickness / 2);
        body.Put(below, (width - below.Width) / 2, -drop);
        var side = Unseen * Em(look);
        if (fraction.Brackets is not (not 0, not 0)) return Count(Box.Around(width + 2 * side)).Put(body, side, 0);
        var needed = Around(body, look);
        return Between([Bracket(fraction.Brackets.Open, needed, Ink(fraction), look), body, Bracket(fraction.Brackets.Close, needed, Ink(fraction), look)]);
    }

    private RuleBox Rule(double width, double thickness, Colour ink) => Count(new RuleBox(ink) { Width = width, Height = thickness });

    private Box Set(Root root, Look look)
    {
        var inside = Set(root.Inside, look.Tight);
        double gap = Of(look.Size == Size.Display ? RadicalDisplayStyleVerticalGap : RadicalVerticalGap, look), thickness = Of(RadicalRuleThickness, look);
        // The line and the room under it take part in the height, so a letter without a tail gets the same root as one with it.
        var (height, depth) = (Math.Max(inside.Height, 0), Math.Max(inside.Depth, 0));
        var sign = Bracket(0x221A, height + depth + gap + thickness, Ink(root), look, centred: false);
        gap = Math.Max(gap, (gap + sign.Total - thickness - height - depth) / 2);
        var top = height + gap + thickness;
        var whole = Count(new Box());
        if (root.Degree is { } wanted)
        {
            var degree = Set(wanted, new Look(Size.Smallest, look.Cramped));
            var before = Of(RadicalKernBeforeDegree, look);
            whole.Put(degree, before, top - sign.Total + table.DegreeRise * sign.Total + 0.06 * Em(look) + degree.Depth); // a little higher than the font says, or it touches the tick of a small root
            whole.Width = Math.Max(before, before + degree.Width + Math.Max(Of(RadicalKernAfterDegree, look), -degree.Width - before));
        }
        whole.Put(sign, whole.Width, top - sign.Height);
        whole.Width += sign.Width;
        if (sign is PiecesBox joined) joined.Line = (inside.Width, thickness);
        else whole.Put(Rule(inside.Width, thickness, Ink(root)), whole.Width, top - thickness);
        whole.Put(inside, whole.Width, 0);
        whole.Width += inside.Width;
        whole.Height = Math.Max(whole.Height, top + Of(RadicalExtraAscender, look));
        return whole;
    }

    // Brackets.

    /// <summary>How high brackets around something are: nearly as high as twice its larger half, seen from the height of a minus.</summary>
    private double Around(Box body, Look look, bool isGrid = false)
    {
        var axis = Of(AxisHeight, look);
        var half = Math.Max(body.Height - axis, body.Depth + axis);
        return Math.Max(half * 2 * 0.901, half * 2 - (isGrid ? 0.1 : 0.5) * Em(look)); // rows of a matrix look bare when they stick out
    }

    private Box Set(Fence fence, Look look)
    {
        var parts = fence.Parts.ConvertAll(part => Set(part, look));
        var needed = 0.0;
        for (var i = 0; i < parts.Count; i++) needed = Math.Max(needed, Around(parts[i], look, Reader.Alone(fence.Parts[i]) is Grid));
        var all = new List<Box>();
        for (var i = 0; i < fence.Marks.Count; i++)
        {
            all.Add(Bracket(fence.Marks[i], needed, Ink(fence), look));
            if (i < parts.Count) all.Add(parts[i]);
        }
        return Between(all);
    }

    private Box Between(List<Box> boxes)
    {
        var line = Count(new Box());
        foreach (var box in boxes)
        {
            line.Put(box, line.Width, 0);
            line.Width += box.Width;
        }
        return line;
    }

    /// <summary>A bracket or a root at least this high, or as high as the font has it.</summary>
    private Box Bracket(int character, double height, Colour ink, Look look, bool centred = true)
    {
        if (character == 0) return Count(new Box { Width = Unseen * Em(look) });
        // Large brackets are of the same strokes as the letters around, so they are never of the shapes for scripts.
        var glyph = table.Font.Glyph(character);
        if (glyph == 0) throw new WrongFormulaException($"The font {table.Font.Name} has no {Name(character)}.");
        var unit = Em(look) / table.Font.UnitsPerEm;
        Box box = Glyph(glyph, character, ink, look);
        if (box.Total < height)
        {
            foreach (var (one, _) in table.Sizes(glyph, across: false))
            {
                box = Glyph(one, character, ink, look);
                if (box.Total >= height) break;
            }
            if (box.Total < height && table.Parts(glyph, across: false) is { Length: > 0 } parts) box = Joined(parts, height, ink, unit, Em(look), across: false);
        }
        box.Slant = 0;
        return centred ? Centred(box, look) : box;
    }

    /// <summary>Puts a sign together from pieces, just as long as it is asked to be, or longer when its pieces do not allow less.</summary>
    private PiecesBox Joined(Part[] parts, double length, Colour ink, double unit, double size, bool across)
    {
        const int MostRounds = 400;
        var least = table.LeastOverlap;
        double asked = length / unit, once = 0, rounds = 0;
        for (var i = 0; i < parts.Length; i++) (once, rounds) = (once + (parts[i].Repeats ? 0 : parts[i].Length - least), rounds + (parts[i].Repeats ? parts[i].Length - least : 0));
        once += least; // the first piece lies over nothing
        var times = rounds > 0 ? (int)Math.Clamp(Math.Ceiling((asked - once) / rounds), 0, MostRounds) : 0;
        List<Part> all = [.. parts.SelectMany(part => Enumerable.Repeat(part, part.Repeats ? times : 1))];
        if (all.Count == 0) all.Add(parts[0]);
        double whole = all.Sum(part => part.Length) - least * (all.Count - 1), over = all.Count > 1 ? Math.Max(0, whole - asked) / (all.Count - 1) : 0;
        if ((_boxes += all.Count) > MostBoxes) throw new WrongFormulaException("The formula has too many parts.");
        var pieces = new List<Piece>();
        double at = 0, end = 0, low = 0, high = 0;
        for (var i = 0; i < all.Count; i++)
        {
            if (i > 0) at -= Math.Max(least, Math.Min(least + over, Math.Min(all[i - 1].End, all[i].Start)));
            var reach = table.Reach(all[i].Glyph);
            pieces.Add(new(all[i].Glyph, across ? at - reach.Left : 0, across ? 0 : at - reach.Bottom));
            (low, high) = i == 0 ? across ? (reach.Bottom, reach.Top) : (reach.Left, reach.Right) : across ? (Math.Min(low, reach.Bottom), Math.Max(high, reach.Top)) : (Math.Min(low, reach.Left), Math.Max(high, reach.Right));
            at += all[i].Length;
            end = Math.Max(end, at);
        }
        Smooth();
        var box = Count(new PiecesBox(size, ink, across, pieces));
        if (across) (box.Width, box.Height, box.Depth) = (end * unit, high * unit, -low * unit);
        else (box.Width, box.Height) = (parts.Max(part => table.Font.Advance(part.Glyph)) * unit, end * unit);
        return box;

        // Where outlines lie over each other the edge of a straight bar looks thicker on a screen. So all bars between two other pieces become one that just fills the room.
        void Smooth()
        {
            for (var i = 0; i < pieces.Count; i++)
            {
                if (!table.IsBar(pieces[i].Glyph, across)) continue;
                var last = i;
                while (last + 1 < pieces.Count && pieces[last + 1].Glyph == pieces[i].Glyph) last++;
                if (!all[last].Repeats && !all[i].Repeats) continue;
                double from = i > 0 ? End(i - 1) : Start(i), to = last + 1 < pieces.Count ? Start(last + 1) : End(last);
                var reach = table.Reach(pieces[i].Glyph);
                var (near, far) = across ? (reach.Left, reach.Right) : (reach.Bottom, reach.Top);
                var glyph = pieces[i].Glyph;
                pieces.RemoveRange(i, last - i + 1);
                var bar = all[i];
                all.RemoveRange(i, last - i + 1);
                if (to <= from) i--;
                else
                {
                    var stretch = (to - from) / (far - near);
                    var origin = from - near * stretch;
                    pieces.Insert(i, new(glyph, across ? origin : 0, across ? 0 : origin, stretch));
                    all.Insert(i, bar);
                }
            }
        }

        double Start(int i) => across ? pieces[i].X + table.Reach(pieces[i].Glyph).Left : pieces[i].Y + table.Reach(pieces[i].Glyph).Bottom;

        double End(int i) => across ? pieces[i].X + table.Reach(pieces[i].Glyph).Right * pieces[i].Stretch : pieces[i].Y + table.Reach(pieces[i].Glyph).Top * pieces[i].Stretch;
    }

    // Accents, lines and arrows.

    /// <summary>A sign that has grown across. Its box begins where it can be seen.</summary>
    private Box Grown(GlyphBox plain, int character, double width, Colour ink, Look look, bool covers)
    {
        var unit = plain.Size / table.Font.UnitsPerEm;
        var (glyph, wide) = (plain.Glyph, Seen(plain.Glyph));
        foreach (var (one, _) in table.Sizes(table.Font.Glyph(character), across: true))
        {
            var seen = Seen(one);
            if (covers ? wide >= width : seen > width) break;
            (glyph, wide) = (one, seen);
        }
        if (covers && wide < width && table.Parts(table.Font.Glyph(character), across: true) is { Length: > 0 } parts) return Joined(parts, width, ink, unit, plain.Size, across: true);
        var box = Glyph(glyph, character, ink, look);
        var shell = Count(Box.Around(wide)).Put(box, -table.Reach(glyph).Left * unit, 0);
        return shell;

        double Seen(ushort one) => (table.Reach(one).Right - table.Reach(one).Left) * unit;
    }

    private Box Set(Accent accent, Look look)
    {
        var only = Reader.Alone(accent.Body) as Letter;
        var body = accent.IsUnder ? Set(accent.Body, look) : only is null ? Set(accent.Body, look.Tight) : Set(only, look.Tight);
        var ink = Ink(accent);
        var letter = body as GlyphBox;
        if (letter is not null && !accent.IsUnder && table.Undotted(letter.Glyph) is var undotted && undotted != letter.Glyph) letter = Glyph(undotted, only!.Character, letter.Colour, look);
        var unit = Em(look) / table.Font.UnitsPerEm;
        var mark = Glyph(accent.Mark, ink, look with { Size = look.Size == Size.Display ? Size.Text : look.Size }, accent.At);
        var whole = Count(new Box { Width = body.Width, Slant = letter?.Slant ?? 0 }).Put(letter ?? body, 0, 0);
        if (accent.Width.Grows)
        {
            var grown = Grown(mark, accent.Mark, body.Width, ink, look, accent.Width.Covers);
            var x = letter is not null && !accent.Width.Covers && table.Hook(letter.Glyph) is { } middle ? middle * unit - grown.Width / 2 : (body.Width - grown.Width) / 2;
            if (accent.Width.Covers && x < 0) // a sign wider than what it covers pushes its neighbours away
            {
                whole = Count(new Box { Width = grown.Width }).Put(letter ?? body, -x, 0);
                x = 0;
            }
            return whole.Put(grown, x, accent.IsUnder ? -Math.Max(body.Depth, 0) : Lift());
        }
        if (body.Height > Of(FlattenedAccentBaseHeight, look) && table.Flat(mark.Glyph) is var flat && flat != mark.Glyph) mark = Glyph(flat, accent.Mark, ink, look);
        var hook = (table.Hook(mark.Glyph) ?? (table.Reach(mark.Glyph).Left + table.Reach(mark.Glyph).Right) / 2) * unit;
        var place = letter is not null ? table.Hook(letter.Glyph) * unit ?? (letter.Width + letter.Slant) / 2 : body.Width / 2;
        whole.Put(mark, place - hook, accent.IsUnder ? -Math.Max(body.Depth, 0) : Lift());
        return whole;

        // Accents are drawn at the height for a small letter.
        double Lift() => Math.Max(0, (letter ?? body).Height - Of(AccentBaseHeight, look));
    }

    private Box Set(Ruled ruled, Look look)
    {
        var body = Set(ruled.Body, ruled.Ruling == Ruling.Over ? look.Tight : look);
        var (ink, em) = (Ink(ruled), Em(look));
        var (height, depth) = (Math.Max(body.Height, 0), Math.Max(body.Depth, 0));
        var whole = Count(new Box { Width = body.Width }).Put(body, 0, 0);
        double thickness;
        switch (ruled.Ruling)
        {
            case Ruling.Over:
                thickness = Of(OverbarRuleThickness, look);
                whole.Put(Rule(body.Width, thickness, ink), 0, height + Of(OverbarVerticalGap, look));
                whole.Height += Of(OverbarExtraAscender, look);
                return whole;
            case Ruling.Under:
                thickness = Of(UnderbarRuleThickness, look);
                whole.Put(Rule(body.Width, thickness, ink), 0, -depth - Of(UnderbarVerticalGap, look) - thickness);
                whole.Depth += Of(UnderbarExtraDescender, look);
                return whole;
            case Ruling.Box:
                thickness = 0.04 * em;
                var (room, wide) = (0.3 * em, body.Width + 0.6 * em + 2 * thickness);
                var frame = Count(new Box { Width = wide }).Put(body, room + thickness, 0);
                var (top, bottom) = (height + room, -depth - room - thickness);
                frame.Put(Rule(wide, thickness, ink), 0, top).Put(Rule(wide, thickness, ink), 0, bottom);
                frame.Put(Rule(thickness, top - bottom, ink), 0, bottom).Put(Rule(thickness, top - bottom, ink), wide - thickness, bottom);
                return frame;
            case Ruling.Not:
                var slash = Glyph(0x0338, ink, look, ruled.At);
                var (left, right) = (table.Reach(slash.Glyph).Left * em / table.Font.UnitsPerEm, table.Reach(slash.Glyph).Right * em / table.Font.UnitsPerEm);
                return whole.Put(slash, (body.Width - left - right) / 2, (body.Height - body.Depth - slash.Height + slash.Depth) / 2);
            default:
                thickness = 0.045 * em;
                if (ruled.Ruling != Ruling.Falling) whole.Put(Strike(true), 0, -depth);
                if (ruled.Ruling != Ruling.Rising) whole.Put(Strike(false), 0, -depth);
                return whole;
        }

        LineBox Strike(bool rises) => Count(new LineBox(ink, thickness, rises) { Width = body.Width, Height = height + depth });
    }

    private Box Set(Phantom phantom, Look look)
    {
        var body = Set(phantom.Body, look);
        var whole = Count(new Box());
        if (phantom.IsSeen) whole.Put(body, 0, 0);
        (whole.Width, whole.Height, whole.Depth) = (phantom.Wide ? body.Width : 0, phantom.High ? body.Height : 0, phantom.High ? body.Depth : 0);
        return whole;
    }

    // Rows and columns.

    private Box Set(Grid grid, Look look)
    {
        var inside = grid.Look switch
        {
            GridLook.Aligned or GridLook.Gathered or GridLook.DisplayCases => look with { Size = Size.Display },
            GridLook.Small => look with { Size = look.IsScript ? Size.Smallest : Size.Script },
            GridLook.Lines => look,
            _ => look with { Size = look.IsScript ? look.Size : Size.Text },
        };
        double em = Em(inside);
        var (isAligned, isCases, isLoose) = (grid.Look == GridLook.Aligned, grid.Look is GridLook.Cases or GridLook.DisplayCases, grid.Look is GridLook.Aligned or GridLook.Gathered);
        // From one line to the next, how much of that is above the letters, and the least room between two lines that need more.
        var (step, least) = grid.Look switch { GridLook.Cases => (1.44, 0.2), GridLook.DisplayCases => (1.44, 0.3), GridLook.Aligned or GridLook.Gathered => (1.5, 0.3), GridLook.Lines => (1.15, 0.1), GridLook.Small => (1.2, 0.15), _ => (1.2, 0.2) };
        var columns = grid.Rows.Max(cells => cells.Count);
        var isApart = isAligned && grid.Columns.Length == 3; // eqnarray, whose sign has a column of its own
        var cells = grid.Rows.ConvertAll(row => row.Select((cell, i) => Set(cell, inside, afterNothing: isAligned && !isApart && Side(i) != 'r' && i > 0)).ToArray());
        var widths = new double[columns];
        foreach (var row in cells)
            for (var i = 0; i < row.Length; i++) widths[i] = Math.Max(widths[i], row[i].Width);

        var lefts = new double[columns];
        double width = 0, line = 0.04 * em;
        for (var i = 0; i < columns; i++)
        {
            if (i > 0) width += grid.Look switch { GridLook.Aligned => i % grid.Columns.Length == 0 ? 2 : isApart ? Thick : 0, GridLook.Small => 0.6, _ => 1 } * em;
            lefts[i] = width;
            width += widths[i];
        }
        var framed = grid.Uprights.Count > 0 || grid.Lines.Count > 0;
        var side = framed ? 0.5 * em : 0;
        width += 2 * side;

        var tops = new double[cells.Count + 1]; // where the line over a row would run, down from the top
        var lines = new double[cells.Count];
        double at = 0, above = framed || !isLoose && grid.Look != GridLook.Lines ? 0.7 * step * em : 0;
        for (var i = 0; i < cells.Count; i++)
        {
            double height = cells[i].Max(cell => Real(cell.Height)), depth = cells[i].Max(cell => Real(cell.Depth));
            if (i == 0) lines[i] = framed ? Math.Max(above, height + least * em) : Math.Max(height, isLoose || grid.Look == GridLook.Lines ? 0 : 0.7 * em);
            else
            {
                var before = cells[i - 1].Max(cell => Real(cell.Depth));
                lines[i] = lines[i - 1] + Math.Max(step * em, before + height + least * em) + (grid.Gaps.TryGetValue(i - 1, out var gap) ? gap * em : 0);
                // The line runs in the middle between the letters of both rows, not between their baselines.
                tops[i] = lines[i] - Math.Max(0.7 * step * em, height + least / 2 * em) is var over && framed ? Math.Max(over, lines[i - 1] + before) : over;
            }
            at = lines[i] + (framed ? Math.Max(0.3 * step * em, depth + least * em) : Math.Max(depth, isLoose || grid.Look == GridLook.Lines ? 0 : 0.2 * em));
        }
        tops[^1] = at;

        var body = Count(new Box { Width = width });
        // The middle of all of it is at the height of a minus, but a single line of an aligned formula stands as it would alone.
        var foot = grid.Look == GridLook.Lines ? lines[0] : isLoose && cells.Count == 1 ? lines[0] : at / 2 + Of(AxisHeight, look);
        for (var i = 0; i < cells.Count; i++)
            for (var j = 0; j < cells[i].Length; j++)
                body.Put(cells[i][j], side + lefts[j] + (Side(j) switch { 'c' => 0.5, 'r' => 1, _ => 0 }) * (widths[j] - cells[i][j].Width), foot - lines[i]);
        (body.Height, body.Depth) = (foot, at - foot);
        foreach (var row in grid.Lines) body.Put(Rule(width, line, Ink(grid)), 0, foot - tops[Math.Min(row, cells.Count)] - line / 2);
        foreach (var column in grid.Uprights)
            if (column <= columns) body.Put(Rule(line, at, Ink(grid)), column == 0 ? 0 : column == columns ? width - line : side + lefts[column] - 0.5 * em - line / 2, foot - at);
        if (grid.Brackets == default) return isCases || !framed && grid.Look is GridLook.Matrix or GridLook.Array ? Padded(body, 0) : body;
        var needed = Around(body, look, isGrid: true);
        var gapInside = 0.12 * em;
        return Between([Bracket(grid.Brackets.Open, needed, Ink(grid), look), Padded(body, gapInside), Bracket(grid.Brackets.Close, needed, Ink(grid), look)]);

        char Side(int column) => isAligned ? grid.Columns[column % grid.Columns.Length] : grid.Columns[Math.Min(column, grid.Columns.Length - 1)];

        static double Real(double value) => Math.Max(value, 0);
    }

    private Box Padded(Box body, double side) => side == 0 ? body : Count(Box.Around(body.Width + 2 * side)).Put(body, side, 0);
}
