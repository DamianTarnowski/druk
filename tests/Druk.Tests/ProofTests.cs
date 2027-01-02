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
        // A list that is newer is added to the one before.
        lists.Remove("http://example.com/issuer.crl");
        await Task.Delay(1100, TestContext.Current.CancellationToken); // its time has seconds
        var twice = Assert.IsType<SigningResult.Done>(await PdfSigner.AddProofsAsync(once, Same)).Bytes;
        Assert.Single(Streams(twice[once.Length..]));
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
