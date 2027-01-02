using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Druk.Pdf;

namespace Druk.Signing;

/// <summary>The signature itself: signed data without the data (RFC 5652) with the attributes of CAdES and PAdES (ETSI EN 319 122-1 and 319 142-1), and time stamps (RFC 3161).</summary>
internal static class Cms
{
    private const string Data = "1.2.840.113549.1.7.1", SignedData = "1.2.840.113549.1.7.2", ContentType = "1.2.840.113549.1.9.3", MessageDigest = "1.2.840.113549.1.9.4",
        SigningCertificate = "1.2.840.113549.1.9.16.2.47", SignatureTimeStamp = "1.2.840.113549.1.9.16.2.14", TimeStampInfo = "1.2.840.113549.1.9.16.1.4",
        Pss = "1.2.840.113549.1.1.10", Mask = "1.2.840.113549.1.1.8";

    private static readonly Asn1Tag Zero = new(TagClass.ContextSpecific, 0, true), One = new(TagClass.ContextSpecific, 1, true), Two = new(TagClass.ContextSpecific, 2, true);

    /// <summary>What is signed instead of the file: its hash, and which certificate belongs to the signature, so that nobody can put another one in its place.</summary>
    public static byte[] Attributes(byte[] digest, X509Certificate2 certificate)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSetOf())
        {
            using (Attribute(writer, ContentType)) writer.WriteObjectIdentifier(Data);
            using (Attribute(writer, MessageDigest)) writer.WriteOctetString(digest);
            using (Attribute(writer, SigningCertificate))
            using (writer.PushSequence())
            using (writer.PushSequence())
            using (writer.PushSequence()) writer.WriteOctetString(SHA256.HashData(certificate.RawData)); // SHA-256 is what it is when nothing is said
        }
        return writer.Encode();
    }

    /// <param name="signer">Who signs.</param>
    /// <param name="attributes">What <see cref="Attributes"/> made.</param>
    /// <param name="signature">The signature of the attributes.</param>
    /// <param name="stamp">A time stamp of the signature, or nothing.</param>
    public static byte[] Write(Signer signer, byte[] attributes, byte[] signature, ReadOnlyMemory<byte>? stamp)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(SignedData);
            using (writer.PushSequence(Zero))
            using (writer.PushSequence())
            {
                writer.WriteInteger(1);
                using (writer.PushSetOf()) Digest(writer, signer.Hash, false);
                using (writer.PushSequence()) writer.WriteObjectIdentifier(Data);
                using (writer.PushSetOf(Zero))
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var certificate in signer.Chain.Prepend(signer.Certificate)) if (certificate is not null && seen.Add(Convert.ToHexString(certificate.RawDataMemory.Span))) writer.WriteEncodedValue(certificate.RawDataMemory.Span);
                }
                using (writer.PushSetOf())
                using (writer.PushSequence())
                {
                    writer.WriteInteger(1);
                    using (writer.PushSequence())
                    {
                        writer.WriteEncodedValue(signer.Certificate.IssuerName.RawData);
                        writer.WriteEncodedValue(Serial(signer.Certificate).Span);
                    }
                    Digest(writer, signer.Hash, false);
                    byte[] marked = [0xA0, .. attributes.AsSpan(1)]; // the same set, which has another tag here than when it is signed
                    writer.WriteEncodedValue(marked);
                    Algorithm(writer, signer);
                    writer.WriteOctetString(signature);
                    if (stamp is { } token)
                        using (writer.PushSetOf(One))
                        using (Attribute(writer, SignatureTimeStamp)) writer.WriteEncodedValue(token.Span);
                }
            }
        }
        return writer.Encode();
    }

    /// <summary>The number of a certificate exactly as it stands there, because readers compare the bytes.</summary>
    private static ReadOnlyMemory<byte> Serial(X509Certificate2 certificate)
    {
        try
        {
            var body = new AsnReader(certificate.RawDataMemory, AsnEncodingRules.BER).ReadSequence().ReadSequence();
            if (body.PeekTag().HasSameClassAndValue(Zero)) body.ReadEncodedValue(); // the version
            return body.ReadEncodedValue();
        }
        catch (AsnContentException)
        {
            throw new NotSignedException(SigningRejection.WrongKey, "The certificate is damaged.");
        }
    }

    private static AttributeScope Attribute(AsnWriter writer, string name) => new(writer, name);

    /// <summary>A name and a set of one value.</summary>
    private readonly struct AttributeScope : IDisposable
    {
        private readonly AsnWriter _writer;

        public AttributeScope(AsnWriter writer, string name)
        {
            _writer = writer;
            writer.PushSequence();
            writer.WriteObjectIdentifier(name);
            writer.PushSetOf();
        }

        public void Dispose()
        {
            _writer.PopSetOf();
            _writer.PopSequence();
        }
    }

    private static void Digest(AsnWriter writer, HashAlgorithmName hash, bool filled)
    {
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(Name(hash));
            if (filled) writer.WriteNull();
        }
    }

    private static string Name(HashAlgorithmName hash) => "2.16.840.1.101.3.4.2." + (hash == HashAlgorithmName.SHA256 ? 1 : hash == HashAlgorithmName.SHA384 ? 2 : 3);

    private static void Algorithm(AsnWriter writer, Signer signer)
    {
        using (writer.PushSequence())
        {
            if (!signer.IsPss)
            {
                writer.WriteObjectIdentifier(signer.Algorithm switch
                {
                    SignatureAlgorithm.RsaSha256 => "1.2.840.113549.1.1.11",
                    SignatureAlgorithm.RsaSha384 => "1.2.840.113549.1.1.12",
                    SignatureAlgorithm.RsaSha512 => "1.2.840.113549.1.1.13",
                    SignatureAlgorithm.EcdsaSha256 => "1.2.840.10045.4.3.2",
                    SignatureAlgorithm.EcdsaSha384 => "1.2.840.10045.4.3.3",
                    _ => "1.2.840.10045.4.3.4",
                });
                if (signer.IsRsa) writer.WriteNull();
                return;
            }
            writer.WriteObjectIdentifier(Pss); // RFC 4055
            using (writer.PushSequence())
            {
                using (writer.PushSequence(Zero)) Digest(writer, signer.Hash, true);
                using (writer.PushSequence(One))
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier(Mask);
                    Digest(writer, signer.Hash, true);
                }
                using (writer.PushSequence(Two)) writer.WriteInteger(signer.Hash == HashAlgorithmName.SHA256 ? 32 : signer.Hash == HashAlgorithmName.SHA384 ? 48 : 64);
            }
        }
    }

    /// <summary>Asks for a time stamp of a hash, with the certificate of who makes it. There is no random number in it: the hash of a signature is asked about once.</summary>
    public static byte[] TimeStampRequest(byte[] digest, HashAlgorithmName hash)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(1);
            using (writer.PushSequence())
            {
                Digest(writer, hash, true);
                writer.WriteOctetString(digest);
            }
            writer.WriteBoolean(true);
        }
        return writer.Encode();
    }

    /// <summary>The time stamp in an answer, once it is clear that it is one and speaks of this hash. Who made it is for the readers of the file to judge.</summary>
    public static ReadOnlyMemory<byte> TimeStamp(byte[]? answer, byte[] digest, HashAlgorithmName hash)
    {
        if (answer is null) throw Wrong("The time stamp service gave no answer.");
        try
        {
            var response = new AsnReader(Definite(new(answer, AsnEncodingRules.BER), 0), AsnEncodingRules.BER).ReadSequence();
            var status = response.ReadSequence();
            var granted = status.ReadInteger();
            if (granted != 0 && granted != 1)
            {
                var said = status.HasData && status.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence) ? status.ReadSequence() : null;
                throw Wrong($"The time stamp service refused with status {granted}{(said is { HasData: true } && Text(said) is { } words ? ": " + words : "")}.");
            }
            if (!response.HasData) throw Wrong("The answer of the time stamp service holds no time stamp.");
            var token = response.PeekEncodedValue();
            var content = response.ReadSequence();
            if (content.ReadObjectIdentifier() != SignedData) throw Wrong("What the time stamp service sent is not signed.");
            var signed = content.ReadSequence(Zero).ReadSequence();
            signed.ReadInteger();
            signed.ReadSetOf(true);
            var inner = signed.ReadSequence();
            if (inner.ReadObjectIdentifier() != TimeStampInfo) throw Wrong("What the time stamp service sent is something else than a time stamp.");
            if (!signed.HasData || !signed.PeekTag().HasSameClassAndValue(Zero)) throw Wrong("The time stamp comes without the certificate of who made it, so nobody could check it.");
            signed.ReadEncodedValue();
            if (signed.HasData && signed.PeekTag().HasSameClassAndValue(One)) signed.ReadEncodedValue(); // what was withdrawn
            if (!signed.ReadSetOf(true).HasData) throw Wrong("What the time stamp service sent is not signed.");
            var info = new AsnReader(inner.ReadSequence(Zero).ReadOctetString(), AsnEncodingRules.BER).ReadSequence(); // it should be DER, and some services end a fraction of a second with a nought
            if (info.ReadInteger() != 1) throw Wrong("The time stamp is of a kind that is not known here.");
            info.ReadObjectIdentifier();
            var imprint = info.ReadSequence();
            if (imprint.ReadSequence().ReadObjectIdentifier() != Name(hash) || !imprint.ReadOctetString().AsSpan().SequenceEqual(digest)) throw Wrong("The time stamp is for something else than this signature.");
            info.ReadInteger(); // its number
            info.ReadGeneralizedTime();
            return Proofs.Problem(token) is { } problem ? throw Wrong(problem) : token;
        }
        catch (AsnContentException)
        {
            throw Wrong("The answer of the time stamp service is not one (RFC 3161). An address that is wrong or wants a password often answers with a web page.");
        }

        static NotSignedException Wrong(string message) => new(SigningRejection.WrongTimeStamp, message);

        static string? Text(AsnReader said)
        {
            try
            {
                return said.ReadCharacterString(UniversalTagNumber.UTF8String);
            }
            catch (AsnContentException)
            {
                return null; // the number of the status is worth more than nothing
            }
        }
    }

    /// <summary>
    /// The same value with a length in front of each part. Some services leave out how long the parts are and mark their ends (X.690, 8.1.3.6), which has no place in
    /// a signature. What is signed inside keeps its bytes.
    /// </summary>
    private static byte[] Definite(AsnReader from, int depth)
    {
        const int Deepest = 40;
        if (depth > Deepest) throw new AsnContentException();
        var tag = from.PeekTag();
        if (!tag.IsConstructed) return from.ReadEncodedValue().ToArray();
        var content = new ByteWriter();
        if (tag == new Asn1Tag(UniversalTagNumber.OctetString, true))
        {
            tag = Asn1Tag.PrimitiveOctetString;
            content.Bytes(from.ReadOctetString());
        }
        else
        {
            var parts = new AsnReader(from.PeekContentBytes(), AsnEncodingRules.BER);
            while (parts.HasData) content.Bytes(Definite(parts, depth + 1));
            from.ReadEncodedValue();
        }
        var head = new byte[tag.CalculateEncodedSize()];
        tag.Encode(head);
        var whole = new ByteWriter(content.Length + 12).Bytes(head);
        if (content.Length < 128) whole.Byte((byte)content.Length);
        else
        {
            var bytes = content.Length < 1 << 8 ? 1 : content.Length < 1 << 16 ? 2 : content.Length < 1 << 24 ? 3 : 4;
            whole.Byte((byte)(0x80 | bytes));
            while (bytes-- > 0) whole.Byte((byte)(content.Length >> 8 * bytes));
        }
        return whole.Bytes(content.Written).ToArray();
    }
}
