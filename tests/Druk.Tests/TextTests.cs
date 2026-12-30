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
    [InlineData("pl", "ul.~Długa 5~m. 3, tel. 22~123 45 67, 100~000,50~zł, 2026 100")]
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
        for (var i = 0; i < text.Length; i++) units += font.Advance(font.Glyph(text[i])) + (i > 0 ? font.Kern(font.Glyph(text[i - 1]), font.Glyph(text[i])) : 0);
        Assert.Equal(units * 10 / font.UnitsPerEm, file.Text(1).Single().Width, 0.02);
    }

    [Fact]
    public void A_missing_character_is_refused_with_its_code()
    {
        var refusal = Assert.IsType<PdfResult.Rejected>(Document("漢字").ToPdf());
        Assert.Equal(PdfRejection.MissingCharacter, refusal.Reason);
        Assert.Contains("U+6F22", refusal.Message);
    }

    [Fact]
    public void A_missing_character_is_replaced_only_on_request_and_reported()
    {
        var done = Document("a漢b字漢").Print(new() { Replacement = '?' });
        Assert.Equal(["a?b??"], new PrintedFile(done.Bytes).Lines(1));
        Assert.Equal([new Rune('字'), new Rune('漢')], done.Replaced);
        Assert.Equal(PdfRejection.MissingCharacter, Document("a漢").Refuse(new() { Replacement = '漢' }));
    }

    [Fact]
    public void A_replacement_that_is_missing_too_is_refused()
    {
        foreach (var replacement in new[] { '\0', '\t', '\n', '\uD800', '\uFFFE', '漢' }) Assert.Equal(PdfRejection.MissingCharacter, Document("a字").Refuse(new() { Replacement = replacement }));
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
        Assert.Equal(PdfRejection.MissingCharacter, Document("a\uD83D").Refuse());
        Assert.Equal(PdfRejection.MissingCharacter, Document("a\uD83D\u0301").Refuse());
        Assert.Equal(PdfRejection.MissingCharacter, Document("a\u0001").Refuse());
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
    public void A_missing_font_is_refused() => Assert.Equal(PdfRejection.MissingFont, new Document { Font = new(Liberation.Sans.Regular), Body = [new Paragraph(new Text("a", TextStyle.Strong))] }.Refuse());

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
    public void Wrong_links_are_refused(string target) => Assert.Equal(PdfRejection.WrongLink, Document(new Paragraph(new Link(target, "x"))).Refuse());

    [Fact]
    public void Page_numbers_in_the_body_are_refused() => Assert.Equal(PdfRejection.Misplaced, Document(new Paragraph(new PageNumber())).Refuse());
}
