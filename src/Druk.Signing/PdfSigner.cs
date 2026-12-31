using System.Security.Cryptography;
using Druk.Layout;
using Druk.Signing;

namespace Druk;

/// <summary>
/// Signs PDF files that Druk made, as PAdES says (ETSI EN 319 142-1): level B-B, and B-T with a <see cref="SignatureOptions.TimeStamp"/>. A signature is added
/// after the end of the file, so a signed file can be signed again by somebody else, and both signatures stay good. PDF/A stays PDF/A, and PDF/UA stays PDF/UA.
/// </summary>
public static class PdfSigner
{
    /// <summary>
    /// Signs a file. When the <see cref="Signer"/> or the time stamp has to be waited for, this blocks until they are done; a server or a program with windows
    /// should use <see cref="SignAsync"/>.
    /// </summary>
    /// <param name="pdf">The file, as <see cref="PdfResult.Done.Bytes"/> or an earlier <see cref="SigningResult.Done.Bytes"/> has it. It is not changed.</param>
    /// <param name="signer">Who signs.</param>
    /// <param name="options">What the signature says and where it stands.</param>
    /// <returns><see cref="SigningResult.Done"/> with the signed file or <see cref="SigningResult.Rejected"/> with the reason.</returns>
    public static SigningResult Sign(byte[] pdf, Signer signer, SignatureOptions? options = null)
    {
        var signing = SignAsync(pdf, signer, options);
        return signing.IsCompleted ? signing.GetAwaiter().GetResult() : signing.AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Signs a file with a key or a time stamp that has to be waited for.</summary>
    /// <param name="pdf">The file, as <see cref="PdfResult.Done.Bytes"/> or an earlier <see cref="SigningResult.Done.Bytes"/> has it. It is not changed.</param>
    /// <param name="signer">Who signs.</param>
    /// <param name="options">What the signature says and where it stands.</param>
    /// <param name="cancellationToken">Handed on to the functions of the signer and of the time stamp.</param>
    /// <returns><see cref="SigningResult.Done"/> with the signed file or <see cref="SigningResult.Rejected"/> with the reason. An exception comes only from those functions, or when the work is called off.</returns>
    public static async ValueTask<SigningResult> SignAsync(byte[] pdf, Signer signer, SignatureOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(signer);
        options ??= new();
        try
        {
            const int MostRoom = 1_000_000;
            if (options.TimeStampRoom is < 0 or > MostRoom) throw new NotSignedException(SigningRejection.TooLarge, $"{nameof(SignatureOptions.TimeStampRoom)} is {options.TimeStampRoom}; it has to be from 0 to {MostRoom}.");
            var hash = signer.Hash;
            var longest = signer.LongestSignature();
            // The file has to be finished before it is signed, so a signature of the same length is made first, to know how much room it takes.
            var size = Cms.Write(signer, Cms.Attributes(new byte[HashLength(hash)], signer.Certificate), new byte[longest], null).Length;
            var draft = Draft.Make(pdf, options, size + (options.TimeStamp is null ? 0 : options.TimeStampRoom));
            cancellationToken.ThrowIfCancellationRequested();
            var attributes = Cms.Attributes(draft.Hash(hash), signer.Certificate);
            var signature = await signer.SignAsync(CryptographicOperations.HashData(hash, attributes), cancellationToken).ConfigureAwait(false);
            ReadOnlyMemory<byte>? stamp = null;
            if (options.TimeStamp is { } ask)
            {
                var digest = CryptographicOperations.HashData(hash, signature);
                stamp = Cms.TimeStamp(await ask(Cms.TimeStampRequest(digest, hash), cancellationToken).ConfigureAwait(false), digest, hash);
            }
            var cms = Cms.Write(signer, attributes, signature, stamp);
            var room = (draft.Hole.End.Value - draft.Hole.Start.Value - 2) / 2;
            if (cms.Length > room)
                throw new NotSignedException(SigningRejection.WrongTimeStamp, $"The time stamp takes {cms.Length - room} bytes more than there is room for. Set {nameof(SignatureOptions)}.{nameof(SignatureOptions.TimeStampRoom)} to at least {options.TimeStampRoom + cms.Length - room}.");
            return new SigningResult.Done(draft.Fill(cms));
        }
        catch (NotSignedException refusal)
        {
            return new SigningResult.Rejected(refusal.Reason, refusal.Message);
        }
        catch (RefusedException refusal) // from the parts of Druk that write
        {
            return new SigningResult.Rejected(SigningRejection.TooLarge, refusal.Message);
        }
    }

    private static int HashLength(HashAlgorithmName hash) => hash == HashAlgorithmName.SHA256 ? 32 : hash == HashAlgorithmName.SHA384 ? 48 : 64;
}
