namespace Druk;

/// <summary>The fonts of one typeface. A document that asks for a member that is missing here is refused; nothing is swapped quietly.</summary>
/// <param name="Regular">The upright font.</param>
public sealed record FontFamily(Font Regular)
{
    /// <summary>The bold font.</summary>
    public Font? Bold { get; init; }

    /// <summary>The italic font.</summary>
    public Font? Italic { get; init; }

    /// <summary>The bold italic font.</summary>
    public Font? BoldItalic { get; init; }

    /// <summary>
    /// The four fonts of a typeface out of one variable font, or of two where the italic is a file of its own. Every call makes them anew, which takes some time; keep
    /// what it gives. For other weights or widths make the fonts with <see cref="Font.At"/>.
    /// </summary>
    /// <param name="upright">The variable font.</param>
    /// <param name="italic">The variable font of the italic. Without it the family has none.</param>
    /// <exception cref="ArgumentException">A font has no axis of weight, or it does not reach 400 and 700.</exception>
    /// <exception cref="InvalidDataException">What a font says about its axes is damaged.</exception>
    public static FontFamily Of(Font upright, Font? italic = null)
    {
        ArgumentNullException.ThrowIfNull(upright);
        return new(upright.At(("wght", 400)))
        {
            Bold = upright.At(("wght", 700)),
            Italic = italic?.At(("wght", 400)),
            BoldItalic = italic?.At(("wght", 700)),
        };
    }

    internal Font? Pick(bool bold, bool italic) => (bold, italic) switch
    {
        (false, false) => Regular,
        (true, false) => Bold,
        (false, true) => Italic,
        _ => BoldItalic,
    };
}

/// <summary>
/// Other shapes of letters and digits that a font may hold. They can be combined. A document that asks for one its font does not have is refused, as with a missing
/// bold font; only <see cref="Ligatures"/> are used where there are any.
/// </summary>
[Flags]
public enum FontFeatures
{
    /// <summary>The shapes a font shows first.</summary>
    None = 0,

    /// <summary>Letters that would run into each other as one shape, such as fi and fl. Not where there is room between letters or a word may be divided. Text copied from the file has the letters.</summary>
    Ligatures = 1,

    /// <summary>Digits of the same width, so that numbers one under another line up. A font whose digits are like that anyway needs nothing for it.</summary>
    TabularFigures = 2,

    /// <summary>Digits as high as capital letters.</summary>
    LiningFigures = 4,

    /// <summary>Digits that reach above and below the line like small letters, for numbers in running text.</summary>
    OldStyleFigures = 8,

    /// <summary>Small letters as small capitals. Text copied from the file has small letters.</summary>
    SmallCapitals = 16,

    /// <summary>A zero nobody takes for a letter.</summary>
    SlashedZero = 32,
}

/// <summary>Where text stands in its line.</summary>
public enum TextScript
{
    /// <summary>On the line.</summary>
    Normal,

    /// <summary>Smaller and higher, as in m².</summary>
    Superscript,

    /// <summary>Smaller and lower, as in H₂O.</summary>
    Subscript,
}

/// <summary>How text looks. What is left out comes from around it: from the paragraph, the table, and in the end from <see cref="Document.Style"/>.</summary>
public sealed record TextStyle
{
    /// <summary>Bold.</summary>
    public static TextStyle Strong { get; } = new() { Bold = true };

    /// <summary>Italic.</summary>
    public static TextStyle Emphasis { get; } = new() { Italic = true };

    /// <summary>Smaller and higher than what stands around it, as in m².</summary>
    public static TextStyle Superscript { get; } = new() { Script = TextScript.Superscript };

    /// <summary>Smaller and lower than what stands around it, as in H₂O.</summary>
    public static TextStyle Subscript { get; } = new() { Script = TextScript.Subscript };

    /// <summary>The typeface.</summary>
    public FontFamily? Font { get; init; }

    /// <summary>Size in points.</summary>
    public double? Size { get; init; }

    /// <summary>Whether it is bold.</summary>
    public bool? Bold { get; init; }

    /// <summary>Whether it is italic.</summary>
    public bool? Italic { get; init; }

    /// <summary>Its colour.</summary>
    public Colour? Colour { get; init; }

    /// <summary>The colour behind it, as from a marker pen.</summary>
    public Colour? Highlight { get; init; }

    /// <summary>Distance between lines, as a multiple of what the font asks for.</summary>
    public double? LineHeight { get; init; }

    /// <summary>Extra room between letters, in points.</summary>
    public double? LetterSpacing { get; init; }

    /// <summary>Whether it is underlined.</summary>
    public bool? Underline { get; init; }

    /// <summary>Whether it is struck through.</summary>
    public bool? Strike { get; init; }

    /// <summary>How far above the line it stands, in points. Less than zero is below. For m² there is <see cref="Script"/>.</summary>
    public double? Rise { get; init; }

    /// <summary>
    /// Text smaller and higher or lower than what stands around it: 65% of its size, and raised by 35% or lowered by 15% of it. Text inside such text goes on from there.
    /// </summary>
    public TextScript? Script { get; init; }

    /// <summary>Other shapes of its letters and digits, such as digits that line up in a table.</summary>
    public FontFeatures? Features { get; init; }

    /// <summary>
    /// Whether lines do not end inside it, as in an amount, a date or a name. A column whose width follows its contents then has room for all of it. It gives way only
    /// where a word would have to be cut otherwise.
    /// </summary>
    public bool? Unbroken { get; init; }

    /// <summary>
    /// Where long words are divided at the ends of lines, for instance <c>Hyphenations.Polish</c> from the package Druk.Hyphenation. Left out, a word is divided only at
    /// soft hyphens (U+00AD) in it. A word that has some of those, and an address, is left as it is.
    /// </summary>
    public Hyphenation? Hyphenation { get; init; }

    /// <summary>
    /// The language of the text when it is not that of the document, as <c>en-GB</c>. In a file that is <see cref="PdfOptions.Accessible"/> it is read aloud in that
    /// language. It changes nothing on the page.
    /// </summary>
    public string? Language { get; init; }

    /// <summary>Whether it is new or gone since another version of the document. Like all of a style it holds for everything inside: for a paragraph, a list or a row.</summary>
    public TextChange? Change { get; init; }

    /// <summary>A remark about it that is not printed. Works in the body of the document.</summary>
    public Comment? Comment { get; init; }

    /// <summary>This style, with everything it leaves out taken from another one.</summary>
    public TextStyle Over(TextStyle under)
    {
        ArgumentNullException.ThrowIfNull(under);
        return new()
        {
            Font = Font ?? under.Font,
            Size = Size ?? under.Size,
            Bold = Bold ?? under.Bold,
            Italic = Italic ?? under.Italic,
            Colour = Colour ?? under.Colour,
            Highlight = Highlight ?? under.Highlight,
            LineHeight = LineHeight ?? under.LineHeight,
            LetterSpacing = LetterSpacing ?? under.LetterSpacing,
            Underline = Underline ?? under.Underline,
            Strike = Strike ?? under.Strike,
            Rise = Rise ?? under.Rise,
            Script = Script ?? under.Script,
            Features = Features ?? under.Features,
            Unbroken = Unbroken ?? under.Unbroken,
            Hyphenation = Hyphenation ?? under.Hyphenation,
            Language = Language ?? under.Language,
            Change = Change ?? under.Change,
            Comment = Comment ?? under.Comment,
        };
    }
}
