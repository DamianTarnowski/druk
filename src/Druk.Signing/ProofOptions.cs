using System.Security.Cryptography.X509Certificates;

namespace Druk;

/// <summary>What <see cref="PdfSigner.AddProofsAsync"/> puts beside the signatures, and how.</summary>
public sealed record ProofOptions
{
    /// <summary>Certificates that stand neither in the file nor at an address that another one names, such as that of an issuer.</summary>
    public IReadOnlyList<X509Certificate2> Certificates { get; init => field = value is null ? throw new ArgumentNullException(nameof(Certificates)) : [.. value]; } = [];

    /// <summary>
    /// Certificates that readers trust as they are, such as those of issuers in the trusted lists of the European Union. Nothing is fetched about them, nor about who
    /// issued them. One that has issued itself is always an end like this.
    /// </summary>
    public IReadOnlyList<X509Certificate2> Trusted { get; init => field = value is null ? throw new ArgumentNullException(nameof(Trusted)) : [.. value]; } = [];

    /// <summary>
    /// Fetches a time stamp for the whole file, with all that was added, as <see cref="SignatureOptions.TimeStamp"/> does for a signature. It makes the file PAdES
    /// B-LTA. Without it the signatures become B-LT, which needs a time stamp in each of them.
    /// </summary>
    public Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<byte[]>>? TimeStamp { get; init; }

    /// <summary>How many bytes are kept free for the time stamp. Every byte takes two in the file, used or not.</summary>
    public int TimeStampRoom { get; init; } = 12_000;

    /// <summary>What opens the file, when it was printed with a <see cref="PdfOptions.Password"/>.</summary>
    public string? Password { get; init; }

    /// <summary>Everything but the password, so that it does not get into a log.</summary>
    public override string ToString() =>
        $"{nameof(ProofOptions)} {{ {nameof(Certificates)} = {Certificates.Count}, {nameof(Trusted)} = {Trusted.Count}, {nameof(TimeStamp)} = {TimeStamp is not null}, {nameof(TimeStampRoom)} = {TimeStampRoom}, {nameof(Password)} = {(Password is null ? "" : "***")} }}";
}
