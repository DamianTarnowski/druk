namespace Druk;

/// <summary>What may still happen to a file that its author has certified.</summary>
public enum Certification
{
    /// <summary>Nothing. Not even another signature.</summary>
    NoChanges = 1,

    /// <summary>Others may sign it, in the <see cref="SignatureOptions.PlacesForOthers"/>.</summary>
    Signatures = 2,

    /// <summary>Others may sign it, in the <see cref="SignatureOptions.PlacesForOthers"/>, and put notes on its pages.</summary>
    SignaturesAndNotes = 3,
}

/// <summary>What a signature says besides who made it, and where it stands.</summary>
public sealed record SignatureOptions
{
    /// <summary>Who signs, when that is to be said in other words than the certificate has.</summary>
    public string? Name { get; init; }

    /// <summary>Why, such as "I approve this invoice".</summary>
    public string? Reason { get; init; }

    /// <summary>Where, such as a town.</summary>
    public string? Location { get; init; }

    /// <summary>How to reach who signs, such as a telephone number.</summary>
    public string? Contact { get; init; }

    /// <summary>
    /// When it was signed, as the one who signs says; for a time that others vouch for there is <see cref="TimeStamp"/>. Druk does not look at the clock, so
    /// without this the file has no time. PAdES asks for one in every signature: leave it out only where nobody minds.
    /// </summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>
    /// The place on a page that readers show as the signature, and where a click tells more about it. Nothing is drawn there: the document says what is to be
    /// seen, in a block with an <see cref="Block.Id"/>, and <see cref="PdfResult.Done.Areas"/> knows where that stands. Without it nothing on the pages shows
    /// that the file is signed, only the reader does. In a file that has <see cref="PlacesForOthers"/>, the same area takes that place, and none takes the first
    /// that is free.
    /// </summary>
    public Area? Area { get; init; }

    /// <summary>
    /// Where others are going to sign. Readers show these places as waiting for a signature. A file with a <see cref="Certify"/> can be signed only there. In others
    /// a place can also be added later, but a strict program may hold that against the first signature when the file is accessible, because its tags change.
    /// </summary>
    public IReadOnlyList<Area> PlacesForOthers { get; init => field = Fixed<Area>.Of(value); } = Fixed<Area>.Empty;

    /// <summary>What somebody hears who cannot see the place of the signature, in the language of the document. <see cref="Name"/> or "Signature" unless set.</summary>
    public string? Description { get; init; }

    /// <summary>Makes this the signature of the author, who says what others may still do with the file. It has to be the first one.</summary>
    public Certification? Certify { get; init; }

    /// <summary>
    /// Fetches a time stamp, which makes the signature PAdES B-T. It is given a request (RFC 3161) to send to a time stamp service as
    /// <c>application/timestamp-query</c> and gives back the answer. This package itself never talks to anybody.
    /// </summary>
    public Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<byte[]>>? TimeStamp { get; init; }

    /// <summary>
    /// How many bytes are kept free for the time stamp, because the file has to be finished before it is signed. A stamp with its certificates mostly takes 3,000
    /// to 8,000. Every byte takes two in the file, used or not.
    /// </summary>
    public int TimeStampRoom { get; init; } = 12_000;

    /// <summary>What opens the file, when it was printed with a <see cref="PdfOptions.Password"/>.</summary>
    public string? Password { get; init; }

    /// <summary>Everything but the password, so that it does not get into a log.</summary>
    public override string ToString() =>
        $"{nameof(SignatureOptions)} {{ {nameof(Name)} = {Name}, {nameof(Reason)} = {Reason}, {nameof(Location)} = {Location}, {nameof(Contact)} = {Contact}, {nameof(Time)} = {Time?.ToString("O")}, " +
        $"{nameof(Area)} = {Area}, {nameof(PlacesForOthers)} = {PlacesForOthers}, {nameof(Description)} = {Description}, {nameof(Certify)} = {Certify}, {nameof(TimeStamp)} = {TimeStamp is not null}, {nameof(TimeStampRoom)} = {TimeStampRoom}, {nameof(Password)} = {(Password is null ? "" : "***")} }}";
}
