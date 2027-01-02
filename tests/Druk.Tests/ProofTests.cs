using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>What is kept beside signatures for the time when nobody answers for their certificates any more.</summary>
public class ProofTests
{
    private static byte[] Letter(string? password = null, PdfStandard standard = PdfStandard.Pdf17) => Document(new Heading(1, "Letter"), new Paragraph("We accept the offer.")) is var letter
        ? (letter with { Title = "Letter", Language = "en" }).Print(new() { Password = password, Standard = standard }).Bytes : [];

    private static ValueTask<byte[]> Stamp(ReadOnlyMemory<byte> request, CancellationToken ct) => new(TestKeys.TimeStamp(request));

    private static byte[] Signed(Signer? signer = null, SignatureOptions? options = null, byte[]? pdf = null) => Assert.IsType<SigningResult.Done>(PdfSigner.Sign(pdf ?? Letter(), signer ?? TestKeys.Signer(TestKeys.Rsa), options ?? new() { TimeStamp = Stamp })).Bytes;

    private static async Task<byte[]> Kept(byte[] file, ProofOptions? options = null) => await PdfSigner.AddProofsAsync(file, TestKeys.Fetch, options) switch { SigningResult.Done done => done.Bytes, var other => throw new Xunit.Sdk.XunitException($"Refused: {other}") };

    private static async Task<string> Refused(byte[] file, Func<Uri, CancellationToken, ValueTask<byte[]?>> fetch, ProofOptions? options = null, SigningRejection reason = SigningRejection.MissingProof)
    {
        var refused = Assert.IsType<SigningResult.Rejected>(await PdfSigner.AddProofsAsync(file, fetch, options));
        Assert.Equal(reason, refused.Reason);
        return refused.Message;
    }

    /// <summary>The certificates and lists in a file that has no password, where they stand as streams without a type.</summary>
    private static List<string> Streams(byte[] file)
    {
        var found = new List<string>();
        foreach (Match match in Regex.Matches(Encoding.Latin1.GetString(file), @"obj\n<<( /Filter /FlateDecode)? /Length (\d+)>>\nstream\n"))
        {
            var data = file.AsSpan(match.Index + match.Length, int.Parse(match.Groups[2].Value)).ToArray();
            if (match.Groups[1].Success)
            {
                using var plain = new MemoryStream();
                using (var unpacked = new System.IO.Compression.ZLibStream(new MemoryStream(data), System.IO.Compression.CompressionMode.Decompress)) unpacked.CopyTo(plain);
                data = plain.ToArray();
            }
            found.Add(Convert.ToHexString(data));
        }
        return found;
    }

    [Fact]
    public async Task Certificates_and_lists_stand_beside_the_signature()
    {
        var file = Signed();
        var kept = await Kept(file);
        Assert.Equal(file, kept[..file.Length]);
        var streams = Streams(kept[file.Length..]);
        foreach (var certificate in new[] { TestKeys.Rsa, TestKeys.Issuer, TestKeys.Root, TestKeys.Clock }) Assert.Single(streams, Convert.ToHexString(certificate.RawData));
        Assert.Equal(6, streams.Count); // and two lists
        Assert.DoesNotContain("/ByteRange", Encoding.Latin1.GetString(kept[file.Length..]));
    }

    [Fact]
    public async Task What_is_there_is_not_added_again()
    {
        var lists = new Dictionary<string, byte[]?>();
        async ValueTask<byte[]?> Same(Uri address, CancellationToken ct) => lists.TryGetValue(address.AbsoluteUri, out var known) ? known : lists[address.AbsoluteUri] = await TestKeys.Fetch(address, ct);
        var once = Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(Signed(), Same)).Bytes;
        Assert.Equal(once, Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(once, Same)).Bytes);
        // Nobody is asked about a signature again once there is a list that was made after it.
        Assert.Equal(once, await Kept(once));
    }

    private static readonly DateTimeOffset Stamped = new(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);

    private static Task<SigningResult> WithList(byte[] file, byte[]? list, ProofOptions? options = null) => PdfSigner.AddProofsAsync(file, (address, ct) => address.AbsolutePath == "/issuer.crl" ? new(list) : TestKeys.Fetch(address, ct), options).AsTask();

    [Fact]
    public async Task A_list_from_before_the_signature_is_followed_by_a_newer_one_or_stays()
    {
        var file = Signed();
        var once = Assert.IsType<SigningResult.Done>(await WithList(file, TestKeys.Revoked(TestKeys.Issuer, Stamped.AddDays(-1), Stamped.AddDays(30)))).Bytes;
        Assert.Equal(once, Assert.IsType<SigningResult.Done>(await WithList(once, null)).Bytes);
        var twice = Assert.IsType<SigningResult.Done>(await WithList(once, TestKeys.Revoked(TestKeys.Issuer, Stamped.AddDays(1), Stamped.AddDays(30)))).Bytes;
        Assert.Single(Streams(twice[once.Length..]));
    }

    [Fact]
    public async Task A_file_can_be_renewed_when_who_has_issued_its_certificates_is_gone()
    {
        var file = await Kept(Signed(), new() { TimeStamp = Stamp });
        var again = Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(file, (_, _) => new((byte[]?)null), new() { TimeStamp = Stamp })).Bytes;
        Assert.Equal(2, Regex.Count(Encoding.Latin1.GetString(again), "/Type /DocTimeStamp "));
    }

    private const string Point = "2.5.29.28";

    /// <summary>What a list says about what it is for (RFC 5280, 5.2.5), by hand.</summary>
    private static byte[] For(string address) => [0x30, (byte)(address.Length + 6), 0xA0, (byte)(address.Length + 4), 0xA0, (byte)(address.Length + 2), 0x86, (byte)address.Length, .. Encoding.ASCII.GetBytes(address)];

    [Fact]
    public async Task A_list_for_something_else_is_no_proof()
    {
        var file = Signed();
        var (from, until) = (Stamped.AddDays(1), Stamped.AddDays(30));
        foreach (var (what, extension) in new[]
        {
            ("issuers", (Point, true, new byte[] { 0x30, 3, 0x82, 1, 0xFF })),
            ("other things", (Point, true, [0x30, 3, 0x85, 1, 0xFF])),
            ("some reasons", (Point, true, [0x30, 4, 0x83, 2, 1, 0x40])),
            ("another place", (Point, true, For("http://example.com/shard77.crl"))),
            ("something new", ("1.2.3.4", true, [5, 0])),
            ("what is new", ("2.5.29.27", true, [2, 1, 1])),
        })
        {
            var result = await WithList(file, TestKeys.Revoked(TestKeys.Issuer, from, until, extension));
            Assert.True(result is SigningResult.Rejected { Reason: SigningRejection.MissingProof }, $"{what}: {result}");
        }
        foreach (var (what, extension) in new[]
        {
            ("people", (Point, true, new byte[] { 0x30, 3, 0x81, 1, 0xFF })),
            ("this place", (Point, true, For("http://example.com/issuer.crl"))),
            ("also others", (Point, true, [0x30, 3, 0x84, 1, 0xFF])),
            ("a remark", ("1.2.3.4", false, [5, 0])),
        })
        {
            var result = await WithList(file, TestKeys.Revoked(TestKeys.Issuer, from, until, extension));
            Assert.True(result is SigningResult.Done, $"{what}: {result}");
        }
        // One that had run out before the signature, and a certificate, which begins like a list.
        Assert.IsType<SigningResult.Rejected>(await WithList(file, TestKeys.Revoked(TestKeys.Issuer, Stamped.AddDays(-9), Stamped.AddDays(-1))));
        Assert.IsType<SigningResult.Rejected>(await WithList(file, TestKeys.Issuer.RawData));
    }

    [Fact]
    public async Task What_stands_after_a_list_does_not_get_into_the_file()
    {
        var list = TestKeys.Revoked(TestKeys.Issuer);
        var file = Signed();
        var kept = Assert.IsType<SigningResult.Done>(await WithList(file, [.. list, .. "<html>"u8])).Bytes;
        Assert.Contains(Convert.ToHexString(list), Streams(kept[file.Length..]));
    }

    [Fact]
    public async Task Of_several_certificates_of_an_issuer_the_right_one_is_taken()
    {
        using RSA root = RSA.Create(2048), other = RSA.Create(2048), person = RSA.Create(2048);
        var (now, later) = (Stamped.AddYears(-1), Stamped.AddYears(5));
        using var signer = TestKeys.Certify("CN=Person", person, "CN=R", root, now, later, false, X509KeyUsageFlags.NonRepudiation, "http://example.com/r.crl");
        using var self = TestKeys.Certify("CN=R", root, "CN=R", root, now, later);
        var list = TestKeys.Revoked(self, Stamped.AddDays(1), Stamped.AddDays(30));
        ValueTask<byte[]?> Fetch(Uri address, CancellationToken ct) => address.AbsolutePath == "/r.crl" ? new(list) : TestKeys.Fetch(address, ct);
        var file = Signed(new Signer(signer));
        for (byte i = 0; i < 12; i++) // their hashes are others every time, and no order of them may matter
        {
            using var crossed = TestKeys.Certify("CN=R", root, "CN=Gone", other, now, later, number: (byte)(2 * i + 2));
            using var old = TestKeys.Certify("CN=R", root, "CN=R", root, now.AddYears(-9), now.AddYears(-8), number: (byte)(2 * i + 3));
            var done = Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(file, Fetch, new() { Certificates = [crossed, old], Trusted = [self] }));
            var streams = Streams(done.Bytes[file.Length..]);
            Assert.Contains(Convert.ToHexString(self.RawData), streams);
            Assert.DoesNotContain(Convert.ToHexString(old.RawData), streams);
            Assert.DoesNotContain(Convert.ToHexString(crossed.RawData), streams);
        }
        // Two who have issued each other lead to no root, and not everybody may issue.
        using var one = TestKeys.Certify("CN=R", root, "CN=X", other, now, later, address: "http://example.com/x.crl");
        using var two = TestKeys.Certify("CN=X", other, "CN=R", root, now, later, address: "http://example.com/r.crl");
        var lists = TestKeys.Revoked(two, Stamped.AddDays(1), Stamped.AddDays(30));
        Assert.Contains("no root", await Refused(file, (address, ct) => address.AbsolutePath == "/x.crl" ? new(lists) : Fetch(address, ct), new() { Certificates = [one, two] }));
        using var nobody = TestKeys.Certify("CN=R", root, "CN=R", root, now, later, false, X509KeyUsageFlags.DigitalSignature);
        await Refused(file, Fetch, new() { Certificates = [nobody] });
        using var half = TestKeys.Certify("CN=R", root, "CN=R", root, now, later, uses: X509KeyUsageFlags.KeyCertSign);
        await Refused(file, Fetch, new() { Certificates = [half] });
        await Kept(file, half);
        using var early = TestKeys.Certify("CN=R", root, "CN=X", other, now.AddYears(-9), now.AddYears(-8), address: "http://example.com/x.crl");
        await Refused(file, Fetch, new() { Certificates = [early] });

        async Task Kept(byte[] pdf, X509Certificate2 trusted) => Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(pdf, Fetch, new() { Trusted = [trusted] }));
    }

    [Fact]
    public async Task An_issuer_may_have_a_key_on_a_curve()
    {
        using var root = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var person = RSA.Create(2048);
        var (from, until) = (Stamped.AddYears(-1), Stamped.AddYears(5));
        var request = new CertificateRequest("CN=Curve", root, HashAlgorithmName.SHA384);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var issuer = request.CreateSelfSigned(from, until);
        request = new("CN=Person", person, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension(["http://example.com/curve.crl"]));
        var generator = X509SignatureGenerator.CreateForECDsa(root);
        using var signer = request.Create(issuer.SubjectName, generator, from, until, [1]).CopyWithPrivateKey(person);
        var list = new CertificateRevocationListBuilder().Build(issuer.SubjectName, generator, 1, until, HashAlgorithmName.SHA384, X509AuthorityKeyIdentifierExtension.CreateFromSubjectKeyIdentifier([1, 2, 3]));
        var result = await PdfSigner.AddProofsAsync(Signed(new Signer(signer)), (address, ct) => address.AbsolutePath == "/curve.crl" ? new(list) : TestKeys.Fetch(address, ct), new() { Certificates = [issuer] });
        Assert.True(result is SigningResult.Done, $"{result}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_false_certificate_beside_a_signature_is_not_taken_for_the_one_that_signed(bool isNamed)
    {
        // The set of certificates is not signed, so anybody can add one with the same issuer and number.
        using var key = RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(TestKeys.Clock.SubjectName, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var wrong = request.Create(TestKeys.Issuer.SubjectName, X509SignatureGenerator.CreateForRSA(key, RSASignaturePadding.Pkcs1), Stamped.AddYears(-1), Stamped.AddYears(1), TestKeys.Clock.SerialNumberBytes.Span);
        ValueTask<byte[]> Both(ReadOnlyMemory<byte> ask, CancellationToken ct) => new(TestKeys.TimeStamp(ask, beside: [wrong], isNamed: isNamed));
        var result = PdfSigner.Sign(Letter(), TestKeys.Signer(TestKeys.Rsa), new() { TimeStamp = Both });
        if (result is SigningResult.Done done)
        {
            var streams = Streams((await Kept(done.Bytes))[done.Bytes.Length..]);
            Assert.DoesNotContain(Convert.ToHexString(wrong.RawData), streams);
            Assert.Contains(Convert.ToHexString(TestKeys.Clock.RawData), streams);
        }
        else Assert.Fail($"{result}");
    }

    [Fact]
    public async Task A_time_stamp_that_nobody_could_check_is_refused()
    {
        var file = Signed();
        ValueTask<byte[]> Alone(ReadOnlyMemory<byte> ask, CancellationToken ct) => new(TestKeys.TimeStamp(ask, isAlone: true, beside: [TestKeys.Issuer]));
        ValueTask<byte[]> Broken(ReadOnlyMemory<byte> ask, CancellationToken ct)
        {
            var answer = TestKeys.TimeStamp(ask);
            answer[^1] ^= 1;
            return new(answer);
        }
        Assert.Contains("without the certificate", await Refused(file, TestKeys.Fetch, new() { TimeStamp = Alone }, SigningRejection.WrongTimeStamp));
        Assert.Contains("not signed by", await Refused(file, TestKeys.Fetch, new() { TimeStamp = Broken }, SigningRejection.WrongTimeStamp));
        Assert.IsType<SigningResult.Rejected>(await PdfSigner.SignAsync(Letter(), TestKeys.Signer(TestKeys.Rsa), new() { TimeStamp = Broken }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Every_byte_of_an_answer_may_be_wrong()
    {
        var file = Signed(new Signer(TestKeys.Rsa));
        var lists = new Dictionary<string, byte[]?> { ["/issuer.crl"] = TestKeys.Revoked(TestKeys.Issuer), ["/root.crl"] = TestKeys.Revoked(TestKeys.Root), ["/root.cer"] = TestKeys.Root.RawData };
        var answer = TestKeys.Issuer.RawData;
        for (var i = 0; i < answer.Length; i++)
        {
            var broken = answer.ToArray();
            broken[i] ^= (byte)(1 << i % 8);
            Assert.IsType<SigningResult.Rejected>(await PdfSigner.AddProofsAsync(file, (address, _) => new(address.AbsolutePath == "/issuer.cer" ? broken : lists.GetValueOrDefault(address.AbsolutePath))));
        }
    }

    [Fact]
    public async Task Keys_that_take_long_are_not_tried()
    {
        // 190 issuers of one name, with keys as no issuer has them.
        var file = Signed(new Signer(TestKeys.Rsa));
        using var key = RSA.Create(2048);
        var odd = new List<X509Certificate2>();
        for (var i = 0; i < 190; i++)
        {
            var modulus = new byte[8192];
            Array.Fill(modulus, (byte)0xFF);
            modulus[100] = (byte)i;
            var request = new CertificateRequest(TestKeys.Issuer.SubjectName, PublicKey.CreateFromSubjectPublicKeyInfo(Spki(modulus), out _), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            odd.Add(request.Create(TestKeys.Root.SubjectName, X509SignatureGenerator.CreateForRSA(key, RSASignaturePadding.Pkcs1), Stamped.AddYears(-1), Stamped.AddYears(5), [1, (byte)i]));
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Kept(file, new() { Certificates = odd });
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, Patience(5));

        static byte[] Spki(byte[] number)
        {
            var writer = new System.Formats.Asn1.AsnWriter(System.Formats.Asn1.AsnEncodingRules.DER);
            using (writer.PushSequence())
            {
                writer.WriteIntegerUnsigned(number);
                writer.WriteIntegerUnsigned(number.AsSpan(0, 8000));
            }
            var inner = writer.Encode();
            writer.Reset();
            using (writer.PushSequence())
            {
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier("1.2.840.113549.1.1.1");
                    writer.WriteNull();
                }
                writer.WriteBitString(inner);
            }
            return writer.Encode();
        }
    }

    [Fact]
    public async Task Settings_that_hold_nothing_are_refused()
    {
        var file = Signed();
        await Refused(file, TestKeys.Fetch, new() { Trusted = [null!] });
        await Refused(file, TestKeys.Fetch, new() { Certificates = [null!] });
        var gone = X509CertificateLoader.LoadCertificate(TestKeys.Root.RawData);
        gone.Dispose();
        await Refused(file, TestKeys.Fetch, new() { Trusted = [gone] });
    }

    [Theory]
    [InlineData(null, PdfStandard.Pdf17)]
    [InlineData(null, PdfStandard.PdfA2a)]
    [InlineData("zażółć", PdfStandard.Pdf17)]
    public async Task A_time_stamp_covers_all_of_it_and_can_be_renewed(string? password, PdfStandard standard)
    {
        var file = Signed(options: new() { TimeStamp = Stamp, Password = password, Certify = Certification.NoChanges }, pdf: Letter(password, standard));
        for (var i = 1; i < 4; i++)
        {
            var before = file;
            file = await Kept(file, new() { TimeStamp = Stamp, Password = password });
            Assert.Equal(before, file[..before.Length]);
            var text = Encoding.Latin1.GetString(file);
            Assert.Equal(i, Regex.Count(text, "/Type /DocTimeStamp "));
            var last = Regex.Matches(text, @"/ByteRange \[0 (\d+) (\d+) (\d+) *\] /Contents <([0-9A-F]+)>")[^1];
            int Number(int group) => int.Parse(last.Groups[group].Value);
            Assert.Equal(file.Length, Number(2) + Number(3));
            var token = new SignedCms();
            token.Decode(Convert.FromHexString(last.Groups[4].Value));
            token.CheckSignature(verifySignatureOnly: true);
            Assert.Contains(Convert.ToHexString(SHA256.HashData([.. file[..Number(1)], .. file[Number(2)..]])), Convert.ToHexString(token.ContentInfo.Content));
        }
    }

    [Fact]
    public async Task A_place_kept_for_somebody_is_not_taken_by_the_time_stamp()
    {
        var place = new Area(1, 30, 30, 120, 40);
        var file = await Kept(Signed(options: new() { TimeStamp = Stamp, Certify = Certification.Signatures, PlacesForOthers = [place] }), new() { TimeStamp = Stamp });
        Assert.IsType<SigningResult.Done>(PdfSigner.Sign(file, TestKeys.Signer(TestKeys.P256), new() { Area = place }));
    }

    [Fact]
    public async Task Certificates_are_found_where_others_say_they_are()
    {
        var alone = Signed(new Signer(TestKeys.Rsa)); // without its issuer
        Assert.Equal(6, Streams((await Kept(alone))[alone.Length..]).Count);
        // As text, and as a signature that signs nothing.
        var several = new SignedCms(new ContentInfo([1]));
        several.ComputeSignature(new CmsSigner(SubjectIdentifierType.NoSignature) { IncludeOption = X509IncludeOption.None });
        several.AddCertificate(TestKeys.Root);
        several.AddCertificate(TestKeys.Issuer);
        foreach (var answer in new[] { Encoding.ASCII.GetBytes(TestKeys.Issuer.ExportCertificatePem()), several.Encode() })
        {
            var result = await PdfSigner.AddProofsAsync(alone, (address, ct) => address.AbsolutePath == "/issuer.cer" ? new(answer) : TestKeys.Fetch(address, ct));
            Assert.True(result is SigningResult.Done, $"{result}");
            Assert.Equal(6, Streams(((SigningResult.Done)result).Bytes[alone.Length..]).Count);
        }
    }

    [Fact]
    public async Task Nothing_is_fetched_about_certificates_that_are_trusted()
    {
        var asked = new List<string>();
        var file = Signed(new Signer(TestKeys.Rsa));
        var kept = Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(file, (address, ct) =>
        {
            asked.Add(address.AbsoluteUri);
            return TestKeys.Fetch(address, ct);
        }, new() { Trusted = [TestKeys.Issuer] }));
        Assert.Equal(["http://example.com/issuer.crl"], asked); // once, though two certificates need it
        Assert.Equal(4, Streams(kept.Bytes[file.Length..]).Count);
    }

    [Fact]
    public async Task What_is_missing_is_named()
    {
        var file = Signed(new Signer(TestKeys.Rsa));
        Assert.Contains("Anna Example", await Refused(file, (_, _) => new((byte[]?)null)));
        Assert.Contains("issuer.crl", await Refused(file, (_, _) => new((byte[]?)null), new() { Certificates = [TestKeys.Issuer, TestKeys.Root] }));
        Assert.Contains("no signature", await Refused(Letter(), TestKeys.Fetch));
        // The list of somebody else, one that was changed, a page of the web, and nothing at all.
        var changed = TestKeys.Revoked(TestKeys.Issuer);
        changed[^1] ^= 1;
        foreach (var answer in new[] { TestKeys.Revoked(TestKeys.Root), changed, "<html>"u8.ToArray(), "-----BEGIN X509 CRL-----"u8.ToArray(), [] })
            Assert.Contains("has no list", await Refused(file, (address, ct) => address.AbsolutePath == "/issuer.crl" ? new(answer) : TestKeys.Fetch(address, ct)));
    }

    [Fact]
    public async Task Wrong_settings_and_answers_are_refused()
    {
        var file = Signed();
        await Refused(file, TestKeys.Fetch, new() { TimeStamp = Stamp, TimeStampRoom = 100 }, SigningRejection.WrongTimeStamp);
        await Refused(file, TestKeys.Fetch, new() { TimeStamp = Stamp, TimeStampRoom = -1 }, SigningRejection.TooLarge);
        await Refused(file, TestKeys.Fetch, new() { TimeStamp = (_, _) => new("<html>"u8.ToArray()) }, SigningRejection.WrongTimeStamp);
        await Refused(file, TestKeys.Fetch, new() { Password = "x" }, SigningRejection.WrongPassword);
        await Refused(file, (_, _) => new(new byte[129 << 20]), null, SigningRejection.TooLarge);
        await Assert.ThrowsAsync<TimeoutException>(async () => await PdfSigner.AddProofsAsync(file, (_, _) => throw new TimeoutException()));
        Assert.DoesNotContain("secret", new ProofOptions { Password = "secret" }.ToString());
    }

    [Fact]
    public async Task Damaged_files_and_answers_never_cause_an_exception()
    {
        var random = new Random(5);
        var file = await Kept(Signed(), new() { TimeStamp = Stamp });
        var pool = new[] { "http://example.com/root.crl", "http://example.com/issuer.crl", "http://example.com/root.cer", "http://example.com/issuer.cer" };
        var answers = new Dictionary<string, byte[]>();
        foreach (var one in pool) answers[one] = (await TestKeys.Fetch(new(one), default))!;
        for (var i = 0; i < 600; i++)
        {
            var broken = file.ToArray();
            if (i % 2 == 0) for (var n = random.Next(1, 6); n > 0; n--) broken[random.Next(i % 4 == 0 ? broken.Length * 3 / 4 : 0, broken.Length)] = (byte)random.Next(256);
            if (i % 10 == 0) broken = broken[..random.Next(broken.Length)];
            await PdfSigner.AddProofsAsync(broken, (address, _) =>
            {
                if (!answers.TryGetValue(address.AbsoluteUri, out var answer)) return new((byte[]?)null);
                answer = answer.ToArray();
                for (var n = random.Next(3); n > 0; n--) answer[random.Next(answer.Length)] = (byte)random.Next(256);
                return new(random.Next(5) == 0 ? answer[..random.Next(answer.Length)] : answer);
            }, i % 3 == 0 ? new() { TimeStamp = Stamp } : null);
        }
    }
}
