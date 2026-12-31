using System.Collections.Frozen;

namespace Druk;

/// <summary>The codes of the schema in words. The Polish ones are those of the schema, shorter where it explains itself at length.</summary>
internal static class KsefCodes
{
    public static FrozenDictionary<string, (string Polish, string English)> Payment { get; } = Of(
        ("1", "gotówka", "cash"), ("2", "karta", "card"), ("3", "bon", "voucher"), ("4", "czek", "cheque"), ("5", "kredyt", "credit"), ("6", "przelew", "bank transfer"), ("7", "mobilna", "mobile"));

    public static FrozenDictionary<string, (string Polish, string English)> Transport { get; } = Of(
        ("1", "transport morski", "by sea"), ("2", "transport kolejowy", "by rail"), ("3", "transport drogowy", "by road"), ("4", "transport lotniczy", "by air"), ("5", "przesyłka pocztowa", "by post"),
        ("7", "stałe instalacje przesyłowe", "fixed transport installations"), ("8", "żegluga śródlądowa", "by inland waterway"));

    public static FrozenDictionary<string, (string Polish, string English)> Cargo { get; } = Of(
        ("1", "bańka", "can"), ("2", "beczka", "barrel"), ("3", "butla", "cylinder"), ("4", "karton", "carton"), ("5", "kanister", "canister"), ("6", "klatka", "crate"), ("7", "kontener", "container"),
        ("8", "kosz/koszyk", "basket"), ("9", "łubianka", "punnet"), ("10", "opakowanie zbiorcze", "collective package"), ("11", "paczka", "parcel"), ("12", "pakiet", "bundle"), ("13", "paleta", "pallet"),
        ("14", "pojemnik", "bin"), ("15", "pojemnik do ładunków masowych stałych", "bulk container for solids"), ("16", "pojemnik do ładunków masowych w postaci płynnej", "bulk container for liquids"),
        ("17", "pudełko", "box"), ("18", "puszka", "tin"), ("19", "skrzynia", "chest"), ("20", "worek", "sack"));

    public static FrozenDictionary<string, (string Polish, string English)> Correction { get; } = Of(
        ("1", "korekta skutkująca w dacie ujęcia faktury pierwotnej", "counts from the day on which the original invoice was entered"),
        ("2", "korekta skutkująca w dacie wystawienia faktury korygującej", "counts from the day of issue of the corrective invoice"),
        ("3", "korekta skutkująca w dacie innej, w tym gdy dla różnych pozycji faktury korygującej daty te są różne", "counts from another day, or from different days for different lines"));

    public static FrozenDictionary<string, (string Polish, string English)> Role { get; } = Of(
        ("1", "Faktor", "Factor"), ("2", "Odbiorca", "Recipient"), ("3", "Podmiot pierwotny", "Original supplier"), ("4", "Dodatkowy nabywca", "Additional buyer"), ("5", "Wystawca faktury", "Issuer of the invoice"),
        ("6", "Dokonujący płatności", "Payer"), ("7", "Jednostka samorządu terytorialnego – wystawca", "Local government unit – issuer"),
        ("8", "Jednostka samorządu terytorialnego – odbiorca", "Local government unit – recipient"), ("9", "Członek grupy VAT – wystawca", "Member of a VAT group – issuer"),
        ("10", "Członek grupy VAT – odbiorca", "Member of a VAT group – recipient"), ("11", "Pracownik", "Employee"));

    public static FrozenDictionary<string, (string Polish, string English)> EntitledRole { get; } = Of(
        ("1", "Organ egzekucyjny", "Enforcement authority"), ("2", "Komornik sądowy", "Bailiff"), ("3", "Przedstawiciel podatkowy", "Tax representative"));

    public static FrozenDictionary<string, (string Polish, string English)> Status { get; } = Of(
        ("1", "podatnik znajdujący się w stanie likwidacji", "in liquidation"), ("2", "podatnik, który jest w trakcie postępowania restrukturyzacyjnego", "in restructuring proceedings"),
        ("3", "podatnik znajdujący się w stanie upadłości", "in bankruptcy"), ("4", "przedsiębiorstwo w spadku", "enterprise in succession"));

    public static FrozenDictionary<string, (string Polish, string English)> BankAccount { get; } = Of(
        ("1", "rachunek banku (SKOK) do rozliczeń z tytułu nabywanych wierzytelności pieniężnych", "account of the bank for settling the debts it buys"),
        ("2", "rachunek banku (SKOK) do pobrania należności od nabywcy i przekazania jej dostawcy", "account on which the bank collects from the buyer for the supplier"),
        ("3", "rachunek banku (SKOK) w ramach gospodarki własnej, niebędący rachunkiem rozliczeniowym", "account of the bank for its own affairs, not a settlement account"));

    /// <summary>Rates as they stand in the narrow column of a table.</summary>
    public static FrozenDictionary<string, (string Polish, string English)> Rate { get; } = Of(
        ("0 KR", "0%", "0%"), ("0 WDT", "0% WDT", "0% intra-EU"), ("0 EX", "0% eksport", "0% export"), ("zw", "zw.", "exempt"), ("oo", "oo", "reverse charge"), ("np", "np.", "outside scope"),
        ("np I", "np. I", "outside scope I"), ("np II", "np. II", "outside scope II"));

    /// <summary>Rates that need a word of explanation below the table.</summary>
    public static FrozenDictionary<string, (string Polish, string English)> RateNote { get; } = Of(
        ("0 WDT", "wewnątrzwspólnotowa dostawa towarów", "intra-Community supply of goods"), ("zw", "zwolnione od podatku", "exempt from VAT"), ("oo", "odwrotne obciążenie", "the buyer accounts for the VAT"),
        ("np", "niepodlegające opodatkowaniu: dostawy towarów i usługi poza terytorium kraju", "not taxed: supplies outside Poland"),
        ("np I", "niepodlegające opodatkowaniu: dostawy towarów i usługi poza terytorium kraju", "not taxed: supplies outside Poland"),
        ("np II", "niepodlegające opodatkowaniu na terytorium kraju: usługi z art. 100 ust. 1 pkt 4 ustawy", "not taxed in Poland: services under Art. 100(1)(4) of the VAT Act"));

    public static FrozenDictionary<string, (string Polish, string English)> Gtu { get; } = Of(
        ("GTU_01", "napoje alkoholowe", "alcoholic drinks"), ("GTU_02", "paliwa", "fuels"), ("GTU_03", "olej opałowy i oleje smarowe", "heating and lubricating oils"),
        ("GTU_04", "wyroby tytoniowe, susz tytoniowy i płyn do papierosów elektronicznych", "tobacco and liquids for e-cigarettes"), ("GTU_05", "odpady", "waste"),
        ("GTU_06", "urządzenia elektroniczne oraz części i materiały do nich", "electronic devices, their parts and materials"), ("GTU_07", "pojazdy oraz części samochodowe", "vehicles and car parts"),
        ("GTU_08", "metale szlachetne oraz nieszlachetne", "precious and base metals"), ("GTU_09", "leki oraz wyroby medyczne", "medicines and medical devices"), ("GTU_10", "budynki, budowle i grunty", "buildings, structures and land"),
        ("GTU_11", "usługi w zakresie przenoszenia uprawnień do emisji gazów cieplarnianych", "transfer of greenhouse gas emission allowances"), ("GTU_12", "usługi o charakterze niematerialnym", "intangible services"),
        ("GTU_13", "usługi transportowe i gospodarki magazynowej", "transport and storage services"));

    public static FrozenDictionary<string, (string Polish, string English)> Procedure { get; } = Of(
        ("WSTO_EE", "wewnątrzwspólnotowa sprzedaż towarów na odległość oraz usługi telekomunikacyjne, nadawcze i elektroniczne", "intra-Community distance sales, and telecommunications, broadcasting and electronic services"),
        ("IED", "dostawa towarów ułatwiana przez interfejs elektroniczny", "supply facilitated by an electronic interface"),
        ("TT_D", "dostawa poza terytorium kraju w procedurze trójstronnej uproszczonej", "supply outside Poland under the simplified triangular procedure"),
        ("I_42", "wewnątrzwspólnotowa dostawa towarów następująca po ich imporcie w procedurze celnej 42", "intra-Community supply after import under customs procedure 42"),
        ("I_63", "wewnątrzwspólnotowa dostawa towarów następująca po ich imporcie w procedurze celnej 63", "intra-Community supply after import under customs procedure 63"),
        ("B_SPV", "transfer bonu jednego przeznaczenia", "transfer of a single-purpose voucher"), ("B_SPV_DOSTAWA", "dostawa towarów lub usługi, których dotyczy bon jednego przeznaczenia", "supply for a single-purpose voucher"),
        ("B_MPV_PROWIZJA", "pośrednictwo przy transferze bonu różnego przeznaczenia", "agency in the transfer of a multi-purpose voucher"));

    private static readonly FrozenDictionary<string, (string Polish, string English)> Countries = Of([.. CountryNames.All.Split(';').Select(one => one.Split('|')).Select(one => (one[0], one[1], one[2]))]);

    /// <summary>The country in words, or its code when nobody knows it.</summary>
    public static (string Polish, string English) Country(string code) => Countries.TryGetValue(code, out var name) ? name : (code, code);

    private static FrozenDictionary<string, (string, string)> Of(params ReadOnlySpan<(string Code, string Polish, string English)> all)
    {
        var names = new Dictionary<string, (string, string)>(all.Length);
        foreach (var (code, polish, english) in all) names.Add(code, (polish, english));
        return names.ToFrozenDictionary();
    }
}

/// <summary>All countries that the schema knows.</summary>
internal static class CountryNames
{
    public const string All =
        "AF|Afganistan|Afghanistan;AX|Wyspy Alandzkie|Åland Islands;AL|Albania|Albania;DZ|Algieria|Algeria;AD|Andora|Andorra;AO|Angola|Angola;AI|Anguilla|Anguilla;AQ|Antarktyda|Antarctica;" +
        "AG|Antigua i Barbuda|Antigua and Barbuda;AN|Antyle Holenderskie|Netherlands Antilles;SA|Arabia Saudyjska|Saudi Arabia;AR|Argentyna|Argentina;AM|Armenia|Armenia;AW|Aruba|Aruba;AU|Australia|Australia;" +
        "AT|Austria|Austria;AZ|Azerbejdżan|Azerbaijan;BS|Bahamy|Bahamas;BH|Bahrajn|Bahrain;BD|Bangladesz|Bangladesh;BB|Barbados|Barbados;BE|Belgia|Belgium;BZ|Belize|Belize;BJ|Benin|Benin;BM|Bermudy|Bermuda;" +
        "BT|Bhutan|Bhutan;BY|Białoruś|Belarus;BO|Boliwia|Bolivia;BQ|Bonaire, Sint Eustatius i Saba|Bonaire, Sint Eustatius and Saba;BA|Bośnia i Hercegowina|Bosnia and Herzegovina;BW|Botswana|Botswana;" +
        "BR|Brazylia|Brazil;BN|Brunei Darussalam|Brunei Darussalam;IO|Brytyjskie Terytorium Oceanu Indyjskiego|British Indian Ocean Territory;BG|Bułgaria|Bulgaria;BF|Burkina Faso|Burkina Faso;BI|Burundi|Burundi;" +
        "XC|Ceuta|Ceuta;CL|Chile|Chile;CN|Chiny|China;HR|Chorwacja|Croatia;CW|Curaçao|Curaçao;CY|Cypr|Cyprus;TD|Czad|Chad;ME|Czarnogóra|Montenegro;DK|Dania|Denmark;DM|Dominika|Dominica;" +
        "DO|Dominikana|Dominican Republic;DJ|Dżibuti|Djibouti;EG|Egipt|Egypt;EC|Ekwador|Ecuador;ER|Erytrea|Eritrea;EE|Estonia|Estonia;ET|Etiopia|Ethiopia;FK|Falklandy|Falkland Islands;FJ|Fidżi|Fiji;" +
        "PH|Filipiny|Philippines;FI|Finlandia|Finland;FR|Francja|France;TF|Francuskie Terytorium Południowe|French Southern Territories;GA|Gabon|Gabon;GM|Gambia|Gambia;GH|Ghana|Ghana;GI|Gibraltar|Gibraltar;" +
        "GR|Grecja|Greece;GD|Grenada|Grenada;GL|Grenlandia|Greenland;GE|Gruzja|Georgia;GU|Guam|Guam;GG|Guernsey|Guernsey;GY|Gujana|Guyana;GF|Gujana Francuska|French Guiana;GP|Gwadelupa|Guadeloupe;" +
        "GT|Gwatemala|Guatemala;GN|Gwinea|Guinea;GQ|Gwinea Równikowa|Equatorial Guinea;GW|Gwinea-Bissau|Guinea-Bissau;HT|Haiti|Haiti;ES|Hiszpania|Spain;HN|Honduras|Honduras;HK|Hongkong|Hong Kong;IN|Indie|India;" +
        "ID|Indonezja|Indonesia;IQ|Irak|Iraq;IR|Iran|Iran;IE|Irlandia|Ireland;IS|Islandia|Iceland;IL|Izrael|Israel;JM|Jamajka|Jamaica;JP|Japonia|Japan;YE|Jemen|Yemen;JE|Jersey|Jersey;JO|Jordania|Jordan;" +
        "KY|Kajmany|Cayman Islands;KH|Kambodża|Cambodia;CM|Kamerun|Cameroon;CA|Kanada|Canada;QA|Katar|Qatar;KZ|Kazachstan|Kazakhstan;KE|Kenia|Kenya;KG|Kirgistan|Kyrgyzstan;KI|Kiribati|Kiribati;" +
        "CO|Kolumbia|Colombia;KM|Komory|Comoros;CG|Kongo|Congo;CD|Kongo, Republika Demokratyczna|Congo, Democratic Republic;KP|Koreańska Republika Ludowo-Demokratyczna|Korea, Democratic People’s Republic;" +
        "XK|Kosowo|Kosovo;CR|Kostaryka|Costa Rica;CU|Kuba|Cuba;KW|Kuwejt|Kuwait;LA|Laos|Laos;LS|Lesotho|Lesotho;LB|Liban|Lebanon;LR|Liberia|Liberia;LY|Libia|Libya;LI|Liechtenstein|Liechtenstein;LT|Litwa|Lithuania;" +
        "LV|Łotwa|Latvia;LU|Luksemburg|Luxembourg;MK|Macedonia Północna|North Macedonia;MG|Madagaskar|Madagascar;YT|Majotta|Mayotte;MO|Makau|Macao;MW|Malawi|Malawi;MV|Malediwy|Maldives;MY|Malezja|Malaysia;ML|Mali|Mali;" +
        "MT|Malta|Malta;MP|Mariany Północne|Northern Mariana Islands;MA|Maroko|Morocco;MQ|Martynika|Martinique;MR|Mauretania|Mauritania;MU|Mauritius|Mauritius;MX|Meksyk|Mexico;XL|Melilla|Melilla;" +
        "FM|Mikronezja|Micronesia;UM|Dalekie Wyspy Mniejsze Stanów Zjednoczonych|United States Minor Outlying Islands;MD|Mołdowa|Moldova;MC|Monako|Monaco;MN|Mongolia|Mongolia;MS|Montserrat|Montserrat;" +
        "MZ|Mozambik|Mozambique;MM|Myanmar (Burma)|Myanmar;NA|Namibia|Namibia;NR|Nauru|Nauru;NP|Nepal|Nepal;NL|Niderlandy (Holandia)|Netherlands;DE|Niemcy|Germany;NE|Niger|Niger;NG|Nigeria|Nigeria;" +
        "NI|Nikaragua|Nicaragua;NU|Niue|Niue;NF|Norfolk|Norfolk Island;NO|Norwegia|Norway;NC|Nowa Kaledonia|New Caledonia;NZ|Nowa Zelandia|New Zealand;PS|Okupowane Terytorium Palestyny|Palestine;OM|Oman|Oman;" +
        "PK|Pakistan|Pakistan;PW|Palau|Palau;PA|Panama|Panama;PG|Papua Nowa Gwinea|Papua New Guinea;PY|Paragwaj|Paraguay;PE|Peru|Peru;PN|Pitcairn|Pitcairn;PF|Polinezja Francuska|French Polynesia;PL|Polska|Poland;" +
        "GS|Południowa Georgia i Południowe Wyspy Sandwich|South Georgia and the South Sandwich Islands;PT|Portugalia|Portugal;PR|Portoryko|Puerto Rico;CF|Republika Środkowoafrykańska|Central African Republic;" +
        "CZ|Republika Czeska|Czech Republic;KR|Republika Korei|Republic of Korea;ZA|Republika Południowej Afryki|South Africa;RE|Reunion|Réunion;RU|Rosja|Russia;RO|Rumunia|Romania;RW|Rwanda|Rwanda;" +
        "EH|Sahara Zachodnia|Western Sahara;BL|Saint Barthelemy|Saint Barthélemy;KN|Saint Kitts i Nevis|Saint Kitts and Nevis;LC|Saint Lucia|Saint Lucia;MF|Saint Martin|Saint Martin;" +
        "VC|Saint Vincent i Grenadyny|Saint Vincent and the Grenadines;SV|Salwador|El Salvador;WS|Samoa|Samoa;AS|Samoa Amerykańskie|American Samoa;SM|San Marino|San Marino;SN|Senegal|Senegal;RS|Serbia|Serbia;" +
        "SC|Seszele|Seychelles;SL|Sierra Leone|Sierra Leone;SG|Singapur|Singapore;SK|Słowacja|Slovakia;SI|Słowenia|Slovenia;SO|Somalia|Somalia;LK|Sri Lanka|Sri Lanka;PM|Saint Pierre i Miquelon|Saint Pierre and Miquelon;" +
        "US|Stany Zjednoczone Ameryki|United States of America;SZ|Suazi|Eswatini;SD|Sudan|Sudan;SS|Sudan Południowy|South Sudan;SR|Surinam|Suriname;SJ|Svalbard i Jan Mayen|Svalbard and Jan Mayen;" +
        "SH|Święta Helena|Saint Helena;SY|Syria|Syria;CH|Szwajcaria|Switzerland;SE|Szwecja|Sweden;TJ|Tadżykistan|Tajikistan;TH|Tajlandia|Thailand;TW|Tajwan|Taiwan;TZ|Tanzania|Tanzania;TG|Togo|Togo;TK|Tokelau|Tokelau;" +
        "TO|Tonga|Tonga;TT|Trynidad i Tobago|Trinidad and Tobago;TN|Tunezja|Tunisia;TR|Turcja|Türkiye;TM|Turkmenistan|Turkmenistan;TV|Tuvalu|Tuvalu;UG|Uganda|Uganda;UA|Ukraina|Ukraine;UY|Urugwaj|Uruguay;" +
        "UZ|Uzbekistan|Uzbekistan;VU|Vanuatu|Vanuatu;WF|Wallis i Futuna|Wallis and Futuna;VA|Watykan|Vatican City;HU|Węgry|Hungary;VE|Wenezuela|Venezuela;GB|Wielka Brytania|United Kingdom;VN|Wietnam|Vietnam;IT|Włochy|Italy;" +
        "TL|Wschodni Timor|Timor-Leste;CI|Wybrzeże Kości Słoniowej|Côte d’Ivoire;BV|Wyspa Bouveta|Bouvet Island;CX|Wyspa Bożego Narodzenia|Christmas Island;IM|Wyspa Man|Isle of Man;" +
        "SX|Wyspa Sint Maarten (część holenderska wyspy)|Sint Maarten (Dutch part);CK|Wyspy Cooka|Cook Islands;VI|Wyspy Dziewicze (USA)|Virgin Islands (U.S.);VG|Wyspy Dziewicze (W.B.)|Virgin Islands (British);" +
        "HM|Wyspy Heard i McDonald|Heard Island and McDonald Islands;CC|Wyspy Kokosowe (Keelinga)|Cocos (Keeling) Islands;MH|Wyspy Marshalla|Marshall Islands;FO|Wyspy Owcze|Faroe Islands;SB|Wyspy Salomona|Solomon Islands;" +
        "ST|Wyspy Świętego Tomasza i Książęca|São Tomé and Príncipe;TC|Wyspy Turks i Caicos|Turks and Caicos Islands;ZM|Zambia|Zambia;CV|Zielony Przylądek|Cabo Verde;ZW|Zimbabwe|Zimbabwe;" +
        "AE|Zjednoczone Emiraty Arabskie|United Arab Emirates;XI|Zjednoczone Królestwo (Irlandia Północna)|United Kingdom (Northern Ireland)";
}
