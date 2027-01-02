using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Druk.Signing;

/// <summary>
/// Gathers what a reader needs in some years, when nobody answers for the certificates any more: all of them up to a root, and the lists of those that were
/// revoked (RFC 5280). Everything fetched is checked against who should have signed it, for an address may have something else by now, and lists come over the open
/// web. What the file has already is as good, so it can be renewed when an issuer is long gone.
/// </summary>
internal sealed class Proofs(ProofOptions options, Func<Uri, CancellationToken, ValueTask<byte[]?>> fetch, CancellationToken ct)
{
    private const int MostCertificates = 200, MostChecks = 5000, MostPeople = 2000, MostBytes = 100 << 20, LongestChain = 20;
    private const long MostChecked = 1L << 30; // bytes

    private readonly Dictionary<string, Certified> _known = new(StringComparer.Ordinal), _used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RevokedList> _lists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _fetched = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RevokedList?> _read = new(StringComparer.Ordinal); // by their addresses
    private readonly Dictionary<(string Signed, string By), bool> _checked = [];
    private readonly HashSet<string> _trusted = new(StringComparer.Ordinal);
    private List<RevokedList> _kept = [];
    private int _left = MostBytes;
    private long _toCheck = MostChecked;
    private int _people;

    public IEnumerable<byte[]> Certificates => _used.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => one.Value.Raw);

    public IEnumerable<byte[]> Lists => _lists.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => one.Value.Raw);

    /// <param name="signatures">All signatures and time stamps of the file.</param>
    /// <param name="certificates">The certificates that it has beside them.</param>
    /// <param name="lists">The same of the lists.</param>
    public async ValueTask Gather(List<byte[]> signatures, List<byte[]> certificates, List<byte[]> lists)
    {
        foreach (var one in options.Certificates) Know(Given(one));
        foreach (var one in options.Trusted)
        {
            var trusted = Given(one);
            Know(trusted);
            _trusted.Add(trusted.Key);
        }
        foreach (var one in certificates) Know(Certified.Read(one) ?? throw NotSignedException.Damaged("a certificate in it cannot be read"));
        _kept = [.. lists.Select(one => RevokedList.Read(one)).OfType<RevokedList>().OrderByDescending(one => one.From).ThenBy(one => one.Key, StringComparer.Ordinal)];
        var signers = new List<(Certified Certificate, DateTimeOffset? Time)>();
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
        foreach (var (certificate, time) in signers) await Follow(certificate, time).ConfigureAwait(false);
    }

    private static Certified Given(X509Certificate2? certificate)
    {
        try
        {
            if (certificate is not null && Certified.Read(certificate.RawData) is { } read) return read;
        }
        catch (CryptographicException) { } // it was disposed of
        throw new NotSignedException(SigningRejection.MissingProof, $"One of the certificates in {nameof(ProofOptions)} is nothing or cannot be read.");
    }

    /// <summary>Goes from a certificate up to one that is trusted, and sees to it that each has its list.</summary>
    /// <param name="certificate">The one of who signed.</param>
    /// <param name="time">When that was, if a time stamp says so.</param>
    private async ValueTask Follow(Certified certificate, DateTimeOffset? time)
    {
        var way = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            if (!way.Add(certificate.Key)) throw Missing(certificate, "was issued by somebody whose own certificate goes back to it, so there is no root");
            if (way.Count > LongestChain) throw Missing(certificate, "stands under too many others");
            _used[certificate.Key] = certificate;
            if (_trusted.Contains(certificate.Key) || certificate.IsSelfIssued && IsSigned(certificate, certificate)) return;
            var issuer = await FindIssuer(certificate, time ?? certificate.From).ConfigureAwait(false);
            await FindList(certificate, issuer, time).ConfigureAwait(false);
            certificate = issuer;
        }
    }

    /// <summary>The certificate of the issuer. There may be several with one key, such as a renewed one or that of a root signed by another root.</summary>
    private Certified? Issuer(Certified certificate, DateTimeOffset time) => _known.Values
        .Where(one => Paper.IsSame(one.Subject, one.Name, certificate.Issuer, certificate.IssuerName)
            && (_trusted.Contains(one.Key) || one.MayIssue && (one.IsSelfIssued || one.IsValidAt(time) || one.IsValidAt(certificate.From))))
        .OrderByDescending(one => _trusted.Contains(one.Key)).ThenByDescending(one => one.IsValidAt(time)).ThenByDescending(one => one.IsSelfIssued).ThenByDescending(one => one.Until).ThenBy(one => one.Key, StringComparer.Ordinal)
        .FirstOrDefault(one => IsSigned(certificate, one));

    private async ValueTask<Certified> FindIssuer(Certified certificate, DateTimeOffset time)
    {
        var found = Issuer(certificate, time);
        if (IsGood(found)) return found!;
        foreach (var address in certificate.IssuerAddresses)
        {
            if (await Fetch(address).ConfigureAwait(false) is not { } data) continue;
            try
            {
                // One certificate, or several in a signature that signs nothing (RFC 5280, 4.2.2.1).
                if (Certified.Read(data) is { } one) Know(one);
                else
                {
                    Open(data, out var inside);
                    foreach (var other in inside) Know(other);
                }
            }
            catch (AsnContentException) { } // another address may be better
            if (IsGood(found = Issuer(certificate, time))) return found!;
        }
        return found ?? throw Missing(certificate, $"was issued by {certificate.IssuerName}, whose certificate is {(certificate.IssuerAddresses.Count == 0 ? "not in the file" : $"not at {string.Join(" or ", certificate.IssuerAddresses)}")}. Put it into {nameof(ProofOptions)}.{nameof(ProofOptions.Certificates)}");

        bool IsGood(Certified? one) => one is not null && (one.IsValidAt(time) || _trusted.Contains(one.Key));
    }

    private async ValueTask FindList(Certified certificate, Certified issuer, DateTimeOffset? time)
    {
        var mayList = issuer.MayList || _trusted.Contains(issuer.Key);
        // One in the file that was made after the signature says all there is to say. Later ones may leave out a certificate that has run out.
        var kept = _kept.Find(IsGood);
        if (kept is not null && time is { } signed && kept.From >= signed) return;
        foreach (var address in certificate.ListAddresses)
        {
            if (!_read.TryGetValue(address.AbsoluteUri, out var list)) _read[address.AbsoluteUri] = list = await Fetch(address).ConfigureAwait(false) is { } data ? RevokedList.Read(data) : null;
            if (list is null || !IsGood(list)) continue;
            _lists[list.Key] = list;
            return;
        }
        if (kept is not null) return;
        throw Missing(certificate, certificate.ListAddresses.Count == 0 ? "does not say where the list of revoked certificates is. Druk knows no other way to ask"
            : $"has no list of revoked certificates by its issuer, for it and for the time of the signature, at {string.Join(" or ", certificate.ListAddresses)}");

        bool IsGood(RevokedList list) => mayList && list.IsFor(certificate, time ?? certificate.From) && IsSigned(list, issuer);
    }

    /// <summary>Checks a signature, and each only once. Files of strangers could ask for very many.</summary>
    private bool IsSigned(Paper paper, Certified by)
    {
        ct.ThrowIfCancellationRequested();
        if (_checked.TryGetValue((paper.Key, by.Key), out var known)) return known;
        if (_checked.Count == MostChecks || (_toCheck -= paper.Length) < 0) throw new NotSignedException(SigningRejection.TooLarge, "There are more certificates and lists to check than any signature needs.");
        return _checked[(paper.Key, by.Key)] = paper.IsSignedBy(by);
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

    private void Know(Certified certificate)
    {
        if (_known.TryAdd(certificate.Key, certificate) && _known.Count > MostCertificates) throw new NotSignedException(SigningRejection.TooLarge, $"There are over {MostCertificates} certificates.");
    }

    /// <summary>Finds who signed, and who stamped that signature. All certificates that come with them are known from then on.</summary>
    private void Signers(ReadOnlyMemory<byte> signature, List<(Certified Certificate, DateTimeOffset? Time)> signers, int depth)
    {
        const string TimeStamp = "1.2.840.113549.1.9.16.2.14";
        var signed = Open(signature, out var inside, out var own);
        foreach (var one in inside) Know(one);
        if (signed.HasData && signed.PeekTag().HasSameClassAndValue(Paper.Context(1))) signed.ReadEncodedValue();
        var people = signed.ReadSetOf(true);
        if (!people.HasData) throw NotSignedException.Damaged("nobody has signed a signature in it");
        while (people.HasData)
        {
            if (++_people > MostPeople) throw new NotSignedException(SigningRejection.TooLarge, $"Over {MostPeople} signatures and time stamps are in it.");
            var person = people.ReadSequence();
            var certificate = Signer(person, inside, out _) ?? throw new NotSignedException(SigningRejection.MissingProof, "A signature comes without the certificate of who made it.");
            var time = own;
            var found = new List<ReadOnlyMemory<byte>>();
            if (depth == 0 && person.HasData)
            {
                for (var more = person.ReadSetOf(true, Paper.Context(1)); more.HasData;)
                {
                    var attribute = more.ReadSequence();
                    if (attribute.ReadObjectIdentifier() != TimeStamp) continue;
                    for (var stamps = attribute.ReadSetOf(true); stamps.HasData;)
                    {
                        found.Add(stamps.ReadEncodedValue());
                        Open(found[^1], out _, out var stamped);
                        if (time is null || stamped < time) time = stamped;
                    }
                }
            }
            // Who has signed more than once needs a list for the last time, and a newer one when nobody says when that was.
            var before = signers.FindIndex(one => one.Certificate.Key == certificate.Key);
            if (before < 0) signers.Add((certificate, time));
            else if (time is null || signers[before].Time < time) signers[before] = (certificate, time);
            foreach (var one in found) Signers(one, signers, depth + 1);
        }
    }

    /// <summary>The certificate that a signature was made with, and what of it is signed. The reader stands behind the signature then.</summary>
    private static Certified? Signer(AsnReader person, List<Certified> inside, out (bool? IsRight, HashAlgorithmName Hash, byte[] Attributes) signature)
    {
        person.ReadInteger();
        var who = person.ReadEncodedValue();
        var hash = Algorithm.HashOf(person.ReadSequence().ReadObjectIdentifier());
        byte[] attributes = [];
        if (person.PeekTag().HasSameClassAndValue(Paper.Context(0)))
        {
            attributes = person.ReadEncodedValue().ToArray();
            attributes[0] = 0x31; // they are signed as an ordinary set (RFC 5652, 5.4)
        }
        var algorithm = Algorithm.Read(person.ReadSequence(), hash);
        var value = person.ReadOctetString();
        signature = (null, hash, attributes);
        var (isNamed, by, name) = attributes.Length == 0 ? default : Named(Attributes(attributes));
        // Anybody can put in a certificate with the same issuer and number. What was signed mostly says which one it is, and the key always does.
        var wanted = isNamed && by == HashAlgorithmName.SHA256 ? Convert.ToHexString(name) : null;
        foreach (var one in inside.Where(one => (wanted is null || one.Key == wanted) && Is(one, who)).Take(5))
        {
            if (isNamed && wanted is null && !CryptographicOperations.HashData(by, one.Raw).AsSpan().SequenceEqual(name)) continue;
            signature.IsRight = attributes.Length == 0 ? null : algorithm.Verify(attributes, value, one);
            if (isNamed || signature.IsRight != false) return one;
        }
        return null;
    }

    private static AsnReader Attributes(byte[] signed) => new AsnReader(signed, AsnEncodingRules.BER).ReadSetOf(true);

    private static bool Is(Certified certificate, ReadOnlyMemory<byte> who)
    {
        var reader = new AsnReader(who, AsnEncodingRules.BER);
        if (reader.PeekTag().HasSameClassAndValue(Paper.Context(0))) return certificate.Identifier is { } known && known.AsSpan().SequenceEqual(reader.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 0)));
        var both = reader.ReadSequence();
        return both.ReadEncodedValue().Span.SequenceEqual(certificate.Issuer.Span) && both.ReadIntegerBytes().Span.SequenceEqual(certificate.Number.Span);
    }

    /// <summary>What is wrong with a time stamp that has just been fetched, often without any protection on the way. Nobody could do anything about it in some years.</summary>
    public static string? Problem(ReadOnlyMemory<byte> stamp)
    {
        var signed = Open(stamp, out var inside, out _, out var content);
        if (signed.HasData && signed.PeekTag().HasSameClassAndValue(Paper.Context(1))) signed.ReadEncodedValue();
        var people = signed.ReadSetOf(true);
        if (!people.HasData) return "Nobody has signed the time stamp.";
        if (Signer(people.ReadSequence(), inside, out var signature) is null) return "The time stamp comes without the certificate that it was signed with, so nobody could check it.";
        var isSame = signature.Hash.Name is null || Digest(Attributes(signature.Attributes)) is { } digest && CryptographicOperations.HashData(signature.Hash, content).AsSpan().SequenceEqual(digest);
        return isSame && signature.IsRight != false ? null : "The time stamp is not signed by who it says.";

        static byte[]? Digest(AsnReader attributes)
        {
            while (attributes.HasData)
            {
                var attribute = attributes.ReadSequence();
                if (attribute.ReadObjectIdentifier() == "1.2.840.113549.1.9.4") return attribute.ReadSetOf(true).ReadOctetString();
            }
            return null;
        }
    }

    /// <summary>The hash of the certificate that the signature says it was made with (RFC 5035).</summary>
    private static (bool IsNamed, HashAlgorithmName Hash, byte[] Name) Named(AsnReader attributes)
    {
        while (attributes.HasData)
        {
            var attribute = attributes.ReadSequence();
            var id = attribute.ReadObjectIdentifier();
            if (id is not ("1.2.840.113549.1.9.16.2.47" or "1.2.840.113549.1.9.16.2.12")) continue;
            var first = attribute.ReadSetOf(true).ReadSequence().ReadSequence().ReadSequence();
            var hash = id.EndsWith(".12", StringComparison.Ordinal) ? HashAlgorithmName.SHA1 : first.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence) ? Algorithm.HashOf(first.ReadSequence().ReadObjectIdentifier()) : HashAlgorithmName.SHA256;
            return (hash.Name is not null, hash, first.ReadOctetString());
        }
        return default;
    }

    private static AsnReader Open(ReadOnlyMemory<byte> signature, out List<Certified> certificates) => Open(signature, out certificates, out _);

    private static AsnReader Open(ReadOnlyMemory<byte> signature, out List<Certified> certificates, out DateTimeOffset? time) => Open(signature, out certificates, out time, out _);

    /// <summary>Opens signed data (RFC 5652, 5.1) and reads it up to the end of the certificates.</summary>
    private static AsnReader Open(ReadOnlyMemory<byte> signature, out List<Certified> certificates, out DateTimeOffset? time, out byte[] stamped)
    {
        stamped = [];
        certificates = [];
        time = null;
        var all = new AsnReader(signature, AsnEncodingRules.BER).ReadSequence(); // after it stand zeros
        if (all.ReadObjectIdentifier() != "1.2.840.113549.1.7.2") throw new AsnContentException();
        var signed = all.ReadSequence(Paper.Context(0)).ReadSequence();
        signed.ReadInteger();
        signed.ReadSetOf(true);
        var content = signed.ReadSequence();
        if (content.ReadObjectIdentifier() == "1.2.840.113549.1.9.16.1.4" && content.HasData)
        {
            var stamp = new AsnReader(stamped = content.ReadSequence(Paper.Context(0)).ReadOctetString(), AsnEncodingRules.BER).ReadSequence();
            stamp.ReadInteger();
            stamp.ReadObjectIdentifier();
            stamp.ReadSequence();
            stamp.ReadInteger();
            time = stamp.ReadGeneralizedTime();
        }
        if (!signed.HasData || !signed.PeekTag().HasSameClassAndValue(Paper.Context(0))) return signed;
        for (var inside = signed.ReadSetOf(true, Paper.Context(0)); inside.HasData;)
        {
            if (certificates.Count == MostCertificates) throw new NotSignedException(SigningRejection.TooLarge, $"A signature has over {MostCertificates} certificates.");
            var isPlain = inside.PeekTag() == Asn1Tag.Sequence; // and not one of the old kinds
            var data = inside.ReadEncodedValue();
            if (isPlain && Certified.Read(data) is { } one) certificates.Add(one);
        }
        return signed;
    }

    private static NotSignedException Missing(Certified certificate, string what) => new(SigningRejection.MissingProof, $"The certificate of {certificate.Name} {what}.");
}
