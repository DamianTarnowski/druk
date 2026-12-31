namespace Druk;

/// <summary>Sets the official receipt for invoices that were sent to KSeF (UPO).</summary>
internal sealed class ReceiptSheet(KsefResult.Done done, KsefLook look) : Sheet(done, look)
{
    protected override string Title => Say("Urzędowe poświadczenie odbioru", "Official receipt");

    protected override string Number => Done.Receipt!.Session;

    protected override string? Author => null;

    protected override void Fill(List<Block> body)
    {
        var title = new Column(new Heading(1, Title) { Style = new() { Size = Look.Language == KsefLanguage.PolishAndEnglish ? 16 : 20, Colour = Look.Accent } },
            new Paragraph(Say("faktur przesłanych do Krajowego Systemu e-Faktur", "for invoices sent to KSeF, the Polish national system of e-invoices")) { Style = new() { Size = 10, Colour = Grey } }) { Gap = 2 };
        body.Add(Look.Logo is null ? title : new Row(title, new RowItem(Look.Logo, Look.LogoWidth)) { Gap = 24 });

        var facts = new List<TableRow>();
        Fact(facts, Say("Przyjmujący", "Received by"), Take(Root, "NazwaPodmiotuPrzyjmujacego"));
        Fact(facts, Say("Numer referencyjny sesji", "Session"), Take(Root, "NumerReferencyjnySesji"));
        if (In(Root, "Uwierzytelnienie") is { } access)
        {
            var context = In(access, "IdKontekstu");
            foreach (var (name, label) in new[]
            {
                ("Nip", "NIP"), ("IdWewnetrzny", Say("identyfikator wewnętrzny", "internal ID")), ("IdZlozonyVatUE", Say("NIP i numer VAT UE", "NIP and EU VAT number")), ("IdDostawcyUslugPeppol", Say("dostawca usług Peppol", "Peppol service provider")),
            })
                if (Take(context, name) is { } id) Fact(facts, Say("Kontekst uwierzytelnienia", "Signed in for"), $"{label}: {id}");
            Fact(facts, Say("Token KSeF", "KSeF token"), Take(access, "NumerReferencyjnyTokenaKSeF"));
            Fact(facts, Say("Skrót dokumentu uwierzytelniającego", "Hash of the document signed in with"), Take(access, "SkrotDokumentuUwierzytelniajacego"));
        }
        Fact(facts, Say("Struktura logiczna", "Schema"), Take(Root, "NazwaStrukturyLogicznej"));
        Fact(facts, Say("Formularz", "Form"), Take(Root, "KodFormularza"));
        if (In(Root, "OpisPotwierdzenia") is { } about)
        {
            Fact(facts, Say("Strona poświadczenia", "Page of the receipt"), Pair(Take(about, "Strona"), Take(about, "LiczbaStron"), " / "));
            Fact(facts, Say("Dokumenty na stronie", "Documents on the page"), Pair(Take(about, "ZakresDokumentowOd"), Take(about, "ZakresDokumentowDo"), " – "));
            Fact(facts, Say("Wszystkie dokumenty", "All documents"), Take(about, "CalkowitaLiczbaDokumentow"));
        }
        body.Add(new Frame(Facts(facts)) { Background = Pale, LeftBar = new(3, Look.Accent), Padding = new(10, 8) });

        var documents = All(Root, "Dokument");
        var rows = new List<TableRow>(documents.Count);
        var modes = documents.Any(one => one["TrybWysylki"] is not null) ? 1 : 0;
        TextStyle whole = new() { Unbroken = true };
        for (var i = 0; i < documents.Count; i++)
        {
            var one = documents[i];
            rows.Add(new([$"{i + 1}",
                new Column(
                    new Paragraph(Take(one, "NumerFaktury") ?? "") { Style = TextStyle.Strong },
                    new Paragraph(new Text(Say("Numer KSeF", "KSeF number") + " ", Quiet), new Text(Take(one, "NumerKSeFDokumentu") ?? "", whole)),
                    new Paragraph($"{Say("NIP sprzedawcy", "Seller’s NIP")}{Nbsp}{Take(one, "NipSprzedawcy")}") { Style = Quiet },
                    new Paragraph($"SHA-256{Nbsp}{Take(one, "SkrotDokumentu")}") { Style = Fine }) { Gap = 1.5 },
                Take(one, "DataWystawieniaFaktury") is { } issued ? Day(issued) : "",
                new Column(new Paragraph(Take(one, "DataPrzeslaniaDokumentu") is { } sent ? Time(sent) : ""), new Paragraph(Say("numer nadany", "number given") + ":") { Style = Quiet }, new Paragraph(Take(one, "DataNadaniaNumeruKSeF") is { } given ? Time(given) : "")) { Gap = 1.5 },
                .. Enumerable.Repeat<Cell>(Take(one, "TrybWysylki"), modes)]));
        }
        body.Add(new Table([new(Width.Auto, Align.Right), new(Width.Share()) { NamesRows = true }, Width.Auto, Width.Auto, .. Enumerable.Repeat<TableColumn>(Width.Auto, modes)])
        {
            Id = "ksef-documents",
            Header = [new([Head("Lp.", "No."), Head("Faktura", "Invoice"), Head("Data wystawienia", "Date of issue"), Head("Przesłana", "Sent"), .. Enumerable.Repeat<Cell>(Head("Tryb", "Mode"), modes)])],
            HeaderStyle = new() { Bold = true, Size = 8 }, HeaderLine = new(1, Look.Accent), RowLine = new(0.5, Thin), BottomLine = new(1, Look.Accent), Padding = new(4, 4), Style = new() { Size = 8 }, Rows = rows,
        });

        var origin = $"{Say("Wydruk pliku", "Printed from a file")} {Done.Schema}{(Take(Root, "@wersjaSchemy") is { } version ? $", {Say("wersja", "version")} {version}" : "")}";
        if (Root["{http://www.w3.org/2000/09/xmldsig#}Signature"] is not null)
            origin += " · " + Say("Plik zawiera podpis elektroniczny. Ten wydruk go nie sprawdza i nie zastępuje pliku.", "The file holds an electronic signature. This print does not check it and does not replace the file.");
        body.Add(new Paragraph(origin) { Style = Fine });
    }

    private static string? Pair(string? first, string? second, string between) => first is null ? second : second is null ? first : first + between + second;
}
