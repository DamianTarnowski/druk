using System.Text;
using Druk.Fonts;
using Druk.Typography;
using static Druk.Tests.Printing;

namespace Druk.Tests;

public class TextTests
{
    private static List<string> Lines(double width, string text, string? language = null, Align align = Align.Left) =>
        [.. (Document(new Paragraph(text) { Align = align }) with { Language = language, Page = new() { Width = width + 20, Height = 800, Margins = 10 } }).Read().Lines(1).Select(line => line.TrimEnd())];

    [Fact]
    public void Text_comes_back_character_for_character()
    {
        const string Text = "Zażółć gęślą jaźń — „cudzysłów”, § 1 ust. 2, 100 € ½ m² №\u00A07 × ± µ ß Ő ű ñ Ж λ";
        Assert.Equal([Text], Lines(1000, Text));
    }

    [Fact]
    public void Letters_with_separate_accents_become_one() => Assert.Equal(["Zażółć ąę"], Lines(500, "Zaz\u0307o\u0301łc\u0301 a\u0328e\u0328"));

    [Fact]
    public void Characters_that_say_nothing_are_left_out() => Assert.Equal(["ab cd"], Lines(500, "a\u200Db\r c\uFEFFd"));

    [Fact]
    public void Tabs_and_new_lines() => Assert.Equal(["a b", "c", "", "d"], [.. Lines(500, "a\tb\nc\n\nd") is [var a, var b, var c] ? (string[])[a, b, "", c] : []]);

    [Fact]
    public void Lines_break_at_spaces_and_not_at_no_break_spaces()
    {
        Assert.Equal(["aaaa", "bbbb", "cccc"], Lines(30, "aaaa bbbb cccc"));
        Assert.Equal(["aaaa", "bb\u00A0b", "cccc"], Lines(30, "aaaa bb\u00A0b cccc"));
    }

    [Fact]
    public void A_word_wider_than_the_line_is_cut() => Assert.Equal("0123456789012345678901234567890123456789", string.Concat(Lines(60, "0123456789012345678901234567890123456789")));

    [Fact]
    public void A_soft_hyphen_shows_only_where_the_word_is_divided()
    {
        Assert.Equal(["niezapominajka"], Lines(500, "nie\u00ADza\u00ADpo\u00ADmi\u00ADnaj\u00ADka"));
        Assert.Equal(["nieza-", "pomi-", "najka"], Lines(30, "nie\u00ADza\u00ADpo\u00ADmi\u00ADnaj\u00ADka"));
    }

    [Theory]
    [InlineData("pl-PL", "Idę w~las i~do domu")]
    [InlineData("pl", "na podstawie art.~15 ust.~2 ustawy z~dnia 3~maja 2026~r. o~1~234~567~zł i~7")]
    [InlineData("pl", "(w~tym §~5) kwota 20% z~5~zł, 12~kg oraz 7 osób; nr~5")]
    [InlineData("pl", "ul.~Długa 5~m. 3, tel.~22~123 45 67, 100~000,50~zł, 2026 100")]
    [InlineData("pl", "Sowa sp.\u00A0z~o.o., np.~Lis, ks.~Jan i~św.~Anna, w~~domu, por.~art.~5, m. in. to")]
    [InlineData("pl", "koniec w\nnowym wierszu o ")]
    [InlineData("cs-CZ", "k~domu a~v~lese, čl. 5")]
    [InlineData("en", "I saw a cat, art. 15")]
    [InlineData(null, "w lesie")]
    public void Spaces_that_hold_words_together(string? language, string expected)
    {
        var text = expected.Replace('~', ' ');
        var held = new bool[text.Length];
        LineRules.Hold(text, language, held);
        Assert.Equal(expected, string.Concat(text.Select((ch, i) => held[i] ? '~' : ch)));
    }

    [Fact]
    public void Justified_lines_reach_the_edge()
    {
        var text = string.Join(' ', Enumerable.Repeat("Zażółć gęślą jaźń, a potem pchnij w tę łódź jeża lub ośm skrzyń fig.", 8));
        var file = (Document(new Paragraph(text) { Align = Align.Justify }) with { Page = new() { Width = 320, Height = 800, Margins = 10 } }).Read();
        var pieces = file.Text(1);
        Assert.True(pieces.Count > 4);
        Assert.All(pieces.SkipLast(1), piece => Assert.InRange(piece.X + piece.Width, 309.95, 310.05));
        Assert.InRange(pieces[^1].X + pieces[^1].Width, 11, 309);
    }

    [Fact]
    public void Choosing_all_lines_together_never_takes_more_of_them_and_never_runs_over()
    {
        var random = new Random(11);
        for (var round = 0; round < 150; round++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(5, 120)).Select(_ => new string('n', random.Next(1, 14)) + (random.Next(12) == 0 ? "\u00AD" : random.Next(15) == 0 ? "\n" : random.Next(9) == 0 ? "  " : " ")));
            var width = random.Next(60, 300);
            var page = new PageSetup { Width = width + 20, Height = 5000, Margins = 10 };
            var plain = (Document(new Paragraph(text)) with { Page = page }).Read();
            var even = (Document(new Paragraph(text) { Align = Align.Justify }) with { Page = page }).Read();
            Assert.Equal(plain.Lines(1).Count, even.Lines(1).Count);
            Assert.All(even.Text(1), piece => Assert.True(piece.X + piece.Width <= width + 10.05, $"round {round}: {piece}"));
            Assert.Equal(Bare(text), string.Concat(even.Lines(1).Select(Bare)));
        }

        static string Bare(string text) => string.Concat(text.Where(ch => ch == 'n'));
    }

    [Fact]
    public void Places_are_exact_to_a_hundredth_of_a_point_however_long_the_line()
    {
        // The end of a long line, added up from the numbers in the file, against the sum of real widths.
        var text = string.Concat(Enumerable.Repeat("fiAVWTo.", 60));
        var file = (Document(new Paragraph(text)) with { Page = new() { Width = 5000, Height = 100, Margins = 10 } }).Read();
        var font = Liberation.Sans.Regular;
        double units = 0;
        ulong taken = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var (left, right) = i > 0 ? font.Kern(Script.Latin, font.Glyph(text[i - 1]), font.Glyph(text[i]), ref taken) : default;
            units += font.Advance(font.Glyph(text[i])) + left + right;
        }
        Assert.Equal(units * 10 / font.UnitsPerEm, file.Text(1).Single().Width, 0.02);
    }

    [Fact]
    public void A_missing_character_is_refused_with_its_code()
    {
        var refusal = Assert.IsType<PdfResult.Rejected>(Document("漢字").ToPdf());
        Assert.Equal(DocumentRejection.MissingCharacter, refusal.Reason);
        Assert.Contains("U+6F22", refusal.Message);
    }

    [Fact]
    public void A_missing_character_is_replaced_only_on_request_and_reported()
    {
        var done = Document("a漢b字漢").Print(new() { Replacement = new('?') });
        Assert.Equal(["a?b??"], new PrintedFile(done.Bytes).Lines(1));
        Assert.Equal([new Rune('字'), new Rune('漢')], done.Replaced);
        Assert.Equal(DocumentRejection.MissingCharacter, Document("a漢").Refuse(new() { Replacement = new('漢') }));
    }

    [Fact]
    public void A_replacement_that_is_missing_too_is_refused()
    {
        foreach (var replacement in new[] { '\0', '\t', '\n', '\uFFFE', '漢' }) Assert.Equal(DocumentRejection.MissingCharacter, Document("a字").Refuse(new() { Replacement = new(replacement) }));
    }

    [Theory]
    [InlineData("foo \u200Bbar foo \u200Bbar foo")]
    [InlineData("foo \u00ADbar foo\u00AD bar foo")]
    [InlineData(" \u00ADnnnnnnnnnnnnnnnnnnnnnnnnnnnn")]
    [InlineData("\u200B\u200B \u200B")]
    public void Odd_mixtures_of_spaces_and_soft_hyphens_leave_no_stray_hyphen(string text)
    {
        for (var width = 12; width < 90; width += 3)
            foreach (var align in Enum.GetValues<Align>())
                Assert.All(Lines(width, text, align: align), line => Assert.True(line != "-" && !line.Contains(" -", StringComparison.Ordinal), $"{width} {align}: {line}"));
    }

    [Fact]
    public void A_hyphen_belongs_to_the_letters_before_it_and_stays_inside_the_line()
    {
        var file = (Document(new Paragraph(new Text("hel", TextStyle.Strong), "\u00ADlo") { Style = new() { LetterSpacing = 4 }, Align = Align.Right }) with { Page = new() { Width = 54, Height = 100, Margins = 10 } }).Read();
        var pieces = file.Text(1);
        Assert.Equal(["hel-", "lo"], pieces.Select(piece => piece.Text));
        Assert.Equal("LiberationSans-Bold", pieces[0].Font);
        Assert.All(pieces, piece => Assert.Equal(44, piece.X + piece.Width, 0.02));
    }

    [Fact]
    public void A_column_that_follows_its_contents_counts_letter_spacing_as_lines_do()
    {
        foreach (var spacing in new[] { -3, 6 })
        {
            var file = (Document(new Table(Width.Auto, Width.Share()) { Padding = 0, Style = new() { LetterSpacing = spacing }, Rows = [new("słowo", string.Join(' ', Enumerable.Repeat("słowo", 60)))] }) with { Page = Small(60) }).Read();
            Assert.Equal("słowo", file.Text(1)[0].Text);
        }
    }

    [Fact]
    public void Lines_can_stand_very_close()
    {
        var file = Document(new Paragraph("a\nb") { Style = new() { LineHeight = 0.1 } }).Read();
        Assert.Equal(LineHeight / 11.5, file.Text(1)[1].Top - file.Text(1)[0].Top, 0.011);
    }

    [Fact]
    public void Half_a_surrogate_pair_is_refused_not_thrown()
    {
        Assert.Equal(DocumentRejection.MissingCharacter, Document("a\uD83D").Refuse());
        Assert.Equal(DocumentRejection.MissingCharacter, Document("a\uD83D\u0301").Refuse());
        Assert.Equal(DocumentRejection.MissingCharacter, Document("a\u0001").Refuse());
        // Neither does a font with a sign for characters that got lost help, nor the other half in the next piece of text.
        var font = FontTests.OneOutline(FontTests.Liberation("LiberationSans-Regular"), new byte[10], "\uFFFD");
        var document = Document("\uFFFD") with { Font = new(font) };
        document.Print();
        foreach (var body in new Block[] { "\uD83D", "\uDE00", new Paragraph("\uD83D", "\uDE00") }) Assert.Equal(DocumentRejection.MissingCharacter, (document with { Body = [body] }).Refuse());
        var replaced = (document with { Body = ["\uD83D"] }).Print(new() { Replacement = new('\uFFFD') });
        Assert.Equal([System.Text.Rune.ReplacementChar], replaced.Replaced);
    }

    [Fact]
    public void Another_typeface_steps_in_for_what_the_first_lacks()
    {
        const string Boxes = "═║";
        Assert.False(Liberation.Sans.Regular.Has(new('⎯')) && Liberation.Sans.Regular.Has(new('\uF004')));
        var bare = new Document { Font = new(Liberation.Sans.Regular), Body = [new Paragraph("x" + Boxes)], Fallback = [Liberation.Mono] };
        Assert.Equal("x" + Boxes, bare.Read().Lines(1).Single());
    }

    [Fact]
    public void A_missing_font_is_refused() => Assert.Equal(DocumentRejection.MissingFont, new Document { Font = new(Liberation.Sans.Regular), Body = [new Paragraph(new Text("a", TextStyle.Strong))] }.Refuse());

    [Theory]
    [InlineData("https://example.com/a(b)c?d=ą", "/URI (https://example.com/a\\(b\\)c?d=%C4%85)")]
    [InlineData("mailto:a@example.com", "/URI (mailto:a@example.com)")]
    public void Links_open_their_address(string target, string expected)
    {
        var file = Document(new Paragraph(new Link(target, "x"))).Read();
        Assert.Contains(expected, file.Object(PrintedFile.References(file.Object(file.Pages[0]), "Annots").Single()));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///c:/windows")]
    [InlineData("example.com")]
    [InlineData("#nowhere")]
    [InlineData("#")]
    [InlineData("")]
    public void Wrong_links_are_refused(string target) => Assert.Equal(DocumentRejection.WrongLink, Document(new Paragraph(new Link(target, "x"))).Refuse());

    [Fact]
    public void Page_numbers_in_the_body_are_refused() => Assert.Equal(DocumentRejection.Misplaced, Document(new Paragraph(new PageNumber())).Refuse());

    private static double Across(params IReadOnlyList<Inline> content) => (Document(new Paragraph(content)) with { Page = new() { Width = 1000, Height = 100, Margins = 10 } }).Read().Text(1) is var pieces
        ? pieces[^1].X + pieces[^1].Width - pieces[0].X : 0;

    [Fact]
    public void Pieces_of_a_word_are_kerned_as_one()
    {
        var whole = Across("AVA");
        Assert.True(whole < Across("A") + Across("V") + Across("A") - 1);
        Assert.Equal(whole, Across("A", "V", "A"), 0.011);
        Assert.Equal(whole, Across("A", new Text("V", new() { Colour = Colour.Grey(9) }), new Link("https://example.com", "A")), 0.03);
        Assert.Equal(Across("A") * 1.2 + Across("V"), Across(new Text("A", new() { Size = 12 }), "V"), 0.03);
        Assert.Single((Document(new Paragraph("A", "V", new Text("A"))) with { Page = Small(3) }).Read().Text(1)); // what looks the same is one piece
    }

    [Fact]
    public void No_break_spaces_stretch_but_figure_spaces_do_not()
    {
        PrintedFile Even(string space) => (Document(new Paragraph($"aaaa{space}bbbb{space}cccc dddddddddddddd") { Align = Align.Justify }) with { Page = new() { Width = 100, Height = 100, Margins = 10 } }).Read();
        var first = Even("\u00A0").Text(1)[0];
        Assert.Equal(90, first.X + first.Width, 0.05);
        foreach (var still in new[] { "\u2007", "\u202F" }) Assert.True(Even(still).Text(1)[0] is var piece && piece.X + piece.Width < 88, still);
    }

    [Fact]
    public void A_letter_wider_than_the_line_is_refused()
    {
        Document Narrow(double width) => Document(new Paragraph("W")) with { Page = new() { Width = width, Height = 100, Margins = 0 } };
        Narrow(9.44).Print();
        Assert.Equal(DocumentRejection.TooLarge, Narrow(9.4).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, (Document(new Paragraph("W") { FirstLineIndent = 95 }) with { Page = new() { Width = 100, Height = 100, Margins = 0 } }).Refuse());
    }

    [Fact]
    public void Sizes_are_rounded_before_anything_is_measured()
    {
        byte[] Print(double size) => Document(new Paragraph(new string('n', 60)) { Style = new() { Size = size } }).Print().Bytes;
        Assert.Equal(Print(9.33), Print(28 / 3.0));
    }

    [Fact]
    public void Accents_go_on_letters_as_Unicode_says()
    {
        // .NET knows the same rules, when it is set up with all of its data. Letters that Unicode changes into others even on their own are left out.
        var letters = Enumerable.Range(0x41, 0x500).Concat(Enumerable.Range(0x1E00, 0x200)).Select(value => (char)value)
            .Where(ch => char.IsLetter(ch) && ch.ToString().Normalize(NormalizationForm.FormC) == ch.ToString()).ToArray();
        var accents = Enumerable.Range(0x300, 0x70).Where(value => value is not (0x340 or 0x341 or 0x343 or 0x344)).Select(value => (char)value).ToArray();
        foreach (var letter in letters)
            foreach (var accent in accents) Same($"{letter}{accent}");
        var random = new Random(5);
        for (var i = 0; i < 200_000; i++) Same(string.Concat(Enumerable.Range(0, random.Next(2, 7)).Select(_ => random.Next(3) == 0 ? letters[random.Next(letters.Length)] : accents[random.Next(accents.Length)])));

        static void Same(string text)
        {
            if (Accents.Compose(text) != text.Normalize(NormalizationForm.FormC)) Assert.Fail(string.Join(' ', text.Select(ch => $"{(int)ch:X4}")));
        }
    }

    [Fact]
    public void Text_that_is_not_text_is_refused_and_not_thrown()
    {
        foreach (var text in new[] { "\u0301\uFFFE", "a\uD800\u0301", "\uDC00", "\uFFFF\u0301" }) Assert.Equal(DocumentRejection.MissingCharacter, Document(text).Refuse());
    }

    [Theory]
    [InlineData("https://żółć.pl/łąka?a=ą b#ę", "https://xn--kda4b0koi.pl/%C5%82%C4%85ka?a=%C4%85%20b#%C4%99")]
    [InlineData("https://ŻÓŁĆ.PL", "https://xn--kda4b0koi.pl/")]
    [InlineData("http://bücher.example:8080/x", "http://xn--bcher-kva.example:8080/x")]
    [InlineData("https://例え.テスト/", "https://xn--r8jz45g.xn--zckzah/")]
    [InlineData("https://example.com/a%20b", "https://example.com/a%20b")]
    [InlineData("mailto:me@example.com?subject=Cześć", "mailto:me@example.com?subject=Cze%C5%9B%C4%87")]
    [InlineData("tel:+48123456789", "tel:+48123456789")]
    [InlineData("https://bücher。example/", "https://xn--bcher-kva.example/")]
    [InlineData("https://ｅＸample．com/", "https://example.com/")]
    [InlineData("https://bu\u0308cher｡example/", "https://xn--bcher-kva.example/")]
    [InlineData("https://straße.example/", "https://xn--strae-oqa.example/")]
    public void Addresses_are_written_as_browsers_send_them(string address, string expected)
    {
        var file = Document(new Paragraph(new Link(address, "x"))).Read();
        Assert.Contains($"/URI ({expected})", file.Object(PrintedFile.References(file.Object(file.Pages[0]), "Annots").Single()));
    }

    [Fact]
    public void Addresses_that_open_nothing_are_refused()
    {
        foreach (var address in new[] { "javascript:alert(1)", "file:///etc/passwd", "example.com", "", "https://" + new string('ż', 70) + ".pl", "#nowhere",
            "https://ﬁrma.pl", "https://firma①.pl", "https://a℀b.pl", "https://ż／x.pl", "https://ż\u200Dx.pl", "https://ż\uFE0Fx.pl", "https://ż。。pl", "https://I\u0307ż.pl", "https://İx.pl", "https://ż\u0378.pl", "https://ż\uFFFF.pl" })
            Assert.Equal(DocumentRejection.WrongLink, Document(new Paragraph(new Link(address, "x"))).Refuse());
        Assert.Equal(DocumentRejection.TooLarge, Document(new Paragraph(new Link("https://example.com/" + new string('a', 33_000), "x"))).Refuse());
    }

    [Fact]
    public void A_typeface_that_only_helps_out_need_not_have_everything()
    {
        // The bold font has two letters. No bold of Mono is given, so its upright font shows the third.
        var bold = FontTests.OneOutline(FontTests.Liberation("LiberationSans-Bold"), [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x30], "ab");
        var document = Document(new Paragraph("acb") { Style = TextStyle.Strong }) with { Font = Liberation.Sans with { Bold = bold } };
        Assert.Equal(DocumentRejection.MissingCharacter, document.Refuse());
        var pieces = (document with { Fallback = [Liberation.Mono with { Bold = null }] }).Read().Text(1);
        Assert.Equal(["LiberationSans-Bold", "LiberationMono", "LiberationSans-Bold"], pieces.Select(piece => piece.Font));
        Assert.Equal("c", pieces[1].Text);
    }

    [Fact]
    public void A_line_with_nothing_in_it_needs_its_font_only_when_there_is_one()
    {
        var plain = new FontFamily(Liberation.Sans.Regular);
        var paragraph = new Paragraph(new Text("a", new() { Bold = false })) { Style = TextStyle.Strong };
        (Document(paragraph) with { Font = plain }).Print();
        foreach (var (text, prints) in new[] { ("", false), ("a\nb", true), ("a\n\nb", false), ("a\n", false), ("\na", false), ("a\n \nb", false) })
        {
            var result = (Document(new Paragraph(new Text(text, new() { Bold = false })) { Style = TextStyle.Strong }) with { Font = plain }).ToPdf();
            Assert.Equal(prints ? null : DocumentRejection.MissingFont, (result as PdfResult.Rejected)?.Reason);
        }
    }

    [Fact]
    public void Words_held_together_by_custom_part_before_one_of_them_is_cut()
    {
        Assert.Equal(["ul.", "Przykładowa", "5, 00-001", "Warszawa"], Lines(64, "ul. Przykładowa 5, 00-001 Warszawa", "pl"));
        Assert.Equal(["ul. Przykładowa", "5"], Lines(75, "ul. Przykładowa 5", "pl"));
        Assert.Equal(["Stoi", "w", "Zakopanem"], Lines(54, "Stoi w   Zakopanem", "pl"));
        Assert.Equal(["w https://", "example.com/", "strona"], Lines(64, "w https://example.com/strona", "pl")); // cut in any case, so nothing is won
        Assert.Equal(["100\u00A0złotyc", "h"], Lines(48, "100\u00A0złotych", "pl")); // a no-break space is no custom, somebody has asked for it
        foreach (var align in Enum.GetValues<Align>())
            for (var width = 12; width < 120; width++) Assert.Equal("ul.Przykładowa5,wmiejscowościi100000zł", string.Concat(Lines(width, "ul. Przykładowa 5, w miejscowości i 100 000 zł", "pl", align)).Replace(" ", ""));
    }

    [Fact]
    public void Words_joined_by_a_hyphen_may_be_parted_after_it()
    {
        Assert.Equal(["Kowalska-", "Nowak"], Lines(60, "Kowalska-Nowak"));
        Assert.Equal(["Kowalska-Nowak"], Lines(90, "Kowalska-Nowak"));
        Assert.Equal(["aaaa", "e-mail"], Lines(35, "aaaa e-mail"));
        foreach (var address in new[] { "https://moja-firma.pl", "www.moja-firma.pl", "jan-maria@firma.pl", "dane/moja-firma", "moja-firma_nowa" }) Assert.Equal(["aaaaaaaa", address], Lines(110, "aaaaaaaa " + address));
        Assert.Equal(["(Kowalska-", "Nowak):"], Lines(60, "(Kowalska-Nowak):"));
        Assert.Equal(["od", "2026-01-02"], Lines(55, "od 2026-01-02"));
    }

    [Fact]
    public void A_long_address_is_cut_after_a_mark_and_an_amount_is_not()
    {
        Assert.Equal(["https://example.com/", "very/long/address?", "number=17"], Lines(95, "https://example.com/very/long/address?number=17"));
        Assert.Equal(["1234567890", ",12"], Lines(56, "1234567890,12"));
    }

    [Fact]
    public void Addresses_can_be_asked_about()
    {
        Assert.True(Link.IsAddress("https://example.com"));
        foreach (var other in new[] { null, "", "www.example.com/pay", "#here", "javascript:alert(1)", "https://ﬁrma.pl" }) Assert.False(Link.IsAddress(other));
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\u200C")]
    [InlineData("\u200D")]
    [InlineData("\u2060")]
    [InlineData("\uFEFF")]
    [InlineData("\u200E")] // Windows puts it into what is copied from its windows
    [InlineData("\u2068\u2069\u202A\u202C")]
    public void A_piece_that_begins_with_nothing_to_see_still_has_its_own_look_and_link(string nothing)
    {
        const string First = "https://a.example/", Second = "https://b.example/";
        foreach (var second in new Link[] { new(Second, nothing, "B"), new(Second, nothing + "B"), new(Second, new Text(nothing, TextStyle.Strong), "B") })
        {
            var file = Document(new Paragraph(new Link(First, "A"), second)).Read();
            var links = PrintedFile.References(file.Object(file.Pages[0]), "Annots").Select(file.Object).ToArray();
            Assert.Collection(links, link => Assert.Contains($"/URI ({First})", link), link => Assert.Contains($"/URI ({Second})", link));
        }
        Assert.Equal(DocumentRejection.WrongLink, Document(new Paragraph("A", new Link("#missing", nothing, "B"))).Refuse());
        TextStyle big = new() { Size = 30 };
        double End(params Inline[] text) => Document(new Paragraph(text)).Read().Text(1) is [.., var last] ? last.X + last.Width : 0;
        Assert.Equal(End("AV"), End("A", new Text(nothing, big), "V"), 0.002); // and one with nothing else in it does not part two letters
        Assert.Equal([10, 30], Document(new Paragraph("A", new Text(nothing, big), new Text("B", big))).Read().Text(1).Select(piece => piece.Size));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("\u00A0")]
    public void What_holds_words_together_does_so_before_any_end_of_a_line(string end)
    {
        Assert.Equal(["Dnia", "3 maja"], Lines(40, "Dnia 3 maja" + end + "X", "pl")[..2].Select(line => line.Split('\u00A0')[0]));
        Assert.Equal(["Suma", "100 zł"], Lines(45, "Suma 100 zł" + end + "X", "pl")[..2].Select(line => line.Split('\u00A0')[0]));
    }
}
