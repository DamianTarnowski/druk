namespace Druk;

/// <summary>How the pages of a file look, and what your program knows better than the schema.</summary>
public sealed record XsdLook
{
    /// <summary>The title, instead of the one that comes from the file.</summary>
    public string? Title { get; init; }

    /// <summary>What stands in small letters below the title, instead of what comes from the file.</summary>
    public string? Subtitle { get; init; }

    /// <summary>The language of the words that are not from the schema, and with it how numbers and days are written. A schema with words in several languages is asked for this one.</summary>
    public XsdLanguage Language { get; init; }

    /// <summary>The colour of the titles and lines.</summary>
    public Colour Accent { get; init; } = Colour.Hex("#1f5fa8");

    /// <summary>What stands at the top right, such as an <see cref="Image"/> with the logo.</summary>
    public Block? Logo { get; init; }

    /// <summary>How wide the logo is, in points.</summary>
    public double LogoWidth { get; init; } = 140;

    /// <summary>
    /// Single fields as you want them. The key is the name of an element, such as <c>P_29</c>, or the end of its path, such as <c>Podmiot1/OsobaFizyczna/NIP</c>, when the name alone
    /// means several. An attribute is <c>@name</c>. Where both fit, the longer one counts.
    /// </summary>
    public IReadOnlyDictionary<string, XsdField> Fields { get; init; } = new Dictionary<string, XsdField>();

    /// <summary>Whether the names of numbered fields, such as <c>P_29</c>, stand beside them in small letters, as the numbers do on the printed form.</summary>
    public bool ShowCodes { get; init; } = true;

    /// <summary>Whether words of the schema that were too long for their place stand whole at the end, under the name of the field.</summary>
    public bool ShowNotes { get; init; } = true;

    /// <summary>Puts the XML itself into the document as an attached file. It then has to be written as plain PDF or as PDF/A-3.</summary>
    public bool AttachXml { get; init; }

    /// <summary>Puts the files that the XML holds into the document as attached files, for plain PDF or PDF/A-3. See <see cref="XsdResult.Done.Files"/>.</summary>
    public bool AttachFiles { get; init; }
}

/// <summary>One field as you want it, for <see cref="XsdLook.Fields"/>.</summary>
public sealed record XsdField
{
    /// <summary>What it is called, instead of the words of the schema.</summary>
    public string? Label { get; init; }

    /// <summary>Leaves it out with all that is in it. <see cref="XsdResult.Done.Unshown"/> does not speak of it, because it was your wish.</summary>
    public bool Hidden { get; init; }

    /// <summary>Its place among those beside it: a smaller number comes first. All have 0, and those with the same number stay in the order of the file.</summary>
    public int Order { get; init; }
}

/// <summary>The language of the words that are not from the schema.</summary>
public enum XsdLanguage
{
    /// <summary>Polish: 1 234,50 and 02.01.2026.</summary>
    Polish,

    /// <summary>English: 1,234.50 and 2 January 2026.</summary>
    English,
}
