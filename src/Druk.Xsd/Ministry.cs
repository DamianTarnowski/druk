using System.Collections.Frozen;

namespace Druk;

/// <summary>
/// What is known beyond the schemas about the files of the Polish Ministry of Finance: names that have no words there, and shapes that come back in all of them. Every
/// other file is read without it.
/// </summary>
internal static class Ministry
{
    /// <summary>Elements that the schemas say nothing about.</summary>
    public static readonly FrozenDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["Naglowek"] = "Nagłówek", ["KodFormularza"] = "Formularz", ["KodFormularzaDekl"] = "Formularz deklaracji", ["WariantFormularza"] = "Wariant formularza", ["WariantFormularzaDekl"] = "Wariant deklaracji", ["CelZlozenia"] = "Cel złożenia",
        ["KodUrzedu"] = "Urząd skarbowy", ["Rok"] = "Rok", ["Miesiac"] = "Miesiąc", ["Kwartal"] = "Kwartał", ["OkresOd"] = "Okres od", ["OkresDo"] = "Okres do", ["KodSprawozdania"] = "Struktura", ["WariantSprawozdania"] = "Wariant struktury",
        ["Podmiot"] = "Podmiot", ["Podmiot1"] = "Podmiot 1", ["Podmiot2"] = "Podmiot 2", ["OsobaFizyczna"] = "Osoba fizyczna", ["OsobaNiefizyczna"] = "Osoba niefizyczna", ["Email"] = "E-mail", ["Telefon"] = "Telefon",
        ["AdresZamieszkania"] = "Adres zamieszkania", ["AdresSiedziby"] = "Adres siedziby", ["AdresZamieszkaniaSiedziby"] = "Adres zamieszkania lub siedziby", ["AdresPol"] = "Adres", ["AdresZagr"] = "Adres zagraniczny",
        ["PozycjeSzczegolowe"] = "Pozycje szczegółowe", ["Zalaczniki"] = "Załączniki", ["Pouczenie"] = "Pouczenie", ["Pouczenia"] = "Pouczenia", ["Pouczenie1"] = "Pouczenie", ["Pouczenie2"] = "Pouczenie",
        ["SprzedazWiersz"] = "Ewidencja sprzedaży", ["ZakupWiersz"] = "Ewidencja zakupów", ["DataOd"] = "Od", ["DataDo"] = "Do", ["DataDoOpis"] = "Do", ["NazwaFirmy"] = "Nazwa", ["NazwaPozycji"] = "Pozycja", ["Kwoty"] = "Kwoty",
        ["OpisDokumentu"] = "Opis dokumentu", ["DaneDokumentu"] = "Dane dokumentu", ["TrescDokumentu"] = "Treść dokumentu", ["InneWybor"] = "Inna",
    }.ToFrozenDictionary();

    /// <summary>Words of the schemas that people have shorter ones for, which mean the same.</summary>
    public static readonly FrozenDictionary<string, string> Shorter = new Dictionary<string, string>
    {
        ["Identyfikator podatkowy NIP"] = "NIP", ["Identyfikator podatkowy numer PESEL"] = "PESEL", ["Numer KRS. Pole obowiązkowe dla jednostek wpisanych do Krajowego Rejestru Sądowego"] = "Numer KRS",
        ["Kwota na dzień kończący bieżący rok obrotowy albo za okres bieżący"] = "Rok bieżący", ["Kwota na dzień kończący poprzedni rok obrotowy albo za okres poprzedni"] = "Rok poprzedni",
        ["Przekształcone dane porównawcze za poprzedni rok obrotowy"] = "Rok poprzedni po przekształceniu", ["Należna zaliczka za miesiąc 1"] = "Należna zaliczka", ["Zawartość binarna pliku kodowana w standardzie Base64"] = "Zawartość", ["Informacja uszczegóławiająca, wynikająca z potrzeb lub specyfiki jednostki"] = "Informacja uszczegóławiająca",
    }.ToFrozenDictionary();

    /// <summary>What stands over a column of a register, where the words of the schema are a whole sentence.</summary>
    private static readonly FrozenDictionary<string, string> Heads = new Dictionary<string, string>
    {
        ["LpSprzedazy"] = "Lp.", ["LpZakupu"] = "Lp.", ["KodKrajuNadaniaTIN"] = "Kraj", ["NrKontrahenta"] = "Numer kontrahenta", ["NazwaKontrahenta"] = "Kontrahent", ["NrDostawcy"] = "Numer dostawcy", ["NazwaDostawcy"] = "Dostawca",
        ["DowodSprzedazy"] = "Dowód", ["DowodZakupu"] = "Dowód", ["DataWystawienia"] = "Wystawiono", ["DataSprzedazy"] = "Sprzedaż", ["DataZakupu"] = "Zakup", ["DataWplywu"] = "Wpływ", ["TypDokumentu"] = "Typ", ["DokumentZakupu"] = "Typ",
        ["KorektaPodstawyOpodt"] = "Korekta podstawy", ["TerminPlatnosci"] = "Termin płatności", ["DataZaplaty"] = "Zapłata", ["SprzedazVAT_Marza"] = "Brutto w procedurze marży", ["ZakupVAT_Marza"] = "Kwota nabycia w procedurze marży",
    }.ToFrozenDictionary();

    private static readonly (string Start, string Head)[] Amounts =
    [
        ("Wysokość podstawy opodatkowania", "Podstawa"), ("Wysokość podatku należnego", "VAT należny"), ("Wartość netto", "Netto"), ("Wysokość podatku naliczonego", "VAT naliczony"),
    ];

    /// <summary>A short head for a column, or nothing when the words of the schema have to do.</summary>
    public static string? Head(string name, string label)
    {
        if (Heads.TryGetValue(name, out var known)) return known;
        if (name.StartsWith("K_", StringComparison.Ordinal))
            foreach (var (start, head) in Amounts)
                if (label.StartsWith(start, StringComparison.Ordinal)) return head;
        return null;
    }

    /// <summary>What the forms are called, by the beginning of their code.</summary>
    private static readonly (string Code, string Title, string? Subtitle)[] Forms =
    [
        ("PIT-11 ", "PIT-11", "Informacja o przychodach z innych źródeł oraz o dochodach i pobranych zaliczkach na podatek dochodowy"),
        ("PIT-4R ", "PIT-4R", "Deklaracja roczna o pobranych zaliczkach na podatek dochodowy"),
        ("PIT-8AR ", "PIT-8AR", "Deklaracja roczna o zryczałtowanym podatku dochodowym"),
        ("CIT-8 ", "CIT-8", "Zeznanie o wysokości osiągniętego dochodu (poniesionej straty) przez podatnika podatku dochodowego od osób prawnych"),
        ("VAT-UE ", "VAT-UE", "Informacja podsumowująca o dokonanych wewnątrzwspólnotowych transakcjach"),
        ("PCC-3 ", "PCC-3", "Deklaracja w sprawie podatku od czynności cywilnoprawnych"),
        ("JPK_V7M ", "JPK_V7M", "Jednolity plik kontrolny: ewidencja VAT z deklaracją za miesiąc"),
        ("JPK_V7K ", "JPK_V7K", "Jednolity plik kontrolny: ewidencja VAT z deklaracją za kwartał"),
        ("SF", "Sprawozdanie finansowe", null),
    ];

    /// <summary>The title of a file by the code of its form, such as <c>PIT-11 (29)</c>.</summary>
    public static (string Title, string? Subtitle) Title(string code)
    {
        foreach (var (start, title, subtitle) in Forms)
            if (code.StartsWith(start, StringComparison.Ordinal)) return (title, subtitle);
        return (code.IndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? code[..end] : code, null);
    }

    /// <summary>Elements that only hold what is in them and need no title.</summary>
    public static bool IsWrapper(string name) => name is "OsobaFizyczna" or "OsobaNiefizyczna" or "AdresPol" or "AdresZagr" or "TrescDokumentu" or "Naglowek" or "PozycjeSzczegolowe";

    /// <summary>What values mean that the schemas only number.</summary>
    public static string? Meaning(string name, string value) => (name, value) switch
    {
        ("CelZlozenia", "1") => "złożenie po raz pierwszy",
        ("CelZlozenia", "2") => "korekta",
        ("KodSprawozdania", _) when value.EndsWith("Zlotych", StringComparison.Ordinal) => $"kwoty w złotych ({value})",
        ("KodSprawozdania", _) when value.EndsWith("Tysiacach", StringComparison.Ordinal) => $"kwoty w tysiącach złotych ({value})",
        _ => null,
    };

    private static readonly (string Start, string Column)[] Starts =
    [
        ("Wysokość podstawy opodatkowania z tytułu ", "Podstawa opodatkowania"), ("Wysokość podatku należnego z tytułu ", "Podatek należny"),
        ("Wartość netto z tytułu ", "Wartość netto"), ("Wysokość podatku naliczonego z tytułu ", "Podatek naliczony"),
    ];

    private static readonly (string End, string Column)[] Ends = [("zysków kapitałowych", "Z zysków kapitałowych"), ("innych źródeł przychodów", "Z innych źródeł przychodów")];

    private static readonly (string Genitive, string Nominative)[] Cases =
    [
        ("eksportu ", "Eksport "), ("importu ", "Import "), ("wewnątrzwspólnotowej dostawy ", "Wewnątrzwspólnotowa dostawa "), ("wewnątrzwspólnotowego nabycia ", "Wewnątrzwspólnotowe nabycie "),
        ("dostawy towarów,", "Dostawa towarów,"), ("nabycia ", "Nabycie "), ("korekty ", "Korekta "),
    ];

    /// <summary>What stood behind "with regard to" stands alone, and Polish then wants another ending.</summary>
    private static string Nominative(string text)
    {
        foreach (var (from, to) in Cases)
            if (text.StartsWith(from, StringComparison.Ordinal)) return to + text[from.Length..];
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static readonly string[] Months = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII"];

    /// <summary>
    /// Two fields that stand side by side on the printed form have one text each in the schema: "Tax base for exports" and "Tax for exports". This takes a text apart into the
    /// row and the column of the table it came from.
    /// </summary>
    public static (string Row, string Column)? Split(string label)
    {
        foreach (var (start, column) in Starts)
            if (label.Length > start.Length && label.StartsWith(start, StringComparison.Ordinal)) return (Nominative(label[start.Length..]), column);
        foreach (var (end, column) in Ends)
        {
            if (!label.EndsWith(end, StringComparison.Ordinal)) continue;
            var dash = Math.Max(label.LastIndexOf(" - ", StringComparison.Ordinal), label.LastIndexOf(" – ", StringComparison.Ordinal));
            if (dash > 0) return (label[..dash], column);
            var row = label[..^end.Length].TrimEnd();
            return row.EndsWith(" z", StringComparison.Ordinal) && row.Length > 4 ? (row[..^2], column) : null;
        }
        const string Month = " za m-c ";
        if (label.LastIndexOf(Month, StringComparison.Ordinal) is > 0 and var at && Array.IndexOf(Months, label[(at + Month.Length)..]) >= 0) return (label[..at], label[(at + Month.Length)..]);
        return null;
    }

    /// <summary>The number of a line of a financial statement, as the law writes it, out of its name: <c>Aktywa_A_II_1_B</c> under <c>Aktywa_A_II_1</c> is "b)".</summary>
    public static string? Ordinal(string name, string? above, string label)
    {
        if (label.Length == 0 || label[0] is '-' or '–' || label.Length > 2 && (label[1] is ')' or '.' || label[2] is ')' or '.')) return null; // it has one, or a dash instead
        var own = above is not null && name.StartsWith(above + "_", StringComparison.Ordinal) ? name[(above.Length + 1)..] : name.Length <= 5 ? name : "";
        if (own.Length is 0 or > 5) return null;
        if (own.All(char.IsAsciiDigit)) return own + ".";
        if (!own.All(char.IsAsciiLetterUpper)) return null;
        if (own.Length == 1 && above is { Length: > 1 } && char.IsAsciiDigit(above[^1])) return char.ToLowerInvariant(own[0]) + ")";
        return own.Length > 1 && own[^1] == 'A' ? $"{own[..^1]}.a." : own + ".";
    }
}
