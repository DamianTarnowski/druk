using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Druk.Signing;

/// <summary>What certificates and lists of revoked ones have in common (RFC 5280, 4.1 and 5.1): a content, how it was signed, and the signature.</summary>
internal abstract class Paper
{
    private ReadOnlyMemory<byte> _content, _signature, _said;
    private Algorithm _algorithm;
    private string? _name;

    /// <summary>The whole of it, without what may stand after it.</summary>
    public byte[] Raw { get; private set; } = [];

    /// <summary>The hash of it, by which it is known.</summary>
    public string Key { get; private set; } = "";

    /// <summary>Who signed it, as it stands there.</summary>
    public ReadOnlyMemory<byte> Issuer { get; protected set; }

    /// <summary>The same for people.</summary>
    public string IssuerName => _name ??= Say(Issuer);

    /// <summary>Takes it apart and gives back a reader of the content.</summary>
    protected AsnReader Open(ReadOnlyMemory<byte> data)
    {
        Raw = new AsnReader(data, AsnEncodingRules.BER).ReadEncodedValue().ToArray();
        Key = Convert.ToHexString(SHA256.HashData(Raw));
        var parts = new AsnReader(Raw, AsnEncodingRules.BER).ReadSequence();
        _content = parts.PeekEncodedValue();
        var content = parts.ReadSequence();
        _said = parts.PeekEncodedValue();
        _algorithm = Algorithm.Read(parts.ReadSequence());
        _signature = parts.ReadBitString(out var unused);
        parts.ThrowIfNotEmpty();
        return unused == 0 ? content : throw new AsnContentException();
    }

    /// <summary>Goes past the algorithm in the content, which has to be the one that stands outside of what is signed.</summary>
    protected void PassAlgorithm(AsnReader content)
    {
        if (!content.ReadEncodedValue().Span.SequenceEqual(_said.Span)) throw new AsnContentException();
    }

    /// <summary>How many bytes a check of the signature goes through.</summary>
    public int Length => _content.Length;

    /// <summary>Whether it was signed with the key of a certificate.</summary>
    public bool IsSignedBy(Certified by) => _algorithm.Verify(_content.Span, _signature.Span, by) ?? false;

    /// <summary>Whether two names say the same. Some issuers write theirs in other kinds of text from one time to the next.</summary>
    public static bool IsSame(ReadOnlyMemory<byte> one, string oneSaid, ReadOnlyMemory<byte> other, string otherSaid) => one.Span.SequenceEqual(other.Span) || oneSaid.Length > 0 && oneSaid == otherSaid;

    protected static string Say(ReadOnlyMemory<byte> name)
    {
        try
        {
            return new X500DistinguishedName(name.Span).Name;
        }
        catch (CryptographicException)
        {
            return "";
        }
    }

    protected static List<(string Id, bool IsCritical, ReadOnlyMemory<byte> Value)> Extensions(AsnReader wrapped)
    {
        var found = new List<(string, bool, ReadOnlyMemory<byte>)>();
        for (var all = wrapped.ReadSequence(); all.HasData;)
        {
            var one = all.ReadSequence();
            var id = one.ReadObjectIdentifier();
            found.Add((id, one.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean) && one.ReadBoolean(), one.ReadOctetString()));
        }
        return found;
    }

    /// <summary>A day before 2050 stands there in a short form, and a later one in a long one.</summary>
    protected static DateTimeOffset Time(AsnReader from) => from.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) ? from.ReadUtcTime() : from.ReadGeneralizedTime();

    /// <summary>The names of a place where lists stand (RFC 5280, 4.2.1.13), each as its bytes.</summary>
    protected static IEnumerable<ReadOnlyMemory<byte>> Names(AsnReader place)
    {
        if (!place.PeekTag().HasSameClassAndValue(Context(0)))
        {
            yield return place.ReadEncodedValue(); // a part of a name that goes on that of the issuer
            yield break;
        }
        for (var names = place.ReadSequence(Context(0)); names.HasData;) yield return names.ReadEncodedValue();
    }

    public static Asn1Tag Context(int number) => new(TagClass.ContextSpecific, number, true);
}

/// <summary>How something was signed. The hash has no name when Druk does not know it.</summary>
internal readonly record struct Algorithm(string Id, HashAlgorithmName Hash)
{
    private const string Masked = "1.2.840.113549.1.1.10";

    /// <param name="about">What a signature says about itself.</param>
    /// <param name="hash">The hash, for those that say it elsewhere.</param>
    public static Algorithm Read(AsnReader about, HashAlgorithmName hash = default)
    {
        var id = about.ReadObjectIdentifier();
        return new(id, id switch
        {
            "1.2.840.113549.1.1.5" or "1.2.840.10045.4.1" => HashAlgorithmName.SHA1, // in old roots and their lists
            "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
            "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
            "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
            "1.2.840.113549.1.1.1" => hash,
            Masked => Parameters(about),
            _ => default,
        });

        static HashAlgorithmName Parameters(AsnReader about)
        {
            var parameters = about.ReadSequence();
            if (!parameters.HasData || !parameters.PeekTag().HasSameClassAndValue(Paper.Context(0))) return HashAlgorithmName.SHA1;
            return HashOf(parameters.ReadSequence(Paper.Context(0)).ReadSequence().ReadObjectIdentifier());
        }
    }

    public static HashAlgorithmName HashOf(string id) => id switch { "1.3.14.3.2.26" => HashAlgorithmName.SHA1, "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256, "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384, "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512, _ => default };

    /// <summary>Whether a signature is right, or nothing when that cannot be checked here.</summary>
    public bool? Verify(ReadOnlySpan<byte> content, ReadOnlySpan<byte> signature, Certified by)
    {
        if (Hash.Name is null) return null;
        try
        {
            if (Id.StartsWith("1.2.840.113549.", StringComparison.Ordinal))
            {
                if (by.Rsa is not { } key) return by.IsCurve ? false : null;
                using var rsa = RSA.Create(key);
                return rsa.VerifyData(content, signature, Hash, Id == Masked ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1);
            }
            if (!by.IsCurve) return false;
            using var curve = ECDsa.Create();
            curve.ImportSubjectPublicKeyInfo(by.PublicKey.Span, out _);
            return curve.VerifyData(content, signature, Hash, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception problem) when (problem is CryptographicException or ArgumentException or PlatformNotSupportedException) // a key that this system does not take
        {
            return null;
        }
    }
}

/// <summary>A certificate with all that matters here, read once and by Druk itself: what .NET reads only when it is asked may fail then, and not on every system in the same way.</summary>
internal sealed class Certified : Paper
{
    private const int MostAddresses = 10, MostBytes = 1 << 18;
    private string? _name;

    public ReadOnlyMemory<byte> Subject { get; private set; }

    public string Name => _name ??= Say(Subject);

    public ReadOnlyMemory<byte> Number { get; private set; }

    public DateTimeOffset From { get; private set; }

    public DateTimeOffset Until { get; private set; }

    /// <summary>The key with its kind in front.</summary>
    public ReadOnlyMemory<byte> PublicKey { get; private set; }

    /// <summary>The key, if it is one of RSA and of a size that somebody uses. Checking with others may take seconds.</summary>
    public RSAParameters? Rsa { get; private set; }

    public bool IsCurve { get; private set; }

    public byte[]? Identifier { get; private set; }

    /// <summary>Whether it belongs to an issuer.</summary>
    public bool IsAuthority { get; private set; }

    /// <summary>Whether it may sign certificates.</summary>
    public bool MayIssue { get; private set; }

    /// <summary>Whether it may sign lists.</summary>
    public bool MayList { get; private set; }

    /// <summary>Whether it names itself as its issuer.</summary>
    public bool IsSelfIssued => IsSame(Issuer, IssuerName, Subject, Name);

    /// <summary>Where the certificate of the issuer is on the web (RFC 5280, 4.2.2.1).</summary>
    public List<Uri> IssuerAddresses { get; } = [];

    /// <summary>Where lists are on the web (RFC 5280, 4.2.1.13).</summary>
    public List<Uri> ListAddresses { get; } = [];

    /// <summary>All names of those places.</summary>
    public HashSet<string> ListPlaces { get; } = new(StringComparer.Ordinal);

    /// <summary>Nothing when it cannot be read, or is larger than any certificate.</summary>
    public static Certified? Read(ReadOnlyMemory<byte> data)
    {
        if (data.Length > MostBytes) return null;
        try
        {
            var made = new Certified();
            made.Take(data);
            return made;
        }
        catch (AsnContentException)
        {
            return null;
        }
    }

    public bool IsValidAt(DateTimeOffset time) => From <= time && time <= Until;

    private void Take(ReadOnlyMemory<byte> data)
    {
        const string CurveKey = "1.2.840.10045.2.1";
        var content = Open(data);
        if (content.PeekTag().HasSameClassAndValue(Context(0))) content.ReadEncodedValue(); // the version
        Number = content.ReadIntegerBytes();
        PassAlgorithm(content);
        Issuer = content.PeekEncodedValue();
        content.ReadSequence();
        var validity = content.ReadSequence();
        (From, Until) = (Time(validity), Time(validity));
        Subject = content.PeekEncodedValue();
        content.ReadSequence();
        PublicKey = content.PeekEncodedValue();
        var key = content.ReadSequence();
        var kind = key.ReadSequence().ReadObjectIdentifier();
        IsCurve = kind == CurveKey;
        if (kind is "1.2.840.113549.1.1.1" or "1.2.840.113549.1.1.10") Rsa = ReadRsa(key.ReadBitString(out _));
        while (content.HasData && !content.PeekTag().HasSameClassAndValue(Context(3))) content.ReadEncodedValue();
        if (!content.HasData)
        {
            IsAuthority = MayIssue = MayList = IsSelfIssued; // the first certificates had no room to say it, and some old roots are like that
            return;
        }
        MayList = MayIssue = true;
        foreach (var (id, _, value) in Extensions(content.ReadSequence(Context(3)))) Take(id, new(value, AsnEncodingRules.BER));
        MayIssue &= IsAuthority;
    }

    private void Take(string extension, AsnReader value)
    {
        switch (extension)
        {
            case "2.5.29.14":
                Identifier = value.ReadOctetString();
                break;
            case "2.5.29.19":
                var basic = value.ReadSequence();
                IsAuthority = basic.HasData && basic.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean) && basic.ReadBoolean();
                break;
            case "2.5.29.15":
                var uses = value.ReadBitString(out _) is [var first, ..] ? first : 0;
                (MayIssue, MayList) = ((uses & 0x04) != 0, (uses & 0x02) != 0);
                break;
            case "2.5.29.31":
                for (var places = value.ReadSequence(); places.HasData;)
                {
                    var place = places.ReadSequence();
                    if (!place.HasData || !place.PeekTag().HasSameClassAndValue(Context(0))) continue;
                    foreach (var name in Names(place.ReadSequence(Context(0))))
                    {
                        ListPlaces.Add(Convert.ToHexString(name.Span));
                        Add(ListAddresses, name);
                    }
                }
                break;
            case "1.3.6.1.5.5.7.1.1":
                for (var ways = value.ReadSequence(); ways.HasData;)
                {
                    var way = ways.ReadSequence();
                    if (way.ReadObjectIdentifier() == "1.3.6.1.5.5.7.48.2") Add(IssuerAddresses, way.ReadEncodedValue());
                }
                break;
        }
    }

    private static void Add(List<Uri> addresses, ReadOnlyMemory<byte> name)
    {
        var tag = new Asn1Tag(TagClass.ContextSpecific, 6);
        var reader = new AsnReader(name, AsnEncodingRules.BER);
        if (reader.PeekTag() != tag || !Uri.TryCreate(reader.ReadCharacterString(UniversalTagNumber.IA5String, tag), UriKind.Absolute, out var address)) return;
        if ((address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps) && addresses.Count < MostAddresses && !addresses.Contains(address)) addresses.Add(address);
    }

    private static RSAParameters? ReadRsa(byte[] key)
    {
        const int MostModulus = 1024, MostExponent = 4; // bytes
        var both = new AsnReader(key, AsnEncodingRules.BER).ReadSequence();
        var modulus = both.ReadIntegerBytes().Span.TrimStart((byte)0);
        var exponent = both.ReadIntegerBytes().Span.TrimStart((byte)0);
        return modulus.Length is > 0 and <= MostModulus && exponent.Length is > 0 and <= MostExponent ? new() { Modulus = modulus.ToArray(), Exponent = exponent.ToArray() } : null;
    }
}

/// <summary>A list of revoked certificates (RFC 5280, 5). Who stands in it is not looked at.</summary>
internal sealed class RevokedList : Paper
{
    private HashSet<string>? _places; // for which it is, when it says so
    private bool _isForPeople, _isForIssuers, _isOdd;

    public DateTimeOffset From { get; private set; }

    public DateTimeOffset? Until { get; private set; }

    /// <summary>Nothing when it cannot be read.</summary>
    public static RevokedList? Read(ReadOnlyMemory<byte> data)
    {
        try
        {
            var made = new RevokedList();
            made.Take(data);
            return made;
        }
        catch (AsnContentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether it speaks of this certificate at this time: it is the whole list of its issuer, for certificates like this one and the place that it names, and had not run
    /// out by then. Whether it is signed has to be checked besides.
    /// </summary>
    public bool IsFor(Certified certificate, DateTimeOffset time) => !_isOdd && !(Until < time) && !(certificate.IsAuthority ? _isForPeople : _isForIssuers)
        && IsSame(Issuer, IssuerName, certificate.Issuer, certificate.IssuerName) && (_places is null || _places.Overlaps(certificate.ListPlaces));

    private void Take(ReadOnlyMemory<byte> data)
    {
        var content = Open(data);
        if (content.PeekTag() == Asn1Tag.Integer) content.ReadInteger();
        PassAlgorithm(content);
        Issuer = content.PeekEncodedValue();
        content.ReadSequence();
        From = Time(content);
        if (content.HasData && (content.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) || content.PeekTag().HasSameClassAndValue(Asn1Tag.GeneralizedTime))) Until = Time(content);
        if (content.HasData && content.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence)) content.ReadEncodedValue(); // who is revoked
        if (content.HasData) foreach (var (id, isCritical, value) in Extensions(content.ReadSequence(Context(0)))) Take(id, isCritical, value);
        content.ThrowIfNotEmpty();
    }

    private void Take(string extension, bool isCritical, ReadOnlyMemory<byte> value)
    {
        if (extension != "2.5.29.28") // what it is for
        {
            _isOdd |= extension == "2.5.29.27" || isCritical && extension is not ("2.5.29.20" or "2.5.29.35"); // only what is new, or something that nobody may pass over
            return;
        }
        for (var about = new AsnReader(value, AsnEncodingRules.BER).ReadSequence(); about.HasData;)
        {
            var tag = about.PeekTag();
            switch (tag.TagValue)
            {
                case 0:
                    _places = Names(about.ReadSequence(Context(0))).Select(name => Convert.ToHexString(name.Span)).ToHashSet(StringComparer.Ordinal);
                    break;
                case 1:
                    _isForPeople = about.ReadBoolean(tag);
                    break;
                case 2:
                    _isForIssuers = about.ReadBoolean(tag);
                    break;
                case 4: // it also has certificates of other issuers
                    about.ReadBoolean(tag);
                    break;
                case 5:
                    _isOdd |= about.ReadBoolean(tag); // for certificates of another kind
                    break;
                default:
                    about.ReadEncodedValue();
                    _isOdd = true; // only some reasons
                    break;
            }
        }
    }
}
