using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Druk.Fonts;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Files of KSeF from the package Druk.Ksef.</summary>
public class KsefTests
{
    /// <summary>Invented files, one for every kind, that the schemas allow.</summary>
    internal static string[] Names { get; } = ["vat", "correction", "collective", "advance", "settlement", "simplified", "advance-correction", "settlement-correction", "foreign", "margin", "annex", "fa2", "upo"];

    public static TheoryData<string> All => [.. Names];

    internal static byte[] File(string name) => PictureTests.File($"ksef-{name}.xml");

    private static string Xml(string name) => Encoding.UTF8.GetString(File(name)).ReplaceLineEndings("\n");

    private static KsefResult.Done Fine(string xml) => Fine(Encoding.UTF8.GetBytes(xml));

    private static KsefResult.Done Fine(byte[] xml) => KsefFile.Read(xml) as KsefResult.Done ?? throw new Xunit.Sdk.XunitException(KsefFile.Read(xml).ToString()!);

    private static KsefResult.Rejected Refused(string xml) => Assert.IsType<KsefResult.Rejected>(KsefFile.Read(Encoding.UTF8.GetBytes(xml)));

    private static string Change(string name, string from, string to)
    {
        var xml = Xml(name);
        Assert.Contains(from, xml);
        var at = xml.IndexOf(from, StringComparison.Ordinal);
        return xml[..at] + to + xml[(at + from.Length)..];
    }

    private static string Text(Document document)
    {
        var file = document.Read();
        return string.Join('\n', Enumerable.Range(1, file.Pages.Count).SelectMany(file.Lines)).Replace('\u00a0', ' ');
    }

    [Theory, MemberData(nameof(All))]
    public void Every_kind_becomes_a_file_in_every_language(string name)
    {
        var done = Fine(File(name));
        Assert.Empty(done.Unshown);
        foreach (var language in Enum.GetValues<KsefLanguage>())
        {
            var document = done.ToDocument(Liberation.Sans, new() { Language = language, AttachXml = true });
            Assert.Equal(language == KsefLanguage.English ? "en" : "pl", document.Language);
            document.Print(new() { Standard = PdfStandard.PdfA3a });
            Assert.IsType<DocxResult.Done>(document.ToDocx());
            Assert.IsType<SvgResult.Done>(document.ToSvg());
            Assert.Equal(done.Xml, Assert.Single(document.Attachments).Content);
            Assert.EndsWith(".xml", document.Attachments[0].FileName);
        }
        Assert.Equal(done, KsefFile.Read(File(name)));
        Assert.Equal(done.ToDocument(Liberation.Sans).Print().Bytes, Fine(File(name)).ToDocument(Liberation.Sans).Print().Bytes);
    }

    [Fact]
    public void An_invoice_can_be_read_without_its_pages()
    {
        var done = Fine(File("vat"));
        Assert.Equal("FA (3)", done.Schema);
        Assert.Null(done.Receipt);
        var invoice = done.Invoice!;
        Assert.Equal(("FV/2026/02/147", new DateOnly(2026, 2, 16), "PLN", KsefInvoiceKind.Basic), (invoice.Number, invoice.Issued, invoice.Currency, invoice.Kind));
        Assert.Equal(("1234563218", "Pracownia Drogowskaz sp. z o.o."), (invoice.Seller.Nip, invoice.Seller.Name));
        Assert.Equal((6810.35m, 1470.38m, 8280.73m, 7840.73m), (invoice.Net, invoice.Tax, invoice.Total, invoice.ToPay));
        Assert.Equal([KsefVatKind.Standard, KsefVatKind.Reduced], invoice.Vat.Select(one => one.Kind));
        Assert.Equal(4, invoice.Lines.Count);
        Assert.Equal([new DateOnly(2026, 3, 2)], invoice.Due);
        Assert.Equal("61109010140000071219812874", Assert.Single(invoice.Accounts).Number);

        Assert.Equal(["ZAL/2026/02/3"], Fine(File("advance-correction")).Invoice!.Corrects.Select(one => one.Number));
        Assert.Equal(3, Fine(File("upo")).Receipt!.Invoices.Count);
        Assert.Null(Fine(File("upo")).InvoiceLink());
    }

    [Theory]
    [InlineData(KsefSystem.Production, "qr"), InlineData(KsefSystem.Demo, "qr-demo"), InlineData(KsefSystem.Test, "qr-test")]
    public void The_link_holds_the_hash_of_the_very_bytes(KsefSystem environment, string host)
    {
        var xml = File("vat");
        var hash = Convert.ToBase64String(SHA256.HashData(xml)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var link = $"https://{host}.ksef.mf.gov.pl/invoice/1234563218/16-02-2026/{hash}";
        Assert.Equal(link, Fine(xml).InvoiceLink(environment));
        var text = Text(Fine(xml).ToDocument(Liberation.Sans, new() { Environment = environment }));
        Assert.Contains(link, text);
        // Nobody should take one from the test systems for a real one.
        Assert.Equal(environment != KsefSystem.Production, text.Contains("nie wywołuje skutków prawnych", StringComparison.Ordinal));
        Assert.NotEqual(hash, Fine([.. xml, (byte)'\n']).Hash);
    }

    [Fact]
    public void Below_the_codes_stand_the_words_of_the_rules()
    {
        var done = Fine(File("vat"));
        const string Number = "1234563218-20260216-0A1B2C3D4E5F-6A";
        static int Codes(KsefResult.Done done, KsefLook look) => Every(done.ToBlocks(look)).OfType<QrCode>().Count();
        Assert.Contains(Number, Text(done.ToDocument(Liberation.Sans, new() { KsefNumber = Number })));
        Assert.DoesNotContain("OFFLINE", Text(done.ToDocument(Liberation.Sans, new() { KsefNumber = Number })));
        Assert.Contains("OFFLINE", Text(done.ToDocument(Liberation.Sans)));
        Assert.Contains("CERTYFIKAT", Text(done.ToDocument(Liberation.Sans, new() { CertificateLink = "https://qr.ksef.mf.gov.pl/certificate/Nip/1/2/3/4" })));
        Assert.Equal((1, 2, 0), (Codes(done, new()), Codes(done, new() { CertificateLink = "https://qr.ksef.mf.gov.pl/certificate/Nip/1/2/3/4" }), Codes(done, new() { ShowCodes = false, CertificateLink = "x" })));
        Assert.DoesNotContain("ksef.mf.gov.pl", Text(done.ToDocument(Liberation.Sans, new() { ShowCodes = false })));
        Assert.Equal(0, Codes(Fine(File("upo")), new()));
        Assert.Contains("17.02.2026", Text(done.ToDocument(Liberation.Sans, new() { Accepted = new(2026, 2, 17) })));
    }

    [Fact]
    public void A_long_address_of_e_mail_is_divided_before_it_leaves_the_others_a_strip()
    {
        // Three stand side by side, and the seller has an address of 81 letters.
        double Buyer(string email)
        {
            var file = Fine(Change("foreign", "<Email>biuro@drogowskaz.example<", $"<Email>{email}<")).ToDocument(Liberation.Sans, new()).Read();
            Assert.Contains(email, string.Concat(file.Text(1).Where(piece => piece.X < 170).Select(piece => piece.Text)));
            return file.Text(1).First(piece => piece.Text == "Nabywca").X;
        }
        var usual = Buyer("biuro@drogowskaz.example");
        Assert.Equal(usual, Buyer(new string('a', 40) + "@" + new string('b', 40)), 0.01);
        Assert.InRange(Buyer(new string('a', 35) + "@example.com"), usual + 1, usual + 60); // one that fits when the others give a little
    }

    private static IEnumerable<Block> Every(IEnumerable<Block> blocks) => blocks.SelectMany(block => Every(block switch
    {
        Column column => column.Blocks,
        Row row => row.Items.Select(item => item.Content),
        Frame frame => [frame.Content],
        _ => [],
    }).Prepend(block));

    [Fact]
    public void What_is_not_shown_is_listed()
    {
        Assert.Equal(["Fa/FaWiersz[2]/Nowe: a b"], Fine(Change("vat", "<GTU>GTU_06</GTU>", "<GTU>GTU_06</GTU><Nowe><x>a</x> <y>b</y></Nowe>")).Unshown.Select(one => one.ToString()));
        Assert.Equal(["Fa/P_2[2]: drugi"], Fine(Change("vat", "</P_2>", "</P_2><P_2>drugi</P_2>")).Unshown.Select(one => one.ToString()));
        Assert.Equal(["Fa/Adnotacje/P_16: 3"], Fine(Change("vat", "<P_16>2<", "<P_16>3<")).Unshown.Select(one => one.ToString()));
        Assert.Equal(["Fa/Platnosc/@pilne: tak"], Fine(Change("vat", "<Platnosc>", "<Platnosc pilne=\"tak\">")).Unshown.Select(one => one.ToString()));
        Assert.Equal(["{urn:x}Inne: 1"], Fine(Change("vat", "</Stopka>", "</Stopka><Inne xmlns=\"urn:x\">1</Inne>")).Unshown.Select(one => one.ToString()));
        // A code that nobody knows stays as it is, on the page.
        var odd = Fine(Change("vat", "<FormaPlatnosci>6<", "<FormaPlatnosci>66<"));
        Assert.Empty(odd.Unshown);
        Assert.Contains("66", Text(odd.ToDocument(Liberation.Sans)));
        Assert.Contains("Signature", Assert.Single(Fine(Change("upo", "</Potwierdzenie>", "<Signature xmlns=\"http://www.w3.org/2000/09/xmldsig#\"><a>1</a></Signature></Potwierdzenie>")).Unshown).Where);
    }

    [Fact]
    public void Text_where_elements_belong_is_listed()
    {
        Assert.Contains("Fa/Platnosc/Skonto[1]: 2% w 7 dni", Fine(Change("vat", "<FormaPlatnosci>6</FormaPlatnosci>", "<FormaPlatnosci>6</FormaPlatnosci><Skonto>2% w 7 dni</Skonto>")).Unshown.Select(one => one.ToString()));
        Assert.Contains("Podmiot2/DaneKontaktowe[2]: a@b.example", Fine(Change("vat", "</DaneKontaktowe>\n    <NrKlienta>", "</DaneKontaktowe><DaneKontaktowe>a@b.example</DaneKontaktowe>\n    <NrKlienta>")).Unshown.Select(one => one.ToString()));
    }

    [Theory]
    [InlineData("vat", "<WarunkiTransakcji>", "<WarunkiTransakcji x=\"1\">Uwaga", "Fa/WarunkiTransakcji/text(): Uwaga", "Fa/WarunkiTransakcji/@x: 1")]
    [InlineData("vat", "<StopkaFaktury>", "<StopkaFaktury x=\"1\">", "Stopka/Informacje/StopkaFaktury/@x: 1")]
    [InlineData("vat", "<Platnosc>", "<Platnosc><Skonto x=\"1\">od razu</Skonto>", "Fa/Platnosc/Skonto[1]/text(): od razu", "Fa/Platnosc/Skonto[1]/@x: 1", "Fa/Platnosc/Skonto[2]: zapłata w ciągu 7 dni 2%")]
    [InlineData("vat", "<Platnosc>", "<TP>2</TP><Platnosc>", "Fa/TP: 2")] // this one has no 2, unlike P_16
    [InlineData("vat", "<WarunkiTransakcji>", "<WarunkiTransakcji><Transport><TransportInny>1</TransportInny></Transport>", "Fa/WarunkiTransakcji/Transport/TransportInny: 1")]
    [InlineData("vat", "<P_19N>1</P_19N>", "<P_19N>1</P_19N><P_19>1</P_19>", "Fa/Adnotacje/Zwolnienie/P_19N: 1")]
    [InlineData("vat", "<WariantFormularza>3<", "<WariantFormularza>FA<", "Naglowek/WariantFormularza: FA")]
    [InlineData("annex", "<WKom>2026-02-03</WKom>", "<WKom><x/></WKom>", "Zalacznik/BlokDanych[2]/Tabela/Wiersz[1]/WKom[1]: ")]
    [InlineData("annex", "<Kol Typ=\"txt\">\n            <NKom>Strefa</NKom>\n          </Kol>", "<Kol>Strefa</Kol>", "Zalacznik/BlokDanych[1]/Tabela/TNaglowek/Kol[1]: Strefa")]
    public void Nothing_that_stands_at_an_odd_place_is_lost(string name, string from, string to, params string[] unshown) => Assert.Equal(unshown, Fine(Change(name, from, to)).Unshown.Select(one => one.ToString()));

    [Fact]
    public void A_table_of_the_annex_has_every_cell_in_its_place()
    {
        static string[] Rows(string from, string to) => Text(Fine(Change("annex", from, to)).ToDocument(Liberation.Sans)).Split('\n');
        // What comes after a cell that cannot be shown stays where it is.
        Assert.Contains(Rows("<WKom>2026-02-03</WKom>", "<WKom><x/></WKom>"), row => row.StartsWith("18:00:0022:00:00H. Brzozowska", StringComparison.Ordinal));
        // One day alone stands in its column as a day, and one word across the table.
        Assert.Contains("05.02.2026", Rows("<Wiersz>\n          <WKom>2026-02-03</WKom>", "<Wiersz><WKom>2026-02-05</WKom></Wiersz><Wiersz>\n          <WKom>2026-02-03</WKom>"));
        Assert.Contains("Pierwszy tydzień", Rows("<Wiersz>\n          <WKom>2026-02-03</WKom>", "<Wiersz><WKom>Pierwszy tydzień</WKom></Wiersz><Wiersz>\n          <WKom>2026-02-03</WKom>"));
    }

    [Fact]
    public void Odd_ways_to_write_XML_are_read()
    {
        // A comment or CDATA in the middle of a text, with nothing but a space between two of them.
        var done = Fine(Change("vat", "<P_7>", "<P_7><![CDATA[Taca]]> <!-- a --><![CDATA[i]]> <!-- b --> "));
        Assert.StartsWith("Taca i ", done.Invoice!.Lines[0].Name);
        // Any number of digits of a second, and none at all.
        foreach (var second in new[] { "30", "30.5", "30.1234567", "30.123456789123" })
            Assert.Equal(30, Fine(System.Text.RegularExpressions.Regex.Replace(Xml("upo"), @"(<DataPrzeslaniaDokumentu>[^<]*T..:..:)[0-9.]+", "${1}" + second)).Receipt!.Invoices[0].Sent.Second);
        Assert.Equal(["Fa/@{http://www.w3.org/2001/XMLSchema-instance}inne: x"], Fine(Change("vat", "<Fa>", "<Fa xmlns:s=\"http://www.w3.org/2001/XMLSchema-instance\" s:nil=\"false\" s:inne=\"x\">")).Unshown.Select(one => one.ToString()));
        Assert.IsType<KsefResult.Rejected>(KsefFile.Read(Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(Xml("vat"), "(<P_1>[^<]*)", "$1+14:30"))));
    }

    [Fact]
    public void A_long_namespace_is_not_kept_in_every_name()
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var done = Fine(Change("vat", "</Stopka>", $"</Stopka><a:Inne xmlns:a=\"http://x/{new string('A', 500_000)}\">{string.Concat(Enumerable.Repeat("<a:b/>", 20_000))}</a:Inne>"));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 60_000_000, $"{GC.GetAllocatedBytesForCurrentThread() - before} bytes");
        Assert.True(Assert.Single(done.Unshown).Where.Length < 200);
    }

    [Fact]
    public void Odd_amounts_are_written_as_they_are()
    {
        static string Said(string xml) => Text(Fine(xml).ToDocument(Liberation.Sans));
        // Nothing is divided by a net amount that is next to nothing.
        var tiny = Said(Change("simplified", "<P_15>246</P_15>", "<P_13_1>0.0000000000000000000000000001</P_13_1><P_14_1>999999999999999999</P_14_1><P_15>246</P_15>").Replace("<P_12>23</P_12>", ""));
        Assert.Contains("22%", tiny); // both rates, because nobody can tell which
        // The lines name both rates, so the sum is of both, whatever the amounts are closer to.
        var two = Said("""
            <Faktura xmlns="http://crd.gov.pl/wzor/2025/06/25/13775/"><Podmiot1><DaneIdentyfikacyjne><NIP>1111111111</NIP><Nazwa>Seller</Nazwa></DaneIdentyfikacyjne></Podmiot1>
            <Podmiot2><DaneIdentyfikacyjne><Nazwa>Buyer</Nazwa></DaneIdentyfikacyjne></Podmiot2><Fa><KodWaluty>PLN</KodWaluty><P_1>2026-03-01</P_1><P_2>01</P_2><P_13_1>100</P_13_1><P_14_1>22.90</P_14_1><P_15>122.90</P_15><RodzajFaktury>VAT</RodzajFaktury>
            <FaWiersz><NrWierszaFa>1</NrWierszaFa><P_7>First</P_7><P_11>90</P_11><P_12>23</P_12></FaWiersz><FaWiersz><NrWierszaFa>2</NrWierszaFa><P_7>Second</P_7><P_11>10</P_11><P_12>22</P_12></FaWiersz></Fa></Faktura>
            """);
        Assert.Contains("23% / 22%", two);
        Assert.Contains("100,123456789", Said(Change("vat", "<P_15>8280.73<", "<P_15>100.123456789<")));
        Assert.Contains("\u2212500,00", Said(Change("vat", "<SumaOdliczen>500<", "<SumaOdliczen>+500.00<")));
        Assert.Contains("-abc", Said(Change("vat", "<SumaOdliczen>500<", "<SumaOdliczen>-abc<")));
        // The price of something sold under the margin scheme is not a net amount.
        Assert.Contains("procedura marży––1 450,00", Said(Xml("margin")));
    }

    [Fact]
    public void Charges_that_nobody_added_up_stand_below_the_amount()
    {
        var settled = Text(Fine(Change("vat", "<DoZaplaty>7840.73</DoZaplaty>", "")).ToDocument(Liberation.Sans));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(settled, "Kwota należności ogółem"));
        Assert.True(settled.IndexOf("Kwota należności ogółem", StringComparison.Ordinal) < settled.IndexOf("Opłata za opakowania", StringComparison.Ordinal), settled);
        Assert.DoesNotContain("Do zapłaty", settled);
    }

    [Fact]
    public void Other_files_are_refused_with_a_reason()
    {
        Assert.Equal(KsefRejection.NotXml, Refused("").Reason);
        Assert.Equal(KsefRejection.NotXml, Refused("%PDF-1.7").Reason);
        Assert.Equal(KsefRejection.NotXml, Refused(Xml("vat")[..^20]).Reason);
        foreach (var (xml, said) in new[]
        {
            ("<Faktura xmlns=\"http://crd.gov.pl/wzor/2021/11/29/11089/\"/>", "version"), ("<Faktura xmlns=\"http://crd.gov.pl/wzor/2026/03/06/14189/\"/>", "FA_RR"),
            ("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>", "UBL"), ("<Potwierdzenie xmlns=\"http://upo.schematy.mf.gov.pl/KSeF/v3\"/>", "receipt"), ("<html/>", "'html'"),
        })
        {
            Assert.Equal(KsefRejection.UnknownKind, Refused(xml).Reason);
            Assert.Contains(said, Refused(xml).Message);
        }
        Assert.Equal((KsefRejection.Missing, "Fa/P_2"), (Refused(Change("vat", "<P_2>FV/2026/02/147</P_2>", "")).Reason, Refused(Change("vat", "<P_2>FV/2026/02/147</P_2>", "")).Where));
        Assert.Equal((KsefRejection.WrongValue, "Fa/P_1"), (Refused(Change("vat", "<P_1>2026-02-16<", "<P_1>2026-02-30<")).Reason, Refused(Change("vat", "<P_1>2026-02-16<", "<P_1>2026-02-30<")).Where));
        Assert.Equal((KsefRejection.WrongValue, "Fa/FaWiersz[3]/P_11"), (Refused(Change("vat", ">2758.60<", ">2 758,60<")).Reason, Refused(Change("vat", ">2758.60<", ">2 758,60<")).Where));
    }

    [Fact]
    public void Hostile_files_are_refused_quickly()
    {
        var clock = Stopwatch.StartNew();
        const string Entities = "<!DOCTYPE Faktura [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c SYSTEM \"file:///etc/passwd\">]>";
        Assert.Equal(KsefRejection.NotAllowed, Refused(Change("vat", "<Faktura", Entities + "<Faktura").Replace("SamploFaktur", "&b;&c;")).Reason);
        Assert.Equal(KsefRejection.TooLarge, Refused(Change("vat", "<Fa>", "<Fa>" + string.Concat(Enumerable.Repeat("<a>", 100_000)))).Reason);
        Assert.Equal(KsefRejection.TooLarge, Refused(Change("vat", "<Fa>", "<Fa>" + string.Concat(Enumerable.Repeat("<a/>", 1_100_000)))).Reason);
        Assert.Equal(KsefRejection.TooLarge, Assert.IsType<KsefResult.Rejected>(KsefFile.Read(new byte[KsefFile.MaxBytes + 1])).Reason);

        // Nine hundred thousand elements that nobody knows, and texts as long as the file may be.
        var many = Fine(Change("vat", "<Fa>", "<Fa>" + string.Concat(Enumerable.Repeat("<a/>", 900_000))));
        many.ToBlocks();
        Assert.Equal(900_000, many.Unshown.Count);
        Fine(Change("vat", "Montaż oznakowania", new string('x', 9_000_000))).ToBlocks();
        Fine(Change("vat", "Montaż oznakowania", string.Concat(Enumerable.Repeat("a<!---->", 1_000_000)))).ToBlocks();
        Fine(Change("annex", "<Wiersz>", "<Wiersz>" + string.Concat(Enumerable.Repeat("<WKom>1</WKom>", 600_000)))).ToBlocks();
        Assert.True(clock.Elapsed < Patience(20), $"{clock.Elapsed}");
    }

    /// <summary>Twenty thousand damaged files, or as many as DRUK_FUZZ says. Whatever happens to them, the answer is a document or a refusal.</summary>
    [Fact]
    public void Damaged_files_cause_no_exception()
    {
        var files = Names.Select(File).ToArray();
        string[] values = ["", " ", "-", "0", "-0", "1.", ".5", "1e9", "99999999999999999999999999999999999", "-79228162514264337593543950335", "2026-02-30", "0001-01-01", "9999-12-31Z", "2026-02-16T25:61:61Z", "2026-02-16+14:00",
            "PL", "XX", "\u202eabc", "&#x1F600;", "&#10;&#10;", "zażółć\u0301", new('7', 3000), "NaN", "http://[", "0 KR", "&amp;lt;"];
        var count = int.TryParse(Environment.GetEnvironmentVariable("DRUK_FUZZ"), out var wanted) ? wanted : 20_000;
        int done = 0, printed = 0;
        Parallel.For(0, count, i =>
        {
            var random = new Random(i);
            var file = files[random.Next(files.Length)];
            for (var times = random.Next(1, 4); times > 0; times--) file = random.Next(5) == 0 ? Bytes(random, file) : Elements(random, Encoding.UTF8.GetString(file));
            try
            {
                if (KsefFile.Read(file) is not KsefResult.Done read) return;
                Interlocked.Increment(ref done);
                var look = new KsefLook { Language = (KsefLanguage)(i % 3), ShowCodes = i % 4 != 0, KsefNumber = i % 5 == 0 ? "\u0001<x>" : null, CertificateLink = i % 7 == 0 ? new('ą', random.Next(5000)) : null, AttachXml = i % 2 == 0 };
                read.ToBlocks(look);
                Assert.NotNull(read.Unshown);
                if (i % 20 != 0) return;
                read.ToDocument(Liberation.Sans, look).ToPdf();
                Interlocked.Increment(ref printed);
            }
            catch (Exception wrong) when (wrong is not Xunit.Sdk.XunitException)
            {
                throw new Xunit.Sdk.XunitException($"File {i}: {wrong}");
            }
        });
        Assert.True(done > count / 4 && printed > count / 100, $"{done} read, {printed} printed");

        static byte[] Bytes(Random random, byte[] file)
        {
            file = [.. file];
            if (file.Length < 10) return file;
            var at = random.Next(file.Length);
            var length = Math.Min(random.Next(1, 200), file.Length - at);
            switch (random.Next(4))
            {
                case 0: file[at] = (byte)random.Next(256); return file;
                case 1: return [.. file[..at], .. file[(at + length)..]];
                case 2: return [.. file[..(at + length)], .. file[at..]];
                default: random.NextBytes(file.AsSpan(at, Math.Min(length, 5))); return file;
            }
        }

        byte[] Elements(Random random, string xml)
        {
            // An element on a line of its own is taken out, doubled, moved, or given another value.
            var lines = xml.Split('\n').ToList();
            var at = random.Next(lines.Count);
            var line = lines[at];
            switch (random.Next(5))
            {
                case 0: lines.RemoveAt(at); break;
                case 1: lines.Insert(at, line); break;
                case 2:
                    lines.RemoveAt(at);
                    lines.Insert(random.Next(lines.Count + 1), line);
                    break;
                default:
                    var (from, to) = (line.IndexOf('>'), line.LastIndexOf("</", StringComparison.Ordinal));
                    if (from >= 0 && to > from) lines[at] = line[..(from + 1)] + values[random.Next(values.Length)] + line[to..];
                    break;
            }
            return Encoding.UTF8.GetBytes(string.Join('\n', lines));
        }
    }

    /// <summary>An invoice with this many lines, made of the first.</summary>
    internal static string Long(int lines)
    {
        var line = string.Join('\n', Xml("vat").Split('\n').SkipWhile(one => one != "    <FaWiersz>").TakeWhile(one => one != "      <NrWierszaFa>2</NrWierszaFa>").SkipLast(1));
        return Change("vat", line, string.Join('\n', Enumerable.Range(1, lines).Select(i => line.Replace("<NrWierszaFa>1<", $"<NrWierszaFa>{(i == 1 ? 1 : i + 3)}<"))));
    }

    [Fact]
    public void A_long_table_repeats_its_header_and_the_sum_is_never_alone()
    {
        for (var count = 1; count <= 70; count++)
        {
            var file = Fine(Long(count)).ToDocument(Liberation.Sans).Read();
            for (var page = 1; page <= file.Pages.Count; page++)
            {
                var lines = file.Lines(page).Select(line => line.Replace('\u00a0', ' ')).ToArray();
                var hasLines = lines.Any(line => line.Contains("Znak drogowy") || line.Contains("Przewóz ekipy"));
                Assert.Equal(hasLines, lines.Any(line => line.Contains("Nazwa towaru")));
                if (lines.Any(line => line.Contains("Do zapłaty"))) Assert.True(hasLines, $"{count} lines: the amount is alone on page {page}");
                Assert.True(lines.Length > 5, $"{count} lines: page {page} has only {lines.Length} lines");
            }
        }
    }

    /// <summary>For looking at pages: DRUK_KSEF names a folder with files, and DRUK_LOOK one to write PDF files to.</summary>
    [Fact]
    public void Look()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("DRUK_LOOK") is null, "DRUK_LOOK is not set.");
        var to = Directory.CreateDirectory(Environment.GetEnvironmentVariable("DRUK_LOOK")!).FullName;
        var look = new KsefLook { KsefNumber = "1234563218-20260216-0A1B2C3D4E5F-6A", Language = Enum.Parse<KsefLanguage>(Environment.GetEnvironmentVariable("DRUK_LANG") ?? "Polish") };
        foreach (var file in Directory.EnumerateFiles(Environment.GetEnvironmentVariable("DRUK_KSEF")!, "*.xml", SearchOption.AllDirectories))
            if (KsefFile.Read(System.IO.File.ReadAllBytes(file)) is KsefResult.Done done) System.IO.File.WriteAllBytes(Path.Combine(to, Path.GetFileNameWithoutExtension(file) + ".pdf"), done.ToDocument(Liberation.Sans, look).Print().Bytes);
        var clock = Stopwatch.StartNew();
        var said = new StringBuilder();
        foreach (var (name, xml) in new[] { ("vat", File("vat")), ("1000 lines", Encoding.UTF8.GetBytes(Long(997))), ("10000 lines", Encoding.UTF8.GetBytes(Long(9997))) })
            for (var i = 0; i < (xml.Length < 100_000 ? 200 : 5); i++)
            {
                clock.Restart();
                var done = Fine(xml);
                var read = clock.Elapsed;
                var pdf = done.ToDocument(Liberation.Sans, look).Print();
                if (i % 50 >= 4) said.AppendLine($"{name}: {xml.Length} bytes, read in {read.TotalMilliseconds:0.00} ms, all in {clock.Elapsed.TotalMilliseconds:0.00} ms, {pdf.Pages} pages, {pdf.Bytes.Length} bytes");
            }
        System.IO.File.WriteAllText(Path.Combine(to, "times.txt"), said.ToString());
    }
}
