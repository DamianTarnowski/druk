using System.Security.Cryptography;
using Druk.Layout;
using Druk.Signing;

namespace Druk;

/// <summary>
/// Signs PDF files that Druk made, as PAdES says (ETSI EN 319 142-1): level B-B, B-T with a <see cref="SignatureOptions.TimeStamp"/>, and B-LT and B-LTA with <see cref="AddProofsAsync"/>. A signature is added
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
    public static SigningResult Sign(ReadOnlyMemory<byte> pdf, Signer signer, SignatureOptions? options = null)
    {
        var signing = SignAsync(pdf, signer, options);
        return signing.IsCompleted ? signing.GetAwaiter().GetResult() : signing.AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Signs a file with a key or a time stamp that has to be waited for.</summary>
    /// <param name="pdf">The file, as <see cref="PdfResult.Done.Bytes"/> or an earlier <see cref="SigningResult.Done.Bytes"/> has it. It is not copied, so leave it as it is until the work is done.</param>
    /// <param name="signer">Who signs.</param>
    /// <param name="options">What the signature says and where it stands.</param>
    /// <param name="ct">Handed on to the functions of the signer and of the time stamp.</param>
    /// <returns><see cref="SigningResult.Done"/> with the signed file or <see cref="SigningResult.Rejected"/> with the reason. An exception comes only from those functions, or when the work is called off.</returns>
    public static async ValueTask<SigningResult> SignAsync(ReadOnlyMemory<byte> pdf, Signer signer, SignatureOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signer);
        options ??= new();
        try
        {
            Check(options.TimeStampRoom, nameof(SignatureOptions.TimeStampRoom));
            var hash = signer.Hash;
            var longest = signer.LongestSignature();
            // The file has to be finished before it is signed, so a signature of the same length is made first, to know how much room it takes.
            var size = Cms.Write(signer, Cms.Attributes(new byte[HashLength(hash)], signer.Certificate), new byte[longest], null).Length;
            var draft = Draft.Make(pdf, options, size + (options.TimeStamp is null ? 0 : options.TimeStampRoom));
            ct.ThrowIfCancellationRequested();
            var attributes = Cms.Attributes(draft.Hash(hash), signer.Certificate);
            var signature = await signer.SignAsync(CryptographicOperations.HashData(hash, attributes), ct).ConfigureAwait(false);
            ReadOnlyMemory<byte>? stamp = null;
            if (options.TimeStamp is { } ask)
            {
                var digest = CryptographicOperations.HashData(hash, signature);
                stamp = Cms.TimeStamp(await ask(Cms.TimeStampRequest(digest, hash), ct).ConfigureAwait(false), digest, hash);
            }
            var cms = Cms.Write(signer, attributes, signature, stamp);
            var room = draft.Room;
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

    /// <summary>
    /// Adds to a signed file what readers need to check its signatures when the certificates have run out and nobody answers for them any more: the certificates up to
    /// the root, and the lists of revoked ones. With a time stamp in every signature that is PAdES B-LT. With a <see cref="ProofOptions.TimeStamp"/> over all of it the file becomes B-LTA, and before the
    /// certificate of that time stamp runs out, this can be done again. The signatures stay as they are, even that of an author who allows no changes.
    /// </summary>
    /// <remarks>
    /// Druk puts the lists into the file as they are, and does not say whether a certificate stands in them: that is for whoever checks the signature. Some want a list
    /// that was made after the signature, so wait a day when you can. Where the file has such a list already, nobody is asked again, and where nobody answers, an older one in
    /// the file is enough.
    /// </remarks>
    /// <param name="pdf">The file, as <see cref="SigningResult.Done.Bytes"/> has it. It is not copied, so leave it as it is until the work is done.</param>
    /// <param name="fetch">
    /// Fetches what is at an address, over HTTP or HTTPS, and gives back nothing when there is nothing. This package itself never talks to anybody. The addresses
    /// come from the certificates in the file, so with files of strangers let it go only to addresses on the open web.
    /// </param>
    /// <param name="options">What else is known, and whether there is a time stamp.</param>
    /// <param name="ct">Handed on to the functions that fetch.</param>
    /// <returns><see cref="SigningResult.Done"/> with the longer file or <see cref="SigningResult.Rejected"/> with the reason. An exception comes only from the functions that fetch, or when the work is called off.</returns>
    public static async ValueTask<SigningResult> AddProofsAsync(ReadOnlyMemory<byte> pdf, Func<Uri, CancellationToken, ValueTask<byte[]?>> fetch, ProofOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        options ??= new();
        try
        {
            Check(options.TimeStampRoom, nameof(ProofOptions.TimeStampRoom));
            var (signatures, certificates, lists) = Draft.Read(pdf, options.Password);
            if (signatures.Count == 0) throw new NotSignedException(SigningRejection.MissingProof, "The file has no signature.");
            var proofs = new Proofs(options, fetch, ct);
            await proofs.Gather(signatures, certificates, lists).ConfigureAwait(false);
            var file = Draft.Keep(pdf, options.Password, proofs.Certificates, proofs.Lists);
            if (options.TimeStamp is not { } ask) return new SigningResult.Done(file);
            ct.ThrowIfCancellationRequested();
            var hash = HashAlgorithmName.SHA256;
            var draft = Draft.MakeStamp(file, options.Password, options.TimeStampRoom);
            var digest = draft.Hash(hash);
            var stamp = Cms.TimeStamp(await ask(Cms.TimeStampRequest(digest, hash), ct).ConfigureAwait(false), digest, hash).ToArray();
            if (stamp.Length > draft.Room) throw new NotSignedException(SigningRejection.WrongTimeStamp, $"The time stamp takes {stamp.Length} bytes. Set {nameof(ProofOptions)}.{nameof(ProofOptions.TimeStampRoom)} to at least that.");
            return new SigningResult.Done(draft.Fill(stamp));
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

    private static void Check(int room, string name)
    {
        const int MostRoom = 1_000_000;
        if (room is < 0 or > MostRoom) throw new NotSignedException(SigningRejection.TooLarge, $"{name} is {room}; it has to be from 0 to {MostRoom}.");
    }

    private static int HashLength(HashAlgorithmName hash) => hash == HashAlgorithmName.SHA256 ? 32 : hash == HashAlgorithmName.SHA384 ? 48 : 64;
}
