namespace Druk;

/// <summary>Part of a paragraph. A plain string works as one too.</summary>
public abstract record Inline
{
    private protected Inline() { }

    /// <summary>Plain text in the style of the paragraph.</summary>
    public static implicit operator Inline(string text) => new Text(text);
}

/// <summary>
/// A piece of text. <c>\n</c> starts a new line. A no-break space (U+00A0) holds two words together, and at a soft hyphen (U+00AD) a word may be divided.
/// </summary>
/// <param name="Value">The text.</param>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record Text(string Value, TextStyle? Style = null) : Inline;

/// <summary>Text that opens something when clicked.</summary>
public sealed record Link : Inline
{
    /// <summary>Makes a link.</summary>
    /// <param name="target">An address such as <c>https://example.com</c> or <c>mailto:me@example.com</c>, or <c>#</c> and the <see cref="Block.Id"/> of a block in this document.</param>
    /// <param name="content">What it says. Left out, it shows the address.</param>
    public Link(string target, params IReadOnlyList<Inline> content)
    {
        ArgumentNullException.ThrowIfNull(target);
        (Target, Content) = (target, Fixed<Inline>.Of(content is { Count: 0 } ? [target] : content));
    }

    /// <summary>
    /// Whether a document may link to this address: it starts with <c>http:</c>, <c>https:</c>, <c>mailto:</c> or <c>tel:</c> and is written as such addresses
    /// are. A document with any other is refused, so ask first about one that a user typed.
    /// </summary>
    public static bool IsAddress(string? text) => text is not null && Pdf.Address.Clean(text) is not null;

    /// <summary>Where it leads.</summary>
    public string Target { get; }

    /// <summary>What it says.</summary>
    public IReadOnlyList<Inline> Content { get; }

    /// <summary>What differs from the paragraph.</summary>
    public TextStyle? Style { get; init; }
}

/// <summary>The number of the page. Works in headers and footers.</summary>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record PageNumber(TextStyle? Style = null) : Inline;

/// <summary>How many pages there are. Works in headers and footers.</summary>
/// <param name="Style">What differs from the paragraph.</param>
public sealed record PageCount(TextStyle? Style = null) : Inline;
