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

    internal Font? Pick(bool bold, bool italic) => (bold, italic) switch
    {
        (false, false) => Regular,
        (true, false) => Bold,
        (false, true) => Italic,
        _ => BoldItalic,
    };
}

/// <summary>How text looks. What is left out comes from around it: from the paragraph, the table, and in the end from <see cref="Document.Style"/>.</summary>
public sealed record TextStyle
{
    /// <summary>Bold.</summary>
    public static TextStyle Strong { get; } = new() { Bold = true };

    /// <summary>Italic.</summary>
    public static TextStyle Emphasis { get; } = new() { Italic = true };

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

    /// <summary>Distance between lines, as a multiple of what the font asks for.</summary>
    public double? LineHeight { get; init; }

    /// <summary>Extra room between letters, in points.</summary>
    public double? LetterSpacing { get; init; }

    /// <summary>Whether it is underlined.</summary>
    public bool? Underline { get; init; }

    /// <summary>Whether it is struck through.</summary>
    public bool? Strike { get; init; }

    /// <summary>How far above the line it stands, in points. Less than zero is below. With a smaller size this makes m² or a note mark.</summary>
    public double? Rise { get; init; }

    /// <summary>
    /// Whether lines do not end inside it, as in an amount, a date or a name. A column whose width follows its contents then has room for all of it. It gives way only
    /// where a word would have to be cut otherwise.
    /// </summary>
    public bool? Unbroken { get; init; }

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
            LineHeight = LineHeight ?? under.LineHeight,
            LetterSpacing = LetterSpacing ?? under.LetterSpacing,
            Underline = Underline ?? under.Underline,
            Strike = Strike ?? under.Strike,
            Rise = Rise ?? under.Rise,
            Unbroken = Unbroken ?? under.Unbroken,
        };
    }
}
