namespace Druk.Formulas;

/// <summary>What a thing in a formula is to its neighbours, which decides how much room is between them.</summary>
internal enum Kind { Ordinary, Operator, Binary, Relation, Opening, Closing, Punctuation, Inner }

/// <summary>Letters of one look. Unicode has characters of their own for them.</summary>
internal enum Alphabet { Usual, Upright, Italic, Bold, BoldItalic, Script, Fraktur, Double, Sans, Mono }

/// <summary>What commands and characters stand for.</summary>
internal static class Symbols
{
    // A name and its character, one after another.
    private const string
        Ordinary = @"alpha α beta β gamma γ delta δ epsilon ϵ varepsilon ε zeta ζ eta η theta θ vartheta ϑ iota ι kappa κ varkappa ϰ lambda λ mu μ nu ν xi ξ omicron ο pi π varpi ϖ rho ρ varrho ϱ
            sigma σ varsigma ς tau τ upsilon υ phi ϕ varphi φ chi χ psi ψ omega ω digamma ϝ Gamma Γ Delta Δ Theta Θ Lambda Λ Xi Ξ Pi Π Sigma Σ Upsilon Υ Phi Φ Psi Ψ Omega Ω
            infty ∞ partial ∂ nabla ∇ forall ∀ exists ∃ nexists ∄ emptyset ∅ varnothing ∅ hbar ℏ hslash ℏ ell ℓ wp ℘ Re ℜ Im ℑ aleph ℵ beth ℶ gimel ℷ daleth ℸ complement ∁ mho ℧ Bbbk 𝕜
            imath 𝚤 jmath 𝚥 angle ∠ measuredangle ∡ sphericalangle ∢ top ⊤ bot ⊥ neg ¬ lnot ¬ prime ′ backprime ‵ surd √ flat ♭ natural ♮ sharp ♯ clubsuit ♣ diamondsuit ♢ heartsuit ♡ spadesuit ♠
            triangle △ blacktriangle ▲ triangledown ▽ blacktriangledown ▼ square □ Box □ blacksquare ■ qed ∎ lozenge ◊ blacklozenge ⧫ Diamond ◊ bigstar ★ checkmark ✓ degree ° pounds £ euro €
            yen ¥ S § P ¶ copyright © circledR ® dag † ddag ‡ AA Å vdots ⋮ ddots ⋱ iddots ⋰ adots ⋰ eth ð diagup ╱ diagdown ╲",
        Binary = @"pm ± mp ∓ times × div ÷ cdot ⋅ ast ∗ star ⋆ circ ∘ bullet ∙ cap ∩ cup ∪ uplus ⊎ sqcap ⊓ sqcup ⊔ vee ∨ lor ∨ wedge ∧ land ∧ setminus ∖ smallsetminus ∖ wr ≀ diamond ⋄ amalg ⨿
            bigtriangleup △ bigtriangledown ▽ triangleleft ◁ triangleright ▷ oplus ⊕ ominus ⊖ otimes ⊗ oslash ⊘ odot ⊙ dagger † ddagger ‡ barwedge ⊼ veebar ⊻ doublebarwedge ⩞ curlywedge ⋏
            curlyvee ⋎ Cap ⋒ Cup ⋓ dotplus ∔ divideontimes ⋇ ltimes ⋉ rtimes ⋊ leftthreetimes ⋋ rightthreetimes ⋌ boxplus ⊞ boxminus ⊟ boxtimes ⊠ boxdot ⊡ circledast ⊛ circledcirc ⊚
            circleddash ⊝ intercal ⊺ centerdot ⋅ unlhd ⊴ unrhd ⊵ lhd ⊲ rhd ⊳",
        Relation = @"leq ≤ le ≤ geq ≥ ge ≥ leqslant ⩽ geqslant ⩾ neq ≠ ne ≠ equiv ≡ sim ∼ simeq ≃ approx ≈ approxeq ≊ cong ≅ doteq ≐ doteqdot ≑ triangleq ≜ circeq ≗ bumpeq ≏ Bumpeq ≎ eqcirc ≖
            propto ∝ varpropto ∝ thicksim ∼ thickapprox ≈ backsim ∽ backsimeq ⋍ asymp ≍ ll ≪ gg ≫ lll ⋘ ggg ⋙ lesssim ≲ gtrsim ≳ lessgtr ≶ gtrless ≷ leqq ≦ geqq ≧ lneq ⪇ gneq ⪈ lneqq ≨
            gneqq ≩ nless ≮ ngtr ≯ nleq ≰ ngeq ≱ nsim ≁ ncong ≇ prec ≺ succ ≻ preceq ⪯ succeq ⪰ preccurlyeq ≼ succcurlyeq ≽ precsim ≾ succsim ≿ nprec ⊀ nsucc ⊁ in ∈ notin ∉ ni ∋ owns ∋
            subset ⊂ supset ⊃ subseteq ⊆ supseteq ⊇ subsetneq ⊊ supsetneq ⊋ nsubseteq ⊈ nsupseteq ⊉ subseteqq ⫅ supseteqq ⫆ sqsubset ⊏ sqsupset ⊐ sqsubseteq ⊑ sqsupseteq ⊒ Subset ⋐ Supset ⋑
            mid ∣ nmid ∤ parallel ∥ nparallel ∦ perp ⟂ vdash ⊢ dashv ⊣ vDash ⊨ models ⊨ Vdash ⊩ Vvdash ⊪ nvdash ⊬ nvDash ⊭ smile ⌣ frown ⌢ bowtie ⋈ Join ⋈ between ≬ pitchfork ⋔
            therefore ∴ because ∵ trianglelefteq ⊴ trianglerighteq ⊵ vartriangleleft ⊲ vartriangleright ⊳ ntriangleleft ⋪ ntriangleright ⋫ coloneqq ≔ eqqcolon ≕ coloneq ≔
            leftarrow ← gets ← rightarrow → to → leftrightarrow ↔ Leftarrow ⇐ Rightarrow ⇒ Leftrightarrow ⇔ longleftarrow ⟵ longrightarrow ⟶ longleftrightarrow ⟷ Longleftarrow ⟸
            Longrightarrow ⟹ Longleftrightarrow ⟺ iff ⟺ implies ⟹ impliedby ⟸ mapsto ↦ longmapsto ⟼ uparrow ↑ downarrow ↓ updownarrow ↕ Uparrow ⇑ Downarrow ⇓ Updownarrow ⇕ nearrow ↗
            searrow ↘ swarrow ↙ nwarrow ↖ hookleftarrow ↩ hookrightarrow ↪ leftharpoonup ↼ leftharpoondown ↽ rightharpoonup ⇀ rightharpoondown ⇁ rightleftharpoons ⇌ leftrightharpoons ⇋
            upharpoonright ↾ upharpoonleft ↿ downharpoonright ⇂ downharpoonleft ⇃ leftleftarrows ⇇ rightrightarrows ⇉ upuparrows ⇈ downdownarrows ⇊ leftrightarrows ⇆ rightleftarrows ⇄
            Lleftarrow ⇚ Rrightarrow ⇛ twoheadleftarrow ↞ twoheadrightarrow ↠ leftarrowtail ↢ rightarrowtail ↣ looparrowleft ↫ looparrowright ↬ curvearrowleft ↶ curvearrowright ↷
            circlearrowleft ↺ circlearrowright ↻ Lsh ↰ Rsh ↱ leadsto ⇝ rightsquigarrow ⇝ leftrightsquigarrow ↭ multimap ⊸ dashrightarrow ⇢ dashleftarrow ⇠ nleftarrow ↚ nrightarrow ↛
            nleftrightarrow ↮ nLeftarrow ⇍ nRightarrow ⇏ nLeftrightarrow ⇎",
        Opening = "lbrace { lbrack [ langle ⟨ lfloor ⌊ lceil ⌈ lvert | lVert ‖ lgroup ⟮ ulcorner ⌜ llcorner ⌞ llbracket ⟦ lmoustache ⎰ lang ⟨",
        Closing = "rbrace } rbrack ] rangle ⟩ rfloor ⌋ rceil ⌉ rvert | rVert ‖ rgroup ⟯ urcorner ⌝ lrcorner ⌟ rrbracket ⟧ rmoustache ⎱ rang ⟩",
        Punctuation = "colon : ldotp . cdotp ⋅",
        Inner = "ldots … dots … dotsc … dotso … cdots ⋯ dotsb ⋯ dotsm ⋯ dotsi ⋯ mathellipsis …",
        Upright = "vert | Vert ‖ backslash \\ _ _ % % # # $ $ & & lq ‘ rq ’ textbackslash \\", // ordinary ones that stay as they are, for they are also brackets or plain signs
        Large = @"sum ∑ prod ∏ coprod ∐ bigcap ⋂ bigcup ⋃ bigwedge ⋀ bigvee ⋁ bigoplus ⨁ bigotimes ⨂ bigodot ⨀ biguplus ⨄ bigsqcup ⨆ bigsqcap ⨅",
        Integrals = "int ∫ iint ∬ iiint ∭ iiiint ⨌ oint ∮ oiint ∯ oiiint ∰ smallint ∫",
        Names = "arccos arcsin arctan arg cos cosh cot coth csc deg dim exp hom ker lg ln log sec sin sinh tan tanh tg ctg tgh ctgh arctg arcctg",
        NamesWithLimits = "det gcd inf lim liminf limsup max min Pr sup injlim projlim",
        Accents = @"hat 0302 check 030C tilde 0303 acute 0301 grave 0300 dot 0307 ddot 0308 dddot 20DB ddddot 20DC breve 0306 bar 0304 vec 20D7 mathring 030A widehat 0302 widetilde 0303 widecheck 030C
            overrightarrow 20D7 overleftarrow 20D6 overleftrightarrow 20E1 underrightarrow 20EF underleftarrow 20EE overbrace 23DE underbrace 23DF overparen 23DC underparen 23DD overbracket 23B4 underbracket 23B5",
        // A sign, and the one that says it is not so.
        Negated = "=≠∈∉∋∌<≮>≯≤≰≥≱⩽≰⩾≱⊂⊄⊃⊅⊆⊈⊇⊉≡≢∼≁≃≄≅≇≈≉≍≭∃∄∣∤∥∦⊢⊬⊨⊭⊩⊮≺⊀≻⊁≼⋠≽⋡⊑⋢⊒⋣⊲⋪⊳⋫⊴⋬⊵⋭←↚→↛↔↮⇐⇍⇒⇏⇔⇎|∤";

    private static readonly Dictionary<string, (int Character, Kind Kind)> Known = [];
    private static readonly Dictionary<int, Kind> Kinds = [];
    private static readonly Dictionary<string, int> Marks = [];
    private static readonly HashSet<string> Functions = [.. Split(Names)], FunctionsWithLimits = [.. Split(NamesWithLimits)];
    private static readonly HashSet<int> Integral = [.. Split(Integrals).Where((_, i) => i % 2 == 1).Select(one => char.ConvertToUtf32(one, 0))];
    private static readonly HashSet<int> Sums = [.. Split(Large).Where((_, i) => i % 2 == 1).Select(one => char.ConvertToUtf32(one, 0))];

    static Symbols()
    {
        foreach (var (list, kind) in new[] { (Ordinary, Kind.Ordinary), (Upright, Kind.Ordinary), (Binary, Kind.Binary), (Relation, Kind.Relation), (Opening, Kind.Opening), (Closing, Kind.Closing), (Punctuation, Kind.Punctuation), (Inner, Kind.Inner), (Large, Kind.Operator), (Integrals, Kind.Operator) })
        {
            var words = Split(list);
            for (var i = 0; i < words.Length; i += 2)
            {
                var character = char.ConvertToUtf32(words[i + 1], 0);
                Known[words[i]] = (character, kind);
                Kinds.TryAdd(character, kind);
            }
        }
        var accents = Split(Accents);
        for (var i = 0; i < accents.Length; i += 2) Marks[accents[i]] = int.Parse(accents[i + 1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (characters, kind) in new[] { ("(", Kind.Opening), (")?!", Kind.Closing), ("−+*", Kind.Binary), ("=<>:", Kind.Relation), (",;", Kind.Punctuation), (".|/‖", Kind.Ordinary), ("{[", Kind.Opening), ("}]", Kind.Closing) })
            foreach (var character in characters) Kinds[character] = kind;
        Kinds['·'] = Kind.Binary;
    }

    private static string[] Split(string list) => list.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>What a command such as <c>\alpha</c> stands for.</summary>
    public static bool TryFind(string name, out int character, out Kind kind)
    {
        var found = Known.TryGetValue(name, out var known);
        (character, kind) = known;
        return found;
    }

    /// <summary>The sign that an accent such as <c>\hat</c> or <c>\overbrace</c> puts over or under something.</summary>
    public static bool TryFindMark(string name, out int character) => Marks.TryGetValue(name, out character);

    /// <summary>Whether this is the name of a function, and whether what it tends to stands under it.</summary>
    public static bool IsFunction(string name, out bool limits) => (limits = FunctionsWithLimits.Contains(name)) || Functions.Contains(name);

    /// <summary>What a character typed as it is means.</summary>
    public static Kind KindOf(int character) => Kinds.TryGetValue(character, out var kind) ? kind
        : character is >= 0x2190 and <= 0x21FF or >= 0x27F0 and <= 0x27FF or >= 0x2900 and <= 0x297F or >= 0x2234 and <= 0x228B or >= 0x22D0 and <= 0x22FF or >= 0x2A66 and <= 0x2AFF ? Kind.Relation
        : character is >= 0x2A1D and <= 0x2A65 ? Kind.Binary
        : Kind.Ordinary;

    /// <summary>Whether it is a sign such as a sum, which has its limits above and below, or an integral, which has them on its side.</summary>
    public static bool IsLarge(int character, out bool isIntegral) => (isIntegral = Integral.Contains(character)) || Sums.Contains(character);

    /// <summary>The sign with a line through it, or 0 when there is none.</summary>
    public static int Not(int character)
    {
        for (var i = 0; i < Negated.Length; i += 2) if (Negated[i] == character) return Negated[i + 1];
        return 0;
    }

    /// <summary>The bracket a character stands for after <c>\left</c>, or 0.</summary>
    public static int Bracket(int character) => character switch
    {
        '<' => 0x27E8,
        '>' => 0x27E9,
        '(' or ')' or '[' or ']' or '{' or '}' or '|' or '/' or '\\' or 0x2016 or 0x2191 or 0x2193 or 0x2195 or 0x21D1 or 0x21D3 or 0x21D5 or 0x23B0 or 0x23B1 => character,
        _ => KindOf(character) is Kind.Opening or Kind.Closing && character is not ('!' or '?') ? character : 0,
    };

    /// <summary>The character for a letter or a digit in an alphabet, or 0 when the alphabet does not have it.</summary>
    public static int In(Alphabet alphabet, int character)
    {
        if (alphabet == Alphabet.Upright) return character;
        if (alphabet == Alphabet.Usual) return character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 0x3B1 and <= 0x3C9 || Late(character) >= 0 ? In(Alphabet.Italic, character) : character;
        if (character is >= '0' and <= '9')
            return alphabet switch { Alphabet.Bold or Alphabet.BoldItalic => 0x1D7CE, Alphabet.Double => 0x1D7D8, Alphabet.Sans => 0x1D7E2, Alphabet.Mono => 0x1D7F6, Alphabet.Italic => '0', _ => 0 } is var zero and not 0 ? zero + character - '0' : 0;
        if (character is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
        {
            var exception = (alphabet, (char)character) switch
            {
                (Alphabet.Italic, 'h') => 0x210E,
                (Alphabet.Script, 'B') => 0x212C,
                (Alphabet.Script, 'E') => 0x2130,
                (Alphabet.Script, 'F') => 0x2131,
                (Alphabet.Script, 'H') => 0x210B,
                (Alphabet.Script, 'I') => 0x2110,
                (Alphabet.Script, 'L') => 0x2112,
                (Alphabet.Script, 'M') => 0x2133,
                (Alphabet.Script, 'R') => 0x211B,
                (Alphabet.Script, 'e') => 0x212F,
                (Alphabet.Script, 'g') => 0x210A,
                (Alphabet.Script, 'o') => 0x2134,
                (Alphabet.Fraktur, 'C') => 0x212D,
                (Alphabet.Fraktur, 'H') => 0x210C,
                (Alphabet.Fraktur, 'I') => 0x2111,
                (Alphabet.Fraktur, 'R') => 0x211C,
                (Alphabet.Fraktur, 'Z') => 0x2128,
                (Alphabet.Double, 'C') => 0x2102,
                (Alphabet.Double, 'H') => 0x210D,
                (Alphabet.Double, 'N') => 0x2115,
                (Alphabet.Double, 'P') => 0x2119,
                (Alphabet.Double, 'Q') => 0x211A,
                (Alphabet.Double, 'R') => 0x211D,
                (Alphabet.Double, 'Z') => 0x2124,
                _ => 0,
            };
            if (exception != 0) return exception;
            var first = alphabet switch
            {
                Alphabet.Bold => 0x1D400,
                Alphabet.Italic => 0x1D434,
                Alphabet.BoldItalic => 0x1D468,
                Alphabet.Script => 0x1D49C,
                Alphabet.Fraktur => 0x1D504,
                Alphabet.Double => 0x1D538,
                Alphabet.Sans => 0x1D5A0,
                _ => 0x1D670,
            };
            return first + (character <= 'Z' ? character - 'A' : 26 + character - 'a');
        }
        var greek = alphabet switch { Alphabet.Bold => 0x1D6A8, Alphabet.Italic => 0x1D6E2, Alphabet.BoldItalic => 0x1D71C, _ => 0 };
        if (greek == 0) return 0;
        if (character is >= 0x391 and <= 0x3A9) return greek + character - 0x391;
        if (character == 0x2207) return greek + 25;
        if (character is >= 0x3B1 and <= 0x3C9) return greek + 26 + character - 0x3B1;
        return Late(character) is >= 0 and var place ? greek + 51 + place : 0;
    }

    /// <summary>The place among the few characters that come after the Greek letters of every alphabet.</summary>
    private static int Late(int character) => character < 0x10000 ? "∂ϵϑϰϕϱϖ".IndexOf((char)character) : -1;

    /// <summary>Whether a letter leans, so that the next leaning one may stand in its shadow.</summary>
    public static bool Leans(int character) => character is >= 0x1D434 and <= 0x1D503 or >= 0x1D608 and <= 0x1D66F or >= 0x1D6E2 and <= 0x1D755 or 0x210E or 0x212C or 0x2130 or 0x2131 or 0x210B or 0x2110 or 0x2112 or 0x2133 or 0x211B or 0x212F or 0x210A or 0x2134;
}
