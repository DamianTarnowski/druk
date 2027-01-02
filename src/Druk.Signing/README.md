# Druk.Signing

Electronic signatures for the PDF files of [Druk](https://www.nuget.org/packages/Druk), as PAdES says (ETSI EN 319 142-1): levels B-B, B-T with a time stamp, and B-LT and B-LTA, which can still be checked after the certificates have run out.

```
dotnet add package Druk.Signing
```

```csharp
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using Druk;
using Druk.Fonts;

var now = DateTimeOffset.Now; // the same day on the page and in the signature
var letter = new Document
{
    Font = Liberation.Sans,
    Body = [new Paragraph("We accept the offer."), new Frame($"Signed by Anna Example\nYork, {now.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}") { Id = "signature", Border = new(0.5, Colour.Black), Padding = 8 }],
};
var pdf = (PdfResult.Done)letter.ToPdf(new() { Standard = PdfStandard.PdfA2b });

using var certificate = X509CertificateLoader.LoadPkcs12FromFile("anna.pfx", password);
var result = PdfSigner.Sign(pdf.Bytes, new Signer(certificate), new()
{
    Reason = "I accept the offer",
    Time = now,
    Area = pdf.Areas["signature"][0],
});
if (result is SigningResult.Done signed) File.WriteAllBytes("letter.pdf", signed.Bytes);
```

- **What is seen is in the document.** A block with an `Id` leaves the place and says what stands there, a picture of a signature if you like; `Area` puts the signature over it. Druk does not compare those words with the certificate, so take the name from where the key comes from. Without an `Area` nothing on the pages shows it, only the reader does.
- **Others can sign after you.** A signature is added after the end of the file, and not one byte before it changes. `PlacesForOthers` keeps places for them, which readers show as waiting for a signature. `Certify` makes the first signature that of the author, who says what may still be done.
- **PDF/A stays PDF/A and PDF/UA stays PDF/UA.** A file with a password can be signed too, with `Password`.
- **Nothing is signed quietly wrong.** A damaged file, a key that does not belong to the certificate or a time stamp for something else is a `SigningResult.Rejected` that says why.

## A key that is somewhere else

On a card, in an HSM or at a service, the key signs a hash. Druk checks what comes back against the certificate:

```csharp
var signer = new Signer(certificate, async (hash, ct) => await vault.SignAsync(hash, ct)) { Algorithm = SignatureAlgorithm.RsaSha256, Chain = [issuer] };
var result = await PdfSigner.SignAsync(pdf.Bytes, signer, options, ct);
```

RSA (PKCS #1 v1.5 and PSS) and ECDSA (P-256, P-384, P-521) work, with SHA-256, 384 and 512. Put the certificates between yours and the root into `Chain`, or readers may not find the way.

## A time stamp

The package never talks to anybody. You send the request, and the signature becomes PAdES B-T:

```csharp
TimeStamp = async (request, ct) =>
{
    using var content = new ReadOnlyMemoryContent(request);
    content.Headers.ContentType = new("application/timestamp-query");
    using var answer = await http.PostAsync("https://tsa.example.com", content, ct);
    return await answer.Content.ReadAsByteArrayAsync(ct);
}
```

## A signature that lasts

A certificate runs out after a few years, and some time later nobody answers any more whether it had been revoked. `AddProofsAsync` puts the answers into the file while they can be had: the certificates up to the root and the lists of revoked ones. With a time stamp in each signature the file is PAdES B-LT, and with one more over all of it B-LTA:

```csharp
var lasting = await PdfSigner.AddProofsAsync(signed.Bytes, async (address, ct) =>
{
    try { return await http.GetByteArrayAsync(address, ct); }
    catch (Exception problem) when (problem is HttpRequestException || problem is TaskCanceledException && !ct.IsCancellationRequested) { return null; } // there may be another address
}, new() { TimeStamp = stamp }, ct); // the same function as in the signature
```

- **When.** After the last signature, and best a day later: some want a list that was made after the signature, and it is not there at once. Do it again with a new time stamp before the certificate of the last one runs out, which takes some years. What the file has already stays and counts, so that works when the issuer of a signature is long gone.
- **What is fetched.** Certificates and lists at the addresses that the certificates name. Each is checked: whether the right issuer has signed it, and whether the list is for this kind of certificate and had not run out before the signature. Where something is missing, the answer is a `Rejected` that names it. Lists can be large: that of a busy issuer has megabytes, and all of it goes into the file. More than 100 MB are refused.
- **What is not.** A signature without a time stamp of its own gets its proofs as well, but it is not B-LT: nobody can say that it was there before the certificate ran out. Druk does not ask for single certificates (OCSP), so an issuer without lists does not work. It does not say whether a certificate has been revoked, either: that is for whoever checks the signature.
- **Files of strangers.** The addresses come from the file. On a server, let the function go only to addresses on the open web, and not to those that one of them sends it on to.
- `Certificates` takes what cannot be fetched, and `Trusted` those at which the way ends, such as issuers in the trusted lists of the European Union.

## Good to know

- Druk does not look at the clock: without `Time` the file does not say when it was signed, and PAdES wants it to.
- With RSA and PKCS #1 v1.5 the same file, key and options give the same bytes. PSS and ECDSA are random by nature.
- Whether a signature is a qualified one (eIDAS) depends on your certificate and on where its key is, not on this package.
- An accessible file (PDF/UA, PDF/A-2a and 3a) names every signature in its tags, and validators disagree about later signatures there. pyHanko holds a place that is added later against the first signature, and accepts one from `PlacesForOthers`. The DSS of the European Commission passes both, but warns when a kept place is filled. The time stamp of a file that lasts is such a later place for pyHanko as well.
- Only files made by Druk, and those signed by this package, can be signed or get proofs. There is no checking of signatures.
