using System.Collections.Frozen;

namespace Druk;

/// <summary>Lists of codes that a misspelt one would be refused by everywhere, and shapes of numbers with check digits.</summary>
internal static class InvoiceCodes
{
    /// <summary>ISO 4217, as EN 16931 takes it.</summary>
    public static readonly FrozenSet<string> Currencies = Of("AED AFN ALL AMD AOA ARS AUD AWG AZN BAM BBD BDT BHD BIF BMD BND BOB BOV BRL BSD BTN BWP BYN BZD CAD CDF CHE CHF CHW CLF CLP CNH CNY COP COU CRC CUP CVE CZK DJF DKK DOP DZD EGP ERN ETB EUR FJD FKP GBP GEL GHS GIP GMD GNF GTQ GYD HKD HNL HTG HUF IDR ILS INR IQD IRR ISK JMD JOD JPY KES KGS KHR KMF KPW KRW KWD KYD KZT LAK LBP LKR LRD LSL LYD MAD MDL MGA MKD MMK MNT MOP MRU MUR MVR MWK MXN MXV MYR MZN NAD NGN NIO NOK NPR NZD OMR PAB PEN PGK PHP PKR PLN PYG QAR RON RSD RUB RWF SAR SBD SCR SDG SEK SGD SHP SLE SOS SRD SSP STN SVC SYP SZL THB TJS TMT TND TOP TRY TTD TWD TZS UAH UGX USD USN UYI UYU UYW UZS VES VED VND VUV WST XAF XAG XAU XBA XBB XBC XBD XCD XCG XDR XOF XPD XPF XPT XSU XTS XUA XXX YER ZAR ZMW ZWG");

    /// <summary>ISO 3166-1, with XI for Northern Ireland, which has numbers for VAT of its own.</summary>
    public static readonly FrozenSet<string> Countries = Of("AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BL BJ BM BN BO BQ BR BS BT BV BW BY BZ CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS XI YE YT ZA ZM ZW");

    /// <summary>Kinds of electronic addresses: the list EAS of the European Commission.</summary>
    public static readonly FrozenSet<string> Addresses = Of("0002 0007 0009 0037 0060 0088 0096 0097 0106 0130 0135 0142 0147 0151 0154 0158 0170 0177 0183 0184 0188 0190 0191 0192 0193 0194 0195 0196 0198 0199 0200 0201 0202 0203 0204 0205 0208 0209 0210 0211 0212 0213 0215 0216 0217 0218 0221 0225 0230 0235 0240 0244 0242 0245 0246 0248 9910 9913 9914 9915 9918 9919 9920 9922 9923 9924 9925 9926 9927 9928 9929 9930 9931 9932 9933 9934 9935 9936 9937 9938 9939 9940 9941 9942 9943 9944 9945 9946 9947 9948 9949 9950 9951 9952 9953 9957 9959 9960 AN AQ AS AU EM");

    private static FrozenSet<string> Of(string codes) => codes.Split(' ').ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Without spaces, as people write long numbers with them.</summary>
    public static string Tight(string text) => string.Concat(text.Where(ch => !char.IsWhiteSpace(ch)));

    /// <summary>ISO 13616: two letters, two check digits, and the whole modulo 97 is 1.</summary>
    public static bool IsIban(string tight)
    {
        if (tight.Length is < 15 or > 34 || !tight.All(ch => char.IsAsciiDigit(ch) || char.IsAsciiLetterUpper(ch)) || !char.IsAsciiLetterUpper(tight[0]) || !char.IsAsciiLetterUpper(tight[1]) || !char.IsAsciiDigit(tight[2]) || !char.IsAsciiDigit(tight[3])) return false;
        var rest = 0;
        for (var i = 0; i < tight.Length; i++)
        {
            var ch = tight[(i + 4) % tight.Length];
            rest = char.IsAsciiDigit(ch) ? (rest * 10 + ch - '0') % 97 : (rest * 100 + ch - 'A' + 10) % 97;
        }
        return rest == 1;
    }

    /// <summary>ISO 9362: four letters or digits for the bank, two letters for the country, two for the place and perhaps three for the branch.</summary>
    public static bool IsBic(string tight) =>
        tight.Length is 8 or 11 && tight.All(ch => char.IsAsciiDigit(ch) || char.IsAsciiLetterUpper(ch)) && (Countries.Contains(tight[4..6]) || tight[4..6] == "XK"); // banks write Kosovo so, which ISO 3166 does not have

    /// <summary>The letters of a country, EL for Greece, and what the country put after them.</summary>
    public static bool IsVatNumber(string tight) =>
        tight.Length is >= 4 and <= 20 && (Countries.Contains(tight[..2]) || tight.StartsWith("EL", StringComparison.Ordinal)) && tight.AsSpan(2).IndexOfAnyExceptInRange('0', 'Z') < 0 && tight.Skip(2).All(char.IsAsciiLetterOrDigit);

    /// <summary>A GTIN with the right check digit.</summary>
    public static bool IsGtin(string tight)
    {
        if (tight.Length is not (8 or 12 or 13 or 14) || !tight.All(char.IsAsciiDigit)) return false;
        var sum = 0;
        for (var i = 0; i < tight.Length; i++) sum += (tight[^(i + 1)] - '0') * (i % 2 == 0 ? 1 : 3);
        return sum % 10 == 0;
    }

    /// <summary>An address as XRechnung takes it: something, one @, and names with dots between them, no room anywhere.</summary>
    public static bool IsEmail(string text) =>
        text.IndexOf('@') is > 0 and var at && text.Length <= 254 && !text.Any(char.IsWhiteSpace) && text[(at + 1)..] is var domain && !domain.Contains('@') && domain.Contains('.') && domain.Split('.').All(part => part.Length > 0);

    private static readonly FrozenSet<string> Economic = Of("AT BE BG CY CZ DE DK EE ES FI FR GR HR HU IE IS IT LI LT LU LV MT NL NO PL PT RO SE SI SK");
    private static readonly FrozenSet<string> Beyond = Of("AD AL CH GB GI MC MD ME MK RS SM VA");

    /// <summary>Whether SEPA transfers go to an account, by its country.</summary>
    public static bool IsSepa(string iban) => IsEconomic(iban) || Beyond.Contains(iban[..2]);

    /// <summary>Whether the account is in the European Economic Area, where a transfer needs no code of the bank.</summary>
    public static bool IsEconomic(string iban) => Economic.Contains(iban[..2]);
}

/// <summary>Text as it goes into both the XML and the pages.</summary>
internal static class Words
{
    /// <summary>Without room around it and with one kind of line ends. Nothing when nothing is left: programs often give an empty string for what is not there.</summary>
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.ReplaceLineEndings("\n").Replace('\t', ' ').Trim();

    /// <summary>The place of the first character that XML 1.0 cannot hold, or -1.</summary>
    public static int Forbidden(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (text[i] is < ' ' and not ('\t' or '\n' or '\r') or >= '\uD800' and < '\uE000' or '\uFFFE' or '\uFFFF') return i;
        return -1;
    }
}
