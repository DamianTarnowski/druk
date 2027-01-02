using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Druk.Signing;

/// <summary>
/// Gathers what a reader needs in some years, when nobody answers for the certificates any more: all of them up to a root, and the lists of those that were
/// revoked (RFC 5280). Everything fetched is checked against who should have signed it, for an address may have something else by now.
/// </summary>
internal sealed class Proofs(ProofOptions options, Func<Uri, CancellationToken, ValueTask<byte[]?>> fetch, CancellationToken ct)
{
    private const int MostCertificates = 200, MostAddresses = 10, MostBytes = 128 << 20, LongestChain = 20;
    private const string Points = "2.5.29.31", Access = "1.3.6.1.5.5.7.1.1", IssuerAddress = "1.3.6.1.5.5.7.48.2", OnlyNew = "2.5.29.27", KeyIdentifier = "2.5.29.14";

    private readonly Dictionary<string, X509Certificate2> _known = new(StringComparer.Ordinal), _used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _lists = new(StringComparer.Ordinal), _fetched = new(StringComparer.Ordinal);
    private readonly HashSet<string> _trusted = options.Trusted.Select(Key).ToHashSet(StringComparer.Ordinal);
    private int _left = MostBytes;

    public IEnumerable<byte[]> Certificates => _used.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => one.Value.RawData);

    public IEnumerable<byte[]> Lists => _lists.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => one.Value);

    public async ValueTask Gather(List<byte[]> signatures, List<byte[]> kept)
    {
        foreach (var one in options.Certificates.Concat(options.Trusted)) Know(one ?? throw new NotSignedException(SigningRejection.MissingProof, "One of the certificates given is nothing."));
        foreach (var one in kept) Know(Load(one) ?? throw NotSignedException.Damaged("a certificate in it cannot be read"));
        var signers = new List<X509Certificate2>();
        foreach (var one in signatures)
        {
            try
            {
                Signers(one, signers, 0);
            }
            catch (AsnContentException)
            {
                throw NotSignedException.Damaged("a signature in it is no signature");
            }
        }
        foreach (var one in signers) await Follow(one).ConfigureAwait(false);
    }

    /// <summary>Goes from a certificate up to one that is trusted, and sees to it that each has its list.</summary>
    private async ValueTask Follow(X509Certificate2 certificate)
    {
        for (var i = 0; ; i++)
        {
            if (i == LongestChain) throw Missing(certificate, "stands under too many others");
            if (!_used.TryAdd(Key(certificate), certificate)) return;
            if (_trusted.Contains(Key(certificate)) || IsIssuer(certificate, certificate)) return;
            var issuer = Issuer(certificate) ?? await FetchIssuer(certificate).ConfigureAwait(false);
            await FetchList(certificate, issuer).ConfigureAwait(false);
            certificate = issuer;
        }
    }

    private X509Certificate2? Issuer(X509Certificate2 certificate) => _known.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => one.Value).FirstOrDefault(one => IsIssuer(one, certificate));

    private async ValueTask<X509Certificate2> FetchIssuer(X509Certificate2 certificate)
    {
        var addresses = Addresses(certificate, Access);
        foreach (var address in addresses)
        {
            if (await Fetch(address).ConfigureAwait(false) is not { } data) continue;
            try
            {
                // One certificate, or several in a signature that signs nothing (RFC 5280, 4.2.2.1).
                if (Load(data) is { } one) Know(one);
                else foreach (var other in Inside(data)) Know(other);
            }
            catch (AsnContentException) { } // another address may be better
            if (Issuer(certificate) is { } found) return found;
        }
        throw Missing(certificate, $"was issued by {Name(certificate.IssuerName)}, whose certificate is {(addresses.Count == 0 ? "not in the file" : $"not at {string.Join(" or ", addresses)}")}. Put it into {nameof(ProofOptions)}.{nameof(ProofOptions.Certificates)}");
    }

    private async ValueTask FetchList(X509Certificate2 certificate, X509Certificate2 issuer)
    {
        var addresses = Addresses(certificate, Points);
        foreach (var address in addresses)
        {
            if (await Fetch(address).ConfigureAwait(false) is not { } list) continue;
            if (!IsList(list, certificate, issuer)) continue;
            _lists[Convert.ToHexString(SHA256.HashData(list))] = list;
            return;
        }
        throw Missing(certificate, addresses.Count == 0 ? "does not say where the list of revoked certificates is. Druk knows no other way to ask"
            : $"has no list of revoked certificates by its issuer at {string.Join(" or ", addresses)}");
    }

    private async ValueTask<byte[]?> Fetch(Uri address)
    {
        if (_fetched.TryGetValue(address.AbsoluteUri, out var known)) return known.Length == 0 ? null : known;
        ct.ThrowIfCancellationRequested();
        var data = await fetch(address, ct).ConfigureAwait(false) ?? [];
        if ((_left -= data.Length) < 0) throw new NotSignedException(SigningRejection.TooLarge, $"The certificates and lists take over {MostBytes >> 20} MB.");
        if (data.AsSpan().TrimStart(" \r\n\t"u8).StartsWith("-----BEGIN"u8))
        {
            var text = System.Text.Encoding.Latin1.GetString(data);
            data = PemEncoding.TryFind(text, out var place) ? Convert.FromBase64String(text[place.Base64Data]) : [];
        }
        _fetched[address.AbsoluteUri] = data;
        return data.Length == 0 ? null : data;
    }

    private void Know(X509Certificate2 certificate)
    {
        if (_known.TryAdd(Key(certificate), certificate) && _known.Count > MostCertificates) throw new NotSignedException(SigningRejection.TooLarge, $"There are over {MostCertificates} certificates.");
    }

    /// <summary>Finds who signed, and who stamped that signature. All certificates that come with them are known from then on.</summary>
    private void Signers(ReadOnlyMemory<byte> signature, List<X509Certificate2> signers, int depth)
    {
        const string TimeStamp = "1.2.840.113549.1.9.16.2.14";
        var signed = Open(signature, out var inside);
        foreach (var one in inside) Know(one);
        if (signed.HasData && signed.PeekTag().HasSameClassAndValue(Context(1))) signed.ReadEncodedValue();
        for (var people = signed.ReadSetOf(true); people.HasData;)
        {
            var person = people.ReadSequence();
            person.ReadInteger();
            var who = person.ReadEncodedValue();
            signers.Add(inside.Find(one => Is(one, who)) ?? throw new NotSignedException(SigningRejection.MissingProof, "A signature comes without the certificate of who made it."));
            person.ReadSequence(); // the hash
            if (person.PeekTag().HasSameClassAndValue(Context(0))) person.ReadEncodedValue();
            person.ReadSequence(); // the algorithm
            person.ReadOctetString();
            if (depth > 0 || !person.HasData) continue;
            for (var more = person.ReadSetOf(true, Context(1)); more.HasData;)
            {
                var attribute = more.ReadSequence();
                if (attribute.ReadObjectIdentifier() != TimeStamp) continue;
                for (var stamps = attribute.ReadSetOf(true); stamps.HasData;) Signers(stamps.ReadEncodedValue(), signers, depth + 1);
            }
        }

        static bool Is(X509Certificate2 certificate, ReadOnlyMemory<byte> who)
        {
            var reader = new AsnReader(who, AsnEncodingRules.BER);
            if (reader.PeekTag().HasSameClassAndValue(Context(0)))
                return certificate.Extensions[KeyIdentifier] is { } known && new AsnReader(known.RawData, AsnEncodingRules.BER).ReadOctetString().AsSpan().SequenceEqual(reader.ReadOctetString(Context(0)));
            var both = reader.ReadSequence();
            return both.ReadEncodedValue().Span.SequenceEqual(certificate.IssuerName.RawData) && both.ReadIntegerBytes().Span.SequenceEqual(certificate.SerialNumberBytes.Span);
        }
    }

    private static List<X509Certificate2> Inside(ReadOnlyMemory<byte> signature)
    {
        Open(signature, out var certificates);
        return certificates;
    }

    /// <summary>Opens signed data (RFC 5652, 5.1) and reads it up to the end of the certificates.</summary>
    private static AsnReader Open(ReadOnlyMemory<byte> signature, out List<X509Certificate2> certificates)
    {
        certificates = [];
        var all = new AsnReader(signature, AsnEncodingRules.BER).ReadSequence(); // after it stand zeros
        if (all.ReadObjectIdentifier() != "1.2.840.113549.1.7.2") throw new AsnContentException();
        var signed = all.ReadSequence(Context(0)).ReadSequence();
        signed.ReadInteger();
        signed.ReadSetOf(true);
        signed.ReadSequence();
        if (!signed.HasData || !signed.PeekTag().HasSameClassAndValue(Context(0))) return signed;
        for (var inside = signed.ReadSetOf(true, Context(0)); inside.HasData;)
        {
            if (certificates.Count == MostCertificates) throw new NotSignedException(SigningRejection.TooLarge, $"A signature has over {MostCertificates} certificates.");
            var isPlain = inside.PeekTag() == Asn1Tag.Sequence; // and not one of the old kinds
            if (Load(inside.ReadEncodedValue()) is { } one && isPlain) certificates.Add(one);
        }
        return signed;
    }

    /// <summary>Whether it is the list of this issuer, and a whole one. An address with something else would leave the signature without a proof, and nobody would see it.</summary>
    private static bool IsList(byte[] list, X509Certificate2 certificate, X509Certificate2 issuer)
    {
        try
        {
            var inner = new AsnReader(list, AsnEncodingRules.BER).ReadSequence().ReadSequence();
            if (inner.PeekTag() == Asn1Tag.Integer) inner.ReadInteger();
            inner.ReadSequence();
            if (!IsSame(new(inner.ReadEncodedValue().Span), certificate.IssuerName) || !IsSigned(list, issuer)) return false;
            while (inner.HasData)
            {
                if (!inner.PeekTag().HasSameClassAndValue(Context(0)))
                {
                    inner.ReadEncodedValue();
                    continue;
                }
                for (var extensions = inner.ReadSequence(Context(0)).ReadSequence(); extensions.HasData;) if (extensions.ReadSequence().ReadObjectIdentifier() == OnlyNew) return false;
            }
            return true;
        }
        catch (Exception problem) when (problem is AsnContentException or CryptographicException)
        {
            return false;
        }
    }

    private static bool IsIssuer(X509Certificate2 issuer, X509Certificate2 certificate) => IsSame(issuer.SubjectName, certificate.IssuerName) && IsSigned(certificate.RawDataMemory, issuer);

    /// <summary>Whether two names say the same. Some issuers write theirs in other kinds of text from one time to the next.</summary>
    private static bool IsSame(X500DistinguishedName one, X500DistinguishedName other) => one.RawData.AsSpan().SequenceEqual(other.RawData) || one.Name == other.Name;

    /// <summary>Whether a certificate or a list was signed with the key of a certificate. Both are built alike: what is signed, how, and the signature.</summary>
    private static bool IsSigned(ReadOnlyMemory<byte> whole, X509Certificate2 by)
    {
        try
        {
            var parts = new AsnReader(whole, AsnEncodingRules.BER).ReadSequence();
            var content = parts.ReadEncodedValue().Span;
            var algorithm = parts.ReadSequence();
            var id = algorithm.ReadObjectIdentifier();
            var signature = parts.ReadBitString(out _);
            using var rsa = by.GetRSAPublicKey();
            using var curve = by.GetECDsaPublicKey();
            var hash = id switch
            {
                "1.2.840.113549.1.1.5" or "1.2.840.10045.4.1" => HashAlgorithmName.SHA1, // in old roots and their lists
                "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
                "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
                "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
                "1.2.840.113549.1.1.10" => Masked(algorithm),
                _ => default,
            };
            if (hash.Name is null) return false;
            if (id.StartsWith("1.2.840.113549.1.1.", StringComparison.Ordinal)) return rsa?.VerifyData(content, signature, hash, id.EndsWith(".10", StringComparison.Ordinal) ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1) ?? false;
            return curve?.VerifyData(content, signature, hash, DSASignatureFormat.Rfc3279DerSequence) ?? false;
        }
        catch (Exception problem) when (problem is AsnContentException or CryptographicException)
        {
            return false;
        }

        static HashAlgorithmName Masked(AsnReader algorithm)
        {
            var parameters = algorithm.ReadSequence();
            if (!parameters.HasData || !parameters.PeekTag().HasSameClassAndValue(Context(0))) return HashAlgorithmName.SHA1;
            return parameters.ReadSequence(Context(0)).ReadSequence().ReadObjectIdentifier() switch { "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256, "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384, "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512, _ => default };
        }
    }

    /// <summary>The addresses on the web in an extension: those of lists (RFC 5280, 4.2.1.13) or of the certificate of the issuer (4.2.2.1).</summary>
    private static List<Uri> Addresses(X509Certificate2 certificate, string extension)
    {
        var found = new List<Uri>();
        if (certificate.Extensions[extension] is not { } value) return found;
        try
        {
            for (var all = new AsnReader(value.RawData, AsnEncodingRules.BER).ReadSequence(); all.HasData;)
            {
                var one = all.ReadSequence();
                if (extension == Access)
                {
                    if (one.ReadObjectIdentifier() == IssuerAddress) Add(one);
                    continue;
                }
                if (!one.HasData || !one.PeekTag().HasSameClassAndValue(Context(0))) continue;
                var names = one.ReadSequence(Context(0));
                if (names.PeekTag().HasSameClassAndValue(Context(0))) for (names = names.ReadSequence(Context(0)); names.HasData;) Add(names);
            }
        }
        catch (AsnContentException) { } // what was read until then is as good as it was
        return found;

        void Add(AsnReader name)
        {
            var tag = new Asn1Tag(TagClass.ContextSpecific, 6);
            if (name.PeekTag() != tag) name.ReadEncodedValue();
            else if (Uri.TryCreate(name.ReadCharacterString(UniversalTagNumber.IA5String, tag), UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps) && found.Count < MostAddresses) found.Add(address);
        }
    }

    private static X509Certificate2? Load(ReadOnlyMemory<byte> data)
    {
        try
        {
            return X509CertificateLoader.LoadCertificate(data.Span);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static Asn1Tag Context(int number) => new(TagClass.ContextSpecific, number, true);

    private static string Key(X509Certificate2 certificate) => Convert.ToHexString(SHA256.HashData(certificate.RawDataMemory.Span));

    private static string Name(X500DistinguishedName name) => name.Name;

    private static NotSignedException Missing(X509Certificate2 certificate, string what) => new(SigningRejection.MissingProof, $"The certificate of {Name(certificate.SubjectName)} {what}.");
}
