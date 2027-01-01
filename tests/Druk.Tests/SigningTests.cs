using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Signatures, read again by the CMS of .NET, of which Druk.Signing uses nothing. What other programs say about them is for the judges.</summary>
public class SigningTests
{
    private static readonly SignatureOptions Said = new() { Name = "Anna Example", Reason = "Zgadzam się", Location = "York (UK)", Contact = "anna@example.com", Time = new(2026, 5, 6, 7, 8, 9, TimeSpan.FromHours(2)) };

    private static Document Letter { get; } = Document(new Heading(1, "Letter"), new Paragraph("We accept the offer."), new Frame("Signed by Anna Example") { Id = "signature", Padding = 8 }) with { Title = "Letter", Language = "en" };

    private static byte[] Signed(byte[] pdf, Signer? signer = null, SignatureOptions? options = null)
    {
        var result = PdfSigner.Sign(pdf, signer ?? TestKeys.Signer(TestKeys.Rsa), options);
        return (result as SigningResult.Done ?? throw new Xunit.Sdk.XunitException($"Refused: {result}")).Bytes;
    }

    private static SigningRejection Refused(byte[] pdf, Signer? signer = null, SignatureOptions? options = null) => Assert.IsType<SigningResult.Rejected>(PdfSigner.Sign(pdf, signer ?? TestKeys.Signer(TestKeys.Rsa), options)).Reason;

    /// <summary>The signatures in a file, from the oldest, each checked against what it covers.</summary>
    private static List<SignedCms> Signatures(byte[] file)
    {
        var found = new List<SignedCms>();
        var end = 0;
        foreach (Match match in Regex.Matches(Encoding.Latin1.GetString(file), @"/ByteRange \[0 (\d+) (\d+) (\d+) *\] /Contents <([0-9A-F]+)>"))
        {
            int Number(int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
            var (before, after, rest) = (Number(1), Number(2), Number(3));
            Assert.Equal(match.Groups[4].Index - 1, before);
            Assert.Equal(match.Groups[4].Index + match.Groups[4].Length + 1, after);
            Assert.EndsWith("%%EOF\n", Encoding.Latin1.GetString(file, 0, end = after + rest));
            var signature = new SignedCms(new ContentInfo([.. file[..before], .. file[after..(after + rest)]]), detached: true);
            var bytes = Convert.FromHexString(match.Groups[4].Value);
            signature.Decode(bytes);
            Assert.All(bytes[signature.Encode().Length..], zero => Assert.Equal(0, zero));
            signature.CheckSignature(verifySignatureOnly: true);
            found.Add(signature);
        }
        Assert.Equal(file.Length, end); // the newest one covers everything
        return found;
    }

    [Fact]
    public void A_signature_comes_after_the_file_and_covers_all_of_it()
    {
        var pdf = Letter.Print().Bytes;
        var file = Signed(pdf, options: Said);
        Assert.Equal(pdf, file[..pdf.Length]);
        var signer = Assert.Single(Assert.Single(Signatures(file)).SignerInfos.Cast<SignerInfo>());
        Assert.Equal(TestKeys.Rsa.Thumbprint, signer.Certificate!.Thumbprint);
        // Of the attributes exactly these: PAdES does not allow the time among them.
        Assert.Equal(["1.2.840.113549.1.9.16.2.47", "1.2.840.113549.1.9.3", "1.2.840.113549.1.9.4"], signer.SignedAttributes.Cast<CryptographicAttributeObject>().Select(one => one.Oid.Value!).Order(StringComparer.Ordinal));
        Assert.Empty(signer.UnsignedAttributes);
        var text = Encoding.Latin1.GetString(file, pdf.Length, file.Length - pdf.Length);
        Assert.Contains("/SubFilter /ETSI.CAdES.detached /Name (Anna Example) /Reason <FEFF005A", text);
        Assert.Contains(@"/Location (York \(UK\)) /ContactInfo (anna@example.com) /M (D:20260506070809+02'00)", text);
    }

    [Fact]
    public void A_changed_byte_is_noticed()
    {
        var file = Signed(Letter.Print().Bytes);
        file[12] ^= 1;
        Assert.Throws<CryptographicException>(() => Signatures(file));
    }

    [Fact]
    public void The_same_file_key_and_options_give_the_same_bytes()
    {
        var pdf = Letter.Print().Bytes;
        Assert.Equal(Signed(pdf, options: Said), Signed([.. pdf], TestKeys.Signer(TestKeys.Rsa), Said with { }));
        Assert.DoesNotContain("/M (", Encoding.Latin1.GetString(Signed(pdf)), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_algorithm_signs()
    {
        var pdf = Letter.Print().Bytes;
        foreach (var (certificate, algorithm) in Algorithms())
        {
            var file = Signed(pdf, TestKeys.Signer(certificate, algorithm), Said);
            Assert.Equal(algorithm switch { SignatureAlgorithm.RsaSha256 or SignatureAlgorithm.RsaPssSha256 or SignatureAlgorithm.EcdsaSha256 => "2.16.840.1.101.3.4.2.1", SignatureAlgorithm.RsaSha384 or SignatureAlgorithm.RsaPssSha384 or SignatureAlgorithm.EcdsaSha384 => "2.16.840.1.101.3.4.2.2", _ => "2.16.840.1.101.3.4.2.3" },
                Assert.Single(Signatures(file)).SignerInfos[0].DigestAlgorithm.Value);
        }
        Assert.Equal(SignatureAlgorithm.EcdsaSha256, new Signer(TestKeys.P256).Algorithm);
        Assert.Equal(SignatureAlgorithm.EcdsaSha384, new Signer(TestKeys.P384).Algorithm);
        Assert.Equal(SignatureAlgorithm.EcdsaSha512, new Signer(TestKeys.P521).Algorithm);
        Assert.Equal(SignatureAlgorithm.RsaSha256, new Signer(TestKeys.Rsa).Algorithm);
    }

    internal static IEnumerable<(X509Certificate2 Certificate, SignatureAlgorithm Algorithm)> Algorithms() =>
        Enum.GetValues<SignatureAlgorithm>().Select(one => (one switch { SignatureAlgorithm.EcdsaSha256 => TestKeys.P256, SignatureAlgorithm.EcdsaSha384 => TestKeys.P384, SignatureAlgorithm.EcdsaSha512 => TestKeys.P521, _ => TestKeys.Rsa }, one));

    [Fact]
    public async Task A_key_may_be_somewhere_else()
    {
        var pdf = Letter.Print().Bytes;
        foreach (var signer in new[] { TestKeys.Remote(TestKeys.Rsa), TestKeys.Remote(TestKeys.P256), TestKeys.Remote(TestKeys.P256, DSASignatureFormat.Rfc3279DerSequence) })
            Assert.Single(Signatures(Assert.IsType<SigningResult.Done>(await PdfSigner.SignAsync(pdf, signer, Said)).Bytes));
        Assert.Equal(Signed(pdf, options: Said), Signed(pdf, TestKeys.Remote(TestKeys.Rsa), Said)); // where the key is does not show
        // A card that writes the length in two bytes where one would do.
        byte[]? own = null;
        var card = new Signer(TestKeys.P256, (hash, _) =>
        {
            own = TestKeys.P256.GetECDsaPrivateKey()!.SignHash(hash.ToArray(), DSASignatureFormat.Rfc3279DerSequence);
            return new([0x30, 0x81, .. own.AsSpan(1)]);
        });
        var kept = Assert.Single(Signatures(Signed(pdf, card))).SignerInfos[0].GetSignature();
        Assert.Equal(own, kept);
    }

    [Fact]
    public async Task What_comes_back_from_a_key_is_checked_and_its_exceptions_come_through()
    {
        var pdf = Letter.Print().Bytes;
        foreach (var wrong in new byte[][] { [], new byte[256], new byte[64], RandomNumberGenerator.GetBytes(256), [0x30, 0x80] })
            foreach (var certificate in new[] { TestKeys.Rsa, TestKeys.P256 }) Assert.Equal(SigningRejection.WrongSignature, Refused(pdf, new(certificate, (_, _) => new(wrong))));
        Assert.Equal(SigningRejection.WrongSignature, Refused(pdf, new(TestKeys.Rsa, (_, _) => new((byte[])null!))));
        // The key of somebody else.
        Assert.Equal(SigningRejection.WrongSignature, Refused(pdf, new(TestKeys.OtherRsa, (hash, _) => new(TestKeys.Rsa.GetRSAPrivateKey()!.SignHash(hash.ToArray(), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)))));
        await Assert.ThrowsAsync<TimeoutException>(async () => await PdfSigner.SignAsync(pdf, new(TestKeys.Rsa, (_, _) => throw new TimeoutException())));
        await Assert.ThrowsAsync<CryptographicException>(async () => await PdfSigner.SignAsync(pdf, new(TestKeys.Rsa, async (_, _) => { await Task.Yield(); throw new CryptographicException(); })));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await PdfSigner.SignAsync(pdf, TestKeys.Signer(TestKeys.Rsa), null, new(true)));
    }

    [Fact]
    public void A_key_that_does_not_suit_is_refused()
    {
        var pdf = Letter.Print().Bytes;
        Assert.Equal(SigningRejection.WrongKey, Refused(pdf, new(X509CertificateLoader.LoadCertificate(TestKeys.Rsa.RawData))));
        Assert.Equal(SigningRejection.WrongKey, Refused(pdf, new(TestKeys.Rsa) { Algorithm = SignatureAlgorithm.EcdsaSha256 }));
        Assert.Equal(SigningRejection.WrongKey, Refused(pdf, new(TestKeys.P256) { Algorithm = SignatureAlgorithm.RsaPssSha256 }));
        Assert.Equal(SigningRejection.WrongKey, Refused(pdf, new(TestKeys.P256) { Algorithm = (SignatureAlgorithm)77 }));
        var gone = X509CertificateLoader.LoadPkcs12(TestKeys.Rsa.Export(X509ContentType.Pkcs12), null);
        var signer = new Signer(gone);
        var follower = new Signer(TestKeys.Rsa) { Chain = [gone] };
        gone.Dispose();
        Assert.Equal(SigningRejection.WrongKey, Refused(pdf, signer));
        Assert.Equal(SigningRejection.WrongKey, Refused(pdf, follower));
    }

    [Fact]
    public void Others_can_sign_after_the_first_one()
    {
        var file = Letter.Print(new() { Standard = PdfStandard.PdfA2a }).Bytes;
        foreach (var certificate in new[] { TestKeys.Rsa, TestKeys.P256, TestKeys.OtherRsa, TestKeys.Rsa })
        {
            var before = file;
            file = Signed(file, TestKeys.Signer(certificate), Said);
            Assert.Equal(before, file[..before.Length]);
        }
        Assert.Equal([TestKeys.Rsa.Thumbprint, TestKeys.P256.Thumbprint, TestKeys.OtherRsa.Thumbprint, TestKeys.Rsa.Thumbprint], Signatures(file).Select(one => one.SignerInfos[0].Certificate!.Thumbprint));
    }

    [Fact]
    public void An_author_can_say_what_may_still_be_done()
    {
        var pdf = Letter.Print().Bytes;
        var finished = Signed(pdf, options: new() { Certify = Certification.NoChanges });
        Assert.Contains("/TransformMethod /DocMDP /TransformParams <</Type /TransformParams /P 1 ", Encoding.Latin1.GetString(finished));
        Assert.Equal(SigningRejection.NotAllowed, Refused(finished));
        Area[] places = [new(1, 100, 200, 50, 20), new(1, 200, 200, 50, 20)];
        foreach (var open in new[] { Certification.Signatures, Certification.SignaturesAndNotes })
        {
            Assert.Equal(SigningRejection.NotAllowed, Refused(Signed(pdf, options: new() { Certify = open }))); // no place was kept
            var file = Signed(pdf, options: new() { Certify = open, PlacesForOthers = places });
            Assert.Equal(SigningRejection.NotAllowed, Refused(file, options: new() { Certify = open }));
            Assert.Equal(SigningRejection.NotAllowed, Refused(file, options: new() { Area = places[0] with { Top = 201 } }));
            Assert.Equal(SigningRejection.NotAllowed, Refused(file, options: new() { PlacesForOthers = places }));
            file = Signed(Signed(file, options: new() { Area = places[1] }));
            Assert.Equal(3, Signatures(file).Count);
            Assert.Equal(SigningRejection.NotAllowed, Refused(file));
        }
        Assert.Equal(SigningRejection.NotAllowed, Refused(pdf, options: new() { Certify = Certification.NoChanges, PlacesForOthers = places }));
        Assert.Equal(SigningRejection.NotAllowed, Refused(Signed(pdf), options: new() { Certify = Certification.Signatures }));
        Assert.Equal(SigningRejection.NotAllowed, Refused(pdf, options: new() { Certify = (Certification)4 }));
    }

    [Fact]
    public void A_signature_stands_where_the_document_left_room()
    {
        var document = Letter with { Body = [.. Letter.Body, new PageBreak(new() { Width = 300, Height = 200, Margins = 20 }), new Frame("Second") { Id = "second", Width = 100 }] };
        var pdf = document.Print();
        var area = pdf.Areas["second"][0];
        Assert.Equal(2, area.Page);
        foreach (var (one, fine) in new[]
        {
            (area, true), (new(1, 0, 0, 10, 10), true), (area with { Page = 0 }, false), (area with { Page = 3 }, false), (area with { Page = int.MaxValue }, false), (area with { Left = 250 }, false), (area with { Top = -1 }, false),
            (area with { Height = 0 }, false), (area with { Width = double.NaN }, false), (area with { Height = double.PositiveInfinity }, false),
        })
        {
            if (fine) Signatures(Signed(pdf.Bytes, options: new() { Area = one }));
            else Assert.Equal(SigningRejection.WrongPlace, Refused(pdf.Bytes, options: new() { Area = one }));
        }
    }

    /// <summary>What was there already stays as it is, down to the pages, so a careful reader has nothing to ask.</summary>
    [Fact]
    public void Places_for_many_have_names_of_their_own()
    {
        var letter = Letter.Print().Bytes;
        Signed(letter); // making the keys takes a while
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var file = Signed(letter, options: new() { PlacesForOthers = [.. Enumerable.Repeat(new Area(1, 10, 10, 20, 20), 990)] });
        Assert.True(clock.Elapsed < Patience(2), clock.Elapsed.ToString());
        Assert.Equal(2, Signatures(Signed(file)).Count);
    }

    [Fact]
    public void A_signature_in_a_place_that_was_kept_changes_only_that_place()
    {
        var pdf = Letter.Print(new() { Standard = PdfStandard.PdfA2a });
        var place = pdf.Areas["signature"][0];
        var first = Signed(pdf.Bytes, options: Said with { PlacesForOthers = [place, new(1, 10, 10, 20, 20)] });
        Assert.Matches(@"/Type /ObjStm /N \d{2} ", Encoding.Latin1.GetString(first, pdf.Bytes.Length, 100));
        foreach (var area in new Area?[] { place, null })
        {
            var second = Signed(first, options: new() { Area = area });
            Assert.Contains("/Type /ObjStm /N 1 ", Encoding.Latin1.GetString(second, first.Length, 100));
            Assert.Equal(3, Signatures(Signed(second)).Count);
        }
        Assert.Contains("/Type /ObjStm /N 7 ", Encoding.Latin1.GetString(Signed(first, options: new() { Area = place with { Top = 5 } }), first.Length, 100)); // a new place all the same
        Assert.Equal(SigningRejection.WrongPlace, Refused(pdf.Bytes, options: new() { PlacesForOthers = [place with { Page = 2 }] }));
        Assert.Equal(new SignatureOptions { PlacesForOthers = [place] }, new SignatureOptions { PlacesForOthers = [place] });
    }

    [Fact]
    public void A_file_with_a_password_can_be_signed()
    {
        var pdf = Letter.Print(new() { Password = "hasło" }).Bytes;
        Assert.Equal(SigningRejection.WrongPassword, Refused(pdf));
        foreach (var wrong in new[] { "", "haslo", "\u0000", new string('a', 1000) }) Assert.Equal(SigningRejection.WrongPassword, Refused(pdf, options: new() { Password = wrong }));
        Assert.Equal(SigningRejection.WrongPassword, Refused(Letter.Print().Bytes, options: new() { Password = "a" }));
        var file = Signed(pdf, options: Said with { Password = "hasło" });
        Assert.Equal(2, Signatures(Signed(file, options: Said with { Password = "hasło" })).Count);
        foreach (var secret in new[] { "York", "Anna", "D:2026", "FEFF005A" }) Assert.DoesNotContain(secret, Encoding.Latin1.GetString(file));
        Assert.DoesNotContain("hasło", (Said with { Password = "hasło" }).ToString());
    }

    [Fact]
    public async Task A_time_stamp_is_of_the_signature()
    {
        var pdf = Letter.Print().Bytes;
        var stamped = Said with { TimeStamp = async (request, _) => { await Task.Yield(); return TestKeys.TimeStamp(request); } };
        foreach (var certificate in new[] { TestKeys.Rsa, TestKeys.P384 })
        {
            var signer = Assert.Single(Signatures(Assert.IsType<SigningResult.Done>(await PdfSigner.SignAsync(pdf, TestKeys.Signer(certificate), stamped)).Bytes)).SignerInfos[0];
            var attribute = Assert.Single(signer.UnsignedAttributes.Cast<CryptographicAttributeObject>());
            Assert.Equal("1.2.840.113549.1.9.16.2.14", attribute.Oid.Value);
            var token = new SignedCms();
            token.Decode(Assert.Single(attribute.Values.Cast<AsnEncodedData>()).RawData);
            token.CheckSignature(verifySignatureOnly: true);
            Assert.True(Rfc3161TimestampTokenInfo.TryDecode(token.ContentInfo.Content, out var info, out _));
            Assert.Equal(certificate == TestKeys.Rsa ? SHA256.HashData(signer.GetSignature()) : SHA384.HashData(signer.GetSignature()), info.GetMessageHash().ToArray());
        }
    }

    /// <summary>Some services write how long a part is only by marking its end.</summary>
    [Fact]
    public void A_time_stamp_in_looser_writing_is_put_right()
    {
        var pdf = Letter.Print().Bytes;
        byte[]? answer = null;
        var strict = Signed(pdf, options: new() { TimeStamp = (request, _) => new(answer = TestKeys.TimeStamp(request)) });
        var loose = Loose(new(answer!, AsnEncodingRules.DER));
        Assert.True(loose.Length > answer!.Length);
        Assert.Equal(strict, Signed(pdf, options: new() { TimeStamp = (_, _) => new(loose) }));
        Assert.Single(Signatures(strict));
        Assert.Single(Signatures(Signed(pdf, options: new() { TimeStamp = (request, _) => new(TestKeys.TimeStamp(request, time: "20260506070809.10Z")) }))); // strictly there is no nought at the end

        static byte[] Loose(AsnReader from)
        {
            var tag = from.PeekTag();
            var octets = tag == Asn1Tag.PrimitiveOctetString;
            if (!tag.IsConstructed && !octets) return from.ReadEncodedValue().ToArray();
            var whole = new List<byte> { octets ? (byte)0x24 : from.PeekEncodedValue().Span[0], 0x80 };
            if (octets) foreach (var part in from.ReadOctetString().Chunk(100)) whole.AddRange([4, (byte)part.Length, .. part]);
            else
            {
                var parts = new AsnReader(from.PeekContentBytes(), AsnEncodingRules.DER);
                while (parts.HasData) whole.AddRange(Loose(parts));
                from.ReadEncodedValue();
            }
            return [.. whole, 0, 0];
        }
    }

    [Fact]
    public void A_time_stamp_that_nobody_could_check_is_refused()
    {
        var pdf = Letter.Print().Bytes;
        string Said(Func<byte[], byte[]> change) => Assert.IsType<SigningResult.Rejected>(PdfSigner.Sign(pdf, TestKeys.Signer(TestKeys.Rsa), new() { TimeStamp = (request, _) => new(change(TestKeys.TimeStamp(request))) })).Message;
        Assert.Contains("without the certificate", Said(answer => Stamp(answer, certificates: false)));
        Assert.Contains("is not signed", Said(answer => Stamp(answer, signers: false)));
        Assert.Contains("status 2.", Assert.IsType<SigningResult.Rejected>(PdfSigner.Sign(pdf, TestKeys.Signer(TestKeys.Rsa), new() { TimeStamp = (_, _) => new([0x30, 0x09, 0x30, 0x07, 0x02, 0x01, 0x02, 0x30, 0x02, 0x16, 0x00]) })).Message); // its words are of a wrong kind

        // The same answer without some of what is signed data (RFC 5652, 5.1).
        static byte[] Stamp(byte[] answer, bool certificates = true, bool signers = true)
        {
            var response = new AsnReader(answer, AsnEncodingRules.DER).ReadSequence();
            var writer = new AsnWriter(AsnEncodingRules.BER);
            using (writer.PushSequence())
            {
                writer.WriteEncodedValue(response.ReadEncodedValue().Span);
                var token = response.ReadSequence();
                using (writer.PushSequence())
                {
                    writer.WriteEncodedValue(token.ReadEncodedValue().Span);
                    var zero = new Asn1Tag(TagClass.ContextSpecific, 0, true);
                    var signed = token.ReadSequence(zero).ReadSequence();
                    using (writer.PushSequence(zero))
                    using (writer.PushSequence())
                    {
                        for (var i = 0; i < 3; i++) writer.WriteEncodedValue(signed.ReadEncodedValue().Span);
                        var held = signed.ReadEncodedValue();
                        if (certificates) writer.WriteEncodedValue(held.Span);
                        if (signers) writer.WriteEncodedValue(signed.ReadEncodedValue().Span);
                        else using (writer.PushSetOf()) { }
                    }
                }
            }
            return writer.Encode();
        }
    }

    [Fact]
    public void A_wrong_time_stamp_is_refused()
    {
        var pdf = Letter.Print().Bytes;
        var random = new Random(4);
        SigningRejection Answer(Func<ReadOnlyMemory<byte>, byte[]> answer, int room = 12_000) => Refused(pdf, options: new() { TimeStamp = (request, _) => new(answer(request)), TimeStampRoom = room });
        foreach (var wrong in new Func<ReadOnlyMemory<byte>, byte[]>[] { _ => null!, _ => [], _ => "<html>"u8.ToArray(), request => request.ToArray(), request => TestKeys.TimeStamp(request, 2), request => TestKeys.TimeStamp(Other(request)) })
            Assert.Equal(SigningRejection.WrongTimeStamp, Answer(wrong));
        Assert.Equal(SigningRejection.WrongTimeStamp, Answer(request => TestKeys.TimeStamp(request), 100));
        Assert.Equal(SigningRejection.TooLarge, Answer(request => TestKeys.TimeStamp(request), -1));
        byte[]? good = null; // the signature is always the same, so one stamp will do
        for (var i = 0; i < 300; i++) // what is broken inside the stamp is not always seen here, but it never throws
            PdfSigner.Sign(pdf, TestKeys.Signer(TestKeys.Rsa), new()
            {
                TimeStamp = (request, _) =>
                {
                    var answer = (good ??= TestKeys.TimeStamp(request)).ToArray();
                    answer[random.Next(random.Next(2) == 0 ? 120 : answer.Length)] = (byte)random.Next(256);
                    return new(answer[..(random.Next(3) == 0 ? random.Next(answer.Length) : answer.Length)]);
                },
            });

        static byte[] Other(ReadOnlyMemory<byte> request)
        {
            var other = request.ToArray();
            other[^5] ^= 1;
            return other;
        }
    }

    [Fact]
    public void Too_long_a_reason_is_refused() => Assert.Equal(SigningRejection.TooLarge, Refused(Letter.Print().Bytes, options: new() { Reason = new('ą', 40_000) }));

    [Fact]
    public void Every_sample_can_be_signed()
    {
        foreach (var (_, document) in FileTests.Samples())
            foreach (var standard in FileTests.Standards(document)) Assert.Single(Signatures(Signed(document.Print(new() { Standard = standard }).Bytes, options: Said with { Area = new(1, 10, 10, 100, 40) })));
    }

    /// <summary>A file as Druk makes it, but with nothing packed, so that a damaged byte says something wrong instead of making the rest unreadable.</summary>
    private static byte[] Plain(params (int Number, string Body)[] objects)
    {
        var text = new StringBuilder("%PDF-1.7\n");
        var (heads, bodies) = (new StringBuilder(), new StringBuilder());
        foreach (var (number, body) in objects)
        {
            heads.Append(CultureInfo.InvariantCulture, $"{number} {bodies.Length} ");
            bodies.Append(body).Append('\n');
        }
        var size = objects.Max(one => one.Number) + 3;
        var holder = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"{size - 2} 0 obj\n<</Type /ObjStm /N {objects.Length} /First {heads.Length} /Length {heads.Length + bodies.Length}>>\nstream\n{heads}{bodies}\nendstream\nendobj\n");
        var table = text.Length;
        var rows = new StringBuilder();
        for (var number = 0; number < size; number++)
        {
            var index = Array.FindIndex(objects, one => one.Number == number);
            var (kind, place) = number == size - 2 ? (1, holder) : number == size - 1 ? (1, table) : index < 0 ? (0, 0) : (2, size - 2);
            rows.Append((char)kind).Append((char)(place >> 8)).Append((char)(place & 255)).Append((char)Math.Max(0, index));
        }
        text.Append(CultureInfo.InvariantCulture, $"{size - 1} 0 obj\n<</Type /XRef /Size {size} /W [1 2 1] /Root 1 0 R /Length {rows.Length}>>\nstream\n{rows}\nendstream\nendobj\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    private static readonly (int, string)[] Tagged =
    [
        (1, "<</Type /Catalog /Pages 2 0 R /StructTreeRoot 5 0 R /AcroForm 9 0 R>>"), (2, "<</Type /Pages /Count 3 /Kids [3 0 R 4 0 R]>>"), (3, "<</Type /Pages /Count 2 /Kids [10 0 R 10 0 R] /MediaBox [0 0 100 200]>>"),
        (4, "<</Type /Page /MediaBox [0 0 300 400] /Annots 11 0 R>>"), (5, "<</Type /StructTreeRoot /K 6 0 R /ParentTree 7 0 R /ParentTreeNextKey 1>>"), (6, "<</S /Document /P 5 0 R /K 8 0 R>>"), (7, "<</Nums [0 8 0 R]>>"),
        (8, "<</S /P /P 6 0 R /K 0>>"), (9, "<</Fields [12 0 R] /SigFlags 3>>"), (10, "<</Type /Page>>"), (11, "[ % a note\n <</A (\\)] >>)>> 12 0 R ]"), (12, "<</FT /Sig /T (Signature1)>>"),
    ];

    [Fact]
    public void Pages_and_lists_are_found_however_they_stand()
    {
        var pdf = Plain(Tagged);
        foreach (var page in new[] { 1, 2, 3 })
        {
            var file = Encoding.Latin1.GetString(Signed(pdf, options: new() { Area = new(page, 10, 20, 30, 40) }))[pdf.Length..];
            Assert.Single(Signatures(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(pdf) + file)));
        }
        Assert.Equal(SigningRejection.WrongPlace, Refused(pdf, options: new() { Area = new(2, 90, 20, 30, 40) }));
        Assert.Equal(SigningRejection.WrongPlace, Refused(pdf, options: new() { Area = new(4, 10, 20, 30, 40) }));
        var twice = Druk.Signing.Draft.Make(pdf, new() { Area = new(3, 10, 20, 30, 40) }, 10);
        var again = new Druk.Signing.Original(twice.Bytes, null);
        string Object(int number) => Encoding.Latin1.GetString(again.Object(number).Span);
        Assert.Equal("[ % a note\n <</A (\\)] >>)>> 12 0 R  16 0 R]", Object(11));
        Assert.Equal("<</Fields [12 0 R 16 0 R]/SigFlags 3>>", Object(9));
        Assert.Contains("/T (Signature2)", Object(16));
        Assert.Contains("/Rect [10 340 40 380]", Object(16));
        Assert.Contains("/StructParent 1", Object(16));
        Assert.Equal("<</S /Document/P 5 0 R/K [8 0 R 18 0 R]>>", Object(6));
        Assert.Equal("<</Nums [0 8 0 R 1 18 0 R]>>", Object(7));
        Assert.Contains("/ParentTreeNextKey 2", Object(5));
        Assert.Equal("<</S /Form/P 6 0 R/Pg 4 0 R/K <</Type /OBJR /Pg 4 0 R /Obj 16 0 R>>>>", Object(18));
    }

    [Fact]
    public void What_leads_in_circles_or_nowhere_is_refused()
    {
        static byte[] With(int number, string body) => Plain([.. Tagged.Select(one => one.Item1 == number ? (number, body) : one)]);
        foreach (var (number, body) in new[]
        {
            (2, "<</Type /Pages /Count 3 /Kids [2 0 R 2 0 R]>>"), (2, "<</Type /Pages /Count 2000000000 /Kids [2 0 R]>>"), (2, "<</Type /Pages /Count 3 /Kids []>>"), (2, "<</Type /Pages /Count 3 /Count 3 /Kids [3 0 R 4 0 R]>>"), (2, "[]"), (2, "<<"), (2, new string('[', 5000)), (2, "<</A" + new string('[', 50)),
            (1, "<</Type /Catalog>>"), (1, "<</Type /Catalog /Pages 99 0 R>>"), (1, "<</Type /Catalog /Pages 2 1 R>>"), (1, "<</Type /Catalog /Pages 99999999999 0 R>>"), (5, "<<>>"), (6, "5 0 R"), (7, "<</Kids []>>"), (9, "<</Fields 9 0 R>>"), (9, "()"), (11, "(((("), (11, "<4"),
        }) Assert.IsType<SigningResult.Rejected>(PdfSigner.Sign(With(number, body), TestKeys.Signer(TestKeys.Rsa), new() { Area = new(3, 10, 20, 30, 40) }));
        Assert.Equal(SigningRejection.UnknownFile, Refused(Encoding.ASCII.GetBytes("%PDF-1.4\nxref\n0 1\n0000000000 65535 f \ntrailer\n<</Size 1>>\nstartxref\n9\n%%EOF\n")));
        foreach (var nothing in new[] { "", "%PDF-", "startxref", "%PDF-1.7 startxref", "%PDF-1.7 startxref 99999999", "%PDF-1.7 startxref 0", "%PDF-1.7 startxref -5" }) Assert.Equal(SigningRejection.DamagedFile, Refused(Encoding.ASCII.GetBytes(nothing)));
        // The third of three is a list of two pages that has none.
        Assert.Equal(SigningRejection.DamagedFile, Assert.IsType<SigningResult.Rejected>(PdfSigner.Sign(Plain([.. Tagged.Select(one => one.Item1 switch { 2 => (2, "<</Type /Pages /Count 3 /Kids [10 0 R 10 0 R 3 0 R]>>"), 3 => (3, "<</Type /Pages /Count 0 /Kids []>>"), _ => one })]), TestKeys.Signer(TestKeys.Rsa), new() { Area = new(3, 10, 20, 30, 40) })).Reason);
        // Certified, though no field shows that signature.
        foreach (var method in new[] { "DocMDP", "FieldMDP" })
        {
            var certified = Plain([.. Tagged.Select(one => one.Item1 == 1 ? (1, one.Item2[..^2] + $"/Perms <</DocMDP <</Reference [<</TransformMethod /{method} /TransformParams <</P 2>>>>]>>>>>>") : one)]);
            if (method == "DocMDP") Assert.Single(Signatures(Signed(certified))); // in the place that was kept
            else Assert.Equal(SigningRejection.NotAllowed, Refused(certified));
            Assert.Equal(SigningRejection.NotAllowed, Refused(certified, options: new() { Certify = Certification.Signatures }));
        }
        var circle = Encoding.Latin1.GetString(Plain(Tagged)).Replace("/Root 1 0 R", "/Prev " + Regex.Match(Encoding.Latin1.GetString(Plain(Tagged)), @"startxref\n(\d+)").Groups[1].Value + " /Root 1 0 R");
        Assert.Equal(SigningRejection.DamagedFile, Refused(Encoding.Latin1.GetBytes(circle)));
    }

    /// <summary>Damaged files end in a signed file or a refusal, and soon.</summary>
    [Fact]
    public void Damaged_files_never_throw()
    {
        var random = new Random(8);
        byte[][] files = [Plain(Tagged), Letter.Print().Bytes, Signed(Letter.Print(new() { Standard = PdfStandard.PdfA2a }).Bytes, options: Said), Letter.Print(new() { Password = "a" }).Bytes];
        var signer = new Signer(TestKeys.Rsa, (_, _) => new([])); // so what is fine is refused only at the end, without the time that RSA takes
        var answers = new Dictionary<SigningRejection, int>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20_000; i++)
        {
            var file = (byte[])files[i % 2 == 0 ? 0 : random.Next(files.Length)].Clone();
            for (var changes = random.Next(1, 5); changes > 0; changes--)
                switch (random.Next(5))
                {
                    case 0: file[random.Next(file.Length)] = (byte)random.Next(256); break;
                    case 1: file[^random.Next(1, Math.Min(file.Length, 400))] = (byte)random.Next(256); break;
                    case 2: file = file[..random.Next(1, file.Length)]; break;
                    case 3: // digits become others
                        var digits = Enumerable.Range(0, file.Length).Where(at => file[at] is >= (byte)'0' and <= (byte)'9').ToArray();
                        if (digits.Length > 0) file[digits[random.Next(digits.Length)]] = (byte)random.Next('0', '9' + 1);
                        break;
                    default: // a piece comes twice
                        var from = random.Next(file.Length);
                        var piece = file[from..Math.Min(file.Length, from + random.Next(40))];
                        file = [.. file[..from], .. piece, .. file[from..]];
                        break;
                }
            var reason = Refused(file, signer, new() { Area = random.Next(2) == 0 ? null : new(random.Next(1, 4), 10, 10, 20, 20), Password = i % 7 == 0 ? "a" : null });
            answers[reason] = answers.GetValueOrDefault(reason) + 1;
        }
        Assert.True(answers[SigningRejection.WrongSignature] > 1000, string.Join(", ", answers)); // many are not hurt where it matters
        Assert.True(answers[SigningRejection.DamagedFile] > 1000, string.Join(", ", answers));
        Assert.True(clock.Elapsed < Patience(120), $"{clock.Elapsed}");
    }

    /// <summary>Small files that say they are large ones.</summary>
    [Fact]
    public void A_file_that_unpacks_without_end_is_refused()
    {
        var much = new byte[400_000_000 / 8];
        var packed = Druk.Pdf.Deflate.Zlib(much);
        var file = Encoding.Latin1.GetString(Plain(Tagged));
        var table = file.LastIndexOf(" 0 obj\n<</Type /XRef", StringComparison.Ordinal);
        file = file[..(file.LastIndexOf('\n', table) + 1)];
        var parts = new StringBuilder(file);
        var places = new List<int>();
        for (var i = 0; i < 8; i++)
        {
            places.Add(parts.Length);
            parts.Append(CultureInfo.InvariantCulture, $"20 0 obj\n<</Type /XRef /Size 20 /W [1 2 1] /Root 1 0 R /Filter /FlateDecode /Length {packed.Length}{(i > 0 ? $" /Prev {places[i - 1]}" : "")}>>\nstream\n{Encoding.Latin1.GetString(packed)}\nendstream\nendobj\n");
        }
        parts.Append(CultureInfo.InvariantCulture, $"startxref\n{places[^1]}\n%%EOF\n");
        Assert.Equal(SigningRejection.UnknownFile, Refused(Encoding.Latin1.GetBytes(parts.ToString())));
    }
}
