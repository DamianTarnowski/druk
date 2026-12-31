using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Druk;

/// <summary>How a signature is computed.</summary>
public enum SignatureAlgorithm
{
    /// <summary>RSA with the padding of PKCS #1 v1.5 and SHA-256, which every program reads. The same file, key and options give the same bytes.</summary>
    RsaSha256,

    /// <summary>As <see cref="RsaSha256"/> with SHA-384.</summary>
    RsaSha384,

    /// <summary>As <see cref="RsaSha256"/> with SHA-512.</summary>
    RsaSha512,

    /// <summary>RSA with the padding PSS and SHA-256, and as many random bytes as the hash has. Signing twice gives two different files.</summary>
    RsaPssSha256,

    /// <summary>As <see cref="RsaPssSha256"/> with SHA-384.</summary>
    RsaPssSha384,

    /// <summary>As <see cref="RsaPssSha256"/> with SHA-512.</summary>
    RsaPssSha512,

    /// <summary>ECDSA with SHA-256, meant for the curve P-256. Signing twice gives two different files.</summary>
    EcdsaSha256,

    /// <summary>ECDSA with SHA-384, meant for the curve P-384.</summary>
    EcdsaSha384,

    /// <summary>ECDSA with SHA-512, meant for the curve P-521.</summary>
    EcdsaSha512,
}

/// <summary>
/// Who signs: a certificate and its key, which is at hand or somewhere else. Druk does not ask whether the certificate is still valid or who issued it; whoever
/// reads the file does. The certificates stay yours to dispose.
/// </summary>
public sealed class Signer
{
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<byte[]>>? _sign;

    /// <summary>A certificate with its private key.</summary>
    public Signer(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        Certificate = certificate;
        Algorithm = Usual(certificate);
    }

    /// <summary>A certificate whose key is somewhere else: on a card, in an HSM or at a service.</summary>
    /// <param name="certificate">The certificate. It needs no private key.</param>
    /// <param name="sign">
    /// Signs a hash, made with the function that <see cref="Algorithm"/> names, and gives back the signature. That of ECDSA may be the two numbers one after another
    /// or in DER. What this throws reaches the caller of <see cref="PdfSigner"/>.
    /// </param>
    public Signer(X509Certificate2 certificate, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<byte[]>> sign) : this(certificate)
    {
        ArgumentNullException.ThrowIfNull(sign);
        _sign = sign;
    }

    /// <summary>The certificate of who signs.</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>How the signature is computed. Unless set, RSA with SHA-256, or ECDSA with the hash that suits the curve.</summary>
    public SignatureAlgorithm Algorithm { get; init; }

    /// <summary>
    /// The certificates that lead from this one to a root, without which many readers cannot tell whether to trust the signature. They go into the file. The root
    /// itself is not needed, because a reader trusts only one it already has.
    /// </summary>
    public IReadOnlyList<X509Certificate2> Chain { get; init => field = value is null ? throw new ArgumentNullException(nameof(Chain)) : [.. value]; } = [];

    internal bool IsRsa => Algorithm <= SignatureAlgorithm.RsaPssSha512;

    internal bool IsPss => Algorithm is SignatureAlgorithm.RsaPssSha256 or SignatureAlgorithm.RsaPssSha384 or SignatureAlgorithm.RsaPssSha512;

    internal HashAlgorithmName Hash => ((int)Algorithm % 3) switch { 0 => HashAlgorithmName.SHA256, 1 => HashAlgorithmName.SHA384, _ => HashAlgorithmName.SHA512 };

    private static SignatureAlgorithm Usual(X509Certificate2 certificate)
    {
        try
        {
            using var key = certificate.GetECDsaPublicKey();
            return key?.KeySize switch { null => SignatureAlgorithm.RsaSha256, <= 256 => SignatureAlgorithm.EcdsaSha256, <= 384 => SignatureAlgorithm.EcdsaSha384, _ => SignatureAlgorithm.EcdsaSha512 };
        }
        catch (CryptographicException)
        {
            return SignatureAlgorithm.RsaSha256; // refused when it comes to signing
        }
    }

    /// <summary>The longest signature this key makes, found out before anybody is asked to sign.</summary>
    internal int LongestSignature()
    {
        if (!Enum.IsDefined(Algorithm)) throw new NotSignedException(SigningRejection.WrongKey, $"There is no algorithm {Algorithm}.");
        try
        {
            foreach (var other in Chain) _ = other?.RawDataMemory; // one that was disposed says so now
            using var rsa = Certificate.GetRSAPublicKey();
            using var curve = Certificate.GetECDsaPublicKey();
            if (rsa is null && curve is null) throw new NotSignedException(SigningRejection.WrongKey, $"The certificate has a key of the kind {Certificate.PublicKey.Oid.Value}. Only RSA and ECDSA are known here.");
            if (rsa is null == IsRsa) throw new NotSignedException(SigningRejection.WrongKey, $"The certificate has a key for {(rsa is null ? "ECDSA" : "RSA")}, which cannot sign with {Algorithm}.");
            if (_sign is null && !Certificate.HasPrivateKey) throw new NotSignedException(SigningRejection.WrongKey, "The certificate has no private key.");
            return rsa is not null ? (rsa.KeySize + 7) / 8 : 2 * ((curve!.KeySize + 7) / 8 + 3) + 3; // two numbers, each with a sign and a head, in a sequence
        }
        catch (CryptographicException problem)
        {
            throw new NotSignedException(SigningRejection.WrongKey, $"The certificate cannot be used: {problem.Message}");
        }
    }

    internal async ValueTask<byte[]> SignAsync(byte[] hash, CancellationToken ct)
    {
        var signature = _sign is null ? Own(hash) : await _sign(hash, ct).ConfigureAwait(false);
        try
        {
            if (signature is not null && Checked(hash, signature) is { } good) return good;
        }
        catch (CryptographicException) { } // some systems say so instead of no
        throw new NotSignedException(SigningRejection.WrongSignature, $"What came back is not a signature of the hash with {Algorithm} by the key of the certificate.");
    }

    private byte[] Own(byte[] hash)
    {
        try
        {
            if (IsRsa)
            {
                using var rsa = Certificate.GetRSAPrivateKey();
                if (rsa is not null) return rsa.SignHash(hash, Hash, Padding);
            }
            else
            {
                using var curve = Certificate.GetECDsaPrivateKey();
                if (curve is not null) return curve.SignHash(hash, DSASignatureFormat.Rfc3279DerSequence);
            }
        }
        catch (CryptographicException problem)
        {
            throw new NotSignedException(SigningRejection.WrongKey, $"The private key could not be used: {problem.Message}");
        }
        throw new NotSignedException(SigningRejection.WrongKey, "The certificate has no private key.");
    }

    private RSASignaturePadding Padding => IsPss ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1;

    /// <summary>The signature as the file holds it, or nothing when it is not one. A file with a wrong one would look signed until somebody opens it.</summary>
    private byte[]? Checked(byte[] hash, byte[] signature)
    {
        if (IsRsa)
        {
            using var rsa = Certificate.GetRSAPublicKey();
            return rsa!.VerifyHash(hash, signature, Hash, Padding) ? signature : null;
        }
        using var curve = Certificate.GetECDsaPublicKey();
        if (signature.Length > 0 && signature[0] == 0x30 && Again(signature) is { } sequence)
        {
            try
            {
                if (curve!.VerifyHash(hash, sequence, DSASignatureFormat.Rfc3279DerSequence)) return sequence;
            }
            catch (CryptographicException) { } // the two numbers one after another may start with this byte as well
        }
        if (!curve!.VerifyHash(hash, signature, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return null;
        var both = new AsnWriter(AsnEncodingRules.DER);
        using (both.PushSequence())
            foreach (var half in signature.Chunk(signature.Length / 2)) both.WriteIntegerUnsigned(half.AsSpan().TrimStart((byte)0));
        return both.Encode();

        // The two numbers as DER has them. Some devices are less strict, and some readers more.
        static byte[]? Again(byte[] signature)
        {
            try
            {
                var numbers = new AsnReader(signature, AsnEncodingRules.BER);
                var pair = numbers.ReadSequence();
                numbers.ThrowIfNotEmpty();
                var writer = new AsnWriter(AsnEncodingRules.DER);
                using (writer.PushSequence())
                {
                    writer.WriteInteger(pair.ReadInteger());
                    writer.WriteInteger(pair.ReadInteger());
                }
                pair.ThrowIfNotEmpty();
                return writer.Encode();
            }
            catch (AsnContentException)
            {
                return null;
            }
        }
    }
}
