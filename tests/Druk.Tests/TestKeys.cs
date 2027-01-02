using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace Druk.Tests;

/// <summary>Certificates for tests, made anew in every run: a root, an issuer below it, and people with keys of every kind. Nobody trusts them.</summary>
internal static class TestKeys
{
    private static readonly DateTimeOffset From = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), To = From.AddYears(30);
    private static readonly RSA RootKey = RSA.Create(2048), IssuerKey = RSA.Create(2048);

    public static X509Certificate2 Root { get; } = new CertificateRequest("CN=Test Root,O=Druk Tests", RootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) { CertificateExtensions = { new X509BasicConstraintsExtension(true, false, 0, true), Uses(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign), new X509SubjectKeyIdentifierExtension(new PublicKey(RootKey), false) } }.CreateSelfSigned(From, To);

    public static X509Certificate2 Issuer { get; } = Issue(new("CN=Test Issuer,O=Druk Tests", IssuerKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) { CertificateExtensions = { new X509BasicConstraintsExtension(true, true, 0, true), Uses(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign) } }, Root, 2);

    public static X509Certificate2 Rsa { get; } = Person("Anna Example", RSA.Create(2048), 3);

    public static X509Certificate2 OtherRsa { get; } = Person("Bob Example", RSA.Create(3072), 4);

    public static X509Certificate2 P256 { get; } = Person("Cara Example", ECDsa.Create(ECCurve.NamedCurves.nistP256), 5);

    public static X509Certificate2 P384 { get; } = Person("Dan Example", ECDsa.Create(ECCurve.NamedCurves.nistP384), 6);

    public static X509Certificate2 P521 { get; } = Person("Eve Example", ECDsa.Create(ECCurve.NamedCurves.nistP521), 7);

    /// <summary>Makes time stamps.</summary>
    public static X509Certificate2 Clock { get; } = Person("Test Clock", RSA.Create(2048), 8, new X509EnhancedKeyUsageExtension([new("1.3.6.1.5.5.7.3.8")], true));

    public static Signer Signer(X509Certificate2 certificate, SignatureAlgorithm? algorithm = null) => new(certificate) { Chain = [Issuer], Algorithm = algorithm ?? new Signer(certificate).Algorithm };

    /// <summary>The same with a key that Druk cannot see, and which takes its time.</summary>
    public static Signer Remote(X509Certificate2 certificate, DSASignatureFormat format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation) => new(X509CertificateLoader.LoadCertificate(certificate.RawData), async (hash, _) =>
    {
        await Task.Yield();
        using var rsa = certificate.GetRSAPrivateKey();
        using var curve = certificate.GetECDsaPrivateKey();
        return rsa?.SignHash(hash.ToArray(), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) ?? curve!.SignHash(hash.ToArray(), format);
    }) { Chain = [Issuer] };

    private static X509KeyUsageExtension Uses(X509KeyUsageFlags flags) => new(flags, true);

    private static X509Certificate2 Person(string name, AsymmetricAlgorithm key, int number, params X509Extension[] more)
    {
        var subject = new X500DistinguishedName($"CN={name},O=Druk Tests");
        var request = key is RSA rsa ? new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) : new CertificateRequest(subject, (ECDsa)key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(Uses(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation));
        foreach (var extension in more) request.CertificateExtensions.Add(extension);
        var made = Issue(request, Issuer, number);
        return key is RSA own ? made.CopyWithPrivateKey(own) : made.CopyWithPrivateKey((ECDsa)key);
    }

    private static X509Certificate2 Issue(CertificateRequest request, X509Certificate2 issuer, int number)
    {
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(issuer, true, false));
        var name = issuer == Root ? "root" : "issuer";
        request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([$"ldap://example.com/{name}", $"http://example.com/{name}.crl"]));
        request.CertificateExtensions.Add(new X509AuthorityInformationAccessExtension(["http://example.com/ocsp"], [$"http://example.com/{name}.cer"]));
        var made = request.Create(issuer.SubjectName, X509SignatureGenerator.CreateForRSA(issuer == Root ? RootKey : IssuerKey, RSASignaturePadding.Pkcs1), From.AddDays(1), number == 2 ? To.AddDays(-1) : To.AddYears(-10), [0x00, 0x9A, (byte)number]);
        return number == 2 ? made.CopyWithPrivateKey(IssuerKey) : made;
    }

    /// <summary>The list of certificates that an issuer has revoked: none.</summary>
    public static byte[] Revoked(X509Certificate2 issuer) => new CertificateRevocationListBuilder().Build(issuer, 1, To, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    /// <summary>The same by hand, with whatever .NET would not write.</summary>
    public static byte[] Revoked(X509Certificate2 issuer, DateTimeOffset from, DateTimeOffset? until, params (string Id, bool IsCritical, byte[] Value)[] extensions)
    {
        var inner = new AsnWriter(AsnEncodingRules.DER);
        using (inner.PushSequence())
        {
            inner.WriteInteger(1);
            Sha256();
            inner.WriteEncodedValue(issuer.SubjectName.RawData);
            inner.WriteUtcTime(from);
            if (until is { } end) inner.WriteUtcTime(end);
            if (extensions.Length > 0)
            {
                using (inner.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
                using (inner.PushSequence())
                {
                    foreach (var (id, isCritical, value) in extensions)
                    {
                        using (inner.PushSequence())
                        {
                            inner.WriteObjectIdentifier(id);
                            if (isCritical) inner.WriteBoolean(true);
                            inner.WriteOctetString(value);
                        }
                    }
                }
            }
        }
        var content = inner.Encode();
        inner.Reset();
        using (inner.PushSequence())
        {
            inner.WriteEncodedValue(content);
            Sha256();
            using var key = issuer.GetRSAPrivateKey()!;
            inner.WriteBitString(key.SignData(content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
        return inner.Encode();

        void Sha256()
        {
            using (inner.PushSequence())
            {
                inner.WriteObjectIdentifier("1.2.840.113549.1.1.11");
                inner.WriteNull();
            }
        }
    }

    /// <summary>A certificate for a name and a key, signed by anybody.</summary>
    public static X509Certificate2 Certify(string name, RSA key, string issuer, RSA by, DateTimeOffset from, DateTimeOffset until, bool isAuthority = true, X509KeyUsageFlags uses = X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, string? address = null, byte number = 1)
    {
        var request = new CertificateRequest(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(isAuthority, false, 0, true));
        request.CertificateExtensions.Add(Uses(uses));
        if (address is not null) request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([address]));
        return request.Create(new X500DistinguishedName(issuer), X509SignatureGenerator.CreateForRSA(by, RSASignaturePadding.Pkcs1), from, until, [number]).CopyWithPrivateKey(key);
    }

    /// <summary>What stands at the addresses in the certificates.</summary>
    public static ValueTask<byte[]?> Fetch(Uri address, CancellationToken ct) => new(address.AbsoluteUri switch
    {
        "http://example.com/root.crl" => Revoked(Root),
        "http://example.com/issuer.crl" => Revoked(Issuer),
        "http://example.com/root.cer" => Root.RawData,
        "http://example.com/issuer.cer" => Issuer.RawData,
        _ => null,
    });

    /// <summary>A small time stamp service (RFC 3161).</summary>
    public static byte[] TimeStamp(ReadOnlyMemory<byte> request, int status = 0, string? time = null, X509Certificate2? clock = null, X509Certificate2[]? beside = null, bool isAlone = false, bool isNamed = true)
    {
        var asked = new AsnReader(request, AsnEncodingRules.DER).ReadSequence();
        asked.ReadInteger();
        var imprint = asked.ReadEncodedValue();
        var info = new AsnWriter(AsnEncodingRules.DER);
        using (info.PushSequence())
        {
            info.WriteInteger(1);
            info.WriteObjectIdentifier("1.2.3.4");
            info.WriteEncodedValue(imprint.Span);
            info.WriteInteger(77);
            if (time is null) info.WriteGeneralizedTime(new(2026, 5, 6, 7, 8, 9, TimeSpan.Zero), true);
            else info.WriteEncodedValue([0x18, (byte)time.Length, .. System.Text.Encoding.ASCII.GetBytes(time)]);
        }
        var signed = new SignedCms(new ContentInfo(new("1.2.840.113549.1.9.16.1.4"), info.Encode()));
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, clock ?? Clock, null, RSASignaturePadding.Pkcs1) { IncludeOption = isAlone ? X509IncludeOption.None : X509IncludeOption.EndCertOnly };
        if (isNamed) signer.SignedAttributes.Add(new AsnEncodedData("1.2.840.113549.1.9.16.2.47", [0x30, 0x26, 0x30, 0x24, 0x30, 0x22, 0x04, 0x20, .. SHA256.HashData((clock ?? Clock).RawData)]));
        signed.ComputeSignature(signer);
        foreach (var one in beside ?? []) signed.AddCertificate(one);
        var answer = new AsnWriter(AsnEncodingRules.DER);
        using (answer.PushSequence())
        {
            using (answer.PushSequence())
            {
                answer.WriteInteger(status);
                using (answer.PushSequence()) answer.WriteCharacterString(UniversalTagNumber.UTF8String, "as you say");
            }
            answer.WriteEncodedValue(signed.Encode());
        }
        return answer.Encode();
    }
}
