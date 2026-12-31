using System.Formats.Asn1;
using System.Globalization;

namespace Druk;

/// <summary>Looks for electronic signatures in a file (XML Signature of W3C, with the attributes of XAdES) and for what they say about whom and when. Nothing is verified.</summary>
internal static class Signature
{
    public const string Space = "http://www.w3.org/2000/09/xmldsig#";
    private const int Most = 1000;

    public static bool Is(Node node) => node.Local == "Signature" && node.Name.Space == Space;

    /// <summary>Whether it says something about a signature, and is not what was signed.</summary>
    public static bool IsAbout(Node node) => node.Name.Space == Space && !Is(node) || node.Name.Space.StartsWith("http://uri.etsi.org/01903/", StringComparison.Ordinal);

    public static List<XsdSignature> Of(Node root)
    {
        var found = new List<XsdSignature>();
        Look(root);
        return found;

        void Look(Node node)
        {
            if (Is(node) && found.Count < Most) found.Add(Read(node));
            foreach (var part in node.Elements) Look(part);
        }
    }

    private static XsdSignature Read(Node signature)
    {
        var certificates = new List<byte[]>();
        string? time = null, first = null, last = null;
        void Look(Node node)
        {
            foreach (var part in node.Elements)
            {
                if (Is(part)) continue; // one inside this one, over it or over what it holds
                switch (part.Local)
                {
                    case "Object" when !part.Elements.TrueForAll(one => one.Local is "QualifyingProperties" or "SignatureProperties" or "Manifest" or "SignatureProperty"): continue; // the document itself
                    case "SigningTime": time ??= part.Said; break;
                    // The signature of the Polish trusted profile is made with the certificate of a ministry, and says in its properties for whom.
                    case "Imie" or "ImiePierwsze": first ??= part.Said; break;
                    case "Nazwisko": last ??= part.Said; break;
                    case "X509Certificate" when certificates.Count < 20 && part.Text.Length < 100_000:
                        var bytes = new byte[part.Text.Length];
                        if (Convert.TryFromBase64String(part.Text, bytes, out var length)) certificates.Add(bytes[..length]);
                        break;
                }
                Look(part);
            }
        }
        Look(signature);

        var said = certificates.Select(Names).OfType<(string Subject, string Issuer, string? Name)>().ToArray();
        // The certificates of those who issued that of the signer may stand beside it.
        var signer = said.Where(one => !said.Any(other => other.Issuer == one.Subject && other.Subject != one.Subject)).Select(one => one.Name).FirstOrDefault() ?? said.FirstOrDefault().Name;
        if (last is not null) signer = first is null ? last : $"{first} {last}";
        return new(signer, time is not null && Forms.Moment(time) is { } moment ? moment : null) { Said = time };
    }

    /// <summary>Who a certificate (X.509, RFC 5280) is for, and who issued it.</summary>
    private static (string Subject, string Issuer, string? Name)? Names(byte[] certificate)
    {
        try
        {
            var body = new AsnReader(certificate, AsnEncodingRules.BER).ReadSequence().ReadSequence();
            if (body.PeekTag() is { TagClass: TagClass.ContextSpecific, TagValue: 0 }) body.ReadEncodedValue(); // version
            body.ReadEncodedValue(); // number
            body.ReadEncodedValue(); // algorithm
            var issuer = body.ReadEncodedValue();
            body.ReadEncodedValue(); // validity
            var subject = body.ReadEncodedValue();

            string? common = null, given = null, surname = null, organisation = null;
            for (var names = new AsnReader(subject, AsnEncodingRules.BER).ReadSequence(); names.HasData;)
                for (var set = names.ReadSetOf(); set.HasData;)
                {
                    var one = set.ReadSequence();
                    var kind = one.ReadObjectIdentifier();
                    if (kind is not ("2.5.4.3" or "2.5.4.42" or "2.5.4.4" or "2.5.4.10")) continue;
                    var text = Node.Line(one.ReadCharacterString((UniversalTagNumber)one.PeekTag().TagValue));
                    if (text is null || text.Length > 300) continue;
                    if (kind == "2.5.4.3") common ??= text;
                    else if (kind == "2.5.4.42") given ??= text;
                    else if (kind == "2.5.4.4") surname ??= text;
                    else organisation ??= text;
                }
            return (Convert.ToHexString(subject.Span), Convert.ToHexString(issuer.Span), surname is not null ? given is null ? surname : $"{given} {surname}" : common ?? organisation);
        }
        catch (Exception wrong) when (wrong is AsnContentException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>Values of XML Schema as text, which are looked at without a program ever stopping at a strange one.</summary>
internal static class Forms
{
    public static bool TryDay(string text, out DateOnly day, out string offset)
    {
        offset = text.Length > 10 ? text[10..] : "";
        day = default;
        return text.Length >= 10 && IsOffset(offset) && DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    /// <summary>A day and an hour with whatever part of a second, and the offset from UTC behind it.</summary>
    public static bool TryTime(string text, out DateOnly day, out string time, out string offset)
    {
        (day, time, offset) = (default, "", "");
        if (text.Length < 19 || text[10] != 'T' || !TryDay(text[..10], out day, out _) || !TimeOnly.TryParseExact(text.AsSpan(11, 8), "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
        var end = 19;
        if (end + 1 < text.Length && text[end] == '.' && char.IsAsciiDigit(text[end + 1]))
            for (end++; end < text.Length && char.IsAsciiDigit(text[end]);) end++;
        (time, offset) = (text[11..end], text[end..]);
        return IsOffset(offset);
    }

    public static DateTimeOffset? Moment(string text) =>
        TryTime(text, out _, out var time, out var offset) && DateTimeOffset.TryParseExact($"{text[..10]}T{time[..8]}{offset}", "yyyy-MM-dd'T'HH:mm:ssK", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment) ? moment : null;

    private static bool IsOffset(string text) => text is "" or "Z" || text is ['+' or '-', '0', >= '0' and <= '9', ':', >= '0' and <= '5', >= '0' and <= '9'] or ['+' or '-', '1', >= '0' and <= '3', ':', >= '0' and <= '5', >= '0' and <= '9'] or ['+' or '-', '1', '4', ':', '0', '0'];

    public static bool IsNumber(string text)
    {
        var digits = text.AsSpan(text.Length > 0 && text[0] is '-' or '+' ? 1 : 0);
        var point = digits.IndexOf('.');
        return digits.Length is > 0 and <= 60 && point != 0 && point != digits.Length - 1 && !digits[(point + 1)..].ContainsAnyExceptInRange('0', '9') && !(point < 0 ? digits : digits[..point]).ContainsAnyExceptInRange('0', '9');
    }
}
