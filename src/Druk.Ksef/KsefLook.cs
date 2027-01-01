namespace Druk;

/// <summary>How the pages of a file of KSeF look, and what stands on them that the file itself does not know.</summary>
public sealed record KsefLook
{
    /// <summary>
    /// The number that KSeF gave to the invoice. It is not in the XML. Without it the word OFFLINE stands under the QR code, as the rules want for an invoice that has
    /// no number yet.
    /// </summary>
    public string? KsefNumber { get; init; }

    /// <summary>The day on which KSeF took the invoice and gave it its number, as your program knows it from KSeF. For the buyer it is the day on which the invoice was received.</summary>
    public DateOnly? Accepted { get; init; }

    /// <summary>Which KSeF the file comes from. The links lead there, and a file from one of the two for trying things out says at the top of the page that it has no legal effect.</summary>
    public KsefSystem Environment { get; init; }

    /// <summary>
    /// The link of KOD II for an invoice issued offline, which proves who issued it. Your program makes it, because it is signed with the key of a KSeF certificate.
    /// It is printed as a second QR code with the word CERTYFIKAT.
    /// </summary>
    public string? CertificateLink { get; init; }

    /// <summary>Whether the QR code to look the invoice up in KSeF is printed, and the second one if there is a <see cref="CertificateLink"/>.</summary>
    public bool ShowCodes { get; init; } = true;

    /// <summary>The language of the labels, and with it how numbers and days are written. What the invoice itself says stays as it is.</summary>
    public KsefLanguage Language { get; init; }

    /// <summary>The colour of the title, the lines and the amount.</summary>
    public Colour Accent { get; init; } = Colour.Hex("#1f5fa8");

    /// <summary>What stands at the top right, such as an <see cref="Image"/> with the logo.</summary>
    public Block? Logo { get; init; }

    /// <summary>How wide the logo is, in points.</summary>
    public double LogoWidth { get; init; } = 140;

    /// <summary>Puts the XML itself into the document as an attached file. It then has to be written as plain PDF or as PDF/A-3.</summary>
    public bool AttachXml { get; init; }

    internal static string Host(KsefSystem environment) => environment switch { KsefSystem.Production => "qr.ksef.mf.gov.pl", KsefSystem.Demo => "qr-demo.ksef.mf.gov.pl", _ => "qr-test.ksef.mf.gov.pl" };
}

/// <summary>One of the three systems that the ministry runs.</summary>
public enum KsefSystem
{
    /// <summary>The real one.</summary>
    Production,

    /// <summary>For trying things out with real permissions (DEMO).</summary>
    Demo,

    /// <summary>For the makers of programs (TE).</summary>
    Test,
}

/// <summary>The language of the labels.</summary>
public enum KsefLanguage
{
    /// <summary>Polish: 1 234,50 and 02.01.2026.</summary>
    Polish,

    /// <summary>English: 1,234.50 and 2 January 2026.</summary>
    English,

    /// <summary>Both, the Polish words first: 1 234,50 and 2026-01-02.</summary>
    PolishAndEnglish,
}
