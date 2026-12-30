namespace Druk;

/// <summary>
/// A barcode of bars side by side. Like a <see cref="QrCode"/> it is drawn as shapes. It is never made narrower to fit, because readers would stop reading it: a
/// code without enough room is refused, and so is a text that this kind of code cannot hold.
/// </summary>
/// <param name="Text">What it says when read. For what each kind takes see <see cref="BarcodeKind"/>.</param>
/// <param name="Kind">Which code it is.</param>
public sealed record Barcode(string Text, BarcodeKind Kind = BarcodeKind.Code128) : Block
{
    /// <summary>Width of the thinnest bar in points. Unless set it is 0.33 mm, the normal size of EAN codes. Office printers need about 0.25 mm or more.</summary>
    public double ModuleWidth { get; init; } = Units.Mm(0.33);

    /// <summary>Height of the bars in points. The text stands under them.</summary>
    public double Height { get; init; } = Units.Mm(15);

    /// <summary>Whether the text is printed under the bars, for people to read. Characters that cannot be seen are printed as spaces.</summary>
    public bool ShowText { get; init; } = true;

    /// <summary>
    /// The look of the text. Without a size of its own, text under Code 128 is as large as the text around, or smaller to fit, and the digits of EAN fit their
    /// places under the bars.
    /// </summary>
    public TextStyle? Style { get; init; }

    /// <summary>
    /// Empty modules on both sides. Readers need them, so unless set there are as many as the standard asks for: 10 for Code 128, 11 on the left and 7 on the
    /// right for EAN-13, and 7 for EAN-8. The first digit of EAN-13 stands there, so with text it never has fewer than 9 on the left.
    /// </summary>
    public int? QuietZone { get; init; }

    /// <summary>Colour of the bars and the text.</summary>
    public Colour Colour { get; init; } = Colour.Black;

    /// <summary>The colour behind the code, its quiet zone and its text. Null leaves the page as it is.</summary>
    public Colour? Background { get; init; } = Colour.White;

    /// <summary>Where it stands.</summary>
    public Align? Align { get; init; }

    /// <summary>What it is, in words, for people who cannot see it.</summary>
    public string? Description { get; init; }
}

/// <summary>Kinds of barcodes.</summary>
public enum BarcodeKind
{
    /// <summary>Code 128 (ISO/IEC 15417) with any ASCII characters, in as few bars as possible.</summary>
    Code128,

    /// <summary>
    /// GS1-128, the Code 128 of logistics labels. The text has its application identifiers in parentheses: <c>(01)05901234123457(10)A-17</c>. The mark between
    /// parts is put in where one is needed. A parenthesis inside a value is written <c>\(</c> or <c>\)</c>.
    /// </summary>
    Gs1128,

    /// <summary>EAN-13 (ISO/IEC 15420). Twelve digits, to which the check digit is added, or all thirteen, in which case the last one has to be right.</summary>
    Ean13,

    /// <summary>EAN-8: seven digits, or eight with the check digit.</summary>
    Ean8,
}
