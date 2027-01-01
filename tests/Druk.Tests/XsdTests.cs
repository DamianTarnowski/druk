using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Druk.Fonts;
using Druk.Samples;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Official files by the words of their schemas, from the package Druk.Xsd.</summary>
public class XsdTests
{
    internal static XsdSchemas Form { get; } = Schemas(OfficialForm.File("official-form.xsd"), OfficialForm.File("official-types.xsd"));

    internal static string Xml { get; } = Encoding.UTF8.GetString(OfficialForm.File("official-form.xml")).ReplaceLineEndings("\n");

    private static XsdSchemas Schemas(params byte[][] files) => (XsdSchemas.Read(files) as XsdSchemasResult.Done ?? throw new Xunit.Sdk.XunitException(XsdSchemas.Read(files).ToString()!)).Schemas;

    /// <summary>Schemas from what stands inside the root element. Every one has the prefix x for itself.</summary>
    private static XsdSchemas Made(params string[] insides) => Schemas([.. insides.Select(Schema)]);

    private static byte[] Schema(string inside) => Encoding.UTF8.GetBytes($"<s:schema xmlns:s=\"http://www.w3.org/2001/XMLSchema\" xmlns=\"urn:x\" targetNamespace=\"urn:x\" elementFormDefault=\"qualified\">{inside}</s:schema>");

    private static XsdResult.Done Fine(XsdSchemas schemas, string xml) => schemas.Open(Encoding.UTF8.GetBytes(xml)) as XsdResult.Done ?? throw new Xunit.Sdk.XunitException(schemas.Open(Encoding.UTF8.GetBytes(xml)).ToString()!);

    private static XsdResult.Done Fine(string xml) => Fine(Form, xml);

    private static string Change(string from, string to)
    {
        Assert.Contains(from, Xml);
        var at = Xml.IndexOf(from, StringComparison.Ordinal);
        return Xml[..at] + to + Xml[(at + from.Length)..];
    }

    private static string Text(XsdResult.Done done, XsdLook? look = null)
    {
        var file = done.ToDocument(Liberation.Sans, look).Read();
        return string.Join('\n', Enumerable.Range(1, file.Pages.Count).SelectMany(file.Lines));
    }

    /// <summary>Whether the pages say this. Between two cells no space is written, so none counts.</summary>
    private static void Says(string wanted, string text)
    {
        static string Tight(string text) => string.Concat(text.Where(letter => !char.IsWhiteSpace(letter)));
        Assert.Contains(Tight(wanted), Tight(text));
    }

    [Fact]
    public void A_form_becomes_a_document_in_every_format()
    {
        var done = Fine(Xml);
        Assert.Empty(Form.Missing);
        Assert.Empty(done.Unknown);
        Assert.Empty(done.Unshown);
        Assert.Equal(("OPAK-1", "https://example.com/schemas/opak-1/"), (done.Title, done.Namespace));
        foreach (var language in Enum.GetValues<XsdLanguage>())
        {
            var document = done.ToDocument(Liberation.Sans, new() { Language = language, AttachXml = true, AttachFiles = true });
            Assert.Equal(language == XsdLanguage.English ? "en" : "pl", document.Language);
            Assert.Equal("OPAK-1 · Tłocznia Soków Antonówka sp. z o.o.", document.Title);
            document.Print(new() { Standard = PdfStandard.PdfA3a });
            Assert.IsType<DocxResult.Done>(document.ToDocx());
            Assert.IsType<SvgResult.Done>(document.ToSvg());
            Assert.Equal(["OPAK-1.xml", "metoda-obliczenia.txt"], document.Attachments.Select(one => one.FileName));
            Assert.Equal(done.Xml, document.Attachments[0].Content);
        }
        Assert.Equal(done, Fine(Xml));
        Assert.NotEqual(done, Fine(Xml + "\n"));
        Assert.Equal(done.ToDocument(Liberation.Sans).Print().Bytes, Fine(Xml).ToDocument(Liberation.Sans).Print().Bytes);
    }

    [Fact]
    public void Values_stand_in_the_words_of_the_schema()
    {
        var text = Text(Fine(Xml));
        foreach (var said in new[]
        {
            "Roczna deklaracja o opłacie za opakowania wprowadzone na rynek", "Cel złożenia formularza P_3 złożenie deklaracji", "Składający", "Sadowa 14 lok. 2", "24-340 Józefów nad Wisłą", "województwo lubelskie, Polska",
            "papier i tektura", "tworzywo sztuczne (PET)", "1 845,00", "18 450", "638,40", "Suma opłat z części B 7 857,10", "Składający korzysta z rozłożenia opłaty na raty nie", "12.02.2026 10:41:07 UTC+01:00",
            "Zapoznanie się z pouczeniem: opłatę wpłaca się", "kodSystemowy OPAK-1 (3)", "metoda-obliczenia.txt", "plik, 63 bajty", "zachowane przez składającego przez pięć lat od końca tego roku",
        }) Says(said, text);
        Assert.DoesNotContain("1 - tak", text);

        var english = Text(Fine(Xml), new() { Language = XsdLanguage.English });
        foreach (var said in new[] { "18,450", "1,845.00", "12 February 2026 10:41:07 UTC+01:00", "file, 63 bytes", "Page 1/" }) Says(said, english);
    }

    [Fact]
    public void A_statement_is_one_table_with_levels()
    {
        var table = Every(Fine(Xml).ToBlocks()).OfType<Table>().First(table => table.Header.Count == 1 && table.Header[0].Cells.Count == 3 && table.Rows.Count == 6);
        string Label(int row) => string.Concat(((Paragraph)table.Rows[row].Cells[0].Content!).Content.OfType<Text>().Select(text => text.Value)).Replace('\u00a0', ' ');
        Assert.Equal(["A. Koszty zbierania", "I. Transport", "II. Magazynowanie, w tym", "w tym: najem wiaty", "B. Koszty odzysku", "C. Koszty razem (A+B)"], Enumerable.Range(0, 6).Select(Label));
        var left = table.Rows.Select(row => row.Cells[0].Padding!.Value.Left).ToArray();
        Assert.True(left[0] < left[1] && left[1] == left[2] && left[2] < left[3] && left[4] == left[0]);
        Says("B. Koszty odzysku \u2212350,25 0,00", Text(Fine(Xml)));
    }

    private static IEnumerable<Block> Every(IEnumerable<Block> blocks) => blocks.SelectMany(block => Every(block switch
    {
        Column column => column.Blocks,
        Row row => row.Items.Select(item => item.Content),
        Frame frame => [frame.Content],
        FirstThatFits some => some.Variants.Take(1),
        _ => [],
    }).Prepend(block));

    [Fact]
    public void What_the_schema_does_not_know_is_shown_and_listed()
    {
        var done = Fine(Change("<P_12>6607</P_12>", "<P_12>6607</P_12><Nowe rodzaj=\"q7\"><x>a1</x><y>b2</y></Nowe><P_99>c3</P_99>"));
        Assert.Equal(["PozycjeSzczegolowe/Nowe: a1 b2", "PozycjeSzczegolowe/P_99: c3"], done.Unknown.Select(one => one.ToString()));
        Assert.Empty(done.Unshown);
        var text = Text(done);
        foreach (var said in new[] { "Nowe", "q7", "a1", "b2", "P_99", "c3" }) Says(said, text);

        done = Fine(Change("<Rok>", "<Rok jaki=\"d4\">"));
        Assert.Equal(["Naglowek/Rok/@jaki: d4"], done.Unknown.Select(one => one.ToString()));
        Says("2025 (Jaki: d4)", Text(done));

        // Text where only elements belong, and a file that is none.
        Says("stray words", Text(Fine(Change("  <Koszty>", "  <Koszty>stray words"))));
        Assert.Contains("Koszty_B/@", string.Join(' ', Fine(Change("<Koszty_B>", "<Koszty_B kto=\"e5\">")).Unknown));
        done = Fine(Change("<Zawartosc>", "<Zawartosc>***"));
        Assert.Empty(done.Files);
        Assert.StartsWith("Zalacznik/Zawartosc: ***", Assert.Single(done.Unshown).ToString());
        Says("uszkodzony plik", Text(done));
    }

    [Fact]
    public void Files_inside_come_out_as_they_were()
    {
        var file = Assert.Single(Fine(Xml).Files);
        Assert.Equal(("metoda-obliczenia.txt", "Zalacznik/Zawartosc", 63), (file.Name, file.Where, file.Length));
        Assert.StartsWith("Metoda: masę opakowań", Encoding.UTF8.GetString(file.Content));

        var one = Xml[Xml.IndexOf("  <Zalacznik>", StringComparison.Ordinal)..(Xml.IndexOf("</Zalacznik>", StringComparison.Ordinal) + 13)];
        var twice = Fine(Change(one, one + one + one.Replace("metoda-obliczenia.txt", "../../c:\\a b?.exe")));
        Assert.Equal(["Zalacznik[1]/Zawartosc", "Zalacznik[2]/Zawartosc", "Zalacznik[3]/Zawartosc"], twice.Files.Select(found => found.Where));
        var document = twice.ToDocument(Liberation.Sans, new() { AttachFiles = true });
        Assert.Equal(["metoda-obliczenia.txt", "2-metoda-obliczenia.txt", "a-b-.exe"], document.Attachments.Select(attached => attached.FileName));
        document.Print(new() { Standard = PdfStandard.PdfA3b });
    }

    [Fact]
    public void Single_fields_are_as_the_caller_wants_them()
    {
        var look = new XsdLook
        {
            Title = "Opakowania 2025", Subtitle = "Egzemplarz dla biura", ShowCodes = false, ShowNotes = false,
            Fields = new Dictionary<string, XsdField>
            {
                ["P_10"] = new() { Label = "Razem opłaty" }, ["Podmiot1/OsobaNiefizyczna/NIP"] = new() { Label = "Numer podatnika" }, ["Zalacznik"] = new() { Hidden = true }, ["@kodSystemowy"] = new() { Hidden = true },
                ["Koszty"] = new() { Order = -1 }, ["Inny/NIP"] = new() { Label = "Nigdy" },
            },
        };
        var done = Fine(Xml);
        var text = Text(done, look);
        Assert.StartsWith("Opakowania 2025\nEgzemplarz dla biura\n", text);
        foreach (var said in new[] { "Razem opłaty 7 857,10", "Numer podatnika 1234563218" }) Says(said, text);
        foreach (var gone in new[] { "Suma opłat", "metoda", "P_10", "Nigdy", "pięć lat od końca" }) Assert.DoesNotContain(gone, text.Replace('\u00a0', ' '));
        Assert.True(text.IndexOf("Koszty zbierania", StringComparison.Ordinal) < text.IndexOf("Składający", StringComparison.Ordinal));
        Assert.Empty(done.Unshown); // it speaks of the file and not of the wish
        done.ToDocument(Liberation.Sans, look with { Logo = new Paragraph("LOGO"), Accent = Colour.Black }).Print();
    }

    [Fact]
    public void A_signature_is_told_and_not_verified()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var certificate = new CertificateRequest("CN=Podpis 7, G=Żaneta, SN=Zmyślona, C=PL", key, HashAlgorithmName.SHA256).CreateSelfSigned(new(2026, 1, 1, 0, 0, 0, default), new(2027, 1, 1, 0, 0, 0, default));
        string Signature(string certificates, string more = "") => $"""
            <ds:Signature xmlns:ds="http://www.w3.org/2000/09/xmldsig#" Id="s1"><ds:SignedInfo><ds:Reference URI=""><ds:DigestValue>c2VjcmV0</ds:DigestValue></ds:Reference></ds:SignedInfo><ds:SignatureValue>AAAA</ds:SignatureValue>
            <ds:KeyInfo><ds:X509Data>{certificates}</ds:X509Data></ds:KeyInfo><ds:Object><xades:QualifyingProperties xmlns:xades="http://uri.etsi.org/01903/v1.3.2#"><xades:SignedProperties><xades:SignedSignatureProperties>
            <xades:SigningTime>2026-02-12T09:45:00Z</xades:SigningTime></xades:SignedSignatureProperties></xades:SignedProperties>{more}</xades:QualifyingProperties></ds:Object></ds:Signature>
            """;
        var real = $"<ds:X509Certificate>{Convert.ToBase64String(certificate.RawData)}</ds:X509Certificate>";
        var done = Fine(Change("</Deklaracja>", Signature(real) + "</Deklaracja>"));
        var signature = Assert.Single(done.Signatures);
        Assert.Equal(("Żaneta Zmyślona", new DateTimeOffset(2026, 2, 12, 9, 45, 0, default)), (signature.Signer, signature.Time));
        Assert.Empty(done.Unknown);
        Assert.Empty(done.Unshown);
        var text = Text(done);
        Says("Podpis elektroniczny w pliku: Żaneta Zmyślona, 12.02.2026 09:45:00 UTC", text);
        Says("Podpisu nie sprawdzono", text);
        Assert.DoesNotContain("c2VjcmV0", text);

        // The trusted profile says beside its own certificate who it was, and a broken certificate says nothing.
        Assert.Equal("Jan Testowy", Fine(Change("</Deklaracja>", Signature(real, "<p:Dane xmlns:p=\"urn:p\"><p:Nazwisko>Testowy</p:Nazwisko><p:Imie>Jan</p:Imie></p:Dane>") + "</Deklaracja>")).Signatures[0].Signer);
        Assert.Null(Fine(Change("</Deklaracja>", Signature("<ds:X509Certificate>MIIB////</ds:X509Certificate>") + "</Deklaracja>")).Signatures[0].Signer);

        // One that holds the document instead of standing in it.
        var inside = Xml[(Xml.IndexOf("?>", StringComparison.Ordinal) + 2)..];
        var held = Fine(Signature(real).Replace("</ds:KeyInfo>", $"</ds:KeyInfo><ds:Object>{inside}</ds:Object>"));
        Assert.Equal("Żaneta Zmyślona", Assert.Single(held.Signatures).Signer);
        Assert.Empty(held.Unshown);
        Says("papier i tektura", Text(held));
    }

    [Fact]
    public void Everything_that_schemas_are_made_of_is_understood()
    {
        // Types that hold themselves, groups, extensions, restrictions, substitutes, unions, lists, defaults for no type and words in two languages, over two files of one namespace.
        var schemas = Made("""
            <s:group name="G"><s:sequence><s:element name="first" type="T"><s:annotation><s:documentation xml:lang="en">The first</s:documentation><s:documentation xml:lang="pl">Pierwszy</s:documentation></s:annotation></s:element></s:sequence></s:group>
            <s:attributeGroup name="A"><s:attribute name="unit" type="U"/></s:attributeGroup>
            <s:simpleType name="T"><s:restriction base="s:string"><s:enumeration value="AAA"><s:annotation><s:documentation>letter one</s:documentation></s:annotation></s:enumeration></s:restriction></s:simpleType>
            <s:simpleType name="N"><s:union memberTypes="T s:decimal"/></s:simpleType>
            <s:simpleType name="U"><s:restriction base="s:token"><s:enumeration value="kg"/></s:restriction></s:simpleType>
            """, """
            <s:complexType name="Base"><s:sequence><s:group ref="G"/><s:element name="base" type="Base" minOccurs="0" maxOccurs="unbounded"/></s:sequence><s:attributeGroup ref="A"/></s:complexType>
            <s:complexType name="More"><s:complexContent><s:extension base="Base"><s:choice><s:element name="sum" type="s:decimal"/><s:element ref="head"/><s:any/></s:choice></s:extension></s:complexContent></s:complexType>
            <s:element name="head"/><s:element name="other" type="s:date" substitutionGroup="head"><s:annotation><s:documentation>Some other day</s:documentation></s:annotation></s:element>
            <s:element name="root"><s:complexType><s:complexContent><s:extension base="Base"><s:sequence><s:element name="open" type="N"/><s:element name="orderDate" type="s:date"/><s:element name="list"><s:simpleType><s:list itemType="s:int"/></s:simpleType></s:element></s:sequence></s:extension></s:complexContent></s:complexType></s:element>
            """);
        var done = Fine(schemas, """
            <root xmlns="urn:x" xmlns:i="http://www.w3.org/2001/XMLSchema-instance" unit="kg"><first>AAA</first><base><first>AAA</first><base i:type="More"><first>AAA</first><sum>1234.5</sum></base></base>
            <base i:type="More"><first>AAA</first><other>2026-03-04</other></base><open>7</open><orderDate>2026-01-02</orderDate><list>1 2 3</list></root>
            """);
        Assert.Empty(done.Unknown);
        Assert.Empty(done.Unshown);
        var text = Text(done, new() { Language = XsdLanguage.English });
        foreach (var said in new[] { "The first", "letter one", "1,234.5", "Some other day", "4 March 2026", "Order date", "2 January 2026", "1 2 3", "kg" }) Says(said, text);
        Says("Pierwszy", Text(done));
        Assert.Equal("Root", done.Title);
    }

    private static string Noted(string text, string language = "") => $"<s:annotation><s:documentation{(language.Length > 0 ? $" xml:lang=\"{language}\"" : "")}>{text}</s:documentation></s:annotation>";

    private static string Field(string name, string words, string more = "") => $"<s:element name=\"{name}\" type=\"s:string\" {more}>{Noted(words)}</s:element>";

    private static string Root(string inside, string attributes = "") => $"<s:element name=\"root\"><s:complexType><s:sequence>{inside}</s:sequence>{attributes}</s:complexType></s:element>";

    private static readonly XsdLook English = new() { Language = XsdLanguage.English };

    [Fact]
    public void A_name_that_stands_in_several_places_means_the_next_of_them()
    {
        var schemas = Made(Root(Field("x", "First x") + Field("x", "Second x") + $"<s:sequence maxOccurs=\"unbounded\">{Field("key", "The key")}{Field("said", "The word")}</s:sequence>" + Field("key", "The last key") + Field("many", "Many", "maxOccurs=\"9\"") + Field("many", "The one behind them", "minOccurs=\"0\"")));
        var text = Text(Fine(schemas, "<root xmlns=\"urn:x\"><x>q1</x><x>q2</x><key>q3</key><said>q4</said><key>q5</key><said>q6</said><key>q7</key><many>q8</many><many>q9</many></root>"), English);
        foreach (var said in new[] { "First x q1", "Second x q2", "The key q3", "The word q4", "The word q6", "Many q8" }) Says(said, text);
        Assert.DoesNotContain("The one behind", text);
        // More often than the schema allows, and in another order: the closest there is, and nothing is lost.
        var odd = Fine(schemas, "<root xmlns=\"urn:x\"><many>q1</many><x>q2</x><x>q3</x><x>q4</x><said>q5</said></root>");
        Assert.Empty(odd.Unknown);
        Assert.Empty(odd.Unshown);
        Says("Second x", Text(odd, English));
    }

    [Fact]
    public void Attributes_languages_and_files_without_a_namespace_are_found()
    {
        // An attribute and an element of one name, words with and without a language, and a file that takes the namespace of whoever includes it.
        var schemas = Schemas(Schema($"<s:include schemaLocation=\"other.xsd\"/><s:element name=\"mark\" type=\"s:string\">{Noted("An element")}</s:element><s:attribute name=\"mark\" type=\"s:string\">{Noted("An attribute")}</s:attribute>"
                + Root($"<s:group ref=\"others\"/><s:element name=\"two\" type=\"s:string\"><s:annotation><s:documentation>Without</s:documentation><s:documentation xml:lang=\"de\">Deutsch</s:documentation></s:annotation></s:element>", "<s:attribute ref=\"mark\"/><s:attributeGroup ref=\"more\"/>")),
            Encoding.UTF8.GetBytes($"<s:schema xmlns:s=\"http://www.w3.org/2001/XMLSchema\"><s:group name=\"others\"><s:sequence>{Field("inside", "From the other file")}</s:sequence></s:group><s:attributeGroup name=\"more\"><s:attribute name=\"unit\" type=\"s:string\">{Noted("A unit")}</s:attribute></s:attributeGroup></s:schema>"));
        var done = Fine(schemas, "<root xmlns=\"urn:x\" mark=\"q1\" unit=\"q2\"><inside>q3</inside><two>q4</two></root>");
        Assert.Empty(done.Unknown);
        var text = Text(done, English);
        foreach (var said in new[] { "An attribute q1", "A unit q2", "From the other file q3", "Without q4" }) Says(said, text);
        Assert.DoesNotContain("Deutsch", text);
        Assert.DoesNotContain("An element", text);
    }

    /// <summary>What replaces a type wins, whichever file was read first, and still has what it is made from.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_type_may_be_defined_anew(bool first)
    {
        var old = Schema($"<s:complexType name=\"T\"><s:sequence>{Field("one", "The first")}</s:sequence></s:complexType>");
        var anew = Schema($"<s:redefine schemaLocation=\"old.xsd\"><s:complexType name=\"T\"><s:complexContent><s:extension base=\"T\"><s:sequence>{Field("two", "The second")}</s:sequence></s:extension></s:complexContent></s:complexType></s:redefine><s:element name=\"root\" type=\"T\"/>");
        var done = Fine(first ? Schemas(old, anew) : Schemas(anew, old), "<root xmlns=\"urn:x\"><one>q1</one><two>q2</two></root>");
        Assert.Empty(done.Unknown);
        var text = Text(done, English);
        Says("The first q1", text);
        Says("The second q2", text);
    }

    [Fact]
    public void Two_signatures_may_hold_one_another()
    {
        static string Signed(string inside, string id) => $"<ds:Signature xmlns:ds=\"http://www.w3.org/2000/09/xmldsig#\" Id=\"{id}\"><ds:SignedInfo/><ds:SignatureValue>AA</ds:SignatureValue><ds:Object><xades:QualifyingProperties xmlns:xades=\"http://uri.etsi.org/01903/v1.3.2#\"/></ds:Object><ds:Object>{inside}</ds:Object></ds:Signature>";
        var inside = Xml[(Xml.IndexOf("?>", StringComparison.Ordinal) + 2)..];
        var plain = Text(Fine(Xml));
        // As XML, or in Base64, as many programs do it, with their lines and with a second signature over it.
        static string Packed(string xml) => Convert.ToBase64String(Encoding.UTF8.GetBytes(xml), Base64FormattingOptions.InsertLineBreaks);
        foreach (var held in new[] { Signed(Signed(inside, "a"), "b"), Signed(Packed(Signed(Packed(Xml), "a")), "b"), Signed(Signed(Packed(Xml), "a"), "b"), Signed(Packed(Signed(inside, "a")), "b") })
        {
            var done = Fine(held);
            Assert.Equal(2, done.Signatures.Count);
            Assert.Empty(done.Unknown);
            Assert.Contains(plain[..200], Text(done), StringComparison.Ordinal);
            Says("papier i tektura", Text(done));
        }
        // One beside its file, one over a file that is no XML, and one that is damaged.
        foreach (var other in new[] { "", Packed("%PDF-1.7"), "A", Packed("<other/>") })
            Assert.Equal(XsdRejection.UnknownKind, Assert.IsType<XsdResult.Rejected>(Made("<s:element name=\"root\"/>").Open(Encoding.UTF8.GetBytes(Signed(other, "a")))).Reason);
    }

    /// <summary>What a table, a statement and a line have no place for still stands on the page.</summary>
    [Fact]
    public void Attributes_and_amounts_that_nobody_expects_are_shown()
    {
        XsdResult.Done Free(string inside) => Fine(Made("<s:element name=\"root\"/>"), $"<root xmlns=\"urn:x\">{inside}</root>");
        void Shown(string inside, params string[] words)
        {
            var done = Free(inside);
            Assert.Empty(done.Unshown);
            var text = Text(done);
            foreach (var one in words) Says(one, text);
        }
        const string Period = "<DataOd>2025-01-01</DataOd><DataDo>2025-01-31</DataDo>", Town = "<Miejscowosc>Zmyślin</Miejscowosc>";
        Shown($"<Wiersz><Nazwa>A</Nazwa><Okres typ=\"q1\">{Period}</Okres></Wiersz><Wiersz><Nazwa>B</Nazwa><Okres typ=\"q2\">{Period}</Okres></Wiersz>", "2025-01-01 – 2025-01-31 (Typ: q1)", "(Typ: q2)");
        Shown($"<Nazwa>A</Nazwa><Adres rodzaj=\"q1\">{Town}</Adres><Adres2>{Town}<Ulica brak=\"q2\"/></Adres2>", "Zmyślin (Rodzaj: q1)", "q2");
        Shown("<Aktywa waluta=\"EUR\"><KwotaA>100</KwotaA><KwotaC>250</KwotaC></Aktywa><Pasywa><KwotyPozycji stan=\"q3\"><RB><KwotaA>70</KwotaA><KwotaB1>50</KwotaB1></RB></KwotyPozycji><Inne opis=\"q4\"/></Pasywa>", "EUR", "250", "50", "q3", "q4");
        Shown("<Koperta id=\"q1\"><Srodek><Nazwa>A</Nazwa><Opis>B</Opis></Srodek></Koperta>", "q1");
        Shown($"<Opis><A>1</A></Opis><Opis>{string.Concat(Enumerable.Repeat("bardzo długi opis ", 12))}</Opis><Koniec>1</Koniec>", "Opis bardzo długi opis");
        // One line has one amount for a year, and another several.
        var mixed = Text(Free("<Nazwa>x</Nazwa><Aktywa><KwotaA>100</KwotaA><KwotaB>80</KwotaB><A><RB><KwotaA>50</KwotaA><KwotaB>20</KwotaB></RB></A></Aktywa>"));
        Assert.Equal((2, 1), (Regex.Count(mixed, @"Rok\s+bieżący"), Regex.Count(mixed, @"Rok\s+poprzedni")));
    }

    [Fact]
    public void A_short_hash_beside_an_empty_name_is_no_file()
    {
        var schemas = Made(Root("<s:element name=\"Name\" type=\"s:base64Binary\"/><s:element name=\"FileName\" type=\"s:string\"/><s:element name=\"Hash\" type=\"s:base64Binary\"/>"));
        var done = Fine(schemas, "<root xmlns=\"urn:x\"><Name>YWJjZA==</Name><FileName/><Hash>YWJjZA==</Hash></root>");
        Assert.Single(done.Files); // the hash, which stands beside a name
        Assert.Empty(Fine(schemas, "<root xmlns=\"urn:x\"><FileName/><Hash>YWJjZA==</Hash></root>").Files);
    }

    [Theory]
    [InlineData("Wartość 1 oznacza zaznaczenie pola", "")]
    [InlineData("Zapłata z poz. 1 - bez podatku", "Zapłata z poz. 1 - bez podatku")]
    [InlineData("Część 1 - dane firmy", "Część 1 - dane firmy")]
    public void Words_that_only_look_like_a_list_of_values_stay(string words, string wanted)
    {
        var text = Text(Fine(Made(Root(Field("P_1", words))), "<root xmlns=\"urn:x\"><P_1>7</P_1></root>"));
        Says(wanted.Length > 0 ? wanted : "P_1", text);
        Says("7", text);
    }

    [Fact]
    public void Repeated_elements_are_a_table_and_nothing_in_them_is_lost()
    {
        var schemas = Made("""
            <s:element name="root"><s:complexType><s:sequence><s:element name="line" maxOccurs="unbounded"><s:annotation><s:documentation>Lines</s:documentation></s:annotation><s:complexType><s:sequence>
            <s:element name="no" type="s:int"/><s:element name="name" type="s:string"/><s:element name="net" type="s:decimal"/><s:element name="note" type="s:string" minOccurs="0"/></s:sequence><s:attribute name="id" type="s:string"/></s:complexType></s:element></s:sequence></s:complexType></s:element>
            """);
        var lines = string.Concat(Enumerable.Range(1, 300).Select(i => $"<line id=\"a{i}\"><no>{i}</no><name>thing {i * 7}</name><net>{i * 1000}.5</net>{(i % 9 == 0 ? $"<note>seldom {i}</note>" : "")}</line>"));
        var done = Fine(schemas, $"<root xmlns=\"urn:x\">{lines}</root>");
        Assert.Empty(done.Unshown);
        var table = Assert.Single(Every(done.ToBlocks()).OfType<Table>(), table => table.Rows.Count > 300);
        Assert.Equal(300 + 33, table.Rows.Count); // what few have stands below its row
        var text = Text(done);
        for (var i = 1; i <= 300; i++) Says($"a{i} {i} thing {i * 7} ", text);
        Says("Note: seldom 297", text);
    }

    [Fact]
    public void Wrong_files_are_refused_with_a_reason()
    {
        XsdRejection Why(string xml) => Assert.IsType<XsdResult.Rejected>(Form.Open(Encoding.UTF8.GetBytes(xml))).Reason;
        Assert.Equal(XsdRejection.NotXml, Why(""));
        Assert.Equal(XsdRejection.NotXml, Why(Xml[..^5]));
        Assert.Equal("line 3, character 6", Assert.IsType<XsdResult.Rejected>(Form.Open("<a>\n\n<b></a>"u8)).Where);
        Assert.Equal(XsdRejection.NotAllowed, Why("<!DOCTYPE a [<!ENTITY b SYSTEM \"file:///etc/passwd\">]><a>&b;</a>"));
        Assert.Equal(XsdRejection.UnknownKind, Why("<Deklaracja/>"));
        Assert.Equal(XsdRejection.UnknownKind, Why("<x:Other xmlns:x=\"https://example.com/schemas/opak-1/\"/>"));
        Assert.Equal(XsdRejection.TooLarge, Why(Xml.Replace("<Koszty>", string.Concat(Enumerable.Repeat("<Koszty>", 200))).Replace("</Koszty>", string.Concat(Enumerable.Repeat("</Koszty>", 200)))));
        Assert.Equal(XsdRejection.TooLarge, Assert.IsType<XsdResult.Rejected>(Form.Open(new byte[XsdSchemas.MaxBytes + 1])).Reason);

        XsdSchemasResult.Rejected Schema(params byte[][] files) => Assert.IsType<XsdSchemasResult.Rejected>(XsdSchemas.Read(files));
        Assert.Equal(XsdRejection.UnknownKind, Schema().Reason);
        Assert.Equal((XsdRejection.UnknownKind, 1), (Schema(OfficialForm.File("official-form.xsd"), "<a/>"u8.ToArray()) is var wrong ? wrong.Reason : default, wrong.File));
        Assert.Equal(XsdRejection.UnknownKind, Schema(OfficialForm.File("official-types.xsd")).Reason);
        Assert.Equal(XsdRejection.NotXml, Schema("<a"u8.ToArray()).Reason);
        Assert.Equal(XsdRejection.NotAllowed, Schema("<!DOCTYPE a []><a/>"u8.ToArray()).Reason);

        // Without what it imports a file can still be read, only not so well.
        var alone = Schemas(OfficialForm.File("official-form.xsd"));
        Assert.Equal(["https://example.com/schemas/types/"], alone.Missing);
        var done = Fine(alone, Xml);
        Assert.Contains("Podmiot1/AdresSiedziby/KodKraju: PL", done.Unknown.Select(one => one.ToString()));
        Assert.Empty(done.Unshown);
    }

    /// <summary>Files that would take a careless program all day.</summary>
    [Fact]
    public void Hostile_files_take_no_time()
    {
        var clock = Stopwatch.StartNew();
        // Every group has the next one twice: 2 to the power of 60 elements for a program that writes them all out.
        var twice = string.Concat(Enumerable.Range(0, 60).Select(i => $"<s:group name=\"g{i}\"><s:sequence><s:group ref=\"g{i + 1}\"/><s:group ref=\"g{i + 1}\"/></s:sequence></s:group>"));
        Assert.NotNull(XsdSchemas.Read(Schema($"<s:element name=\"root\"><s:complexType><s:group ref=\"g0\"/></s:complexType></s:element><s:group name=\"g60\"><s:sequence><s:element name=\"a\"/></s:sequence></s:group>{twice}")));
        // Types that are their own bases, members and groups.
        var round = Made("""
            <s:complexType name="A"><s:complexContent><s:extension base="B"/></s:complexContent></s:complexType><s:complexType name="B"><s:complexContent><s:extension base="A"/></s:complexContent></s:complexType>
            <s:simpleType name="C"><s:union memberTypes="C D"/></s:simpleType><s:simpleType name="D"><s:restriction base="C"/></s:simpleType><s:group name="G"><s:sequence><s:group ref="G"/></s:sequence></s:group>
            <s:attributeGroup name="H"><s:attributeGroup ref="H"/></s:attributeGroup><s:element name="root" type="A"/><s:element name="c" type="C"/><s:element name="e" substitutionGroup="e"/><s:element name="g"><s:complexType><s:group ref="G"/><s:attributeGroup ref="H"/></s:complexType></s:element>
            """);
        XsdRejection Refused(string inside) => Assert.IsType<XsdSchemasResult.Rejected>(XsdSchemas.Read(Schema(inside))).Reason;
        // Unions of unions that have ten thousand values, a group that is in every type, and types that are each made from the one before.
        var values = string.Concat(Enumerable.Range(0, 10_000).Select(i => $"<s:enumeration value=\"v{i}\"/>"));
        Assert.Equal(XsdRejection.TooLarge, Refused($"<s:element name=\"root\"/><s:simpleType name=\"V\"><s:restriction base=\"s:string\">{values}</s:restriction></s:simpleType>{string.Concat(Enumerable.Range(0, 5000).Select(i => $"<s:simpleType name=\"u{i}\"><s:union memberTypes=\"V V V\"/></s:simpleType>"))}"));
        var fields = string.Concat(Enumerable.Range(0, 5000).Select(i => $"<s:element name=\"f{i}\"/>"));
        Assert.Equal(XsdRejection.TooLarge, Refused($"<s:element name=\"root\"/><s:group name=\"g\"><s:sequence>{fields}</s:sequence></s:group>{string.Concat(Enumerable.Range(0, 5000).Select(i => $"<s:complexType name=\"t{i}\"><s:group ref=\"g\"/></s:complexType>"))}"));
        Assert.Equal(XsdRejection.TooLarge, Refused($"<s:element name=\"root\" type=\"t999\"/><s:complexType name=\"t0\"/>{string.Concat(Enumerable.Range(1, 999).Reverse().Select(i => $"<s:complexType name=\"t{i}\"><s:complexContent><s:extension base=\"t{i - 1}\"/></s:complexContent></s:complexType>"))}"));
        // Words that hold more elements than a file may have, or deeper ones.
        Assert.Equal(XsdRejection.TooLarge, Refused($"<s:element name=\"root\"/><s:annotation><s:documentation>{string.Concat(Enumerable.Repeat("<b>", 5000))}{string.Concat(Enumerable.Repeat("</b>", 5000))}</s:documentation></s:annotation>"));
        foreach (var name in new[] { "root", "c", "e", "g" }) Says("q9", Text(Fine(round, $"<{name} xmlns=\"urn:x\"><b>q9</b></{name}>")));

        // Many of everything that is looked for among the others.
        const int Many = 60_000;
        foreach (var part in new[] { "<Koszty_B/>", "<P_10>1</P_10>", "<Nowe><a>1</a><a>2</a></Nowe>", "<Opakowanie><P_Aa>T</P_Aa><x/></Opakowanie>", "<Zalacznik><Nazwa>n</Nazwa><Zawartosc>AA==</Zawartosc></Zalacznik>", "<P_10>1</P_10><P_1>2</P_1>" })
        {
            var done = Fine($"<Deklaracja xmlns=\"https://example.com/schemas/opak-1/\"><PozycjeSzczegolowe>{string.Concat(Enumerable.Repeat(part, Many))}</PozycjeSzczegolowe>{(part.Contains("Zal", StringComparison.Ordinal) ? string.Concat(Enumerable.Repeat(part, Many)) : "")}</Deklaracja>");
            Assert.NotNull(done.Unshown);
            Assert.NotNull(done.ToDocument(Liberation.Sans, new() { AttachFiles = true }));
        }
        Assert.True(clock.Elapsed < Patience(60), clock.Elapsed.ToString()); // Three seconds on a free machine.
    }

    /// <summary>A name may be as long as the file, and every element below it stands in it.</summary>
    [Fact]
    public void Of_a_long_way_to_an_element_there_is_the_end()
    {
        var clock = Stopwatch.StartNew();
        var name = new string('n', 200_000);
        string Inside(string inside) => $"<Deklaracja xmlns=\"https://example.com/schemas/opak-1/\"><PozycjeSzczegolowe>{inside}</PozycjeSzczegolowe></Deklaracja>";
        var where = Assert.Single(Fine(Inside($"<{name}>{string.Concat(Enumerable.Repeat("<b/>", 100_000))}<c>1</c></{name}>")).Unknown).Where;
        Assert.Equal("…" + name[..1000], where);
        Assert.Equal("PozycjeSzczegolowe/" + name[..900], Assert.Single(Fine(Inside($"<{name[..900]}>1</{name[..900]}>")).Unknown).Where);
        Assert.Equal(["PozycjeSzczegolowe/Nowe[1]", "PozycjeSzczegolowe/Nowe[2]"], Fine(Inside("<Nowe>1</Nowe><Nowe>3</Nowe>")).Unknown.Select(one => one.Where));
        Assert.True(clock.Elapsed < Patience(8), clock.Elapsed.ToString());
    }

    [Fact]
    public void One_set_of_schemas_serves_many_threads()
    {
        var wanted = Fine(Xml).ToDocument(Liberation.Sans).Print().Bytes;
        var schemas = Schemas(OfficialForm.File("official-types.xsd"), OfficialForm.File("official-form.xsd")); // in another order
        Parallel.For(0, 64, _ => Assert.Equal(wanted, Fine(schemas, Xml).ToDocument(Liberation.Sans).Print().Bytes));
    }

    /// <summary>Ten thousand damaged files and schemas, or as many as DRUK_FUZZ says. Whatever happens to them, the answer is a document or a refusal, and no value goes missing without a word.</summary>
    [Fact]
    public void Damaged_files_cause_no_exception()
    {
        var file = OfficialForm.File("official-form.xml");
        byte[][] parts = [OfficialForm.File("official-form.xsd"), OfficialForm.File("official-types.xsd")];
        var count = int.TryParse(Environment.GetEnvironmentVariable("DRUK_FUZZ"), out var wanted) ? wanted : 10_000;
        int done = 0, read = 0, printed = 0;
        Parallel.For(0, count, i =>
        {
            var random = new Random(i);
            var (xml, schemas) = (file, Form);
            try
            {
                if (i % 3 == 0)
                {
                    var damaged = parts.Select(part => random.Next(3) == 0 ? part : Damage(random, part)).ToArray();
                    if (XsdSchemas.Read(damaged) is not XsdSchemasResult.Done some) return;
                    schemas = some.Schemas;
                    Interlocked.Increment(ref read);
                }
                if (i % 3 != 0 || i % 2 == 0) xml = Damage(random, xml);
                if (schemas.Open(xml) is not XsdResult.Done opened) return;
                Interlocked.Increment(ref done);
                Assert.NotNull(opened.Unknown);
                Assert.NotNull(opened.Unshown);
                var look = new XsdLook { Language = (XsdLanguage)(i % 2), ShowCodes = i % 4 != 0, AttachXml = i % 5 == 0, AttachFiles = i % 7 == 0, Fields = i % 6 == 0 ? new Dictionary<string, XsdField> { ["NIP"] = new() { Order = 3, Label = "" }, ["a/b/"] = new(), [""] = new() } : new Dictionary<string, XsdField>() };
                opened.ToBlocks(look);
                if (i % 10 != 0) return;
                var result = opened.ToDocument(Liberation.Sans, look).ToPdf(new() { Replacement = new('?') });
                Assert.True(result is PdfResult.Done, $"{result}");
                Interlocked.Increment(ref printed);
            }
            catch (Exception wrong)
            {
                throw new Xunit.Sdk.XunitException($"File {i}: {wrong}");
            }
        });
        Assert.True(done > count / 4 && read > count / 20 && printed > count / 50, $"{done} of {count} could be read, {read} schemas, {printed} printed.");
    }

    private static readonly string[] Values = ["", " ", "-", "0", "-0", "1.", ".5", "1e9", "99999999999999999999999999999999999999", "2026-02-30", "0001-01-01", "9999-12-31Z", "2026-02-16T25:61:61Z", "PL", "\u202eabc", "&#10;&#10;", "zażółć\u0301",
        new('7', 3000), "a b c", "Koszty", "t:TKwota2", "TKwoty", "unbounded", "OPAK-1", "<P_10>5</P_10>", "xsd:decimal", "AAAA", "&amp;lt;"];

    private static byte[] Damage(Random random, byte[] file)
    {
        for (var times = random.Next(1, 5); times > 0; times--)
        {
            if (file.Length < 10) return file;
            var (at, length) = (random.Next(file.Length), random.Next(1, 200));
            if (random.Next(8) == 0)
            {
                length = Math.Min(length, file.Length - at);
                file = random.Next(3) switch { 0 => [.. file[..at], (byte)random.Next(256), .. file[(at + 1)..]], 1 => [.. file[..at], .. file[(at + length)..]], _ => [.. file[..(at + length)], .. file[at..]] };
                continue;
            }
            // A line, which mostly is an element or its beginning, is taken out, doubled or moved, or something between quotes or brackets becomes something else.
            var lines = Encoding.UTF8.GetString(file).Split('\n').ToList();
            var number = random.Next(lines.Count);
            var line = lines[number];
            switch (random.Next(7))
            {
                case 0: lines.RemoveAt(number); break;
                case 1: lines.Insert(number, line); break;
                case 2:
                    lines.RemoveAt(number);
                    lines.Insert(random.Next(lines.Count + 1), line);
                    break;
                default:
                    var (open, close) = random.Next(2) == 0 ? ('"', '"') : ('>', '<');
                    var starts = Enumerable.Range(0, line.Length).Where(i => line[i] == open).ToArray();
                    if (starts.Length == 0) break;
                    var from = starts[random.Next(starts.Length)] + 1;
                    if (line.IndexOf(close, from) is >= 0 and var to) lines[number] = line[..from] + (open == '"' ? Values[random.Next(Values.Length)].Replace('<', ' ') : Values[random.Next(Values.Length)]) + line[to..];
                    break;
            }
            file = Encoding.UTF8.GetBytes(string.Join('\n', lines));
        }
        return file;
    }

    /// <summary>The whole set of files in DRUK_XSD, for its numbers: DRUK_LOOK says where to write them.</summary>
    [Fact]
    public void Times()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("DRUK_LOOK") is null || Environment.GetEnvironmentVariable("DRUK_XSD") is null, "DRUK_LOOK or DRUK_XSD is not set.");
        var said = new StringBuilder();
        foreach (var (kind, files) in Official())
        {
            var clock = Stopwatch.StartNew();
            var schemas = SchemasOf(kind);
            var first = clock.Elapsed;
            for (var i = 0; i < 5; i++) SchemasOf(kind);
            clock.Restart();
            SchemasOf(kind);
            said.AppendLine($"{Path.GetFileName(kind)}: schemas in {clock.Elapsed.TotalMilliseconds:0.0} ms, the first time {first.TotalMilliseconds:0.0} ms");
            foreach (var file in files.Take(4))
            {
                var xml = System.IO.File.ReadAllBytes(file);
                var (best, reading, pages, length) = (double.MaxValue, 0.0, 0, 0);
                for (var i = 0; i < (xml.Length < 100_000 ? 60 : 8); i++)
                {
                    clock.Restart();
                    var done = Assert.IsType<XsdResult.Done>(schemas.Open(xml));
                    var read = clock.Elapsed.TotalMilliseconds;
                    var pdf = done.ToDocument(Liberation.Sans).Print();
                    if (clock.Elapsed.TotalMilliseconds < best) (best, reading, pages, length) = (clock.Elapsed.TotalMilliseconds, read, pdf.Pages, pdf.Bytes.Length);
                }
                said.AppendLine($"  {Path.GetFileName(file)}: {xml.Length} bytes, read in {reading:0.00} ms, all in {best:0.00} ms, {pages} pages, {length} bytes");
            }
        }
        System.IO.File.WriteAllText(Path.Combine(Directory.CreateDirectory(Environment.GetEnvironmentVariable("DRUK_LOOK")!).FullName, "xsd-times.txt"), said.ToString());
    }

    /// <summary>The folders of schemas in DRUK_XSD, each with the files of its kind, which eng/make_xsd.py writes to the folder given beside them.</summary>
    internal static IEnumerable<(string Kind, string[] Files)> Official() => Environment.GetEnvironmentVariable("DRUK_XSD") is not { Length: > 0 } folder ? [] : Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal)
        .Select(kind => (kind, Directory.EnumerateFiles(Path.Combine(folder, "given"), Path.GetFileName(kind) + "-*.xml").Order(StringComparer.Ordinal).ToArray())).Where(kind => kind.Item2.Length > 0);

    internal static XsdSchemas SchemasOf(string folder) => Schemas([.. Directory.EnumerateFiles(folder, "*.xsd").Order(StringComparer.Ordinal).Select(System.IO.File.ReadAllBytes)]);
}
