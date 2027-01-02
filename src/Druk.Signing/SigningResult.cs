namespace Druk;

/// <summary>Why a file was not signed.</summary>
public enum SigningRejection
{
    /// <summary>The file is not one that Druk makes: another program wrote it in a way this package does not read.</summary>
    UnknownFile,

    /// <summary>The file is damaged or cut off.</summary>
    DamagedFile,

    /// <summary>The file has a password, and <see cref="SignatureOptions.Password"/> is missing or another one.</summary>
    WrongPassword,

    /// <summary>The file was certified and has no place for one more signature, or it is to be certified and has a signature already. See <see cref="SignatureOptions.Certify"/>.</summary>
    NotAllowed,

    /// <summary>There is no such page, or <see cref="SignatureOptions.Area"/> does not lie on it.</summary>
    WrongPlace,

    /// <summary>The certificate has no private key, a key of another kind than <see cref="Signer.Algorithm"/> needs, or the key could not be used.</summary>
    WrongKey,

    /// <summary>What the function of the <see cref="Signer"/> gave back is not a signature by the key of the certificate.</summary>
    WrongSignature,

    /// <summary>The time stamp was refused by who makes it, is for something else, or needs more than <see cref="SignatureOptions.TimeStampRoom"/>.</summary>
    WrongTimeStamp,

    /// <summary>A reason, a place or a name is longer than a PDF can hold, or the file would be over 2 GB.</summary>
    TooLarge,

    /// <summary>The file has no signature, or a certificate or a list of revoked ones that <see cref="PdfSigner.AddProofsAsync"/> needs is not to be had.</summary>
    MissingProof,
}

/// <summary>The signed file or the reason there is none.</summary>
public abstract record SigningResult
{
    private SigningResult() { }

    /// <summary>The file is signed.</summary>
    /// <param name="Bytes">The file: all that it was before, byte for byte, and the signature after it.</param>
    public sealed record Done(byte[] Bytes) : SigningResult;

    /// <summary>The file was not signed.</summary>
    /// <param name="Reason">Why, for the program.</param>
    /// <param name="Message">Why, for the log.</param>
    public sealed record Rejected(SigningRejection Reason, string Message) : SigningResult;
}

/// <summary>The file cannot be signed. Caught in <see cref="PdfSigner"/>, never seen outside the library.</summary>
internal sealed class NotSignedException(SigningRejection reason, string message) : Exception(message)
{
    public SigningRejection Reason => reason;

    public static NotSignedException Damaged(string what) => new(SigningRejection.DamagedFile, $"The file is damaged: {what}.");

    public static NotSignedException Unknown(string what) => new(SigningRejection.UnknownFile, $"The file was not made by Druk: {what}.");
}
